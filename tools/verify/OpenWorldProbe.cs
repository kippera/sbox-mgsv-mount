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
/// The open worlds (MAP=afghanistan, MAP=africa; Survive's with GAME=survive): every block read as the game does it, a few at a time, with what they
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
		var world = OpenWorld.Read( map, packages, strings, files );
		var bases = world.Blocks.Where( b => b.IsBase ).ToList();
		Expect( world.Blocks.Count > OpenWorld.FirstBase && bases.Count > 0 && world.Coarse != null, $"{world.Blocks.Count} blocks, {bases.Count} bases, {world.Far.Count} models for afar, the ground at {world.Coarse?.Width} x {world.Coarse?.Height}, in {timer.ElapsedMilliseconds} ms" );
		foreach ( var problem in world.Problems.Distinct().Take( 10 ) ) Console.WriteLine( $"     {problem}" );
		Console.WriteLine( $"     in the common package: {world.Common.Models.Count} things ({world.Common.Models.Count( m => m.Distant )} distant), {world.Common.Fixtures.Count} fixtures, {world.Common.Walls.Count} walls, hidden {world.Common.Hidden}: {string.Join( ", ", world.Common.Everything.GroupBy( m => Path.GetFileNameWithoutExtension( m.Model ) ).OrderByDescending( g => g.Count() ).Take( 60 ).Select( g => $"{g.Key} {g.Count()}{(g.Count() == 1 ? $" at {g.First().Position.Y / FmdlCoordinates.Scale:0},{g.First().Position.X / FmdlCoordinates.Scale:0}" : "")}" ) )}" );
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
		// What can be manned, of each kind, and no two in one place
		var manned = read.Values.SelectMany( p => p.Vehicles ).Where( v => v.Fixture != null ).ToList();
		int together = manned.Count( v => manned.Any( o => o != v && Vector3.Distance( o.Position, v.Position ) < 20 ) );
		Expect( manned.Any( v => v.Id == MapPlacements.Mortar ) && manned.Any( v => v.Id is MapPlacements.GunEast or MapPlacements.GunWest ),
			$"manned: {string.Join( ", ", manned.GroupBy( v => v.Id ).Select( g => $"{g.Count()} {g.Key}" ) )}; {together} within half a metre of another" );
		void Sum( string what, IEnumerable<MapPlacements> of )
		{
			var list = of.ToList();
			Console.WriteLine( $"     {what}: {list.Sum( p => p.Models.Count( m => m.Sway == null ) )} things, {list.Sum( p => p.Models.Count( m => m.Sway != null ) )} plants and stones, {list.Sum( p => p.Fixtures.Count )} fixtures (most {list.Max( p => p.Fixtures.Count )}), {list.Sum( p => p.Fixtures.Count( f => f.Door != null ) )} doors, {list.Sum( p => p.Decals.Count )} decals ({list.Sum( p => p.LostDecals )} lost), {list.Sum( p => p.Roads.Count )} roads, {list.Sum( p => p.Walls.Count )} walls, {list.Sum( p => p.Vehicles.Count )} vehicles" );
		}
		// What is in no block but always there: solid, in sight above the ground, and not there twice
		if ( world.Always.Count > 0 )
		{
			var standing = read.Values.SelectMany( p => p.Everything ).ToLookup( m => m.Model, StringComparer.OrdinalIgnoreCase );
			int soft = 0, open = 0, buried = 0, twice = 0, walls = 0;
			float highest = 0;
			foreach ( var kind in world.Always.GroupBy( m => m.Model ) )
			{
				var model = MapModel.Read( kind.Key, kind.First().Geom, MapLook.Off, packages, null, false );
				int hard = model.Solid.Sum( s => s.Materials.Length );
				// Mountains nobody gets to have a collision file with nothing in it
				bool empty = packages.TryGet( kind.First().Geom ?? "", out var geom ) && packages.ReadMemory( geom ).Length <= 128;
				foreach ( var thing in kind )
				{
					float above = model.Parts.SelectMany( p => p.Batch.Positions ).Select( p => thing.ToWorld( p ) / FmdlCoordinates.Scale ).Max( p => world.Ground.HeightAt( p.Y, p.X ) is { } land ? p.Z - land : float.MinValue );
					walls += hard;
					highest = MathF.Max( highest, above );
					if ( hard == 0 && !empty ) soft++;
					if ( empty ) open++;
					if ( above < 1 ) buried++;
					if ( standing[kind.Key].Any( o => Vector3.Distance( o.Position, thing.Position ) < 40 ) ) twice++;
				}
			}
			Expect( soft == 0 && buried == 0 && twice == 0 && world.Common.Fixtures.Count == 0, $"{world.Always.Count} things always there ({string.Join( ", ", world.Always.GroupBy( m => Path.GetFileNameWithoutExtension( m.Model ) ).Select( g => $"{g.Count()} {g.Key}" ) )}), {walls} solid triangles; {open} the game has nothing solid for, {soft} whose collision is lost, {buried} under the ground, {twice} there twice; the highest stands {highest:0} m out of it" );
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

		// Which techniques its models are drawn with, and what textures they name that can't be found
		if ( Environment.GetEnvironmentVariable( "MAP_LOOKS" ) is { Length: > 0 } looks )
		{
			var library = new TextureLibrary( files, packages );
			var known = FmdlNames.CreateDefault();
			var textureNames = files.Named.Where( n => n.Key.EndsWith( ".ftex" ) ).GroupBy( n => Hashing.HashFileNameWithExtension( n.Key ) ).ToDictionary( g => g.Key, g => g.First().Key );
			var rows = new List<(string Look, string Model, int Copies, string Detail)>();
			foreach ( var copies in all )
			{
				if ( !packages.TryGet( copies.Key, out var file ) ) continue;
				FmdlFile model;
				try { model = FmdlFile.Read( packages.ReadMemory( file ).Span, known ); } catch ( Exception ) { continue; }
				foreach ( var m in model.Meshes.Select( x => x.Material ).Distinct().Where( x => x >= 0 && x < model.Materials.Count ).Select( x => model.Materials[x] ) )
				{
					string State( FmdlMaterialTexture t )
					{
						var texture = model.Textures[t.Texture];
						return $"{t.Role ?? t.RoleHash.ToString( "x" )}{( library.Find( texture, file.Package ) == null ? " LOST" : "" )}";
					}
					rows.Add( ($"{m.Shader ?? m.ShaderHash.ToString( "x" )} / {m.Technique ?? m.TechniqueHash.ToString( "x" )}: {string.Join( ", ", m.Textures.Select( State ) )}", Path.GetFileNameWithoutExtension( copies.Key ), copies.Count(),
						$"{string.Join( ", ", m.Textures.Select( t => $"{t.Role}={Path.GetFileNameWithoutExtension( textureNames.GetValueOrDefault( model.Textures[t.Texture].PathHash, model.Textures[t.Texture].PathHash.ToString( "x" ) ) )}" ) )}; {string.Join( ", ", m.Parameters.Select( q => $"{q.Role}={q.Value}" ) )}") );
				}
			}
			foreach ( var look in rows.GroupBy( r => r.Look ).OrderByDescending( g => g.Sum( r => r.Copies ) ) )
				Console.WriteLine( $"     look {look.Sum( r => r.Copies )} of {look.Select( r => r.Model ).Distinct().Count()} kinds ({string.Join( ", ", look.Select( r => r.Model ).Distinct().Take( 4 ) )}): {look.Key}" );
			foreach ( var row in rows.Where( r => r.Model.Contains( looks ) ) ) Console.WriteLine( $"     {row.Model}: {row.Look} | {row.Detail}" );
			// A layer that is nearly white and drawn instead of the base colour is a wall painted white
			var means = new Dictionary<ulong, float[]>();
			float[] Mean( FmdlTexture texture, PackageInfo package )
			{
				if ( texture == null ) return null;
				if ( means.TryGetValue( texture.PathHash, out var mean ) ) return mean;
				if ( library.Find( texture, package ) is { } source && DdsDecoder.Decode( library.ToDds( source, 64, out _ ), out _, out _ ) is { } rgba )
				{
					mean = new float[4];
					for ( int i = 0; i < rgba.Length; i++ ) mean[i % 4] += rgba[i] * 4f / rgba.Length;
				}
				return means[texture.PathHash] = mean;
			}
			int layers = 0, white = 0;
			foreach ( var copies in all )
			{
				if ( !packages.TryGet( copies.Key, out var file ) ) continue;
				FmdlFile model;
				try { model = FmdlFile.Read( packages.ReadMemory( file ).Span, known ); } catch ( Exception ) { continue; }
				foreach ( var surface in model.Meshes.Select( m => PropSurface.Of( model, m ) ).Where( s => s.LayerMode == PropLayerMode.Blend ).GroupBy( s => s.Key ).Select( g => g.First() ) )
				{
					layers++;
					var layer = Mean( surface.Layer, file.Package );
					var mask = Mean( surface.LayerMask, file.Package );
					if ( layer == null || layer.Take( 3 ).Min() < 225 ) continue;
					float there = (mask == null ? 1 : mask[surface.MaskInBlue ? 2 : 0] / 255) * layer[3] / 255;
					if ( there > 0.1f ) white++;
					Console.WriteLine( $"     white layer {there:p0} (red {mask?[0]:0}, blue {mask?[2]:0}, layer alpha {layer[3]:0}): {copies.Count()} {Path.GetFileNameWithoutExtension( copies.Key )} {surface.Technique}" );
				}
			}
			Expect( white == 0, $"{layers} surfaces with a layer in place of their colour, {white} painted white by it" );
		}

		if ( Environment.GetEnvironmentVariable( "MAP_WATER" ) is { Length: > 0 } )
		{
			var wet = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var set in packages.WithExtension( "fox2" ).Where( f => f.Path.Contains( $"/location/{map.Location}/" ) ).GroupBy( f => f.Path ).Select( g => FoxDataSet.Read( packages.ReadMemory( g.First() ).Span, strings ) ) )
			{
				foreach ( var river in set.OfClass( "TppPrimRiverModel" ) ) Console.WriteLine( $"     river {river.GetString( "primRiverGroupName" )} raise {river.GetValue( "raise", 0f )} blend {river.GetValue( "depthBlendLength", 0f )} visible {river.GetValue( "visibility", true )} models {river.Get( "staticModels" )?.Count}: {string.Join( ", ", river.Get( "staticModels" )?.Values.OfType<FoxDataEntityLink>().Where( l => set.TryGetEntity( l.Handle, out _ ) ).Select( l => { set.TryGetEntity( l.Handle, out var it ); wet.Add( it.GetString( "modelFile" ) ?? "" ); return $"{it.ClassName} {it.Name} {Path.GetFileNameWithoutExtension( it.GetString( "modelFile" ) )} visible {it.GetValue( "isVisible", true )} placed {read.Values.Count( r => r.Everything.Any( m => string.Equals( m.Model, it.GetString( "modelFile" ), StringComparison.OrdinalIgnoreCase ) ) )}"; } ) )}" );
			}
			var waterNames = FmdlNames.CreateDefault();
			var textureNames = files.Named.Where( n => n.Key.EndsWith( ".ftex" ) ).GroupBy( n => Hashing.HashFileNameWithExtension( n.Key ) ).ToDictionary( g => g.Key, g => g.First().Key );
			foreach ( var copies in all ) if ( System.Text.RegularExpressions.Regex.IsMatch( Path.GetFileNameWithoutExtension( copies.Key ), "rivr|wtr|watr|swmp|pddl|lake|oill|strm" ) ) { Console.WriteLine( $"     placed {copies.Count()} {Path.GetFileNameWithoutExtension( copies.Key )}" ); wet.Add( copies.Key ); }
			foreach ( var one in wet )
			{
				if ( !packages.TryGet( one, out var file ) ) continue;
				var model = FmdlFile.Read( packages.ReadMemory( file ).Span, waterNames );
				foreach ( var m in model.Materials ) Console.WriteLine( $"     water {Path.GetFileNameWithoutExtension( one )}: {m.Name} {m.Technique} {m.Shader}; {string.Join( ", ", m.Textures.Select( t => $"{t.Role}={textureNames.GetValueOrDefault( model.Textures[t.Texture].PathHash, $"{model.Textures[t.Texture].PathHash:x}" )}" ) )}; {string.Join( ", ", m.Parameters.Select( q => $"{q.Role}={q.Value}" ) )}" );
			}
		}

		// Its water: some of every pool lies over the ground
		var pools = read.Values.SelectMany( p => p.Models ).Where( m => m.Water > 0 ).ToList();
		float Wet( MapPlacement pool )
		{
			int over = 0, points = 0;
			foreach ( var part in MapModel.Read( pool.Model, null, MapLook.Off, packages, null, false ).Parts )
				foreach ( var point in part.Batch.Indices.Chunk( 3 ).SelectMany( t => new[] { (1f, 1f, 1f), (6f, 1f, 1f), (1f, 6f, 1f), (1f, 1f, 6f), (1f, 4f, 4f), (4f, 1f, 4f), (4f, 4f, 1f) }.Select( w =>
					pool.ToWorld( (part.Batch.Positions[t[0]] * w.Item1 + part.Batch.Positions[t[1]] * w.Item2 + part.Batch.Positions[t[2]] * w.Item3) / (w.Item1 + w.Item2 + w.Item3) ) ) ) )
				{
					points++;
					if ( point.Z / FmdlCoordinates.Scale > ( world.Ground.HeightAt( point.Y / FmdlCoordinates.Scale, point.X / FmdlCoordinates.Scale ) ?? 0 ) ) over++;
				}
			return points == 0 ? 0 : (float)over / points;
		}
		var wetness = pools.ConvertAll( Wet );
		Expect( pools.Count > 0 && wetness.Count( w => w <= 0.05f ) <= Math.Max( pools.Count / 10, 2 ), $"{pools.Count} pieces of water of {pools.Select( p => p.Model ).Distinct().Count()} kinds, over the ground by {wetness.Average():p0} of them, {wetness.Count( w => w <= 0.05f )} hardly at all: {string.Join( ", ", pools.Zip( wetness ).Where( p => p.Second <= 0.05f ).GroupBy( p => Path.GetFileNameWithoutExtension( p.First.Model ) ).Select( g => $"{g.Key} {g.Count()}" ) )}" );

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

		// Where fine ground ends, what is made from the coarse one meets it: no step over the edge steeper than those beside it
		if ( map.Partial )
		{
			int own = 0, edges = 0, steps = 0;
			for ( int row = 0; row < OpenWorld.Side; row++ )
				for ( int column = 0; column < OpenWorld.Side; column++ )
				{
					if ( !world.HasFine( column, row ) ) continue;
					own++;
					foreach ( var (dc, dr) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) } )
					{
						if ( column + dc < 0 || row + dr < 0 || column + dc >= OpenWorld.Side || row + dr >= OpenWorld.Side || world.HasFine( column + dc, row + dr ) ) continue;
						for ( int i = 1; i < 64; i += 3 )
						{
							// Four heights in line over the edge
							float at = 2 * i, edgeX = OpenWorld.Edge + (column + (dc > 0 ? 1 : 0)) * OpenWorld.Cell, edgeZ = OpenWorld.Edge + (row + (dr > 0 ? 1 : 0)) * OpenWorld.Cell;
							float H( float off ) => (dc != 0 ? world.Ground.HeightAt( edgeX + off, edgeZ + at ) : world.Ground.HeightAt( edgeX + at, edgeZ + off )) ?? 0;
							float before = MathF.Abs( H( -2 ) - H( -4 ) ), over = MathF.Abs( H( 0 ) - H( -2 ) ), after = MathF.Abs( H( 4 ) - H( 2 ) );
							edges++;
							if ( over > MathF.Max( before, after ) + 1.5f ) steps++;
						}
					}
				}
			Expect( own > 0 && steps * 50 <= edges, $"{own} squares with fine ground of their own; {steps} steps in {edges} places along their outer edge" );
		}

		// Things against the ground: most stand on it
		var heights = world.Blocks.Take( OpenWorld.FirstBase ).SelectMany( b => read[b.Number].Models ).Where( m => m.Sway != null ).Where( ( _, i ) => i % 50 == 0 )
			.Select( m => (m, Ground: world.Ground.HeightAt( m.Position.Y / FmdlCoordinates.Scale, m.Position.X / FmdlCoordinates.Scale )) ).Where( p => p.Ground != null ).Select( p => MathF.Abs( p.m.Position.Z / FmdlCoordinates.Scale - p.Ground.Value ) ).OrderBy( d => d ).ToList();
		Expect( heights.Count > 0 && heights[heights.Count * 3 / 4] < 0.5f, $"trees stand on the ground (or on cliffs): {heights.Count} looked at, three in four within {( heights.Count > 0 ? heights[heights.Count * 3 / 4] : 0 ):f2} m" );

		foreach ( var group in world.Blocks.Take( OpenWorld.FirstBase ).SelectMany( b => read[b.Number].Models ).Where( m => m.Sway != null ).GroupBy( m => Path.GetFileNameWithoutExtension( m.Model ) ).OrderByDescending( g => g.Count() ).Take( 14 ) )
		{
			var up = group.Select( m => m.Position.Z / FmdlCoordinates.Scale - ( world.Ground.HeightAt( m.Position.Y / FmdlCoordinates.Scale, m.Position.X / FmdlCoordinates.Scale ) ?? 0 ) ).OrderBy( d => d ).ToList();
			Console.WriteLine( $"     over the ground: {group.Count()} {group.Key}: {up[up.Count / 20]:f1} {up[up.Count / 4]:f1} {up[up.Count / 2]:f1} {up[up.Count * 3 / 4]:f1} {up[up.Count * 19 / 20]:f1}" );
		}

		// Its people. Survive's lands have none
		if ( map.Mission != null ) CheckPeople();
		void CheckPeople()
		{
		var steps = world.Soldiers.SelectMany( s => s.Route ).Distinct().Select( n => n.Position ).ToList();
		var over = steps.Select( p => p.Z / FmdlCoordinates.Scale - ( world.Ground.HeightAt( p.Y / FmdlCoordinates.Scale, p.X / FmdlCoordinates.Scale ) ?? 0 ) ).OrderBy( h => h ).ToList();
		Expect( world.Soldiers.Count > 100 && world.Camps.All( c => c.Outfit != null ) && over[over.Count / 20] > -1 && over[over.Count / 2] < 1.5f, $"{world.Soldiers.Count} soldiers at {world.Camps.Count} places, {world.Left} left out, {steps.Count} points on their routes, over the ground by {over[over.Count / 20]:f1} {over[over.Count / 2]:f1} {over[over.Count * 19 / 20]:f1} m; {world.Soldiers.Count( s => s.Route.Count > 1 )} walk" );
		foreach ( var camp in world.Camps ) Console.WriteLine( $"     {camp.Name} ({camp.Outfit}): {camp.Soldiers.Count}, over {( camp.Max.X - camp.Min.X ) / FmdlCoordinates.Scale:f0} x {( camp.Max.Y - camp.Min.Y ) / FmdlCoordinates.Scale:f0} m" );
		var parked = world.Parked.Select( v => v.Position.Z / FmdlCoordinates.Scale - ( world.Ground.HeightAt( v.Position.Y / FmdlCoordinates.Scale, v.Position.X / FmdlCoordinates.Scale ) ?? 0 ) ).ToList();
		Expect( parked.Count > 0 && parked.All( h => h > -1 && h < 3 ), $"{parked.Count} vehicles parked, {parked.Min():f1} to {parked.Max():f1} m over the ground" );

		var herds = world.Animals;
		float Over( Vector3 p ) => p.Z / FmdlCoordinates.Scale - ( world.Ground.HeightAt( p.Y / FmdlCoordinates.Scale, p.X / FmdlCoordinates.Scale ) ?? 0 );
		Expect( herds.Count > 20 && herds.All( h => h.Flies ? Over( h.Position ) > h.Height : Over( h.Position ) > -4 ) && herds.Count( h => !h.Flies && Over( h.Position ) > 4 ) * 10 < herds.Count, $"{herds.Sum( h => h.Count )} animals in {herds.Count} herds: {string.Join( ", ", herds.GroupBy( h => $"{h.Type} {h.Model}" ).Select( g => $"{g.Sum( h => h.Count )} {g.Key} over the ground {g.Min( h => Over( h.Position ) ):f1} to {g.Max( h => Over( h.Position ) ):f1} m, roaming {g.Min( h => h.Radius )} to {g.Max( h => h.Radius )}" ) )}" );
		MapProbe.CheckAnimals( herds, files, packages, Expect );
		}

		if ( map.Partial )
		{
			var sorts = world.Creatures.GroupBy( c => c.Kind ).OrderByDescending( g => g.Count() ).Select( g => $"{g.Count()} {g.Key}" );
			var above = world.Creatures.Where( c => !c.Kind.StartsWith( "SsdInsect1" ) ).Select( c => c.Position.Z / FmdlCoordinates.Scale - ( world.Ground.HeightAt( c.Position.Y / FmdlCoordinates.Scale, c.Position.X / FmdlCoordinates.Scale ) ?? float.NaN ) ).ToList();
			int footed = above.Count( a => MathF.Abs( a ) < 1.5f ), nowhere = world.Creatures.Count( c => !world.HasFine( (int)MathF.Floor( ( c.Position.Y / FmdlCoordinates.Scale + 4096 ) / 128 ), (int)MathF.Floor( ( c.Position.X / FmdlCoordinates.Scale + 4096 ) / 128 ) ) );
			int crowd = world.Creatures.Max( c => world.Creatures.Count( o => Vector3.Distance( o.Position, c.Position ) < 150 * FmdlCoordinates.Scale ) );
			var people = CharacterCatalog.Build( files, packages, null, null, FoxContent.FromName( game ) ).Recipes.Where( r => r.Group is "Wanderers" or "Creatures" or "Bosses" ).Select( r => Path.GetFileName( r.Id ) ).ToList();
			var worn = world.Creatures.Select( c => c.Body ).Distinct().OrderBy( b => b ).Select( b => (Body: b, Models: people.Where( id => MapCreatures.Wears( id, b ) ).ToList()) ).ToList();
			Expect( worn.All( w => w.Models.Count > 0 ), $"the creatures' models: {string.Join( ", ", worn.Select( w => $"{w.Body} {w.Models.Count} ({w.Models.FirstOrDefault()})" ) )}" );
			Expect( world.Creatures.Count > 10 && nowhere == 0 && footed * 2 > above.Count, $"{world.Creatures.Count} creatures: {string.Join( ", ", sorts )}; {footed} on the ground, {above.Count( a => a >= 1.5f )} above it, {above.Count( a => a <= -1.5f )} below, {nowhere} where there is no fine ground; at most {crowd} within 150 m of one" );
		}
		if ( world.Animals.Count > 0 && map.Partial )
		{
			float Over( Vector3 p ) => p.Z / FmdlCoordinates.Scale - ( world.Ground.HeightAt( p.Y / FmdlCoordinates.Scale, p.X / FmdlCoordinates.Scale ) ?? float.NaN );
			var herds = world.Animals;
			foreach ( var herd in herds ) Console.WriteLine( $"     {herd.Name}: {herd.Count} {herd.Type} {herd.Model} at {herd.Position.Y / FmdlCoordinates.Scale:0}, {herd.Position.X / FmdlCoordinates.Scale:0}, {Over( herd.Position ):0.0} m over the ground, roaming {herd.Radius:0}{( herd.Flies ? $", up and down {herd.Height:0}, {herd.Seats.Count} seats" : "" )}" );
			Expect( herds.Count > 10 && herds.All( h => h.Flies ? Over( h.Position ) > 0 : MathF.Abs( Over( h.Position ) ) < 4 ), $"{herds.Sum( h => h.Count )} animals in {herds.Count} herds: {string.Join( ", ", herds.GroupBy( h => h.Model ).Select( g => $"{g.Sum( h => h.Count )} {g.Key}" ) )}" );
			MapProbe.CheckAnimals( herds, files, packages, Expect, FoxGame.Survive );
		}
		if ( map.Partial )
		{
			float Over( Vector3 p ) => p.Z / FmdlCoordinates.Scale - ( world.Ground.HeightAt( p.Y / FmdlCoordinates.Scale, p.X / FmdlCoordinates.Scale ) ?? float.NaN );
			string Spread( IEnumerable<MapWormhole> of ) { var d = of.Select( h => Over( h.Position ) ).OrderBy( x => x ).ToList(); return d.Count == 0 ? "none" : $"{d[0]:0.0}, {d[d.Count / 4]:0.0}, {d[d.Count / 2]:0.0}, {d[d.Count * 3 / 4]:0.0}, {d[^1]:0.0} m over the ground"; }
			var scrap = world.Wormholes.Where( h => h.Scrap.Count > 0 ).ToList();
			var ambush = world.Wormholes.Where( h => h.Companies.Count > 0 ).ToList();
			var missing = scrap.SelectMany( h => h.Scrap ).Distinct().Where( m => !packages.TryGet( m, out _ ) && !files.TryGet( m, out _ ) ).ToList();
			Expect( scrap.Count >= 15 && scrap.All( h => h.Count > 0 && h.Radius > 0 && h.Chance > 0 ) && missing.Count == 0, $"{scrap.Count} wormholes with {string.Join( ", ", scrap.GroupBy( h => (h.Count, h.Chance) ).Select( g => $"{g.Key.Count} pieces, chance {g.Key.Chance}" ) )}, of {scrap.SelectMany( h => h.Scrap ).Distinct().Count()} models{( missing.Count > 0 ? ", not there: " + string.Join( ", ", missing ) : "" )}; {Spread( scrap )}" );
			Expect( ( map.Location is "afgh" or "mafr" ) == ambush.Count > 0, $"{ambush.Count} wormholes with wanderers, {string.Join( ", ", ambush.Take( 4 ).Select( h => string.Join( "/", h.Companies.Select( c => string.Join( "+", c.Select( p => $"{p.Count} {p.Body}" ) ) ) ) ) )}; at most {( ambush.Count == 0 ? 0 : ambush.Max( h => h.Companies.Max( c => c.Sum( p => p.Count ) ) ) )} at once; {Spread( ambush )}" );
			Expect( packages.WithExtension( "vfx" ).Any( f => f.Path?.EndsWith( "/fx_ssd_itmwrm11_m1.vfx", StringComparison.Ordinal ) == true ), "the effect of a wormhole is there" );
			var anywhere = MapWormholes.Anywhere( false );
			var lost = anywhere.Scrap.Where( m => !packages.TryGet( m, out _ ) && !files.TryGet( m, out _ ) ).ToList();
			Expect( anywhere.Count > 0 && anywhere.Scrap.Count > 0 && lost.Count == 0, $"one called for on another map: {anywhere.Scrap.Count} models{( lost.Count > 0 ? ", not there: " + string.Join( ", ", lost ) : "" )}" );
		}
		if ( world.Rails.Count > 0 )
		{
			var ground = new List<float>();
			float curve = 0, slip = 0;
			foreach ( var rail in world.Rails )
				for ( float s = 0; s < rail.Length; s += 10 * FmdlCoordinates.Scale )
				{
					var (at, way) = rail.At( s );
					if ( world.Ground.HeightAt( at.Y / FmdlCoordinates.Scale, at.X / FmdlCoordinates.Scale ) is { } land ) ground.Add( at.Z / FmdlCoordinates.Scale - land );
					var (next, on) = rail.At( s + 10 * FmdlCoordinates.Scale );
					curve = MathF.Max( curve, MathF.Acos( Math.Clamp( Vector3.Dot( way, on ), -1, 1 ) ) * 180 / MathF.PI );
					slip = MathF.Max( slip, MathF.Abs( Vector3.Distance( at, next ) / FmdlCoordinates.Scale - 10 ) );
				}
			ground.Sort();
			var ends = world.Rails.Select( r => world.Rails.Min( o => Vector3.Distance( o.At( 0 ).Place, r.At( r.Length ).Place ) ) / FmdlCoordinates.Scale ).ToList();
			var starts = world.RailStarts.Select( s => $"{s.Rail} {s.Along / FmdlCoordinates.Scale:0}" );
			Expect( world.RailStarts.Count > 0 && ends.All( e => e < 10 ) && curve < 40, $"the Lord of Dust's {world.Rails.Count} rails, {string.Join( ", ", world.Rails.Select( r => $"{r.Length / FmdlCoordinates.Scale:0}" ) )} m; from the end of each to the start of the next at most {ends.Max():0.0} m; sets out at {string.Join( ", ", starts )}; above the ground {ground[0]:0.0} to {ground[^1]:0.0} m, half within {ground[ground.Count / 4]:0.0} and {ground[ground.Count * 3 / 4]:0.0}, a tenth above {ground[ground.Count * 9 / 10]:0.0}; at most {curve:0} degrees and {slip:0.0} m off in 10 m" );
		}
		if ( map.Partial ) CheckDust( map, packages, files, strings, Expect );
		if ( Environment.GetEnvironmentVariable( "FMDL_OUT" ) is { Length: > 0 } folder ) OpenWorldView.Draw( folder, map, world, number => read[number], packages, files );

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
		MapSoundProbe.Check( map, files, packages, strings, Expect, new Vector3( map.Start.X, ( world.Ground.HeightAt( map.Start.X, map.Start.Z ) ?? 0 ) + 1.7f, map.Start.Z ) );
		return failures;
	}

	/// <summary>The Dust: its clearings are where the game says, its sheets of mist stand along their lines, and their picture has a layer to each colour.</summary>
	static void CheckDust( MapEntry map, PackageIndex packages, FileIndex files, FoxDataNames names, Action<bool, string> expect )
	{
		var dust = MapDust.Read( map, packages, names );
		if ( dust == null ) { expect( false, "no Dust" ); return; }
		var off = dust.Walls.SelectMany( w => w.Sheets ).Select( s => dust.Clearings.Min( c => MathF.Abs( c.Depth( new Vector2( s.Position.Y, s.Position.X ) / FmdlCoordinates.Scale ) ) ) ).OrderBy( d => d ).ToList();
		var middles = dust.Clearings.Select( c => c.Line.Aggregate( ( a, b ) => a + b ) / c.Line.Length ).ToList();
		string picture = "not there";
		if ( files.TryGet( MapDust.Picture, out var location ) && DdsDecoder.Decode( new TextureLibrary( files, packages ).ToDds( TextureLibrary.FromArchive( location ), 1024, out _ ), out int across, out int down ) is { } rgba )
		{
			var sum = new double[4];
			for ( int i = 0; i < rgba.Length; i++ ) sum[i % 4] += rgba[i];
			picture = $"{across}x{down}, mean {string.Join( " ", sum.Select( v => (v * 4 / rgba.Length).ToString( "0" ) ) )}";
			if ( Environment.GetEnvironmentVariable( "DUST_OUT" ) is { Length: > 0 } to )
				using ( var stream = File.Create( to ) )
				{
					stream.Write( System.Text.Encoding.ASCII.GetBytes( $"P6 {across} {down} 255\n" ) );
					for ( int i = 0; i < rgba.Length; i += 4 ) stream.Write( rgba, i, 3 );
				}
		}
		expect( dust.Problems.Count == 0 && dust.Clearings.Count > 0 && off.Count > 0 && off[off.Count * 3 / 4] < 60 && picture != "not there",
			$"the Dust: {dust.Clearings.Count} clearings ({string.Join( ", ", dust.Clearings.Zip( middles ).Select( c => $"{c.First.Name} at {c.Second.X:0},{c.Second.Y:0} {c.First.Depth( c.Second ):0} m in" ) )}), {off.Count} sheets of mist, three in four within {off[off.Count * 3 / 4]:0} m of a line, the furthest {off[^1]:0}; {dust.At( map.Start.X, map.Start.Z ):0.00} at the start; picture {picture}; {string.Join( "; ", dust.Problems )}" );
	}
}
