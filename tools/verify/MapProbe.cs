using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// The maps (stage 4):
///   MAP=1        (or MAP=&lt;id&gt; for one of them) read each map the mount offers and check it: every model, collision and texture found and read, the ground
///                without cracks and the right way up, things standing on it, collision agreeing with what is drawn;
///                with FMDL_OUT set, also draws it from above (map_&lt;id&gt;.ppm)
/// Research helpers:
///   MAP_EXTRACT=package[,package]  write every file inside a package (path, or the end of one), or a file on its own, below MAP_OUT, by inner path,
///                                  and every .fox2/.parts in it as text next to it (".txt"); MAP_OUT is required and
///                                  must be outside the project
///   MAP_LIST=text[,text]            the files of all packages whose path holds a text, and the loose files that do
///   MAP_SURVEY=text                 what the data sets of all packages whose path holds a text have in them, by kind of package
///   MAP_THROUGH=x,y,z,x,y,z         what is solid on the way from one point to another (Fox metres)
///   MAP_FIND=text                   where the models whose path holds a text stand (Fox metres)
///   MAP_EVENTS=file                which of the sound event names in a text file (one a line) the game's banks have (GAME=gz or tpp)
/// </summary>
static class MapProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "MAP_EVENTS" ) is { } guesses )
		{
			var library = SoundLibrary.Build( TppSounds.Sources( index ) );
			Console.WriteLine( $"{game}: map: {library.PackageCount} sound packages, {library.EventCount} events, {library.Problems.Count} problems {string.Join( "; ", library.Problems.Take( 3 ) )}" );
			foreach ( var name in File.ReadLines( guesses ) ) if ( library.HasEvent( WwiseBank.Fnv1Lower( name ) ) ) Console.WriteLine( $"     event {name}" );
		}
		bool check = Env( "MAP" ) != null;
		var wanted = Env( "MAP_EXTRACT" );
		if ( !check && wanted == null && Env( "MAP_SURVEY" ) == null && Env( "MAP_LIST" ) == null ) return 0;
		current = index;
		var packages = PackageScanner.Build( index, names, out _ );
		int failures = check ? CheckAll( game, index, packages ) : 0;
		if ( Env( "MAP_LIST" ) is { } list )
			foreach ( var text in list.Split( ',' ) )
			{
				foreach ( var file in index.Files.Where( f => f.Entry.Name != null && f.Entry.Name.Contains( text ) ) ) Console.WriteLine( $"LOOSE {file.Entry.Name} {file.Entry.Size}" );
				foreach ( var package in packages.Packages.Where( p => p.Path != null && p.Path.Contains( text ) ) )
					foreach ( var file in package.Files ) Console.WriteLine( $"IN {package.Path} {file.Path} {file.Size}" );
			}
		if ( Env( "MAP_SURVEY" ) is { } about ) Survey( packages, about );
		if ( wanted == null ) return failures;
		var strings = new FoxDataNames();
		foreach ( var file in packages.Files ) if ( file.Named ) strings.Add( file.Path );
		foreach ( var part in wanted.Split( ',' ) ) Extract( game, packages, strings, part );
		return failures;
	}

	static void Survey( PackageIndex packages, string about )
	{
		var names = new FoxDataNames();
		foreach ( var file in packages.Files ) if ( file.Named ) names.Add( file.Path );
		foreach ( var kind in packages.Packages.Where( p => p.Path != null && p.Path.EndsWith( ".fpkd" ) && p.Path.Contains( about ) ).GroupBy( p => System.Text.RegularExpressions.Regex.Match( p.Path, "/pack_[a-zA-Z]+/|/[^/]*$" ).Value ) )
		{
			var classes = new Dictionary<string, int>();
			var models = new Dictionary<string, int>();
			var gimmicks = new Dictionary<string, int>();
			var others = new Dictionary<string, int>();
			void Count( Dictionary<string, int> of, string what, int by = 1 ) => of[what ?? "-"] = of.GetValueOrDefault( what ?? "-" ) + by;
			int empty = 0, all = 0;
			foreach ( var package in kind )
			{
				all++;
				bool any = false;
				foreach ( var file in package.Files )
				{
					if ( file.Extension != "fox2" ) { Count( others, file.Extension ); if ( file.Extension is "htre" or "tre2" or "geoms" or "fmdl" ) any = true; continue; }
					FoxDataSet set;
					try { set = FoxDataSet.Read( packages.ReadMemory( file ).Span, names ); }
					catch ( InvalidDataException e ) { Console.WriteLine( $"     {file.Path}: {e.Message}" ); continue; }
					foreach ( var e in set.Entities )
					{
						Count( classes, e.ClassName );
						if ( e.ClassName == "StaticModel" ) { any = true; Count( models, e.GetString( "modelFile" ) ); }
						if ( e.ClassName == "StaticModelArray" ) { any = true; Count( models, e.GetString( "modelFile" ), e.Get( "transforms" )?.Values.Count() ?? 0 ); }
						if ( e.ClassName.EndsWith( "GimmickData" ) )
						{
							any = true;
							var p = e.GetEntity( "parameters" );
							Count( gimmicks, $"{e.ClassName} {Path.GetFileNameWithoutExtension( e.GetString( "partsFile" ) )} f{e.GetValue( "flags1", 0u ):x} {p?.ClassName} {p?.Get( "attribute" )?.Values.FirstOrDefault()} {p?.Get( "life" )?.Values.FirstOrDefault()}" );
						}
					}
				}
				if ( !any ) empty++;
			}
			Console.WriteLine( $"== {kind.Key}: {all} packages, {empty} with nothing to see; {models.Values.Sum()} of {models.Count} models; other files {string.Join( ", ", others.OrderByDescending( o => o.Value ).Take( 14 ).Select( o => $"{o.Key} {o.Value}" ) )}" );
			Console.WriteLine( $"   classes: {string.Join( ", ", classes.OrderByDescending( o => o.Value ).Take( 90 ).Select( o => $"{o.Key} {o.Value}" ) )}" );
			foreach ( var g in gimmicks.OrderBy( g => g.Key ) ) Console.WriteLine( $"   gimmick {g.Value} {g.Key}" );
		}
	}

	static int CheckAll( string game, FileIndex index, PackageIndex packages )
	{
		var strings = new FoxDataNames();
		strings.AddKnownPaths( index, packages );
		var textures = new TextureLibrary( index, packages );
		current = index;
		int failures = 0;
		foreach ( var map in MapCatalog.Of( game switch { "gz" => FoxGame.Gz, "tpp" => FoxGame.Tpp, _ => FoxGame.Survive } ).Where( m => Env( "MAP" ) is "1" or null || m.Id == Env( "MAP" ) ) )
		{
			if ( !MapCatalog.Available( new[] { map }, packages ).Any() )
			{
				Console.WriteLine( $"FAIL {game}: map {map.Id}: its packages aren't in the archives" );
				failures++;
				continue;
			}
			if ( map.Open )
			{
				failures += OpenWorldProbe.Check( game, map, packages, strings, index );
				failures += CheckSky( game, map, index );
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
		var everything = placements.Everything.ToList();
		var models = everything.Select( m => m.Model ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
		foreach ( var group in everything.GroupBy( m => m.Class ).OrderByDescending( g => g.Count() ) ) Console.WriteLine( $"     {group.Key}: {group.Count()}" );
		Expect( everything.Count > 0 && placements.Problems.Count == 0 && placements.Unnamed == 0,
			$"{everything.Count} things of {models.Count} models placed, {everything.Count( m => m.Distant )} in the distance, {placements.Hidden} hidden, {placements.Unnamed} unnamed; {placements.Problems.Count} problems {string.Join( "; ", placements.Problems.Take( 4 ) )}" );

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
				var one = everything.Where( m => string.Equals( m.Model, path, StringComparison.OrdinalIgnoreCase ) );
				look = MapModel.Read( path, one.FirstOrDefault( m => m.Geom != null )?.Geom, one.Any( m => m.Lit ) ? MapLook.On : MapLook.Off, packages, FoxMountNames, solidAsItLooks: map.Filmed );
			}
			catch ( Exception e )
			{
				missing.Add( $"{path}: {e.Message}" );
				continue;
			}
			if ( look.Parts.Count == 0 ) empty.Add( Path.GetFileNameWithoutExtension( path ) );
			foreach ( var part in look.Parts )
				foreach ( var texture in new[] { part.Batch.Surface.Color, part.Batch.Surface.Normal, part.Batch.Surface.Specular } )
					if ( texture != null && textures.Find( texture, look.Package ) == null ) noTexture.Add( $"{Path.GetFileName( path )}: {texture.FileName ?? texture.PathHash.ToString( "x" )}" );
			if ( look.Solid.Count > 0 ) geoms++;
			foreach ( var shape in look.Solid )
				foreach ( uint material in shape.Materials ) if ( !MapSurfaces.Known( material ) ) strange.Add( material.ToString( "x8" ) );
			loaded[path] = new Loaded { Look = look, Solid = look.Solid.SelectMany( s => s.Indices.Select( i => s.Points[i] ) ).ToArray() };
		}
		foreach ( var m in everything )
			if ( loaded.TryGetValue( m.Model, out var l ) )
			{
				triangles += l.Look.TriangleCount;
				if ( l.Solid != null && !m.Distant ) solidTriangles += l.Solid.Length / 3;
			}
		Expect( missing.Count == 0, $"{loaded.Count} models read (nothing to draw: {string.Join( ", ", empty )}), {geoms} of them solid, {triangles} triangles drawn and {solidTriangles} solid; {missing.Count} files missing {string.Join( ", ", missing.Take( 4 ) )}" );
		// Survive ships a crane of the old Mother Base without the textures of one of its materials
		Expect( noTexture.All( t => map.Id == "ombs" && t.Contains( "cran003", StringComparison.Ordinal ) ), $"{noTexture.Count} textures not found {string.Join( ", ", noTexture.Take( 6 ) )}" );

		Expect( strange.Count == 0, $"every solid surface known; not {string.Join( ", ", strange.Take( 8 ) )}" );
		foreach ( MapStops stops in Enum.GetValues( typeof( MapStops ) ) )
		{
			var kind = everything.Where( m => !m.Distant && loaded.TryGetValue( m.Model, out var l ) && l.Look.Stops == stops && l.Solid.Length > 0 ).ToList();
			Console.WriteLine( $"     stops {stops}: {kind.Count} things, {kind.Sum( m => loaded[m.Model].Solid.Length / 3 )} triangles, e.g. {string.Join( ", ", kind.Select( m => Path.GetFileNameWithoutExtension( m.Model ) ).Distinct().Take( 6 ) )}" );
		}

		// One model placed with two different collision files would need both
		int split = everything.Where( m => m.Geom != null ).GroupBy( m => m.Model, StringComparer.OrdinalIgnoreCase ).Count( g => g.Select( m => m.Geom.ToLowerInvariant() ).Distinct().Count() > 1 );
		int bare = everything.GroupBy( m => m.Model, StringComparer.OrdinalIgnoreCase ).Count( g => g.Any( m => m.Geom == null ) && g.Any( m => m.Geom != null ) );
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

		if ( map.Lighting.Night ) CheckLights( map, placements, loaded, Expect );
		else Expect( placements.Lights.Count == 0, "no lamp light by day" );

		// Only Camp Omega has people, vehicles, lamps that go out and so on; elsewhere having none is no fault
		void Whole( bool ok, string what ) => Expect( ok || map.Location != "gntn", what );
		if ( map.Filmed )
		{
			CheckFilmed( map, placements, loaded, Expect );
			MapSoundProbe.Check( map, current, packages, strings, Expect );
			if ( Env( "FMDL_OUT" ) is { } pictures ) Draw( Path.Combine( pictures, $"map_{map.Id}.ppm" ), map.Lighting, placements, loaded, new List<TerrainPatch>(), null );
			return failures;
		}
		if ( Env( "MAP_FIND" ) is { } find )
			foreach ( var m in placements.Everything.Where( m => m.Model.Contains( find, StringComparison.OrdinalIgnoreCase ) ) )
				Console.WriteLine( $"     found {Path.GetFileNameWithoutExtension( m.Model )} at {new Vector3( m.Position.Y, m.Position.Z, m.Position.X ) / FmdlCoordinates.Scale:0.0}, box {loaded[m.Model].Look.Min / FmdlCoordinates.Scale:0.0} to {loaded[m.Model].Look.Max / FmdlCoordinates.Scale:0.0}" );
		if ( Env( "MAP_THROUGH" )?.Split( ',' ).Select( v => float.Parse( v, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray() is { Length: 6 } line )
		{
			Vector3 from = FmdlCoordinates.Position( new Vector3( line[0], line[1], line[2] ) ), to = FmdlCoordinates.Position( new Vector3( line[3], line[4], line[5] ) );
			float length = Vector3.Distance( from, to );
			foreach ( var m in placements.Everything.Where( m => !m.Distant && loaded.ContainsKey( m.Model ) ) )
			{
				var solid = loaded[m.Model].Solid ?? Array.Empty<Vector3>();
				for ( int t = 0; t + 2 < solid.Length; t += 3 )
					if ( HitAt( from, (to - from) / length, m.ToWorld( solid[t] ), m.ToWorld( solid[t + 1] ), m.ToWorld( solid[t + 2] ) ) is var far && far < length )
						Console.WriteLine( $"     through {far / FmdlCoordinates.Scale,7:0.00} {Path.GetFileNameWithoutExtension( m.Model )} {(m is MapFixture ? "fixture" : "")} {loaded[m.Model].Look.Stops}" );
				foreach ( var part in loaded[m.Model].Look.Parts )
					for ( int t = 0; t + 2 < part.Batch.Indices.Count; t += 3 )
					{
						Vector3 At( int i ) => m.ToWorld( part.Batch.Positions[(int)part.Batch.Indices[t + i]] );
						if ( HitAt( from, (to - from) / length, At( 0 ), At( 1 ), At( 2 ) ) is var seen && seen < length ) Console.WriteLine( $"     through {seen / FmdlCoordinates.Scale,7:0.00} {Path.GetFileNameWithoutExtension( m.Model )} drawn" );
					}
			}
		}
		CheckFixtures( packages, placements, textures, loaded, Whole );
		CheckDoors( placements, loaded, Whole );
		foreach ( var twice in placements.Everything.GroupBy( m => (m.Model, Vector3.Round( m.Position / 4 )) ).Where( g => g.Count() > 1 ).GroupBy( g => g.Key.Model ).OrderByDescending( g => g.Count() ).Take( 20 ) )
			Console.WriteLine( $"     {twice.Count()} places have {Path.GetFileNameWithoutExtension( twice.Key )} more than once, first {twice.First().Key.Item2 * 4 / FmdlCoordinates.Scale}" );
		if ( Env( "MAP_ROUTES" ) != null ) TryRoutes( packages, strings, map, placements );
		CheckDoorSounds( placements, Whole );
		CheckSoldiers( placements, loaded, MapCatalog.ReadTerrain( placements, packages ), Whole );
		CheckVehicles( placements, loaded, MapCatalog.ReadTerrain( placements, packages ), Whole );
		CheckSearchlights( packages, map, placements, loaded, Whole );
		CheckAnimals( placements.Animals, current, packages, Expect );
		foreach ( var herd in placements.Animals )
			foreach ( var spot in herd.Flies ? herd.Seats.Take( herd.Count ) : new[] { herd.Position } )
			{
				var near = Around( placements, loaded, spot, 100 );
				float floor = float.MaxValue;
				for ( int t = 0; t < near.Length; t += 3 ) floor = MathF.Min( floor, HitAt( spot + Vector3.UnitZ * 20, -Vector3.UnitZ, near[t], near[t + 1], near[t + 2] ) );
				Expect( floor < 60, $"{herd.Name}: {herd.Count} {herd.Model} at {spot / FmdlCoordinates.Scale:0.0}, {floor - 20:0} in above what's under it" );
			}
		var patches = new List<TerrainPatch>();
		TerrainPatch surroundings = null;
		if ( placements.Terrain.Count > 0 ) failures += CheckGround( game, map, packages, placements, textures, loaded, out patches, out surroundings );
		else CheckStart( map, placements, loaded, Expect );
		Console.WriteLine( $"     read and checked in {timer.ElapsedMilliseconds} ms" );
		CheckPlants( placements, loaded, patches, Whole );
		CheckDecals( packages, map, placements, loaded, patches, Whole );
		CheckWalls( packages, map, placements, Expect );
		if ( map.Rainy ) CheckRoofs( map, placements, loaded, patches, Expect );
		MapSoundProbe.Check( map, current, packages, strings, Expect );
		if ( Env( "MAP_WALK" )?.Split( ',' ).Select( v => float.Parse( v, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray() is { Length: >= 3 } walk )
		{
			// The way is clear through doors, glass and what can be broken
			var solids = placements.Everything.Where( m => !m.Distant && m is not MapFixture { Door: not null } && m is not MapFixture { Kind: { Breaks: true } } && loaded.TryGetValue( m.Model, out var l ) && l.Solid.Length > 0 && l.Look.Stops != MapStops.Shots )
				.Select( m => loaded[m.Model].Solid.Select( m.ToWorld ).ToArray() )
				.Concat( patches.Select( p => p.Indices.Select( i => p.Positions[i] ).ToArray() ) );
			MapWalk.Run( map.Id, walk.Length >= 6 ? FmdlCoordinates.Position( new Vector3( walk[5], walk[4], walk[3] ) ) : FmdlCoordinates.Position( map.Start ), solids, walk[0], walk[1], walk[2], Env( "FMDL_OUT" ) );
		}
		if ( Env( "FMDL_OUT" ) is { } folder ) Draw( Path.Combine( folder, $"map_{map.Id}.ppm" ), map.Lighting, placements, loaded, patches, surroundings );
		return failures;
	}

	/// <summary>The sky picture turned to s&amp;box's axes: every direction must show what the game's cube shows there.</summary>
	static int CheckSky( string game, MapEntry map, FileIndex index )
	{
		if ( map.Lighting.Painted is { } painted )
		{
			const int side = 512;
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var sky = SkyPainter.Paint( painted, map.Lighting.ToSun, index, side );
			long took = clock.ElapsedMilliseconds;
			var mean = Vector3.Zero;
			var highest = Vector3.Zero;
			for ( int i = 0; i < sky.Length; i += 3 )
			{
				var c = new Vector3( sky[i], sky[i + 1], sky[i + 2] );
				mean += c / (sky.Length / 3);
				highest = Vector3.Max( highest, c );
			}
			bool sound = float.IsFinite( mean.X + mean.Y + mean.Z ) && Vector3.Min( mean, Vector3.Zero ) == Vector3.Zero;
			Console.WriteLine( $"{( sound ? "ok  " : "FAIL" )} {game}: map {map.Id}: sky painted in {took} ms, mean {mean:0.000} against light from all round {map.Lighting.Ambient:0.000}, highest {highest:0.0}" );
			if ( Env( "FMDL_OUT" ) is { } skies )
			{
				// All round from left to right (the middle is s&box +X, Fox south), zenith at the top; exposed so the mean is a mid grey
				using var view = File.Create( Path.Combine( skies, $"sky_{map.Id}.ppm" ) );
				view.Write( System.Text.Encoding.ASCII.GetBytes( "P6\n1600 800\n255\n" ) );
				float light = 0.18f / MathF.Max( 1e-4f, (mean.X + mean.Y + mean.Z) / 3 );
				for ( int y = 0; y < 800; y++ )
					for ( int x = 0; x < 1600; x++ )
					{
						float yaw = MathF.PI - (x + 0.5f) / 800 * MathF.PI, pitch = MathF.PI / 2 - (y + 0.5f) / 800 * MathF.PI;
						var (face, u, v) = SkyCube.Texel( new Vector3( MathF.Cos( pitch ) * MathF.Cos( yaw ), MathF.Cos( pitch ) * MathF.Sin( yaw ), MathF.Sin( pitch ) ) );
						int at = (face * side * side + Math.Clamp( (int)((v + 1) / 2 * side), 0, side - 1 ) * side + Math.Clamp( (int)((u + 1) / 2 * side), 0, side - 1 )) * 3;
						for ( int c = 0; c < 3; c++ ) view.WriteByte( (byte)(255 * MathF.Pow( Math.Clamp( sky[at + c] * light, 0, 1 ), 1 / 2.2f )) );
					}
			}
			return sound ? 0 : 1;
		}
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
		var linear = Vector3.Zero;
		for ( int i = 0; i < 6 * size * size * 4; i += 4 ) linear += new Vector3( MathF.Pow( faces[i] / 255f, 2.2f ), MathF.Pow( faces[i + 1] / 255f, 2.2f ), MathF.Pow( faces[i + 2] / 255f, 2.2f ) ) / (6 * size * size);
		Console.WriteLine( $"     sky, linear mean: {linear:0.000}; as bright as the light from all round at {map.Lighting.Ambient / linear:0.000}, tint {map.Lighting.SkyTint:0.000}" );
		Console.WriteLine( $"{( wrong == 0 ? "ok  " : "FAIL" )} {game}: map {map.Id}: sky {size} px, {wrong} directions wrong; mean brightness +X {Mean( 0, 0, size ):0} -X {Mean( 1, 0, size ):0} +Y {Mean( 2, 0, size ):0} -Y {Mean( 3, 0, size ):0} up {Mean( 4, 0, size ):0} down {Mean( 5, 0, size ):0}" );
		return wrong == 0 ? 0 : 1;
	}

	/// <summary>Where one starts on a level without ground: something to stand on, and nothing in the way of standing.</summary>
	static void CheckStart( MapEntry map, MapPlacements placements, Dictionary<string, Loaded> loaded, Action<bool, string> expect )
	{
		var at = FmdlCoordinates.Position( map.Start );
		var near = Around( placements, loaded, at, 400 );
		float down = float.MaxValue, up = float.MaxValue;
		for ( int t = 0; t < near.Length; t += 3 )
			foreach ( var (b, c) in new[] { (near[t + 1], near[t + 2]), (near[t + 2], near[t + 1]) } )
			{
				down = MathF.Min( down, HitAt( at + Vector3.UnitZ * 40, -Vector3.UnitZ, near[t], b, c ) - 40 );
				up = MathF.Min( up, HitAt( at + Vector3.UnitZ * 40, Vector3.UnitZ, near[t], b, c ) + 40 );
			}
		expect( down > -2 && down < 40 && up > 80, $"no ground; the start is {down / FmdlCoordinates.Scale:0.00} m above a floor with {(up > 1e6f ? "nothing" : $"{up / FmdlCoordinates.Scale:0.0} m")} over it; sea at {placements.SeaLevel} m" );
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
			foreach ( var file in MapCatalog.GroundTextures( map, placements, id, current ) ) if ( file == null ) lost.Add( material.Name );
		}
		Expect( lost.Count == 0 && placements.WorldTexture != null, $"ground materials {string.Join( ", ", used.Select( i => $"{i} {placements.GroundMaterials[i]?.Name} ({placements.GroundMaterials[i]?.Surface})" ) )}; without textures: {string.Join( ", ", lost )}; from above: {placements.WorldTexture}" );

		CheckStart( map, placements, loaded, ground.HeightAt( map.Start.X, map.Start.Z ), Expect );
		int near = 0, tested = 0;
		foreach ( var m in placements.Everything )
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

	/// <summary>A level the game only films: nothing works in it, and what has no collision is solid by its look, facing outwards.</summary>
	static void CheckFilmed( MapEntry map, MapPlacements placements, Dictionary<string, Loaded> loaded, Action<bool, string> expect )
	{
		expect( placements.Terrain.Count + placements.Fixtures.Count + placements.Soldiers.Count + placements.Vehicles.Count + (map.Id == "ombs" ? 0 : placements.Decals.Count) + placements.Roads.Count + placements.Walls.Count == 0,
			"no ground, nothing that breaks, nobody, no vehicles, decals or walls" );
		long agree = 0, all = 0, solid = 0;
		foreach ( var l in loaded.Values )
			foreach ( var batch in l.Look.Parts.Select( p => p.Batch ) )
				for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
				{
					int a = (int)batch.Indices[t], b = (int)batch.Indices[t + 1], c = (int)batch.Indices[t + 2];
					all++;
					if ( Vector3.Dot( Vector3.Cross( batch.Positions[b] - batch.Positions[a], batch.Positions[c] - batch.Positions[a] ), batch.Normals[a] + batch.Normals[b] + batch.Normals[c] ) >= 0 ) agree++;
				}
		foreach ( var m in placements.Everything ) if ( loaded.TryGetValue( m.Model, out var l ) ) solid += l.Solid.Length / 3;
		expect( agree * 100 > all * 97, $"{agree} of {all} drawn triangles face the way their corners say; {solid} solid triangles; not solid: {string.Join( ", ", loaded.Where( l => l.Value.Solid.Length == 0 ).Select( l => Path.GetFileNameWithoutExtension( l.Key ) ) )}; sea at {placements.SeaLevel} m" );
		CheckStart( map, placements, loaded, null, expect );
		// Room to stand and to look about at the start
		var eye = FmdlCoordinates.Position( map.Start ) + Vector3.UnitZ * 40;
		var room = new List<float>();
		var near = Around( placements, loaded, eye, 80 * FmdlCoordinates.Scale );
		for ( int d = 0; d <= 8; d++ )
		{
			var way = d == 8 ? Vector3.UnitZ : new Vector3( MathF.Cos( d * MathF.PI / 4 ), MathF.Sin( d * MathF.PI / 4 ), 0 );
			float metres = 80;
			for ( float at = 1; at < 80; at++ )
				if ( !Clear( near, flat, eye, eye + way * at * FmdlCoordinates.Scale ) ) { metres = at; break; }
			room.Add( metres );
		}
		expect( room.All( r => r > 1.5f ), $"room at the start, in metres every 45 degrees and up: {string.Join( " ", room )}" );
	}

	/// <summary>What a player dropped at the start lands on: the ground or something solid.</summary>
	static void CheckStart( MapEntry map, MapPlacements placements, Dictionary<string, Loaded> loaded, float? floor, Action<bool, string> expect )
	{
		string on = "the ground";
		var above = FmdlCoordinates.Position( map.Start );
		foreach ( var m in placements.Everything )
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
		expect( floor is { } h && map.Start.Y - h < 1.5f, $"start {map.Start} is {map.Start.Y - floor:0.00} m above {on}" );
	}

	/// <summary>Grass, bushes and stones stand on the ground, or on what else is there; cones and signs are props the mount lists.</summary>
	static void CheckPlants( MapPlacements placements, Dictionary<string, Loaded> loaded, List<TerrainPatch> patches, Action<bool, string> expect )
	{
		var land = new GroundTriangles();
		foreach ( var p in patches ) land.Add( p );
		var plants = placements.Models.Where( m => m.Sway != null ).ToList();
		int near = 0, over = 0;
		long triangles = 0, far = 0;
		foreach ( var m in plants )
		{
			if ( !loaded.TryGetValue( m.Model, out var l ) ) continue;
			triangles += l.Look.TriangleCount;
			if ( m.Sway.Reach == 0 ) far += l.Look.TriangleCount;
			if ( Height( land, m.Position ) is not { } z ) continue;
			over++;
			if ( MathF.Abs( m.Position.Z - z ) < 0.6f * FmdlCoordinates.Scale ) near++;
		}
		foreach ( var g in plants.GroupBy( m => m.Sway ).OrderByDescending( g => g.Count() * (long)loaded[g.First().Model].Look.TriangleCount ).Take( 12 ) )
			Console.WriteLine( $"     {g.Count()} {Path.GetFileNameWithoutExtension( g.First().Model )} {g.First().Class.Replace( "TppObjectBrushPlugin", "" ).Replace( "ObjectBrushPlugin", "" )}: {loaded[g.First().Model].Look.TriangleCount} triangles, size {g.Min( m => m.Scale.X ):0.00}-{g.Max( m => m.Scale.X ):0.00}, {loaded[g.First().Model].Look.Max.Z / FmdlCoordinates.Scale:0.0} m high, moves {g.Key.Metres} m {g.Key.Speed}/s, to {g.Key.Reach} m" );
		expect( plants.Count > 0 && near * 10 > over * 8, $"{plants.Count} plants and stones, {near} of {over} within 0.6 m of the ground; {triangles} triangles, {far} of them seen from any distance" );
		int listed = placements.Loose.Count( l => loadedOr( l.Model ) );
		bool loadedOr( string path ) => !PropCatalog.IsHidden( path, true );
		expect( placements.Loose.Count > 0 && listed == placements.Loose.Count, $"{placements.Loose.Count} loose things: {string.Join( ", ", placements.Loose.GroupBy( l => Path.GetFileNameWithoutExtension( l.Model ) ).Select( g => $"{g.Count()} {g.Key}" ) )}" );
	}

	static float? Height( GroundTriangles land, Vector3 at )
	{
		foreach ( var (a, b, c, _, _, _) in land.In( new Vector2( at.X, at.Y ), new Vector2( at.X, at.Y ) ) )
		{
			float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
			float u = ((b.X - at.X) * (c.Y - at.Y) - (b.Y - at.Y) * (c.X - at.X)) / area, v = ((c.X - at.X) * (a.Y - at.Y) - (c.Y - at.Y) * (a.X - at.X)) / area;
			if ( u >= 0 && v >= 0 && u + v <= 1 ) return a.Z * u + b.Z * v + c.Z * (1 - u - v);
		}
		return null;
	}

	/// <summary>Every decal and road finds its look, its textures and something to lie on.</summary>
	static void CheckDecals( PackageIndex packages, MapEntry map, MapPlacements placements, Dictionary<string, Loaded> loaded, List<TerrainPatch> patches, Action<bool, string> expect )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var land = new GroundTriangles();
		foreach ( var p in patches ) land.Add( p );
		var lost = new HashSet<string>();
		foreach ( var look in placements.Decals.Select( d => d.Look ).Concat( placements.Roads.Select( r => r.Look ) ).Distinct() )
			foreach ( var file in new[] { look.Color, look.Normal, look.Specular } )
				if ( file != null && !current.TryGet( file, out _ ) && !packages.TryGet( file, out _ ) ) lost.Add( $"{look.Name}: {file}" );
		long triangles = 0;
		int bare = 0, flipped = 0;
		var nothing = new List<string>();
		var pictures = new List<(MapDecalMesh Mesh, string Look, bool Road)>();
		foreach ( var road in placements.Roads )
		{
			var mesh = new MapDecalMesh();
			mesh.Add( road, land );
			if ( mesh.Indices.Count == 0 ) nothing.Add( $"road {road.Look.Name}" );
			pictures.Add( (mesh, road.Look.Name, true) );
		}
		foreach ( var decal in placements.Decals )
		{
			var mesh = new MapDecalMesh();
			if ( decal.OnGround ) mesh.Add( decal, land.Near( decal ) );
			foreach ( var target in decal.On ) if ( loaded.TryGetValue( target.Model, out var l ) ) mesh.Add( decal, GroundTriangles.Of( l.Look, target ) );
			if ( mesh.Indices.Count == 0 ) { bare++; nothing.Add( $"{decal.Look.Name} on {string.Join( "+", decal.On.Select( o => Path.GetFileNameWithoutExtension( o.Model ) ).Take( 2 ) )}{( decal.OnGround ? "+ground" : "" )} {decal.Size:0.0}" ); }
			pictures.Add( (mesh, decal.Look.Name, false) );
		}
		var bad = pictures.Count( p => p.Mesh.Uvs.Any( u => !float.IsFinite( u.X + u.Y ) ) || p.Mesh.Tangents.Any( t => !(MathF.Abs( new Vector3( t.X, t.Y, t.Z ).Length() - 1 ) < 0.01f) ) );
		foreach ( var (mesh, _, _) in pictures )
		{
			triangles += mesh.Indices.Count / 3;
			for ( int t = 0; t < mesh.Indices.Count; t += 3 )
			{
				var a = mesh.Positions[mesh.Indices[t]];
				var n = Vector3.Cross( mesh.Positions[mesh.Indices[t + 1]] - a, mesh.Positions[mesh.Indices[t + 2]] - a );
				if ( n.Length() > 1 && Vector3.Dot( Vector3.Normalize( n ), mesh.Normals[mesh.Indices[t]] ) < -0.2f ) flipped++;
			}
		}
		foreach ( var g in placements.Roads.GroupBy( r => r.Look.Name ) ) Console.WriteLine( $"     road {g.Key}: {g.Count()}, {g.Min( r => r.Width ):0.0}-{g.Max( r => r.Width ):0.0} m wide, repeats {string.Join( " ", g.Select( r => r.Repeat ).Distinct().Take( 4 ) )}, fades {g.Min( r => r.Fade ):0.0}-{g.Max( r => r.Fade ):0.0} m, opacity {g.Min( r => r.Opacity ):0.0}-{g.Max( r => r.Opacity ):0.0}, priorities {g.Min( r => r.Priority )}-{g.Max( r => r.Priority )}" );
		foreach ( var g in placements.Decals.GroupBy( r => r.Look.Name ).OrderByDescending( g => g.Count() ).Take( 14 ) ) Console.WriteLine( $"     decal {g.Key}: {g.Count()}, {g.Count( d => d.OnGround )} on the ground, colour {g.First().Look.Color}" );
		foreach ( var n in nothing.GroupBy( n => n ).Take( 12 ) ) Console.WriteLine( $"     nothing under {n.Count()} {n.Key}" );
		expect( lost.Count == 0 && bad == 0 && flipped == 0 && placements.LostDecals * 20 < placements.Decals.Count && nothing.Count * 10 < pictures.Count,
			$"{placements.Decals.Count} decals and {placements.Roads.Count} roads, {placements.LostDecals} lost, {nothing.Count} on nothing; {triangles} triangles, {flipped} the wrong way round, {bad} broken, {pictures.Select( p => p.Look ).Distinct().Count()} looks, {lost.Count} textures not found {string.Join( ", ", lost.Take( 4 ) )}; {timer.ElapsedMilliseconds} ms" );
		if ( Env( "FMDL_OUT" ) is not { } folder ) return;
		// From above: roads grey by how far along their picture they are, decals red
		const int size = 1400;
		var corner = new Vector2( -200, -450 ) * FmdlCoordinates.Scale;
		var image = new byte[size * size * 3];
		foreach ( var (mesh, _, road) in pictures )
			for ( int t = 0; t < mesh.Indices.Count; t += 3 )
				for ( int s = 0; s < 60; s++ )
				{
					float u = (s * 0.618f) % 1, v = (s * 0.387f) % 1;
					if ( u + v > 1 ) (u, v) = (1 - u, 1 - v);
					int a = mesh.Indices[t], b = mesh.Indices[t + 1], c = mesh.Indices[t + 2];
					var at = mesh.Positions[a] * (1 - u - v) + mesh.Positions[b] * u + mesh.Positions[c] * v;
					var uv = mesh.Uvs[a] * (1 - u - v) + mesh.Uvs[b] * u + mesh.Uvs[c] * v;
					float alpha = mesh.Alphas[a] * (1 - u - v) + mesh.Alphas[b] * u + mesh.Alphas[c] * v;
					int x = (int)((at.Y - corner.Y) / FmdlCoordinates.Scale * 2), y = (int)((at.X - corner.X) / FmdlCoordinates.Scale * 2);
					if ( x < 0 || y < 0 || x >= size || y >= size ) continue;
					int i = (y * size + x) * 3;
					if ( road ) { image[i] = (byte)(alpha * 100); image[i + 1] = (byte)((uv.X % 1 + 1) % 1 * 255); image[i + 2] = (byte)((uv.Y % 1 + 1) % 1 * 255); }
					else image[i] = 255;
				}
		// MAP_DECAL: the largest decal of each of these looks as somebody before it sees it, up being up
		foreach ( var name in ( Env( "MAP_DECAL" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var one = placements.Decals.Select( ( d, n ) => (Decal: d, pictures[placements.Roads.Count + n].Mesh) ).Where( d => d.Decal.Look.Name == name && d.Mesh.Indices.Count > 0 ).OrderByDescending( d => d.Decal.Size.Length() ).FirstOrDefault();
			if ( one.Decal == null || !current.TryGet( one.Decal.Look.Color, out var file ) ) continue;
			var rgba = DdsDecoder.Decode( new TextureLibrary( current, packages ).ToDds( TextureLibrary.FromArchive( file ), 512, out _ ), out int wide, out int high );
			var facing = Vector3.Normalize( one.Mesh.Normals.Aggregate( Vector3.Add ) );
			var upwards = MathF.Abs( facing.Z ) > 0.9f ? -Vector3.UnitX : Vector3.UnitZ;
			var right = Vector3.Normalize( Vector3.Cross( -facing, upwards ) );
			var top = Vector3.Cross( right, -facing );
			var spots = one.Mesh.Positions.Select( p => new Vector2( Vector3.Dot( p, right ), -Vector3.Dot( p, top ) ) ).ToList();
			var least = spots.Aggregate( Vector2.Min );
			float pixel = MathF.Max( (spots.Aggregate( Vector2.Max ) - least).X, (spots.Aggregate( Vector2.Max ) - least).Y ) / 500;
			var seen = new byte[512 * 512 * 3];
			for ( int t = 0; t < one.Mesh.Indices.Count; t += 3 )
				for ( int s = 0; s < 400000; s++ )
				{
					float u = (s * 0.7548777f) % 1, v = (s * 0.5698403f) % 1;
					if ( u + v > 1 ) (u, v) = (1 - u, 1 - v);
					int a = one.Mesh.Indices[t], b = one.Mesh.Indices[t + 1], c = one.Mesh.Indices[t + 2];
					var at = (spots[a] * (1 - u - v) + spots[b] * u + spots[c] * v - least) / pixel;
					var uv = one.Mesh.Uvs[a] * (1 - u - v) + one.Mesh.Uvs[b] * u + one.Mesh.Uvs[c] * v;
					int from = ((int)((uv.Y % 1 + 1) % 1 * high) % high * wide + (int)((uv.X % 1 + 1) % 1 * wide) % wide) * 4, to = ((int)at.Y * 512 + (int)at.X) * 3;
					for ( int k = 0; k < 3; k++ ) seen[to + k] = (byte)((rgba[from + k] * rgba[from + 3] + 90 * (255 - rgba[from + 3])) / 255);
				}
			using var view = File.Create( Path.Combine( folder, $"decal_{name}.ppm" ) );
			view.Write( System.Text.Encoding.ASCII.GetBytes( "P6 512 512 255\n" ) );
			view.Write( seen );
		}
		using var stream = File.Create( Path.Combine( folder, $"decals_{map.Id}.ppm" ) );
		stream.Write( System.Text.Encoding.ASCII.GetBytes( $"P6 {size} {size} 255\n" ) );
		stream.Write( image );
	}

	/// <summary>The invisible walls keep nobody in or out who is part of the level.</summary>
	static void CheckWalls( PackageIndex packages, MapEntry map, MapPlacements placements, Action<bool, string> expect )
	{
		var shapes = MapCatalog.ReadWalls( placements, packages );
		var triangles = shapes.SelectMany( s => s.Indices.Select( i => s.Points[i] ) ).ToArray();
		int flat = 0;
		for ( int t = 0; t < triangles.Length; t += 3 )
		{
			var n = Vector3.Cross( triangles[t + 1] - triangles[t], triangles[t + 2] - triangles[t] );
			if ( MathF.Abs( n.Z ) > n.Length() * 0.7f ) flat++;
		}
		// Routes cross none, at the chest
		int crossed = 0, legs = 0;
		var who = new List<string>();
		foreach ( var soldier in placements.Soldiers )
			for ( int n = 0; soldier.Route != null && n < soldier.Route.Count; n++ )
			{
				Vector3 a = soldier.Route[n].Position + Vector3.UnitZ * 45, b = soldier.Route[(n + 1) % soldier.Route.Count].Position + Vector3.UnitZ * 45;
				if ( Vector3.Distance( a, b ) < 1 ) continue;
				legs++;
				if ( Clear( triangles, MapProbe.flat, a, b ) ) continue;
				crossed++;
				who.Add( soldier.Name );
			}
		// Room round the start, the vehicles
		float Room( Vector3 at )
		{
			float least = float.MaxValue;
			for ( int d = 0; d < 32; d++ )
			{
				var way = new Vector3( MathF.Cos( d * MathF.PI / 16 ), MathF.Sin( d * MathF.PI / 16 ), 0 );
				for ( int t = 0; t < triangles.Length; t += 3 ) least = MathF.Min( least, MathF.Min( HitAt( at, way, triangles[t], triangles[t + 1], triangles[t + 2] ), HitAt( at, way, triangles[t], triangles[t + 2], triangles[t + 1] ) ) );
			}
			return least / FmdlCoordinates.Scale;
		}
		float start = Room( FmdlCoordinates.Position( map.Start ) + Vector3.UnitZ * 36 );
		var rooms = placements.Vehicles.Where( v => v.Fixture == null ).Select( v => Room( v.Position + Vector3.UnitZ * 45 ) ).ToList();
		expect( shapes.Count > 0 && start > 0.5f && rooms.All( r => r > 0.8f ), $"{shapes.Count} invisible walls from {placements.Walls.Count} files, {triangles.Length / 3} triangles, {flat} of them flat; from the start {start:0.0} m to the nearest, from the vehicles {string.Join( " ", rooms.Select( r => r.ToString( "0.0" ) ) )}; {crossed} of {legs} legs of routes cross one ({string.Join( ", ", who.Distinct().Take( 6 ) )})" );
	}

	static FileIndex current;

	/// <summary>The map from above, lit from the north-west: highest surface wins. North up, one pixel per 0.5 m.</summary>
	/// <summary>What the rain reaches: the picture of what is under the sky, by places known to be under a roof or not.</summary>
	static void CheckRoofs( MapEntry map, MapPlacements placements, Dictionary<string, Loaded> loaded, List<TerrainPatch> patches, Action<bool, string> expect )
	{
		var land = patches.SelectMany( p => p.Positions ).ToList();
		var min = land.Aggregate( Vector3.Min );
		var size = land.Aggregate( Vector3.Max ) - min;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var roofs = new MapRoofs( min.X, min.Y, size.X, size.Y, 0.5f * FmdlCoordinates.Scale );
		foreach ( var p in patches ) for ( int t = 0; t + 2 < p.Indices.Length; t += 3 ) roofs.Add( p.Positions[p.Indices[t]], p.Positions[p.Indices[t + 1]], p.Positions[p.Indices[t + 2]] );
		var bare = (float[])roofs.Metres.Clone();
		foreach ( var m in placements.Models )
			if ( !m.Distant && loaded.TryGetValue( m.Model, out var l ) && l.Look.Stops != MapStops.People )
				for ( int t = 0; t + 2 < l.Solid.Length; t += 3 ) roofs.Add( m.ToWorld( l.Solid[t] ), m.ToWorld( l.Solid[t + 1] ), m.ToWorld( l.Solid[t + 2] ) );
		float Over( Vector3 fox ) => roofs.At( FmdlCoordinates.Position( fox ) ) - fox.Y;
		float start = Over( map.Start ), boiler = Over( new Vector3( -136.5f, 24, -18 ) );
		int holes = bare.Count( h => h == MapRoofs.Nothing );
		expect( MathF.Abs( start ) < 1.5f && boiler > 2 && holes < bare.Length / 100,
			$"rain: {roofs.Width}x{roofs.Height} squares in {timer.ElapsedMilliseconds} ms, {holes} of the land without ground, {bare.Zip( roofs.Metres ).Count( h => h.Second > h.First + 1 )} built over; above the start {start:0.0} m, above the boiler room's floor {boiler:0.0} m" );
		if ( Env( "FMDL_OUT" ) is not { } folder ) return;
		float low = bare.Where( h => h != MapRoofs.Nothing ).Min(), high = roofs.Metres.Max();
		using var file = File.Create( Path.Combine( folder, "roofs.pgm" ) );
		file.Write( System.Text.Encoding.ASCII.GetBytes( $"P5\n{roofs.Width} {roofs.Height}\n255\n" ) );
		file.Write( roofs.Metres.Select( h => (byte)Math.Clamp( (h - low) / (high - low) * 255, 0, 255 ) ).ToArray() );
	}

	static void Draw( string path, MapLighting lighting, MapPlacements placements, Dictionary<string, Loaded> loaded, List<TerrainPatch> patches, TerrainPatch surroundings )
	{
		// MAP_VIEW=z,x,metres a pixel[,ceiling]: another middle (Fox), as by day, everything above the ceiling left out
		var view = Env( "MAP_VIEW" )?.Split( ',' ).Select( v => float.Parse( v, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray();
		float pixel = FmdlCoordinates.Scale * (view != null ? view[2] : 0.5f), ceiling = view?.Length > 3 ? view[3] * FmdlCoordinates.Scale : float.MaxValue;
		const int width = 1400, height = 1400;
		// Fox -Z (north) is s&box -X; east is s&box +Y
		var corner = new Vector2( -200, -450 ) * FmdlCoordinates.Scale;
		if ( view != null ) corner = new Vector2( view[0], view[1] ) * FmdlCoordinates.Scale - new Vector2( height, width ) * pixel / 2;
		else if ( patches.Count == 0 )
		{
			// Round what stands closest together
			var middle = placements.Models.Aggregate( Vector3.Zero, ( sum, m ) => sum + m.Position ) / placements.Models.Count;
			corner = new Vector2( middle.X, middle.Y ) - new Vector2( height, width ) * pixel / 2;
			Console.WriteLine( $"     the picture's corner is Fox z {corner.X / FmdlCoordinates.Scale:0}, x {corner.Y / FmdlCoordinates.Scale:0}" );
		}
		var depth = new float[width * height];
		var shade = new Vector3[width * height];
		var facing = new Vector3[width * height];
		Array.Fill( depth, float.MinValue );
		var sun = Vector3.Normalize( new Vector3( -0.5f, -0.5f, 0.8f ) );

		void Triangle( Vector3 a, Vector3 b, Vector3 c, Vector3 colour )
		{
			var n = Vector3.Cross( b - a, c - a );
			if ( n.Z <= 0 || MathF.Max( a.Z, MathF.Max( b.Z, c.Z ) ) > ceiling ) return;
			n = Vector3.Normalize( n );
			var lit = lighting.Night && view == null ? colour : colour * (0.35f + 0.65f * MathF.Max( 0, Vector3.Dot( n, sun ) ));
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
					facing[at] = n;
				}
		}

		void Patch( TerrainPatch p, Vector3 colour )
		{
			for ( int t = 0; t < p.Indices.Length; t += 3 ) Triangle( p.Positions[p.Indices[t]], p.Positions[p.Indices[t + 1]], p.Positions[p.Indices[t + 2]], colour );
		}
		if ( surroundings != null ) Patch( surroundings, new Vector3( 0.35f, 0.45f, 0.35f ) );
		foreach ( var p in patches ) Patch( p, new Vector3( 0.5f, 0.6f, 0.4f ) );
		foreach ( var m in placements.Everything )
		{
			if ( !loaded.TryGetValue( m.Model, out var l ) ) continue;
			foreach ( var batch in l.Look.Parts.Select( p => p.Batch ) )
				for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
					Triangle( m.ToWorld( batch.Positions[batch.Indices[t]] ), m.ToWorld( batch.Positions[batch.Indices[t + 1]] ), m.ToWorld( batch.Positions[batch.Indices[t + 2]] ), m.Distant ? new Vector3( 0.4f, 0.5f, 0.8f ) : new Vector3( 0.9f, 0.85f, 0.75f ) );
		}
		float sea = (placements.SeaLevel ?? float.MinValue) * FmdlCoordinates.Scale;
		if ( lighting.Night && view == null )
			for ( int i = 0; i < shade.Length; i++ )
			{
				var light = lighting.Ambient * 2;
				var at = new Vector3( corner.X + (i / width + 0.5f) * pixel, corner.Y + (i % width + 0.5f) * pixel, depth[i] );
				foreach ( var lamp in placements.Lights ) light += Shine( lamp, at, facing[i] ) * lighting.LampExposure;
				var c = shade[i] * light;
				shade[i] = new Vector3( MathF.Pow( c.X / (1 + c.X), 0.45f ), MathF.Pow( c.Y / (1 + c.Y), 0.45f ), MathF.Pow( c.Z / (1 + c.Z), 0.45f ) );
			}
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

	/// <summary>A lamp's light on a surface as the map sets it up in s&amp;box, without shadows and with its colour only roughly.</summary>
	static Vector3 Shine( MapLight lamp, Vector3 at, Vector3 facing )
	{
		var to = FmdlCoordinates.Position( lamp.Position ) - at;
		float reach = lamp.OuterRange * FmdlCoordinates.Scale, square = to.LengthSquared();
		if ( square >= reach * reach ) return Vector3.Zero;
		to = Vector3.Normalize( to );
		float strength = lamp.Lumen / (4 * MathF.PI * MathF.PI) * MathF.Max( 0, Vector3.Dot( to, facing ) );
		if ( lamp.Spot )
		{
			float cos = -Vector3.Dot( to, FmdlCoordinates.Direction( lamp.Direction ) );
			float outer = MathF.Cos( lamp.OuterAngle * MathF.PI / 360 ), inner = MathF.Cos( lamp.InnerAngle * MathF.PI / 360 );
			strength *= Math.Clamp( (cos - outer) / MathF.Max( inner - outer, 0.001f ), 0, 1 );
		}
		float metres = MathF.Max( square / (FmdlCoordinates.Scale * FmdlCoordinates.Scale), 0.64f );
		strength *= 1 / metres - 1 / (lamp.OuterRange * lamp.OuterRange);
		float warm = Math.Clamp( (6500 - lamp.Temperature) / 4500, 0, 1 );
		return lamp.Color * MathF.Max( 0, strength ) * new Vector3( 1 + warm, 1, 1 - 0.8f * warm );
	}

	static void CheckLights( MapEntry map, MapPlacements placements, Dictionary<string, Loaded> loaded, Action<bool, string> expect )
	{
		var lights = placements.Lights;
		int spots = lights.Count( l => l.Spot ), shadows = lights.Count( l => l.CastsShadow );
		var bad = lights.Where( l => !(l.OuterRange > 0 && l.Lumen > 0 && l.Temperature >= 1000 && l.Color.Length() > 0 && float.IsFinite( l.Position.Length() ))
			|| (l.Spot && !(l.OuterAngle > 0 && l.OuterAngle <= 180 && l.InnerAngle <= l.OuterAngle && MathF.Abs( l.Direction.Length() - 1 ) < 0.01f)) ).ToList();
		expect( lights.Count > 0 && bad.Count == 0, $"{lights.Count} lights, {spots} of them spots, {shadows} with shadows; {bad.Count} make no sense {string.Join( ", ", bad.Take( 4 ).Select( l => l.Name ) )}" );
		expect( !lights.Any( l => map.CutsceneLights.Any( c => l.Name.StartsWith( c, StringComparison.Ordinal ) ) ) && lights.Select( l => l.Name ).Distinct().Count() == lights.Count, "no cutscene light, none twice" );

		// A burning lamp should have a light at it: within 2 m of the box of what it draws
		var lamps = placements.Everything.Where( m => m.Lit && loaded.ContainsKey( m.Model ) && loaded[m.Model].Look.Parts.Count > 0 ).ToList();
		int alone = lamps.Count( m => !lights.Any( l =>
		{
			var look = loaded[m.Model].Look;
			var local = Vector3.Transform( FmdlCoordinates.Position( l.Position ) - m.Position, Quaternion.Conjugate( m.Rotation ) ) / m.Scale;
			return Vector3.Distance( local, Vector3.Clamp( local, look.Min, look.Max ) ) < 2 * FmdlCoordinates.Scale;
		} ) );
		if ( !map.Filmed ) expect( map.Location != "gntn" || lamps.Count > 100 && alone * 10 < lamps.Count, $"{lamps.Count} lamps burn, {alone} of them without a light of their own; {spots - lights.Count( l => l.Spot && l.Direction.Y < 0 )} spots point upwards" );
	}

	/// <summary>What breaks or is switched: every kind read with its broken look, its lights and switches found, the tower's pieces in place.</summary>
	static void CheckFixtures( PackageIndex packages, MapPlacements placements, TextureLibrary textures, Dictionary<string, Loaded> loaded, Action<bool, string> expect )
	{
		var kinds = new Dictionary<MapFixtureKind, MapFixtureModel>();
		var bad = new List<string>();
		var noTexture = new HashSet<string>();
		foreach ( var group in placements.Fixtures.GroupBy( f => f.Kind ) )
		{
			string name = Path.GetFileNameWithoutExtension( group.Key.Model );
			MapFixtureModel model;
			try { model = MapFixtureModel.Read( group.Key, packages, FoxMountNames ); }
			catch ( Exception e )
			{
				bad.Add( $"{name}: {e.Message}" );
				continue;
			}
			kinds[group.Key] = model;
			var off = model.Looks[0][0];
			var broken = model.Looks[2];
			foreach ( var look in model.Looks )
				foreach ( var part in ( look ?? new List<MapModel>() ).SelectMany( l => l.Parts ) )
					foreach ( var texture in new[] { part.Batch.Surface.Color, part.Batch.Surface.Normal, part.Batch.Surface.Specular } )
						if ( texture != null && textures.Find( texture, model.Package ) == null ) noTexture.Add( $"{name}: {texture}" );
			var one = group.First();
			if ( off.TriangleCount == 0 || model.Solid.Count == 0 ) bad.Add( $"{name}: nothing drawn or solid" );
			if ( group.Key.Breaks && broken.Count > 0 && broken.Sum( b => b.TriangleCount ) == 0 ) bad.Add( $"{name}: broken it is empty" );
			// Broken, it shouldn't stand anywhere it didn't
			if ( broken.Any( b => b.Parts.Count > 0 && ( Vector3.Min( b.Min - model.Min, model.Max - b.Max ) is var d && MathF.Min( d.X, MathF.Min( d.Y, d.Z ) ) < -80 ) ) ) bad.Add( $"{name}: broken it is somewhere else" );
			Console.WriteLine( $"     {group.Count(),3} {name}: {( one.ExplosionsOnly ? "explosions" : "any hit" )}{( one.Vehicles ? ", vehicles" : "" )}, life {one.Life}, blast {one.Blast.Damage}/{one.Blast.Metres} m; {off.TriangleCount} triangles"
				+ $"{( model.Looks[1] is { } on ? $", on {on.Sum( l => l.TriangleCount )}" : "" )}, broken {( !group.Key.Breaks ? "never" : broken.Count == 0 ? "gone" : broken.Sum( l => l.TriangleCount ).ToString() )}; stops {model.Stops}{( model.SolidAsDrawn ? " as drawn" : "" )}, solid {model.Solid.Sum( x => x.Materials.Length )} then {model.BrokenSolid.Sum( x => x.Materials.Length )}; "
				+ $"effect {group.Key.Effect} at {string.Join( " ", model.EffectPoints.Select( p => $"({p.X:0},{p.Y:0},{p.Z:0})" ) )}, box {model.Min:0} to {model.Max:0}{( group.Key.Smoke != null ? ", smokes" : "" )}{( model.Pieces.Count > 0 ? $", {model.Pieces.Count} pieces" : "" )}" );

			if ( model.Pieces.Count == 0 ) continue;
			int outside = 0, lifeless = 0;
			var (min, max) = (new Vector3( float.MaxValue ), new Vector3( float.MinValue ));
			foreach ( var piece in model.Pieces )
			{
				if ( piece.Hull.Count < 4 || piece.Mass <= 1 ) lifeless++;
				foreach ( var batch in piece.Look.Batches )
					foreach ( var p in batch.Positions )
					{
						var at = Vector3.Transform( p, piece.Rotation ) + piece.Position;
						min = Vector3.Min( min, at );
						max = Vector3.Max( max, at );
						if ( Vector3.Distance( at, Vector3.Clamp( at, model.Min, model.Max ) ) > 4 ) outside++;
					}
			}
			var gap = Vector3.Max( Vector3.Abs( min - model.Min ), Vector3.Abs( max - model.Max ) );
			expect( outside == 0 && lifeless == 0 && gap.X < 12 && gap.Y < 12 && gap.Z < 60, $"{name}'s {model.Pieces.Count} pieces fill the box of the whole ({gap:0} in off, the stump stays), {outside} corners outside, {lifeless} without a body; {model.Pieces.Sum( p => p.Mass ):0} kg" );
		}
		expect( bad.Count == 0 && noTexture.Count == 0, $"{placements.Fixtures.Count} things that break or switch, of {kinds.Count} kinds; {bad.Count} wrong {string.Join( "; ", bad.Take( 6 ) )}; {noTexture.Count} textures not found {string.Join( ", ", noTexture.Take( 4 ) )}" );

		var lights = placements.Lights.Where( l => l.Name != null ).Select( l => l.Name ).ToHashSet();
		var owned = placements.Fixtures.SelectMany( f => f.Lights.Distinct() ).ToList();
		if ( lights.Count > 0 ) Console.WriteLine( $"     {owned.Distinct().Count( lights.Contains )} of {lights.Count} lights belong to a lamp, {owned.GroupBy( l => l ).Count( g => g.Count() > 1 )} to several; {owned.Distinct().Count( l => !lights.Contains( l ) )} named lights don't burn; most to one lamp: {string.Join( ", ", placements.Fixtures.OrderByDescending( f => f.Lights.Count ).Take( 3 ).Select( f => $"{f.Name} {f.Lights.Count}" ) )}" );
		foreach ( var s in placements.Fixtures.Where( f => f.IsSwitch ) )
		{
			var lamps = s.Switches.Select( n => placements.Fixtures.Where( f => f.Name == n ).ToList() ).ToList();
			expect( lamps.All( l => l.Count == 1 ), $"switch {s.Name} ({( s.Lit ? "on" : "off" )}) works {lamps.Count( l => l.Count == 1 )} of its {s.Switches.Count} lamps, with {lamps.SelectMany( l => l ).SelectMany( l => l.Lights ).Distinct().Count( lights.Contains )} lights" );
		}
		// Every lamp must be open to shots from somewhere: rays from a metre and a half out all round, stopped by nothing before its own box
		int hidden = 0, inwards = 0;
		var hiddenNames = new List<string>();
		foreach ( var lamp in placements.Fixtures.Where( f => f.Kind.Lamp && f.Kind.Breaks ) )
		{
			var model = kinds[lamp.Kind];
			if ( model.SolidAsDrawn )
				foreach ( var box in model.Solid )
					for ( int i = 0; i < box.Indices.Length; i += 3 )
						if ( Vector3.Dot( Vector3.Cross( box.Points[box.Indices[i + 1]] - box.Points[box.Indices[i]], box.Points[box.Indices[i + 2]] - box.Points[box.Indices[i]] ), box.Points[box.Indices[i]] - ( model.Min + model.Max ) / 2 ) <= 0 ) inwards++;
			var centre = lamp.ToWorld( ( model.Min + model.Max ) / 2 );
			var near = placements.Models.Where( m => !m.Distant && loaded.TryGetValue( m.Model, out var l ) && l.Solid.Length > 0 && NearBox( m, l.Look, centre, 200 ) ).SelectMany( m => loaded[m.Model].Solid.Select( m.ToWorld ) ).ToArray();
			int open = 0;
			for ( int i = 0; i < 60; i++ )
			{
				// Evenly spread directions
				float z = 1 - ( i + 0.5f ) / 30, round = i * 2.39996f, r = MathF.Sqrt( 1 - z * z );
				var way = new Vector3( r * MathF.Cos( round ), r * MathF.Sin( round ), z );
				float own = model.Solid.SelectMany( s => s.Indices.Select( k => lamp.ToWorld( s.Points[k] ) ) ).Chunk( 3 ).Select( t => HitAt( centre + way * 60, -way, t[0], t[1], t[2] ) ).DefaultIfEmpty( 999 ).Min();
				bool blocked = own > 80;
				for ( int t = 0; t < near.Length && !blocked; t += 3 ) blocked = HitAt( centre + way * 60, -way, near[t], near[t + 1], near[t + 2] ) < own;
				if ( !blocked ) open++;
			}
			if ( open > 5 ) continue;
			hidden++;
			hiddenNames.Add( $"{lamp.Name} {open}/60" );
		}
		expect( hidden == 0 && inwards == 0, $"every lamp can be hit; {hidden} hardly: {string.Join( ", ", hiddenNames.Take( 6 ) )}; {inwards} box sides inside out" );

		// Things standing on something that falls
		foreach ( var tower in placements.Fixtures.Where( f => f.Kind.Fragments ) )
		{
			var model = kinds[tower.Kind];
			var on = placements.Everything.Where( m => m != tower && Vector3.Transform( m.Position - tower.Position, Quaternion.Conjugate( tower.Rotation ) ) is var p && p.X > model.Min.X - 8 && p.Y > model.Min.Y - 8 && p.X < model.Max.X + 8 && p.Y < model.Max.Y + 8 && p.Z > 40 && p.Z < model.Max.Z + 80 ).ToList();
			Console.WriteLine( $"     on {tower.Name}: {string.Join( ", ", on.Select( m => $"{Path.GetFileNameWithoutExtension( m.Model )} ({m.Class}) {( m.Position - tower.Position ).Z:0} up" ) )}" );
		}
	}

	/// <summary>Every event the doors and switches post is in the game's banks and decodes; what goes on till told to end is only the gate's rumble and the generator's hum.</summary>
	static void CheckDoorSounds( MapPlacements placements, Action<bool, string> expect )
	{
		var library = SoundLibrary.Build( TppSounds.Sources( current ) );
		var player = new WwiseEventPlayer( library );
		using var stream = File.OpenRead( Path.Combine( Program.GameDir( "gz" ), VoiceLines.Executable( true ) ) );
		var books = new WwiseCodebooks( WwiseCodebooks.Find( stream, out _ ) );
		int events = 0, silent = 0, undecoded = 0;
		var kinds = placements.Fixtures.Where( f => f.Door != null ).GroupBy( f => f.Door.Sound ).ToList();
		foreach ( var name in kinds.SelectMany( k => MapSounds.Of( k.Key ) ).Concat( new[] { MapSounds.Picking, MapSounds.Unlock, MapSounds.Switch, MapSounds.PowerOn, MapSounds.PowerOff } ).Distinct() )
		{
			uint id = WwiseBank.Fnv1Lower( name );
			var plays = player.All( id );
			events++;
			if ( plays.Count == 0 ) silent++;
			foreach ( var wem in plays.Select( p => p.Wem ).Distinct() )
				if ( library.ReadWem( wem ) is not { } bytes || WwiseAudio.Decode( bytes, name, books, 1, out _ ) == null ) undecoded++;
			var endless = MapSounds.Endless( library, id, plays );
			if ( endless.Count > 0 ) Console.WriteLine( $"     {name}: {string.Join( ", ", plays.Where( p => endless.Contains( p.Sound ) ).Select( p => $"{p.Wem} goes on{( MapSounds.Envelope( library, id, p.Sound ) is { StopAt: >= 0 } e ? $" until {e.StopAt} s" : "" )}" ) )}" );
		}
		expect( silent == 0 && undecoded == 0, $"door sounds {string.Join( ", ", kinds.Select( k => $"{k.Key} {k.Count()}" ) )}: {events} events, {silent} silent, {undecoded} sounds not decoded" );
	}

	/// <summary>Doors: a flat leaf from its hinge along +Y, with room to swing (or along -Y, to slide).</summary>
	static void CheckDoors( MapPlacements placements, Dictionary<string, Loaded> loaded, Action<bool, string> expect )
	{
		var doors = placements.Fixtures.Where( f => f.Door != null ).ToList();
		int odd = 0, stuck = 0;
		foreach ( var door in doors )
		{
			var l = loaded[door.Model];
			var (min, max) = (l.Look.Min, l.Look.Max);
			if ( l.Solid.Length == 0 || max.X - min.X > 30 || max.Y - min.Y < 40 || (door.Door.Slides ? max.Y : MathF.Min( -min.Y, max.Y )) > 4 || max.Z - min.Z < 60 ) odd++;
			var near = Around( placements, loaded, door.Position, 400 );
			// Rays across the leaf's height from near the hinge to its end, as the door itself looks before it opens
			float end = max.Y > -min.Y ? max.Y : min.Y;
			bool Free( float degrees ) => new[] { 0.3f, 0.6f, 0.85f }.All( up => Clear( near, door, Turned( new Vector3( 0, end * 0.3f, min.Z + (max.Z - min.Z) * up ), degrees ), Turned( new Vector3( 0, end * 0.95f, min.Z + (max.Z - min.Z) * up ), degrees ) ) );
			string room;
			if ( door.Door.Slides )
			{
				bool Slid( float by ) => new[] { 0.3f, 0.6f, 0.85f }.All( up => Clear( near, door, new Vector3( (min.X + max.X) / 2, min.Y + by + 4, min.Z + (max.Z - min.Z) * up ), new Vector3( (min.X + max.X) / 2, max.Y + by - 4, min.Z + (max.Z - min.Z) * up ) ) );
				float length = max.Y - min.Y;
				room = $"slides {length:0} in; room towards +Y {Slid( length )}, towards -Y {Slid( -length )}, shut {Slid( 0 )}";
				if ( !Slid( -length ) ) stuck++;
			}
			else
			{
				bool left = Free( 45 ) && Free( 90 ), right = Free( -45 ) && Free( -90 );
				room = $"swings {(left ? "+90" : "")} {(right ? "-90" : "")}, shut {Free( 0 )}";
				if ( !left && !right ) stuck++;
			}
			Console.WriteLine( $"     door {door.Door.Id} {Path.GetFileNameWithoutExtension( door.Model )} {(door.Door.Locked ? "locked" : "")} {(door.Door.Remote ? "by switch" : "")} box {min:0} to {max:0}, stops {l.Look.Stops}: {room}" );
		}
		var gates = placements.Fixtures.Where( f => f.Opens != null ).ToList();
		expect( doors.Count > 0 && odd == 0 && stuck == 0 && gates.Count == doors.Count( d => d.Door.Remote ), $"{doors.Count} doors, {doors.Count( d => d.Door.Locked )} locked, {gates.Count} worked by a switch; {odd} not a leaf on its hinge, {stuck} with no room to open" );
	}

	static Vector3 Turned( Vector3 point, float degrees ) => Vector3.Transform( point, Quaternion.CreateFromAxisAngle( Vector3.UnitZ, degrees * MathF.PI / 180 ) );

	/// <summary>The solid triangles of everything standing within a distance.</summary>
	static Vector3[] Around( MapPlacements placements, Dictionary<string, Loaded> loaded, Vector3 point, float distance ) =>
		placements.Everything.Where( m => !m.Distant && !(m is MapFixture { Door: { } }) && loaded.TryGetValue( m.Model, out var l ) && l.Solid.Length > 0 && l.Look.Stops != MapStops.Shots && NearBox( m, l.Look, point, distance ) )
			.SelectMany( m => loaded[m.Model].Solid.Select( m.ToWorld ) ).ToArray();

	static bool Clear( Vector3[] triangles, MapPlacement space, Vector3 from, Vector3 to )
	{
		(from, to) = (space.ToWorld( from ), space.ToWorld( to ));
		float length = Vector3.Distance( from, to );
		var way = (to - from) / length;
		for ( int t = 0; t < triangles.Length; t += 3 ) if ( HitAt( from, way, triangles[t], triangles[t + 1], triangles[t + 2] ) < length ) return false;
		return true;
	}

	/// <summary>MAP_ROUTES: which of a mission's lists of routes suits its soldiers best.</summary>
	static void TryRoutes( PackageIndex packages, FoxDataNames strings, MapEntry map, MapPlacements placements )
	{
		var routes = RouteFile.Read( packages.ReadMemory( packages.TryGet( map.Routes, out var file ) ? file : null ).Span );
		if ( !packages.TryGetPackage( map.MissionSets[0].Package, out var package ) ) return;
		foreach ( var one in package.Files.Where( f => f.Extension == "fox2" ) )
			foreach ( var set in FoxDataSet.Read( packages.ReadMemory( one ).Span, strings ).OfClass( "TppRouteSet" ) )
			{
				var soldiers = placements.Soldiers.Select( s => new MapSoldier { Name = s.Name, Position = s.Position, Yaw = s.Yaw } ).ToList();
				var ids = set.GetStrings( "routeIds" );
				MapRouting.Assign( soldiers, ids, routes );
				var on = soldiers.Where( s => s.Route != null ).ToList();
				Console.WriteLine( $"     routes {map.Id} {Path.GetFileName( one.Path )} {set.Name}: {on.Count} of {soldiers.Count} on {ids.Count} routes, {on.Select( s => Vector3.Distance( s.Route[s.Start].Position, s.Position ) / FmdlCoordinates.Scale ).DefaultIfEmpty( 0 ).Average():0.0} m off; not {string.Join( " ", soldiers.Where( s => s.Route == null ).Select( s => s.Name ).Take( 30 ) )}" );
			}
	}

	/// <summary>Soldiers: each on his route, every point of it above something to stand on, and what he walks through on the way.</summary>
	static void CheckSoldiers( MapPlacements placements, Dictionary<string, Loaded> loaded, TerrainMesh ground, Action<bool, string> expect )
	{
		int floating = 0, points = 0, blocked = 0, legs = 0;
		var used = new HashSet<string>();
		var doors = placements.Fixtures.Where( f => f.Door != null ).ToList();
		foreach ( var soldier in placements.Soldiers )
		{
			var route = soldier.Route ?? new List<MapRouteNode> { new MapRouteNode { Position = soldier.Position } };
			string start = soldier.Route == null ? "stands" : $"{soldier.RouteName} from {soldier.Start} of {route.Count}, {Vector3.Distance( route[soldier.Start].Position, soldier.Position ) / FmdlCoordinates.Scale:0.0} m off, turned {MathF.Abs( MathF.IEEERemainder( (route[soldier.Start].Stops.Count > 0 ? route[soldier.Start].Stops[0].Yaw : soldier.Yaw) - soldier.Yaw, 360 ) ):0}, {route.Sum( n => n.Stops.Count )} stops{(route.Any( n => n.Run ) ? ", runs" : "")}{(route.Any( n => n.Stops.Any( s => s.Forever ) ) ? ", stays" : "")}";
			for ( int n = 0; n < route.Count; n++ )
			{
				var here = route[n].Position;
				var next = route[(n + 1) % route.Count].Position;
				var near = Around( placements, loaded, here, MathF.Max( 60, Vector3.Distance( here, next ) ) );
				points++;
				float floor = float.MaxValue;
				for ( int t = 0; t < near.Length; t += 3 ) floor = MathF.Min( floor, HitAt( here + Vector3.UnitZ * 20, -Vector3.UnitZ, near[t], near[t + 1], near[t + 2] ) );
				if ( ground.HeightAt( here.Y / FmdlCoordinates.Scale, here.X / FmdlCoordinates.Scale ) is { } height ) floor = MathF.Min( floor, here.Z + 20 - height * FmdlCoordinates.Scale );
				if ( floor < 0 || floor > 60 ) { floating++; start += $"; point {n} floor {floor - 20:0}"; }
				// Knee and chest
				if ( route.Count == 1 || Vector3.Distance( here, next ) < 1 ) continue;
				legs++;
				foreach ( var door in doors ) if ( !Clear( loaded[door.Model].Solid.Select( door.ToWorld ).ToArray(), flat, here + Vector3.UnitZ * 45, next + Vector3.UnitZ * 45 ) ) used.Add( door.Door.Id );
				if ( !new[] { 25f, 45f }.All( up => Clear( near, flat, here + Vector3.UnitZ * up, next + Vector3.UnitZ * up ) ) ) blocked++;
			}
			Console.WriteLine( $"     soldier {soldier.Name} {soldier.Weapon}: {start}" );
		}
		int on = placements.Soldiers.Count( s => s.Route != null );
		expect( placements.Soldiers.Count > 0 && on * 10 >= placements.Soldiers.Count * 8 && floating * 50 < points, $"{placements.Soldiers.Count} soldiers, {on} on a route; {points} points, {floating} without a floor; {blocked} of {legs} legs not straight ahead; through the doors {string.Join( ", ", used )}" );
	}

	/// <summary>The mission's vehicles stand on something, and its guns are fixtures too.</summary>
	static HashSet<string> animals;

	/// <summary>That the catalogue has each kind of animal, and that it knows how to act.</summary>
	internal static void CheckAnimals( List<MapAnimals> herds, FileIndex index, PackageIndex packages, Action<bool, string> expect, FoxGame game = FoxGame.Tpp )
	{
		if ( herds.Count == 0 ) return;
		if ( animals == null )
		{
			var variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			var content = FoxContent.FromName( game == FoxGame.Survive ? "survive" : "tpp" );
			var dressing = new TableDressing( index, packages, variations, new TextureLibrary( index, packages ), SoldierTables.Read( index, new List<string>(), content ), content );
			animals = CharacterCatalog.Build( index, packages, null, dressing, content ).Recipes.Where( r => r.Group == "Animals" && AnimalProfiles.Find( MotionCatalog.SetFor( r, game )?.Name ) != null ).Select( r => r.Id.Substring( r.Id.LastIndexOf( '/' ) + 1 ) ).ToHashSet();
		}
		var missing = herds.Select( h => h.Model ).Distinct().Where( m => !animals.Contains( m ) ).ToList();
		expect( missing.Count == 0, $"{herds.Sum( h => h.Count )} animals of {herds.Select( h => h.Model ).Distinct().Count()} models; not in the catalogue: {( missing.Count == 0 ? "none" : string.Join( ", ", missing ) )}" );
	}

	static void CheckVehicles( MapPlacements placements, Dictionary<string, Loaded> loaded, TerrainMesh ground, Action<bool, string> expect )
	{
		int floating = 0;
		foreach ( var vehicle in placements.Vehicles )
		{
			var near = Around( placements, loaded, vehicle.Position, 100 );
			float floor = float.MaxValue;
			for ( int t = 0; t < near.Length; t += 3 ) floor = MathF.Min( floor, HitAt( vehicle.Position + Vector3.UnitZ * 40, -Vector3.UnitZ, near[t], near[t + 1], near[t + 2] ) );
			if ( ground?.HeightAt( vehicle.Position.Y / FmdlCoordinates.Scale, vehicle.Position.X / FmdlCoordinates.Scale ) is { } height ) floor = MathF.Min( floor, vehicle.Position.Z + 40 - height * FmdlCoordinates.Scale );
			bool gun = vehicle.Fixture != null;
			if ( !gun && (floor < 5 || floor > 100) ) floating++;
			var up = Vector3.Transform( Vector3.UnitZ, vehicle.Rotation );
			Console.WriteLine( $"     {vehicle.Id} at {vehicle.Position / FmdlCoordinates.Scale:0.0}, {floor - 40:0} in above what's under it, upright {up.Z:0.00}{( gun ? $", scale {vehicle.Fixture.Scale:0.00}" : "" )}" );
		}
		int guns = placements.Vehicles.Count( v => v.Fixture != null );
		expect( guns > 0 && placements.Vehicles.Count > guns && floating == 0 && placements.Vehicles.All( v => v.Fixture == null || placements.Fixtures.Contains( v.Fixture ) && Vector3.Distance( v.Fixture.Scale, Vector3.One ) < 0.01f ),
			$"{placements.Vehicles.Count - guns} vehicles, {floating} without a floor, and {guns} guns" );
	}

	/// <summary>Searchlights fall into their three parts with nothing lost, and those who work them can turn them to where they are to.</summary>
	static void CheckSearchlights( PackageIndex packages, MapEntry map, MapPlacements placements, Dictionary<string, Loaded> loaded, Action<bool, string> expect )
	{
		var lights = placements.Fixtures.Where( f => f.Searchlight != null ).ToList();
		var models = new Dictionary<MapFixtureKind, MapFixtureModel>();
		int lost = 0;
		foreach ( var kind in lights.Select( l => l.Kind ).Distinct() )
		{
			var model = models[kind] = MapFixtureModel.Read( kind, packages, FoxMountNames );
			for ( int look = 0; look < 3; look++ )
			{
				int whole = MapModel.Read( kind.Model, null, (MapLook)look, packages, FoxMountNames ).TriangleCount, parts = model.Joints.Sum( j => j.Looks[look].Sum( p => p.Batch.Indices.Count / 3 ) );
				if ( whole != parts || look < 2 && model.Joints.Any( j => j.Looks[look].Count == 0 ) ) lost++;
				Console.WriteLine( $"     {Path.GetFileNameWithoutExtension( kind.Model )} {(MapLook)look}: {whole} triangles, in parts {string.Join( " + ", model.Joints.Select( j => j.Looks[look].Sum( p => p.Batch.Indices.Count / 3 ) ) )}" );
			}
			Console.WriteLine( $"     joints at {string.Join( " ", model.Joints.Select( j => $"{j.Position:0.0}" ) )}, light {model.Front:0.0} from the last" );
		}
		foreach ( var light in lights )
		{
			var s = light.Searchlight;
			Console.WriteLine( $"     {light.Name} at {light.Position / FmdlCoordinates.Scale:0.0}: turns {s.Yaw}, up {s.Up}, down {s.Down}; sure {s.SureRange} m {s.SureAngle:0.0}, dim {s.DimRange} m {s.DimAngle:0.0}, from {s.Behind} m behind" );
		}
		int stops = 0, without = 0, places = 0, unreached = 0, hidden = 0;
		foreach ( var soldier in placements.Soldiers )
			foreach ( var node in soldier.Route ?? new List<MapRouteNode>() )
				foreach ( var stop in node.Stops.Where( t => t.Searchlight ) )
				{
					stops++;
					Vector3 Head( MapFixture l ) => l.Position + Vector3.Transform( models[l.Kind].Joints[2].Position, l.Rotation );
					var light = lights.OrderBy( l => Vector3.Distance( Head( l ), node.Position ) ).FirstOrDefault();
					float off = light == null ? float.MaxValue : Vector3.Distance( Head( light ), node.Position + Vector3.UnitZ * 40 ) / FmdlCoordinates.Scale;
					if ( off > 2.5f ) without++;
					string line = $"     {soldier.Name} works {light?.Name} {off:0.0} m off, {( stop.Forever ? "for good" : $"{stop.Seconds:0.0} s" )}:";
					foreach ( var point in stop.Sweep ?? new List<MapSweepPoint>() )
					{
						places++;
						var way = point.Position - Head( light );
						var local = Vector3.Transform( way, Quaternion.Conjugate( light.Rotation ) );
						float yaw = MathF.Atan2( local.Y, local.X ) * 180 / MathF.PI, pitch = MathF.Atan2( local.Z, new Vector2( local.X, local.Y ).Length() ) * 180 / MathF.PI;
						bool reached = MathF.Abs( yaw ) <= light.Searchlight.Yaw + 4 && pitch <= light.Searchlight.Up + 4 && pitch >= -light.Searchlight.Down - 4;
						if ( !reached ) unreached++;
						var near = Around( placements, loaded, Head( light ), way.Length() );
						bool clear = Clear( near, flat, Head( light ) + Vector3.Normalize( way ) * 30, Head( light ) + way * 0.95f );
						if ( !clear ) hidden++;
						line += $" ({yaw:0}, {pitch:0}, {way.Length() / FmdlCoordinates.Scale:0} m, {point.Seconds:0.0} s{( reached ? "" : ", out of reach" )}{( clear ? "" : ", hidden" )})";
					}
					Console.WriteLine( line );
				}
		expect( lights.Count > 0 && lost == 0 && without == 0 && unreached == 0 && (stops > 0 || !map.Lighting.Night), $"{lights.Count} searchlights, {lost} looks not whole in parts; {stops} soldiers' stops at one, {without} too far from it; {places} places to shine on, {unreached} it can't turn to, {hidden} behind something" );
	}

	static readonly MapPlacement flat = new MapPlacement();

	/// <summary>Whether a thing's drawn box comes within a distance of a point.</summary>
	static bool NearBox( MapPlacement thing, MapModel look, Vector3 point, float distance )
	{
		if ( look.Parts.Count == 0 ) return Vector3.Distance( thing.Position, point ) < distance;
		var local = Vector3.Transform( point - thing.Position, Quaternion.Conjugate( thing.Rotation ) ) / thing.Scale;
		return Vector3.Distance( local, Vector3.Clamp( local, look.Min, look.Max ) ) < distance;
	}

	/// <summary>How far along a ray a triangle is hit, from either side; huge when it isn't.</summary>
	static float HitAt( Vector3 from, Vector3 way, Vector3 a, Vector3 b, Vector3 c )
	{
		var (e, f) = (b - a, c - a);
		var p = Vector3.Cross( way, f );
		float d = Vector3.Dot( e, p );
		if ( MathF.Abs( d ) < 1e-6f ) return float.MaxValue;
		var s = from - a;
		float u = Vector3.Dot( s, p ) / d;
		var q = Vector3.Cross( s, e );
		float v = Vector3.Dot( way, q ) / d, t = Vector3.Dot( f, q ) / d;
		return u < 0 || v < 0 || u + v > 1 || t < 0 ? float.MaxValue : t;
	}

	static void Extract( string game, PackageIndex packages, FoxDataNames strings, string wanted )
	{
		var root = Env( "MAP_OUT" ) ?? throw new Exception( "MAP_OUT is needed" );
		if ( Path.GetFullPath( root ).StartsWith( Path.GetFullPath( Program.ProjectDir ), StringComparison.Ordinal ) ) throw new Exception( "MAP_OUT must be outside the project" );
		// Files on their own in the archives
		foreach ( var (path, location) in current.Named )
			if ( wanted.Contains( '.' ) && !wanted.EndsWith( "fpk" ) && !wanted.EndsWith( "fpkd" ) && path.EndsWith( wanted, StringComparison.OrdinalIgnoreCase ) )
			{
				var alone = Path.Combine( root, path.TrimStart( '/' ) );
				Directory.CreateDirectory( Path.GetDirectoryName( alone ) );
				File.WriteAllBytes( alone, location.Read() );
				Console.WriteLine( $"{game}: map: {path} to {root}" );
			}
		foreach ( var package in packages.Packages )
		{
			if ( package.Path == null || !package.Path.EndsWith( wanted, StringComparison.OrdinalIgnoreCase ) ) continue;
			int count = 0, sets = 0;
			foreach ( var file in package.Files )
			{
				var target = Path.Combine( root, file.Path.TrimStart( '/' ).Replace( '\t', '_' ) );
				Directory.CreateDirectory( Path.GetDirectoryName( target ) );
				var data = packages.Read( file );
				// Scripts in packages are stored scrambled
				File.WriteAllBytes( target, file.Extension == "lua" ? FpkFile.ReadScript( data, file.Path ) : data );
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
