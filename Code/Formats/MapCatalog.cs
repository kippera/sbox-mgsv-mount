using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FoxEngine.Formats
{
	/// <summary>How a level is lit: the sun or moon, the light from the sky, the sky itself and the haze.</summary>
	public sealed class MapLighting
	{
		/// <summary>Which way sunlight travels, as s&amp;box angles, and its linear colour.</summary>
		public float SunPitch, SunYaw;
		public System.Numerics.Vector3 Sun;

		/// <summary>Towards the sun or moon, in s&amp;box's axes.</summary>
		public System.Numerics.Vector3 ToSun
		{
			get
			{
				float pitch = SunPitch * MathF.PI / 180, yaw = SunYaw * MathF.PI / 180;
				return new System.Numerics.Vector3( -MathF.Cos( pitch ) * MathF.Cos( yaw ), -MathF.Cos( pitch ) * MathF.Sin( yaw ), MathF.Sin( pitch ) );
			}
		}

		/// <summary>Linear light from all round.</summary>
		public System.Numerics.Vector3 Ambient;

		/// <summary>The sky's cube map (.ftex) and what it is multiplied by.</summary>
		public string Sky;
		public System.Numerics.Vector3 SkyTint;

		/// <summary>The sky where the game has no picture of it (<see cref="Sky"/> is null then).</summary>
		public MapSky Painted;

		/// <summary>Metres after which haze hides 63% of what is behind it.</summary>
		public float FogDistance;

		/// <summary>The same in the Dust of Metal Gear Survive (<see cref="MapDust"/>).</summary>
		public float DustDistance = 45;

		/// <summary>The lamps burn and their light is drawn.</summary>
		public bool Night;

		/// <summary>What a lamp's light is multiplied by: the exposure the other colours here have built in.</summary>
		public float LampExposure;
	}

	/// <summary>A level the mount can show as a map: which packages hold it.</summary>
	public sealed class MapEntry
	{
		/// <summary>The resource name: "maps/&lt;id&gt;".</summary>
		public string Id;

		/// <summary>The name in the map list. The place's own, as fans and the press use it.</summary>
		public string Title;

		/// <summary>The game's code for the location ("gntn").</summary>
		public string Location;

		/// <summary>Where an open world's packages and what is in them lie, and its sound grids ("/Assets/tpp/sound/ambient/afgh/afgh"). Metal Gear Survive's differ (<see cref="SurviveMaps"/>).</summary>
		public string PackFolder = "/Assets/tpp/pack/", LevelFolder = "/Assets/tpp/level/", SoundGrids;

		/// <summary>The data packages (.fpkd) whose DataSets place the level.</summary>
		public string[] Packages;

		/// <summary>The Phantom Pain's Mother Base: its layout, and which group of platforms is built whole. Null for other levels.</summary>
		public (string Layout, int Cluster)? Base;

		/// <summary>Too large to be whole: <see cref="Packages"/> has what all of it shares, and the rest is loaded round the players (<see cref="OpenWorld"/>).</summary>
		public bool Open;

		/// <summary>An open world with fine ground on some of its squares only; the others get theirs from the coarse one.</summary>
		public bool Partial;

		/// <summary>DataSets of a mission's that belong to the level all the same: its package and the file inside.</summary>
		public (string Package, string File)[] MissionSets = Array.Empty<(string, string)>();

		/// <summary>The routes of its soldiers (.frt), and the list of those in use when the mission starts.</summary>
		public string Routes, RouteSet;

		/// <summary>For an open world: the mission of being free there ("f30010"), which has its people.</summary>
		public string Mission;

		/// <summary>For a land of Metal Gear Survive's: the packages that say where its creatures are (<see cref="MapCreatures"/>).</summary>
		public string[] CreaturePackages = Array.Empty<string>();

		/// <summary>The folder of the ground's textures: "name/sourceimages/name_bsm.ftex" for each material.</summary>
		public string GroundFolder;

		/// <summary>The DataSets that place its sounds and its effects, as (package, file); the grid of what its open ground sounds like (.adm).</summary>
		public (string Package, string File)[] SoundSets = Array.Empty<(string, string)>(), EffectSets = Array.Empty<(string, string)>();
		public string SoundGrid;

		/// <summary>
		/// The game only films it: most of what one would walk on has nothing solid, so that is as solid as it looks; and its
		/// lamps are plain things that always burn.
		/// </summary>
		public bool Filmed;

		/// <summary>It rains there at that hour.</summary>
		public bool Rainy;

		public MapLighting Lighting;

		/// <summary>Models left out, as something of s&amp;box's stands in for them (path beginnings).</summary>
		public string[] Replaced = Array.Empty<string>();

		/// <summary>Lights that only a cutscene switches on (name beginnings).</summary>
		public string[] CutsceneLights = Array.Empty<string>();

		/// <summary>Where a player starts, Fox metres, and the way they face (degrees from Fox +Z towards +X).</summary>
		public System.Numerics.Vector3 Start;
		public float StartYaw;
	}

	/// <summary>The levels, and reading one's DataSets into <see cref="MapPlacements"/>.</summary>
	public static class MapCatalog
	{
		const float Exposure = 0.45f;

		public static readonly MapEntry[] GroundZeroes =
		{
			// Two in the afternoon under cloud, the hour of the first side operation: the sun's place from the level's
			// latitude and date, colours from its light tables, haze from its weather curve. The game exposes for the scene
			// by itself; one exposure (Exposure) is picked here to sit well with s&box's.
			CampOmega( "camp_omega", "Camp Omega", "e20020", "e20020_area", "e20020_route_n01", "e20020_route_n01", new MapLighting
			{
				SunPitch = 61.2f, SunYaw = 126.3f, Sun = new System.Numerics.Vector3( 2.97f, 2.76f, 2.47f ) * Exposure,
				Ambient = new System.Numerics.Vector3( 1.09f, 1.10f, 1.23f ) * Exposure,
				Sky = "/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt01_cbm.ftex", SkyTint = new System.Numerics.Vector3( 5.59f, 5.58f, 6.41f ) * Exposure,
				FogDistance = 286,
			} ),
			// Midnight, the hour of the main mission: the moon where the game fixes it, its colours at the game's brightest
			// night exposure (a quarter), the haze of its rain. The game draws moving cloud on a dome instead of a sky picture,
			// so the afternoon's cloud stands in, as dark as the light tables say the night sky is.
			CampOmega( "camp_omega_night", "Camp Omega (Night)", "e20010", "e20010_area01", "e20010_route", "e20010_Seq10_SneakRouteSet", new MapLighting
			{
				SunPitch = 52.9f, SunYaw = 12.8f, Sun = new System.Numerics.Vector3( 0.0392f, 0.0456f, 0.0570f ),
				Ambient = new System.Numerics.Vector3( 0.034f, 0.039f, 0.054f ),
				Sky = "/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt01_cbm.ftex", SkyTint = new System.Numerics.Vector3( 0.168f, 0.184f, 0.245f ),
				FogDistance = 154, Night = true, LampExposure = 0.25f,
			}, rainy: true ),
			// Half past five: the sky alone, as the sun isn't up. That mission is flown, its people sent by its script, so the
			// midnight's stand guard; the lamps still burn.
			CampOmega( "camp_omega_dawn", "Camp Omega (Dawn)", "e20010", "e20010_area01", "e20010_route", "e20010_Seq10_SneakRouteSet", new MapLighting
			{
				SunPitch = 52.9f, SunYaw = 12.8f, Sun = System.Numerics.Vector3.Zero,
				Ambient = new System.Numerics.Vector3( 0.146f, 0.153f, 0.139f ),
				Sky = "/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt11_cbm.ftex", SkyTint = new System.Numerics.Vector3( 0.64f ),
				FogDistance = 250, Night = true, LampExposure = 0.125f,
			}, "e20040", "e20040_area" ),
			// Ten past seven, a clear morning with the sun low over the sea
			CampOmega( "camp_omega_morning", "Camp Omega (Morning)", "e20050", "e20050_area", "e20050_route", "e20050_route_d01,e20050_route_c01", new MapLighting
			{
				SunPitch = 19.5f, SunYaw = -58.5f, Sun = new System.Numerics.Vector3( 3.30f, 2.72f, 1.66f ) * 0.7f,
				Ambient = new System.Numerics.Vector3( 0.463f, 0.600f, 0.813f ) * 0.7f,
				Sky = "/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt02_cbm.ftex", SkyTint = new System.Numerics.Vector3( 4.9f ),
				FogDistance = 2000,
			} ),
			// Six in the evening. The sun is lower than the game lets its light come from: 15 degrees
			CampOmega( "camp_omega_dusk", "Camp Omega (Dusk)", "e20030", "e20030_area", "e20030_route", "e20030_routeSet_d01_basic01", new MapLighting
			{
				SunPitch = 15f, SunYaw = 106.9f, Sun = new System.Numerics.Vector3( 2.30f, 1.25f, 0.263f ) * 1.2f,
				Ambient = new System.Numerics.Vector3( 0.219f, 0.294f, 0.331f ) * 1.2f,
				Sky = "/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt21_cbm.ftex", SkyTint = new System.Numerics.Vector3( 3.3f ),
				FogDistance = 500,
			} ),
			// Midnight again, but dry under cloud
			CampOmega( "camp_omega_night_dry", "Camp Omega (Dry Night)", "e20060", "e20060_area", "e20060_route", "TppRouteSet_n,TppRouteSet_c", new MapLighting
			{
				SunPitch = 52.9f, SunYaw = 12.8f, Sun = new System.Numerics.Vector3( 0.038f, 0.042f, 0.049f ),
				Ambient = new System.Numerics.Vector3( 0.026f, 0.031f, 0.042f ),
				Sky = "/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt01_cbm.ftex", SkyTint = new System.Numerics.Vector3( 0.13f, 0.145f, 0.19f ),
				FogDistance = 100, Night = true, LampExposure = 0.3f,
				// Two searchlights more than the camp has
			}, more: "all" ),
			// The base at sea as the main mission's ending shows it, already burning. No sun, no moon and no sky: the fires and
			// lamps light it, and the light its probes measured, at the game's brightest exposure there (1/32)
			new MapEntry
			{
				Id = "mother_base", Title = "Mother Base", Location = "ombs",
				Packages = new[] { "/Assets/tpp/pack/location/ombs/pack_common/ombs_common.fpkd" },
				EffectSets = new[] { ("/Assets/tpp/pack/location/ombs/pack_common/ombs_common.fpkd", "/Assets/tpp/level/location/ombs/block_common/ombs_common_env.fox2") },
				Filmed = true,
				Start = new System.Numerics.Vector3( 0, 0.3f, 0 ), StartYaw = 0,
				Replaced = new[] { "/Assets/tpp/environ/object/old_mother_base/sea/ombs_seaa001/" },
				Lighting = BurningBase(),
			},
		};

		/// <summary>The old Mother Base's as it burns.</summary>
		internal static MapLighting BurningBase() => new MapLighting
		{
			SunPitch = 52.9f, SunYaw = 12.8f, Sun = System.Numerics.Vector3.Zero,
			Ambient = new System.Numerics.Vector3( 0.068f, 0.043f, 0.026f ),
			Sky = "/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt01_cbm.ftex", SkyTint = new System.Numerics.Vector3( 0.05f, 0.055f, 0.06f ),
			FogDistance = 500, Night = true, LampExposure = 1 / 32f,
		};

		const string Common = "/Assets/tpp/pack/location/gntn/pack_common/gntn_common.fpkd", Block = "/Assets/tpp/level/location/gntn/block_common/";

		static (string, string) Mission( string mission, string area, string set )
			=> ($"/Assets/tpp/pack/mission/extra/{mission}/{area}.fpkd", $"/Assets/tpp/level/mission/extra/{mission}/{mission}_{set}.fox2");

		/// <param name="mission">Whose people, vehicles and drums stand there.</param>
		/// <param name="more">More of the mission's files that place things, by the end of their names.</param>
		/// <param name="hour">Whose sounds and effects it has; the same mission's when left out.</param>
		static MapEntry CampOmega( string id, string title, string mission, string area, string routes, string routeSet, MapLighting lighting, string hour = null, string hourArea = null, bool rainy = false, params string[] more ) => new MapEntry
		{
			Id = id, Title = title, Location = "gntn", GroundFolder = "/Assets/tpp/common_source/fmtr/terrain/guantanamo",
			Packages = new[] { "/Assets/tpp/pack/location/gntn/gntn.fpkd", "/Assets/tpp/pack/location/gntn/pack_common/gntn_common.fpkd" },
			// Where the oil drums, the vehicles and the soldiers stand, and which routes these walk, is each mission's own affair
			MissionSets = Array.ConvertAll( Array.ConvertAll( more, set => $"/Assets/tpp/level/mission/extra/{mission}/{mission}_{set}.fox2" ).Concat( new[]
			{
				"/Assets/tpp/level/location/gntn/block_mission/gntn_common_drum.fox2",
				$"/Assets/tpp/level/mission/extra/{mission}/{mission}_area01_enemy.fox2",
				$"/Assets/tpp/level/mission/extra/{mission}/{routes}.fox2",
				$"/Assets/tpp/level/mission/extra/{mission}/{mission}_vehicle_locator_gntn.fox2",
			} ).ToArray(), file => ($"/Assets/tpp/pack/mission/extra/{mission}/{area}.fpkd", file) ),
			SoundSets = new[] { (Common, $"{Block}gntn_common_sound_se.fox2"), Mission( hour ?? mission, hourArea ?? area, "sound_se" ) },
			EffectSets = rainy
				// The storm's lightning is with its sky
				? new[] { (Common, $"{Block}gntn_common_effect.fox2"), Mission( mission, area, "effect" ), ($"/Assets/tpp/pack/mission/extra/{mission}/{area}.fpkd", $"{Block}gntn_nightRain_sky.fox2") }
				: new[] { (Common, $"{Block}gntn_common_effect.fox2"), Mission( hour ?? mission, hourArea ?? area, "effect" ) },
			Rainy = rainy,
			SoundGrid = "/Assets/tpp/sound/ambient/gntn/gntn.adm",
			Routes = $"/tpp/convert/pack/mission/extra/{mission}/#steam/{area}.frt", RouteSet = routeSet,
			// The first checkpoint of Ground Zeroes' main mission, on the cliffs
			Start = new System.Numerics.Vector3( -218.99f, 38.64f, 297.92f ), StartYaw = 133,
			// Flat sheets of sea to the horizon; the engine's own sea is drawn instead
			Replaced = new[] { "/Assets/tpp/environ/object/guantanamo/sea/gntn_seaa001/" },
			CutsceneLights = new[] { "Spot_keyMoon" },
			Lighting = lighting,
		};

		/// <summary>The Phantom Pain's.</summary>
		public static readonly MapEntry[] ThePhantomPain =
		{
			new MapEntry
			{
				Id = "cyprus_hospital", Title = "Cyprus Hospital", Location = "cypr", Packages = Cyprus(),
				Start = new System.Numerics.Vector3( -40, 105.5f, -1714 ), StartYaw = 0, 
				SoundSets = new[] { (Cyprus()[0], "/Assets/tpp/level/location/cypr/block_common/cypr_common_sound_se.fox2") },
				EffectSets = CyprusEffects(),
				Lighting = ClearNight( 700 ),
			},
			Platforms( "command", "Command", 0, 9f, -42.5f, -12 ), Platforms( "combat", "Combat", 1, 1169f, -630.3f, -57 ), Platforms( "rnd", "R&D", 2, 1212.6f, 343f, -147 ), Platforms( "support", "Support", 3, 362.5f, 905.6f, 168 ),
			Platforms( "medical", "Medical", 4, -160.8f, -993.6f, 33 ), Platforms( "intel", "Intel", 5, -717.7f, 560f, 123 ), Platforms( "base_dev", "Base Development", 6, -788.9f, -381.4f, 78 ),
			Platforms( "command_night", "Command, Night", 0, 9f, -42.5f, -12, night: true ),
			Platforms( "quarantine", "Quarantine Platform", 7, -162.6f, -2105f, -12 ), QuarantineFacility(),
			Platforms( "animals", "Animal Conservation Platform", 0, 9f, -42.5f, -12, layout: MotherBase.Animals ),
			Land( "afghanistan", "Afghanistan", "afgh", "f30010", 616, 1123, -72 ), Land( "africa", "Africa", "mafr", "f30020", 869, -82, 148 ),
		};

		/// <summary>An open world on a clear day. One starts at x, z, on whatever ground is there.</summary>
		static MapEntry Land( string id, string title, string code, string mission, float x, float z, float yaw )
		{
			string common = $"/Assets/tpp/pack/location/{code}/pack_common/{code}_common.fpkd";
			return new MapEntry
			{
				Id = id, Title = title, Location = code, Mission = mission, Open = true, Packages = new[] { common }, Start = new System.Numerics.Vector3( x, float.NaN, z ), StartYaw = yaw,
				Lighting = new MapLighting
				{
					SunPitch = 48, SunYaw = 125, Sun = new System.Numerics.Vector3( 3.2f, 2.9f, 2.4f ), Ambient = new System.Numerics.Vector3( 0.46f, 0.52f, 0.62f ),
					Painted = new MapSky
					{
						Zenith = new System.Numerics.Vector3( 0.15f, 0.28f, 0.55f ), Horizon = new System.Numerics.Vector3( 0.72f, 0.78f, 0.86f ), Glow = new System.Numerics.Vector3( 0.9f, 0.8f, 0.6f ),
						CloudLit = new System.Numerics.Vector3( 1.5f, 1.48f, 1.42f ), CloudDark = new System.Numerics.Vector3( 0.6f, 0.62f, 0.66f ), Cover = 0.35f, Disc = 1.2f,
					},
					SkyTint = System.Numerics.Vector3.One, FogDistance = 5000,
				},
			};
		}

		/// <summary>A moonlit night of The Phantom Pain's, its brightness picked by hand.</summary>
		static MapLighting ClearNight( float fog ) => new MapLighting
		{
			SunPitch = 38, SunYaw = 200, Sun = new System.Numerics.Vector3( 0.10f, 0.125f, 0.165f ), Ambient = new System.Numerics.Vector3( 0.030f, 0.036f, 0.047f ),
			Painted = new MapSky
			{
				Zenith = new System.Numerics.Vector3( 0.006f, 0.010f, 0.022f ), Horizon = new System.Numerics.Vector3( 0.022f, 0.030f, 0.046f ), Glow = new System.Numerics.Vector3( 0.05f, 0.06f, 0.08f ),
				CloudLit = new System.Numerics.Vector3( 0.055f, 0.063f, 0.08f ), CloudDark = new System.Numerics.Vector3( 0.010f, 0.013f, 0.02f ), Cover = 0.62f, Moon = true, Disc = 2.2f, Stars = 0.6f,
			},
			SkyTint = System.Numerics.Vector3.One, FogDistance = fog, Night = true, LampExposure = 0.125f,
		};

		/// <summary>The hospital inside Mother Base's Quarantine Platform: a place of its own, around zero.</summary>
		static MapEntry QuarantineFacility()
		{
			const string Pack = "/Assets/tpp/pack/location/mbqf/pack_common/mbqf_common.fpkd";
			return new MapEntry
			{
				Id = "quarantine_facility", Title = "Quarantine Facility", Location = "mbqf", Packages = new[] { Pack }, Start = new System.Numerics.Vector3( 1, 0.1f, 25 ), StartYaw = 180,
				SoundSets = new[] { (Pack, "/Assets/tpp/level/location/mbqf/block_common/mbqf_common_sound_se.fox2") },
				EffectSets = new[] { (Pack, "/Assets/tpp/level/location/mtbs/block_large/mtbs_qrntnFacility_effect.fox2") },
				Lighting = ClearNight( 700 ),
			};
		}

		/// <summary>What the visit to the animals adds: them, and the signs of what lives where.</summary>
		const string Zoo = "/Assets/tpp/pack/mission2/free/f30150/f30150.fpkd";

		/// <summary>Mother Base with one group of its platforms whole, on a clear day; one starts on a helipad (x, z). Picked by hand: which layout, the hour and its colours.</summary>
		static MapEntry Platforms( string id, string title, int cluster, float x, float z, float yaw, bool night = false, string layout = "00003" )
		{
			const string Pack = "/Assets/tpp/pack/location/mtbs/pack_common/mtbs_common.fpkd", Block = "/Assets/tpp/level/location/mtbs/block_common/mtbs_common_";
			return new MapEntry
			{
				Id = $"mother_base_{id}", Title = $"Mother Base ({title})", Location = "mtbs", Base = (layout, cluster), Packages = MotherBase.Packages( layout, cluster ),
				MissionSets = layout == MotherBase.Animals ? new[] { (Pack, Block + "see.fox2"), (Zoo, "/Assets/tpp/level/mission2/free/f30150/f30150_asset.fox2"), (Zoo, "/Assets/tpp/level/mission2/free/f30150/f30150_animal.fox2") } : new[] { (Pack, Block + "see.fox2") }, Start = new System.Numerics.Vector3( x, 0.3f, z ), StartYaw = yaw, SoundSets = new[] { (Pack, Block + "sound_se.fox2") },
				Lighting = night ? ClearNight( 3000 ) : new MapLighting
				{
					SunPitch = 48, SunYaw = 125, Sun = new System.Numerics.Vector3( 3.1f, 2.9f, 2.5f ), Ambient = new System.Numerics.Vector3( 0.42f, 0.52f, 0.68f ),
					Painted = new MapSky
					{
						Zenith = new System.Numerics.Vector3( 0.13f, 0.27f, 0.58f ), Horizon = new System.Numerics.Vector3( 0.62f, 0.76f, 0.92f ), Glow = new System.Numerics.Vector3( 0.9f, 0.8f, 0.6f ),
						CloudLit = new System.Numerics.Vector3( 1.5f, 1.5f, 1.48f ), CloudDark = new System.Numerics.Vector3( 0.55f, 0.6f, 0.68f ), Cover = 0.5f, Disc = 1.2f,
					},
					SkyTint = System.Numerics.Vector3.One, FogDistance = 6000,
				},
			};
		}

		static string[] Cyprus()
		{
			const string pack = "/Assets/tpp/pack/location/cypr/";
			var result = new List<string> { pack + "pack_common/cypr_common.fpkd", pack + "pack_large/cypr_l_stage_01.fpkd", pack + "pack_large/cypr_l_stage_02.fpkd" };
			for ( int i = 1; i <= 9; i++ ) result.Add( $"{pack}pack_small/cypr_s_stage_0{i}.fpkd" );
			return result.ToArray();
		}

		static (string, string)[] CyprusEffects()
		{
			const string pack = "/Assets/tpp/pack/location/cypr/", block = "/Assets/tpp/level/location/cypr/";
			var result = new List<(string, string)> { (pack + "pack_common/cypr_common.fpkd", block + "block_common/cypr_common_effect.fox2") };
			foreach ( int i in new[] { 1, 2, 6, 8 } ) result.Add( ($"{pack}pack_small/cypr_s_stage_0{i}.fpkd", $"{block}block_small/0{i}/cypr_0{i}_asset.fox2") );
			return result.ToArray();
		}

		/// <summary>The levels a game can have.</summary>
		public static MapEntry[] Of( FoxGame game ) => game switch { FoxGame.Gz => GroundZeroes, FoxGame.Tpp => ThePhantomPain, FoxGame.Survive => SurviveMaps.All, _ => Array.Empty<MapEntry>() };

		/// <summary>The level of that name in any of the games; null when there is none.</summary>
		public static MapEntry Find( string id ) => Array.Find( GroundZeroes, m => m.Id == id ) ?? Array.Find( ThePhantomPain, m => m.Id == id ) ?? Array.Find( SurviveMaps.All, m => m.Id == id );

		/// <summary>The levels of <paramref name="maps"/> whose packages are all in the archives.</summary>
		public static IEnumerable<MapEntry> Available( IEnumerable<MapEntry> maps, PackageIndex packages )
		{
			foreach ( var map in maps )
				if ( Array.TrueForAll( map.Packages, p => packages.TryGetPackage( p, out _ ) ) ) yield return map;
		}

		/// <summary>Reads everything a level places. A DataSet that can't be read is a problem, not a failure.</summary>
		public static MapPlacements Read( MapEntry map, PackageIndex packages, FoxDataNames names )
		{
			var placements = Start( map, packages, names, null );
			AddPackages( placements, map, packages, names, map.Packages );
			foreach ( var (package, path) in map.MissionSets )
			{
				if ( !packages.TryGet( package, path, out var file ) )
				{
					// Two missions have no drums
					if ( path.EndsWith( "_drum.fox2", StringComparison.Ordinal ) ) continue;
					placements.Problems.Add( $"{path} isn't in {package}" );
					continue;
				}
				try
				{
					placements.Add( file.Path, FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) );
				}
				catch ( InvalidDataException e )
				{
					placements.Problems.Add( $"{file.Path}: {e.Message}" );
				}
			}
			if ( map.Base is { } ours )
			{
				placements.Settle();
				foreach ( var (path, set) in MotherBase.Read( ours.Layout, ours.Cluster, packages, names, placements.Problems ) )
				{
					placements.Add( path, set );
					placements.Settle();
				}
				foreach ( var (model, geom, place) in MotherBase.ReadFar( ours.Layout, ours.Cluster, packages, names, placements.Problems ) ) placements.AddFar( model, geom, place );
			}
			placements.SortFixtures();
			placements.SortDecals();
			AddRoutes( map, packages, placements );
			Finish( placements, map );
			return placements;
		}

		/// <summary>Reads some of an open world's packages; what they refer to across them is in <paramref name="common"/>.</summary>
		public static MapPlacements ReadPackages( MapEntry map, PackageIndex packages, FoxDataNames names, IEnumerable<string> paths, MapPlacements common, bool onlyNear )
		{
			var placements = Start( map, packages, names, common );
			placements.OnlyNear = onlyNear;
			AddPackages( placements, map, packages, names, paths );
			if ( onlyNear ) return placements;
			placements.SortFixtures();
			placements.SortDecals();
			Finish( placements, map );
			return placements;
		}

		static MapPlacements Start( MapEntry map, PackageIndex packages, FoxDataNames names, MapPlacements common ) =>
			new MapPlacements( path => packages.TryGet( path, out var file ) ? FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) : null,
				path => packages.TryGet( path, out var file ) ? packages.ReadMemory( file ) : (ReadOnlyMemory<byte>?)null, map.Lighting.Night, common );

		static void AddPackages( MapPlacements placements, MapEntry map, PackageIndex packages, FoxDataNames names, IEnumerable<string> paths )
		{
			foreach ( var path in paths )
			{
				if ( !packages.TryGetPackage( path, out var package ) ) throw new FileNotFoundException( $"{path} isn't in the archives" );
				foreach ( var file in package.Files )
				{
					if ( file.Extension != "fox2" || placements.OnlyNear == true && !file.Path.EndsWith( "_objBrush.fox2", StringComparison.Ordinal ) ) continue;
					try
					{
						// The Phantom Pain's list has every light of the DataSet that is meant for a PC
						bool all = packages.TryGet( file.Path.Replace( ".fox2", "_fox2_grxla_win.grxla" ), out var lights );
						placements.Add( file.Path, FoxDataSet.Read( packages.ReadMemory( file ).Span, names ), withLights: !all );
						if ( map.Lighting.Night && (all || packages.TryGet( LightList( file.Path ), out lights )) ) placements.Lights.AddRange( LightArrayFile.Read( packages.ReadMemory( lights ).Span ) );
					}
					catch ( InvalidDataException e )
					{
						placements.Problems.Add( $"{file.Path}: {e.Message}" );
					}
				}
			}
		}

		static void Finish( MapPlacements placements, MapEntry map )
		{
			placements.AddWater();
			placements.Models.RemoveAll( m => Array.Exists( map.Replaced, r => m.Model.StartsWith( r, StringComparison.OrdinalIgnoreCase ) ) );
			if ( map.Filmed ) foreach ( var model in placements.Models ) model.Lit = true;
			// Some are switched off in the data, and a few too small to matter
			if ( map.Lighting.Night ) placements.Lights.RemoveAll( l => !l.Enabled || l.OuterRange < 0.3f || l.Lumen <= 0 || l.Spot && l.OuterAngle <= 0 || Array.Exists( map.CutsceneLights, c => l.Name != null && l.Name.StartsWith( c, StringComparison.Ordinal ) ) );
			else placements.Lights.Clear();
		}

		static void AddRoutes( MapEntry map, PackageIndex packages, MapPlacements placements )
		{
			if ( map.Routes == null ) return;
			try
			{
				var set = new List<string>();
				foreach ( var name in map.RouteSet.Split( ',' ) )
					if ( placements.RouteSets.TryGetValue( name, out var some ) ) set.AddRange( some );
					else placements.Problems.Add( $"no list of routes {name}" );
				if ( !packages.TryGet( map.Routes, out var file ) ) placements.Problems.Add( $"{map.Routes} not found" );
				else MapRouting.Assign( placements.Soldiers, set, RouteFile.Read( packages.ReadMemory( file ).Span ) );
			}
			catch ( InvalidDataException e )
			{
				placements.Problems.Add( $"{map.Routes}: {e.Message}" );
			}
		}

		/// <summary>Where the lights of a DataSet are, built for the PC: "/Assets/tpp/x.fox2" has "/tpp/release/x.fox2.steam.grxla".</summary>
		static string LightList( string set ) => set.Replace( "/Assets/tpp/", "/tpp/release/" ) + ".steam.grxla";

		/// <summary>A ground material's colour, normal and specular map; null for one the game hasn't got.</summary>
		public static FtexSource[] GroundTextures( MapEntry map, MapPlacements placements, byte id, FileIndex index )
		{
			var result = new FtexSource[3];
			var material = placements.GroundMaterials[id];
			if ( placements.GroundSheets != null )
			{
				for ( int i = 0; i < 3; i++ )
					if ( index.TryGet( placements.GroundSheets[i], out var sheet ) )
					{
						result[i] = TextureLibrary.FromArchive( sheet );
						result[i].Square = id;
					}
				return result;
			}
			var endings = new[] { "bsm", "nrm", "srm" };
			for ( int i = 0; i < 3; i++ )
				if ( index.TryGet( $"{map.GroundFolder}/{material.Name}/sourceimages/{material.Name}_{endings[i]}.ftex", out var location ) ) result[i] = TextureLibrary.FromArchive( location );
			return result;
		}

		/// <summary>The level's invisible walls in s&amp;box space: what stops the player and is nothing one sees.</summary>
		public static List<GeomShape> ReadWalls( MapPlacements placements, PackageIndex packages )
		{
			var result = new List<GeomShape>();
			foreach ( var (path, root) in placements.Walls )
			{
				try
				{
					if ( !packages.TryGet( path, out var file ) )
					{
						placements.Problems.Add( $"{path} not found" );
						continue;
					}
					foreach ( var shape in GeomFile.Read( packages.ReadMemory( file ).Span, GeomTags.Player ).Shapes )
					{
						if ( (shape.Tags & GeomTags.Character) == 0 ) continue;
						for ( int i = 0; i < shape.Points.Length; i++ ) shape.Points[i] = FmdlCoordinates.Position( root is { } place ? System.Numerics.Vector3.Transform( shape.Points[i], place ) : shape.Points[i] );
						result.Add( shape );
					}
				}
				catch ( InvalidDataException e )
				{
					placements.Problems.Add( $"{path}: {e.Message}" );
				}
			}
			return result;
		}

		/// <summary>The level's ground, tiles joined; null when it has none. Unreadable tiles are left out and reported.</summary>
		public static TerrainMesh ReadTerrain( MapPlacements placements, PackageIndex packages )
		{
			if ( placements.Terrain.Count == 0 ) return null;
			TerrainGrid world = null;
			var tiles = new List<TerrainGrid>();
			if ( placements.WorldTerrain != null )
			{
				if ( packages.TryGet( placements.WorldTerrain, out var file ) ) world = TerrainFile.ReadWorld( packages.ReadMemory( file ).Span );
				else placements.Problems.Add( $"{placements.WorldTerrain} not found" );
			}
			foreach ( var tile in placements.Terrain )
			{
				try
				{
					if ( packages.TryGet( tile.File, out var file ) ) tiles.Add( TerrainFile.ReadTile( packages.ReadMemory( file ).Span, tile.Origin ) );
					else placements.Problems.Add( $"{tile.File} not found" );
				}
				catch ( InvalidDataException e )
				{
					placements.Problems.Add( $"{tile.File}: {e.Message}" );
				}
			}
			return tiles.Count == 0 ? null : new TerrainMesh( tiles, world, placements.GroundRepeat );
		}
	}
}
