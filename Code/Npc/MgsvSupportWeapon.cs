using FoxEngine.Effects;
using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// An MGSV support weapon in the hand (grenades and other throwables, C-4, mines, decoys; stage 5): the item's model
/// held up in view (Snake has no clips for them), the game's count carried. Primary throws it (an arc from the eye,
/// further the longer it's held, up to <see cref="MaxThrowSpeed"/>) or puts it where the eye is on within reach (C-4
/// sticks to walls; mines and decoys sit on the ground). Secondary sets off its holder's remote charges, one a press, or
/// inflates the decoy pack he put down last (the game's Ready + Action).
/// What it does in the world is <see cref="MgsvSupportItem"/>'s.
/// </summary>
[Title( "MGSV Support Weapon" ), Category( "Metal Gear Solid V" ), Icon( "sports_handball" )]
public sealed class MgsvSupportWeapon : BaseCombatWeapon
{
	/// <summary>Its model (a mount:// weapon model) and the game's numbers.</summary>
	[Property, Group( "MGSV" )] public string ModelPath { get; set; }
	[Property, Group( "MGSV" )] public SupportUse Use { get; set; }
	[Property, Group( "MGSV" )] public SupportKind Kind { get; set; }
	[Property, Group( "MGSV" )] public float Fuse { get; set; } = 3f;
	[Property, Group( "MGSV" )] public float Lasting { get; set; }
	[Property, Group( "MGSV" )] public float BlastRadius { get; set; }
	[Property, Group( "MGSV" )] public float BlastDamage { get; set; }

	/// <summary>The game's blast damage and its scale (<see cref="GameDamage"/>), turned into <see cref="BlastDamage"/> at each throw.</summary>
	[Property, Group( "MGSV" )] public float GameBlastDamage { get; set; }
	[Property, Group( "MGSV" )] public GameDamageScale DamageScale { get; set; }
	[Property, Group( "MGSV" )] public bool NonLethal { get; set; }

	/// <summary>An incendiary's pool of fire (<see cref="MgsvFirePool"/>): radius (engine units), seconds, and the game's life a second inside it (0: none).</summary>
	[Property, Group( "MGSV" )] public float FireRadius { get; set; } = 2.5f * SoldierSettings.Metre;
	[Property, Group( "MGSV" )] public float FireTime { get; set; } = 20f;
	[Property, Group( "MGSV" )] public float GameFireDamage { get; set; }
	[Property, Group( "MGSV" )] public string ActiveEffect { get; set; }
	[Property, Group( "MGSV" )] public string LampEffect { get; set; }

	/// <summary>Its .parts' BreakGimmick effect (a decoy popping).</summary>
	[Property, Group( "MGSV" )] public string BreakEffect { get; set; }

	/// <summary>A placed decoy's durability (game life; the table's 300/500/700 by grade): it stands till shot down. 0: none.</summary>
	[Property, Group( "MGSV" )] public float Durability { get; set; }
	[Property, Group( "MGSV" )] public Vector3 LampPoint { get; set; }

	/// <summary>A placed decoy's balloon (a mount:// model) the folded pack inflates into on secondary, and its puff; null for none.</summary>
	[Property, Group( "MGSV" )] public string InflatedModel { get; set; }
	[Property, Group( "MGSV" )] public string InflateEffect { get; set; }

	/// <summary>The active decoy: its speaker plays Snake's lines while it stands.</summary>
	[Property, Group( "MGSV" )] public bool Talks { get; set; }

	/// <summary>The E-Stun decoy: it shocks whoever is within <see cref="SurgeRadius"/> (engine units) when it pops.</summary>
	[Property, Group( "MGSV" )] public bool Shocks { get; set; }
	[Property, Group( "MGSV" )] public float SurgeRadius { get; set; }

	/// <summary>A decoy put down folded, inflated on secondary.</summary>
	bool Inflates => Kind == SupportKind.Decoy && Use == SupportUse.Placed && !string.IsNullOrEmpty( InflatedModel );

	/// <summary>The model as it lies in the world, shown only while nobody holds it.</summary>
	[Property, Group( "MGSV" )] public GameObject Dropped { get; set; }

	/// <summary>Throw speeds (engine units a second): a quick toss and a full throw held for <see cref="FullThrowSeconds"/>.</summary>
	const float MinThrowSpeed = 450f, MaxThrowSpeed = 1000f, FullThrowSeconds = 0.8f;

	/// <summary>How far ahead it can be put down (engine units).</summary>
	const float PlaceReach = 3f * SoldierSettings.Metre;

