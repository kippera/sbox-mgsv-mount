using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Firing: the machine gun in bursts of hitscan rounds from its muzzle (CNP_LMG_MUZZLE_FRASH), traced as the sandbox's
/// guns and the soldiers' are (past movement hulls, onto hitboxes); the launcher a shell every few seconds from its own
/// (CNP_GRENADE_MUZZLE_FRASH) on the arc that lands it at the target's feet. Only at someone it has spotted and still
/// sees, in range, with the gun on them.
/// </summary>
public sealed partial class MgsvUav
{
	/// <summary>Seconds between machine-gun rounds in a burst (about 11 a second).</summary>
	const float RoundGap = 0.09f;

	int burstLeft;
	TimeUntil nextRound, nextBurst, nextShell = 2f;
	int appliedChoice = -1;
	UavVariant lastLauncher = UavVariant.Smoke;
	ModelHitboxes hitboxes;

	/// <summary>The weapon body-group choice a variant shows.</summary>
	static int ChoiceFor( UavVariant variant ) => variant switch
	{
		UavVariant.Smoke or UavVariant.Sleep => UavModel.GrenadeLauncher,
		UavVariant.Unarmed => UavModel.Unarmed,
		_ => UavModel.MachineGun,
	};

	bool Launcher => Variant is UavVariant.Smoke or UavVariant.Sleep;

	/// <summary>
	/// Keeps the model's weapon (and its hitboxes) on the variant; a choice picked in the inspector sets the variant
	/// instead (the launcher keeps smoke or sleep, whichever it last had).
	/// </summary>
	void UpdateWeaponChoice()
	{
		var renderer = Renderer;
		if ( !renderer.IsValid() || renderer.Model is null ) return;
		int choice = renderer.GetBodyGroup( UavModel.WeaponGroup );
		if ( !IsProxy && appliedChoice >= 0 && choice >= 0 && choice != appliedChoice && Variant != UavVariant.Auto )
			Variant = choice switch
			{
				UavModel.MachineGun => UavVariant.MachineGun,
				UavModel.GrenadeLauncher => Launcher ? Variant : lastLauncher,
				_ => UavVariant.Unarmed,
			};
		if ( Launcher ) lastLauncher = Variant;
		if ( Variant == UavVariant.Auto ) return;
		int want = ChoiceFor( Variant );
		if ( choice != want ) renderer.SetBodyGroup( UavModel.WeaponGroup, want );
		appliedChoice = want;

		hitboxes ??= GetComponent<ModelHitboxes>();
		string set = UavLoader.HitboxSet( want );
		if ( hitboxes.IsValid() && ( hitboxes.HitboxSetName ?? "" ) != set ) hitboxes.HitboxSetName = set;
	}

	/// <summary>Fires if it may (host).</summary>
	void UpdateWeapons()
	{
		if ( !UavSettings.Shoot || NpcConVars.NoTarget || State != UavState.Tracking || !Target.IsValid() || sinceSeen > 0.4f ) { burstLeft = 0; return; }
		if ( Variant is UavVariant.Unarmed or UavVariant.Auto || !IsLiveTarget( Target ) ) return;
		var chain = LogicChain();
		var aim = CalculateAimPoint( Target );
		if ( aim.Distance( chain.GunEnd.Position ) > UavSettings.FireRange * Metre ) { burstLeft = 0; return; }
		if ( sinceSpotted < 0.8f ) return; // a moment to turn on them first

		if ( Launcher )
		{
			if ( nextShell > 0 ) return;
			var muzzle = PointOf( UavModel.GrenadeMuzzle, chain );
			if ( ShellVelocity( muzzle, Target.WorldPosition ) is not { } velocity ) return;
			if ( Vector3.GetAngle( chain.GunEnd.Rotation.Forward, velocity ) > 12f ) return;
			nextShell = MathF.Max( 1f, UavSettings.ShellGap );
			UavShell.Fire( GameObject, muzzle, velocity, Variant == UavVariant.Sleep ? UavCloudKind.Sleep : UavCloudKind.Smoke );
			Effects.MgsvEffects.Broadcast( Effects.MgsvEffects.UavLauncherFlash, muzzle, Rotation.LookAt( velocity ) );
			EmitStimulus( StimulusKinds.Gunshot, 1500f, 1f );
			return;
		}

		var lmg = PointOf( UavModel.LmgMuzzle, chain );
		if ( Vector3.GetAngle( chain.GunEnd.Rotation.Forward, aim - lmg ) > 10f ) return;
		if ( burstLeft <= 0 )
		{
			if ( nextBurst > 0 ) return;
			burstLeft = Game.Random.Int( 6, 12 );
			nextRound = 0;
		}
		if ( nextRound > 0 ) return;
		nextRound = RoundGap;
		Round( lmg, aim );
		if ( --burstLeft <= 0 ) nextBurst = Game.Random.Float( 1.1f, 2.2f );
	}

