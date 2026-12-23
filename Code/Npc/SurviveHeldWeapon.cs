using FoxEngine.Effects;
using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// What Survive's player weapons share (stage S5): the weapon's own model in the hand and, in first person, held by the
/// survivor's arms playing the game's clips for its kind (<see cref="Resource.SurviveArmsLoader"/>; survive_arms picks
/// whose, or none), the weapon on the hand by the game's connection points; without arms, the weapon alone in front of
/// the camera, placed by each kind (<see cref="RestPose"/>) and moved by it (<see cref="Motion"/>: a swing, a draw, a
/// recoil). Either way on top of a light sway;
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

	/// <summary>The survivor's arms for the weapon's kind in first person (<see cref="Resource.SurviveArmsLoader"/>), male and female; none: the weapon alone.</summary>
	[Property, Group( "Survive" )] public string ArmsPath { get; set; }
	[Property, Group( "Survive" )] public string ArmsPathFemale { get; set; }

	[ConVar( "survive_arms", Help = "Whose arms hold the MGS Survive player weapons in first person: male, female or none (the weapon alone)" )]
	public static string ArmsChoice { get; set; } = "male";

	/// <summary>The arms model survive_arms picks for this weapon (null: none).</summary>
	protected string ChosenArmsPath => ( ArmsChoice ?? "" ).Trim().ToLowerInvariant() switch
	{
		"" or "none" or "off" or "0" => null,
		"female" or "f" or "woman" => NullIfEmpty( ArmsPathFemale ),
		_ => NullIfEmpty( ArmsPath ),
	};

	static string NullIfEmpty( string s ) => string.IsNullOrEmpty( s ) ? null : s;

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
		armsDraw = true;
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
		// survive_arms changed: the view model again, with the arms now chosen
		if ( ViewModel.IsValid() && !IsProxy && armsPathUsed != ChosenArmsPath )
		{
			DestroyViewModel();
			CreateViewModel();
		}
		if ( viewRig.IsValid() && viewArms.IsValid() )
		{
			// The arms play the kind's clips; the whole view moves with the sway and the kind's own shift (a gun raised)
			var sway = Sway();
			var shift = ArmsShift();
			viewRig.LocalPosition = shift.Position + sway.Position;
			viewRig.LocalRotation = sway.Rotation * shift.Rotation;
			viewRig.Enabled = ViewVisible;
			if ( armsDraw && IsHeld )
			{
				armsDraw = false;
				PlayArms( SurviveArms.Names.Draw );
			}
			UpdateArms();
		}
		else if ( viewWeapon.IsValid() )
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

	// The view model: the survivor's arms holding the weapon, or the weapon alone, in front of the camera

	protected GameObject viewWeapon;

	/// <summary>The arms in view (null without them) and what they hold the weapon by; the weapon rides their hand.</summary>
	protected GameObject viewRig;
	protected SkinnedModelRenderer viewArms;
	private protected Resource.SurviveArmsLoader.Info armsInfo;
	global::Transform weaponInHand;
	bool weaponOnLeft, armsDraw;
	string armsPathUsed;

	/// <summary>Whether the arms hold the weapon in view (else it shows alone).</summary>
	protected bool HasArms => viewArms.IsValid();

	protected Model WeaponModel3D => !string.IsNullOrEmpty( ModelPath ) && Model.Load( ModelPath ) is { IsError: false } model ? model : null;

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController || WeaponModel3D is not { } model ) return;
		var go = new GameObject( GameObject, false, "Survive view model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		armsPathUsed = ChosenArmsPath;
		bool withArms = CreateArms( go, model );
		viewWeapon = new GameObject( withArms ? viewRig : go, true, "weapon" );
		if ( !withArms || !CreateHeldRenderer( viewWeapon ) )
		{
			var renderer = viewWeapon.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		if ( withArms ) viewWeapon.LocalTransform = weaponInHand;
		OnViewModelCreated( viewWeapon );
		go.Enabled = true;
		ViewModel = go;
	}

	/// <summary>
	/// The chosen arms under the view model, when their model builds and the weapon can ride their hand; false (none
	/// made) otherwise, and the weapon shows alone.
	/// </summary>
	bool CreateArms( GameObject parent, Model model )
	{
		viewRig = null;
		viewArms = null;
		armsInfo = null;
		if ( armsPathUsed is not { } path ) return false;
		Resource.SurviveArmsLoader.SwingMotion();
		if ( Model.Load( path ) is not { IsError: false, AnimationCount: > 0 } armsModel ) return false;
		if ( Resource.SurviveArmsLoader.InfoOf( path ) is not { } info || !PlaceInHand( info, model, out weaponInHand, out weaponOnLeft ) ) return false;
		armsInfo = info;
		viewRig = new GameObject( parent, true, "arms" );
		viewArms = viewRig.AddComponent<SkinnedModelRenderer>();
		viewArms.Model = armsModel;
		viewArms.UseAnimGraph = false;
		viewArms.RenderType = ModelRenderer.ShadowRenderType.Off;
		viewArms.Sequence.Name = SurviveArms.Names.Idle;
		viewArms.Sequence.Looping = true;
		viewArms.Sequence.Blending = true;
		return true;
	}

	/// <summary>
	/// Where the weapon sits on the hand bone (its space), and whether that's the left: by default the right, the body's
	/// CNP_RIGHT_HAND less the weapon's own right_hand point (the game's rule; <see cref="SurviveArms.WeaponOnHand"/>),
	/// the body's point turned about the weapon's line for a melee class (<see cref="SurviveFirstPerson.RightGrip"/>).
	/// </summary>
	private protected virtual bool PlaceInHand( Resource.SurviveArmsLoader.Info info, Model model, out global::Transform inHand, out bool left )
	{
		left = false;
		var point = Resource.WeaponLoader.InfoOf( model )?.Points.TryGetValue( "right_hand", out var p ) == true ? p : new global::Transform( GripPoint );
		inHand = info.RightPoint.ToWorld( Inverse( point ) );
		return true;
	}

	/// <summary>A renderer of the kind's own for the weapon held by the arms (a bow's string); false: the plain model.</summary>
	protected virtual bool CreateHeldRenderer( GameObject weapon ) => false;

	/// <summary>The kind's shift of the whole view with arms (a gun raised to the eye), on top of the sway.</summary>
	protected virtual global::Transform ArmsShift() => global::Transform.Zero;

	/// <summary>Picks the arms' clip for what the weapon is doing; by default back to the idle once a clip ends.</summary>
	protected virtual void UpdateArms()
	{
		if ( ArmsClip != SurviveArms.Names.Idle && ArmsClipDone ) PlayArms( SurviveArms.Names.Idle, looping: true );
	}

	/// <summary>The arms' clip now playing (null without arms).</summary>
	protected string ArmsClip => viewArms.IsValid() ? viewArms.Sequence.Name : null;

	/// <summary>Whether the arms' clip now playing has run to its end (a looping one never does).</summary>
	protected bool ArmsClipDone => viewArms.IsValid() && !viewArms.Sequence.Looping && viewArms.Sequence.IsFinished;

	/// <summary>Whether the arms have a clip of this name.</summary>
	protected bool HasArmsClip( string clip ) => armsInfo is not null && clip is not null && armsInfo.Lengths.ContainsKey( clip );

	/// <summary>A clip's length at its own speed, seconds (0 when the arms have none such).</summary>
	protected float ArmsLength( string clip ) => armsInfo is not null && clip is not null && armsInfo.Lengths.TryGetValue( clip, out var seconds ) ? seconds : 0f;

	/// <summary>
	/// Plays one of the arms' clips from its start at <paramref name="rate"/> (no such clip: nothing changes).
	/// <paramref name="blend"/>: faded in from the clip before; not for a fast blow that starts where the arms already
	/// are, which a fade would hold back.
	/// </summary>
	protected bool PlayArms( string clip, float rate = 1f, bool looping = false, bool blend = true )
	{
		if ( !viewArms.IsValid() || !HasArmsClip( clip ) ) return false;
		viewArms.Sequence.Blending = blend;
		viewArms.Sequence.Name = clip;
		viewArms.Sequence.Looping = looping;
		viewArms.Sequence.Time = 0f;
		viewArms.PlaybackRate = float.IsFinite( rate ) ? Math.Clamp( rate, 0.05f, 20f ) : 1f;
		return true;
	}

	/// <summary>The weapon stays on the hand as the arms move.</summary>
	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( !viewArms.IsValid() || !viewWeapon.IsValid() || !TryGetArmsBone( weaponOnLeft ? PlayerArms.LeftHand : PlayerArms.RightHand, out var hand ) ) return;
		viewWeapon.LocalTransform = hand.ToWorld( weaponInHand );
		OnWeaponPlaced();
	}

	/// <summary>After the weapon is put on the hand this frame (a bow's string drawn by the other hand).</summary>
	protected virtual void OnWeaponPlaced() { }

	/// <summary>
	/// A bone of the arms in their model's own space this frame: its pose relative to its parent composed up the chain
	/// (not its world transform, which is a frame behind the view's placement).
	/// </summary>
	protected bool TryGetArmsBone( string name, out global::Transform place ) => TryGetModelSpace( viewArms, name, out place );

	/// <summary>A bone of a skinned renderer in its model's space this frame, from its local poses up the chain.</summary>
	protected static bool TryGetModelSpace( SkinnedModelRenderer renderer, string name, out global::Transform place )
	{
		place = global::Transform.Zero;
		var bone = renderer.IsValid() ? renderer.Model?.Bones?.GetBone( name ) : null;
		if ( bone is null ) return false;
		bool first = true;
		for ( ; bone is not null; bone = bone.Parent )
		{
			if ( !renderer.TryGetBoneTransformLocal( bone.Name, out var local ) ) return false;
			place = first ? local : local.ToWorld( place );
			first = false;
		}
		return true;
	}

	/// <summary>A transform's inverse (unscaled).</summary>
	protected static global::Transform Inverse( global::Transform t )
	{
		var turn = t.Rotation.Inverse;
		return new global::Transform( turn * -t.Position, turn );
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
