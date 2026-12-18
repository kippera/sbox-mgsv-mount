namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// A bone's place relative to something else (its parent, or the model): rotate by <see cref="Rotation"/>, then move by
	/// <see cref="Position"/>. No scale: Fox Engine motion doesn't scale bones.
	/// </summary>
	public struct BoneTransform
	{
		public Vector3 Position;
		public Quaternion Rotation;

		public BoneTransform( Vector3 position, Quaternion rotation )
		{
			Position = position;
			Rotation = rotation;
		}

		public static BoneTransform Identity => new BoneTransform( Vector3.Zero, Quaternion.Identity );

		/// <summary>A point given in this transform's space, in the space outside it.</summary>
		public Vector3 Apply( Vector3 point ) => Vector3.Transform( point, Rotation ) + Position;

		/// <summary>A direction given in this transform's space, in the space outside it.</summary>
		public Vector3 ApplyDirection( Vector3 direction ) => Vector3.Transform( direction, Rotation );

		/// <summary>
		/// A transform given relative to this one (a child bone's local transform) expressed in the space outside this one:
		/// parent.Then( local ) is the child's model transform when parent is the parent's model transform.
		/// </summary>
		public BoneTransform Then( BoneTransform child )
		{
			// System.Numerics: a * b is the Hamilton product, the rotation b first and then a
			return new BoneTransform( Apply( child.Position ), Quaternion.Normalize( Rotation * child.Rotation ) );
		}

		public override string ToString() => $"{Position} {Rotation}";
	}

	/// <summary>
	/// Animation in Fox Engine space to animation in s&amp;box space, the same basis change <see cref="FmdlCoordinates"/>
	/// uses for meshes and skeletons (and <see cref="PropGeometry"/> for props): Fox (x, y, z) in metres is s&amp;box
	/// (z, x, y) in inches. That map is a proper rotation of the axes (determinant +1, no mirror: both spaces are
	/// right-handed), so:
	/// <list type="bullet">
	/// <item>a local position converts like any point: (x, y, z) -> (z, x, y) * 39.3701;</item>
	/// <item>a local rotation keeps its angle and turns its axis the same way: quaternion (x, y, z, w) -> (z, x, y, w).
	/// Rotating a Fox vector and then converting it gives the same as converting both and rotating in s&amp;box space
	/// (PoseProbe checks this on random values);</item>
	/// <item>bind rotations are the identity on both sides (Fox bones store positions only), so a bone's bind local
	/// transform is just its offset from its parent;</item>
	/// <item>the root bone (any bone without a parent) is placed in model space, raised by
	/// <see cref="CharacterGeometry.GroundOffset"/> because the built character stands its soles on the origin while
	/// Fox puts the origin at the hips.</item>
	/// </list>
	/// </summary>
	public static class AnimationSpace
	{
		/// <summary>A Fox local rotation as an s&amp;box local rotation.</summary>
		public static Quaternion Rotation( Quaternion fox ) => new Quaternion( fox.Z, fox.X, fox.Y, fox.W );

		/// <summary>A Fox local position (metres) as an s&amp;box local position (inches).</summary>
		public static Vector3 Position( Vector3 fox ) => FmdlCoordinates.Position( fox );

		/// <summary>The lift every root bone gets: <see cref="CharacterGeometry.GroundOffset"/> along s&amp;box Z.</summary>
		public static Vector3 Lift( CharacterGeometry geometry ) => new Vector3( 0, 0, geometry.GroundOffset );

		/// <summary>True for a bone placed in model space (no parent): it carries the ground lift.</summary>
		public static bool IsRoot( CharacterGeometry geometry, int bone ) => geometry.Bones[bone].Parent < 0;

		/// <summary>
		/// The bone's bind transform relative to its parent, s&amp;box space: its offset from the parent with no rotation; for
		/// a root its model position, which already includes the ground lift.
		/// </summary>
		public static BoneTransform BindLocal( CharacterGeometry geometry, int bone )
		{
			var b = geometry.Bones[bone];
			var position = b.Parent >= 0 ? b.Position - geometry.Bones[b.Parent].Position : b.Position;
			return new BoneTransform( position, Quaternion.Identity );
		}

		/// <summary>The bone's bind offset from its parent in Fox space (metres), what a clip's position track holds at rest.</summary>
		public static Vector3 FoxBindLocal( CharacterGeometry geometry, int bone )
		{
			var b = geometry.Bones[bone];
			return b.Parent >= 0 ? b.FoxPosition - geometry.Bones[b.Parent].FoxPosition : b.FoxPosition;
		}

		/// <summary>The quaternion scaled to unit length; the identity for a zero or non-finite one (a damaged sample).</summary>
		public static Quaternion Unit( Quaternion q )
		{
			float length = q.Length();
			if ( !( length > 1e-6f ) || float.IsInfinity( length ) ) return Quaternion.Identity;
			return Quaternion.Multiply( q, 1f / length );
		}

		/// <summary>
		/// A clip sample for one bone (Fox space, parent-relative; either part may be missing) as the bone's s&amp;box local
		/// transform. What the sample leaves out comes from the bind pose: no rotation, the bind offset. A root's position
		/// is raised by the ground lift.
		/// </summary>
		public static BoneTransform Local( CharacterGeometry geometry, int bone, Vector3? foxPosition, Quaternion? foxRotation )
		{
			var result = BindLocal( geometry, bone );
			if ( foxRotation is Quaternion q ) result.Rotation = Unit( Rotation( q ) );
			if ( foxPosition is Vector3 p )
				result.Position = IsRoot( geometry, bone ) ? Position( p ) + Lift( geometry ) : Position( p );
			return result;
		}
	}
}
