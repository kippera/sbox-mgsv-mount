using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A wanderer, creature or boss of Metal Gear Survive's where the game has it.</summary>
	public sealed class MapCreature
	{
		/// <summary>The game's name for it, and for its kind ("SsdZombie").</summary>
		public string Name, Kind;

		/// <summary>Whose model it wears, as its files begin ("zmb4").</summary>
		public string Body;

		/// <summary>In s&amp;box space.</summary>
		public Vector3 Position;
		public float Yaw;

		public bool IsBoss => IsLord || Body.StartsWith( "bss", StringComparison.Ordinal );

		/// <summary>The Lord of Dust, at one of the places it may set out from: only one of these at a time.</summary>
		public bool IsLord => Body == "kij0";
	}

	/// <summary>
	/// Who is about on a land of Metal Gear Survive's (docs/SURVIVE_MAPS_RESEARCH.md): a mission's package lists them one by one
	/// ("GameObjectLocator"s), for the two whole lands the mission of being free there, for co-op's the first of its missions.
	/// </summary>
	public static class MapCreatures
	{
		static readonly Dictionary<string, string> Bodies = new Dictionary<string, string>
		{
			["SsdZombie"] = "zmb4", ["SsdZombieBom"] = "zmb2", ["SsdZombieDash"] = "zmb5", ["SsdZombieShell"] = "zmb1", ["SsdZombieArmor"] = "zmb7", ["SsdZombieEvent"] = "zmb11",
			["SsdInsect1"] = "isc3", ["SsdInsect2"] = "isc2", ["SsdInsect3"] = "isc0", ["SsdBoss1"] = "bss1", ["SsdBoss3"] = "bss0",
		};

		/// <summary>Whether a character of the catalogue (the last part of its id) is one of a kind's, in any outfit; the second body of the armoured is a gunner.</summary>
		public static bool Wears( string id, string body ) => id.StartsWith( body + "_", StringComparison.OrdinalIgnoreCase ) && !id.StartsWith( "zmb7_main1", StringComparison.OrdinalIgnoreCase );

		public static List<MapCreature> Read( MapEntry map, PackageIndex packages, FoxDataNames names, List<string> problems )
		{
			var all = new List<MapCreature>();
			var had = new HashSet<string>();
			foreach ( var package in map.CreaturePackages )
			{
				if ( !packages.TryGetPackage( package, out _ ) )
				{
					problems.Add( $"{package} not found" );
					continue;
				}
				ReadLord( package, packages, all, problems );
				foreach ( var file in packages.WithExtension( "fox2" ).Where( f => f.Package.Path == package ).OrderBy( f => f.Path, StringComparer.Ordinal ) )
				{
					if ( file.Path == null || !had.Add( file.Path ) ) continue;
					try
					{
						foreach ( var entity in FoxDataSet.Read( packages.ReadMemory( file ).Span, names ).OfClass( "GameObjectLocator" ) )
						{
							if ( entity.GetString( "typeName" ) is not { } kind || !Bodies.TryGetValue( kind, out var body ) ) continue;
							if ( !Matrix4x4.Decompose( MapPlacements.World( entity ), out _, out var turn, out var at ) ) continue;
							// Fox looks along +Z and turns towards +X, which are s&box's +X and +Y
							var ahead = Vector3.Transform( Vector3.UnitZ, turn );
							all.Add( new MapCreature { Name = entity.Name, Kind = kind, Body = body, Position = FmdlCoordinates.Position( at ), Yaw = MathF.Atan2( ahead.X, ahead.Z ) * 180 / MathF.PI } );
						}
					}
					catch ( InvalidDataException e ) { problems.Add( $"{file.Path}: {e.Message}" ); }
				}
			}
			return all;
		}

		/// <summary>What the script expects of the engine and the game's other scripts, as far as its tables go.</summary>
		const string Engine = "BaseFreeMissionEnemy = { CreateInstance = function() return {} end } Vector3 = function( x, y, z ) return { x, y, z } end ";

		/// <summary>
		/// Where the Lord of Dust sets out, from the mission's script ("kaijuRailList"): each with how far the story is, which is
		/// left out here. The rail it then follows (.frl) isn't read; it walks about by itself.
		/// </summary>
		static void ReadLord( string package, PackageIndex packages, List<MapCreature> all, List<string> problems )
		{
			string mission = Path.GetFileNameWithoutExtension( package ), script = $"/Assets/ssd/level/mission/free/{mission}/{mission}_enemy.lua";
			if ( !packages.TryGet( package, script, out var file ) ) return;
			try
			{
				if ( !(LuaData.Run( Engine + System.Text.Encoding.UTF8.GetString( FpkFile.ReadScript( packages.ReadMemory( file ).Span, script ) ) ).Module?.Get( "kaijuRailList" ) is LuaTable rails) ) return;
				foreach ( var rail in rails.Array.OfType<LuaTable>() )
				{
					if ( !(rail.Get( "pos" ) is LuaTable pos) || pos.Array.Count() < 3 ) continue;
					var at = pos.Array.Take( 3 ).Select( Convert.ToSingle ).ToArray();
					var place = FmdlCoordinates.Position( new Vector3( at[0], at[1], at[2] ) );
					if ( !all.Exists( c => c.IsLord && c.Position == place ) ) all.Add( new MapCreature { Name = rail.Get( "railName" ) as string, Kind = "SsdKaiju", Body = "kij0", Position = place } );
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is LuaDataException ) { problems.Add( $"{script}: {e.Message}" ); }
		}
	}
}
