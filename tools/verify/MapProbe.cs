using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// The maps (stage 4):
///   MAP=1        read each map the mount offers and check it: every model, collision and texture found and read, the ground
///                without cracks and the right way up, things standing on it, collision agreeing with what is drawn;
///                with FMDL_OUT set, also draws it from above (map_&lt;id&gt;.ppm)
/// Research helpers:
///   MAP_EXTRACT=package[,package]  write every file inside a package (path, or the end of one) below MAP_OUT, by inner path,
///                                  and every .fox2/.parts in it as text next to it (".txt"); MAP_OUT is required and
///                                  must be outside the project
/// </summary>
static class MapProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		bool check = Env( "MAP" ) != null;
		var wanted = Env( "MAP_EXTRACT" );
		if ( !check && wanted == null ) return 0;
		var packages = PackageScanner.Build( index, names, out _ );
		int failures = check && game == "gz" ? CheckAll( game, index, packages ) : 0;
		if ( wanted == null ) return failures;
		var strings = new FoxDataNames();
		foreach ( var file in packages.Files ) if ( file.Named ) strings.Add( file.Path );
		foreach ( var part in wanted.Split( ',' ) ) Extract( game, packages, strings, part );
		return failures;
	}

	static int CheckAll( string game, FileIndex index, PackageIndex packages )
	{
		var strings = new FoxDataNames();
		strings.AddKnownPaths( index, packages );
		var textures = new TextureLibrary( index, packages );
		current = index;
		int failures = 0;
		foreach ( var map in MapCatalog.GroundZeroes )
		{
			if ( !MapCatalog.Available( new[] { map }, packages ).Any() )
			{
				Console.WriteLine( $"FAIL {game}: map {map.Id}: its packages aren't in the archives" );
				failures++;
				continue;
			}
			failures += Check( game, map, packages, strings, textures );
			failures += CheckSky( game, map, index );
		}
		return failures;
	}

	/// <summary>A loaded model: its drawn triangles and what stops people.</summary>
	sealed class Loaded
	{
		public MapModel Look;
		public Vector3[] Solid;
	}

	static int Check( string game, MapEntry map, PackageIndex packages, FoxDataNames strings, TextureLibrary textures )
	{
		int failures = 0;
		void Expect( bool ok, string what )
		{
			if ( !ok ) failures++;
			Console.WriteLine( $"{( ok ? "ok  " : "FAIL" )} {game}: map {map.Id}: {what}" );
		}

		var timer = System.Diagnostics.Stopwatch.StartNew();
		var placements = MapCatalog.Read( map, packages, strings );
		var models = placements.Models.Select( m => m.Model ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
		foreach ( var group in placements.Models.GroupBy( m => m.Class ).OrderByDescending( g => g.Count() ) ) Console.WriteLine( $"     {group.Key}: {group.Count()}" );
		Expect( placements.Models.Count > 0 && placements.Problems.Count == 0 && placements.Unnamed == 0,
			$"{placements.Models.Count} things of {models.Count} models placed, {placements.Models.Count( m => m.Distant )} in the distance, {placements.Hidden} hidden, {placements.Unnamed} unnamed; {placements.Problems.Count} problems {string.Join( "; ", placements.Problems.Take( 4 ) )}" );

		// Every model, what it is solid with, and its textures
		var loaded = new Dictionary<string, Loaded>( StringComparer.OrdinalIgnoreCase );
		var missing = new List<string>();
		var noTexture = new HashSet<string>();
		var empty = new List<string>();
		var strange = new HashSet<string>();
		int geoms = 0;
		long triangles = 0, solidTriangles = 0;
		foreach ( var path in models )
		{
			MapModel look;
			try
			{
				var one = placements.Models.Where( m => string.Equals( m.Model, path, StringComparison.OrdinalIgnoreCase ) );
				look = MapModel.Read( path, one.FirstOrDefault( m => m.Geom != null )?.Geom, one.Any( m => m.LitByDay ), packages, FoxMountNames );
			}
			catch ( Exception e )
			{
				missing.Add( $"{path}: {e.Message}" );
				continue;
			}
			if ( look.Parts.Count == 0 ) empty.Add( Path.GetFileNameWithoutExtension( path ) );
			foreach ( var part in look.Parts )
				foreach ( var texture in new[] { part.Batch.Surface.Color, part.Batch.Surface.Normal, part.Batch.Surface.Specular } )
					if ( texture != null && textures.Find( texture, look.Package ) == null ) noTexture.Add( $"{Path.GetFileName( path )}: {texture}" );
			if ( look.Solid.Count > 0 ) geoms++;
			foreach ( var shape in look.Solid )
				foreach ( uint material in shape.Materials ) if ( !MapSurfaces.Known( material ) ) strange.Add( material.ToString( "x8" ) );
			loaded[path] = new Loaded { Look = look, Solid = look.Solid.SelectMany( s => s.Indices.Select( i => s.Points[i] ) ).ToArray() };
		}
		foreach ( var m in placements.Models )
			if ( loaded.TryGetValue( m.Model, out var l ) )
			{
				triangles += l.Look.TriangleCount;
				if ( l.Solid != null && !m.Distant ) solidTriangles += l.Solid.Length / 3;
			}
		Expect( missing.Count == 0, $"{loaded.Count} models read (nothing to draw by day: {string.Join( ", ", empty )}), {geoms} of them solid, {triangles} triangles drawn and {solidTriangles} solid; {missing.Count} files missing {string.Join( ", ", missing.Take( 4 ) )}" );
		Expect( noTexture.Count == 0, $"{noTexture.Count} textures not found {string.Join( ", ", noTexture.Take( 6 ) )}" );

		Expect( strange.Count == 0, $"every solid surface known; not {string.Join( ", ", strange.Take( 8 ) )}" );
		foreach ( MapStops stops in Enum.GetValues( typeof( MapStops ) ) )
		{
			var kind = placements.Models.Where( m => !m.Distant && loaded.TryGetValue( m.Model, out var l ) && l.Look.Stops == stops && l.Solid.Length > 0 ).ToList();
			Console.WriteLine( $"     stops {stops}: {kind.Count} things, {kind.Sum( m => loaded[m.Model].Solid.Length / 3 )} triangles, e.g. {string.Join( ", ", kind.Select( m => Path.GetFileNameWithoutExtension( m.Model ) ).Distinct().Take( 6 ) )}" );
		}

		// One model placed with two different collision files would need both
		int split = placements.Models.Where( m => m.Geom != null ).GroupBy( m => m.Model, StringComparer.OrdinalIgnoreCase ).Count( g => g.Select( m => m.Geom.ToLowerInvariant() ).Distinct().Count() > 1 );
		int bare = placements.Models.GroupBy( m => m.Model, StringComparer.OrdinalIgnoreCase ).Count( g => g.Any( m => m.Geom == null ) && g.Any( m => m.Geom != null ) );
		Console.WriteLine( $"     {split} models placed with more than one collision file, {bare} both with and without" );

		// Collision against the drawn surface: the solid mesh should fill about the same box
		int compared = 0, apart = 0;
		var worst = new List<string>();
		foreach ( var (path, l) in loaded.Select( p => (p.Key, p.Value) ) )
		{
			if ( l.Solid == null || l.Solid.Length == 0 || l.Look.Parts.Count == 0 ) continue;
			var min = l.Solid.Aggregate( Vector3.Min );
			var max = l.Solid.Aggregate( Vector3.Max );
			compared++;
			var slack = new Vector3( 20 );
			var a = Vector3.Min( min - l.Look.Min + slack, l.Look.Max - max + slack );
			if ( a.X >= 0 && a.Y >= 0 && a.Z >= 0 ) continue;
			apart++;
			worst.Add( Path.GetFileName( path ) );
		}
		Expect( compared > 0 && apart * 10 < compared, $"collision stays within half a metre of the drawn box on {compared - apart} of {compared} models; not on {string.Join( ", ", worst.Take( 8 ) )}" );

		failures += CheckGround( game, map, packages, placements, textures, loaded, out var patches, out var surroundings );
		Console.WriteLine( $"     read and checked in {timer.ElapsedMilliseconds} ms" );
		if ( Env( "FMDL_OUT" ) is { } folder ) Draw( Path.Combine( folder, $"map_{map.Id}.ppm" ), placements, loaded, patches, surroundings );
		return failures;
	}

	/// <summary>The sky picture turned to s&amp;box's axes: every direction must show what the game's cube shows there.</summary>
	static int CheckSky( string game, MapEntry map, FileIndex index )
	{
		if ( !index.TryGet( map.Lighting.Sky, out var location ) )
		{
			Console.WriteLine( $"FAIL {game}: map {map.Id}: sky {map.Lighting.Sky} not found" );
			return 1;
		}
		var faces = SkyCube.ToEngine( FtexFile.Read( location.Read() ), FtexLookup.SideFiles( index, location ), out int size );
		int wrong = 0;
		for ( int face = 0; face < 6; face++ )
			foreach ( var (u, v) in new[] { (0.3f, 0.6f), (-0.7f, 0.2f), (0.9f, -0.9f) } )
			{
				var back = SkyCube.Texel( SkyCube.Direction( face, u, v ) );
				if ( back.Face != face || MathF.Abs( back.U - u ) > 1e-5f || MathF.Abs( back.V - v ) > 1e-5f ) wrong++;
			}
		// Brightness by height: overhead (+Z) against the horizon ring's upper and lower halves
		double Mean( int face, int from, int to )
		{
			double sum = 0;
			for ( int i = from * size * 4; i < to * size * 4; i++ ) if ( i % 4 != 3 ) sum += faces[face * size * size * 4 + i];
			return sum / ((to - from) * size * 3);
		}
		Console.WriteLine( $"{( wrong == 0 ? "ok  " : "FAIL" )} {game}: map {map.Id}: sky {size} px, {wrong} directions wrong; mean brightness +X {Mean( 0, 0, size ):0} -X {Mean( 1, 0, size ):0} +Y {Mean( 2, 0, size ):0} -Y {Mean( 3, 0, size ):0} up {Mean( 4, 0, size ):0} down {Mean( 5, 0, size ):0}" );
		return wrong == 0 ? 0 : 1;
	}

	static readonly FmdlNames FoxMountNames = FmdlNames.CreateDefault();

	static int CheckGround( string game, MapEntry map, PackageIndex packages, MapPlacements placements, TextureLibrary textures, Dictionary<string, Loaded> loaded, out List<TerrainPatch> patches, out TerrainPatch surroundings )
	{
		int failures = 0;
		void Expect( bool ok, string what )
		{
			if ( !ok ) failures++;
			Console.WriteLine( $"{( ok ? "ok  " : "FAIL" )} {game}: map {map.Id}: {what}" );
		}

		var ground = MapCatalog.ReadTerrain( placements, packages );
		patches = new List<TerrainPatch>();
		for ( int row = 0; row < ground.Rows; row++ )
			for ( int column = 0; column < ground.Columns; column++ )
				patches.AddRange( ground.Patches( column, row ) );
		surroundings = ground.Surroundings();
		int most = patches.Max( p => p.Materials.Count );
		Expect( placements.Problems.Count == 0 && patches.Count == placements.Terrain.Count * 4 && surroundings != null, $"ground: {placements.Terrain.Count} tiles in {ground.Columns} x {ground.Rows}, {patches.Count} patches of {patches.Sum( p => p.Indices.Length / 3 )} triangles, at most {most} materials in one; {surroundings?.Indices.Length / 3} coarse triangles around; sea at {placements.SeaLevel} m" );

		// Shared edges: every rim corner of a patch must sit exactly on its neighbour's
		var corners = new Dictionary<(int, int), float>();
		int cracks = 0, down = 0, badWeights = 0, notUnit = 0;
		foreach ( var p in patches )
		{
			for ( int i = 0; i < 33 * 33; i++ )
			{
				var key = ((int)MathF.Round( p.Positions[i].X ), (int)MathF.Round( p.Positions[i].Y ));
				if ( corners.TryGetValue( key, out float z ) && z != p.Positions[i].Z ) cracks++;
				corners[key] = p.Positions[i].Z;
			}
			for ( int i = 0; i < p.Positions.Length; i++ )
			{
				float sum = Vector4.Dot( p.Weights0[i], Vector4.One ) + Vector4.Dot( p.Weights1[i], Vector4.One );
				if ( MathF.Abs( sum - 1 ) > 1e-3f ) badWeights++;
				if ( MathF.Abs( p.Normals[i].Length() - 1 ) > 1e-3f ) notUnit++;
			}
			for ( int t = 0; t < 32 * 32 * 6; t += 3 )
			{
				var a = p.Positions[p.Indices[t]];
				if ( Vector3.Cross( p.Positions[p.Indices[t + 1]] - a, p.Positions[p.Indices[t + 2]] - a ).Z <= 0 ) down++;
			}
		}
		Expect( cracks == 0 && down == 0 && badWeights == 0 && notUnit == 0, $"ground mesh: {cracks} cracks between patches, {down} triangles facing down, {badWeights} corners whose weights don't add up, {notUnit} bad normals" );

		// Skirts must face outwards
		var middle = patches.Aggregate( Vector3.Zero, ( sum, p ) => sum + p.Positions[0] ) / patches.Count;
		int inward = 0, skirts = 0;
		foreach ( var p in patches )
		{
			var centre = p.Positions[16 * 33 + 16];
			for ( int t = 32 * 32 * 6; t < p.Indices.Length; t += 3 )
			{
				var a = p.Positions[p.Indices[t]];
				var n = Vector3.Cross( p.Positions[p.Indices[t + 1]] - a, p.Positions[p.Indices[t + 2]] - a );
				var out2 = new Vector3( a.X - centre.X, a.Y - centre.Y, 0 );
				skirts++;
				if ( MathF.Abs( n.X ) > MathF.Abs( n.Y ) ? n.X * out2.X <= 0 : n.Y * out2.Y <= 0 ) inward++;
			}
		}
		Expect( inward == 0, $"ground rim: {skirts} hanging triangles, {inward} facing inwards" );

		// Ground materials and their textures
		var used = patches.SelectMany( p => p.Materials ).Distinct().OrderBy( i => i ).ToList();
		var lost = new List<string>();
		foreach ( byte id in used )
		{
			var material = id < placements.GroundMaterials.Length ? placements.GroundMaterials[id] : null;
			if ( material == null ) { lost.Add( $"material {id}" ); continue; }
			foreach ( var file in MapCatalog.GroundTextures( map, material, current ) ) if ( file == null ) lost.Add( material.Name );
		}
		Expect( lost.Count == 0 && placements.WorldTexture != null, $"ground materials {string.Join( ", ", used.Select( i => $"{i} {placements.GroundMaterials[i]?.Name} ({placements.GroundMaterials[i]?.Surface})" ) )}; without textures: {string.Join( ", ", lost )}; from above: {placements.WorldTexture}" );

		// What a player dropped at the start lands on: the ground or something solid
		float? floor = ground.HeightAt( map.Start.X, map.Start.Z );
		string on = "the ground";
		var above = FmdlCoordinates.Position( map.Start );
		foreach ( var m in placements.Models )
		{
			if ( m.Distant || !loaded.TryGetValue( m.Model, out var l ) || l.Solid == null ) continue;
			for ( int t = 0; t < l.Solid.Length; t += 3 )
			{
				Vector3 a = m.ToWorld( l.Solid[t] ), b = m.ToWorld( l.Solid[t + 1] ), c = m.ToWorld( l.Solid[t + 2] );
				float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
				if ( area <= 0 ) continue;
				float u = ((b.X - above.X) * (c.Y - above.Y) - (b.Y - above.Y) * (c.X - above.X)) / area, v = ((c.X - above.X) * (a.Y - above.Y) - (c.Y - above.Y) * (a.X - above.X)) / area;
				if ( u < 0 || v < 0 || u + v > 1 ) continue;
				float z = (a.Z * u + b.Z * v + c.Z * (1 - u - v)) / FmdlCoordinates.Scale;
				if ( z > map.Start.Y + 0.5f || z <= (floor ?? float.MinValue) ) continue;
				floor = z;
				on = Path.GetFileName( m.Model );
			}
		}
		Expect( floor is { } h && map.Start.Y - h < 1.5f, $"start {map.Start} is {map.Start.Y - floor:0.00} m above {on}" );
		int near = 0, tested = 0;
		foreach ( var m in placements.Models )
		{
			if ( m.Distant || !loaded.TryGetValue( m.Model, out var l ) || l.Look.Parts.Count == 0 ) continue;
			var foot = m.ToWorld( new Vector3( (l.Look.Min.X + l.Look.Max.X) / 2, (l.Look.Min.Y + l.Look.Max.Y) / 2, l.Look.Min.Z ) ) / FmdlCoordinates.Scale;
			if ( ground.HeightAt( foot.Y, foot.X ) is not { } height ) continue;
			tested++;
			if ( MathF.Abs( foot.Z - height ) < 1 ) near++;
		}
		Expect( tested > 0 && near * 3 > tested, $"{near} of {tested} things have their foot within 1 m of the ground (the rest stand on others, hang or are sunk)" );
		return failures;
	}

	static FileIndex current;

	/// <summary>The map from above, lit from the north-west: highest surface wins. North up, one pixel per 0.5 m.</summary>
	static void Draw( string path, MapPlacements placements, Dictionary<string, Loaded> loaded, List<TerrainPatch> patches, TerrainPatch surroundings )
	{
		const float pixel = FmdlCoordinates.Scale / 2;
		const int width = 1400, height = 1400;
		// Fox -Z (north) is s&box -X; east is s&box +Y
		var corner = new Vector2( -200, -450 ) * FmdlCoordinates.Scale;
		var depth = new float[width * height];
		var shade = new Vector3[width * height];
		Array.Fill( depth, float.MinValue );
		var sun = Vector3.Normalize( new Vector3( -0.5f, -0.5f, 0.8f ) );

		void Triangle( Vector3 a, Vector3 b, Vector3 c, Vector3 colour )
		{
			var n = Vector3.Cross( b - a, c - a );
			if ( n.Z <= 0 ) return;
			n = Vector3.Normalize( n );
			var lit = colour * (0.35f + 0.65f * MathF.Max( 0, Vector3.Dot( n, sun ) ));
			Vector2 P( Vector3 v ) => new Vector2( (v.Y - corner.Y) / pixel, (v.X - corner.X) / pixel );
			var (p, q, r) = (P( a ), P( b ), P( c ));
			float area = (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
			if ( MathF.Abs( area ) < 1e-6f ) return;
			int x0 = Math.Max( 0, (int)MathF.Floor( MathF.Min( p.X, MathF.Min( q.X, r.X ) ) ) ), x1 = Math.Min( width - 1, (int)MathF.Ceiling( MathF.Max( p.X, MathF.Max( q.X, r.X ) ) ) );
			int y0 = Math.Max( 0, (int)MathF.Floor( MathF.Min( p.Y, MathF.Min( q.Y, r.Y ) ) ) ), y1 = Math.Min( height - 1, (int)MathF.Ceiling( MathF.Max( p.Y, MathF.Max( q.Y, r.Y ) ) ) );
			for ( int y = y0; y <= y1; y++ )
				for ( int x = x0; x <= x1; x++ )
				{
					float px = x + 0.5f, py = y + 0.5f;
					float u = ((q.X - px) * (r.Y - py) - (q.Y - py) * (r.X - px)) / area, v = ((r.X - px) * (p.Y - py) - (r.Y - py) * (p.X - px)) / area, w = 1 - u - v;
					if ( u < 0 || v < 0 || w < 0 ) continue;
					float z = a.Z * u + b.Z * v + c.Z * w;
					int at = y * width + x;
					if ( z <= depth[at] ) continue;
					depth[at] = z;
					shade[at] = lit;
				}
		}

		void Patch( TerrainPatch p, Vector3 colour )
		{
			for ( int t = 0; t < p.Indices.Length; t += 3 ) Triangle( p.Positions[p.Indices[t]], p.Positions[p.Indices[t + 1]], p.Positions[p.Indices[t + 2]], colour );
		}
		Patch( surroundings, new Vector3( 0.35f, 0.45f, 0.35f ) );
		foreach ( var p in patches ) Patch( p, new Vector3( 0.5f, 0.6f, 0.4f ) );
		foreach ( var m in placements.Models )
		{
			if ( !loaded.TryGetValue( m.Model, out var l ) ) continue;
			foreach ( var batch in l.Look.Parts.Select( p => p.Batch ) )
				for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
					Triangle( m.ToWorld( batch.Positions[batch.Indices[t]] ), m.ToWorld( batch.Positions[batch.Indices[t + 1]] ), m.ToWorld( batch.Positions[batch.Indices[t + 2]] ), m.Distant ? new Vector3( 0.4f, 0.5f, 0.8f ) : new Vector3( 0.9f, 0.85f, 0.75f ) );
		}
		float sea = (placements.SeaLevel ?? float.MinValue) * FmdlCoordinates.Scale;
		var bytes = new byte[width * height * 3];
		for ( int i = 0; i < shade.Length; i++ )
		{
			var colour = depth[i] < sea ? new Vector3( 0.1f, 0.2f, 0.4f ) : shade[i];
			bytes[i * 3] = (byte)(Math.Clamp( colour.X, 0, 1 ) * 255);
			bytes[i * 3 + 1] = (byte)(Math.Clamp( colour.Y, 0, 1 ) * 255);
			bytes[i * 3 + 2] = (byte)(Math.Clamp( colour.Z, 0, 1 ) * 255);
		}
		using var stream = File.Create( path );
		var header = System.Text.Encoding.ASCII.GetBytes( $"P6 {width} {height} 255\n" );
		stream.Write( header, 0, header.Length );
		stream.Write( bytes, 0, bytes.Length );
		Console.WriteLine( $"     drawn to {path}" );
	}

	static void Extract( string game, PackageIndex packages, FoxDataNames strings, string wanted )
	{
		var root = Env( "MAP_OUT" ) ?? throw new Exception( "MAP_OUT is needed" );
		if ( Path.GetFullPath( root ).StartsWith( Path.GetFullPath( Program.ProjectDir ), StringComparison.Ordinal ) ) throw new Exception( "MAP_OUT must be outside the project" );
		foreach ( var package in packages.Packages )
		{
			if ( package.Path == null || !package.Path.EndsWith( wanted, StringComparison.OrdinalIgnoreCase ) ) continue;
			int count = 0, sets = 0;
			foreach ( var file in package.Files )
			{
				var target = Path.Combine( root, file.Path.TrimStart( '/' ).Replace( '\t', '_' ) );
				Directory.CreateDirectory( Path.GetDirectoryName( target ) );
				var data = packages.Read( file );
				File.WriteAllBytes( target, data );
				count++;
				if ( !FoxDataSet.IsDataSet( data ) ) continue;
				using var text = new StreamWriter( target + ".txt" );
				var set = FoxDataSet.Read( data, strings );
				foreach ( var entity in set.Entities )
				{
					text.WriteLine( $"## {entity.ClassName ?? "0x" + entity.ClassNameHash.ToString( "x" )} @0x{entity.Address:x}" );
					foreach ( var property in entity.Properties ) text.WriteLine( "  " + property );
				}
				sets++;
			}
			Console.WriteLine( $"{game}: map: {package.Path}: {count} files ({sets} data sets) to {root}" );
		}
	}
}
