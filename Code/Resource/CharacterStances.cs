using FoxEngine.Formats;

namespace FoxEngine.Resource;

/// <summary>
/// Where each character's body is when it stands: the box its idle takes up (<see cref="CharacterStance"/>: the skin over
/// the idle's frames, the solid body only, never below the floor), kept by <see cref="CharacterLoader"/> per model as it
/// builds it. A model's own bounds are its draw bounds: every bone of every baked clip (an attack's reach, a hover's sway),
/// so they stand far wider than the body and off its centre. Colliders, hulls, eyes and fronts are sized from this instead.
/// </summary>
internal static class CharacterStances
{
	static readonly Dictionary<string, BBox> boxes = new( StringComparer.OrdinalIgnoreCase );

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
