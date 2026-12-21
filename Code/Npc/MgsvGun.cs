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

	/// <summary>Snake's arms for its family in first person (<see cref="Resource.PlayerArmsLoader"/>); none: the gun alone.</summary>
	[Property, Group( "MGSV" )] public string ArmsPath { get; set; }

	/// <summary>The gun in first person with its moving parts (<see cref="Resource.GunViewLoader"/>); none: <see cref="ModelPath"/>, still.</summary>
	[Property, Group( "MGSV" )] public string ViewModelPath { get; set; }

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

	/// <summary>Snake's arms in view (null without them), the gun on their right hand, and where it rests in them.</summary>
	GameObject viewRig;
	SkinnedModelRenderer arms;
	global::Transform restingGun, gunInHand;
	bool wasReloading;

	/// <summary>The gun in view when its parts move: it plays the arms' clip of the same name, at their speed.</summary>
	SkinnedModelRenderer gunParts;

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
		// Between reloads: the next one is the longer reload from empty when the magazine is
		if ( !IsReloading && StatReloadTime > 0f ) ReloadTime = Clip1 == 0 ? StatReloadTime * EmptyReloadScale : StatReloadTime;
		if ( IsProxy ) return;
		Aiming = IsHeld && Input.Down( "attack2" ) && !IsReloading;
		raise = MathX.Approach( raise, Aiming ? 1f : 0f, Time.Delta * 6f );
		float t = raise * raise * ( 3f - 2f * raise );
		// Through a scope there is only the scope's view
		bool scoped = ScopeZoom > 1f && raise > 0.95f;
		if ( arms.IsValid() )
		{
			// Raised: the arms move so the gun goes from where it rests to under the eye, its barrel on the crosshair
			var aim = new global::Transform( new Vector3( MathF.Max( restingGun.Position.x, 4f ), 0f, EyeOffset.z ) );
			var turn = aim.Rotation * restingGun.Rotation.Inverse;
			var shift = aim.Position - turn * restingGun.Position;
			var sway = Sway( t );
			viewRig.LocalPosition = Vector3.Lerp( Vector3.Zero, shift, t ) + sway.Position;
			viewRig.LocalRotation = sway.Rotation * Rotation.Slerp( Rotation.Identity, turn, t );
			viewRig.Enabled = !scoped;
			UpdateArms();
		}
		else if ( viewGun.IsValid() )
		{
			var sway = Sway( t );
			viewGun.LocalPosition = Vector3.Lerp( HipOffset, EyeOffset, t ) + sway.Position;
			viewGun.LocalRotation = sway.Rotation;
			viewGun.Enabled = !scoped;
			if ( gunParts.IsValid() && !IsResting( gunParts.Sequence.Name ) && gunParts.Sequence.IsFinished ) PlayParts( RestClip, 1f );
		}
	}

	// View sway: how far into the walk cycle, the look lag, the landing dip and the last eye angles
	float bobCycle, bobAmount;
	Angles lookLag, lastEyes;
	Vector3 landDip, landDipSpeed;
	bool hadEyes, wasAirborne;
	float fallSpeed;

	[ConVar( "mgsv_gun_sway", Help = "How much the MGSV guns sway in first person (0 off, 1 normal)" )]
	public static float SwayScale { get; set; } = 1f;

	/// <summary>
	/// The gun's motion in view on top of the game's clips (engine units and degrees, view space): breathing at rest, a
	/// figure-eight bob walking and running, a lag behind the look, a lift in the air and a dip on landing. Raised to
	/// the eye (<paramref name="raised"/> 1) it all but stops, so the sights hold still.
	/// </summary>
	global::Transform Sway( float raised )
	{
		if ( Holder is not PlayerController pc || SwayScale <= 0f ) return global::Transform.Zero;
		float dt = MathF.Min( Time.Delta, 0.1f );
		float scale = SwayScale * MathX.Lerp( 1f, 0.12f, raised );

		// Walking and running: the bob grows with speed on the ground
		var flat = pc.Velocity.WithZ( 0f );
		float speed = MathF.Min( flat.Length / 250f, 1.6f );
		bobAmount = MathX.Approach( bobAmount, pc.IsAirborne ? 0f : speed, dt * 4f );
		bobCycle += dt * ( 4.5f + 5f * bobAmount ) * ( bobAmount > 0.02f ? 1f : 0f );
		float bobSide = MathF.Sin( bobCycle ) * 0.55f * bobAmount;
		float bobUp = -MathF.Abs( MathF.Cos( bobCycle ) ) * 0.45f * bobAmount;

		// Breathing at rest
		float now = Time.Now;
		float breath = 1f - MathF.Min( bobAmount, 1f ) * 0.7f;
		float breathUp = MathF.Sin( now * 1.3f ) * 0.12f * breath;
		float breathSide = MathF.Sin( now * 0.7f ) * 0.08f * breath;

		// Looking around: the gun trails the turn a little, then catches up
		var eyes = pc.EyeAngles;
		if ( hadEyes )
		{
			float yaw = MathX.DeltaDegrees( lastEyes.yaw, eyes.yaw ), pitch = MathX.DeltaDegrees( lastEyes.pitch, eyes.pitch );
			lookLag.yaw = Math.Clamp( lookLag.yaw - yaw * 0.35f, -4f, 4f );
			lookLag.pitch = Math.Clamp( lookLag.pitch - pitch * 0.35f, -4f, 4f );
		}
		lastEyes = eyes;
		hadEyes = true;
		lookLag = Angles.Lerp( lookLag, Angles.Zero, MathF.Min( dt * 8f, 1f ) );

		// In the air: rises with a jump and sinks falling; landing, a dip that springs back
		bool airborne = pc.IsAirborne;
		float lift = airborne ? Math.Clamp( pc.Velocity.z / 300f, -1f, 1f ) * -0.8f : 0f;
		if ( airborne ) fallSpeed = MathF.Max( -pc.Velocity.z, 0f );
		if ( wasAirborne && !airborne ) landDipSpeed += new Vector3( 0f, 0f, -Math.Clamp( fallSpeed, 150f, 700f ) / 15f );
		wasAirborne = airborne;
		landDipSpeed += -landDip * 120f * dt - landDipSpeed * 12f * dt;
		landDip += landDipSpeed * dt;

		var position = new Vector3( -bobAmount * 0.3f, bobSide + breathSide, bobUp + breathUp + lift ) + landDip;
		var rotation = Rotation.From( lookLag.pitch + bobUp * 2f + lift * 2f, lookLag.yaw + bobSide * 2.5f, bobSide * 3f );
		return new global::Transform( position * scale, Rotation.Slerp( Rotation.Identity, rotation, scale ) );
	}

	// The sounds of the arms' clip now playing (the game's reload sounds), the next one due, and when the clip started
	(float Seconds, uint Event)[] clipSounds = Array.Empty<(float, uint)>();
	int nextSound;
	float clipStarted, clipRate = 1f;

	[ConVar( "mgsv_gun_handling_volume", Help = "Volume of the MGSV guns' reload and handling sounds in first person (0 off)" )]
	public static float HandlingVolume { get; set; } = 0.8f;

	/// <summary>The sounds the arms' clip posts as it gets to them, at the gun.</summary>
	void UpdateClipSounds()
	{
		float at = ( Time.Now - clipStarted ) * clipRate;
		while ( nextSound < clipSounds.Length && clipSounds[nextSound].Seconds <= at )
		{
			var where = viewGun.IsValid() ? viewGun.WorldPosition : WorldPosition;
			SoldierArms.PlayEvent( clipSounds[nextSound++].Event, where, HandlingVolume );
		}
	}

	/// <summary>The arms' clip: the reload as it starts (fitted to its time), back to the aim when a shot or reload ends.</summary>
	void UpdateArms()
	{
		// From an empty magazine, the family's own reload where it has one (the slide let go, the bolt worked), a little longer
		if ( IsReloading && !wasReloading )
		{
			if ( wasEmpty && HasArms( Formats.GunMotion.ReloadEmpty ) ) PlayArms( Formats.GunMotion.ReloadEmpty, ReloadTime );
			else PlayArms( Resource.PlayerArmsLoader.Reload, ReloadTime );
		}
		if ( !IsReloading ) wasEmpty = Clip1 == 0;
		// A reload cut short is silent from there on
		if ( wasReloading && !IsReloading && IsReloadClip( arms.Sequence.Name ) ) clipSounds = Array.Empty<(float, uint)>();
		wasReloading = IsReloading;
		UpdateClipSounds();
		if ( arms.Sequence.Name != Resource.PlayerArmsLoader.Idle && ( arms.Sequence.IsFinished || !IsReloading && IsReloadClip( arms.Sequence.Name ) ) )
		{
			arms.Sequence.Name = Resource.PlayerArmsLoader.Idle;
			arms.Sequence.Looping = true;
			arms.PlaybackRate = 1f;
			PlayParts( RestClip, 1f );
		}
	}

	bool wasEmpty;

	static bool IsReloadClip( string clip ) => clip == Resource.PlayerArmsLoader.Reload || clip == Formats.GunMotion.ReloadEmpty;

	bool HasArms( string clip ) => arms.IsValid() && arms.Model is { } model && Enumerable.Range( 0, model.AnimationCount ).Any( i => model.GetAnimationName( i ) == clip );

	/// <summary>The gun's reload time from its stats (<see cref="BaseCombatWeapon.ReloadTime"/> is this, or longer from empty).</summary>
	[Property] public float StatReloadTime { get; set; }

	/// <summary>
	/// How much longer the reload from an empty magazine takes: as much as the game's clip for it is longer than the
	/// ordinary reload (the slide let go, the bolt worked, not hurried); 1 until the arms are loaded on this machine.
	/// </summary>
	float EmptyReloadScale
	{
		get
		{
			float normal = Resource.PlayerArmsLoader.LengthOf( ArmsPath, Resource.PlayerArmsLoader.Reload );
			float empty = Resource.PlayerArmsLoader.LengthOf( ArmsPath, Formats.GunMotion.ReloadEmpty );
			return normal > 0f && empty > 0f ? Math.Clamp( empty / normal, 1f, 2f ) : 1f;
		}
	}

	/// <summary>Out of rounds in the magazine: the action stays open until the reload.</summary>
	bool Emptied => Clip1 == 0 && !IsReloading;

	/// <summary>The gun's parts at rest: ready to fire, or held open when the last round has gone (where the gun has that pose).</summary>
	string RestClip => Emptied && HasParts( Formats.GunMotion.Empty ) ? Formats.GunMotion.Empty : Resource.PlayerArmsLoader.Idle;

	static bool IsResting( string clip ) => clip == Resource.PlayerArmsLoader.Idle || clip == Formats.GunMotion.Empty;

	bool HasParts( string clip ) => gunParts.IsValid() && gunParts.Model is { } model && Enumerable.Range( 0, model.AnimationCount ).Any( i => model.GetAnimationName( i ) == clip );

	/// <summary>The gun's parts play <paramref name="clip"/> from its start (idle loops), in step with the arms.</summary>
	void PlayParts( string clip, float rate )
	{
		if ( !HasParts( clip ) ) return;
		gunParts.Sequence.Name = clip;
		gunParts.Sequence.Looping = IsResting( clip );
		gunParts.Sequence.Time = 0f;
		gunParts.PlaybackRate = rate;
	}

	/// <summary>The gun's clip for the arms' <paramref name="clip"/>: the shot that empties the magazine leaves the action open.</summary>
	string PartsClip( string clip ) => clip == Resource.PlayerArmsLoader.Fire && Emptied && HasParts( Formats.GunMotion.LastShot ) ? Formats.GunMotion.LastShot : clip;

	/// <summary>Plays one of the arms' clips from its start: a reload over <paramref name="seconds"/>, a shot within them.</summary>
	void PlayArms( string clip, float seconds )
	{
		if ( !arms.IsValid() || arms.Model is not { } model || !Enumerable.Range( 0, model.AnimationCount ).Any( i => model.GetAnimationName( i ) == clip ) ) return;
		arms.Sequence.Name = clip;
		arms.Sequence.Looping = false;
		arms.Sequence.Time = 0f;
		float length = arms.Sequence.Duration;
		// A reload takes the gun's reload time exactly; a shot is hurried only when the next comes sooner
		bool fit = seconds > 0f && length > 0f && ( IsReloadClip( clip ) || length > seconds );
		arms.PlaybackRate = fit ? length / seconds : 1f;
		PlayParts( PartsClip( clip ), arms.PlaybackRate );
		clipSounds = Resource.PlayerArmsLoader.SoundsOf( ArmsPath, clip );
		nextSound = 0;
		clipStarted = Time.Now;
		clipRate = arms.PlaybackRate;
	}

	/// <summary>The gun stays in the right hand as the arms move (the soldiers' grip, centred in Snake's fist).</summary>
	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( !arms.IsValid() || !viewGun.IsValid() || !TryGetHand( out var hand ) ) return;
		viewGun.LocalTransform = hand.ToWorld( gunInHand );
	}

	/// <summary>
	/// The right hand in the arms model's own space, this frame: its pose relative to its parent (what the renderer reads
	/// for a bone) composed up the chain to the root. Not the world transform, which is a frame behind the view's placement.
	/// </summary>
	bool TryGetHand( out global::Transform hand )
	{
		hand = global::Transform.Zero;
		var bone = arms.Model?.Bones?.GetBone( Formats.PlayerArms.RightHand );
		if ( bone is null ) return false;
		bool first = true;
		for ( ; bone is not null; bone = bone.Parent )
		{
			if ( !arms.TryGetBoneTransformLocal( bone.Name, out var local ) ) return false;
			hand = first ? local : local.ToWorld( hand );
			first = false;
		}
		return true;
	}

	Model GunModel => !string.IsNullOrEmpty( ModelPath ) && Model.Load( ModelPath ) is { IsError: false } model ? model : null;

	/// <summary>
	/// In front of the camera: Snake's arms holding the gun, playing the game's clips for its family (his eyes at the
	/// camera); without them, the gun itself at the hip or raised to the eye.
	/// </summary>
	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController || GunModel is not { } model ) return;
		var go = new GameObject( GameObject, false, "MGSV view model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		if ( !string.IsNullOrEmpty( ArmsPath ) && Model.Load( ArmsPath ) is { IsError: false, AnimationCount: > 0 } armsModel
			&& Resource.PlayerArmsLoader.TryGetGun( ArmsPath, out restingGun, out gunInHand ) )
		{
			viewRig = new GameObject( go, true, "arms" );
			arms = viewRig.AddComponent<SkinnedModelRenderer>();
			arms.Model = armsModel;
			arms.UseAnimGraph = false;
			arms.RenderType = ModelRenderer.ShadowRenderType.Off;
			arms.Sequence.Name = Resource.PlayerArmsLoader.Idle;
			arms.Sequence.Looping = true;
			viewGun = new GameObject( viewRig, true, "gun" );
			viewGun.LocalTransform = restingGun;
			SoldierArms.PrepareEvents( Resource.PlayerArmsLoader.SoundsOf( ArmsPath, Resource.PlayerArmsLoader.Reload ).Concat( Resource.PlayerArmsLoader.SoundsOf( ArmsPath, Resource.PlayerArmsLoader.Fire ) ).Select( s => s.Event ) );
		}
		else
		{
			viewGun = new GameObject( go, true, "gun" );
			viewGun.LocalPosition = HipOffset;
		}
		if ( !string.IsNullOrEmpty( ViewModelPath ) && Model.Load( ViewModelPath ) is { IsError: false, AnimationCount: > 0 } moving )
		{
			gunParts = viewGun.AddComponent<SkinnedModelRenderer>();
			gunParts.Model = moving;
			gunParts.UseAnimGraph = false;
			gunParts.RenderType = ModelRenderer.ShadowRenderType.Off;
			gunParts.Sequence.Name = Resource.PlayerArmsLoader.Idle;
			gunParts.Sequence.Looping = true;
		}
		else
		{
			var renderer = viewGun.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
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
		// The flame along the shot: through the owner's own eyes, where he looks (a shot into the sky hits nothing to aim at);
		// else the way the engine says the shot went
		var direction = FirstPerson && Holder is PlayerController pc ? pc.EyeAngles.Forward : GetShotDirection( ref shot );
		if ( direction.IsNearZeroLength ) direction = muzzle.Rotation.Forward;
		if ( Flash is not null ) MgsvEffects.Play( Flash, muzzle.Position, Rotation.LookAt( direction ) );
		if ( arms.IsValid() ) PlayArms( Resource.PlayerArmsLoader.Fire, PrimaryDelay );
		else PlayParts( PartsClip( Resource.PlayerArmsLoader.Fire ), 1f );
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
