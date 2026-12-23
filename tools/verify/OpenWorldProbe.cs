using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// The open worlds (MAP=afghanistan, MAP=africa): every block read as the game does it, a few at a time, with what they
/// hold, what is missing and how long it takes.
/// </summary>
static class OpenWorldProbe
{
	public static int Check( string game, MapEntry map, PackageIndex packages, FoxDataNames strings, FileIndex files )
	{
		int failures = 0;
		void Expect( bool ok, string what )
		{
			if ( !ok ) failures++;
			Console.WriteLine( $"{( ok ? "ok  " : "FAIL" )} {game}: map {map.Id}: {what}" );
		}

		var timer = Stopwatch.StartNew();
		var world = OpenWorld.Read( map, packages, strings );
		var bases = world.Blocks.Where( b => b.IsBase ).ToList();
		Expect( world.Blocks.Count > OpenWorld.FirstBase && bases.Count > 0 && world.Coarse != null, $"{world.Blocks.Count} blocks, {bases.Count} bases, {world.Far.Count} models for afar, the ground at {world.Coarse?.Width} x {world.Coarse?.Height}, in {timer.ElapsedMilliseconds} ms" );
		foreach ( var problem in world.Problems.Distinct().Take( 10 ) ) Console.WriteLine( $"     {problem}" );
		foreach ( var b in world.Blocks.Skip( OpenWorld.FirstBase ) ) Console.WriteLine( $"     {b.Number} {b.Name} base {b.IsBase}: {b.Cells.Count} squares from {b.Cells.Min( c => c.X )},{b.Cells.Min( c => c.Z )} to {b.Cells.Max( c => c.X )},{b.Cells.Max( c => c.Z )}" );

		var read = new ConcurrentDictionary<int, MapPlacements>();
		var slow = new ConcurrentBag<(long, string)>();
		timer.Restart();
		Parallel.ForEach( world.Blocks, new ParallelOptions { MaxDegreeOfParallelism = 8 }, block =>
		{
			var one = Stopwatch.StartNew();
			read[block.Number] = world.ReadBlock( block );
			slow.Add( (one.ElapsedMilliseconds, block.Name) );
		} );
		Console.WriteLine( $"     all blocks' lists read in {timer.ElapsedMilliseconds} ms; slowest {string.Join( ", ", slow.OrderByDescending( s => s.Item1 ).Take( 5 ).Select( s => $"{s.Item2} {s.Item1} ms" ) )}" );
		void Sum( string what, IEnumerable<MapPlacements> of )
		{
			var list = of.ToList();
			Console.WriteLine( $"     {what}: {list.Sum( p => p.Models.Count( m => m.Sway == null ) )} things, {list.Sum( p => p.Models.Count( m => m.Sway != null ) )} plants and stones, {list.Sum( p => p.Fixtures.Count )} fixtures (most {list.Max( p => p.Fixtures.Count )}), {list.Sum( p => p.Fixtures.Count( f => f.Door != null ) )} doors, {list.Sum( p => p.Decals.Count )} decals ({list.Sum( p => p.LostDecals )} lost), {list.Sum( p => p.Roads.Count )} roads, {list.Sum( p => p.Walls.Count )} walls, {list.Sum( p => p.Vehicles.Count )} vehicles" );
		}
		Sum( "squares", world.Blocks.Where( b => b.Number < OpenWorld.FirstBase ).Select( b => read[b.Number] ) );
		Sum( "bases", bases.Select( b => read[b.Number] ) );
		if ( world.Blocks.Any( b => b.Number >= OpenWorld.FirstBase && !b.IsBase ) ) Sum( "quarters", world.Blocks.Where( b => b.Number >= OpenWorld.FirstBase && !b.IsBase ).Select( b => read[b.Number] ) );
		foreach ( var group in read.Values.SelectMany( p => p.Problems ).GroupBy( p => p ).OrderByDescending( g => g.Count() ).Take( 12 ) ) Console.WriteLine( $"     {group.Count()} x {group.Key}" );
		foreach ( var group in read.Values.SelectMany( p => p.Models ).Where( m => m.Sway != null ).GroupBy( m => (Path.GetFileNameWithoutExtension( m.Model ), m.Sway.Reach) ).OrderByDescending( g => g.Count() ).Take( 45 ) ) Console.WriteLine( $"     plant {group.Count()} {group.Key}" );
		Console.WriteLine( $"     most plants on one block: {read.Values.Max( p => p.Models.Count( m => m.Sway != null ) )}, that stay in sight {read.Values.Max( p => p.Models.Count( m => m.Sway is { Reach: 0 } ) )}" );

		var roads = new ConcurrentBag<MapPlacements>();
		timer.Restart();
		Parallel.ForEach( world.Blocks.Take( OpenWorld.FirstBase ), new ParallelOptions { MaxDegreeOfParallelism = 8 }, block => roads.Add( world.ReadRoads( block ) ) );
		Sum( $"ground lists ({timer.ElapsedMilliseconds} ms)", roads );
		foreach ( var group in roads.SelectMany( p => p.Problems ).GroupBy( p => p ).OrderByDescending( g => g.Count() ).Take( 5 ) ) Console.WriteLine( $"     {group.Count()} x {group.Key}" );

		// Every model once
		timer.Restart();
		var all = read.Values.SelectMany( p => p.Everything ).GroupBy( m => m.Model, StringComparer.OrdinalIgnoreCase ).ToList();
		var bad = new ConcurrentBag<string>();
		var kept = new ConcurrentDictionary<string, MapModel>();
		Parallel.ForEach( all, new ParallelOptions { MaxDegreeOfParallelism = 8 }, copies =>
		{
			try { kept[copies.Key] = MapModel.Read( copies.Key, copies.First().Geom, MapLook.Off, packages, null, false ); }
			catch ( Exception e ) { bad.Add( $"{copies.Key}: {e.Message}" ); }
		} );
		foreach ( var b in bad.Take( 10 ) ) Console.WriteLine( $"     {b}" );
		Expect( bad.Count <= all.Count / 100, $"{all.Count} kinds of model, {bad.Count} not read, {kept.Values.Sum( m => (long)m.TriangleCount )} triangles, in {timer.ElapsedMilliseconds} ms" );

		// The fine ground against the coarse, over the whole world
		timer.Restart();
		float worst = 0;
		int tiles = 0;
		var off = new ConcurrentBag<float>();
		Parallel.For( 0, OpenWorld.Side * OpenWorld.Side, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
		{
			float x = OpenWorld.Edge + (i % OpenWorld.Side + 0.5f) * OpenWorld.Cell, z = OpenWorld.Edge + (i / OpenWorld.Side + 0.5f) * OpenWorld.Cell;
			if ( world.Ground.HeightAt( x, z ) is not { } fine || world.Coarse.Sample( x, z ) is not { } coarse ) return;
			off.Add( MathF.Abs( fine - coarse ) );
		} );
		tiles = off.Count;
		worst = off.Count > 0 ? off.Max() : 0;
		Expect( tiles == OpenWorld.Side * OpenWorld.Side && off.OrderBy( o => o ).ElementAt( tiles / 2 ) < 1, $"{tiles} tiles of ground, off the coarse one by {off.OrderBy( o => o ).ElementAt( tiles / 2 ):f2} m, at worst {worst:f1} m, in {timer.ElapsedMilliseconds} ms" );

		// Things against the ground: most stand on it
		var heights = world.Blocks.Take( OpenWorld.FirstBase ).SelectMany( b => read[b.Number].Models ).Where( m => m.Sway != null ).Where( ( _, i ) => i % 50 == 0 )
			.Select( m => (m, Ground: world.Ground.HeightAt( m.Position.Y / FmdlCoordinates.Scale, m.Position.X / FmdlCoordinates.Scale )) ).Where( p => p.Ground != null ).Select( p => MathF.Abs( p.m.Position.Z / FmdlCoordinates.Scale - p.Ground.Value ) ).OrderBy( d => d ).ToList();
		Expect( heights.Count > 0 && heights[heights.Count * 3 / 4] < 0.5f, $"trees stand on the ground (or on cliffs): {heights.Count} looked at, three in four within {( heights.Count > 0 ? heights[heights.Count * 3 / 4] : 0 ):f2} m" );

		foreach ( var group in world.Blocks.Take( OpenWorld.FirstBase ).SelectMany( b => read[b.Number].Models ).Where( m => m.Sway != null ).GroupBy( m => Path.GetFileNameWithoutExtension( m.Model ) ).OrderByDescending( g => g.Count() ).Take( 14 ) )
		{
			var up = group.Select( m => m.Position.Z / FmdlCoordinates.Scale - ( world.Ground.HeightAt( m.Position.Y / FmdlCoordinates.Scale, m.Position.X / FmdlCoordinates.Scale ) ?? 0 ) ).OrderBy( d => d ).ToList();
			Console.WriteLine( $"     over the ground: {group.Count()} {group.Key}: {up[up.Count / 20]:f1} {up[up.Count / 4]:f1} {up[up.Count / 2]:f1} {up[up.Count * 3 / 4]:f1} {up[up.Count * 19 / 20]:f1}" );
		}

		// What is built of it: the ground's pieces, grass apart from the rest, the pictures from above
		timer.Restart();
		int wrong = 0, patches = 0, pictures = 0;
		for ( int i = 0; i < OpenWorld.FirstBase; i += 37 )
		{
			var block = world.Blocks[i];
			foreach ( var (x, z) in block.Cells )
				foreach ( var patch in world.Ground.Patches( x, z ) )
				{
					patches++;
					const int Corners = (TerrainGrid.Cluster + 1) * (TerrainGrid.Cluster + 1);
					if ( patch.GroundIndices != TerrainGrid.Cluster * TerrainGrid.Cluster * 6 || patch.Indices.Take( patch.GroundIndices ).Max() != Corners - 1 || patch.GroundIndices >= patch.Indices.Length ) wrong++;
				}
			var far = world.FarGround( block );
			if ( far.Uvs.Any( u => u.X < 0 || u.Y < 0 || u.X > 1 || u.Y > 1 ) || far.Normals.Any( n => n.Z <= 0 ) ) wrong++;
			var (px, pz) = block.Cells[0];
			if ( world.PictureAt( px, pz ) is { } picture && files.TryGet( picture.Path, out _ ) ) pictures++;
		}
		Expect( wrong == 0 && pictures == ( OpenWorld.FirstBase + 36 ) / 37, $"{patches} pieces of ground, {wrong} wrong, {pictures} pictures from above, in {timer.ElapsedMilliseconds} ms" );
		timer.Restart();
		var grass = new ConcurrentBag<int>();
		Parallel.For( 0, OpenWorld.Side * OpenWorld.Side, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => grass.Add( world.ReadPlants( i % OpenWorld.Side, i / OpenWorld.Side ).Models.Count ) );
		Expect( grass.Sum() > 100000, $"{grass.Sum()} of grass and bushes, at most {grass.Max()} on a square, in {timer.ElapsedMilliseconds} ms" );
		if ( world.Ground.HeightAt( map.Start.X, map.Start.Z ) is { } height ) Console.WriteLine( $"     start {map.Start.X}, {map.Start.Z}: ground at {height:f1} m, nearest base {bases.OrderBy( b => b.DistanceTo( map.Start.X, map.Start.Z ) ).First().Name}" );
		// Places to start at: on a road, a little way off a base
		foreach ( var b in bases )
		{
			float cx = b.Cells.Average( c => OpenWorld.Edge + (c.X + 0.5f) * OpenWorld.Cell ), cz = b.Cells.Average( c => OpenWorld.Edge + (c.Z + 0.5f) * OpenWorld.Cell );
			var things = read[b.Number].Models.Where( m => m.Sway == null ).ToList();
			if ( things.Count > 0 ) (cx, cz) = (things.Average( m => m.Position.Y ) / FmdlCoordinates.Scale, things.Average( m => m.Position.X ) / FmdlCoordinates.Scale);
			var road = roads.Concat( read.Values ).SelectMany( p => p.Roads ).Where( r => r.Width > 3 ).SelectMany( r => r.Points ).Select( p => (P: p, D: MathF.Sqrt( (p.X - cx) * (p.X - cx) + (p.Z - cz) * (p.Z - cz) )) ).Where( p => p.D > 100 ).OrderBy( p => p.D ).FirstOrDefault();
			Console.WriteLine( $"     {b.Name}: middle {cx:f0}, {cz:f0}, {things.Count} things; road {road.P.X:f0}, {road.P.Z:f0} at {road.D:f0} m, facing {MathF.Atan2( cx - road.P.X, cz - road.P.Z ) * 180 / MathF.PI:f0}" );
		}
		return failures;
	}
}
