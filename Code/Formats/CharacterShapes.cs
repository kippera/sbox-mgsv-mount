using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// One collision box carried by a bone: <see cref="Centre"/> and <see cref="Rotation"/> in the bone's space (the space
	/// that moves with the bone; in the bind pose, bind rotations being the identity, model space moved to the bone),
	/// <see cref="Size"/> its full extent along its own axes. s&amp;box units, Z up.
	/// </summary>
	public sealed class CharacterShape
	{
		/// <summary>Index into <see cref="CharacterGeometry.Bones"/>.</summary>
		public int Bone;

		public Vector3 Centre;
		public Quaternion Rotation = Quaternion.Identity;
		public Vector3 Size;

		/// <summary>How many skin vertices the box was fitted to.</summary>
		public int Points;

		/// <summary>The box's eight corners in model space, posed by <paramref name="model"/> (the bones' model transforms; null: the bind pose).</summary>
		public Vector3[] Corners( CharacterGeometry geometry, BoneTransform[] model )
		{
			var corners = new Vector3[8];
			var bone = model != null && Bone < model.Length ? model[Bone] : new BoneTransform( geometry.Bones[Bone].Position, Quaternion.Identity );
			for ( int i = 0; i < 8; i++ )
			{
				var local = new Vector3( ( i & 1 ) != 0 ? 0.5f : -0.5f, ( i & 2 ) != 0 ? 0.5f : -0.5f, ( i & 4 ) != 0 ? 0.5f : -0.5f ) * Size;
				corners[i] = bone.Apply( Centre + Vector3.Transform( local, Rotation ) );
			}
			return corners;
		}

		public override string ToString() => $"bone {Bone}: {Size.X:0} x {Size.Y:0} x {Size.Z:0} in, {Points} points";
	}

	/// <summary>
	/// Collision for a huge character that follows its body: a box per part of the skeleton, each carried by its bone, so
	/// one can walk between legs and through the gaps of a jointed body, and shots hit only the body. Engine-neutral.
	/// <list type="bullet">
	/// <item><b>Parts:</b> each vertex of the body (the default outfit's solid surface, all its surfaces when none is
	/// solid, as <see cref="CharacterStance"/>) belongs to its strongest bone. A bone whose skin spans less than a share of
	/// the model's size, or holds too few vertices, hands its skin to its parent (children first, so small chains
	/// collapse into the first bone big enough); the share grows until no more than 20 parts are left.</item>
	/// <item><b>Boxes:</b> each part is boxed in its bone's space, along the axes its points spread most (or the bone's
	/// axes, whichever box is smaller), from the 1st to the 99th percentile of its points on each axis, so a few stray
	/// vertices don't swell it. The skin is posed first (the idle's first frame): the boxes then sit on the body as it
	/// stands, where blended skin between two bones would otherwise drift off a box fitted in the bind pose.</item>
	/// <item><b>Splits:</b> while boxes are left, the part whose box would lose the most empty room is cut in two (across
	/// one of its box's axes, where the two halves' boxes are smallest), if that saves at least 30% of it: a bone whose
	/// skin is in two places (both sides of a body) gets two boxes, with the gap open between them.</item>
	/// </list>
	/// </summary>
	public static class CharacterShapes
	{
		/// <summary>The most boxes a model gets (the Lord of Dust stands four copies).</summary>
		public const int MaxShapes = 28;

		/// <summary>The first share of the model's size a part must span to keep its own box (raised until the cap is met).</summary>
		const float FirstShare = 0.04f;

		/// <summary>A part with fewer vertices than this joins its parent.</summary>
		const int FewestPoints = 24;

		/// <summary>Inches: no box is thinner than this.</summary>
		const float Thinnest = 4f;

		/// <summary>
		/// The boxes for a built character, fitted in <paramref name="pose"/> (the bones' model transforms: its idle's first
		/// frame; null for the bind pose); empty when it has no skin.
		/// </summary>
		public static List<CharacterShape> Build( CharacterGeometry geometry, BoneTransform[] pose = null )
		{
			var shapes = new List<CharacterShape>();
			if ( geometry == null || geometry.IsEmpty || geometry.Bones.Count == 0 ) return shapes;
			var bones = geometry.Bones;

			// Each body vertex, posed, to its strongest bone, in that bone's space
			pose ??= CharacterPose.ToModel( geometry, CharacterPose.BindLocals( geometry ) );
			var inverse = new Quaternion[bones.Count];
			for ( int b = 0; b < bones.Count; b++ ) inverse[b] = Quaternion.Conjugate( pose[b].Rotation );
			var skin = new List<Vector3>[bones.Count];
			for ( int b = 0; b < skin.Length; b++ ) skin[b] = new List<Vector3>();
			bool anySolid = false;
			foreach ( var batch in geometry.Batches )
				anySolid |= batch.DrawnByDefault && batch.Mesh.Surface != null && batch.Mesh.Surface.Solid && batch.Mesh.Positions.Count > 0;
			foreach ( var batch in geometry.Batches )
			{
				if ( !batch.DrawnByDefault ) continue;
				if ( anySolid && ( batch.Mesh.Surface == null || !batch.Mesh.Surface.Solid ) ) continue;
				var positions = batch.Mesh.Positions;
				for ( int v = 0; v < positions.Count; v++ )
				{
					int best = -1;
					float weight = 0;
					for ( int k = 0; k < 4; k++ )
					{
						float w = batch.Weights[v * 4 + k];
						int bone = batch.Bones[v * 4 + k];
						if ( w > weight && bone >= 0 && bone < bones.Count ) { weight = w; best = bone; }
					}
					if ( best < 0 ) continue;
					var p = CharacterStance.Skinned( geometry, batch, pose, positions[v], v );
					skin[best].Add( Vector3.Transform( p - pose[best].Position, inverse[best] ) );
				}
			}

			float size = MathF.Max( Vector3.Distance( geometry.Min, geometry.Max ), 1f );
			List<Vector3>[] merged = null;
			for ( float share = FirstShare; share < 1f; share *= 1.25f )
			{
				merged = Merge( geometry, pose, skin, size * share );
				int count = 0;
				foreach ( var part in merged ) if ( part.Count >= 4 ) count++;
				if ( count <= MergedParts ) break;
			}

			var parts = new List<Part>();
			for ( int b = 0; b < bones.Count; b++ )
				if ( merged[b].Count >= 4 ) parts.Add( new Part( b, merged[b], Fit( merged[b] ) ) );

			// Split the part whose box loses the most empty room in two, while that is a good share of it and boxes are left
			while ( parts.Count < MaxShapes )
			{
				int best = -1;
				float gain = 0;
				for ( int i = 0; i < parts.Count; i++ )
				{
					var part = parts[i];
					part.Halves ??= Split( part );
					if ( part.Halves == null ) continue;
					float saved = Volume( part.Shape.Size ) - Volume( part.Halves[0].Shape.Size ) - Volume( part.Halves[1].Shape.Size );
					if ( saved > gain && saved > BestSplit * Volume( part.Shape.Size ) ) { gain = saved; best = i; }
				}
				if ( best < 0 ) break;
				var halves = parts[best].Halves;
				parts[best] = halves[0];
				parts.Add( halves[1] );
			}

			parts.Sort( ( a, b ) => a.Bone.CompareTo( b.Bone ) );
			foreach ( var part in parts )
			{
				part.Shape.Bone = part.Bone;
				shapes.Add( part.Shape );
			}
			return shapes;
		}

		/// <summary>Parts the skeleton alone leaves (before splitting), at most.</summary>
		const int MergedParts = 20;

		/// <summary>A part is split in two only when the halves' boxes are at least this share smaller than its own.</summary>
		const float BestSplit = 0.3f;

		/// <summary>A bone's points, their box and (once worked out) the best way to cut them in two.</summary>
		sealed class Part
		{
			public readonly int Bone;
			public readonly List<Vector3> Points;
			public readonly CharacterShape Shape;
			public Part[] Halves;
			public bool Tried;

			public Part( int bone, List<Vector3> points, CharacterShape shape )
			{
				Bone = bone;
				Points = points;
				Shape = shape;
			}
		}

		/// <summary>
		/// The cut across one of the part's box axes that leaves the two smallest boxes (by the points' extent on either
		/// side), each half boxed again; null when no cut leaves both halves enough points.
		/// </summary>
		static Part[] Split( Part part )
		{
			if ( part.Tried ) return null;
			part.Tried = true;
			var points = part.Points;
			int n = points.Count;
			if ( n < FewestPoints * 2 ) return null;
			var inverse = Quaternion.Conjugate( part.Shape.Rotation );
			var local = new Vector3[n];
			for ( int i = 0; i < n; i++ ) local[i] = Vector3.Transform( points[i], inverse );

			float bestVolume = float.MaxValue;
			int bestAxis = -1, bestAt = -1;
			int[] bestOrder = null;
			var lowMin = new Vector3[n];
			var lowMax = new Vector3[n];
			for ( int axis = 0; axis < 3; axis++ )
			{
				var order = new int[n];
				var keys = new float[n];
				for ( int i = 0; i < n; i++ ) { order[i] = i; keys[i] = Axis( local[i], axis ); }
				Array.Sort( keys, order );
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				for ( int i = 0; i < n; i++ )
				{
					min = Vector3.Min( min, local[order[i]] );
					max = Vector3.Max( max, local[order[i]] );
					lowMin[i] = min;
					lowMax[i] = max;
				}
				min = new Vector3( float.MaxValue );
				max = new Vector3( float.MinValue );
				for ( int i = n - 1; i >= FewestPoints; i-- )
				{
					min = Vector3.Min( min, local[order[i]] );
					max = Vector3.Max( max, local[order[i]] );
					// Low half: points 0 .. i-1, high half: i .. n-1
					if ( n - i < FewestPoints ) continue;
					float volume = Volume( Vector3.Max( lowMax[i - 1] - lowMin[i - 1], new Vector3( Thinnest ) ) ) + Volume( Vector3.Max( max - min, new Vector3( Thinnest ) ) );
					if ( volume < bestVolume ) { bestVolume = volume; bestAxis = axis; bestAt = i; bestOrder = order; }
				}
			}
			if ( bestAxis < 0 ) return null;
			var low = new List<Vector3>( bestAt );
			var high = new List<Vector3>( n - bestAt );
			for ( int i = 0; i < n; i++ ) ( i < bestAt ? low : high ).Add( points[bestOrder[i]] );
			return new[] { new Part( part.Bone, low, Fit( low ) ), new Part( part.Bone, high, Fit( high ) ) };
		}

		static float Axis( Vector3 v, int axis ) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

		/// <summary>Each bone's skin (in its space) with its small children's (children come after parents, so walking backwards hands parts up).</summary>
		static List<Vector3>[] Merge( CharacterGeometry geometry, BoneTransform[] pose, List<Vector3>[] skin, float smallest )
		{
			var bones = geometry.Bones;
			var merged = new List<Vector3>[bones.Count];
			for ( int b = 0; b < bones.Count; b++ ) merged[b] = new List<Vector3>( skin[b] );
			for ( int b = bones.Count - 1; b >= 0; b-- )
			{
				if ( merged[b].Count == 0 ) continue;
				int parent = bones[b].Parent;
				if ( parent < 0 ) continue;
				if ( merged[b].Count >= FewestPoints && Span( merged[b] ) >= smallest ) continue;
				// From the child's space to the parent's, as they stand in the pose
				var toParent = Quaternion.Conjugate( pose[parent].Rotation );
				foreach ( var p in merged[b] ) merged[parent].Add( Vector3.Transform( pose[b].Apply( p ) - pose[parent].Position, toParent ) );
				merged[b].Clear();
			}
			// A root too small for a box of its own still keeps its skin: it is the last place to put it
			return merged;
		}

		static float Span( List<Vector3> points )
		{
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			foreach ( var p in points ) { min = Vector3.Min( min, p ); max = Vector3.Max( max, p ); }
			return Vector3.Distance( min, max );
		}

		/// <summary>The smaller of the box along the points' main axes and the box along the bone's (points in the bone's space).</summary>
		static CharacterShape Fit( List<Vector3> points )
		{
			var centre = Vector3.Zero;
			foreach ( var p in points ) centre += p;
			centre /= points.Count;

			var principal = PrincipalAxes( points, centre );
			var a = Box( points, Quaternion.Identity );
			var b = Box( points, principal );
			var pick = Volume( b.Size ) < Volume( a.Size ) * 0.95f ? b : a;
			pick.Points = points.Count;
			return pick;
		}

		static float Volume( Vector3 size ) => size.X * size.Y * size.Z;

		/// <summary>The box of the points along the axes of <paramref name="rotation"/>, its centre in model space.</summary>
		static CharacterShape Box( List<Vector3> points, Quaternion rotation )
		{
			var inverse = Quaternion.Conjugate( rotation );
			var xs = new float[points.Count];
			var ys = new float[points.Count];
			var zs = new float[points.Count];
			for ( int i = 0; i < points.Count; i++ )
			{
				var p = Vector3.Transform( points[i], inverse );
				xs[i] = p.X;
				ys[i] = p.Y;
				zs[i] = p.Z;
			}
			Array.Sort( xs );
			Array.Sort( ys );
			Array.Sort( zs );
			var low = new Vector3( Percentile( xs, 0.01f ), Percentile( ys, 0.01f ), Percentile( zs, 0.01f ) );
			var high = new Vector3( Percentile( xs, 0.99f ), Percentile( ys, 0.99f ), Percentile( zs, 0.99f ) );
			var size = Vector3.Max( high - low, new Vector3( Thinnest ) );
			return new CharacterShape { Centre = Vector3.Transform( ( low + high ) * 0.5f, rotation ), Rotation = rotation, Size = size };
		}

		static float Percentile( float[] sorted, float share ) => sorted.Length == 0 ? 0 : sorted[(int)MathF.Round( ( sorted.Length - 1 ) * share )];

		/// <summary>The rotation whose axes are the eigenvectors of the points' covariance (Jacobi sweeps on the 3x3 matrix).</summary>
		static Quaternion PrincipalAxes( List<Vector3> points, Vector3 centre )
		{
			var m = new double[3, 3];
			foreach ( var p in points )
			{
				var d = p - centre;
				double x = d.X, y = d.Y, z = d.Z;
				m[0, 0] += x * x; m[0, 1] += x * y; m[0, 2] += x * z;
				m[1, 1] += y * y; m[1, 2] += y * z; m[2, 2] += z * z;
			}
			m[1, 0] = m[0, 1]; m[2, 0] = m[0, 2]; m[2, 1] = m[1, 2];

			var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
			for ( int sweep = 0; sweep < 32; sweep++ )
			{
				double off = Math.Abs( m[0, 1] ) + Math.Abs( m[0, 2] ) + Math.Abs( m[1, 2] );
				if ( off < 1e-9 * ( Math.Abs( m[0, 0] ) + Math.Abs( m[1, 1] ) + Math.Abs( m[2, 2] ) + 1e-30 ) ) break;
				for ( int p = 0; p < 2; p++ )
					for ( int q = p + 1; q < 3; q++ )
					{
						if ( Math.Abs( m[p, q] ) < 1e-30 ) continue;
						double theta = ( m[q, q] - m[p, p] ) / ( 2 * m[p, q] );
						double t = Math.Sign( theta ) / ( Math.Abs( theta ) + Math.Sqrt( theta * theta + 1 ) );
						if ( theta == 0 ) t = 1;
						double c = 1 / Math.Sqrt( t * t + 1 ), s = t * c;
						for ( int k = 0; k < 3; k++ )
						{
							double mkp = m[k, p], mkq = m[k, q];
							m[k, p] = c * mkp - s * mkq;
							m[k, q] = s * mkp + c * mkq;
						}
						for ( int k = 0; k < 3; k++ )
						{
							double mpk = m[p, k], mqk = m[q, k];
							m[p, k] = c * mpk - s * mqk;
							m[q, k] = s * mpk + c * mqk;
						}
						for ( int k = 0; k < 3; k++ )
						{
							double vkp = v[k, p], vkq = v[k, q];
							v[k, p] = c * vkp - s * vkq;
							v[k, q] = s * vkp + c * vkq;
						}
					}
			}

			// Columns are the axes; make them right-handed, then a rotation matrix to a quaternion
			var ax = new Vector3( (float)v[0, 0], (float)v[1, 0], (float)v[2, 0] );
			var ay = new Vector3( (float)v[0, 1], (float)v[1, 1], (float)v[2, 1] );
			ax = Vector3.Normalize( ax );
			ay = Vector3.Normalize( ay - ax * Vector3.Dot( ay, ax ) );
			var az = Vector3.Cross( ax, ay );
			var matrix = new Matrix4x4( ax.X, ax.Y, ax.Z, 0, ay.X, ay.Y, ay.Z, 0, az.X, az.Y, az.Z, 0, 0, 0, 0, 1 );
			var turn = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( matrix ) );
			return float.IsFinite( turn.X + turn.Y + turn.Z + turn.W ) ? turn : Quaternion.Identity;
		}
	}
}