	/// <summary>The gun's pitch for the launcher's arc at <paramref name="point"/> (null for the machine gun, or out of reach).</summary>
	float? LauncherPitch( Chain chain, Vector3 point )
	{
		if ( !Launcher || State != UavState.Tracking || !Target.IsValid() ) return null;
		var velocity = ShellVelocity( PointOf( UavModel.GrenadeMuzzle, chain ), Target.WorldPosition );
		return velocity is { } v ? PitchTo( v ) : null;
	}

	Vector3? ShellVelocity( Vector3 muzzle, Vector3 target )
	{
		float gravity = MathF.Abs( Scene.PhysicsWorld.Gravity.z );
		if ( gravity < 1f ) gravity = 800f;
		return UavShell.Aim( muzzle, target, MathF.Max( 5f, UavSettings.ShellSpeed ) * Metre, gravity );
	}

	/// <summary>One machine-gun round, spread wider at range and against someone hard to see.</summary>
	void Round( Vector3 muzzle, Vector3 aim )
	{
		float visibility = Target.GetComponent<PlayerController>() is { } player ? FoxPerception.Visibility( player ) : 1f;
		float metres = muzzle.Distance( aim ) / Metre;
		float spread = ( 0.8f + metres * 0.04f ) * MathX.Lerp( 0.8f, 1.3f, Math.Clamp( visibility - 0.3f, 0, 1 ) );
		var direction = ( aim - muzzle ).Normal;
		var off = Rotation.From( Game.Random.Float( -spread, spread ), Game.Random.Float( -spread, spread ), 0 );
		direction = ( Rotation.LookAt( direction ) * off ).Forward;
		var end = muzzle + direction * UavSettings.FireRange * Metre * 1.3f;

		var trace = Scene.Trace.Ray( muzzle, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "playercontroller", "trigger", "playerclip" ).UseHitboxes().Run();
		if ( trace.Hit ) end = trace.HitPosition;
		DebugOverlay.Line( muzzle, end, new Color( 1f, 0.85f, 0.4f, 0.9f ), 0.05f, default, false );
		Effects.MgsvEffects.Broadcast( Effects.MgsvEffects.UavGunFlash, muzzle, Rotation.LookAt( direction ) );
		GunShot( muzzle );
		Effects.MgsvEffects.RicochetIfMetal( trace );
		EmitStimulus( StimulusKinds.Gunshot, 3000f, 1.5f );

		if ( !trace.Hit || !trace.GameObject.IsValid() ) return;
		var damageable = trace.GameObject.GetComponentInParent<Component.IDamageable>();
		if ( damageable is null ) return;
		var tags = new TagSet();
		tags.Add( "bullet" );
		if ( trace.Hitbox?.Tags is { } hitboxTags ) tags.Add( hitboxTags );
		var hit = new DamageInfo( UavSettings.Damage, GameObject, null )
		{
			Origin = muzzle,
			Position = trace.HitPosition,
			Normal = trace.Normal,
			Shape = trace.Shape,
			Hitbox = trace.Hitbox,
			Tags = tags,
			Impulse = direction * 2000f,
		};
		if ( !damageable.OnTraceAttack( hit ) ) damageable.OnDamage( hit );
	}

	/// <summary>
	/// The gunshot of the machine gun (the root of a sfx_w_e_&lt;root&gt;_m_active event, as soldiers' guns have): the game's
	/// own UAV gun sound is posted from code under a name not known here, and its muzzle flash names none, so a rifle's.
	/// </summary>
	const string GunSound = "ar00";

	/// <summary>Every machine: one round's gunshot at the muzzle.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void GunShot( Vector3 muzzle ) => SoldierArms.PlayShot( GunSound, muzzle );
}
