using FoxEngine.Formats;

namespace FoxEngine.Resource;

/// <summary>
/// Where each character's body is when it stands: the box its idle takes up (<see cref="CharacterStance"/>: the skin over
/// the idle's frames, the solid body only, never below the floor), kept by <see cref="CharacterLoader"/> per model as it
/// builds it. A model's own bounds are its draw bounds: every bone of every baked clip (an attack's reach, a hover's sway),
/// so they stand far wider than the body and off its centre. Colliders, hulls, eyes and fronts are sized from this instead.
/// A huge character also gets the boxes its collision is made of (<see cref="CharacterShapes"/>, each on a bone, fitted
/// in the same idle), which <see cref="CharacterBoneColliders"/> moves with the bones.
/// </summary>
internal static class CharacterStances
{
	static readonly Dictionary<string, BBox> boxes = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, IReadOnlyList<BoneShape>> shapes = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>One collision box on a bone: where it sits in the bone's space, and its size (inches).</summary>
	internal readonly record struct BoneShape( int Bone, Transform Local, Vector3 Size );

	/// <summary>Keeps <paramref name="box"/> for the model registered at <paramref name="path"/>.</summary>
	internal static void Remember( string path, BBox box )
	{
		if ( string.IsNullOrEmpty( path ) ) return;
		lock ( boxes ) boxes[path] = box;
	}

	/// <summary>The standing box of <paramref name="model"/>; its draw bounds when it isn't a character (or wasn't measured).</summary>
	internal static BBox Of( Model model )
	{
		if ( model is null ) return default;
		lock ( boxes )
		{
			if ( model.ResourcePath is { Length: > 0 } path && boxes.TryGetValue( path, out var box ) ) return box;
			if ( model.Name is { Length: > 0 } name && boxes.TryGetValue( name, out box ) ) return box;
		}
		return model.Bounds;
	}

	/// <summary>The boxes <paramref name="model"/> collides with, bone by bone; null when it has none (not huge, or not measured).</summary>
	internal static IReadOnlyList<BoneShape> ShapesOf( Model model )
	{
		if ( model is null ) return null;
		lock ( shapes )
		{
			if ( model.ResourcePath is { Length: > 0 } path && shapes.TryGetValue( path, out var set ) ) return set;
			if ( model.Name is { Length: > 0 } name && shapes.TryGetValue( name, out set ) ) return set;
		}
		return null;
	}

	/// <summary>
	/// Fits and keeps the collision boxes of the model registered at <paramref name="path"/> (<see cref="CharacterShapes"/>)
	/// in its idle among <paramref name="clips"/> (the bind pose without one).
	/// </summary>
	internal static void RememberShapes( string path, CharacterGeometry geometry, IReadOnlyList<AnimationClip> clips )
	{
		if ( string.IsNullOrEmpty( path ) || geometry is null ) return;
		var idle = clips?.FirstOrDefault( c => c?.Name == MotionRoles.Idle );
		var pose = idle is { FrameCount: > 0 } ? new CharacterPose( geometry, idle, CharacterPose.RootMotion.InPlace ) : null;
		var fitted = CharacterShapes.Build( geometry, pose is { MatchedBones: > 0 } ? pose.Model( 0 ) : null );
		if ( fitted.Count == 0 ) return;
		var set = fitted.Select( s => new BoneShape( s.Bone,
			new Transform( new Vector3( s.Centre.X, s.Centre.Y, s.Centre.Z ), new Rotation( s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W ) ),
			new Vector3( s.Size.X, s.Size.Y, s.Size.Z ) ) ).ToList();
		lock ( shapes ) shapes[path] = set;
	}

	/// <summary>
	/// The standing box of a built character: its idle among <paramref name="clips"/> (the bind pose without one).
	/// False when there's no skin to measure.
	/// </summary>
	internal static bool Measure( CharacterGeometry geometry, IReadOnlyList<AnimationClip> clips, out BBox box )
	{
		var idle = clips?.FirstOrDefault( c => c?.Name == MotionRoles.Idle );
		if ( !CharacterStance.TryBox( geometry, idle, out var min, out var max ) ) { box = default; return false; }
		box = new BBox( new Vector3( min.X, min.Y, min.Z ), new Vector3( max.X, max.Y, max.Z ) );
		return true;
	}
}
