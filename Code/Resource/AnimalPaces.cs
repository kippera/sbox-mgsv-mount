using FoxEngine.Formats;

namespace FoxEngine.Resource;

/// <summary>
/// The pace of an animal's baked clips (<see cref="MgsvAnimal"/>), remembered by model as <see cref="CharacterLoader"/>
/// builds it: each clip's length and how fast its root crosses the ground (<see cref="MotionLibrary.GroundSpeed"/>, the
/// clips being played in place), so an animal walks and runs at its feet's own pace, and its one-shots (an attack, a
/// take-off) are timed by their real length and carry it as far as the game's root motion does.
/// </summary>
internal static class AnimalPaces
{
	/// <summary>
	/// One clip: its length (seconds), its ground speed (inches a second; 0 for one that doesn't travel), and how far its
	/// root goes over it, ahead and up (inches: a bird's take-off climbs away 10 to 15 m, a jackal's lunge covers 4 m).
	/// </summary>
	internal readonly record struct Pace( float Duration, float Speed, float Travel, float Rise );

	static readonly Dictionary<string, Dictionary<string, Pace>> byModel = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Remembers the paces of a model's clips, by its path, per clip name (animals only).</summary>
	internal static void Remember( string path, CharacterGeometry geometry, IReadOnlyList<AnimationClip> clips )
	{
		if ( string.IsNullOrEmpty( path ) || clips is null ) return;
		var paces = new Dictionary<string, Pace>( StringComparer.OrdinalIgnoreCase );
		foreach ( var clip in clips )
		{
			if ( clip is null || string.IsNullOrEmpty( clip.Name ) ) continue;
			float speed = MotionLibrary.GroundSpeed( geometry, clip, out _ ) * Npc.SoldierSettings.Metre;
			float travel = new System.Numerics.Vector2( clip.RootTravel.X, clip.RootTravel.Z ).Length() * Npc.SoldierSettings.Metre;
			float rise = clip.RootTravel.Y * Npc.SoldierSettings.Metre;
			paces[clip.Name] = new Pace( clip.Duration, float.IsFinite( speed ) ? speed : 0f, float.IsFinite( travel ) ? travel : 0f, float.IsFinite( rise ) ? rise : 0f );
		}
		lock ( byModel ) byModel[path] = paces;
	}

	/// <summary>A model's clip paces by name; null when it wasn't built here (an animal then falls back to its profile's speeds).</summary>
	internal static Dictionary<string, Pace> Of( Model model )
	{
		if ( model is null ) return null;
		lock ( byModel )
		{
			if ( model.ResourcePath is { Length: > 0 } path && byModel.TryGetValue( path, out var found ) ) return found;
			if ( model.Name is { Length: > 0 } name && byModel.TryGetValue( name, out found ) ) return found;
		}
		return null;
	}
}
