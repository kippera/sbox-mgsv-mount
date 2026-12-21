using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// How hard a sandbox hit lands on a Survive creature, in the game's units (<see cref="SurviveVitals"/>): the sandbox's
/// damage × survive_damage_taken, × survive_weak_damage on an ordinary head or survive_very_weak_damage on a crystal,
/// sac or other weak point, × 1000 / the defence of the part hit. A blast hits the body as a whole (no weak point).
/// Where it landed comes from the hitbox's tags (<see cref="Resource.SurviveHitboxes"/>), or for a boss from
/// <paramref name="weakPoint"/>, found by the hit's position.
/// </summary>
internal static class SurviveHurt
{
	public static float Scale( SurviveVitals vitals, TagSet tags, SurviveWeakVolume weakPoint = null )
	{
		float scale = MathF.Max( 0f, WandererSettings.DamageTaken );
		bool Has( string tag ) => tags is not null && tags.Has( tag );
		if ( Has( "explosion" ) ) return scale * ( vitals?.DefenseScale( SurviveBodyPart.Body ) ?? 1f );

		bool veryWeak = Has( SurviveVitals.TagVeryWeak ) || weakPoint is { VeryWeak: true };
		bool weak = !veryWeak && ( Has( SurviveVitals.TagWeak ) || weakPoint is not null );
		if ( veryWeak ) scale *= MathF.Max( 0f, WandererSettings.VeryWeakDamage );
		else if ( weak ) scale *= MathF.Max( 0f, WandererSettings.WeakDamage );

		var part = Has( SurviveVitals.TagHead ) ? SurviveBodyPart.Head
			: Has( SurviveVitals.TagArmRight ) ? SurviveBodyPart.ArmRight
			: Has( SurviveVitals.TagArmLeft ) ? SurviveBodyPart.ArmLeft
			: Has( SurviveVitals.TagLegs ) ? SurviveBodyPart.Legs
			: SurviveBodyPart.Body;
		return scale * ( vitals?.DefenseScale( part ) ?? 1f );
	}
}
