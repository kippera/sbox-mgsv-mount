using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// An MGSV shield in the hand (the PB shield, sd02; stage 5): held up in front, it stops rounds. A blocker the shield's
/// size (its model's bounds: a slab facing +X, about 0.6 m by 1.1 m) stands in front of the holder on the host, its own
/// object so the rounds that hit it reach nobody (they ring off its metal). Lowered it covers the left of the body;
/// raised (secondary) it's brought round to cover the middle. Primary bashes with it: the game's ATK_ShieldSlash
/// stamina (1600) to whoever is within reach in front, and a shove.
/// </summary>
[Title( "MGSV Shield" ), Category( "Metal Gear Solid V" ), Icon( "shield" )]
public sealed class MgsvShield : BaseCombatWeapon
{
	[Property, Group( "MGSV" )] public string ModelPath { get; set; }

	/// <summary>A bash's stamina damage (the game's), over the soldiers' melee scale.</summary>
	[Property, Group( "MGSV" )] public float BashDamage { get; set; } = 1f;

	/// <summary>The game's bash stamina (ATK_ShieldSlash), turned into <see cref="BashDamage"/> at each bash when set.</summary>
	[Property, Group( "MGSV" )] public float GameBashStamina { get; set; }

	/// <summary>The model as it lies in the world, shown only while nobody holds it.</summary>
	[Property, Group( "MGSV" )] public GameObject Dropped { get; set; }

	/// <summary>Raised to the middle (synced, so the host's blocker follows).</summary>
	[Sync] public bool Raised { get; set; }

	/// <summary>How far in front of the holder the shield stands, and how far a bash reaches (engine units).</summary>
	const float Ahead = 28f, BashReach = 1.6f * SoldierSettings.Metre;

	GameObject blocker, viewShield;
	float raise;
	TimeSince bashed = 10f;

	Model ShieldModel => string.IsNullOrEmpty( ModelPath ) ? null : Model.Load( ModelPath ) is { IsError: false } m ? m : null;

	public override bool CanSecondaryAttack() => false;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Dropped.IsValid() && Dropped.Enabled == IsHeld ) Dropped.Enabled = !IsHeld;
		if ( IsHeld && !IsProxy ) Raised = Input.Down( "attack2" );
		raise = MathX.Approach( raise, IsHeld && Raised ? 1f : 0f, Time.Delta * 5f );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost ) return;
		if ( !IsHeld || Holder is not { } holder || ShieldModel is not { } model )
		{
			if ( blocker.IsValid() ) blocker.Enabled = false;
			return;
		}
		if ( !blocker.IsValid() ) blocker = MakeBlocker( model );
		blocker.Enabled = true;
		// Faces where the holder looks (turned, not tipped), from the left to the middle as it's raised
		var yaw = holder is PlayerController pc ? Rotation.FromYaw( pc.EyeAngles.yaw ) : holder.GameObject.WorldRotation;
		var middle = holder.GameObject.WorldPosition + Vector3.Up * ( 0.95f * SoldierSettings.Metre );
		blocker.WorldRotation = yaw;
		blocker.WorldPosition = middle + yaw.Forward * Ahead + yaw.Left * MathX.Lerp( 9f, 0f, raise ) - Vector3.Up * MathX.Lerp( 6f, 0f, raise );
	}

	/// <summary>The shield's stand-in for rounds: a slab of its size, the shield's own object (not the holder's, whose hits would hurt him).</summary>
	GameObject MakeBlocker( Model model )
	{
		var go = new GameObject( true, "MGSV shield blocker" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.Tags.Add( "shield" );
		var box = go.AddComponent<BoxCollider>();
		var size = model.Bounds.Size;
		box.Center = model.Bounds.Center;
		box.Scale = new Vector3( MathF.Max( size.x, 2f ), MathF.Max( size.y, 10f ), MathF.Max( size.z, 20f ) );
		box.Static = true;
		if ( Surface.FindByName( "metal" ) is { } metal ) box.Surface = metal;
		return go;
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		if ( blocker.IsValid() ) blocker.Destroy();
	}

	protected override void OnDestroy()
	{
		if ( blocker.IsValid() ) blocker.Destroy();
		base.OnDestroy();
	}

	protected override bool WantsPrimaryAttack() => Input.Pressed( "attack1" );

	public override void PrimaryAttack()
	{
		bashed = 0;
		Bash();
	}

	/// <summary>Host: a shove with the shield's edge at the first body in reach in front.</summary>
	[Rpc.Host]
	void Bash()
	{
		if ( Holder is not { } holder ) return;
		var forward = holder is PlayerController pc ? pc.EyeAngles.Forward : holder.GameObject.WorldRotation.Forward;
		var from = holder.GameObject.WorldPosition + Vector3.Up * ( 1.2f * SoldierSettings.Metre );
		var trace = Scene.Trace.Sphere( 14f, from, from + forward * BashReach ).IgnoreGameObjectHierarchy( holder.GameObject.Root )
			.WithoutTags( "trigger", "shield" ).Run();
		if ( !trace.Hit || !trace.GameObject.IsValid() ) return;
		var tags = new TagSet();
		tags.Add( "melee" );
		float bash = GameBashStamina > 0f ? GameDamage.Sandbox( GameBashStamina, GameDamageScale.SoldierStamina ) : BashDamage;
		var hit = new DamageInfo( bash, holder.GameObject.Root, GameObject )
		{
			Origin = from,
			Position = trace.HitPosition,
			Normal = trace.Normal,
			Tags = tags,
			Impulse = forward * 30000f,
		};
		if ( trace.GameObject.GetComponentInParent<Component.IDamageable>() is { } target ) target.OnDamage( hit );
		else if ( trace.Body is { } body ) body.ApplyImpulseAt( trace.HitPosition, forward * 400f * body.Mass );
		MgsvEffects.RicochetIfMetal( trace );
	}

	/// <summary>The shield up in front of the left of the view.</summary>
	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController || ShieldModel is not { } model ) return;
		var go = new GameObject( GameObject, false, "MGSV view model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		viewShield = new GameObject( go, true, "shield" );
		var renderer = viewShield.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		go.Enabled = true;
		ViewModel = go;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( !viewShield.IsValid() || IsProxy ) return;
		// Its grip (the model's origin) low on the left; raised, in front of the chest so its top edge sits under the eye
		float t = raise * raise * ( 3f - 2f * raise );
		float punch = bashed < 0.3f ? MathF.Sin( bashed / 0.3f * MathF.PI ) : 0f;
		viewShield.LocalPosition = Vector3.Lerp( new Vector3( 22f, -13f, -20f ), new Vector3( 20f, -2f, -22f ), t ) + Vector3.Forward * 8f * punch;
		viewShield.LocalRotation = Rotation.FromYaw( MathX.Lerp( 18f, 0f, t ) );
	}

	/// <summary>The shield on the holder's left forearm.</summary>
	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( HolderRenderer is not { } holder || ShieldModel is not { } model ) return;
		var hand = holder.GetBoneObject( "hold_l" ) ?? holder.GetBoneObject( "hand_L" ) ?? GameObject;
		var go = new GameObject( hand, true, "MGSV world model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		WorldModel = go;
	}
}
