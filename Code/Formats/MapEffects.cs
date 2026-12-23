using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>An effect that goes on for as long as one is near it: water running off a roof, smoke, a lamp's glare.</summary>
	public sealed class MapEffect
	{
		/// <summary>The .vfx's name.</summary>
		public string Name;

		/// <summary>In s&amp;box's axes and inches, as <see cref="MapPlacement"/> has them.</summary>
		public Vector3 Position;
		public Quaternion Rotation = Quaternion.Identity;

		/// <summary>A lamp's glare, which goes out with the lamp.</summary>
		public bool Glare;
	}

	/// <summary>
	/// The effects a level places (FxLocatorData in its "_effect" DataSets) and its rain (TppWeatherRainData). The mission's
	/// weather and hour decide which are on: those of the rain only when it rains, a lamp's glare only at night.
	/// </summary>
	/// <summary>Drops on the camera's lens in the rain.</summary>
	public sealed class MapLensDrops
	{
		/// <summary>Four drops in a square, told by its alpha.</summary>
		public string Texture;

		/// <summary>How large (of the picture's height), how long they stay, and seconds from one to the next.</summary>
		public float SizeFrom, SizeTo, LifeFrom, LifeTo, Wait;

		/// <summary>None while it looks further down than this (degrees up), and all of them from the second on.</summary>
		public float Appear, All;
	}

	public sealed class MapEffects
	{
		public readonly List<MapEffect> Placed = new List<MapEffect>();

		/// <summary>The rain falling round the camera, the splashes it makes, and the spray blown past; null when it is dry.</summary>
		public string Rain, Splash, Spray;

		/// <summary>Null when it is dry.</summary>
		public MapLensDrops Lens;

		/// <summary>The lightning of its storm; null without one.</summary>
		public MapThunder Thunder;
		public readonly List<string> Problems = new List<string>();

		/// <summary>Haze hundreds of metres across for a far camera: here it would be a flat sheet in one's face.</summary>
		static bool TooLarge( string name ) => name.StartsWith( "fx_tpp_flrsct", StringComparison.Ordinal ) || name.StartsWith( "fx_tpp_cld", StringComparison.Ordinal );

		/// <summary>Reads a level's; null when it lists none.</summary>
		public static MapEffects Read( MapEntry map, PackageIndex packages, FoxDataNames names )
		{
			if ( map.EffectSets.Length == 0 && map.Base == null && !map.Open ) return null;
			var result = new MapEffects();
			var sets = new List<FoxDataSet>();
			foreach ( var (package, path) in map.EffectSets )
			{
				if ( !packages.TryGet( package, path, out var file ) )
				{
					result.Problems.Add( $"{path} isn't in {package}" );
					continue;
				}
				try { sets.Add( FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) ); }
				catch ( InvalidDataException e ) { result.Problems.Add( $"{path}: {e.Message}" ); }
			}
			if ( map.Base is { } ours ) foreach ( var (_, set) in MotherBase.Read( ours.Layout, ours.Cluster, packages, names, result.Problems ) ) sets.Add( set );
			if ( map.Open )
				foreach ( var file in OpenWorld.FilesOf( map.Location, packages, "fox2", "_effect.fox2" ) )
				{
					try { sets.Add( FoxDataSet.Read( packages.ReadMemory( file ).Span, names ) ); }
					catch ( InvalidDataException e ) { result.Problems.Add( $"{file.Path}: {e.Message}" ); }
				}
			// An open world's has the rain it may get, but not now
			foreach ( var set in map.Open ? new List<FoxDataSet>() : sets )
				if ( set.FirstOfClass( "TppWeatherRainData" ) is { } rain )
				{
					result.Rain = VfxCatalog.NameOf( rain.GetString( "vfxFileFallRain" ) );
					result.Spray = VfxCatalog.NameOf( rain.GetString( "vfxFileCameraFog" ) );
					result.Splash = VfxCatalog.NameOf( set.FirstOfClass( "TppFloorRainSplashData" )?.GetString( "vfxFile" ) );
				}
			foreach ( var set in map.Open ? new List<FoxDataSet>() : sets )
				if ( set.FirstOfClass( "TppWaterDropsOnCameraLens" ) is { } lens && lens.GetString( "diffulseTexture" ) is { } drops )
					result.Lens = new MapLensDrops
					{
						Texture = drops, SizeFrom = lens.GetValue( "sizeMin", 0.2f ), SizeTo = lens.GetValue( "sizeMax", 0.35f ), LifeFrom = lens.GetValue( "lifeMin", 0.6f ), LifeTo = lens.GetValue( "lifeMax", 0.8f ),
						Wait = MathF.Max( lens.GetValue( "waitMax", 0.02f ), 0.01f ), Appear = lens.GetValue( "angleAppear", -30f ), All = lens.GetValue( "angleMax", 60f ),
					};
			foreach ( var set in map.Open ? new List<FoxDataSet>() : sets )
				if ( set.FirstOfClass( "TppWeatherThunder" ) is { } thunder && thunder.GetValue( "enable", true ) )
					result.Thunder = new MapThunder
					{
						Probability = Math.Clamp( thunder.GetValue( "probability", 0.5f ), 0, 1 ),
						Shortest = thunder.GetValue( "spotLightLifeMin", 0.3f ), Longest = thunder.GetValue( "spotLightLifeMax", 0.6f ),
						Strong = thunder.GetValue( "fxThresholdStrong", 1f ), Normal = thunder.GetValue( "fxThresholdNormal", 0.5f ), Weak = thunder.GetValue( "fxThresholdWeak", 0.3f ),
						Effects = new[] { "vfxFileStrong", "vfxFileNormal", "vfxFileWeak" }.Select( p => VfxCatalog.NameOf( thunder.GetString( p ) ) ).Where( n => n != null ).Distinct().ToArray(),
					};
			foreach ( var set in sets )
				foreach ( var entity in set.OfClass( "FxLocatorData" ) ) result.Add( entity, map.Lighting.Night );
			foreach ( var set in sets )
				foreach ( var entity in set.OfClass( "FxLocatorArrayData" ) )
					if ( entity.GetString( "vfxlbFile" ) is { } list ) result.AddList( list, packages, map.Lighting.Night );
			return result;
		}

		Dictionary<ulong, string> byHash;

		/// <summary>The Phantom Pain's effects, which lie in a list. What belongs to a named group waits for a script to start it.</summary>
		void AddList( string list, PackageIndex packages, bool night )
		{
			if ( !packages.TryGet( list, out var file ) )
			{
				Problems.Add( $"{list} not found" );
				return;
			}
			if ( byHash == null )
			{
				byHash = new Dictionary<ulong, string>();
				foreach ( var vfx in packages.WithExtension( "vfx" ) ) if ( vfx.Path != null ) byHash[Hashing.HashFileNameWithExtension( vfx.Path ) & Hashing.PathMask] = vfx.Path;
			}
			try
			{
				var grouped = new HashSet<int>();
				var places = FxLocatorFile.Read( packages.ReadMemory( file ).Span, grouped );
				for ( int i = 0; i < places.Count; i++ )
				{
					if ( !byHash.TryGetValue( places[i].Effect & Hashing.PathMask, out var path ) )
					{
						Problems.Add( $"{list}: effect {places[i].Effect:x16} isn't named" );
						continue;
					}
					if ( !grouped.Contains( i ) ) Add( path, places[i].Rotation, places[i].Position, night );
				}
			}
			catch ( InvalidDataException e ) { Problems.Add( $"{list}: {e.Message}" ); }
		}

		void Add( FoxDataEntity entity, bool night )
		{
			// Some belong to what a cutscene swaps in later
			if ( MapPlacements.IsHidden( entity ) || entity.GetString( "vfxFile" ) is not { Length: > 0 } path ) return;
			// Blood, fire and water a script turns on
			if ( MapPlacements.Above( entity ) is { ClassName: "FxLocatorGroup" } group && !string.IsNullOrEmpty( group.GetString( "groupInstanceName" ) ) ) return;
			if ( Matrix4x4.Decompose( MapPlacements.World( entity ), out _, out var turn, out var place ) ) Add( path, turn, place, night );
		}

		void Add( string path, Quaternion turn, Vector3 place, bool night )
		{
			if ( VfxCatalog.NameOf( path ) is not { } name || TooLarge( name ) ) return;
			bool wet = path.IndexOf( "/rain/", StringComparison.OrdinalIgnoreCase ) >= 0, glare = path.IndexOf( "/flare/", StringComparison.OrdinalIgnoreCase ) >= 0;
			if ( wet && Rain == null || glare && !night ) return;
			// A cutscene's shots
			if ( path.IndexOf( "/muzzle/", StringComparison.OrdinalIgnoreCase ) >= 0 || path.IndexOf( "/ricochet/", StringComparison.OrdinalIgnoreCase ) >= 0 ) return;
			// Lamps' shine is for the night, warning lights aren't
			if ( !night && path.IndexOf( "/light/", StringComparison.OrdinalIgnoreCase ) >= 0 && !name.StartsWith( "fx_tpp_lgtalm", StringComparison.Ordinal ) ) return;
			Placed.Add( new MapEffect { Name = name, Position = FmdlCoordinates.Position( place ), Rotation = new Quaternion( turn.Z, turn.X, turn.Y, turn.W ), Glare = glare } );
		}
	}

	/// <summary>A storm's lightning (TppWeatherThunder): how likely, seconds a flash lasts, and how strong one must be for which thunder.</summary>
	public sealed class MapThunder
	{
		public float Probability, Shortest, Longest, Strong, Normal, Weak;

		/// <summary>Effects with nothing to see: each names the sound of a thunder (the strongest one's is empty in the banks).</summary>
		public string[] Effects = Array.Empty<string>();
	}

	/// <summary>
	/// A layer of the rain, read from its effect's nodes: streaks in a box that goes ahead of the camera, falling, each back
	/// at the top (or the other side) when it leaves. Metres, Fox axes in the camera's space: Z ahead, Y up.
	/// </summary>
	public sealed class RainLayer
	{
		public VfxShape Shape;
		public int Count;

		/// <summary>The box's middle, from the camera, and half its size.</summary>
		public Vector3 Centre, Half;
		public Vector3 SpeedFrom, SpeedTo;

		/// <summary>A streak's width and length.</summary>
		public Vector2 SizeFrom, SizeTo;

		/// <summary>The layers of a falling rain effect; those that don't have all of it are left out.</summary>
		public static List<RainLayer> From( VfxEffect effect )
		{
			var layers = new List<RainLayer>();
			foreach ( var shape in effect.Shapes )
			{
				if ( shape.Kind != VfxShapeKind.Plane ) continue;
				var file = effect.File;
				VfxNode number = null, box = null, ahead = null, size = null, speed = null;
				foreach ( var node in Above( file, shape.Node.Index ) )
				{
					if ( node.TypeName == "FxReceiveNumEmitNode" ) number ??= node;
					else if ( node.TypeName == "Unnamed_6120291d1c21" ) box ??= node;
					else if ( node.TypeName == "FxCameraFollowVectorNode" ) ahead ??= node;
					else if ( node.TypeName == "FxRandomVectorNode" )
					{
						var to = node.Vector( 6 );
						// The fall is the only one that goes down fast; a streak's size the only one all above nothing
						if ( to.Y < -5 ) speed ??= node;
						else if ( to.X > 0 && to.Y > 0 ) size ??= node;
					}
				}
				if ( number == null || box == null || ahead == null || size == null || speed == null ) continue;
				Vector3 Of( VfxNode node, int property ) => new Vector3( node.Vector( property ).X, node.Vector( property ).Y, node.Vector( property ).Z ) * node.Float( 0, 0, 1f );
				Vector3 small = Of( size, 6 ), large = Of( size, 5 );
				var half = box.Vector( 2 );
				var centre = ahead.Vector( 0 );
				layers.Add( new RainLayer
				{
					Shape = shape, Count = Math.Clamp( number.Int( 0 ), 0, 400 ),
					Centre = new Vector3( centre.X, centre.Y, centre.Z ), Half = new Vector3( half.X, half.Y, half.Z ),
					SpeedFrom = Of( speed, 6 ), SpeedTo = Of( speed, 5 ),
					SizeFrom = new Vector2( small.X, small.Y ), SizeTo = new Vector2( large.X, large.Y ),
				} );
			}
			return layers;
		}

		/// <summary>
		/// The streaks of the rain's texture, side by side in it, as white pictures as clear as the water bends the light:
		/// the texture is a map of slopes (across in its alpha, along in its green), which the game bends what is behind by.
		/// </summary>
		public static List<byte[]> Streaks( byte[] rgba, int width, int height, int columns )
		{
			var streaks = new List<byte[]>();
			int across = width / columns;
			for ( int c = 0; c < columns; c++ )
			{
				var picture = new byte[across * height * 4];
				for ( int y = 0; y < height; y++ )
					for ( int x = 0; x < across; x++ )
					{
						int from = (y * width + c * across + x) * 4, to = (y * across + x) * 4;
						float a = rgba[from + 3] - 127, b = rgba[from + 1] - 127;
						picture[to] = picture[to + 1] = picture[to + 2] = 255;
						picture[to + 3] = (byte)Math.Clamp( (MathF.Sqrt( a * a + b * b ) - 6) * 2.2f, 0, 255 );
					}
				streaks.Add( picture );
			}
			return streaks;
		}

		/// <summary>Every node that feeds one, nearest first.</summary>
		static List<VfxNode> Above( VfxFile file, int start )
		{
			var found = new List<VfxNode>();
			var seen = new HashSet<int> { start };
			var queue = new Queue<int>();
			queue.Enqueue( start );
			while ( queue.Count > 0 )
			{
				int at = queue.Dequeue();
				foreach ( var edge in file.Edges )
					if ( edge.To == at && seen.Add( edge.From ) )
					{
						found.Add( file.Nodes[edge.From] );
						queue.Enqueue( edge.From );
					}
			}
			return found;
		}
	}
}
