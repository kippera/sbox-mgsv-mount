using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Being shot (the model's metal hitboxes, from the game's .tgt boxes: the duct ring, head, camera and gun), and
/// going down: it spins and drops, and where it lands it explodes (a <see cref="RadiusDamage"/> tagged "explosion",
/// which knocks soldiers about too) and leaves its wreck, a physics prop of the same model.
/// </summary>
public sealed partial class MgsvUav
{
	Vector3 fallVelocity;
	float fallSpin, fallTilt;
	TimeSince sinceDowned;
	GameObject killer;
	Vector3 lastHitImpulse;

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		var tags = e.DamageInfo.Tags;
		if ( tags is null || tags.Has( "explosion" ) ) return;
		float scale = tags.Has( "camera" ) ? MathF.Max( 1f, UavSettings.WeakPoint )
			: tags.Has( "head" ) ? 1.5f
			: tags.Has( "gun" ) ? 0.75f
			: 1f;
		e.AcceptedDamage *= scale;
	}

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		var info = damage.DamageInfo;
		var attacker = ( damage.Instigator ?? info.Attacker )?.Root;
		lastHitImpulse = info.Impulse ?? Vector3.Zero;
		if ( attacker.IsValid() ) killer = attacker;
		if ( Health < 1f || State == UavState.Downed ) return;
		// Shot at: it knows who by, and calls it in
		if ( attacker.IsValid() && attacker != GameObject && IsLiveTarget( attacker ) && GetDisposition( attacker ) == Disposition.Hostile )
			Spot( attacker );
		else if ( State != UavState.Tracking )
		{
			lastSeen = info.Origin;
			AlertSoldiers( info.Origin );
			StartSearch();
		}
	}

	/// <summary>Down: it falls, spinning, and explodes where it lands (<see cref="OnFixedUpdate"/>).</summary>
	protected override bool BeginDeathSequence( IDamageable.DeathEvent e )
	{
		State = UavState.Downed;
		Target = null;
		burstLeft = 0;
		sinceDowned = 0;
		var flying = GetComponent<Sandbox.Npcs.Layers.FlyingLayer>();
		fallVelocity = ( flying.IsValid() ? flying.Velocity : Vector3.Zero ) + lastHitImpulse.ClampLength( 1f ) * 60f;
		Movement?.Stop();
		foreach ( var mover in GetComponents<Sandbox.Npcs.Layers.MovementLayer>() ) mover.Enabled = false;
		if ( GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = false;
		fallSpin = Game.Random.Float( 300f, 520f ) * ( Game.Random.Int( 1 ) == 0 ? 1f : -1f );
		fallTilt = 0f;
		return true;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( IsProxy || State != UavState.Downed ) return;
		float dt = Time.Delta;
		float gravity = MathF.Abs( Scene.PhysicsWorld.Gravity.z );
		if ( gravity < 1f ) gravity = 800f;
		fallVelocity += Vector3.Down * gravity * dt;
		fallTilt = MathF.Min( 35f, fallTilt + 40f * dt );
		var angles = WorldRotation.Angles();
		WorldRotation = Rotation.From( fallTilt, angles.yaw + fallSpin * dt, 0 );

		var from = WorldPosition + Vector3.Up * 12f;
		var to = from + fallVelocity * dt;
		var trace = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "debris", "ragdoll", "playerclip" ).Run();
		if ( trace.Hit || sinceDowned > 10f )
		{
			if ( trace.Hit ) WorldPosition = trace.HitPosition - Vector3.Up * 12f;
			Explode();
			return;
		}
		WorldPosition += fallVelocity * dt;
	}

	void Explode()
	{
		if ( dead ) return;
		dead = true;
		float radius = MathF.Max( 1f, UavSettings.BlastRadius ) * Metre;
		var at = WorldPosition + Vector3.Up * 16f;
		var blast = new GameObject( true, "mgsv_uav_blast" );
		blast.WorldPosition = at;
		var damage = blast.AddComponent<RadiusDamage>();
		damage.Radius = radius;
		damage.DamageAmount = UavSettings.BlastDamage;
		damage.Occlusion = true;
		damage.DamageTags?.Add( "explosion" );
		damage.Attacker = killer;
		damage.Ignore = GameObject;
		damage.Apply();
		blast.Destroy();
		// The game's: its own burst, and the ground explosion (BreakExplosion; its "Mch" variation isn't supported yet)
		var facing = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) );
		Effects.MgsvEffects.Broadcast( Effects.MgsvEffects.UavExplosionSmall, at, facing );
		Effects.MgsvEffects.Broadcast( Effects.MgsvEffects.UavExplosion, WorldPosition, facing );
		if ( SoldierSettings.Debug ) DebugOverlay.Sphere( new Sphere( at, radius ), new Color( 1f, 0.5f, 0.1f, 0.6f ), 0.8f, default, false );
		EmitStimulus( StimulusKinds.Gunshot, 5000f, 2f );
		// Heard by every soldier around: they come running
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
			if ( soldier.Health > 0 && soldier.Phase < SoldierPhase.Evasion && soldier.WorldPosition.Distance( at ) < 60f * Metre )
				soldier.Suspect( at, urgent: true, startle: soldier.Awareness == SoldierAwareness.Relaxed );
		FinishDeath();
	}

	bool dead;

	/// <summary>Its wreck: the same model and weapon, a physics prop thrown by the blast.</summary>
	protected override GameObject CreateRagdoll()
	{
		var renderer = Renderer;
		if ( !renderer.IsValid() || renderer.Model is null || renderer.Model.IsError ) return null;
		var go = new GameObject( true, $"{GameObject.Name} (wreck)" ) { NetworkMode = NetworkMode.Object };
		go.Tags.Add( "debris" );
		go.WorldTransform = renderer.WorldTransform;
		var wreck = go.AddComponent<SkinnedModelRenderer>();
		wreck.Model = renderer.Model;
		wreck.UseAnimGraph = false;
		wreck.BodyGroups = renderer.BodyGroups;
		wreck.MaterialGroup = renderer.MaterialGroup;
		wreck.Tint = new Color( 0.45f, 0.42f, 0.4f );
		var shell = go.AddComponent<ModelCollider>();
		shell.Model = renderer.Model;
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = 40f;
		// Not colliding till it has cleared the UAV's own movement box (it starts inside it, which shoved it skywards)
		LooseDebris.Release( go, shell, GameObject );
		body.Velocity = Vector3.Up * 120f + Vector3.Random.WithZ( 0 ) * 80f;
		body.AngularVelocity = Vector3.Random * 3f;
		if ( Networking.IsActive ) go.NetworkSpawn();
		return go;
	}
}
