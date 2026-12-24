using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Runs the mount's engine-neutral prop conversion over every .fmdl the mount registers, the way the model loader does:
/// package index → FmdlFile → PropGeometry (visible LOD0 meshes in s&amp;box space, batches per surface) → PropPhysics
/// (hull or surface slabs, mass) → TextureLibrary (find every colour, normal, specular, layer and layer mask texture).
/// Enabled with PROPS=1.
///   PROPS=1             convert every model; report counts, blend modes, collision kinds, weights, texture lookups,
///                       the models the catalogue hides; any exception or bad number (NaN, index out of range, hull
///                       bigger than its box) counts as a failure
///   PROPS_TEX=1         also convert every distinct texture the props use to DDS (max 2048 px, as the mount does)
///   PROPS_FILTER=text   only models whose path contains text
///   PROPS_RENDER=a,b    write each model whose path contains one of the texts as an OBJ in s&amp;box space (inches, Z up,
///   PROPS_OUT=dir       counter-clockwise faces) with each batch's colour as PNG (max 1024 px) into PROPS_OUT, for tools
///                       outside the project to render (never into the project; game data stays private). Layered
///                       materials get the colour fox.shader draws: base and layer combined by the mask (see
///                       LayerComposite); the .mtl names each texture used and the layer's mode and UV transform
///   PROPS_LAYERS=1      list every layered batch: technique, layer UV transform, layer, mask and base texture, model
///   PROPS_DDS=1         also write each batch's base, layer and mask textures as DDS next to the PNG (including layers
///                       the mount leaves out because they need the second UV set) and that UV set as "#vt2" lines
/// Returns the number of failures.
/// </summary>
public static class PropProbe
{
	const int MountMaxSize = 2048;
	static bool rawDds;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "PROPS" ) != "1" ) return 0;
		var filter = Env( "PROPS_FILTER" );
		var renders = ( Env( "PROPS_RENDER" ) ?? "" ).Split( new[] { ',' }, StringSplitOptions.RemoveEmptyEntries );
		var outDir = Env( "PROPS_OUT" );
		bool convertTextures = Env( "PROPS_TEX" ) == "1";
		rawDds = Env( "PROPS_DDS" ) == "1";

		var watch = Stopwatch.StartNew();
		// As the mounts build it: TPP packages store real paths; GZ needs the FPK dictionary for some
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out var errors );
		var library = new TextureLibrary( index, packages );
		// As the TPP mount does: dress each prop with its default form variation (GZ has none it needs)
		var variations = game != "gz" ? new FormVariationLibrary( index, packages ) : null;
		variations?.EnsureLoaded();
		var fmdlNames = FmdlNames.CreateDefault();
		var models = packages.WithExtension( "fmdl" ).Where( f => filter == null || f.Path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0 ).ToList();
		Console.WriteLine( $"{game}: props: {models.Count} models, package index {watch.ElapsedMilliseconds} ms" );

		if ( game == "survive" )
		{
			// What the Survive mount keeps off its spawn menu when The Phantom Pain is installed (PropCatalog.IsSharedWithTpp)
			var timer = Stopwatch.StartNew();
			int shared = models.Count( f => PropCatalog.IsSharedWithTpp( f.Path ) );
			int sharedListed = models.Count( f => PropCatalog.IsSharedWithTpp( f.Path ) && !PropCatalog.IsHidden( f.Path, f.Named ) );
			Console.WriteLine( $"{game}: props: {shared} models are The Phantom Pain's unchanged ({sharedListed} of them otherwise listed); checked twice in {timer.Elapsed.TotalMilliseconds:0.0} ms" );
		}

		var stats = new Stats();
		var textures = new ConcurrentDictionary<string, FtexSource>();
		watch.Restart();
		Parallel.ForEach( models, new ParallelOptions { MaxDegreeOfParallelism = 8 }, file =>
		{
			try
			{
				var model = FmdlFile.Read( packages.ReadMemory( file ).Span, fmdlNames );
				var geometry = PropBuilder.Build( model );
				if ( variations != null && PropBuilder.ApplyVariation( geometry, variations.FindDefault( file.Path, model, file.Package ) ) > 0 )
					stats.CountVariation();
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
		readonly ConcurrentBag<string> layered = new ConcurrentBag<string>();
		readonly bool listLayers = Env( "PROPS_LAYERS" ) == "1";

		static string Name( FmdlTexture texture ) =>
			texture == null ? "-" : texture.FtexPath != null ? Path.GetFileNameWithoutExtension( texture.FtexPath ) : FmdlTextureResolver.FtexHash( texture ).ToString( "x16" );
		readonly ConcurrentBag<(float Mass, string Path)> masses = new ConcurrentBag<(float, string)>();

		public void Count( string key ) => counts.AddOrUpdate( key, 1, ( _, n ) => n + 1 );

		public void Fail( string message )
		{
			Interlocked.Increment( ref Failures );
			failures.Add( message );
		}

		/// <summary>A model dressed by its default form variation.</summary>
		public void CountVariation() => counts.AddOrUpdate( "models dressed by a form variation", 1, ( _, n ) => n + 1 );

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
				Lookup( "colour", batch.Surface.Color, batch.Surface.Override( "Base_Tex_SRGB" ) );
				Lookup( "normal", batch.Surface.Normal, batch.Surface.Override( "NormalMap_Tex_NRM" ) );
				Lookup( "specular", batch.Surface.Specular, batch.Surface.Override( "SpecularMap_Tex_LIN" ) );
				if ( batch.Surface.LayerMode != PropLayerMode.None )
				{
					Count( $"layer: {batch.Surface.LayerMode} batches{( batch.Surface.LayerNeedsSecondUv ? " on the second uv set" : "" )}" );
					Lookup( "layer colour", batch.Surface.Layer, batch.Surface.Override( "Layer_Tex_SRGB" ) );
					Lookup( "layer mask", batch.Surface.LayerMask, batch.Surface.Override( "LayerMask_Tex_LIN" ) );
					if ( listLayers ) layered.Add( $"{batch.Surface.Technique} uv {batch.Surface.LayerUv} layer {Name( batch.Surface.Layer )} mask {Name( batch.Surface.LayerMask )} base {Name( batch.Surface.Color )}: {file.Path}" );
				}
			}

			void Lookup( string role, FmdlTexture texture, FtexSource swapped )
			{
				if ( texture == null && swapped == null ) { Count( $"{role}: none in material" ); return; }
				var source = swapped ?? library.Find( texture, file.Package );
				if ( swapped != null ) Count( $"{role}: from the form variation" );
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
			foreach ( var line in layered.OrderBy( x => x ) ) Console.WriteLine( $"{game}: props: layered: {line}" );
			foreach ( var failure in failures.Take( 40 ) ) Console.WriteLine( $"{game}: props: ! {failure}" );
			Console.WriteLine( $"{game}: props: {( Failures == 0 ? "OK" : Failures + " FAILURES" )}" );
		}
	}

	/// <summary>Writes the model as OBJ (s&amp;box space; v as stored, 0 = top of the image) plus a .mtl naming each batch's colour texture DDS.</summary>
	static void Export( PackagedFile file, PropGeometry geometry, PropPhysics physics, TextureLibrary library, string outDir )
	{
		string stem = Path.GetFileNameWithoutExtension( file.Path );
		Export( stem, file.Path, geometry, _ => file.Package, library, outDir );
		var size = geometry.Max - geometry.Min;
		Console.WriteLine( $"props: wrote {stem}.obj: {geometry.Batches.Count} batches, {size.X:0.#} x {size.Y:0.#} x {size.Z:0.#} in, "
			+ $"{physics.Pieces.Count} collision piece(s){( physics.Sliced ? " (slabs)" : "" )}, {physics.Mass:0.#} kg" );
	}

	/// <summary>
	/// Writes a geometry as <paramref name="stem"/>.obj and .mtl with each batch's colour as PNG (as the other overload),
	/// looking up each batch's textures next to the package <paramref name="packageOf"/> gives for its index. Also used
	/// by WeaponProbe for assembled weapons, whose parts come from different packages.
	/// </summary>
	internal static void Export( string stem, string label, PropGeometry geometry, Func<int, PackageInfo> packageOf, TextureLibrary library, string outDir )
	{
		Directory.CreateDirectory( outDir );
		var obj = new StringBuilder();
		var mtl = new StringBuilder();
		obj.AppendLine( $"# {label}" );
		obj.AppendLine( $"mtllib {stem}.mtl" );
		int baseIndex = 1;
		var inv = CultureInfo.InvariantCulture;
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			string material = $"m{b}";
			mtl.AppendLine( $"newmtl {material}" );
			mtl.AppendLine( $"# blend {batch.Surface.Blend} twosided {batch.Surface.TwoSided} shader {batch.Surface.Shader}" );
			var surface = batch.Surface;
			if ( surface.LayerMode != PropLayerMode.None )
				mtl.AppendLine( string.Format( inv, "# layer {0} uv {1} {2} {3} {4} second uv: mask {5} layer {6}{7}", surface.LayerMode, surface.LayerUv.X, surface.LayerUv.Y,
					surface.LayerUv.Z, surface.LayerUv.W, surface.MaskOnSecondUv, surface.LayerOnSecondUv, surface.LayerNeedsSecondUv ? " (not drawn)" : "" ) );
			var color = Decode( "base", surface.Color, surface.Override( "Base_Tex_SRGB" ) );
			// As PropMaterials decides: no mask slot means the layer goes everywhere; a missing mask turns it off
			bool layered = surface.LayerMode != PropLayerMode.None && surface.Layer != null && ( !surface.LayerNeedsSecondUv || rawDds );
			var layer = layered ? Decode( "layer", surface.Layer, surface.Override( "Layer_Tex_SRGB" ) ) : null;
			var mask = layered && surface.LayerMask != null ? Decode( "mask", surface.LayerMask, surface.Override( "LayerMask_Tex_LIN" ) ) : Rgba.Solid( 255, 255, 255, 255 );
			if ( mask == null || surface.LayerNeedsSecondUv ) layer = null;
			if ( color != null || layer != null )
			{
				var image = layer == null ? color : LayerComposite.Combine( color, layer, mask, surface.LayerMode, surface.LayerUv, 1024 );
				string texName = $"{stem}_{b}.png";
				image.WritePng( Path.Combine( outDir, texName ) );
				mtl.AppendLine( $"map_Kd {texName}" );
			}

			Rgba Decode( string role, FmdlTexture texture, FtexSource swapped )
			{
				var source = swapped ?? library.Find( texture, packageOf( b ) );
				if ( source == null ) { if ( texture != null ) mtl.AppendLine( $"# {role} texture not found" ); return null; }
				mtl.AppendLine( $"# {role} {source} ({source.Origin})" );
				try
				{
					var dds = library.ToDds( source, 1024, out _ );
					if ( dds == null ) return null;
					if ( rawDds ) File.WriteAllBytes( Path.Combine( outDir, $"{stem}_{b}_{role}.dds" ), dds );
					return Rgba.FromDds( dds );
				}
				catch ( Exception e )
				{
					mtl.AppendLine( $"# {role} texture failed: {e.Message}" );
					return null;
				}
			}

			obj.AppendLine( $"o batch{b}_{batch.Surface.Blend}" );
			obj.AppendLine( $"usemtl {material}" );
			foreach ( var p in batch.Positions ) obj.AppendLine( string.Format( inv, "v {0:0.####} {1:0.####} {2:0.####}", p.X, p.Y, p.Z ) );
			foreach ( var t in batch.Uvs ) obj.AppendLine( string.Format( inv, "vt {0:0.#####} {1:0.#####}", t.X, t.Y ) );
			if ( rawDds ) foreach ( var t in batch.Uvs2 ) obj.AppendLine( string.Format( inv, "#vt2 {0:0.#####} {1:0.#####}", t.X, t.Y ) );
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
	}

	/// <summary>
	/// The paint layer on the CPU, as fox.shader draws it, in the base texture's space (exact because the mount only draws
	/// layers whose maps all read the first UV set). Colours combine in linear light; the mask is its red channel.
	/// </summary>
	static class LayerComposite
	{
		public static Rgba Combine( Rgba color, Rgba layer, Rgba mask, PropLayerMode mode, Vector4 layerUv, int maxSize )
		{
			color ??= Rgba.Solid( 255, 255, 255, 255 );
			mask ??= Rgba.Solid( 255, 255, 255, 255 );
			int width = Math.Min( maxSize, Math.Max( Math.Max( color.Width, mask.Width ), (int)Math.Ceiling( layer.Width * Math.Abs( layerUv.X ) ) ) );
			int height = Math.Min( maxSize, Math.Max( Math.Max( color.Height, mask.Height ), (int)Math.Ceiling( layer.Height * Math.Abs( layerUv.Y ) ) ) );
			var result = new Rgba( Math.Max( 1, width ), Math.Max( 1, height ) );
			for ( int y = 0; y < result.Height; y++ )
			{
				float v = ( y + 0.5f ) / result.Height;
				for ( int x = 0; x < result.Width; x++ )
				{
					float u = ( x + 0.5f ) / result.Width;
					var b = color.Sample( u, v );
					var l = layer.Sample( u * layerUv.X + layerUv.Z, v * layerUv.Y + layerUv.W );
					float m = mask.Sample( u, v ).X;
					int at = ( y * result.Width + x ) * 4;
					for ( int c = 0; c < 3; c++ )
					{
						float baseLinear = ToLinear( b[c] ), layerLinear = ToLinear( l[c] );
						float mixed = mode == PropLayerMode.Blend ? layerLinear : baseLinear * layerLinear;
						result.Pixels[at + c] = ToByte( ToSrgb( baseLinear + ( mixed - baseLinear ) * m ) );
					}
					result.Pixels[at + 3] = ToByte( b.W );
				}
			}
			return result;
		}

		static float ToLinear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( ( c + 0.055f ) / 1.055f, 2.4f );
		static float ToSrgb( float c ) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow( c, 1 / 2.4f ) - 0.055f;
		static byte ToByte( float c ) => (byte)Math.Clamp( (int)MathF.Round( c * 255 ), 0, 255 );
	}

	/// <summary>An 8-bit RGBA image: the top level of a DDS the ftex converter writes, decoded; written out as PNG.</summary>
	internal sealed class Rgba
	{
		public readonly int Width, Height;
		public readonly byte[] Pixels;

		public Rgba( int width, int height )
		{
			Width = width;
			Height = height;
			Pixels = new byte[width * height * 4];
		}

		public static Rgba Solid( byte r, byte g, byte b, byte a )
		{
			var image = new Rgba( 1, 1 );
			image.Pixels[0] = r; image.Pixels[1] = g; image.Pixels[2] = b; image.Pixels[3] = a;
			return image;
		}

		/// <summary>Nearest texel at uv, wrapping (0..1 across the image, v = 0 at the top), channels 0..1.</summary>
		public Vector4 Sample( float u, float v )
		{
			int x = (int)MathF.Floor( ( u - MathF.Floor( u ) ) * Width ), y = (int)MathF.Floor( ( v - MathF.Floor( v ) ) * Height );
			x = Math.Clamp( x, 0, Width - 1 );
			y = Math.Clamp( y, 0, Height - 1 );
			int at = ( y * Width + x ) * 4;
			return new Vector4( Pixels[at], Pixels[at + 1], Pixels[at + 2], Pixels[at + 3] ) / 255f;
		}

		/// <summary>Reads the top level of a DDS: BGRA8, A8 (alpha, white colour), L8 (grey), BC1-BC5 (BC4 grey, BC5 red/green).</summary>
		public static Rgba FromDds( byte[] dds )
		{
			if ( dds.Length < 128 || BitConverter.ToUInt32( dds, 0 ) != 0x20534444 ) throw new InvalidDataException( "Not a DDS file" );
			int height = BitConverter.ToInt32( dds, 12 ), width = BitConverter.ToInt32( dds, 16 );
			uint flags = BitConverter.ToUInt32( dds, 80 ), fourCc = BitConverter.ToUInt32( dds, 84 ), bits = BitConverter.ToUInt32( dds, 88 );
			var image = new Rgba( width, height );
			var p = image.Pixels;
			int at = 128;
			if ( ( flags & 4 ) == 0 )
			{
				for ( int i = 0; i < width * height; i++ )
				{
					if ( bits == 32 ) { p[i * 4] = dds[at + 2]; p[i * 4 + 1] = dds[at + 1]; p[i * 4 + 2] = dds[at]; p[i * 4 + 3] = dds[at + 3]; at += 4; }
					else if ( ( flags & 2 ) != 0 && ( flags & 0x20000 ) == 0 ) { p[i * 4] = p[i * 4 + 1] = p[i * 4 + 2] = 255; p[i * 4 + 3] = dds[at++]; }
					else { p[i * 4] = p[i * 4 + 1] = p[i * 4 + 2] = dds[at++]; p[i * 4 + 3] = 255; }
				}
				return image;
			}

			int kind = fourCc switch { 0x31545844 => 1, 0x33545844 => 2, 0x35545844 => 3, 0x31495441 => 4, 0x32495441 => 5, _ => 0 };
			if ( kind == 0 ) throw new InvalidDataException( $"DDS format {fourCc:x8} not decoded" );
			var block = new byte[64];
			for ( int by = 0; by < ( height + 3 ) / 4; by++ )
			{
				for ( int bx = 0; bx < ( width + 3 ) / 4; bx++ )
				{
					switch ( kind )
					{
						case 1: ColorBlock( dds, at, block, true ); at += 8; break;
						case 2:
							ColorBlock( dds, at + 8, block, false );
							for ( int i = 0; i < 16; i++ ) block[i * 4 + 3] = (byte)( ( ( dds[at + i / 2] >> ( ( i & 1 ) * 4 ) ) & 15 ) * 17 );
							at += 16;
							break;
						case 3: ColorBlock( dds, at + 8, block, false ); ChannelBlock( dds, at, block, 3 ); at += 16; break;
						case 4:
							ChannelBlock( dds, at, block, 0 );
							for ( int i = 0; i < 16; i++ ) { block[i * 4 + 1] = block[i * 4 + 2] = block[i * 4]; block[i * 4 + 3] = 255; }
							at += 8;
							break;
						default:
							ChannelBlock( dds, at, block, 0 );
							ChannelBlock( dds, at + 8, block, 1 );
							for ( int i = 0; i < 16; i++ ) { block[i * 4 + 2] = 0; block[i * 4 + 3] = 255; }
							at += 16;
							break;
					}
					for ( int i = 0; i < 16; i++ )
					{
						int x = bx * 4 + ( i & 3 ), y = by * 4 + ( i >> 2 );
						if ( x < width && y < height ) Buffer.BlockCopy( block, i * 4, p, ( y * width + x ) * 4, 4 );
					}
				}
			}
			return image;
		}

		static void ColorBlock( byte[] data, int at, byte[] block, bool punchThrough )
		{
			int c0 = data[at] | data[at + 1] << 8, c1 = data[at + 2] | data[at + 3] << 8;
			Span<int> palette = stackalloc int[16];
			Expand( c0, palette, 0 );
			Expand( c1, palette, 4 );
			bool four = c0 > c1 || !punchThrough;
			for ( int c = 0; c < 3; c++ )
			{
				palette[8 + c] = four ? ( 2 * palette[c] + palette[4 + c] ) / 3 : ( palette[c] + palette[4 + c] ) / 2;
				palette[12 + c] = four ? ( palette[c] + 2 * palette[4 + c] ) / 3 : 0;
			}
			palette[3] = palette[7] = palette[11] = 255;
			palette[15] = four ? 255 : 0;
			uint indices = BitConverter.ToUInt32( data, at + 4 );
			for ( int i = 0; i < 16; i++ )
			{
				int index = (int)( ( indices >> ( i * 2 ) ) & 3 );
				for ( int c = 0; c < 4; c++ ) block[i * 4 + c] = (byte)palette[index * 4 + c];
			}
		}

		static void Expand( int c, Span<int> palette, int at )
		{
			palette[at] = ( ( c >> 11 ) & 31 ) * 255 / 31;
			palette[at + 1] = ( ( c >> 5 ) & 63 ) * 255 / 63;
			palette[at + 2] = ( c & 31 ) * 255 / 31;
		}

		static void ChannelBlock( byte[] data, int at, byte[] block, int channel )
		{
			int a0 = data[at], a1 = data[at + 1];
			Span<int> values = stackalloc int[8];
			values[0] = a0;
			values[1] = a1;
			if ( a0 > a1 ) for ( int i = 1; i < 7; i++ ) values[i + 1] = ( ( 7 - i ) * a0 + i * a1 ) / 7;
			else
			{
				for ( int i = 1; i < 5; i++ ) values[i + 1] = ( ( 5 - i ) * a0 + i * a1 ) / 5;
				values[6] = 0;
				values[7] = 255;
			}
			ulong indices = 0;
			for ( int i = 0; i < 6; i++ ) indices |= (ulong)data[at + 2 + i] << ( i * 8 );
			for ( int i = 0; i < 16; i++ ) block[i * 4 + channel] = (byte)values[(int)( ( indices >> ( i * 3 ) ) & 7 )];
		}

		/// <summary>Writes the image as an 8-bit RGBA PNG.</summary>
		public void WritePng( string path )
		{
			using var output = File.Create( path );
			output.Write( new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A } );
			var header = new byte[13];
			BigEndian( header, 0, (uint)Width );
			BigEndian( header, 4, (uint)Height );
			header[8] = 8; header[9] = 6;
			Chunk( output, "IHDR", header );
			var raw = new MemoryStream();
			using ( var z = new ZLibStream( raw, CompressionLevel.Fastest, true ) )
			{
				for ( int y = 0; y < Height; y++ )
				{
					z.WriteByte( 0 );
					z.Write( Pixels, y * Width * 4, Width * 4 );
				}
			}
			Chunk( output, "IDAT", raw.ToArray() );
			Chunk( output, "IEND", Array.Empty<byte>() );
		}

		static void Chunk( Stream output, string type, byte[] data )
		{
			var length = new byte[4];
			BigEndian( length, 0, (uint)data.Length );
			output.Write( length );
			var typed = new byte[4 + data.Length];
			for ( int i = 0; i < 4; i++ ) typed[i] = (byte)type[i];
			Buffer.BlockCopy( data, 0, typed, 4, data.Length );
			output.Write( typed );
			var crc = new byte[4];
			BigEndian( crc, 0, Crc( typed ) );
			output.Write( crc );
		}

		static uint Crc( byte[] data )
		{
			uint crc = 0xFFFFFFFF;
			foreach ( byte d in data )
			{
				crc ^= d;
				for ( int k = 0; k < 8; k++ ) crc = ( crc & 1 ) != 0 ? 0xEDB88320 ^ ( crc >> 1 ) : crc >> 1;
			}
			return ~crc;
		}

		static void BigEndian( byte[] data, int at, uint value )
		{
			data[at] = (byte)( value >> 24 ); data[at + 1] = (byte)( value >> 16 ); data[at + 2] = (byte)( value >> 8 ); data[at + 3] = (byte)value;
		}
	}
}
