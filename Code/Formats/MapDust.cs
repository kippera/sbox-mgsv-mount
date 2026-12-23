using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A place the Dust stays out of: what a line on the ground goes round.</summary>
	public sealed class DustClearing
	{
		public string Name;

		/// <summary>Its corners, Fox X and Z in metres; the last joins up with the first.</summary>
		public Vector2[] Line = Array.Empty<Vector2>();

		/// <summary>Metres from the line inwards over which the Dust thins out.</summary>
		public float Fade;

		/// <summary>How far in a point is, metres; below 0 how far out.</summary>
		public float Depth( Vector2 at )
		{
			float nearest = float.MaxValue;
			int turns = 0;
			for ( int i = 0; i < Line.Length; i++ )
			{
				Vector2 a = Line[i], b = Line[(i + 1) % Line.Length], along = b - a;
				float t = along.LengthSquared() < 1e-6f ? 0 : Math.Clamp( Vector2.Dot( at - a, along ) / along.LengthSquared(), 0, 1 );
				nearest = Math.Min( nearest, Vector2.Distance( at, a + along * t ) );
				// Some lines overlap where they close: counted by turns, that is still inside
				float side = along.X * (at.Y - a.Y) - along.Y * (at.X - a.X);
				if ( a.Y <= at.Y && b.Y > at.Y && side > 0 ) turns++;
				else if ( a.Y > at.Y && b.Y <= at.Y && side < 0 ) turns--;
			}
			return turns != 0 ? nearest : -nearest;
		}
	}

	/// <summary>Sheets of drifting mist at the Dust's edge, as the game's own renderer for them is set up.</summary>
	public sealed class DustWall
	{
		public readonly List<MapPlacement> Sheets = new List<MapPlacement>();

		/// <summary>For each of the picture's three layers: how fast it drifts (repeats a second) and how often it repeats, both across and up.</summary>
		public Vector4[] Layers = new Vector4[3];

		/// <summary>Where along a sheet it comes in and goes out, and the same upwards.</summary>
		public Vector4 Edges;

		/// <summary>Metres from the camera over which it comes in, and from far off over which it goes.</summary>
		public Vector2 Near, Far;

		/// <summary>Metres before what stands behind it over which it goes.</summary>
		public float Soft;
	}

	/// <summary>Where the Dust of Metal Gear Survive lies: everywhere but in its clearings (docs/SURVIVE_MAPS_RESEARCH.md).</summary>
	public sealed class MapDust
	{
		/// <summary>The game's picture of the mist, a layer to each of its colours.</summary>
		public const string Picture = "/Assets/ssd/effect/vfx_pic/fogwall/fx_fogwall_1k_rgb01.ftex";

		public readonly List<DustClearing> Clearings = new List<DustClearing>();
		public readonly List<DustWall> Walls = new List<DustWall>();
		public readonly List<string> Problems = new List<string>();

		/// <summary>How thick it is at a place (Fox X and Z, metres): 0 in a clearing, 1 in the Dust.</summary>
		public float At( float x, float z )
		{
			float dust = 1;
			foreach ( var clearing in Clearings )
			{
				float depth = clearing.Depth( new Vector2( x, z ) );
				if ( depth <= 0 ) continue;
				float share = Math.Clamp( 1 - depth / Math.Max( clearing.Fade, 0.1f ), 0, 1 );
				dust = Math.Min( dust, share * share * (3 - 2 * share) );
			}
			return dust;
		}

		/// <summary>Reads a level's; null when it has none.</summary>
		public static MapDust Read( MapEntry map, PackageIndex packages, FoxDataNames names )
		{
			if ( !map.Partial ) return null;
			string path = $"{map.LevelFolder}location/{map.Location}/block_common/{map.Location}_common_effect.fox2";
			if ( !packages.TryGet( path, out var file ) ) return null;
			var dust = new MapDust();
			FoxDataSet set;
			try { set = FoxDataSet.Read( packages.ReadMemory( file ).Span, names ); }
			catch ( InvalidDataException e )
			{
				dust.Problems.Add( $"{path}: {e.Message}" );
				return dust;
			}
			foreach ( var entity in set.OfClass( "FogWallControllerData" ) )
			{
				if ( entity.GetEntity( "fogWallPath" ) is not { } line )
				{
					dust.Problems.Add( $"{entity.Name} has no line" );
					continue;
				}
				var world = MapPlacements.World( line );
				var corners = new List<Vector2>();
				foreach ( var node in line.GetEntities( "nodes" ) )
				{
					var at = Vector3.Transform( node.GetValue( "position", Vector3.Zero ), world );
					corners.Add( new Vector2( at.X, at.Z ) );
				}
				if ( corners.Count >= 3 ) dust.Clearings.Add( new DustClearing { Name = entity.Name, Line = corners.ToArray(), Fade = entity.GetValue( "fogFadeStartDistance", 25f ) } );
				else dust.Problems.Add( $"{entity.Name}: a line of {corners.Count} points" );
			}
			foreach ( var entity in set.OfClass( "SsdPutMistWallData" ) )
			{
				var near = entity.GetValue( "camFadeParam", new Vector4( 7.5f, 15, 75, 87 ) );
				var far = entity.GetValue( "generalParam", new Vector4( 500, 600, 0, 0 ) );
				var wall = new DustWall
				{
					Layers = new[] { entity.GetValue( "textureParam", Vector4.Zero ), entity.GetValue( "textureParam2", Vector4.Zero ), entity.GetValue( "textureParam3", Vector4.Zero ) },
					Edges = entity.GetValue( "edgeFadeRate", new Vector4( 0.15f, 0.85f, 0.25f, 0.95f ) ),
					Near = new Vector2( near.X, near.Y ), Far = new Vector2( far.X, far.Y ), Soft = entity.GetValue( "depthBlend", 5f ),
				};
				foreach ( var sheet in entity.GetEntities( "staticModels" ) )
				{
					if ( sheet.GetString( "modelFile" ) is not { } model || !Matrix4x4.Decompose( MapPlacements.World( sheet ), out var scale, out var turn, out var at ) ) continue;
					// As MapPlacements puts everything
					wall.Sheets.Add( new MapPlacement { Model = model, Class = "SsdPutMistWallData", Position = FmdlCoordinates.Position( at ), Rotation = new Quaternion( turn.Z, turn.X, turn.Y, turn.W ), Scale = new Vector3( scale.Z, scale.X, scale.Y ) } );
				}
				if ( wall.Sheets.Count > 0 ) dust.Walls.Add( wall );
			}
			return dust.Clearings.Count > 0 ? dust : null;
		}
	}
}
