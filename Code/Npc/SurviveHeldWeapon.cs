using FoxEngine.Effects;
using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// What Survive's player weapons share (stage S5): the weapon's own model in the hand and, in first person, in front of
/// the camera on its own (no arms: Survive's player clips aren't baked onto arms yet), placed by each kind
/// (<see cref="RestPose"/>) and moved by it (<see cref="Motion"/>: a swing, a draw, a recoil) on top of a light sway;
/// its game row (<see cref="Data"/>, by <see cref="WeaponId"/>); its sounds from Survive's banks
/// (<see cref="SurviveWeaponSounds"/>) and its effects from Survive's (<see cref="SurviveEffects"/>); and the
/// conversion of the game's damage to the sandbox's (<see cref="SandboxDamage"/>).
/// </summary>
public abstract class SurviveHeldWeapon : BaseCombatWeapon
{
	/// <summary>The weapon's model (a mount:// model built from its .parts).</summary>
	[Property, Group( "Survive" )] public string ModelPath { get; set; }

	/// <summary>Its row in the game's equipment table (EQP_WP_Machete_A): its numbers, from <see cref="SurviveWeapons"/>.</summary>
	[Property, Group( "Survive" )] public string WeaponId { get; set; }

	/// <summary>Points on the model (engine units, its own space): where the hand holds it, its business end, where its effects play.</summary>
	[Property, Group( "Survive" )] public Vector3 GripPoint { get; set; }
	[Property, Group( "Survive" )] public Vector3 TipPoint { get; set; }
	[Property, Group( "Survive" )] public Vector3 EffectPoint { get; set; }

	/// <summary>The effect that stays on while it's held (the Flame Blade's flame), and where on the model.</summary>
	[Property, Group( "Survive" )] public string HeldEffect { get; set; }
	[Property, Group( "Survive" )] public Vector3 HeldEffectPoint { get; set; }

	/// <summary>The model as it lies in the world, shown only while nobody holds it.</summary>
	[Property, Group( "Survive" )] public GameObject Dropped { get; set; }

	[ConVar( "survive_weapon_sway", Help = "How much the MGS Survive player weapons sway in first person (0 off, 1 normal)" )]
	public static float SwayScale { get; set; } = 1f;

	SurviveWeapon data;

	/// <summary>The weapon's row (null for an id the table doesn't have).</summary>
	public SurviveWeapon Data => data ??= SurviveWeapons.Find( WeaponId );

	/// <summary>
	/// The game's damage as the sandbox deals it: over survive_damage_taken (<see cref="WandererSettings.DamageTaken"/>),
	/// which the Survive creatures multiply it back by, so they lose the game's life points (before weak points and
	/// defence); worked out at each blow, so changing the setting takes at once.
	/// </summary>
	public static float SandboxDamage( float gameDamage ) => gameDamage / MathF.Max( WandererSettings.DamageTaken, 0.01f );

	/// <summary>Sounds and effects of this weapon to load ahead (its subclass adds to them).</summary>
	protected virtual IEnumerable<uint> Sounds => new[] { Data?.SfxHoldStart ?? 0u, Data?.SfxHoldEnd ?? 0u };
	protected virtual IEnumerable<string> EffectNames => new[] { HeldEffect };

	bool soundsReady;
	FoxEffect heldEffect;

	/// <summary>Every machine: taken in hand (made the active weapon): the game's readying sound.</summary>
	protected override void OnEquipped()
	{
		base.OnEquipped();
		ResetAction();
		SurviveWeaponSounds.Play( Data?.SfxHoldStart ?? 0, WorldPosition, 0.6f );
	}

	/// <summary>Every machine: put away (another weapon taken, or dropped): its putting-away sound; a swing, charge or draw under way is dropped.</summary>
	protected override void OnHolstered()
	{
		base.OnHolstered();
		ResetAction();
		SurviveWeaponSounds.Play( Data?.SfxHoldEnd ?? 0, WorldPosition, 0.6f );
	}

	/// <summary>
	/// Owner: plays one of the weapon's sounds from it here and on every other machine (what only the owner's input
	/// decides, so no other machine would play it: a charge, a bow drawn). One unreliable message.
	/// </summary>
	[Rpc.Broadcast( NetFlags.Unreliable | NetFlags.OwnerOnly )]
	protected void PlayForAll( uint id, float volume )
	{
		if ( id == 0 || !float.IsFinite( volume ) ) return;
		SurviveWeaponSounds.Play( id, WorldPosition, Math.Clamp( volume, 0f, 1f ) );
	}

