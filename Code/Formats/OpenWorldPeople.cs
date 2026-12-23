// The scripts' tables (which soldiers and routes a place has) as in the game's own Lua files, read at run time.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A place of an open world with soldiers of its own: a base ("afgh_village_cp") or an outpost ("..._ob").</summary>
	public sealed class WorldCamp
	{
		public string Name;

		/// <summary>Which of their side's uniforms they wear, as the game's models have it ("a"); null when not known.</summary>
		public string Outfit;

		/// <summary>Its soldiers, by their place in <see cref="OpenWorld.Soldiers"/>.</summary>
		public List<int> Soldiers = new List<int>();

		/// <summary>From where to where they walk, in s&amp;box space.</summary>
		public Vector3 Min, Max;
	}

	/// <summary>
	/// Who is in an open world while no mission is on. The free mission's script says which soldiers each place has, the location's
	/// own which routes by day, in groups: the game takes the first of each group, then the second, and so on, until everyone has one.
	/// </summary>
	public sealed partial class OpenWorld
	{
		/// <summary>Each on his route, standing at one of its points.</summary>
		public readonly List<MapSoldier> Soldiers = new List<MapSoldier>();
		public readonly List<WorldCamp> Camps = new List<WorldCamp>();

		/// <summary>The jeeps and trucks, parked.</summary>
		public readonly List<MapVehicle> Parked = new List<MapVehicle>();

		public readonly List<MapAnimals> Animals = new List<MapAnimals>();

		/// <summary>Metal Gear Survive's wanderers, creatures and bosses.</summary>
		public readonly List<MapCreature> Creatures = new List<MapCreature>();

		/// <summary>The rails the Lord of Dust walks, and where on which it may set out (inches along it).</summary>
		public readonly List<MapRail> Rails = new List<MapRail>();
		public readonly List<(int Rail, float Along)> RailStarts = new List<(int, float)>();

		/// <summary>Where wormholes open on Metal Gear Survive's.</summary>
		public readonly List<MapWormhole> Wormholes = new List<MapWormhole>();

		/// <summary>Soldiers without a route left for them, and those that travel by truck, who are left out.</summary>
		public int Left { get; private set; }

		void ReadPeople( FileIndex files )
		{
			if ( Map.Mission == null ) return;
			ReadGarrison( files );
			ReadParked();
			ReadAnimals();
		}

		/// <summary>
		/// The herds and packs, each in a package of its own that the location's script lists; of several for one place the first
		/// ("_00") is the ordinary one, the others belong to a story. The free mission has a few birds.
		/// </summary>
		void ReadAnimals()
		{
			const string Folder = "/Assets/tpp/pack/mission2/animal/";
			try
			{
				var sets = new List<(string Package, string File)> { ($"/Assets/tpp/pack/mission2/free/{Map.Mission}/{Map.Mission}.fpkd", $"/Assets/tpp/level/mission2/free/{Map.Mission}/{Map.Mission}_animal.fox2") };
				if ( Script( $"/Assets/tpp/pack/location/{Map.Location}/pack_common/{Map.Location}_script.fpkd", $"/Assets/tpp/script/location/{Map.Location}/{Map.Location}_animal.lua" )?.Get( "animalBlockPackList" ) is LuaTable list )
					foreach ( var package in list.Keys.Select( k => (list.Get( k ) as LuaTable)?.Array.FirstOrDefault() as string ).Where( p => p != null && p.StartsWith( Folder, StringComparison.Ordinal ) && p.EndsWith( "_00.fpk", StringComparison.Ordinal ) ).Distinct() )
						sets.Add( (package + "d", "/Assets/tpp/level/mission2/animal/" + package.Substring( Folder.Length, package.Length - Folder.Length - 4 ) + ".fox2") );
				else Problems.Add( "the list of animals wasn't found" );
				foreach ( var (package, path) in sets )
					if ( packages.TryGet( package, path, out var file ) ) Animals.AddRange( MapAnimals.Read( FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) ) );
					else Problems.Add( $"{path} not found" );
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is LuaDataException )
			{
				Problems.Add( $"the animals of {Map.Location}: {e.Message}" );
			}
		}

		void ReadGarrison( FileIndex files )
		{
			string package = $"/Assets/tpp/pack/mission2/free/{Map.Mission}/{Map.Mission}.fpk", level = $"/Assets/tpp/level/mission2/free/{Map.Mission}/{Map.Mission}_";
			try
			{
				var soldiers = Script( package + "d", level + "enemy.lua" )?.Get( "soldierDefine" ) as LuaTable;
				var sets = Script( $"/Assets/tpp/pack/location/{Map.Location}/pack_common/{Map.Location}_script.fpkd", $"/Assets/tpp/script/location/{Map.Location}/{Map.Location}_routeSets.lua" );
				if ( soldiers == null || sets == null || !packages.TryGet( package, $"/Assets/tpp/pack/mission2/free/{Map.Mission}/{Map.Mission}.frt", out var routes ) )
					Problems.Add( $"the soldiers of {Map.Mission} weren't found" );
				else Garrison( soldiers, sets, RouteFile.Read( packages.ReadMemory( routes ).Span ) );
				if ( files != null ) Dress( files );
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is LuaDataException )
			{
				Problems.Add( $"the soldiers of {Map.Mission}: {e.Message}" );
			}
		}

		/// <summary>
		/// Which kind of soldier a place has, from the table all missions share: "SOVIET_A", "PF_C". The last letter is taken to be
		/// that of the uniforms ("svs0_rfl_v00_a"), which no table says.
		/// </summary>
		void Dress( FileIndex files )
		{
			if ( !files.TryGet( "/Assets/tpp/script/lib/TppEnemy.lua", out var script ) || !(LuaData.Run( script.Read() ).Module?.Get( "subTypeOfCpTable" ) is LuaTable kinds) )
			{
				Problems.Add( "which uniforms soldiers wear wasn't found" );
				return;
			}
			foreach ( var kind in kinds.Keys.OfType<string>() )
				foreach ( var camp in Camps ) if ( kinds.Get( kind ) is LuaTable places && places.Get( camp.Name ) != null ) camp.Outfit = kind.Substring( kind.Length - 1 ).ToLowerInvariant();
		}

		void ReadParked()
		{
			string package = $"/Assets/tpp/pack/mission2/free/{Map.Mission}/{Map.Mission}.fpkd", level = $"/Assets/tpp/level/mission2/free/{Map.Mission}/{Map.Mission}_";
			try
			{
				if ( !packages.TryGet( package, level + "item.fox2", out var items ) ) return;
				foreach ( var entity in FoxDataSet.Read( packages.ReadMemory( items ).Span, names ).OfClass( "GameObjectLocator" ) )
				{
					string kind = entity.Name == null ? null : entity.Name.StartsWith( "veh_lv_", StringComparison.Ordinal ) ? "lv" : entity.Name.StartsWith( "veh_trc_", StringComparison.Ordinal ) ? "trc" : null;
					if ( kind == null || !Matrix4x4.Decompose( MapPlacements.World( entity ), out _, out var turn, out var at ) ) continue;
					Parked.Add( new MapVehicle { Id = $"{(Map.Location == "afgh" ? "east" : "west")}_{kind}", Position = FmdlCoordinates.Position( at ), Rotation = new Quaternion( turn.Z, turn.X, turn.Y, turn.W ) } );
				}
			}
			catch ( InvalidDataException e )
			{
				Problems.Add( $"the vehicles of {Map.Mission}: {e.Message}" );
			}
		}

		LuaTable Script( string package, string path ) =>
			packages.TryGet( package, path, out var file ) ? LuaData.Run( FpkFile.ReadScript( packages.ReadMemory( file ).Span, path ) ).Module : null;

		void Garrison( LuaTable define, LuaTable sets, Dictionary<uint, List<MapRouteNode>> routes )
		{
			foreach ( var key in define.Keys.OfType<string>().OrderBy( k => k, StringComparer.Ordinal ) )
			{
				// Those of side missions are nowhere yet
				if ( !key.StartsWith( Map.Location + "_", StringComparison.Ordinal ) || !(define.Get( key ) is LuaTable members) ) continue;
				var people = members.Array.OfType<string>().ToList();
				if ( people.Count == 0 ) continue;
				if ( !(sets.Get( key ) is LuaTable set) || !(set.Get( "sneak_day" ) is LuaTable day) )
				{
					Left += people.Count;
					continue;
				}
				var camp = new WorldCamp { Name = key, Min = new Vector3( float.MaxValue ), Max = new Vector3( float.MinValue ) };
				var order = Order( set.Get( "priority" ) as LuaTable, day );
				var taken = new Dictionary<string, int>();
				for ( int i = 0; i < people.Count; i++ )
				{
					string name = i < order.Count ? order[i] : null;
					taken.TryGetValue( name ?? "", out int before );
					if ( name == null || !routes.TryGetValue( RouteFile.Id( name ), out var route ) || route.Count <= before )
					{
						// Two may share a route, one behind the other, but not one spot
						Left++;
						continue;
					}
					taken[name] = before + 1;
					int start = before == 0 ? 0 : route.Count * before / (before + 1);
					var next = route[(start + 1) % route.Count].Position - route[start].Position;
					float yaw = route[start].Stops.Count > 0 ? route[start].Stops[0].Yaw : MathF.Atan2( next.Y, next.X ) * 180 / MathF.PI;
					camp.Soldiers.Add( Soldiers.Count );
					Soldiers.Add( new MapSoldier { Name = people[i], Position = route[start].Position, Yaw = yaw, RouteName = name, Route = route, Start = start } );
					foreach ( var node in route ) (camp.Min, camp.Max) = (Vector3.Min( camp.Min, node.Position ), Vector3.Max( camp.Max, node.Position ));
				}
				if ( camp.Soldiers.Count > 0 ) Camps.Add( camp );
			}
		}

		/// <summary>The routes in the order they are given out.</summary>
		static List<string> Order( LuaTable priority, LuaTable day )
		{
			var groups = (priority?.Array ?? Array.Empty<object>()).OfType<string>().Select( g => day.Get( g ) as LuaTable ).Where( g => g != null )
				.Select( g => g.Array.OfType<string>().ToList() ).ToList();
			var result = new List<string>();
			for ( int turn = 0; groups.Any( g => turn < g.Count ); turn++ )
				foreach ( var group in groups ) if ( turn < group.Count ) result.Add( group[turn] );
			return result;
		}
	}
}
