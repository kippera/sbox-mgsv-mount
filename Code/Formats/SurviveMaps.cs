using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// Metal Gear Survive's levels. Its land is cut from The Phantom Pain's: the same 64 x 64 squares of 128 m with the same numbers,
	/// of which it has only those one plays on, in packages laid out the same under folders of its own (docs/SURVIVE_MAPS_RESEARCH.md).
	/// </summary>
	public static class SurviveMaps
	{
		public static readonly MapEntry[] All =
		{
			// Starts before the base camp's pad, the same in Africa, below the village, on the road to the airport
			Land( "dite_afghanistan", "Dite (Afghanistan)", "afgh", -450, 2275, 180, new[] { "mission/free/f30010/f30010", "location/afgh/pack_mission/dungeon/dungeon1/afgh_dungeon1_zombieWCS01", "location/afgh/pack_mission/large/field/afgh_field_boss01", "location/afgh/pack_mission/large/village/afgh_village_boss01" } ),
			Land( "dite_africa", "Dite (Africa)", "mafr", 2836, -900, 90, new[] { "mission/free/f30020/f30020", "location/mafr/pack_mission/dungeon/dungeon1/mafr_dungeon1_zombieWCS01", "location/mafr/pack_mission/large/diamond/mafr_diamond_boss01", "location/mafr/pack_mission/large/diamond/mafr_diamond_boss02" }, "tpp" ),
			Land( "dite_savannah", "Dite (Savannah)", "ssav", 850, -68, 180, new[] { "mission/coop/c20710/c20710" }, dust: 160 ),
			MotherBase(),
			Land( "dite_airport", "Dite (Airport)", "spfc", 766, 1336, 150, new[] { "mission/coop/c20610/c20610" }, dust: 160 ),
		};

		const string Ombs = "/Assets/ssd/pack/location/ombs/pack_common/ombs_common.fpkd", OmbsBlock = "/Assets/ssd/level/location/ombs/block_common/ombs_common_";

		/// <summary>
		/// The Mother Base of Ground Zeroes' end, broken and on fire, by night: the prologue's first scenes. All of it is in one package.
		/// Those are played as cutscenes, so where one starts is picked here: on the middle one of three platforms that bridges still join.
		/// </summary>
		static MapEntry MotherBase() => new MapEntry
		{
			Id = "ombs", Title = "Mother Base (Prologue)", Location = "ombs", Packages = new[] { Ombs }, Start = new Vector3( 164, 2.1f, 287 ), StartYaw = -120,
			EffectSets = new[] { (Ombs, OmbsBlock + "effect.fox2") },
			// As in Ground Zeroes, which has the same scene: solid as it looks, and lit by its fires
			Filmed = true, Lighting = Burning(),
		};

		/// <summary>Survive hasn't the picture of Ground Zeroes' night sky, so one as dark is painted: closed clouds, lit a little from below.</summary>
		static MapLighting Burning()
		{
			var lighting = MapCatalog.BurningBase();
			lighting.Sky = null;
			lighting.SkyTint = Vector3.One;
			lighting.Painted = new MapSky
			{
				Zenith = new Vector3( 0.004f, 0.005f, 0.008f ), Horizon = new Vector3( 0.020f, 0.015f, 0.012f ), Glow = new Vector3( 0.012f, 0.008f, 0.005f ),
				CloudLit = new Vector3( 0.022f, 0.019f, 0.018f ), CloudDark = new Vector3( 0.005f, 0.005f, 0.006f ), Cover = 0.85f,
			};
			return lighting;
		}

		/// <summary>Under a dusty sky, its light picked by hand. One starts at x, z, on whatever ground is there.</summary>
		/// <param name="dust">How far one sees in the Dust (a guess, as the light): the co-op's two have no clearing on their land, and must be played in.</param>
		/// <param name="creatures">Packages with the creatures that are about, and the bosses its script brings in.</param>
		/// <param name="inner">Whose folders the files inside the packages name: those of Africa kept The Phantom Pain's.</param>
		static MapEntry Land( string id, string title, string code, float x, float z, float yaw, string[] creatures, string inner = "ssd", float dust = 45 ) => new MapEntry
		{
			Id = id, Title = title, Location = code, Open = true, Partial = true,
			CreaturePackages = Array.ConvertAll( creatures, c => $"/Assets/ssd/pack/{c}.fpkd" ),
			PackFolder = "/Assets/ssd/pack/", LevelFolder = $"/Assets/{inner}/level/", SoundGrids = $"/Assets/{inner}/sound/ambient/{code}/{code}",
			Packages = new[] { $"/Assets/ssd/pack/location/{code}/pack_common/{code}_common.fpkd" }, Start = new Vector3( x, float.NaN, z ), StartYaw = yaw,
			Lighting = new MapLighting
			{
				SunPitch = 42, SunYaw = 125, Sun = new Vector3( 2.5f, 2.2f, 1.75f ), Ambient = new Vector3( 0.52f, 0.52f, 0.50f ),
				Painted = new MapSky
				{
					Zenith = new Vector3( 0.30f, 0.36f, 0.44f ), Horizon = new Vector3( 0.74f, 0.70f, 0.62f ), Glow = new Vector3( 0.9f, 0.75f, 0.5f ),
					CloudLit = new Vector3( 1.2f, 1.13f, 1.0f ), CloudDark = new Vector3( 0.52f, 0.50f, 0.46f ), Cover = 0.55f, Disc = 1.2f,
				},
				SkyTint = Vector3.One, FogDistance = 1800, DustDistance = dust,
			},
		};

		/// <summary>What the game puts in place of another later in its story, on the same spot: the base's second AI.</summary>
		static readonly string[] Later = { "aip1_main0_def" };

		/// <summary>
		/// What only a whole land of Survive's has: things of the common package (the base's machines, the mountains round Africa).
		/// </summary>
		internal static void Complete( OpenWorld world )
		{
			foreach ( var thing in world.Common.Everything )
			{
				string name = Path.GetFileNameWithoutExtension( thing.Model );
				if ( Array.IndexOf( Later, name ) >= 0 ) continue;
				if ( name.Contains( "_mntn" ) || name.Contains( "_clff" ) )
				{
					world.Far.Add( new WorldFar { Model = thing.Model, Place = thing } );
					continue;
				}
				int column = Unit( thing.Position.Y ), row = Unit( thing.Position.X );
				if ( column < 0 || row < 0 || column >= OpenWorld.Units || row >= OpenWorld.Units ) continue;
				int number = row * OpenWorld.Units + column;
				if ( !world.Shared.TryGetValue( number, out var things ) ) world.Shared[number] = things = new List<MapPlacement>();
				things.Add( thing );
			}
			static int Unit( float at ) => (int)MathF.Floor( (at / FmdlCoordinates.Scale - OpenWorld.Edge) / (OpenWorld.Cell * OpenWorld.Unit) );
		}

		/// <summary>How many samples of a square made from the coarse ground bend towards the fine ground beside it.</summary>
		const int Bend = 16;

		/// <summary>
		/// A tile of fine ground for a square the game has none of, from the coarse one: its heights in between, bent to meet the squares
		/// beside it that have their own; its materials as they are there. Both keep four materials for every 64 m.
		/// </summary>
		/// <param name="beside">The fine ground so many columns and rows on; null where there is none.</param>
		public static TerrainGrid TileFrom( TerrainGrid coarse, Vector2 origin, Func<int, int, TerrainGrid> beside )
		{
			const int side = TerrainFile.TileSamples;
			var tile = new TerrainGrid { Width = side, Height = side, Step = TerrainFile.TileStep, Origin = origin, Heights = new float[side * side], Weights = new byte[side * side * 4], Materials = new byte[side / TerrainGrid.Cluster * (side / TerrainGrid.Cluster) * 4] };
			// The coarse ground ends at its last sample, a step before the last square does
			float right = coarse.Origin.X + (coarse.Width - 1) * coarse.Step, bottom = coarse.Origin.Y + (coarse.Height - 1) * coarse.Step;
			float Coarse( int column, int row ) => coarse.Sample( Math.Clamp( origin.X + column * tile.Step, coarse.Origin.X, right ), Math.Clamp( origin.Y + row * tile.Step, coarse.Origin.Y, bottom ) ) ?? 0;
			int per = coarse.ClusterSamples;
			for ( int row = 0; row < side; row++ )
				for ( int column = 0; column < side; column++ )
				{
					float x = MathF.Min( origin.X + column * tile.Step, right ), z = MathF.Min( origin.Y + row * tile.Step, bottom );
					tile.Heights[row * side + column] = Coarse( column, row );
					float u = (x - coarse.Origin.X) / coarse.Step, v = (z - coarse.Origin.Y) / coarse.Step;
					int c = (int)u, r = (int)v;
					// Not into the next cluster, whose weights are of other materials
					int c1 = c % per == per - 1 ? c : c + 1, r1 = r % per == per - 1 ? r : r + 1;
					u -= c;
					v -= r;
					for ( int k = 0; k < 4; k++ )
						tile.Weights[(row * side + column) * 4 + k] = (byte)MathF.Round( (coarse.WeightAt( c, r, k ) * (1 - u) + coarse.WeightAt( c1, r, k ) * u) * (1 - v) + (coarse.WeightAt( c, r1, k ) * (1 - u) + coarse.WeightAt( c1, r1, k ) * u) * v );
					if ( row % TerrainGrid.Cluster == 0 && column % TerrainGrid.Cluster == 0 )
						for ( int k = 0; k < 4; k++ ) tile.Materials[(row / TerrainGrid.Cluster * 2 + column / TerrainGrid.Cluster) * 4 + k] = coarse.MaterialAt( c, r, k );
				}

			// Its last samples lie a step before the next square's first, and the square before ends a step before its first
			TerrainGrid west = beside( -1, 0 ), east = beside( 1, 0 ), north = beside( 0, -1 ), south = beside( 0, 1 );
			for ( int along = 0; along < side; along++ )
			{
				float w = west == null ? 0 : west.HeightAt( side - 1, along ) - Coarse( -1, along ), e = east == null ? 0 : east.HeightAt( 0, along ) - Coarse( side, along );
				float n = north == null ? 0 : north.HeightAt( along, side - 1 ) - Coarse( along, -1 ), s = south == null ? 0 : south.HeightAt( along, 0 ) - Coarse( along, side );
				for ( int off = 0; off < Bend; off++ )
				{
					float share = 1 - (off + 1f) / (Bend + 1);
					tile.Heights[along * side + off] += w * share;
					tile.Heights[along * side + side - 1 - off] += e * share;
					tile.Heights[off * side + along] += n * share;
					tile.Heights[(side - 1 - off) * side + along] += s * share;
				}
			}
			return tile;
		}
	}
}
