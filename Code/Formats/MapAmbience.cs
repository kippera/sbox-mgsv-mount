using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A box or a point a sound comes from or an area fills. Fox metres.</summary>
	public struct MapShape
	{
		public Vector3 Centre, Half;
		public Quaternion Turn;

		/// <summary>The point of it closest to <paramref name="point"/> (the point itself when inside).</summary>
		public Vector3 Nearest( Vector3 point )
		{
			var local = Vector3.Transform( point - Centre, Quaternion.Conjugate( Turn ) );
			return Centre + Vector3.Transform( Vector3.Clamp( local, -Half, Half ), Turn );
		}

		public bool Contains( Vector3 point ) => Vector3.DistanceSquared( Nearest( point ), point ) < 1e-6f;
	}

	/// <summary>A sound the level has somewhere: heard from its nearest shape, within a range.</summary>
	public sealed class MapSoundSource
	{
		public string Name, Event;
		public readonly List<MapShape> Shapes = new List<MapShape>();
		public float Range;
	}

	/// <summary>An indoor area: what is heard in it, and how far outdoors it counts as (<see cref="MapAmbience.InOut"/>).</summary>
	public sealed class MapSoundArea
	{
		public string Name, Event;
		public uint Priority;

		/// <summary>The value for the area's own sound, and for everything heard from in there.</summary>
		public float AmbientInOut, ObjectInOut;
		public readonly List<MapShape> Shapes = new List<MapShape>();
	}

	/// <summary>
	/// What a level sounds like (its "_sound_se" DataSets, and an .adm grid for open ground). Three layers play at once: one
	/// sound for the whole level (TppSoundWorld's situationEvent: wind and rain); one for the ground stood on,
	/// blended from two of up to eight kinds; and that of the area one is in. Being indoors is a number, "in_out" (0 deep
	/// inside to 25 in the open), that the sounds themselves follow, growing quieter and duller. Then there are placed sounds.
	/// <para>
	/// An .adm: "ADML", s16 metres a cell, s16 cells across and down, s16 x, z of the first, s16 0, then a u16 a cell in rows
	/// along x: 3 bits a kind, 3 bits another, 4 bits how much of the other (of 15). An open world has one for each square.
	/// </para>
	/// </summary>
	public sealed class MapAmbience
	{
		/// <summary>The game parameters the sounds follow.</summary>
		public const string InOut = "in_out", Rain = "rain_volume", Height = "height", Wind = "wind_volume", WindDirection = "wind_direction", Loudness = "ambient_volume";

		/// <summary>
		/// By its hash, as its name isn't known: birds at 1, insects from 2.5 on, crickets at 4 and at 0. So quarters of a day from
		/// midnight on, it seems.
		/// </summary>
		public const uint Clock = 0xb4be8609;

		public const float Outdoors = 25;

		/// <summary>How hard it blows by itself (0-100), and what quarter of the day it is. Both are guesses: neither is in the level's files.</summary>
		public float Breeze = 5, Quarter;

		public string Situation;

		/// <summary>What each kind of ground sounds like (null: nothing of its own), and its "in_out".</summary>
		public readonly string[] Ground = new string[8];
		public readonly float[] GroundInOut = { Outdoors, Outdoors, Outdoors, Outdoors, Outdoors, Outdoors, Outdoors, Outdoors };

		/// <summary>Highest priority first.</summary>
		public readonly List<MapSoundArea> Areas = new List<MapSoundArea>();
		public readonly List<MapSoundSource> Sources = new List<MapSoundSource>();
		public readonly List<string> Problems = new List<string>();

		sealed class Grid
		{
			public ushort[] Cells;
			public int Cell, Across, Down;
			public float Left, Top;
		}

		Grid grid;

		/// <summary>Whether sources without a place name the sounds of the kinds of ground (Metal Gear Survive), not the kinds themselves.</summary>
		bool fromSources;

		/// <summary>
		/// <see cref="Loudness"/> while the ground's sounds are worked out. Metal Gear Survive's are sources that this parameter
		/// turns down as one leaves them: 0 on the spot, silent at 1.
		/// </summary>
		public float GroundLoudness { get; private set; } = 1;

		/// <summary>An open world's, by square, row by row.</summary>
		Grid[] squares;

		public int Cells { get; private set; }

		/// <summary>The ground's two kinds at a place, and how much of the second.</summary>
		public (int First, int Second, float Share) GroundAt( Vector3 place )
		{
			var on = grid;
			if ( squares != null )
			{
				int column = (int)MathF.Floor( (place.X - OpenWorld.Edge) / OpenWorld.Cell ), row = (int)MathF.Floor( (place.Z - OpenWorld.Edge) / OpenWorld.Cell );
				on = column < 0 || row < 0 || column >= OpenWorld.Side || row >= OpenWorld.Side ? null : squares[row * OpenWorld.Side + column];
			}
			if ( on == null ) return (0, 0, 0);
			int x = Math.Clamp( (int)MathF.Round( (place.X - on.Left) / on.Cell ), 0, on.Across - 1 ), z = Math.Clamp( (int)MathF.Round( (place.Z - on.Top) / on.Cell ), 0, on.Down - 1 );
			int value = on.Cells[z * on.Across + x];
			return (value & 7, value >> 3 & 7, (value >> 6 & 15) / 15f);
		}

		/// <summary>The area a place is in; null in the open.</summary>
		public MapSoundArea AreaAt( Vector3 place )
		{
			foreach ( var area in Areas )
				foreach ( var shape in area.Shapes )
					if ( shape.Contains( place ) ) return area;
			return null;
		}

		/// <summary>Every event it may play.</summary>
		public IEnumerable<string> Events()
		{
			var seen = new HashSet<string>( StringComparer.Ordinal );
			if ( Situation != null && seen.Add( Situation ) ) yield return Situation;
			foreach ( var ground in Ground ) if ( ground != null && seen.Add( ground ) ) yield return ground;
			foreach ( var area in Areas ) if ( area.Event != null && seen.Add( area.Event ) ) yield return area.Event;
			foreach ( var source in Sources ) if ( seen.Add( source.Event ) ) yield return source.Event;
		}

		/// <summary>Reads a level's; null when it lists no sounds.</summary>
		public static MapAmbience Read( MapEntry map, PackageIndex packages, FoxDataNames names )
		{
			if ( map.SoundSets.Length == 0 && !map.Open ) return null;
			var result = new MapAmbience();
			if ( map.Open ) result.AddWorld( map, packages, names );
			foreach ( var (package, path) in map.SoundSets )
			{
				if ( !packages.TryGet( package, path, out var file ) )
				{
					result.Problems.Add( $"{path} isn't in {package}" );
					continue;
				}
				try { result.Add( FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) ); }
				catch ( InvalidDataException e ) { result.Problems.Add( $"{path}: {e.Message}" ); }
			}
			if ( map.Base is { } ours ) foreach ( var (_, set) in MotherBase.Read( ours.Layout, ours.Cluster, packages, names, result.Problems ) ) result.Add( set );
			if ( map.SoundGrid != null )
			{
				if ( packages.TryGet( map.SoundGrid, out var grid ) ) result.grid = result.ReadGrid( packages.Read( grid ) );
				else result.Problems.Add( $"{map.SoundGrid} not found" );
			}
			result.Areas.Sort( ( a, b ) => b.Priority.CompareTo( a.Priority ) );
			return result;
		}

		/// <summary>The sounds of all of an open world, and the grid of each square.</summary>
		void AddWorld( MapEntry map, PackageIndex packages, FoxDataNames names )
		{
			// The bare land's wind is silent below 20, and its insects by noon
			(Breeze, Quarter) = (24, 2.5f);
			foreach ( var file in OpenWorld.FilesOf( map, packages, "fox2", "_sound_se.fox2" ) )
			{
				fromSources = map.Partial && file.Path.Contains( "/block_common/" );
				try { Add( FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) ); }
				catch ( InvalidDataException e ) { Problems.Add( $"{file.Path}: {e.Message}" ); }
			}
			squares = new Grid[OpenWorld.Side * OpenWorld.Side];
			for ( int row = 0; row < OpenWorld.Side; row++ )
				for ( int column = 0; column < OpenWorld.Side; column++ )
					if ( packages.TryGet( $"{map.SoundGrids ?? $"/Assets/tpp/sound/ambient/{map.Location}/{map.Location}"}_{column + OpenWorld.First}_{row + OpenWorld.First}.adm", out var file ) )
						squares[row * OpenWorld.Side + column] = ReadGrid( packages.Read( file ) );
		}

		Grid ReadGrid( byte[] data )
		{
			if ( data.Length < 16 || BitConverter.ToUInt32( data, 0 ) != 0x4C4D4441 )
			{
				Problems.Add( "the sound grid isn't one" );
				return null;
			}
			short At( int i ) => BitConverter.ToInt16( data, 4 + i * 2 );
			int cell = At( 0 ), across = At( 1 ), down = At( 2 );
			if ( cell <= 0 || across <= 0 || down <= 0 || data.Length != 16 + across * down * 2 )
			{
				Problems.Add( $"the sound grid is {data.Length} bytes for {across} by {down}" );
				return null;
			}
			var cells = new ushort[across * down];
			Buffer.BlockCopy( data, 16, cells, 0, cells.Length * 2 );
			Cells += cells.Length;
			return new Grid { Cells = cells, Cell = cell, Across = across, Down = down, Left = At( 3 ), Top = At( 4 ) };
		}

		static string Named( string text ) => string.IsNullOrEmpty( text ) ? null : text;

		static IEnumerable<FoxDataEntity> Linked( FoxDataEntity entity, string property )
		{
			if ( entity.Get( property ) is not { } links ) yield break;
			foreach ( var value in links.Values )
				if ( value is FoxDataEntityLink { Handle: not 0 } link && entity.DataSet.TryGetEntity( link.Handle, out var target ) ) yield return target;
		}

		static void AddShapes( FoxDataEntity owner, List<MapShape> shapes )
		{
			foreach ( var entity in Linked( owner, "shapes" ) )
			{
				if ( !Matrix4x4.Decompose( Flat( MapPlacements.World( entity ), out var size ), out _, out var turn, out var centre ) ) continue;
				shapes.Add( new MapShape { Centre = centre, Turn = Quaternion.Normalize( turn ), Half = size / 2 } );
			}
		}

		/// <summary>A place without its size, which may be nothing (a point).</summary>
		static Matrix4x4 Flat( Matrix4x4 m, out Vector3 size )
		{
			var x = new Vector3( m.M11, m.M12, m.M13 );
			var y = new Vector3( m.M21, m.M22, m.M23 );
			var z = new Vector3( m.M31, m.M32, m.M33 );
			size = new Vector3( x.Length(), y.Length(), z.Length() );
			if ( size.X < 1e-4f || size.Y < 1e-4f || size.Z < 1e-4f )
			{
				size = Vector3.Zero;
				return Matrix4x4.CreateTranslation( m.M41, m.M42, m.M43 );
			}
			x /= size.X;
			y /= size.Y;
			z /= size.Z;
			return new Matrix4x4( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, m.M41, m.M42, m.M43, 1 );
		}

		void Add( FoxDataSet set )
		{
			foreach ( var entity in set.Entities )
			{
				switch ( entity.ClassName )
				{
					case "TppSoundWorld":
						Situation = Named( entity.GetString( "situationEvent" ) );
						if ( entity.Get( "ambientParameter" ) is not { } kinds ) break;
						for ( int i = 0; i < Math.Min( kinds.Count, Ground.Length ); i++ )
							if ( kinds.Values[i] is FoxDataEntityLink { Handle: not 0 } link && set.TryGetEntity( link.Handle, out var kind ) )
							{
								Ground[i] = Named( kind.GetString( "ambientEvent" ) ) ?? Ground[i];
								GroundInOut[i] = kind.GetValue( "objectRtpcValue", Outdoors );
							}
						break;
					case "SoundSource":
						if ( Named( entity.GetString( "eventName" ) ) is not { } sound ) break; // Sirens: the game's code plays them
						var source = new MapSoundSource { Name = entity.Name, Event = sound, Range = entity.GetValue( "playRange", 30f ) };
						AddShapes( entity, source.Shapes );
						if ( source.Shapes.Count == 0 )
						{
							var at = MapPlacements.World( entity );
							source.Shapes.Add( new MapShape { Centre = new Vector3( at.M41, at.M42, at.M43 ), Turn = Quaternion.Identity } );
						}
						Sources.Add( source );
						break;
					case "TppAmbientSoundSource" when fromSources && entity.Get( "ambientIndex" ) is { Count: 1 } index && Convert.ToInt32( index.Values[0] ) is >= 0 and var kindOf && kindOf < Ground.Length:
						Ground[kindOf] ??= Named( entity.GetString( "eventName" ) );
						GroundLoudness = 0;
						break;
					case "SoundAreaGroup":
						if ( entity.GetEntity( "parameter" ) is not { } parameter ) break;
						var area = new MapSoundArea
						{
							Name = entity.Name, Event = Named( parameter.GetString( "ambientEvent" ) ), Priority = entity.GetValue( "priority", 0u ),
							AmbientInOut = parameter.GetValue( "ambientRtpcValue", 0f ), ObjectInOut = parameter.GetValue( "objectRtpcValue", 0f ),
						};
						foreach ( var member in Linked( entity, "members" ) ) AddShapes( member, area.Shapes );
						if ( area.Shapes.Count > 0 ) Areas.Add( area );
						break;
				}
			}
		}
	}
}
