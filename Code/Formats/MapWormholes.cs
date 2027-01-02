using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>Where a wormhole may open on a land of Metal Gear Survive's, and what comes out of it.</summary>
	public sealed class MapWormhole
	{
		/// <summary>In s&amp;box space: where the hole is, in the air (6 to 22 m up; those of wanderers 8).</summary>
		public Vector3 Position;

		/// <summary>Metres: how near someone must come, and how far round it things land.</summary>
		public float Radius = 45, Spread = 5;

		/// <summary>How likely it is to open (0 to 1), and how many pieces of scrap it drops.</summary>
		public float Chance = 1;
		public int Count;

		/// <summary>The models of its scrap, to pick from.</summary>
		public readonly List<string> Scrap = new List<string>();

		/// <summary>For one that wanderers come out of: the companies the game has for it as its story goes on, each so many of a body ("zmb4").</summary>
		public readonly List<List<(string Body, int Count)>> Companies = new List<List<(string, int)>>();
	}

	/// <summary>
	/// The wormholes of Metal Gear Survive's lands, from its scripts (docs/SURVIVE_MAPS_RESEARCH.md): on the two whole lands
	/// "{land}_wormhole.lua" and, for the quests of bringing someone home, "{land}_wormholeQuest.lua"; on co-op's the script
	/// of the mission. A place is a number in a list of places (.lba) that a square's data set names.
	/// </summary>
	public static class MapWormholes
	{
		const string Object = "/environ/object/", Tpp = "/Assets/tpp" + Object, Ssd = "/Assets/ssd" + Object;

		/// <summary>
		/// What a piece of scrap looks like. The game's list of that is encrypted, so the models are picked by hand from Survive's
		/// own by the names: guesses all, if some are plain ("DrumFragment_4" and the fourth piece of a drum).
		/// </summary>
		static readonly Dictionary<string, string> Models = new Dictionary<string, string>
		{
			["COL_WoodStick_Nail"] = Tpp + "middle_africa/wood_box/mafr_wdbx002/scenes/mafr_wdbx002_dbri001.fmdl",
			["COL_DrumFragment_4"] = Ssd + "ssd_mafr/drum/ssdm_drum001/scenes/ssdm_drum001_dbri004.fmdl",
			["COL_Sandbag_WH"] = Tpp + "afghanistan/sandbag/afgh_sndb002/scenes/afgh_sndb002_vrtn002.fmdl",
			["COL_Cluster_Fabric_WH"] = Ssd + "ssd_base/fiber/ssde_fibr001/scenes/ssde_fibr001_vrtn003.fmdl",
			["COL_Carton_A"] = Tpp + "middle_africa/carton/mafr_crto001/scenes/mafr_crto001.fmdl",
			["COL_Carton_B"] = Tpp + "guantanamo/carton/gntn_crto001/scenes/gntn_crto001_crto001.fmdl",
			["COL_Carton_C"] = Tpp + "guantanamo/carton/gntn_crto001/scenes/gntn_crto001_crto002.fmdl",
			["COL_Carton_E"] = Tpp + "guantanamo/carton/gntn_crto001/scenes/gntn_crto001_crto001.fmdl",
			["COL_Carton_F"] = Tpp + "middle_africa/carton/mafr_crto001/scenes/mafr_crto001.fmdl",
			["COL_Carton_G"] = Tpp + "guantanamo/carton/gntn_crto001/scenes/gntn_crto001_crto002.fmdl",
			["COL_Carton_H"] = Tpp + "middle_africa/carton/mafr_crto001/scenes/mafr_crto001.fmdl",
			["COL_Bottle_C_WH"] = Tpp + "middle_africa/bottle/mafr_bttl001/scenes/mafr_bttl001_vrtn001.fmdl",
			["COL_GunPowderPack_WH"] = Ssd + "ssd_base/box/ssde_boxx008/scenes/ssde_boxx008.fmdl",
			["COL_Tire_B_WH"] = Tpp + "middle_africa/tire/mafr_tire001/scenes/mafr_tire001.fmdl",
			["COL_Oil"] = Tpp + "middle_africa/tank/mafr_tank006/scenes/mafr_tank006.fmdl",
			["COL_Solvent"] = Ssd + "ssd_base/can/ssde_cann001/scenes/ssde_cann001.fmdl",
			["COL_Tableware_G_WH"] = Ssd + "ssd_afgh/dish/ssda_dish006/scenes/ssda_dish006_vrtn002.fmdl",
			["COL_Ashtray_WH"] = Tpp + "afghanistan/ashtray/afgh_asht001/scenes/afgh_asht001.fmdl",
			["COL_Bucket_C_WH"] = Tpp + "middle_africa/bucket/mafr_bckt001/scenes/mafr_bckt001.fmdl",
			["COL_MedicalEquip_A_WH"] = Tpp + "cyprus/med_equip/cypr_mdeq004/scenes/cypr_mdeq004_vrtn001.fmdl",
			["COL_MedicalEquip_D_WH"] = Tpp + "cyprus/med_equip/cypr_mdeq004/scenes/cypr_mdeq004_vrtn005.fmdl",
			["COL_MedicineBottle_C_WH"] = Tpp + "cyprus/bottle/cypr_bttl001/scenes/cypr_bttl001_vrtn001.fmdl",
			["COL_Broken_D_WH"] = Tpp + "afghanistan/radio/afgh_radi001/scenes/afgh_radi001.fmdl",
			["COL_Cluster_Steel_WH"] = Ssd + "ssd_base/iron/ssde_iron001/scenes/ssde_iron001.fmdl",
			["COL_Ingot_Tungsten_WH"] = Ssd + "ssd_base/iron/ssde_iron003/scenes/ssde_iron003_vrtn001.fmdl",
			["COL_Bag_B_WH"] = Tpp + "afghanistan/gunny_sack/afgh_gnsc005/scenes/afgh_gnsc005_clor001.fmdl",
			["COL_Bag_E_WH"] = Tpp + "afghanistan/gunny_sack/afgh_gnsc005/scenes/afgh_gnsc005_clor005.fmdl",
			["COL_Tube_TNT_WH"] = Ssd + "ssd_base/box/ssde_boxx008/scenes/ssde_boxx008_vrtn001.fmdl",
			["COL_PlasticTank_C_WH"] = Tpp + "middle_africa/bucket/mafr_bckt003/scenes/mafr_bckt003.fmdl",
		};

		/// <summary>
		/// One for where the game has none (another map, or a land without that kind), called for by hand: any of the scrap
		/// above, or a company of our own making.
		/// </summary>
		public static MapWormhole Anywhere( bool wanderers )
		{
			var hole = new MapWormhole { Count = 3 };
			if ( !wanderers ) hole.Scrap.AddRange( Models.Values.Distinct() );
			else hole.Companies.AddRange( new[]
			{
				new List<(string, int)> { ("zmb4", 3) },
				new List<(string, int)> { ("zmb4", 2), ("zmb5", 1) },
				new List<(string, int)> { ("zmb4", 2), ("zmb2", 1) },
				new List<(string, int)> { ("zmb4", 3), ("zmb1", 1) },
			} );
			return hole;
		}

		/// <summary>What the scripts expect of the engine and the game's other scripts, as far as their tables go.</summary>
		const string Engine = "Fox = { StrCode32 = function( name ) return name end } TppGameObject = {} TppDefine = { STORY_SEQUENCE = {} } ";

		public static List<MapWormhole> Read( MapEntry map, PackageIndex packages, FoxDataNames names, List<string> problems )
		{
			var all = new List<MapWormhole>();
			if ( !map.Partial ) return all;
			string land = map.Location, common = $"/Assets/ssd/pack/location/{land}/pack_common/{land}_script.fpkd", script = $"/Assets/ssd/script/location/{land}/{land}_wormhole";
			try
			{
				if ( Script( packages, common, script + ".lua" ) is { } own )
				{
					ReadScrap( own.Get( "wormholePointTable" ) as LuaTable, packages, names, all, problems );
					ReadCompanies( Script( packages, common, script + "Quest.lua" )?.Get( "wormholeQuestPositionTable" ) as LuaTable, all, problems );
				}
				else
				{
					string mission = land == "ssav" ? "savannah" : "pfCamp", name = $"{land}_{mission}_script_c01";
					var coop = Script( packages, $"/Assets/ssd/pack/location/{land}/pack_mission/large/{mission}/{name}.fpkd", $"/Assets/ssd/level/location/{land}/block_mission/large/{mission}/{name}.lua" );
					ReadScrap( coop?.Get( "wormholePointResourceTableList" ) as LuaTable, packages, names, all, problems );
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is LuaDataException ) { problems.Add( $"the wormholes of {land}: {e.Message}" ); }
			return all;
		}

		static LuaTable Script( PackageIndex packages, string package, string path ) =>
			packages.TryGet( package, path, out var file ) ? LuaData.Run( Engine + System.Text.Encoding.UTF8.GetString( FpkFile.ReadScript( packages.ReadMemory( file ).Span, path ) ) ).Module : null;

		static void ReadScrap( LuaTable points, PackageIndex packages, FoxDataNames names, List<MapWormhole> all, List<string> problems )
		{
			if ( points == null )
			{
				problems.Add( "the places of the wormholes weren't found" );
				return;
			}
			var lists = new Dictionary<string, List<Matrix4x4>>();
			foreach ( var point in points.Array.OfType<LuaTable>() )
			{
				// "com_wormhole_null001_gim_n0002|srt_gim_null_wormhole": the third of the list
				string name = point.Get( "name" ) as string, set = point.Get( "dataSetName" ) as string;
				if ( name == null || set == null ) continue;
				int bar = name.IndexOf( '|' );
				if ( bar < 4 || !int.TryParse( name.Substring( bar - 4, 4 ), out int number ) ) continue;
				if ( !lists.TryGetValue( set, out var places ) ) lists[set] = places = Places( set, packages, names );
				if ( number >= places.Count )
				{
					problems.Add( $"{set}: no wormhole {number}" );
					continue;
				}
				var hole = new MapWormhole
				{
					Position = FmdlCoordinates.Position( places[number].Translation ), Radius = Number( point, "radius" ), Spread = Number( point, "randomOffset" ),
					Chance = Number( point, "probability" ), Count = (int)Number( point, "randomCount" ),
				};
				foreach ( var scrap in (point.Get( "resources" ) as LuaTable)?.Array.OfType<string>() ?? Enumerable.Empty<string>() )
					if ( Models.TryGetValue( scrap, out var model ) ) hole.Scrap.Add( model );
					else if ( !problems.Contains( "no model for " + scrap ) ) problems.Add( "no model for " + scrap );
				all.Add( hole );
			}
		}

		static List<Matrix4x4> Places( string set, PackageIndex packages, FoxDataNames names )
		{
			if ( packages.TryGet( set, out var file ) )
				foreach ( var kind in FoxDataSet.Read( packages.ReadMemory( file ).Span, names ).OfClass( "TppPermanentGimmickData" ) )
					if ( kind.GetString( "partsFile" )?.EndsWith( "/gim_null_wormhole.parts", StringComparison.Ordinal ) == true && kind.GetString( "locaterFile" ) is { } list && packages.TryGet( list, out var places ) )
						return LocatorFile.Read( packages.ReadMemory( places ).Span );
			return new List<Matrix4x4>();
		}

		static void ReadCompanies( LuaTable places, List<MapWormhole> all, List<string> problems )
		{
			if ( places == null )
			{
				problems.Add( "the wormholes wanderers come out of weren't found" );
				return;
			}
			foreach ( var key in places.Keys.OfType<string>().OrderBy( k => k, StringComparer.Ordinal ) )
			{
				MapWormhole hole = null;
				foreach ( var stage in (places.Get( key ) as LuaTable)?.Array.OfType<LuaTable>() ?? Enumerable.Empty<LuaTable>() )
				{
					var company = new List<(string, int)>();
					foreach ( var part in (stage.Get( "positionTable" ) as LuaTable)?.Array.OfType<LuaTable>() ?? Enumerable.Empty<LuaTable>() )
					{
						if ( !(part.Get( "position" ) is LuaTable at) || at.Array.Count < 3 || !(part.Get( "gameObjectType" ) is string kind) || MapCreatures.BodyOf( kind ) is not { } body ) continue;
						// All of a place's stand on the same spot, or within a step of it
						hole ??= new MapWormhole { Position = FmdlCoordinates.Position( new Vector3( Convert.ToSingle( at.Array[0] ), Convert.ToSingle( at.Array[1] ), Convert.ToSingle( at.Array[2] ) ) ) };
						company.Add( (body, Math.Max( (int)Number( part, "count" ), 1 )) );
					}
					if ( company.Count > 0 ) hole.Companies.Add( company );
				}
				if ( hole != null ) all.Add( hole );
			}
		}

		static float Number( LuaTable table, string name ) => table.Get( name ) is { } value && !(value is string) ? Convert.ToSingle( value ) : 0;
	}
}
