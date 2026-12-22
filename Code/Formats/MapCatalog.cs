using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>How a level is lit: the sun, the light from the sky, the sky itself and the haze.</summary>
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

		/// <summary>The folder of the ground's textures: "name/sourceimages/name_bsm.ftex" for each material.</summary>
		public string GroundFolder;

		public MapLighting Lighting;

		/// <summary>Models left out, as something of s&amp;box's stands in for them (path beginnings).</summary>
		public string[] Replaced = Array.Empty<string>();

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
			new MapEntry
			{
				Id = "camp_omega", Title = "Camp Omega", Location = "gntn", GroundFolder = "/Assets/tpp/common_source/fmtr/terrain/guantanamo",
				Packages = new[] { "/Assets/tpp/pack/location/gntn/gntn.fpkd", "/Assets/tpp/pack/location/gntn/pack_common/gntn_common.fpkd" },
				// The first checkpoint of Ground Zeroes' main mission, on the cliffs
				Start = new System.Numerics.Vector3( -218.99f, 38.64f, 297.92f ), StartYaw = 133,
				// Flat sheets of sea to the horizon; the engine's own sea is drawn instead
				Replaced = new[] { "/Assets/tpp/environ/object/guantanamo/sea/gntn_seaa001/" },
				// Two in the afternoon under cloud, the hour of the first side operation: the sun's place from the level's
				// latitude and date, colours from its light tables, haze from its weather curve. The game exposes for the scene
				// by itself; one exposure (Exposure) is picked here to sit well with s&box's.
				Lighting = new MapLighting
				{
					SunPitch = 61.2f, SunYaw = 126.3f, Sun = new System.Numerics.Vector3( 2.97f, 2.76f, 2.47f ) * Exposure,
					Ambient = new System.Numerics.Vector3( 1.09f, 1.10f, 1.23f ) * Exposure,
					Sky = "/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt01_cbm.ftex", SkyTint = new System.Numerics.Vector3( 5.59f, 5.58f, 6.41f ) * Exposure,
					FogDistance = 286,
				},
			},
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
			var placements = new MapPlacements( path => packages.TryGet( path, out var file ) ? FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) : null );
			foreach ( var path in map.Packages )
			{
				if ( !packages.TryGetPackage( path, out var package ) ) throw new FileNotFoundException( $"{path} isn't in the archives" );
				foreach ( var file in package.Files )
				{
					if ( file.Extension != "fox2" ) continue;
					try
					{
						placements.Add( file.Path, FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) );
					}
					catch ( InvalidDataException e )
					{
						placements.Problems.Add( $"{file.Path}: {e.Message}" );
					}
				}
			}
			placements.Models.RemoveAll( m => Array.Exists( map.Replaced, r => m.Model.StartsWith( r, StringComparison.OrdinalIgnoreCase ) ) );
			return placements;
		}

		/// <summary>A ground material's colour, normal and specular map; null for one the game hasn't got.</summary>
		public static FtexSource[] GroundTextures( MapEntry map, MapGroundMaterial material, FileIndex index )
		{
			var result = new FtexSource[3];
			var endings = new[] { "bsm", "nrm", "srm" };
			for ( int i = 0; i < 3; i++ )
				if ( index.TryGet( $"{map.GroundFolder}/{material.Name}/sourceimages/{material.Name}_{endings[i]}.ftex", out var location ) ) result[i] = TextureLibrary.FromArchive( location );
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
