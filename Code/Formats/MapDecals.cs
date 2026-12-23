// The road file's layout checked against kapuragu/FoxEngineTemplates (MIT): ftdp.bt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>What a decal looks like: the game's three textures by path; null where it has none.</summary>
	public sealed class MapDecalLook
	{
		public string Name, Color, Normal, Specular;
	}

	/// <summary>A picture projected onto chosen things: a sign's writing, dirt, a puddle, markings (one of a DecalArray).</summary>
	public sealed class MapDecal
	{
		public MapDecalLook Look;

		/// <summary>
		/// Fox space. The box is centred on X and Z and stands on its place along Y, which points out of the surface; the
		/// picture's top is towards +Z and its right towards -X.
		/// </summary>
		public Vector3 Position, Size;
		public Quaternion Rotation;
		public Vector2 Repeat = Vector2.One;
		public float Opacity = 1;

		/// <summary>The higher, the later it is drawn.</summary>
		public int Priority;

		/// <summary>Surfaces turned further from it than this (degrees) don't take it.</summary>
		public float Steepest = 60;

		/// <summary>What it is on; and whether the ground is.</summary>
		public readonly List<MapPlacement> On = new List<MapPlacement>();
		public bool OnGround;
	}

	/// <summary>A strip along the ground: a road or a path (one of a .ftdp).</summary>
	public sealed class MapRoad
	{
		public MapDecalLook Look;
		public int Material, Priority;
		public float Width = 1, Opacity = 1;
		public Vector2 Repeat = Vector2.One;

		/// <summary>Metres over which it fades in and out at its ends.</summary>
		public float Fade;

		/// <summary>Its two sides in turn, Fox metres.</summary>
		public Vector3[] Points;

		// A grid to find a road by place (not needed), then the count and where each is, all counted from the node's data
		public static List<MapRoad> Read( ReadOnlySpan<byte> data )
		{
			var file = FoxNodeFile.Read( data );
			var node = file.Nodes.Find( n => n.Flags == 0xC && n.DataOffset != 0 ) ?? throw new InvalidDataException( "no roads in the file" );
			int from = node.DataOffset;
			int table = from + I32( data, from + 0x3C ), count = I32( data, table );
			if ( count < 0 || count > 65536 ) throw new InvalidDataException( $"{count} roads" );
			var result = new List<MapRoad>( count );
			for ( int i = 0; i < count; i++ )
			{
				int at = from + I32( data, table + 8 + i * 4 ), points = I32( data, at + 4 );
				if ( points < 4 || points % 2 != 0 || at + 0x40 + points * 16L > data.Length ) throw new InvalidDataException( $"road {i} has {points} points" );
				var road = new MapRoad
				{
					Material = I32( data, at ), Priority = I32( data, at + 8 ), Width = F32( data, at + 0x10 ), Repeat = new Vector2( F32( data, at + 0x14 ), F32( data, at + 0x18 ) ),
					Fade = F32( data, at + 0x1C ), Opacity = F32( data, at + 0x28 ), Points = new Vector3[points],
				};
				for ( int p = 0; p < points; p++ ) road.Points[p] = new Vector3( F32( data, at + 0x40 + p * 16 ), F32( data, at + 0x44 + p * 16 ), F32( data, at + 0x48 + p * 16 ) );
				result.Add( road );
			}
			return result;
		}

		static int I32( ReadOnlySpan<byte> data, int at ) => at >= 0 && at + 4 <= data.Length ? BinaryPrimitives.ReadInt32LittleEndian( data.Slice( at ) ) : throw new InvalidDataException( "a road lies outside the file" );
		static float F32( ReadOnlySpan<byte> data, int at ) => BitConverter.Int32BitsToSingle( I32( data, at ) );
	}

	/// <summary>
	/// Cuts decals and roads out of the surfaces they lie on: meshes of their own, a hair above, in s&amp;box space. The engine's
	/// own decals can't be kept to chosen things.
	/// </summary>
	public sealed class MapDecalMesh
	{
		public readonly List<Vector3> Positions = new List<Vector3>(), Normals = new List<Vector3>();
		public readonly List<Vector4> Tangents = new List<Vector4>();
		public readonly List<Vector2> Uvs = new List<Vector2>();
		public readonly List<float> Alphas = new List<float>();
		public readonly List<int> Indices = new List<int>();

		/// <summary>Inches off the surface.</summary>
		const float Lift = 0.06f;

		struct Corner
		{
			public Vector3 Position, Normal;

			public static Corner Between( Corner a, Corner b, float t ) => new Corner { Position = Vector3.Lerp( a.Position, b.Position, t ), Normal = Vector3.Lerp( a.Normal, b.Normal, t ) };
		}

		readonly List<Corner> polygon = new List<Corner>(), cut = new List<Corner>();

		/// <summary>Keeps the part of the polygon where the distance isn't negative.</summary>
		bool Cut( Func<Vector3, float> distance )
		{
			cut.Clear();
			for ( int i = 0; i < polygon.Count; i++ )
			{
				Corner a = polygon[i], b = polygon[(i + 1) % polygon.Count];
				float from = distance( a.Position ), to = distance( b.Position );
				if ( from >= 0 ) cut.Add( a );
				if ( from >= 0 != to >= 0 ) cut.Add( Corner.Between( a, b, from / (from - to) ) );
			}
			polygon.Clear();
			polygon.AddRange( cut );
			return polygon.Count >= 3;
		}

		void Emit( Func<Vector3, Vector2> uv, Func<Vector3, float> alpha, Vector3 right, Vector3 down )
		{
			int first = Positions.Count;
			foreach ( var corner in polygon )
			{
				var normal = corner.Normal.LengthSquared() > 1e-6f ? Vector3.Normalize( corner.Normal ) : Vector3.UnitZ;
				var tangent = right - normal * Vector3.Dot( right, normal );
				tangent = tangent.LengthSquared() > 1e-6f ? Vector3.Normalize( tangent ) : Vector3.Normalize( Vector3.Cross( down, normal ) );
				Positions.Add( corner.Position + normal * Lift );
				Normals.Add( normal );
				Tangents.Add( new Vector4( tangent, Vector3.Dot( Vector3.Cross( normal, tangent ), down ) >= 0 ? 1 : -1 ) );
				Uvs.Add( uv( corner.Position ) );
				Alphas.Add( alpha( corner.Position ) );
			}
			for ( int i = 2; i < polygon.Count; i++ )
			{
				Indices.Add( first );
				Indices.Add( first + i - 1 );
				Indices.Add( first + i );
			}
		}

		/// <summary>Adds a decal's part of some triangles, given with their corners' normals in s&amp;box space.</summary>
		public void Add( MapDecal decal, IEnumerable<(Vector3 A, Vector3 B, Vector3 C, Vector3 Na, Vector3 Nb, Vector3 Nc)> triangles )
		{
			var origin = FmdlCoordinates.Position( decal.Position );
			Vector3 Way( Vector3 axis ) => FmdlCoordinates.Direction( Vector3.Transform( axis, decal.Rotation ) );
			Vector3 x = Way( Vector3.UnitX ), y = Way( Vector3.UnitY ), z = Way( Vector3.UnitZ );
			var size = decal.Size * FmdlCoordinates.Scale;
			if ( !(size.X > 0.01f && size.Y > 0.001f && size.Z > 0.01f) ) return;
			float flattest = MathF.Cos( decal.Steepest * MathF.PI / 180 );
			// A box round the box, to leave out most triangles at once
			var middle = origin + y * size.Y / 2;
			float reach = size.Length() / 2;
			foreach ( var (a, b, c, na, nb, nc) in triangles )
			{
				if ( Vector3.Distance( Vector3.Clamp( middle, Vector3.Min( a, Vector3.Min( b, c ) ), Vector3.Max( a, Vector3.Max( b, c ) ) ), middle ) > reach ) continue;
				var face = Vector3.Cross( b - a, c - a );
				if ( face.LengthSquared() < 1e-8f || Vector3.Dot( Vector3.Normalize( face ), y ) < flattest ) continue;
				polygon.Clear();
				polygon.Add( new Corner { Position = a, Normal = na } );
				polygon.Add( new Corner { Position = b, Normal = nb } );
				polygon.Add( new Corner { Position = c, Normal = nc } );
				if ( !Cut( p => size.X / 2 - Vector3.Dot( p - origin, x ) ) || !Cut( p => size.X / 2 + Vector3.Dot( p - origin, x ) )
					|| !Cut( p => size.Z / 2 - Vector3.Dot( p - origin, z ) ) || !Cut( p => size.Z / 2 + Vector3.Dot( p - origin, z ) )
					|| !Cut( p => Vector3.Dot( p - origin, y ) ) || !Cut( p => size.Y - Vector3.Dot( p - origin, y ) ) ) continue;
				Emit( p => new Vector2( 0.5f - Vector3.Dot( p - origin, x ) / size.X, 0.5f - Vector3.Dot( p - origin, z ) / size.Z ) * decal.Repeat, _ => decal.Opacity, -x, -z );
			}
		}

		/// <summary>Adds a road's part of the ground, each stretch between two pairs of its points on its own.</summary>
		public void Add( MapRoad road, GroundTriangles ground )
		{
			var points = Array.ConvertAll( road.Points, FmdlCoordinates.Position );
			static Vector2 Flat( Vector3 v ) => new Vector2( v.X, v.Y );
			float length = 0;
			for ( int i = 0; i + 3 < points.Length; i += 2 ) length += Vector2.Distance( Flat( points[i] + points[i + 1] ) / 2, Flat( points[i + 2] + points[i + 3] ) / 2 );
			float along = 0, width = MathF.Max( road.Width, 0.1f ) * FmdlCoordinates.Scale, fade = road.Fade * FmdlCoordinates.Scale;
			for ( int i = 0; i + 3 < points.Length; i += 2 )
			{
				Vector2 a = Flat( points[i] ), b = Flat( points[i + 1] ), c = Flat( points[i + 2] ), d = Flat( points[i + 3] );
				float stretch = Vector2.Distance( (a + b) / 2, (c + d) / 2 ), start = along;
				along += stretch;
				// Distance from the line from one point to another, positive on the side of a third
				static Func<Vector3, float> Side( Vector2 from, Vector2 to, Vector2 inside )
				{
					var way = Vector2.Normalize( to - from );
					var normal = new Vector2( -way.Y, way.X );
					if ( Vector2.Dot( inside - from, normal ) < 0 ) normal = -normal;
					return p => Vector2.Dot( Flat( p ) - from, normal );
				}
				if ( Vector2.Distance( a, b ) < 0.1f || Vector2.Distance( c, d ) < 0.1f || Vector2.Distance( a, c ) < 0.1f || Vector2.Distance( b, d ) < 0.1f ) continue;
				var centre = (a + b + c + d) / 4;
				Func<Vector3, float> near = Side( a, b, centre ), far = Side( c, d, centre ), left = Side( a, c, centre ), right = Side( b, d, centre );
				static float Share( float from, float to ) => from + to > 1e-4f ? Math.Clamp( from / (from + to), 0, 1 ) : 0;
				var across = Vector2.Normalize( b - a + d - c );
				var ahead = Vector2.Normalize( c - a + d - b );
				foreach ( var (p0, p1, p2, n0, n1, n2) in ground.In( Vector2.Min( Vector2.Min( a, b ), Vector2.Min( c, d ) ), Vector2.Max( Vector2.Max( a, b ), Vector2.Max( c, d ) ) ) )
				{
					polygon.Clear();
					polygon.Add( new Corner { Position = p0, Normal = n0 } );
					polygon.Add( new Corner { Position = p1, Normal = n1 } );
					polygon.Add( new Corner { Position = p2, Normal = n2 } );
					if ( !Cut( near ) || !Cut( far ) || !Cut( left ) || !Cut( right ) ) continue;
					float Along( Vector3 p ) => start + Share( near( p ), far( p ) ) * stretch;
					// As long as it is wide, a picture isn't stretched
					Emit( p => new Vector2( Share( left( p ), right( p ) ), Along( p ) / width ) * road.Repeat,
						p => road.Opacity * (fade > 0.1f ? Math.Clamp( MathF.Min( Along( p ), length - Along( p ) ) / fade, 0, 1 ) : 1), new Vector3( across, 0 ), new Vector3( ahead, 0 ) );
				}
			}
		}
	}

	/// <summary>The ground's triangles by place.</summary>
	public sealed class GroundTriangles
	{
		const float Square = 8 * FmdlCoordinates.Scale;

		readonly Dictionary<(int, int), List<(TerrainPatch Patch, int Triangle)>> squares = new Dictionary<(int, int), List<(TerrainPatch, int)>>();

		static int Of( float v ) => (int)MathF.Floor( v / Square );

		public void Add( TerrainPatch patch )
		{
			for ( int t = 0; t + 2 < patch.Indices.Length; t += 3 )
			{
				Vector3 a = patch.Positions[patch.Indices[t]], b = patch.Positions[patch.Indices[t + 1]], c = patch.Positions[patch.Indices[t + 2]];
				if ( Vector3.Cross( b - a, c - a ).Z <= 1 ) continue; // Skirts
				Vector3 min = Vector3.Min( a, Vector3.Min( b, c ) ), max = Vector3.Max( a, Vector3.Max( b, c ) );
				for ( int x = Of( min.X ); x <= Of( max.X ); x++ )
					for ( int y = Of( min.Y ); y <= Of( max.Y ); y++ )
					{
						if ( !squares.TryGetValue( (x, y), out var list ) ) squares[(x, y)] = list = new List<(TerrainPatch, int)>();
						list.Add( (patch, t) );
					}
			}
		}

		public IEnumerable<(Vector3, Vector3, Vector3, Vector3, Vector3, Vector3)> In( Vector2 min, Vector2 max )
		{
			var seen = new HashSet<(TerrainPatch, int)>();
			for ( int x = Of( min.X ); x <= Of( max.X ); x++ )
				for ( int y = Of( min.Y ); y <= Of( max.Y ); y++ )
				{
					if ( !squares.TryGetValue( (x, y), out var list ) ) continue;
					foreach ( var (patch, t) in list )
					{
						if ( !seen.Add( (patch, t) ) ) continue;
						int a = patch.Indices[t], b = patch.Indices[t + 1], c = patch.Indices[t + 2];
						yield return (patch.Positions[a], patch.Positions[b], patch.Positions[c], patch.Normals[a], patch.Normals[b], patch.Normals[c]);
					}
				}
		}

		/// <summary>Those a decal may reach.</summary>
		public IEnumerable<(Vector3, Vector3, Vector3, Vector3, Vector3, Vector3)> Near( MapDecal decal )
		{
			var at = FmdlCoordinates.Position( decal.Position );
			float reach = decal.Size.Length() * FmdlCoordinates.Scale;
			return In( new Vector2( at.X - reach, at.Y - reach ), new Vector2( at.X + reach, at.Y + reach ) );
		}

		/// <summary>The triangles of a model where it stands.</summary>
		public static IEnumerable<(Vector3, Vector3, Vector3, Vector3, Vector3, Vector3)> Of( MapModel model, MapPlacement place )
		{
			Vector3 Turned( Vector3 normal ) => Vector3.Transform( Vector3.Normalize( normal / place.Scale ), place.Rotation );
			foreach ( var part in model.Parts )
			{
				if ( part.Batch.Surface.Blend is PropBlend.Translucent or PropBlend.Additive ) continue;
				var batch = part.Batch;
				for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
				{
					int a = batch.Indices[t], b = batch.Indices[t + 1], c = batch.Indices[t + 2];
					yield return (place.ToWorld( batch.Positions[a] ), place.ToWorld( batch.Positions[b] ), place.ToWorld( batch.Positions[c] ), Turned( batch.Normals[a] ), Turned( batch.Normals[b] ), Turned( batch.Normals[c] ));
				}
			}
		}
	}
}
