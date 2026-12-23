namespace FoxEngine.Formats
{
	using System;
	using System.Collections.Generic;
	using System.IO;
	using System.Numerics;

	/// <summary>
	/// The Phantom Pain's Mother Base, which is put together when it loads: a layout says where its platforms, bridges and
	/// pylons are and what stands on each platform's four squares, and every kind of piece is a level of its own around zero.
	/// As in the game, the platforms one is on are built whole and the rest from the models it shows from afar.
	/// </summary>
	public static class MotherBase
	{
		const string Packs = "/Assets/tpp/pack/location/mtbs/", Blocks = "/Assets/tpp/level/location/mtbs/", Far = "/Assets/tpp/environ/superlow/mtbs/";

		enum PieceType { Headquarters, Unique, Common, Pylon, Bridge, LongBridge }

		sealed class Piece
		{
			public PieceType Type;
			public int Index, Cluster, Plant;
			public object[] Divisions, Turns;
			public Matrix4x4 Place;

			/// <summary>Which of its eight sides a bridge is at.</summary>
			public readonly HashSet<int> Joined = new HashSet<int>();

			public bool IsPlatform => Type <= PieceType.Common;
		}

		/// <summary>The Animal Conservation Platform's layout. Its platforms are its own.</summary>
		public const string Animals = "00500";

		static string Layout( string layout ) => $"{Blocks}block_layout/mtbs_layout{layout}.fox2";

		/// <summary>The packages of a group of platforms ("cluster"), beside those of its pieces: what they share, and what stands on them.</summary>
		public static string[] Packages( string layout, int cluster ) => new[]
		{
			$"{Packs}pack_area/mtbs_area_ly{layout.Substring( 2 )}_cl0{cluster}.fpkd",
		};

		/// <summary>The groups of a layout, read once a map.</summary>
		static List<Piece> ReadPieces( string layout, PackageIndex packages, FoxDataNames names, List<string> problems )
		{
			var pieces = new List<Piece>();
			if ( !packages.TryGet( Layout( layout ), out var file ) )
			{
				problems.Add( $"{Layout( layout )} not found" );
				return pieces;
			}
			var set = FoxDataSet.Read( packages.ReadMemory( file ).Span, names );
			var byIndex = new Dictionary<int, Piece>();
			foreach ( var entity in set.OfClass( "MotherBaseConstructData" ) )
			{
				var piece = new Piece
				{
					Type = (PieceType)entity.GetValue( "type", 0 ), Index = entity.GetValue( "index", (ushort)0 ), Cluster = entity.GetValue( "cluster", (byte)0 ), Plant = entity.GetValue( "plant", (byte)0 ),
					Divisions = entity.Get( "divisionType" )?.Values ?? Array.Empty<object>(), Turns = entity.Get( "divisionRotate" )?.Values ?? Array.Empty<object>(),
					Place = MapPlacements.World( entity ),
				};
				pieces.Add( piece );
				byIndex[piece.Index] = piece;
			}
			// Four numbers each: a piece, its side, another piece, its side
			foreach ( var value in set.FirstOfClass( "MotherBaseConstructConnectionData" )?.Get( "constructConnectionList" )?.Values ?? Array.Empty<object>() )
				if ( value is ulong link )
				{
					if ( byIndex.TryGetValue( (int)(link >> 48), out var one ) ) one.Joined.Add( (int)(link >> 32 & 0xffff) );
					if ( byIndex.TryGetValue( (int)(link >> 16 & 0xffff), out var other ) ) other.Joined.Add( (int)(link & 0xffff) );
				}
			return pieces;
		}

		/// <summary>The four squares of a platform, 25 m apart, as numbered.</summary>
		static Matrix4x4 Square( int number, float degrees ) => Matrix4x4.CreateRotationY( degrees * MathF.PI / 180 )
			* Matrix4x4.CreateTranslation( number is 0 or 1 ? 12.5f : -12.5f, 0, number is 0 or 3 ? 12.5f : -12.5f );

		/// <summary>The DataSets of the pieces of one group, each with its place.</summary>
		public static List<(string Path, FoxDataSet Set)> Read( string layout, int cluster, PackageIndex packages, FoxDataNames names, List<string> problems )
		{
			var result = new List<(string, FoxDataSet)>();
			void Add( string package, Matrix4x4 place )
			{
				if ( !packages.TryGetPackage( $"{Packs}{package}.fpkd", out var found ) )
				{
					problems.Add( $"{package} isn't in the archives" );
					return;
				}
				foreach ( var file in found.Files )
				{
					if ( file.Extension != "fox2" ) continue;
					try
					{
						var set = FoxDataSet.Read( packages.ReadMemory( file ).Span, names );
						set.Root = place;
						KeepOne( set );
						result.Add( (file.Path, set) );
					}
					catch ( InvalidDataException e ) { problems.Add( $"{file.Path}: {e.Message}" ); }
				}
			}
			bool animals = layout == Animals;
			foreach ( var piece in ReadPieces( layout, packages, names, problems ) )
			{
				if ( piece.Cluster != cluster ) continue;
				if ( piece.Type == PieceType.Bridge ) Add( "pack_unique/mtbs_uq_plnt_brdg", piece.Place );
				if ( !piece.IsPlatform ) continue;
				Add( piece.Type == PieceType.Common ? $"pack_unique/mtbs_uq{(animals ? "08" : "")}_plnt{piece.Plant}" : $"pack_unique/mtbs_unique_00{(animals ? 8 : cluster)}0", piece.Place );
				for ( int side = 0; side < 8; side++ ) Add( $"pack_cp/mtbs_plnt{piece.Plant}_cp0{side}_{(piece.Joined.Contains( side ) ? "on" : "off")}", piece.Place );
				if ( piece.Type != PieceType.Common ) continue;
				for ( int i = 0; i < 4 && i < piece.Divisions.Length; i++ )
					if ( piece.Divisions[i] is byte kind and not 255 ) Add( $"pack_division/mtbs_division_{kind * 10:0000}", Square( i, i < piece.Turns.Length && piece.Turns[i] is ushort turn ? turn : 0 ) * piece.Place );
			}
			return result;
		}

		/// <summary>A file holds as many of a piece as are ever in use at once, all in the same place: the first is enough.</summary>
		static void KeepOne( FoxDataSet set )
		{
			FoxDataEntity Top( FoxDataEntity entity )
			{
				for ( int depth = 0; depth < 32; depth++ )
				{
					if ( MapPlacements.Above( entity ) is not { } parent ) return entity;
					entity = parent;
				}
				return entity;
			}
			static bool IsPiece( FoxDataEntity entity ) => entity.ClassName.StartsWith( "MotherBaseConstruct", StringComparison.Ordinal );
			FoxDataEntity first = set.FirstOfClass( "MotherBaseConstructLocator" );
			foreach ( var entity in set.Entities ) if ( first == null && IsPiece( entity ) ) first = entity;
			if ( first != null ) set.Entities.RemoveAll( e => Top( e ) is var top && top != first && IsPiece( top ) );
		}

		/// <summary>The other groups, the pylons and the bridges between the groups, as models to be seen from afar.</summary>
		public static List<(string Model, string Geom, Matrix4x4 Place)> ReadFar( string layout, int cluster, PackageIndex packages, FoxDataNames names, List<string> problems )
		{
			var result = new List<(string, string, Matrix4x4)>();
			// What the files name for each kind: type and group, or a division's type
			var byKind = new Dictionary<(PieceType, int), List<(string Model, string Geom)>>();
			var byDivision = new Dictionary<int, List<(string Model, string Geom)>>();
			foreach ( var path in new[] { $"{Blocks}block_common/mtbs_common.fox2", $"{Blocks}block_common/mtbs_common_clbrdg.fox2", Layout( layout ) } )
			{
				if ( !packages.TryGet( path, out var file ) )
				{
					problems.Add( $"{path} not found" );
					continue;
				}
				var set = FoxDataSet.Read( packages.ReadMemory( file ).Span, names );
				foreach ( var model in set.OfClass( "StaticModel" ) )
				{
					if ( MapPlacements.IsHidden( model ) || model.GetString( "modelFile" ) is not { } name || MapPlacements.Above( model ) is not { } piece ) continue;
					List<(string Model, string Geom)> list;
					if ( piece.ClassName == "MotherBaseConstructDivisionLocator" ) list = Of( byDivision, (int)piece.GetValue( "type", (byte)0 ) );
					else if ( piece.ClassName == "MotherBaseConstructLocator" )
					{
						var type = (PieceType)piece.GetValue( "type", 0 );
						// The groups of the special platforms are counted from 1 here
						list = Of( byKind, (type, type == PieceType.Unique ? piece.GetValue( "clusterId", (byte)0 ) - 1 : 0) );
					}
					else continue;
					var entry = (name, model.GetString( "geomFile" ));
					if ( !list.Contains( entry ) ) list.Add( entry );
				}
			}
			foreach ( var piece in ReadPieces( layout, packages, names, problems ) )
			{
				if ( piece.Cluster == cluster && (piece.IsPlatform || piece.Type == PieceType.Bridge) || piece.Cluster == 7 ) continue;
				if ( byKind.TryGetValue( (piece.Type, piece.Type == PieceType.Unique ? piece.Cluster : 0), out var models ) )
					foreach ( var (model, geom) in models ) result.Add( (model, geom, piece.Place) );
				else problems.Add( $"nothing to show a {piece.Type} of group {piece.Cluster} by" );
				if ( piece.Type != PieceType.Common ) continue;
				for ( int i = 0; i < 4 && i < piece.Divisions.Length; i++ )
					if ( piece.Divisions[i] is byte kind && byDivision.TryGetValue( kind, out models ) )
						foreach ( var (model, geom) in models ) result.Add( (model, geom, Square( i, i < piece.Turns.Length && piece.Turns[i] is ushort turn ? turn : 0 ) * piece.Place) );
			}
			return result;
		}

		static List<(string, string)> Of<T>( Dictionary<T, List<(string, string)>> lists, T key )
		{
			if ( !lists.TryGetValue( key, out var list ) ) lists[key] = list = new List<(string, string)>();
			return list;
		}
	}
}
