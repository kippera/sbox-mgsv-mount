// The list of packages (.fstb) worked out from the game files (docs/STAGE4_MAPS_RESEARCH.md); no public reader of it was used.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A piece of an open world that is loaded and let go of as one.</summary>
	public sealed class WorldBlock
	{
		/// <summary>Its number, the same in every player's game: what is broken in it is told by that.</summary>
		public int Number;

		/// <summary>For messages: "125_125" or "afgh_village".</summary>
		public string Name;

		/// <summary>The data packages (.fpkd) with its things.</summary>
		public List<string> Packages = new List<string>();

		/// <summary>A place with a name and people, rather than a square of open land.</summary>
		public bool IsBase;

		/// <summary>The squares (of <see cref="OpenWorld.Cell"/> metres) it lies on, by column and row from the north west.</summary>
		public List<(int X, int Z)> Cells = new List<(int, int)>();

		/// <summary>How far a Fox X, Z is from it, metres.</summary>
		public float DistanceTo( float x, float z )
		{
			float best = float.MaxValue;
			foreach ( var (column, row) in Cells ) best = MathF.Min( best, OpenWorld.Distance( column, row, 1, x, z ) );
			return best;
		}

		public override string ToString() => Name;
	}

	/// <summary>What stands for a <see cref="WorldBlock"/> seen from afar.</summary>
	public sealed class WorldFar
	{
		public string Model;

		/// <summary>Where it stands, if not where its own points say.</summary>
		public MapPlacement Place;

		/// <summary>The blocks that, all loaded, take its place; none for what is always seen.</summary>
		public List<int> Blocks = new List<int>();
	}

	/// <summary>
	/// A location of The Phantom Pain's too large to be loaded at once: 64 x 64 squares of 128 m. The game keeps the ground of
	/// 2 x 2 squares in one package, the things on each square in another, and those of each base, over many squares, in one
	/// more. Here 2 x 2 squares with all on them are one block (<see cref="Unit"/>), and each base is.
	/// <para>
	/// What its files refer to across blocks (looks of decals, kinds of plants, ground materials) is in the location's common
	/// package, which is read once. Thread-safe once read.
	/// </para>
	/// </summary>
	public sealed partial class OpenWorld
	{
		/// <summary>Metres across a square, squares along the side, and the number the game gives the first of them.</summary>
		public const float Cell = TerrainFile.TileSize;
		public const int Side = 64, First = 101;

		/// <summary>Squares along the side of a block, and blocks along the world's side.</summary>
		public const int Unit = 2, Units = Side / Unit;

		/// <summary>Fox X and Z of the north west corner.</summary>
		public const float Edge = -Side * Cell / 2;

		/// <summary>Metres off which grass and bushes are still drawn. The land has more than two million.</summary>
		public const float PlantReach = 130;

		/// <summary>From this number on blocks are bases.</summary>
		public const int FirstBase = Units * Units;

		public readonly MapEntry Map;

		/// <summary>What the whole location has: ground materials, plants, looks.</summary>
		public MapPlacements Common { get; private set; }

		/// <summary>Blocks by number, the squares row by row first.</summary>
		public readonly List<WorldBlock> Blocks = new List<WorldBlock>();

		public readonly List<WorldFar> Far = new List<WorldFar>();

		/// <summary>The fine ground, whose tiles are read as they are asked for.</summary>
		public TerrainMesh Ground { get; private set; }

		/// <summary>The ground of all the world, one height every 32 m.</summary>
		public TerrainGrid Coarse { get; private set; }

		public readonly List<string> Problems = new List<string>();

		readonly PackageIndex packages;
		readonly FoxDataNames names;

		OpenWorld( MapEntry map, PackageIndex packages, FoxDataNames names )
		{
			Map = map;
			this.packages = packages;
			this.names = names;
		}

		/// <summary>Files of a kind that all the world's blocks have, each once ("_sound_se.fox2").</summary>
		internal static List<PackagedFile> FilesOf( MapEntry map, PackageIndex packages, string extension, string ending )
		{
			string start = $"{map.LevelFolder}location/{map.Location}/block_";
			var found = new SortedDictionary<string, PackagedFile>( StringComparer.OrdinalIgnoreCase );
			foreach ( var file in packages.WithExtension( extension ) )
				if ( file.Path.StartsWith( start, StringComparison.OrdinalIgnoreCase ) && file.Path.EndsWith( ending, StringComparison.OrdinalIgnoreCase ) ) found.TryAdd( file.Path, file );
			return new List<PackagedFile>( found.Values );
		}

		public static float Distance( int column, int row, int cells, float x, float z )
		{
			float left = Edge + column * Cell, top = Edge + row * Cell, side = cells * Cell;
			float dx = MathF.Max( MathF.Max( left - x, x - left - side ), 0 ), dz = MathF.Max( MathF.Max( top - z, z - top - side ), 0 );
			return MathF.Sqrt( dx * dx + dz * dz );
		}

		/// <param name="files">Where the scripts all missions share are: without it the soldiers' uniforms aren't known.</param>
		public static OpenWorld Read( MapEntry map, PackageIndex packages, FoxDataNames names, FileIndex files = null )
		{
			string code = map.Location, root = $"{map.PackFolder}location/{code}/", far = $"{map.PackFolder}environ/stagelow/{code}/";
			var world = new OpenWorld( map, packages, names );
			world.Common = MapCatalog.Read( map, packages, names );
			world.Problems.AddRange( world.Common.Problems );

			for ( int row = 0; row < Units; row++ )
				for ( int column = 0; column < Units; column++ )
				{
					int x = First + column * Unit, z = First + row * Unit;
					var block = new WorldBlock { Number = row * Units + column, Name = $"{x}_{z}" };
					for ( int r = 0; r < Unit; r++ )
						for ( int c = 0; c < Unit; c++ )
						{
							block.Cells.Add( (column * Unit + c, row * Unit + r) );
							string at = $"{x + c}_{z + r}";
							foreach ( var path in new[] { $"pack_small/{x + c}/{code}_{at}", $"pack_luxury/{code}_luxury_{at}", $"pack_extraSmall/{x + c}/{code}_path_{at}" } )
								if ( packages.TryGetPackage( $"{root}{path}.fpkd", out _ ) ) block.Packages.Add( $"{root}{path}.fpkd" );
						}
					world.Blocks.Add( block );
					// Its number is that of the square before
					if ( Model( $"{far}small_lod0/{x - 1}/{code}_slod0_{x - 1}_{z - 1}.fpk" ) is { } model ) world.Far.Add( new WorldFar { Model = model, Blocks = { block.Number } } );
				}

			string Model( string package )
			{
				if ( !packages.TryGetPackage( package, out var found ) ) return null;
				return found.Files.FirstOrDefault( f => f.Extension == "fmdl" )?.Path;
			}

			string list = $"{map.LevelFolder}location/{code}/block_common/{code}_common_packages.fstb";
			if ( !packages.TryGet( list, out var file ) ) throw new FileNotFoundException( $"{list} isn't in the archives" );
			foreach ( var (path, cells) in ReadList( packages.ReadMemory( file ).Span ) )
			{
				string name = Path.GetFileNameWithoutExtension( path ), data = path + "d";
				if ( !packages.TryGetPackage( data, out _ ) ) continue;
				var block = new WorldBlock { Number = world.Blocks.Count, Name = name, IsBase = path.Contains( "/pack_large/" ), Cells = cells.ConvertAll( c => (c.X - First, c.Z - First) ), Packages = { data } };
				world.Blocks.Add( block );
				string low = name.Substring( code.Length + 1 ).ToLowerInvariant();
				if ( block.IsBase && Model( $"{far}large_lod1/{low}/{code}_llod1_{low}.fpk" ) is { } model ) world.Far.Add( new WorldFar { Model = model, Blocks = { block.Number } } );
			}

			if ( world.Common.WorldTerrain != null && packages.TryGet( world.Common.WorldTerrain, out var coarse ) ) world.Coarse = TerrainFile.ReadWorld( packages.ReadMemory( coarse ).Span );
			if ( map.Partial ) SurviveMaps.Complete( world );
			world.Ground = new TerrainMesh( Side, Side, new Vector2( Edge ), world.ReadTile, world.Coarse, world.Common.GroundRepeat );
			world.ReadPeople( files );
			world.Creatures.AddRange( MapCreatures.Read( map, packages, names, world.Problems ) );
			MapCreatures.ReadLord( map, packages, world.Rails, world.RailStarts, world.Problems );
			if ( map.Partial )
			{
				world.Animals.AddRange( SurviveAnimals.Read( map, packages, names, world.Problems ) );
				world.Wormholes.AddRange( MapWormholes.Read( map, packages, names, world.Problems ) );
			}
			return world;
		}

		TerrainGrid ReadTile( int column, int row )
		{
			int x = column + First, z = row + First;
			string code = Map.Location, path = $"{Map.LevelFolder}location/{code}/block_small/{x}/{x}_{z}/{code}_{x}_{z}_terrain.htre";
			var origin = new Vector2( Edge + column * Cell, Edge + row * Cell );
			try
			{
				if ( packages.TryGet( path, out var file ) ) return TerrainFile.ReadTile( packages.ReadMemory( file ).Span, origin );
				if ( Map.Partial && Coarse != null ) return SurviveMaps.TileFrom( Coarse, origin, ( c, r ) => HasFine( column + c, row + r ) ? Ground.TileAt( column + c, row + r ) : null );
				lock ( Problems ) Problems.Add( $"{path} not found" );
			}
			catch ( InvalidDataException e )
			{
				lock ( Problems ) Problems.Add( $"{path}: {e.Message}" );
			}
			return null;
		}

		/// <summary>Whether the game has fine ground for a square; if not it is made from the coarse one, and looks as it does from afar.</summary>
		public bool HasFine( int column, int row )
		{
			int x = column + First, z = row + First;
			return !Map.Partial || column >= 0 && row >= 0 && column < Side && row < Side && packages.TryGet( $"{Map.LevelFolder}location/{Map.Location}/block_small/{x}/{x}_{z}/{Map.Location}_{x}_{z}_terrain.htre", out _ );
		}

		/// <summary>Things of the common package that belong to a block, by its number (Metal Gear Survive's base).</summary>
		internal readonly Dictionary<int, List<MapPlacement>> Shared = new Dictionary<int, List<MapPlacement>>();

		/// <summary>
		/// Things of the common package, which the game never unloads: mountains and cliffs larger than a block, and a few trees.
		/// Metal Gear Survive's are in <see cref="Shared"/> and <see cref="Far"/> instead.
		/// </summary>
		public IReadOnlyList<MapPlacement> Always => Map.Partial ? Array.Empty<MapPlacement>() : Common.Models;

		/// <summary>Squares under one of the pictures of the land from above.</summary>
		public int PictureCells => Common.WorldTileColumns > 0 ? Side / Common.WorldTileColumns : Side;

		/// <summary>The picture of the land from above that a square is on (.ftex), and which it is; null without.</summary>
		public (string Path, int Column, int Row)? PictureAt( int column, int row )
		{
			int across = Common.WorldTileColumns, x = column / PictureCells, z = row / PictureCells;
			return across > 0 && z * across + x < Common.WorldTiles.Count ? (Common.WorldTiles[z * across + x], x, z) : null;
		}

		/// <summary>The ground of a block (one of the squares') as it is seen from afar, one height every 8 m.</summary>
		public TerrainPatch FarGround( WorldBlock block ) => Ground.Far( block.Cells[0].X, block.Cells[0].Z, Unit, 4, PictureCells );

		/// <summary>The packages with a block's ground: the roads over it.</summary>
		public IEnumerable<string> GroundPackages( WorldBlock block )
		{
			int x = block.Cells[0].X + First - 1, z = block.Cells[0].Z + First - 1;
			string path = $"{Map.PackFolder}environ/stagelow/{Map.Location}/small_lod0/{x}/{Map.Location}_slod0_{x}_{z}.fpkd";
			if ( packages.TryGetPackage( path, out _ ) ) yield return path;
		}

		/// <summary>Everything a block places but grass and bushes. Reads files: for a worker, as the next two.</summary>
		public MapPlacements ReadBlock( WorldBlock block )
		{
			var placements = MapCatalog.ReadPackages( Map, packages, names, block.Packages, Common, onlyNear: false );
			if ( Shared.TryGetValue( block.Number, out var more ) ) placements.Models.AddRange( more );
			// Where the ground is only the coarse one a swamp's water lies over it whole, not in its hollows
			if ( Map.Partial && block.Cells.Count > 0 && !block.Cells.Exists( c => HasFine( c.X, c.Z ) ) ) placements.Models.RemoveAll( m => m.Water > 0 || m.Model.Contains( "_swmp", StringComparison.OrdinalIgnoreCase ) );
			return placements;
		}

		/// <summary>The grass and bushes of a square.</summary>
		public MapPlacements ReadPlants( int column, int row )
		{
			string path = $"{Map.PackFolder}location/{Map.Location}/pack_small/{column + First}/{Map.Location}_{column + First}_{row + First}.fpkd";
			return MapCatalog.ReadPackages( Map, packages, names, packages.TryGetPackage( path, out _ ) ? new[] { path } : Array.Empty<string>(), Common, onlyNear: true );
		}

		/// <summary>The roads of a block's ground.</summary>
		public MapPlacements ReadRoads( WorldBlock block ) => MapCatalog.ReadPackages( Map, packages, names, GroundPackages( block ), Common, onlyNear: false );

		/// <summary>
		/// The list of a location's large blocks. Its header has, at 24, where two lists start: the bases and the quarters of
		/// the land. Each is a count and where each entry is; an entry has its squares' place at 24 and number at 28, and its
		/// package's name at 40.
		/// </summary>
		public static List<(string Package, List<(int X, int Z)> Cells)> ReadList( ReadOnlySpan<byte> data )
		{
			if ( data.Length < 32 || Encoding.ASCII.GetString( data.Slice( 0, 4 ) ) != "FSTB" ) throw new InvalidDataException( "not a list of a location's packages" );
			static int Int( ReadOnlySpan<byte> from, int at )
			{
				if ( at < 0 || at + 4 > from.Length ) throw new InvalidDataException( "the list of packages is cut short" );
				return BinaryPrimitives.ReadInt32LittleEndian( from.Slice( at ) );
			}
			var result = new List<(string, List<(int, int)>)>();
			for ( int part = 0; part < 2; part++ )
			{
				int table = Int( data, 24 + part * 4 ), count = table == 0 ? 0 : Int( data, table );
				if ( count < 0 || count > 256 ) throw new InvalidDataException( $"{count} packages in the list" );
				for ( int i = 0; i < count; i++ )
				{
					int entry = Int( data, table + 4 + i * 4 ), at = Int( data, entry + 24 ), number = Int( data, entry + 28 ), name = Int( data, entry + 40 );
					if ( number < 0 || at < 0 || at + (long)number * 4 > data.Length || name <= 0 || name >= data.Length ) throw new InvalidDataException( "an entry of the list of packages makes no sense" );
					var cells = new List<(int, int)>( number );
					for ( int c = 0; c < number; c++ ) cells.Add( (BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at + c * 4 ) ), BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at + c * 4 + 2 ) )) );
					var text = data.Slice( name );
					int end = text.IndexOf( (byte)0 );
					result.Add( (Encoding.ASCII.GetString( end < 0 ? text : text.Slice( 0, end ) ), cells) );
				}
			}
			return result;
		}
	}
}
