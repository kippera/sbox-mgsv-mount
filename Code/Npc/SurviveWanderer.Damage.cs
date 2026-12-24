using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Being hurt, by the game's numbers (<see cref="SurviveVitals"/>, decoded from SsdNpcLevelParameters): its life at
/// survive_npc_level, the sandbox's damage scaled by <see cref="SurviveHurt"/> from where the round landed (its model's
/// hitboxes, <see cref="SurviveHitboxes"/>: the head is weak, the glowing crystals and sacs very weak, the Shell's
/// crystal arm hard).
/// <list type="bullet">
/// <item>A hit it lives through stops its attack and turns it on whoever did it (it has no hit clips to flinch with);
/// of a fire's ticks only the first does.</item>
/// <item>A buried Mimic takes no damage: it comes out after whoever hit it (the Burrow part).</item>
/// <item>A Bomber goes off when it is hurt (the blast comes from its head sac, which bursts: the Combat part) and dies.</item>
/// <item>At no life it drops as its ragdoll, pushed by the killing hit, and dissolves as the game's wanderers do (not the
/// Siren camera or the Gecko, which are machines, nor a Bomber that blew up).</item>
/// </list>
/// </summary>
public sealed partial class SurviveWanderer
{
	/// <summary>Its kind in <see cref="SurviveVitals"/> ("wanderer", "shell" ...): its life and defence. Empty keeps the prefab's health.</summary>
	[Property] public string VitalsId { get; set; }

	SurviveVitals vitals;
	bool vitalsRead;

	internal SurviveVitals Vitals
	{
		get
		{
			if ( !vitalsRead ) { vitalsRead = true; vitals = SurviveVitals.Get( VitalsId ); }
			return vitals;
		}
	}

	Vector3 lastHitPosition, lastHitImpulse;

	/// <summary>Since a burn tick last reached it (host): ticks closer together than that are one fire.</summary>
	TimeSince sinceBurnHit = 1e6f;

	/// <summary>Host, as it starts: its life at the level survive_npc_level says.</summary>
	void ApplyVitals()
	{
		if ( IsProxy || Vitals is not { Killable: true } kind ) return;
		MaxHealth = Health = kind.LifeAt( WandererSettings.Level );
	}

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		var info = e.DamageInfo;
		// A Mimic under the floor comes out for a hit rather than taking it
		if ( Profile.Buried && HitUnderground( info ) )
		{
			e.Cancelled = true;
			return;
		}
		e.AcceptedDamage *= SurviveHurt.Scale( Vitals, info.Tags );
		// A Bomber shot goes off, and the blast takes it with it
		if ( Blows ) e.AcceptedDamage = MathF.Max( e.AcceptedDamage, Health );
	}

	/// <summary>A Bomber with attacks on: any hurt sets it off.</summary>
	bool Blows => WandererSettings.Attack && Profile.BlastRadius > 0 && !exploded;

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		if ( IsProxy ) return;
		var info = damage.DamageInfo;
		lastHitPosition = info.Position;
		lastHitImpulse = info.Impulse ?? Vector3.Zero;
		// Burning (a fire pool's or being alight, a tick at a time): only the first tick stops its attack and turns it, the rest
		// just take health. A Bomber still goes off
		if ( info.Tags?.Has( "burn" ) == true )
		{
			bool burning = sinceBurnHit < 2f;
			sinceBurnHit = 0;
			if ( burning && !Blows ) return;
		}
		CancelAttack();
		if ( Fleshy ) HitEffect( info );
		if ( Blows ) Explode();
		if ( Health < 1f ) return; // dying: OnDeath leaves the ragdoll
		Struck( damage.Instigator ?? info.Attacker, info.Origin.LengthSquared > 1f ? info.Origin : info.Position );
	}

	/// <summary>Hit by <paramref name="attacker"/>: it goes for them when it may, else hurries to where the hit came from.</summary>
	void Struck( GameObject attacker, Vector3 from )
	{
		var root = attacker.IsValid() ? attacker.GetComponentInParent<PlayerController>()?.GameObject ?? attacker.GetComponentInParent<BaseNpc>()?.GameObject : null;
		if ( root.IsValid() && root != GameObject && IsLiveTarget( root ) && GetDisposition( root ) == Disposition.Hostile )
		{
			sinceQuarrySensed = 0;
			lastKnownPosition = root.WorldPosition;
			NoticeMeter = 1;
			Hunt( root );
		}
		else Investigate( from, urgent: true );
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		if ( IsProxy ) { base.OnDeath( e ); return; }
		CancelAttack();
		// It dissolves as it drops, as the game's wanderers do (a Bomber that went off has blown up instead)
		if ( Fleshy && !exploded ) SurviveEffects.Broadcast( SurviveEffects.WandererDissolve, WorldPosition, WorldRotation );
		base.OnDeath( e );
	}

	/// <summary>Its ragdoll, from the pose it is in (a burst sac stays burst), pushed by the hit that killed it.</summary>
	protected override GameObject CreateRagdoll()
	{
		if ( Ragdoll.IsValid() && Ragdoll.Spawn( lastHitPosition, lastHitImpulse ) is { } body ) return body;
		return base.CreateRagdoll();
	}

	/// <summary>A wanderer of flesh (not the Siren camera, not the Gecko machine): it bleeds and dissolves.</summary>
	bool Fleshy => Profile.Kind != WandererKind.Sentinel && ProfileSet != "ssd_gekkou";

	/// <summary>The wanderer's hit effect where the blow or round landed, facing back toward where it came from.</summary>
	void HitEffect( DamageInfo info )
	{
		var at = info.Position.LengthSquared > 1f ? info.Position : WorldPosition + Vector3.Up * MathF.Max( EyeHeight * 0.7f, 10f );
		var back = info.Origin - at;
		var facing = back.LengthSquared > 1f ? Rotation.LookAt( back.Normal ) : WorldRotation;
		SurviveEffects.Broadcast( SurviveEffects.WandererHit, at, facing );
	}

	/// <summary>The Bomber's head sac has burst (synced: every machine hides it).</summary>
	[Sync( SyncFlags.FromHost )] public bool SacBurst { get; set; }

	/// <summary>Where its head sac is now (the bone the game plays its "EXP_Head" on), or null when its model has none.</summary>
	internal Vector3? SacPosition()
	{
		if ( !Renderer.IsValid() || SurviveHitboxes.For( Renderer.Model?.ResourcePath )?.SacBone is not { } bone ) return null;
		return Renderer.TryGetBoneTransform( bone, out var at ) ? at.Position : null;
	}

	/// <summary>Host: bursts the head sac (here at once, so the ragdoll made now has it burst too).</summary>
	internal void BurstSac()
	{
		SacBurst = true;
		ApplySac();
	}

	/// <summary>Every machine: with <see cref="SacBurst"/>, the "head sac" body group shows the burst choice.</summary>
	void ApplySac()
	{
		if ( !SacBurst || !Renderer.IsValid() ) return;
		if ( SurviveHitboxes.For( Renderer.Model?.ResourcePath ) is not { HasSac: true } ) return;
		if ( Renderer.GetBodyGroup( SurviveSac.Group ) != SurviveSac.Burst ) Renderer.SetBodyGroup( SurviveSac.Group, SurviveSac.Burst );
	}
}
