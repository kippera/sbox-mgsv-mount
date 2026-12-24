namespace FoxEngine.Npc;

/// <summary>
/// Put on a player to tell every Fox Engine NPC (MGSV soldiers, UAVs, animals, Survive's wanderers) more than the
/// sandbox's PlayerController knows: lying prone, and how well hidden he is (camouflage, cover, light).
/// <see cref="FoxPerception.Visibility"/> and <see cref="FoxPerception.FootstepNoise"/> read it when it's there, on the
/// player's object or its root. Without one they work as before. Synced from the player's owner, so the host's NPCs see it.
/// <para>
/// Hiding in a box (<see cref="Boxed"/>) and by stealth camo (<see cref="Cloaked"/>) go through every NPC's line of
/// sight (<see cref="Hides"/>, asked by <see cref="FoxPerception.CanSee"/> and the searchlights), so they work for the
/// soldiers, the UAV, Survive's wanderers and the animals alike:
/// <list type="bullet">
/// <item>Cloaked: not seen beyond contact range (<see cref="ContactMetres"/>, the game's contact sight); footsteps are
/// still heard. Someone who had spotted him loses him after his usual time unseen.</item>
/// <item>Boxed and still, further than <see cref="BoxNoticeMetres"/>: it reads as an object, unseen. Moving in view,
/// or closer than that, the box is seen, but hard to make out (<see cref="FoxPerception.Visibility"/>): a soldier gets
/// his "?" and comes to look; within contact range he finds him. Someone who already had him spotted (saw him get in)
/// isn't fooled.</item>
/// </list>
/// </para>
/// </summary>
[Title( "MGSV Stealth Profile" ), Category( "MGSV" ), Icon( "visibility_off" )]
public sealed class MgsvStealthProfile : Component
{
	/// <summary>
	/// How a player stands, for the NPCs' eyes and ears (<see cref="Stance"/>). Nested here so addon scripts can name it:
	/// the engine's type library takes a mount's Components and their public nested types, not a bare enum.
	/// </summary>
	public enum Stances
	{
		/// <summary>From the PlayerController: crouched while it ducks, else standing.</summary>
		Auto,
		Stand,
		Crouch,
		Prone,
	}

	/// <summary>Standing, crouched or prone; Auto follows the PlayerController's duck.</summary>
	[Property, Sync] public Stances Stance { get; set; } = Stances.Auto;

	/// <summary>Multiplies how easy he is to see, after stance and movement: below 1 hides him (a good camouflage match,
	/// darkness), above 1 shows him up. 0 to 2.</summary>
	[Property, Sync, Range( 0f, 2f )] public float VisibilityScale { get; set; } = 1f;

	/// <summary>In a cardboard box (set by the player addon). See the class notes for how NPCs take it.</summary>
	[Property, Sync] public bool Boxed { get; set; }

	/// <summary>Which box, as the addon names it (a slug or the game's camo id); NPCs don't tell boxes apart yet.</summary>
	[Property, Sync] public string Box { get; set; }

	/// <summary>Stealth camo on: unseen beyond contact range.</summary>
	[Property, Sync] public bool Cloaked { get; set; }

	/// <summary>Within this many metres anyone is seen, box or camo (the game's contact sight form).</summary>
	public const float ContactMetres = 2f;

	/// <summary>A still box further than this many metres is taken for an object.</summary>
	public const float BoxNoticeMetres = 5f;

	/// <summary>Slower than this (inches a second) a box counts as still.</summary>
	public const float StillSpeed = 10f;

	/// <summary>
	/// Whether <paramref name="target"/> is hidden from <paramref name="viewer"/> looking from <paramref name="from"/> at
	/// <paramref name="to"/> by its box or stealth camo (see the class notes). False for anyone without a profile.
	/// </summary>
	public static bool Hides( Component viewer, Vector3 from, Vector3 to, GameObject target )
	{
		if ( !target.IsValid() ) return false;
		var player = target.GetComponent<PlayerController>() ?? target.Root.GetComponent<PlayerController>();
		var profile = Find( player );
		if ( profile is null || !profile.Boxed && !profile.Cloaked ) return false;
		float metres = from.Distance( to ) / SoldierSettings.Metre;
		if ( metres <= ContactMetres ) return false;
		if ( profile.Cloaked ) return true;
		// Seen getting in, or already being chased: the box fools nobody who's on him
		if ( OnHim( viewer, target ) ) return false;
		return metres > BoxNoticeMetres && player.Velocity.WithZ( 0 ).Length < StillSpeed;
	}

	static bool OnHim( Component viewer, GameObject target ) => viewer switch
	{
		MgsvSoldier soldier => soldier.Awareness == SoldierAwareness.Spotted && soldier.SpottedTarget.IsValid() && soldier.SpottedTarget.Root == target.Root,
		MgsvUav uav => uav.State == UavState.Tracking && uav.Target.IsValid() && uav.Target.Root == target.Root,
		_ => false,
	};

	/// <summary>The stance in effect for this player: <see cref="Stance"/>, or the duck when it's Auto.</summary>
	public static Stances StanceOf( PlayerController player, MgsvStealthProfile profile )
	{
		if ( profile is not null && profile.Stance != Stances.Auto ) return profile.Stance;
		return player.IsDucking ? Stances.Crouch : Stances.Stand;
	}

	/// <summary>The profile on the player's object, else on its root; null when there is none.</summary>
	public static MgsvStealthProfile Find( PlayerController player )
	{
		if ( !player.IsValid() ) return null;
		var profile = player.GetComponent<MgsvStealthProfile>();
		if ( profile.IsValid() ) return profile;
		profile = player.GameObject.Root.GetComponent<MgsvStealthProfile>();
		return profile.IsValid() ? profile : null;
	}
}
