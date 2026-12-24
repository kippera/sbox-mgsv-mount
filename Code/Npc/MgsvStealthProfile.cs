namespace FoxEngine.Npc;

/// <summary>How a player stands, for the NPCs' eyes and ears (<see cref="MgsvStealthProfile.Stance"/>).</summary>
public enum MgsvStance
{
	/// <summary>From the PlayerController: crouched while it ducks, else standing.</summary>
	Auto,
	Stand,
	Crouch,
	Prone,
}

/// <summary>
/// Put on a player to tell every Fox Engine NPC (MGSV soldiers, UAVs, animals, Survive's wanderers) more than the
/// sandbox's PlayerController knows: lying prone, and how well hidden he is (camouflage, cover, light).
/// <see cref="FoxPerception.Visibility"/> and <see cref="FoxPerception.FootstepNoise"/> read it when it's there, on the
/// player's object or its root. Without one they work as before. Synced from the player's owner, so the host's NPCs see it.
/// </summary>
[Title( "MGSV Stealth Profile" ), Category( "MGSV" ), Icon( "visibility_off" )]
public sealed class MgsvStealthProfile : Component
{
	/// <summary>Standing, crouched or prone; Auto follows the PlayerController's duck.</summary>
	[Property, Sync] public MgsvStance Stance { get; set; } = MgsvStance.Auto;

	/// <summary>Multiplies how easy he is to see, after stance and movement: below 1 hides him (a good camouflage match,
	/// darkness), above 1 shows him up. 0 to 2.</summary>
	[Property, Sync, Range( 0f, 2f )] public float VisibilityScale { get; set; } = 1f;

	/// <summary>The stance in effect for this player: <see cref="Stance"/>, or the duck when it's Auto.</summary>
	public static MgsvStance StanceOf( PlayerController player, MgsvStealthProfile profile )
	{
		if ( profile is not null && profile.Stance != MgsvStance.Auto ) return profile.Stance;
		return player.IsDucking ? MgsvStance.Crouch : MgsvStance.Stand;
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