	/// <summary>
	/// Forgets the kind's action under way (a swing, a charge, a draw, a raise), so one cut short by putting the weapon
	/// away doesn't finish the moment it's taken out again.
	/// </summary>
	protected virtual void ResetAction() { }

	/// <summary>
	/// The aim from the holder's own eye: the aim ray in first person; in third person (where the engine's aim ray
	/// starts at the camera, behind the player) from the eye toward what the middle of the screen is on. What a melee
	/// blow reaches from and a bow or launcher looses from.
	/// </summary>
	protected Ray EyeAimRay
	{
		get
		{
			var ray = AimRay;
			if ( Holder is not PlayerController { ThirdPerson: true } pc ) return ray;
			var eye = pc.EyeTransform.Position;
			var tr = Scene.Trace.Ray( ray, 200f * SoldierSettings.Metre )
				.IgnoreGameObjectHierarchy( pc.GameObject.Root )
				.WithoutTags( "trigger", "playerclip" )
				.Run();
			var direction = ( tr.EndPosition - eye ).Normal;
			if ( direction.IsNearZeroLength || Vector3.Dot( direction, ray.Forward ) < 0.3f ) direction = ray.Forward;
			return new Ray( eye, direction );
		}
	}

	protected override void OnAwake()
	{
		base.OnAwake();
		if ( Application.IsDedicatedServer ) return;
		if ( SurviveEffects.Mount is { } mount && FoxEffectSettings.Enabled )
			FoxEffectLibrary.Preload( mount, EffectNames.Where( n => !string.IsNullOrEmpty( n ) ).Distinct() );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Dropped.IsValid() && Dropped.Enabled == IsHeld ) Dropped.Enabled = !IsHeld;
		// The banks load in the background: its sounds are readied once they're there
		if ( !soundsReady && !Application.IsDedicatedServer ) soundsReady = SurviveWeaponSounds.Prepare( Sounds );
		UpdateHeldEffect();
		if ( viewWeapon.IsValid() )
		{
			var sway = Sway();
			var motion = Motion();
			var rest = RestPose;
			// The motion moves the weapon about its grip, in view space
			var placed = new global::Transform( rest.Position + motion.Position + sway.Position, sway.Rotation * motion.Rotation * rest.Rotation );
			viewWeapon.LocalPosition = placed.Position - placed.Rotation * GripPoint;
			viewWeapon.LocalRotation = placed.Rotation;
			viewWeapon.Enabled = ViewVisible;
		}
	}

	/// <summary>Where the weapon's grip sits in view (forward, right, up from the eye; engine units) and how it's turned.</summary>
	protected abstract global::Transform RestPose { get; }

	/// <summary>The kind's own motion now, on top of <see cref="RestPose"/> (a swing, a draw, a recoil).</summary>
	protected virtual global::Transform Motion() => global::Transform.Zero;

	/// <summary>Whether the weapon shows in view now (a scope's view hides it).</summary>
	protected virtual bool ViewVisible => true;

	/// <summary>The held effect on while it's held, on what's shown.</summary>
	void UpdateHeldEffect()
	{
		if ( string.IsNullOrEmpty( HeldEffect ) || Application.IsDedicatedServer ) return;
		var shown = Shown;
		bool want = IsHeld && shown.IsValid() && shown.Active;
		if ( heldEffect.IsValid() && ( !want || heldEffect.GameObject.Parent != shown ) )
		{
			heldEffect.Stop();
			heldEffect = null;
		}
		if ( want && !heldEffect.IsValid() )
			heldEffect = SurviveEffects.Play( HeldEffect, shown.WorldTransform.PointToWorld( HeldEffectPoint ), shown.WorldRotation, looping: true, parent: shown );
	}

	protected override void OnDisabled()
	{
		if ( heldEffect.IsValid() ) heldEffect.Stop();
		heldEffect = null;
		base.OnDisabled();
	}

	// The view model: the weapon alone, in front of the camera

	protected GameObject viewWeapon;

	protected Model WeaponModel3D => !string.IsNullOrEmpty( ModelPath ) && Model.Load( ModelPath ) is { IsError: false } model ? model : null;

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController || WeaponModel3D is not { } model ) return;
		var go = new GameObject( GameObject, false, "Survive view model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		viewWeapon = new GameObject( go, true, "weapon" );
		var renderer = viewWeapon.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		OnViewModelCreated( viewWeapon );
		go.Enabled = true;
		ViewModel = go;
	}

	/// <summary>Adds the kind's own pieces to the view model (a bow's nocked arrow).</summary>
	protected virtual void OnViewModelCreated( GameObject weapon ) { }

	/// <summary>On the holder's hand bone, the grip in the hand (the game's weapons lie along +X from their grip).</summary>
	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( HolderRenderer is not { } holder || WeaponModel3D is not { } model ) return;
		var parent = holder.GetBoneObject( HoldBone ) ?? GameObject;
		var go = new GameObject( parent, true, "Survive world model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalTransform = new global::Transform( -GripPoint );
		go.AddComponent<ModelRenderer>().Model = model;
		WorldModel = go;
	}

	/// <summary>Its owner looking through his own eyes (the view weapon is what he sees).</summary>
	protected bool FirstPerson => viewWeapon.IsValid() && viewWeapon.Active && Holder is PlayerController { ThirdPerson: false };

	/// <summary>The weapon as drawn here: in view for its owner in first person, else in the hand.</summary>
	protected GameObject Shown => FirstPerson ? viewWeapon : WorldModel.IsValid() ? WorldModel : viewWeapon.IsValid() ? viewWeapon : null;

	/// <summary>A point of the model as drawn, in the world.</summary>
	protected Vector3 PointOnShown( Vector3 point ) => Shown is { } shown ? shown.WorldTransform.PointToWorld( point ) : WorldPosition;

	/// <summary>The muzzle (a gun's, a bow's arrow rest): <see cref="TipPoint"/> on the weapon as drawn.</summary>
	public override Transform GetMuzzleTransform()
	{
		if ( Shown is not { } shown ) return base.GetMuzzleTransform();
		return new Transform( shown.WorldTransform.PointToWorld( TipPoint ), shown.WorldRotation );
	}

	/// <summary>Plays one of the weapon's effects here at a point of the model as drawn, riding with it.</summary>
	protected FoxEffect PlayOnWeapon( string effect, Vector3 point, Rotation? rotation = null, float seconds = 0f )
	{
		if ( string.IsNullOrEmpty( effect ) || Application.IsDedicatedServer || Shown is not { } shown ) return null;
		var played = SurviveEffects.Play( effect, shown.WorldTransform.PointToWorld( point ), rotation ?? shown.WorldRotation, looping: seconds > 0f, parent: shown );
		if ( played is not null && seconds > 0f ) played.StopAfter( seconds );
		return played;
	}

	// View sway: the walk's bob, a lag behind the look, breathing at rest

	float bobCycle, bobAmount;
	Angles lookLag, lastEyes;
	bool hadEyes;

	/// <summary>The weapon's light motion in view (engine units and degrees, view space); <see cref="SwayDamping"/> calms it.</summary>
	global::Transform Sway()
	{
		if ( Holder is not PlayerController pc || SwayScale <= 0f ) return global::Transform.Zero;
		float dt = MathF.Min( Time.Delta, 0.1f );
		float scale = SwayScale * SwayDamping;
		float speed = MathF.Min( pc.Velocity.WithZ( 0f ).Length / 250f, 1.6f );
		bobAmount = MathX.Approach( bobAmount, pc.IsAirborne ? 0f : speed, dt * 4f );
		bobCycle += dt * ( 4.5f + 5f * bobAmount ) * ( bobAmount > 0.02f ? 1f : 0f );
		float side = MathF.Sin( bobCycle ) * 0.55f * bobAmount;
		float up = -MathF.Abs( MathF.Cos( bobCycle ) ) * 0.45f * bobAmount;
		float breath = 1f - MathF.Min( bobAmount, 1f ) * 0.7f;
		up += MathF.Sin( Time.Now * 1.3f ) * 0.12f * breath;
		side += MathF.Sin( Time.Now * 0.7f ) * 0.08f * breath;
		var eyes = pc.EyeAngles;
		if ( hadEyes )
		{
			lookLag.yaw = Math.Clamp( lookLag.yaw - MathX.DeltaDegrees( lastEyes.yaw, eyes.yaw ) * 0.35f, -4f, 4f );
			lookLag.pitch = Math.Clamp( lookLag.pitch - MathX.DeltaDegrees( lastEyes.pitch, eyes.pitch ) * 0.35f, -4f, 4f );
		}
		lastEyes = eyes;
		hadEyes = true;
		lookLag = Angles.Lerp( lookLag, Angles.Zero, MathF.Min( dt * 8f, 1f ) );
		var position = new Vector3( -bobAmount * 0.3f, side, up );
		var rotation = Rotation.From( lookLag.pitch + up * 2f, lookLag.yaw + side * 2.5f, side * 3f );
		return new global::Transform( position * scale, Rotation.Slerp( Rotation.Identity, rotation, scale ) );
	}

	/// <summary>How much of the sway shows now (1 at rest; a gun raised to the eye all but stops it).</summary>
	protected virtual float SwayDamping => 1f;
}
