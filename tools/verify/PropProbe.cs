using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Runs the mount's engine-neutral prop conversion over every .fmdl the mount registers, the way the model loader does:
/// package index → FmdlFile → PropGeometry (visible LOD0 meshes in s&amp;box space, batches per surface) → PropPhysics
/// (hull or surface slabs, mass) → TextureLibrary (find every colour, normal and specular texture). Enabled with PROPS=1.
///   PROPS=1             convert every model; report counts, blend modes, collision kinds, weights, texture lookups,
///                       the models the catalogue hides; any exception or bad number (NaN, index out of range, hull
///                       bigger than its box) counts as a failure
///   PROPS_TEX=1         also convert every distinct texture the props use to DDS (max 2048 px, as the mount does)
///   PROPS_FILTER=text   only models whose path contains text
///   PROPS_RENDER=a,b    write each model whose path contains one of the texts as an OBJ in s&amp;box space (inches, Z up,
///   PROPS_OUT=dir       counter-clockwise faces) with its base colour textures as DDS (max 1024 px) into PROPS_OUT, for
///                       tools outside the project to render (never into the project; game data stays private)
/// Returns the number of failures.
/// </summary>
public static class PropProbe
{
	const int MountMaxSize = 2048;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "PROPS" ) != "1" ) return 0;
		var filter = Env( "PROPS_FILTER" );
		var renders = ( Env( "PROPS_RENDER" ) ?? "" ).Split( new[] { ',' }, StringSplitOptions.RemoveEmptyEntries );
		var outDir = Env( "PROPS_OUT" );
		bool convertTextures = Env( "PROPS_TEX" ) == "1";

		var watch = Stopwatch.StartNew();
		// As the mounts build it: TPP packages store real paths; GZ needs the FPK dictionary for some
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out var errors );
		var library = new TextureLibrary( index, packages );
		var fmdlNames = FmdlNames.CreateDefault();
		var models = packages.WithExtension( "fmdl" ).Where( f => filter == null || f.Path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0 ).ToList();
		Console.WriteLine( $"{game}: props: {models.Count} models, package index {watch.ElapsedMilliseconds} ms" );

		var stats = new Stats();
		var textures = new ConcurrentDictionary<string, FtexSource>();
		watch.Restart();
		Parallel.ForEach( models, new ParallelOptions { MaxDegreeOfParallelism = 8 }, file =>
		{
			try
			{
				var model = FmdlFile.Read( packages.ReadMemory( file ).Span, fmdlNames );
				var geometry = PropBuilder.Build( model );
				var physics = PropPhysics.Build( geometry, file.Path );
				stats.Add( file, geometry, physics, library, textures );
				if ( outDir != null && renders.Any( r => file.Path.IndexOf( r, StringComparison.OrdinalIgnoreCase ) >= 0 ) )
					Export( file, geometry, physics, library, outDir );
			}
			catch ( Exception e )
			{
				stats.Fail( $"{file}: {e.GetType().Name}: {e.Message}" );
			}
		} );
		double convertSeconds = watch.Elapsed.TotalSeconds;

		if ( convertTextures )
		{
			watch.Restart();
			Parallel.ForEach( textures.Values, new ParallelOptions { MaxDegreeOfParallelism = 8 }, source =>
			{
				try
				{
					var dds = library.ToDds( source, MountMaxSize, out var ftex );
					if ( dds == null ) stats.Count( "texture not 2D (skipped)" );
					else { stats.Count( "texture converted" ); Interlocked.Add( ref stats.DdsBytes, dds.Length ); }
				}
				catch ( Exception e )
				{
					stats.Fail( $"texture {source} ({source.Origin}): {e.GetType().Name}: {e.Message}" );
				}
			} );
			Console.WriteLine( $"{game}: props: {textures.Count} distinct textures converted in {watch.Elapsed.TotalSeconds:0.0} s, DDS {stats.DdsBytes >> 20} MiB" );
		}

		stats.Print( game, convertSeconds );
		return stats.Failures;
	}

	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	sealed class Stats
	{
		public int Models, Failures, Empty, HiddenByCatalogue, HiddenEmpty, ListedEmpty, Solid, Flat, Sliced, NoCollision;
		public long Triangles, Batches, Pieces, DdsBytes;
		readonly ConcurrentDictionary<string, int> counts = new ConcurrentDictionary<string, int>();
		readonly ConcurrentBag<string> failures = new ConcurrentBag<string>();
		readonly ConcurrentBag<string> listedEmpty = new ConcurrentBag<string>();
		readonly ConcurrentBag<(float Mass, string Path)> masses = new ConcurrentBag<(float, string)>();

		public void Count( string key ) => counts.AddOrUpdate( key, 1, ( _, n ) => n + 1 );

		public void Fail( string message )
		{
			Interlocked.Increment( ref Failures );
			failures.Add( message );
		}

		public void Add( PackagedFile file, PropGeometry geometry, PropPhysics physics, TextureLibrary library, ConcurrentDictionary<string, FtexSource> textures )
		{
			Interlocked.Increment( ref Models );
			bool hidden = PropCatalog.IsHidden( file.Path, file.Named );
			if ( hidden ) Interlocked.Increment( ref HiddenByCatalogue );
			if ( geometry.Batches.Count == 0 )
			{
				Interlocked.Increment( ref Empty );
				if ( hidden ) Interlocked.Increment( ref HiddenEmpty );
				else { Interlocked.Increment( ref ListedEmpty ); listedEmpty.Add( file.Path ); }
			}
			else if ( hidden ) Count( "hidden by the catalogue but drawable" );

			Interlocked.Add( ref Triangles, geometry.TriangleCount );
			Interlocked.Add( ref Batches, geometry.Batches.Count );

			foreach ( var batch in geometry.Batches )
			{
				Count( $"batch blend {batch.Surface.Blend}{( batch.Surface.TwoSided ? " two-sided" : "" )}{( batch.Surface.Unlit ? " unlit" : "" )}" );
				Check( file, batch );
				Lookup( "colour", batch.Surface.Color );
				Lookup( "normal", batch.Surface.Normal );
				Lookup( "specular", batch.Surface.Specular );
			}

			void Lookup( string role, FmdlTexture texture )
			{
				if ( texture == null ) { Count( $"{role}: none in material" ); return; }
				var source = library.Find( texture, file.Package );
				if ( source == null ) { Count( $"{role}: MISSING" ); return; }
				Count( $"{role}: {( source.Location != null ? "archive" : source.Packaged != null ? "package" : "pftxs" )}" );
				textures.TryAdd( source.Key, source );
			}

			// Collision
			if ( physics.Pieces.Count == 0 ) Interlocked.Increment( ref NoCollision );
			else if ( physics.Sliced ) Interlocked.Increment( ref Sliced );
			else if ( physics.HullVolume > 0 && physics.Pieces[0].Count > 8 ) Interlocked.Increment( ref Solid );
			else Interlocked.Increment( ref Flat );
			Interlocked.Add( ref Pieces, physics.Pieces.Count );
			if ( physics.Pieces.Count > 0 ) masses.Add( (physics.Mass, file.Path) );
			Count( $"density {physics.Density} ({physics.Surface ?? "default"})" );

			// The hull can't hold more than the box around the solid points
			if ( geometry.SolidPoints.Count > 0 )
			{
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				foreach ( var p in geometry.SolidPoints ) { min = Vector3.Min( min, p ); max = Vector3.Max( max, p ); }
				var size = max - min;
				float box = size.X * size.Y * size.Z / 61023.7f;
				if ( physics.HullVolume > box * 1.01f + 1e-6f && size.X > 0.5f && size.Y > 0.5f && size.Z > 0.5f )
					Fail( $"{file}: hull volume {physics.HullVolume:0.###} m³ is larger than its box {box:0.###} m³" );
			}
			foreach ( var piece in physics.Pieces )
				foreach ( var p in piece )
					if ( !Finite( p ) ) { Fail( $"{file}: collision point is not finite" ); return; }
		}

		void Check( PackagedFile file, PropBatch batch )
		{
			int n = batch.Positions.Count;
			if ( batch.Normals.Count != n || batch.Tangents.Count != n || batch.Uvs.Count != n ) { Fail( $"{file}: vertex streams differ in length" ); return; }
			if ( batch.Indices.Count % 3 != 0 ) { Fail( $"{file}: index count not a multiple of 3" ); return; }
			foreach ( int i in batch.Indices )
				if ( i < 0 || i >= n ) { Fail( $"{file}: index {i} outside {n} vertices" ); return; }
			for ( int i = 0; i < n; i++ )
			{
				if ( !Finite( batch.Positions[i] ) || !Finite( batch.Normals[i] ) || !Finite( batch.Uvs[i] )
					|| float.IsNaN( batch.Tangents[i].X ) || float.IsNaN( batch.Tangents[i].W ) )
				{
					Fail( $"{file}: vertex {i} is not finite" );
					return;
				}
			}
		}

		static bool Finite( Vector3 v ) => float.IsFinite( v.X ) && float.IsFinite( v.Y ) && float.IsFinite( v.Z );
		static bool Finite( Vector2 v ) => float.IsFinite( v.X ) && float.IsFinite( v.Y );

		public void Print( string game, double seconds )
		{
			Console.WriteLine( $"{game}: props: {Models} models converted in {seconds:0.0} s, {Batches} batches, {Triangles} triangles" );
			Console.WriteLine( $"{game}: props: nothing to draw: {Empty} ({HiddenEmpty} hidden by the catalogue, {ListedEmpty} listed and load empty); catalogue hides {HiddenByCatalogue}" );
			Console.WriteLine( $"{game}: props: collision: {Solid} one hull, {Flat} flat or tiny (box), {Sliced} surface slabs ({Pieces} pieces in all), {NoCollision} none (nothing solid)" );
			var sorted = masses.OrderBy( m => m.Mass ).ToList();
			if ( sorted.Count > 0 )
			{
				float Q( double q ) => sorted[(int)Math.Min( sorted.Count - 1, q * sorted.Count )].Mass;
				Console.WriteLine( $"{game}: props: mass kg: min {Q( 0 ):0.#}, 10% {Q( 0.1 ):0.#}, median {Q( 0.5 ):0.#}, 90% {Q( 0.9 ):0.#}, max {Q( 1 ):0.#}; "
					+ $"at the {PropPhysics.MinMass} floor {sorted.Count( m => m.Mass <= PropPhysics.MinMass )}, at the {PropPhysics.MaxMass} cap {sorted.Count( m => m.Mass >= PropPhysics.MaxMass )}" );
			}
			foreach ( var kv in counts.OrderBy( x => x.Key ) ) Console.WriteLine( $"{game}: props:   {kv.Key}: {kv.Value}" );
			foreach ( var path in listedEmpty.OrderBy( x => x ) ) Console.WriteLine( $"{game}: props: listed but empty: {path}" );
			foreach ( var failure in failures.Take( 40 ) ) Console.WriteLine( $"{game}: props: ! {failure}" );
			Console.WriteLine( $"{game}: props: {( Failures == 0 ? "OK" : Failures + " FAILURES" )}" );
		}
	}

	/// <summary>Writes the model as OBJ (s&amp;box space; v as stored, 0 = top of the image) plus a .mtl naming each batch's colour texture DDS.</summary>
	static void Export( PackagedFile file, PropGeometry geometry, PropPhysics physics, TextureLibrary library, string outDir )
	{
		Directory.CreateDirectory( outDir );
		string stem = Path.GetFileNameWithoutExtension( file.Path );
		var obj = new StringBuilder();
		var mtl = new StringBuilder();
		obj.AppendLine( $"# {file.Path}" );
		obj.AppendLine( $"mtllib {stem}.mtl" );
		int baseIndex = 1;
		var inv = CultureInfo.InvariantCulture;
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			string material = $"m{b}";
			mtl.AppendLine( $"newmtl {material}" );
			mtl.AppendLine( $"# blend {batch.Surface.Blend} twosided {batch.Surface.TwoSided} shader {batch.Surface.Shader}" );
			var source = library.Find( batch.Surface.Color, file.Package );
			if ( source != null )
			{
				try
				{
					var dds = library.ToDds( source, 1024, out _ );
					if ( dds != null )
					{
						string texName = $"{stem}_{b}.dds";
						File.WriteAllBytes( Path.Combine( outDir, texName ), dds );
						mtl.AppendLine( $"map_Kd {texName}" );
					}
				}
				catch ( Exception e )
				{
					mtl.AppendLine( $"# texture failed: {e.Message}" );
				}
			}

			obj.AppendLine( $"o batch{b}_{batch.Surface.Blend}" );
			obj.AppendLine( $"usemtl {material}" );
			foreach ( var p in batch.Positions ) obj.AppendLine( string.Format( inv, "v {0:0.####} {1:0.####} {2:0.####}", p.X, p.Y, p.Z ) );
			foreach ( var t in batch.Uvs ) obj.AppendLine( string.Format( inv, "vt {0:0.#####} {1:0.#####}", t.X, t.Y ) );
			foreach ( var n in batch.Normals ) obj.AppendLine( string.Format( inv, "vn {0:0.####} {1:0.####} {2:0.####}", n.X, n.Y, n.Z ) );
			for ( int i = 0; i + 2 < batch.Indices.Count; i += 3 )
			{
				int a = batch.Indices[i] + baseIndex, c1 = batch.Indices[i + 1] + baseIndex, c2 = batch.Indices[i + 2] + baseIndex;
				obj.AppendLine( $"f {a}/{a}/{a} {c1}/{c1}/{c1} {c2}/{c2}/{c2}" );
			}
			baseIndex += batch.Positions.Count;
		}
		File.WriteAllText( Path.Combine( outDir, stem + ".obj" ), obj.ToString() );
		File.WriteAllText( Path.Combine( outDir, stem + ".mtl" ), mtl.ToString() );
		var size = geometry.Max - geometry.Min;
		Console.WriteLine( $"props: wrote {stem}.obj: {geometry.Batches.Count} batches, {size.X:0.#} x {size.Y:0.#} x {size.Z:0.#} in, "
			+ $"{physics.Pieces.Count} collision piece(s){( physics.Sliced ? " (slabs)" : "" )}, {physics.Mass:0.#} kg" );
	}
}
