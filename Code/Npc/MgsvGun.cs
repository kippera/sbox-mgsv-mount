using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// A Phantom Pain gun in the player's hands (stage 5c): the engine's weapon with the game's numbers (rate, trigger,
/// magazine and reserve, spread, damage; <see cref="Resource.GunPrefab"/> sets them from <see cref="Formats.GunStats"/>),
/// its own model in the hand and in front of the camera, its muzzle flash and the player's fire sound
/// (sfx_w_p_&lt;root&gt;). Bullets and shotgun pellets are the engine's networked shots; a launcher's shell bursts where
/// it lands (the hand grenade's blast). Darts and other non-lethal rounds tire rather than wound (the MGSV soldiers'
/// stamina, as CQC does). The secondary button raises it to the eye (a scope zooms in).
/// </summary>
[Title( "MGSV Gun" ), Category( "Metal Gear Solid V" ), Icon( "gps_fixed" )]
public sealed class MgsvGun : BaseCombatWeapon
{
	/// <summary>The gun's model (a mount:// weapon model, 5a).</summary>
	[Property, Group( "MGSV" )] public string ModelPath { get; set; }

	/// <summary>Its fire sound root ("ar00").</summary>
	[Property, Group( "MGSV" )] public string SoundRoot { get; set; }

	/// <summary>Its muzzle flash effect (a .vfx name), and where on the model it leaves.</summary>
	[Property, Group( "MGSV" )] public string Flash { get; set; }
	[Property, Group( "MGSV" )] public Vector3 MuzzlePoint { get; set; }

	/// <summary>The scope's zoom (0: iron sights).</summary>
	[Property, Group( "MGSV" )] public float ScopeZoom { get; set; }

	/// <summary>Its rounds tire (darts, rubber) rather than wound.</summary>
	[Property, Group( "MGSV" )] public bool NonLethal { get; set; }

	/// <summary>A launcher: each round is a shell bursting where it lands, this far (engine units) for this damage.</summary>
	[Property, Group( "MGSV" )] public bool Shell { get; set; }
	[Property, Group( "MGSV" )] public float BlastRadius { get; set; }
	[Property, Group( "MGSV" )] public float BlastDamage { get; set; }

	/// <summary>The gun's model as it lies in the world, shown only while nobody holds it.</summary>
	[Property, Group( "MGSV" )] public GameObject Dropped { get; set; }

	[ConVar( "mgsv_gun_volume", Help = "Volume of the MGSV player guns' shots (0-1)" )]
	public static float Volume { get; set; } = 0.8f;

	/// <summary>Where the gun sits in view (forward, right, up from the eye; engine units), at the hip and raised to the eye.</summary>
	static readonly Vector3 HipOffset = new( 16f, 7f, -8f ), EyeOffset = new( 12f, 0f, -3.2f );

	/// <summary>Holding it up to the eye.</summary>
	public bool Aiming { get; private set; }

	float raise;
	GameObject viewGun;

	protected override void OnAwake()
	{
		base.OnAwake();
		if ( NonLethal ) AttackDamageTags?.Add( "melee" );
		if ( !Application.IsDedicatedServer )
		{
			SoldierArms.Prepare( SoundRoot, player: true );
			if ( Flash is not null ) MgsvEffects.Preload( new[] { Flash } );
			if ( Shell ) MgsvEffects.Preload( new[] { MgsvEffects.GrenadeBlast } );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Dropped.IsValid() && Dropped.Enabled == IsHeld ) Dropped.Enabled = !IsHeld;
		if ( IsProxy ) return;
		Aiming = IsHeld && Input.Down( "attack2" ) && !IsReloading;
		raise = MathX.Approach( raise, Aiming ? 1f : 0f, Time.Delta * 6f );
		if ( viewGun.IsValid() )
		{
			float t = raise * raise * ( 3f - 2f * raise );
			viewGun.LocalPosition = Vector3.Lerp( HipOffset, EyeOffset, t );
			// Through a scope there is only the scope's view
			viewGun.Enabled = !( ScopeZoom > 1f && raise > 0.95f );
		}
	}

	Model GunModel => !string.IsNullOrEmpty( ModelPath ) && Model.Load( ModelPath ) is { IsError: false } model ? model : null;

