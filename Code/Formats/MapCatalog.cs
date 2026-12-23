using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>How a level is lit: the sun or moon, the light from the sky, the sky itself and the haze.</summary>
	public sealed class MapLighting
	{
		/// <summary>Which way sunlight travels, as s&amp;box angles, and its linear colour.</summary>
		public float SunPitch, SunYaw;
		public System.Numerics.Vector3 Sun;

		/// <summary>Linear light from all round.</summary>
		public System.Numerics.Vector3 Ambient;

		/// <summary>The sky's cube map (.ftex) and what it is multiplied by.</summary>
		public string Sky;
		public System.Numerics.Vector3 SkyTint;

		/// <summary>Metres after which haze hides 63% of what is behind it.</summary>
		public float FogDistance;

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

		/// <summary>The data packages (.fpkd) whose DataSets place the level.</summary>
		public string[] Packages;

		/// <summary>DataSets of a mission's that belong to the level all the same: its package and the file inside.</summary>
		public (string Package, string File)[] MissionSets = Array.Empty<(string, string)>();

		/// <summary>The routes of its soldiers (.frt), and the list of those in use when the mission starts.</summary>
		public string Routes, RouteSet;

		/// <summary>The folder of the ground's textures: "name/sourceimages/name_bsm.ftex" for each material.</summary>
		public string GroundFolder;

		/// <summary>The DataSets that place its sounds and its effects, as (package, file); the grid of what its open ground sounds like (.adm).</summary>
		public (string Package, string File)[] SoundSets = Array.Empty<(string, string)>(), EffectSets = Array.Empty<(string, string)>();
		public string SoundGrid;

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
			} ),
		};

		const string Common = "/Assets/tpp/pack/location/gntn/pack_common/gntn_common.fpkd", Block = "/Assets/tpp/level/location/gntn/block_common/";

		static (string, string) Mission( string mission, string area, string set )
			=> ($"/Assets/tpp/pack/mission/extra/{mission}/{area}.fpkd", $"/Assets/tpp/level/mission/extra/{mission}/{mission}_{set}.fox2");

		static MapEntry CampOmega( string id, string title, string mission, string area, string routes, string routeSet, MapLighting lighting ) => new MapEntry
		{
			Id = id, Title = title, Location = "gntn", GroundFolder = "/Assets/tpp/common_source/fmtr/terrain/guantanamo",
			Packages = new[] { "/Assets/tpp/pack/location/gntn/gntn.fpkd", "/Assets/tpp/pack/location/gntn/pack_common/gntn_common.fpkd" },
			// Where the oil drums, the vehicles and the soldiers stand, and which routes these walk, is each mission's own affair
			MissionSets = Array.ConvertAll( new[]
			{
				"/Assets/tpp/level/location/gntn/block_mission/gntn_common_drum.fox2",
				$"/Assets/tpp/level/mission/extra/{mission}/{mission}_area01_enemy.fox2",
				$"/Assets/tpp/level/mission/extra/{mission}/{routes}.fox2",
				$"/Assets/tpp/level/mission/extra/{mission}/{mission}_vehicle_locator_gntn.fox2",
			}, file => ($"/Assets/tpp/pack/mission/extra/{mission}/{area}.fpkd", file) ),
			SoundSets = new[] { (Common, $"{Block}gntn_common_sound_se.fox2"), Mission( mission, area, "sound_se" ) },
			EffectSets = lighting.Night
				// The storm's lightning is with its sky
				? new[] { (Common, $"{Block}gntn_common_effect.fox2"), Mission( mission, area, "effect" ), ($"/Assets/tpp/pack/mission/extra/{mission}/{area}.fpkd", $"{Block}gntn_nightRain_sky.fox2") }
				: new[] { (Common, $"{Block}gntn_common_effect.fox2"), Mission( mission, area, "effect" ) },
			Rainy = lighting.Night,
			SoundGrid = "/Assets/tpp/sound/ambient/gntn/gntn.adm",
			Routes = $"/tpp/convert/pack/mission/extra/{mission}/#steam/{area}.frt", RouteSet = routeSet,
			// The first checkpoint of Ground Zeroes' main mission, on the cliffs
			Start = new System.Numerics.Vector3( -218.99f, 38.64f, 297.92f ), StartYaw = 133,
			// Flat sheets of sea to the horizon; the engine's own sea is drawn instead
			Replaced = new[] { "/Assets/tpp/environ/object/guantanamo/sea/gntn_seaa001/" },
			CutsceneLights = new[] { "Spot_keyMoon" },
			Lighting = lighting,
		};

		/// <summary>The levels of <paramref name="maps"/> whose packages are all in the archives.</summary>
		public static IEnumerable<MapEntry> Available( IEnumerable<MapEntry> maps, PackageIndex packages )
		{
			foreach ( var map in maps )
				if ( Array.TrueForAll( map.Packages, p => packages.TryGetPackage( p, out _ ) ) ) yield return map;
		}

		/// <summary>Reads everything a level places. A DataSet that can't be read is a problem, not a failure.</summary>
		public static MapPlacements Read( MapEntry map, PackageIndex packages, FoxDataNames names )
		{
			var placements = new MapPlacements( path => packages.TryGet( path, out var file ) ? FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) : null,
				path => packages.TryGet( path, out var file ) ? packages.ReadMemory( file ) : (ReadOnlyMemory<byte>?)null, map.Lighting.Night );
			foreach ( var path in map.Packages )
			{
				if ( !packages.TryGetPackage( path, out var package ) ) throw new FileNotFoundException( $"{path} isn't in the archives" );
				foreach ( var file in package.Files )
				{
					if ( file.Extension != "fox2" ) continue;
					try
					{
						placements.Add( file.Path, FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) );
						if ( map.Lighting.Night && packages.TryGet( LightList( file.Path ), out var lights ) ) placements.Lights.AddRange( LightArrayFile.Read( packages.ReadMemory( lights ).Span ) );
					}
					catch ( InvalidDataException e )
					{
						placements.Problems.Add( $"{file.Path}: {e.Message}" );
					}
				}
			}
			foreach ( var (package, path) in map.MissionSets )
			{
				if ( !packages.TryGet( package, path, out var file ) )
				{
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
			placements.SortFixtures();
			placements.SortDecals();
			AddRoutes( map, packages, placements );
			placements.Models.RemoveAll( m => Array.Exists( map.Replaced, r => m.Model.StartsWith( r, StringComparison.OrdinalIgnoreCase ) ) );
			// Some are switched off in the data, and a few too small to matter
			if ( map.Lighting.Night ) placements.Lights.RemoveAll( l => !l.Enabled || l.OuterRange < 0.3f || Array.Exists( map.CutsceneLights, c => l.Name != null && l.Name.StartsWith( c, StringComparison.Ordinal ) ) );
			else placements.Lights.Clear();
			return placements;
		}

		static void AddRoutes( MapEntry map, PackageIndex packages, MapPlacements placements )
		{
			if ( map.Routes == null ) return;
			try
			{
				if ( !placements.RouteSets.TryGetValue( map.RouteSet, out var set ) ) placements.Problems.Add( $"no list of routes {map.RouteSet}" );
				else if ( !packages.TryGet( map.Routes, out var file ) ) placements.Problems.Add( $"{map.Routes} not found" );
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
		public static FtexSource[] GroundTextures( MapEntry map, MapGroundMaterial material, FileIndex index )
		{
			var result = new FtexSource[3];
			var endings = new[] { "bsm", "nrm", "srm" };
			for ( int i = 0; i < 3; i++ )
				if ( index.TryGet( $"{map.GroundFolder}/{material.Name}/sourceimages/{material.Name}_{endings[i]}.ftex", out var location ) ) result[i] = TextureLibrary.FromArchive( location );
			return result;
		}

		/// <summary>The level's invisible walls in s&amp;box space: what stops the player and is nothing one sees.</summary>
		public static List<GeomShape> ReadWalls( MapPlacements placements, PackageIndex packages )
		{
			var result = new List<GeomShape>();
			foreach ( var path in placements.Walls )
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
						for ( int i = 0; i < shape.Points.Length; i++ ) shape.Points[i] = FmdlCoordinates.Position( shape.Points[i] );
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
