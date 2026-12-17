using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// A 3D convex hull, for a prop's collision shape and its weight. Points are first snapped to a grid and cut down to
	/// those furthest out along 256 directions (so a dense mesh costs no more than a coarse one, and the hull has at most
	/// 256 corners). The hull is then built by quickhull: start from a tetrahedron of extreme points; repeatedly take the
	/// point furthest in front of some face, remove the faces it can see and close the hole with a fan of new faces from
	/// the point to the hole's rim (the "horizon"). Engine-neutral.
	/// </summary>
	public sealed class ConvexHull
	{
		/// <summary>The hull's corner points.</summary>
		public List<Vector3> Points { get; } = new List<Vector3>();

		/// <summary>The hull's faces as a triangle list into <see cref="Points"/>, counter-clockwise seen from outside.</summary>
		public List<int> Triangles { get; } = new List<int>();

		/// <summary>Enclosed volume, in the input's units cubed. Zero when the points are flat or fewer than four.</summary>
		public float Volume { get; private set; }

		/// <summary>False when the points don't span a volume (all on one plane or line); <see cref="Points"/> is then empty.</summary>
		public bool IsSolid => Volume > 0;

		/// <summary>
		/// The hull of <paramref name="input"/>. Points closer together than <paramref name="cell"/> are merged first (a
		/// coarser grid is used when more than <paramref name="maxPoints"/> distinct cells remain).
		/// </summary>
		public static ConvexHull Build( IReadOnlyList<Vector3> input, float cell = 0.25f, int maxPoints = 4096 )
		{
			var hull = new ConvexHull();
			var points = Extremes( Snap( input, cell, maxPoints ), Directions );
			if ( points.Count < 4 ) return hull;
			hull.Run( points );
			return hull;
		}

		/// <summary>How many directions <see cref="Extremes"/> looks along.</summary>
		const int Directions = 256;

		/// <summary>
		/// The points that stick out furthest along each of <paramref name="count"/> directions spread evenly over the sphere
		/// (a Fibonacci spiral). Their hull is a close inner approximation of the full one (every point kept is a true hull
		/// corner) with at most that many corners, which keeps both the hull build and the engine's collision cheap.
		/// </summary>
		static List<Vector3> Extremes( List<Vector3> points, int count )
		{
			if ( points.Count <= count ) return points;
			var chosen = new HashSet<int>();
			float golden = MathF.PI * ( 3f - MathF.Sqrt( 5f ) );
			for ( int d = 0; d < count; d++ )
			{
				float z = 1f - 2f * ( d + 0.5f ) / count;
				float radius = MathF.Sqrt( MathF.Max( 0, 1f - z * z ) );
				var direction = new Vector3( MathF.Cos( golden * d ) * radius, MathF.Sin( golden * d ) * radius, z );
				int best = 0;
				float bestDot = float.MinValue;
				for ( int i = 0; i < points.Count; i++ )
				{
					float dot = Vector3.Dot( points[i], direction );
					if ( dot > bestDot ) { bestDot = dot; best = i; }
				}
				chosen.Add( best );
			}
			var result = new List<Vector3>( chosen.Count );
			foreach ( int i in chosen ) result.Add( points[i] );
			return result;
		}

		/// <summary>One representative point per occupied grid cell, the grid made coarser until few enough remain.</summary>
		static List<Vector3> Snap( IReadOnlyList<Vector3> input, float cell, int maxPoints )
		{
			var result = new List<Vector3>();
			if ( input.Count == 0 ) return result;
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			foreach ( var p in input ) { min = Vector3.Min( min, p ); max = Vector3.Max( max, p ); }
			float size = MathF.Max( max.X - min.X, MathF.Max( max.Y - min.Y, max.Z - min.Z ) );
			cell = MathF.Max( cell, size / 100000f );

			for ( int attempt = 0; attempt < 16; attempt++ )
			{
				var seen = new HashSet<(long, long, long)>();
				result.Clear();
				foreach ( var p in input )
				{
					var key = ( (long)MathF.Floor( ( p.X - min.X ) / cell ), (long)MathF.Floor( ( p.Y - min.Y ) / cell ), (long)MathF.Floor( ( p.Z - min.Z ) / cell ) );
					if ( seen.Add( key ) ) result.Add( p );
				}
				if ( result.Count <= maxPoints ) break;
				cell *= 1.6f;
			}
			return result;
		}

		struct Face
		{
			public int A, B, C;
			public Vector3 Normal;
			public float Offset;
			public bool Removed;
		}

		void Run( List<Vector3> points )
		{
			// Extreme points along each axis, then the pair farthest apart, the point farthest from their line and the point
			// farthest from that plane: a tetrahedron with real volume (or the input is flat)
			var extremes = new int[6];
			for ( int i = 0; i < points.Count; i++ )
			{
				var p = points[i];
				if ( p.X < points[extremes[0]].X ) extremes[0] = i;
				if ( p.X > points[extremes[1]].X ) extremes[1] = i;
				if ( p.Y < points[extremes[2]].Y ) extremes[2] = i;
				if ( p.Y > points[extremes[3]].Y ) extremes[3] = i;
				if ( p.Z < points[extremes[4]].Z ) extremes[4] = i;
				if ( p.Z > points[extremes[5]].Z ) extremes[5] = i;
			}

			int i0 = 0, i1 = 0;
			float best = -1;
			for ( int a = 0; a < 6; a++ )
				for ( int b = a + 1; b < 6; b++ )
				{
					float d = Vector3.DistanceSquared( points[extremes[a]], points[extremes[b]] );
					if ( d > best ) { best = d; i0 = extremes[a]; i1 = extremes[b]; }
				}
			float scale = MathF.Sqrt( MathF.Max( best, 0 ) );
			if ( scale <= 0 ) return;
			float epsilon = scale * 1e-4f;

			var axis = Vector3.Normalize( points[i1] - points[i0] );
			int i2 = -1;
			best = epsilon;
			for ( int i = 0; i < points.Count; i++ )
			{
				var off = points[i] - points[i0];
				float d = ( off - axis * Vector3.Dot( off, axis ) ).Length();
				if ( d > best ) { best = d; i2 = i; }
			}
			if ( i2 < 0 ) return;

			var planeNormal = Vector3.Normalize( Vector3.Cross( points[i1] - points[i0], points[i2] - points[i0] ) );
			int i3 = -1;
			best = epsilon;
			for ( int i = 0; i < points.Count; i++ )
			{
				float d = MathF.Abs( Vector3.Dot( points[i] - points[i0], planeNormal ) );
				if ( d > best ) { best = d; i3 = i; }
			}
			if ( i3 < 0 ) return;

			var faces = new List<Face>();
			// Live faces by their directed edges, so a face's neighbour across an edge is the face holding the reverse edge
			var edges = new Dictionary<long, int>();
			// Quickhull's conflict lists: the points each face still has in front of it
			var outside = new List<List<int>>();
			var centre = ( points[i0] + points[i1] + points[i2] + points[i3] ) / 4;
			int AddFace( int a, int b, int c, bool orient )
			{
				var normal = Vector3.Cross( points[b] - points[a], points[c] - points[a] );
				float length = normal.Length();
				normal = length > 0 ? normal / length : Vector3.UnitZ;
				// The first four face away from the tetrahedron's centre; later ones keep their horizon edge's direction
				if ( orient && Vector3.Dot( normal, points[a] - centre ) < 0 ) { int t = b; b = c; c = t; normal = -normal; }
				int index = faces.Count;
				faces.Add( new Face { A = a, B = b, C = c, Normal = normal, Offset = Vector3.Dot( normal, points[a] ) } );
				outside.Add( null );
				edges[Edge( a, b )] = index;
				edges[Edge( b, c )] = index;
				edges[Edge( c, a )] = index;
				return index;
			}
			float Distance( int face, int point ) => Vector3.Dot( faces[face].Normal, points[point] ) - faces[face].Offset;

			// Hand each point to the first of the given faces it is in front of; points behind them all are inside for good
			void Assign( IEnumerable<int> candidates, List<int> newFaces, int skip )
			{
				foreach ( int point in candidates )
				{
					if ( point == skip ) continue;
					foreach ( int face in newFaces )
					{
						if ( Distance( face, point ) <= epsilon ) continue;
						( outside[face] ?? ( outside[face] = new List<int>() ) ).Add( point );
						break;
					}
				}
			}

			var first = new List<int> { AddFace( i0, i1, i2, true ), AddFace( i0, i1, i3, true ), AddFace( i0, i2, i3, true ), AddFace( i1, i2, i3, true ) };
			var all = new List<int>();
			for ( int i = 0; i < points.Count; i++ )
				if ( i != i0 && i != i1 && i != i2 && i != i3 ) all.Add( i );
			Assign( all, first, -1 );

			var horizon = new List<(int A, int B)>();
			var region = new HashSet<int>();
			var stack = new Stack<int>();
			var created = new List<int>();
			var orphans = new List<int>();
			for ( int guard = 0; guard < points.Count * 4; guard++ )
			{
				// Always add the point furthest out from some face: hulls built this way avoid the sliver faces whose
				// unreliable normals break the incremental build on nearly flat or nearly straight runs of points
				int start = -1;
				for ( int f = 0; f < faces.Count; f++ )
					if ( !faces[f].Removed && outside[f] != null && outside[f].Count > 0 ) { start = f; break; }
				if ( start < 0 ) break;

				int p = outside[start][0];
				foreach ( int candidate in outside[start] )
					if ( Distance( start, candidate ) > Distance( start, p ) ) p = candidate;
				var point = points[p];

				// The faces the point can see, grown from the starting face across shared edges, and the rim around them
				region.Clear();
				horizon.Clear();
				stack.Push( start );
				region.Add( start );
				while ( stack.Count > 0 )
				{
					var face = faces[stack.Pop()];
					foreach ( var (a, b) in new[] { ( face.A, face.B ), ( face.B, face.C ), ( face.C, face.A ) } )
					{
						int neighbour;
						if ( !edges.TryGetValue( Edge( b, a ), out neighbour ) || faces[neighbour].Removed ) { horizon.Add( (a, b) ); continue; }
						if ( region.Contains( neighbour ) ) continue;
						if ( Distance( neighbour, p ) > epsilon )
						{
							region.Add( neighbour );
							stack.Push( neighbour );
						}
						else horizon.Add( (a, b) );
					}
				}

				orphans.Clear();
				foreach ( int f in region )
				{
					var face = faces[f];
					face.Removed = true;
					faces[f] = face;
					edges.Remove( Edge( face.A, face.B ) );
					edges.Remove( Edge( face.B, face.C ) );
					edges.Remove( Edge( face.C, face.A ) );
					if ( outside[f] != null ) orphans.AddRange( outside[f] );
					outside[f] = null;
				}

				created.Clear();
				foreach ( var (a, b) in horizon ) created.Add( AddFace( a, b, p, false ) );
				Assign( orphans, created, p );
			}

			// Gather the corner points actually used and the volume (sum of tetrahedra from the centre)
			var remap = new Dictionary<int, int>();
			float volume = 0;
			foreach ( var face in faces )
			{
				if ( face.Removed ) continue;
				Triangles.Add( Corner( face.A ) );
				Triangles.Add( Corner( face.B ) );
				Triangles.Add( Corner( face.C ) );
				volume += Vector3.Dot( points[face.A] - centre, Vector3.Cross( points[face.B] - centre, points[face.C] - centre ) ) / 6f;
			}
			Volume = MathF.Max( volume, 0 );

			// A hull can't hold more than the box around its points; if rounding ever built a broken one, give up on it
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			foreach ( var point in points ) { min = Vector3.Min( min, point ); max = Vector3.Max( max, point ); }
			var size = max - min;
			if ( !float.IsFinite( Volume ) || Volume > size.X * size.Y * size.Z * 1.001f ) Volume = 0;
			if ( Volume <= 0 ) { Points.Clear(); Triangles.Clear(); Volume = 0; }

			int Corner( int index )
			{
				int mapped;
				if ( remap.TryGetValue( index, out mapped ) ) return mapped;
				mapped = Points.Count;
				Points.Add( points[index] );
				remap.Add( index, mapped );
				return mapped;
			}
		}

		/// <summary>A directed edge as one key.</summary>
		static long Edge( int a, int b ) => ( (long)a << 32 ) | (uint)b;
	}
}
