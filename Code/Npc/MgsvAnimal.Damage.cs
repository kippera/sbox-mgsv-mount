using FoxEngine.Effects;
using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Being hurt: the sandbox's damage scaled as the soldiers' (mgsv_ai_damage_taken) against its life (its
/// <see cref="AnimalProfile.Life"/>, ours: a goat takes two rifle rounds, a wolf three, the bear about a dozen). A hit
/// it lives through bleeds (a bird loses feathers: the game's fx_tpp_splbrdwng01_s1 from TppCritterBird's vfxFiles,
/// the others its fx_tpp_splbld01_s1LG), flinches it with its hit clip, and then a grazer, rat or bird runs (or takes
/// off) from where it came, a predator goes for whoever did it, and D-Dog for a soldier that did. At no life it drops as
/// its ragdoll, pushed by the killing hit.
/// </summary>
public sealed partial class MgsvAnimal
{
	const string BloodEffect = "fx_tpp_splbld01_s1LG";

	static readonly string[] HitEffects = { BloodEffect, "fx_tpp_splbrdwng01_s1" };

	string HitEffectName => Profile.HitEffect ?? BloodEffect;

	Vector3 lastHitPosition, lastHitImpulse;

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		e.AcceptedDamage *= SoldierSettings.DamageTaken;
	}

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		if ( IsProxy ) return;
		var info = damage.DamageInfo;
		lastHitPosition = info.Position;
		lastHitImpulse = info.Impulse ?? Vector3.Zero;
		var at = info.Position.LengthSquared > 1f ? info.Position : WorldPosition + Vector3.Up * MathF.Max( EyeHeight * 0.7f, 4f );
		var back = info.Origin - at;
		// Burning (a fire pool's or being alight, a tick at a time): no blood, and it runs from the fire rather than flinching each tick
		bool burn = info.Tags.Has( "burn" );
		if ( !burn ) MgsvEffects.Broadcast( HitEffectName, at, back.LengthSquared > 1f ? Rotation.LookAt( back.Normal ) : WorldRotation );
		if ( Health < 1f ) return; // dying: OnDeath leaves the ragdoll
		Hurt();
		if ( burn )
		{
			if ( State != AnimalState.Fleeing && Profile.Kind != AnimalKind.Companion ) Flee( info.Origin.LengthSquared > 1f ? info.Origin : WorldPosition - WorldRotation.Forward * 40f );
			return;
		}
		Struck( damage.Instigator ?? info.Attacker, info.Origin.LengthSquared > 1f ? info.Origin : info.Position );
	}

	/// <summary>Hit by <paramref name="attacker"/> from <paramref name="from"/>: it flinches, then runs, or goes for them.</summary>
	void Struck( GameObject attacker, Vector3 from )
	{
		var root = attacker.IsValid() ? attacker.GetComponentInParent<PlayerController>()?.GameObject ?? attacker.GetComponentInParent<BaseNpc>()?.GameObject : null;
		notice = 1f;
		switch ( Profile.Kind )
		{
			case AnimalKind.Bird:
				Disturb( from );
				return;
			case AnimalKind.Grazer or AnimalKind.Critter:
				Flee( from );
				// Its hit clip in place of a startle: a moment's flinch before it runs
				if ( HasClip( AnimalRoles.Hit ) ) startleEnds = PlayOnce( AnimalRoles.Hit ) * 0.35f;
				return;
			default:
				bool busy = State == AnimalState.Hunting && phase is HuntPhase.Attack or HuntPhase.Maul;
				if ( !busy && HasClip( AnimalRoles.Hit ) ) flinchEnds = PlayOnce( AnimalRoles.Hit ) * 0.5f;
				if ( root.IsValid() && root != GameObject && GetDisposition( root ) == Disposition.Hostile ) Hunt( root, threaten: false );
				else if ( Profile.Kind == AnimalKind.Predator && root.IsValid() && root.GetComponent<PlayerController>() is not null ) Hunt( root, threaten: false );
				return;
		}
	}

	/// <summary>Its ragdoll, from the pose it is in, pushed by the hit that killed it.</summary>
	protected override GameObject CreateRagdoll()
	{
		if ( Ragdoll.IsValid() && Ragdoll.Spawn( lastHitPosition, lastHitImpulse ) is { } body ) return body;
		return base.CreateRagdoll();
	}
}