	/// <summary>No arms rig: the gun itself in front of the camera, at the hip or raised to the eye.</summary>
	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController || GunModel is not { } model ) return;
		var go = new GameObject( GameObject, false, "MGSV view model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		viewGun = new GameObject( go, true, "gun" );
		viewGun.LocalPosition = HipOffset;
		var renderer = viewGun.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		go.Enabled = true;
		ViewModel = go;
	}

	/// <summary>The gun on the holder's hand bone: the game's models already lie along +X, top up, grip at the origin.</summary>
	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( HolderRenderer is not { } holder || GunModel is not { } model ) return;
		var parent = holder.GetBoneObject( HoldBone ) ?? GameObject;
		var go = new GameObject( parent, true, "MGSV world model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalTransform = global::Transform.Zero;
		go.AddComponent<ModelRenderer>().Model = model;
		WorldModel = go;
	}

	/// <summary>Its owner looking through his own eyes (the view gun is what he sees); in third person the hand's is.</summary>
	bool FirstPerson => viewGun.IsValid() && viewGun.Active && Holder is PlayerController { ThirdPerson: false };

	/// <summary>The muzzle point of the gun as drawn: in view for its owner in first person, else in the hand.</summary>
	public override Transform GetMuzzleTransform()
	{
		var shown = FirstPerson ? viewGun : WorldModel.IsValid() ? WorldModel : viewGun.IsValid() ? viewGun : null;
		if ( shown is null ) return base.GetMuzzleTransform();
		return new Transform( shown.WorldTransform.PointToWorld( MuzzlePoint ), shown.WorldRotation );
	}

	/// <summary>The engine's shot (impact, tracer), and the game's: its flash at the muzzle and the player's fire sound.</summary>
	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents || Application.IsDedicatedServer ) return;
		var muzzle = GetMuzzleTransform();
		var direction = ( shot.HitPosition - muzzle.Position ).Normal;
		if ( direction.IsNearZeroLength ) direction = muzzle.Rotation.Forward;
		if ( Flash is not null ) MgsvEffects.Play( Flash, muzzle.Position, Rotation.LookAt( direction ) );
		SoldierArms.PlayShot( SoundRoot, muzzle.Position, player: true, volume: Volume );
	}

	/// <summary>Bullets as the engine fires them; a launcher's shell flies to where the eye is on and bursts there.</summary>
	public override void PrimaryAttack()
	{
		if ( !Shell )
		{
			base.PrimaryAttack();
			return;
		}
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		var ray = AimRay;
		var tr = Scene.Trace.Ray( ray, 300f * SoldierSettings.Metre )
			.IgnoreGameObjectHierarchy( ( Owner?.GameObject ?? GameObject ).Root )
			.WithoutTags( "trigger", "playerclip" )
			.Run();
		ShootEffects( new ShotEffect( tr.EndPosition, false, -ray.Forward, null, null, null, false ) );
		Burst( tr.EndPosition - ray.Forward * 8f );
	}

	/// <summary>Host: the shell bursts, hurting everyone around not shielded, with the hand grenade's blast.</summary>
	[Rpc.Host]
	void Burst( Vector3 at )
	{
		if ( BlastDamage > 0f && BlastRadius > 0f )
		{
			var blast = new GameObject( true, "mgsv_shell_blast" );
			blast.WorldPosition = at;
			var damage = blast.AddComponent<RadiusDamage>();
			damage.Radius = BlastRadius;
			damage.DamageAmount = BlastDamage;
			damage.Occlusion = true;
			damage.DamageTags?.Add( "explosion" );
			damage.Attacker = Attacker;
			damage.Apply();
			blast.Destroy();
		}
		MgsvEffects.Broadcast( MgsvEffects.GrenadeBlast, at, Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) );
	}

	/// <summary>Raised to the eye: a little closer; through a scope, its zoom.</summary>
	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( raise <= 0f ) return;
		float zoom = ScopeZoom > 1f ? ScopeZoom : 1.25f;
		float t = raise * raise * ( 3f - 2f * raise );
		view.FieldOfView = MathX.Lerp( view.FieldOfView, view.FieldOfView / zoom, t );
	}
}