	/// <summary>Where it sits in view (forward, right, up from the eye; engine units).</summary>
	static readonly Vector3 HeldOffset = new( 14f, 7f, -7f );

	TimeSince held;
	bool winding;

	Model ItemModel => string.IsNullOrEmpty( ModelPath ) ? null : Model.Load( ModelPath ) is { IsError: false } m ? m : null;

	protected override void OnAwake()
	{
		base.OnAwake();
		if ( Application.IsDedicatedServer ) return;
		var names = new[] { ActiveEffect, LampEffect, BreakEffect, InflateEffect }.Where( n => n is not null ).ToArray();
		if ( names.Length > 0 ) MgsvEffects.Preload( names );
		MgsvEffects.AllowBroadcast( names );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Dropped.IsValid() && Dropped.Enabled == IsHeld ) Dropped.Enabled = !IsHeld;
	}

	// Throwing: held to wind up, let go to throw (placing: a press)

	protected override bool WantsPrimaryAttack()
	{
		if ( Use == SupportUse.Placed ) return Input.Pressed( "attack1" );
		if ( Input.Pressed( "attack1" ) && CanPrimaryAttack() ) { winding = true; held = 0; }
		if ( winding && Input.Released( "attack1" ) ) { winding = false; return true; }
		return false;
	}

	/// <summary>Secondary sets off the holder's remote charges, one a press, or inflates his last decoy pack (it needs no round of its own).</summary>
	public override bool CanSecondaryAttack() => NextSecondaryFire <= 0 && ( Kind == SupportKind.Remote || Inflates );

	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		var ray = AimRay;
		if ( Use == SupportUse.Placed )
		{
			var tr = Scene.Trace.Ray( ray, PlaceReach ).IgnoreGameObjectHierarchy( ( Owner?.GameObject ?? GameObject ).Root ).WithoutTags( "trigger", "playerclip", "debris" ).Run();
			if ( !tr.Hit )
			{
				// Nothing within reach: down at the feet ahead
				var ahead = ray.Position + ray.Forward.WithZ( 0 ).Normal * SoldierSettings.Metre;
				tr = Scene.Trace.Ray( ahead, ahead + Vector3.Down * 3f * SoldierSettings.Metre ).IgnoreGameObjectHierarchy( ( Owner?.GameObject ?? GameObject ).Root ).WithoutTags( "trigger", "playerclip", "debris" ).Run();
				if ( !tr.Hit ) return;
			}
			Put( tr.EndPosition, tr.Normal, ray.Forward );
		}
		else
		{
			float speed = MathX.Lerp( MinThrowSpeed, MaxThrowSpeed, Math.Clamp( held / FullThrowSeconds, 0f, 1f ) );
			var velocity = ( ray.Forward + Vector3.Up * 0.15f ).Normal * speed + ( Owner?.GameObject.Components.Get<PlayerController>()?.Velocity ?? Vector3.Zero ) * 0.5f;
			Throw( ray.Position + ray.Forward * 16f + Vector3.Down * 4f, velocity );
		}
	}

	public override void SecondaryAttack()
	{
		if ( Inflates ) Inflate( ( Owner?.GameObject ?? GameObject ).Root, AimRay.Forward );
		else SetOff( ( Owner?.GameObject ?? GameObject ).Root );
	}

	/// <summary>Host: inflates the pack of this decoy <paramref name="owner"/> put down last, the balloon facing along <paramref name="facing"/>.</summary>
	[Rpc.Host]
	void Inflate( GameObject owner, Vector3 facing )
	{
		MgsvSupportItem.FoldedOf( owner, GameObject ).LastOrDefault()?.Inflate( facing );
	}

	/// <summary>Host: a thrown one leaves the hand, tumbling.</summary>
	[Rpc.Host]
	void Throw( Vector3 origin, Vector3 velocity )
	{
		var go = Spawn( origin, Rotation.Random, placed: false );
		if ( go is null ) return;
		go.NetworkSpawn();
		if ( go.Components.Get<Rigidbody>() is { } body )
		{
			body.Velocity = velocity;
			body.AngularVelocity = Vector3.Random * 8f;
		}
	}

	/// <summary>Host: a placed one, on the surface hit (C-4 flat against it; the rest upright on the ground).</summary>
	[Rpc.Host]
	void Put( Vector3 at, Vector3 normal, Vector3 facing )
	{
		var rotation = Kind == SupportKind.Remote && MathF.Abs( normal.z ) < 0.7f
			? Rotation.LookAt( normal, Vector3.Up ) * Rotation.FromPitch( -90f )
			: Rotation.LookAt( facing.WithZ( 0 ).Normal, normal );
		var go = Spawn( at + normal * 0.5f, rotation, placed: true );
		go?.NetworkSpawn();
	}

	/// <summary>Host: sets off one of <paramref name="owner"/>'s remote charges a press, the first put down first (the game's Ready + Action).</summary>
	[Rpc.Host]
	void SetOff( GameObject owner )
	{
		// Its own kind of charge (C-4, or a DM generator), by the model it is
		MgsvSupportItem.RemoteOf( owner ).FirstOrDefault( c => c.Model == ModelPath )?.GoOff();
	}

	GameObject Spawn( Vector3 at, Rotation rotation, bool placed )
	{
		var go = new GameObject( true, "mgsv_" + Kind.ToString().ToLowerInvariant() ) { NetworkMode = NetworkMode.Object };
		go.WorldPosition = at;
		go.WorldRotation = rotation;
		var renderer = go.AddComponent<ModelRenderer>();
		var model = ItemModel;
		if ( model is not null ) renderer.Model = model;
		else
		{
			renderer.Model = Model.Sphere;
			renderer.Tint = new Color( 0.2f, 0.25f, 0.15f );
			go.WorldScale = 0.08f;
		}
		if ( placed )
		{
			// Fixed where it was put; still shot at and walked into
			if ( model?.Physics?.Parts?.Count > 0 ) go.AddComponent<ModelCollider>().Model = model;
			else if ( model is not null )
			{
				var box = go.AddComponent<BoxCollider>();
				box.Center = model.Bounds.Center;
				box.Scale = Vector3.Max( model.Bounds.Size, 1f );
			}
		}
		else
		{
			go.Tags.Add( "debris" );
			if ( model?.Physics?.Parts?.Count > 0 ) go.AddComponent<ModelCollider>().Model = model;
			else go.AddComponent<SphereCollider>().Radius = model is not null ? MathF.Max( model.Bounds.Size.Length * 0.3f, 1f ) : 3f / 0.08f;
			var body = go.AddComponent<Rigidbody>();
			body.EnhancedCcd = true;
		}
		var item = go.AddComponent<MgsvSupportItem>();
		item.Kind = Kind;
		item.Fuse = Fuse;
		item.Lasting = Lasting;
		item.BlastRadius = BlastRadius;
		item.BlastDamage = DamageScale == GameDamageScale.None ? BlastDamage : GameDamage.Sandbox( GameBlastDamage, DamageScale );
		item.NonLethal = NonLethal;
		item.Model = ModelPath;
		item.FireRadius = FireRadius;
		item.FireTime = FireTime;
		// The game's petrol bombs (a fire row of their own); Survive's burst is the whole of its burning, and leaves none
		item.FireDamage = Kind == SupportKind.Fire && GameFireDamage > 0 ? GameDamage.Sandbox( GameFireDamage, GameDamageScale.Soldier ) : 0f;
		item.ActiveEffect = ActiveEffect;
		item.LampEffect = LampEffect;
		item.BreakEffect = BreakEffect;
		item.Durability = Durability;
		item.LampPoint = LampPoint;
		item.InflatedModel = placed && Inflates ? InflatedModel : null;
		item.InflateEffect = InflateEffect;
		item.Talks = Talks;
		item.Shocks = Shocks;
		item.SurgeRadius = SurgeRadius;
		item.Owner = Attacker;
		item.Weapon = GameObject;
		item.Placed = placed;
		return go;
	}

	/// <summary>The item held up in the right of the view.</summary>
	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController || ItemModel is not { } model ) return;
		var go = new GameObject( GameObject, false, "MGSV view model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		viewItem = new GameObject( go, true, "item" );
		viewItem.LocalPosition = HeldOffset - model.Bounds.Center;
		var renderer = viewItem.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		go.Enabled = true;
		ViewModel = go;
	}

	GameObject viewItem;

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( !viewItem.IsValid() || IsProxy || ItemModel is not { } model ) return;
		// Drawn back over the shoulder while winding up a throw
		float wind = winding ? Math.Clamp( held / FullThrowSeconds, 0f, 1f ) : 0f;
		viewItem.LocalPosition = HeldOffset - model.Bounds.Center + new Vector3( -6f * wind, 2f * wind, 3f * wind );
		viewItem.LocalRotation = Rotation.FromPitch( -20f * wind );
	}

	/// <summary>The item in the holder's right hand.</summary>
	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( HolderRenderer is not { } holder || ItemModel is not { } model ) return;
		var hand = holder.GetBoneObject( "hold_r" ) ?? GameObject;
		var go = new GameObject( hand, true, "MGSV world model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalPosition = -model.Bounds.Center;
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		WorldModel = go;
	}
}
