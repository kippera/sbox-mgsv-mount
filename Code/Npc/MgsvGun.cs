using FoxEngine.Formats;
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

	/// <summary>
	/// The sight line on the model (the gun's or its sight part's rear_sight and front_sight points; zero when it has
	/// none): raised to the eye, the gun is held so it runs straight out of the eye.
	/// </summary>
	[Property, Group( "MGSV" )] public Vector3 RearSight { get; set; }
	[Property, Group( "MGSV" )] public Vector3 FrontSight { get; set; }

	/// <summary>The game's crosshair (UI_rtcl_aslt ...) and scope reticle (UI_wpscope_st09 ...) layouts (<see cref="MgsvHud"/>).</summary>
	[Property, Group( "MGSV" )] public string Crosshair { get; set; }
	[Property, Group( "MGSV" )] public string ScopeLayout { get; set; }

	/// <summary>A scope's zooms, stepped through with the mouse wheel while looking through it (empty: <see cref="ScopeZoom"/> only).</summary>
	[Property, Group( "MGSV" )] public List<float> ScopeZooms { get; set; } = new();

	/// <summary>The zoom looked through now.</summary>
	float zoomNow;

	/// <summary>A dot or holographic sight: raised, its dot (<see cref="ScopeLayout"/>) is drawn over the gun, with no lens frame.</summary>
	[Property, Group( "MGSV" )] public bool DotSight { get; set; }

	/// <summary>The scope's zoom (0: iron sights).</summary>
	[Property, Group( "MGSV" )] public float ScopeZoom { get; set; }

	/// <summary>Its rounds tire (darts, rubber) rather than wound.</summary>
	[Property, Group( "MGSV" )] public bool NonLethal { get; set; }

	/// <summary>A launcher: each round is a shell bursting where it lands, this far (engine units) for this damage.</summary>
	[Property, Group( "MGSV" )] public bool Shell { get; set; }
	[Property, Group( "MGSV" )] public float BlastRadius { get; set; }
	[Property, Group( "MGSV" )] public float BlastDamage { get; set; }

	/// <summary>
	/// The game's damage a round (a pellet) and the scale that turns it into the sandbox's when fired
	/// (<see cref="GameDamage"/>): sets the bullets' and a shell's blast damage, so a changed damage convar applies.
	/// </summary>
	[Property, Group( "MGSV" )] public float GameDamagePerRound { get; set; }
	[Property, Group( "MGSV" )] public GameDamageScale DamageScale { get; set; }

	void ApplyDamageScale()
	{
		if ( DamageScale == GameDamageScale.None ) return;
		float damage = MathF.Max( GameDamage.Sandbox( GameDamagePerRound, DamageScale ), 0.1f );
		var ballistics = Ballistics;
		ballistics.Damage = damage;
		Ballistics = ballistics;
		if ( Shell && BlastDamage > 0f ) BlastDamage = damage;
	}

	/// <summary>
	/// A launcher's round (<see cref="MgsvProjectile"/>): its model, launch speed and fall (engine units a second, and a
	/// second squared, from its bullet row), the farthest it flies before bursting on its own (0: until it lands), its
	/// blast and trail effects.
	/// </summary>
	[Property, Group( "MGSV Round" )] public string RoundModel { get; set; }
	[Property, Group( "MGSV Round" )] public float RoundSpeed { get; set; }
	[Property, Group( "MGSV Round" )] public float RoundGravity { get; set; }
	[Property, Group( "MGSV Round" )] public float RoundMaxDistance { get; set; }
	[Property, Group( "MGSV Round" )] public string RoundBlast { get; set; }
	[Property, Group( "MGSV Round" )] public string RoundTrail { get; set; }

	/// <summary>What the round does where it lands (a blast, or smoke, stun, sleep gas, a Fulton).</summary>
	[Property, Group( "MGSV Round" )] public RoundKind RoundKind { get; set; }

	/// <summary>A guided missile launcher: aimed at something for <see cref="LockSeconds"/> it locks on, and its missile steers for it.</summary>
	[Property, Group( "MGSV Round" )] public bool Guided { get; set; }
	[Property, Group( "MGSV Round" )] public float RoundCruiseSpeed { get; set; }

	/// <summary>Rounds a pull fires, each at the next lock (the Honey Bee's salvo); and as many locks at once.</summary>
	[Property, Group( "MGSV Round" )] public int Salvo { get; set; } = 1;

	/// <summary>The launcher's back blast (.vfx) and where it leaves the model.</summary>
	[Property, Group( "MGSV Round" )] public string BackFire { get; set; }
	[Property, Group( "MGSV Round" )] public Vector3 BackFirePoint { get; set; }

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
			if ( Shell ) MgsvEffects.Preload( new[] { RoundBlast ?? MgsvEffects.GrenadeBlast, RoundTrail, BackFire }.Where( n => n is not null ) );
			if ( Shell && RoundBlast is not null ) MgsvEffects.AllowBroadcast( new[] { RoundBlast } );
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
		UpdateLocks();
		raise = MathX.Approach( raise, Aiming ? 1f : 0f, Time.Delta * 6f );
		float t = raise * raise * ( 3f - 2f * raise );
		// Through a scope there is only the scope's view
		bool scoped = ScopeZoom > 1f && raise > 0.95f;
		if ( scoped && ScopeZooms.Count > 1 && !Input.MouseWheel.IsNearZeroLength && IsProxy == false )
		{
			// The wheel steps the scope's zoom (and doesn't change weapon)
			int at = Math.Max( 0, ScopeZooms.IndexOf( zoomNow >= 1f ? zoomNow : ScopeZoom ) );
			at = Math.Clamp( at + ( Input.MouseWheel.y > 0 ? 1 : -1 ), 0, ScopeZooms.Count - 1 );
			zoomNow = ScopeZooms[at];
			Input.MouseWheel = default;
			Input.ReleaseAction( "SlotNext" );
			Input.ReleaseAction( "SlotPrev" );
		}
		if ( arms.IsValid() )
		{
			// Raised: the arms move so the gun goes from where it rests to under the eye, its barrel on the crosshair
			var aim = SightAim ?? new global::Transform( new Vector3( MathF.Max( restingGun.Position.x, 4f ), 0f, EyeOffset.z ) );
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
			var aim = SightAim ?? new global::Transform( EyeOffset );
			viewGun.LocalPosition = Vector3.Lerp( HipOffset, aim.Position, t ) + sway.Position;
			viewGun.LocalRotation = sway.Rotation * Rotation.Slerp( Rotation.Identity, aim.Rotation, t );
			viewGun.Enabled = !scoped;
			if ( gunParts.IsValid() && !IsResting( gunParts.Sequence.Name ) && gunParts.Sequence.IsFinished ) PlayParts( RestClip, 1f );
		}
	}

	/// <summary>How far ahead of the eye the rear sight sits raised (engine units): a handgun at arm's length, a long gun on the cheek.</summary>
	const float HandgunSightDistance = 13f, RifleSightDistance = 5.5f;

	/// <summary>
	/// Where the gun goes raised to the eye (view space) so its sights line up on the crosshair: the rear sight just
	/// ahead of the eye, the front sight straight beyond it. Null when the model has no sights.
	/// </summary>
	global::Transform? SightAim
	{
		get
		{
			var line = FrontSight - RearSight;
			if ( line.x < 0.5f ) return null;
			var turn = Rotation.LookAt( line.Normal ).Inverse;
			float distance = HoldType == "pistol" ? HandgunSightDistance : RifleSightDistance;
			return new global::Transform( new Vector3( distance, 0f, 0f ) - turn * RearSight, turn );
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
		if ( wasReloading && !IsReloading && IsReloadClip( armsClip ) ) clipSounds = Array.Empty<(float, uint)>();
		wasReloading = IsReloading;
		UpdateClipSounds();
		// Hidden behind a scope the arms have no model to play on (asking if a clip has finished throws): nothing to end
		if ( !arms.Active ) return;
		if ( armsClip != Resource.PlayerArmsLoader.Idle && ( arms.Sequence.IsFinished || !IsReloading && IsReloadClip( armsClip ) ) )
		{
			armsClip = Resource.PlayerArmsLoader.Idle;
			arms.Sequence.Name = Resource.PlayerArmsLoader.Idle;
			arms.Sequence.Looping = true;
			arms.PlaybackRate = 1f;
			PlayParts( RestClip, 1f );
		}
	}

	bool wasEmpty;

	/// <summary>The clip the arms were last told to play (kept here: the renderer's own sequence is gone while it's hidden).</summary>
	string armsClip = Resource.PlayerArmsLoader.Idle;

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
		if ( !arms.Active )
		{
			// Through a scope (the arms and gun hidden): only the clip's handling sounds, at its own pace (a bolt worked)
			clipSounds = Resource.PlayerArmsLoader.SoundsOf( ArmsPath, clip );
			nextSound = 0;
			clipStarted = Time.Now;
			clipRate = 1f;
			return;
		}
		armsClip = clip;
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
		// A bolt worked by the right hand: the gun stays with the left (the clip's own move off the hand, frame by frame,
		// between frames as the arms play it). Only while the arms show: hidden, they have no clip to ask
		if ( arms.Active && armsClip != Resource.PlayerArmsLoader.Idle
			&& Resource.PlayerArmsLoader.GunMovesOf( ArmsPath, armsClip ) is { Length: > 0 } moves )
		{
			float at = Math.Clamp( arms.Sequence.TimeNormalized, 0f, 1f ) * ( moves.Length - 1 );
			int i = Math.Min( (int)at, Math.Max( moves.Length - 2, 0 ) );
			var a = moves[i];
			var b = moves[Math.Min( i + 1, moves.Length - 1 )];
			float k = Math.Clamp( at - i, 0f, 1f );
			var move = new global::Transform( Vector3.Lerp( a.Position, b.Position, k ), Rotation.Slerp( a.Rotation, b.Rotation, k ) );
			viewGun.LocalTransform = viewGun.LocalTransform.ToWorld( move );
		}
		UpdateBelt();
	}

	// A machine gun's belt in first person: its rounds (GunRig's belt0 ... belt11, the box's end first) go as the box
	// empties, the last into the feed tray last, and the length hanging between box and gun swings with the view

	Model beltOf;
	List<BoneCollection.Bone> belt;
	Vector2 beltSwing, beltSwingSpeed;
	Angles beltEyes;

	void UpdateBelt()
	{
		if ( !gunParts.IsValid() || gunParts.Model is not { } model ) return;
		if ( beltOf != model )
		{
			beltOf = model;
			belt = new();
			for ( int i = 0; model.Bones.GetBone( $"{Formats.GunRig.BeltBone}{i}" ) is { } bone; i++ ) belt.Add( bone );
		}
		if ( belt.Count == 0 || belt[0].Parent is not { } parent || !TryGetModelSpace( parent, out var holder ) ) return;

		// The swing: a spring pushed by turning the view, moving and shooting
		float dt = Math.Clamp( Time.Delta, 0f, 0.05f );
		var drive = Vector2.Zero;
		if ( Holder is PlayerController pc )
		{
			var eyes = pc.EyeAngles;
			drive += new Vector2( Angles.NormalizeAngle( eyes.yaw - beltEyes.yaw ), Angles.NormalizeAngle( eyes.pitch - beltEyes.pitch ) ) * 6f / MathF.Max( dt, 1e-3f ) * 0.02f;
			beltEyes = eyes;
			drive += new Vector2( 0f, pc.Velocity.z * 0.01f );
		}
		if ( TimeSinceShoot < 0.05f ) drive += new Vector2( Game.Random.Float( -1f, 1f ), 1f ) * 60f;
		beltSwingSpeed += ( drive * 10f - beltSwing * 160f - beltSwingSpeed * 7f ) * dt;
		beltSwing += beltSwingSpeed * dt;
		beltSwing = beltSwing.Clamp( -1.2f, 1.2f );

		// Rounds left in the box: all while a fresh box goes in
		int shown = IsReloading ? belt.Count : Math.Clamp( Clip1, 0, belt.Count );
		for ( int i = 0; i < belt.Count; i++ )
		{
			var rest = belt[i].LocalTransform;
			// Held at both ends (in the box, in the feed tray): the middle swings most
			float free = MathF.Sin( MathF.PI * i / MathF.Max( belt.Count - 1, 1 ) );
			var place = rest.WithPosition( rest.Position + new Vector3( 0f, beltSwing.x, -beltSwing.y ) * free );
			if ( i < belt.Count - shown ) place = place.WithScale( 0.001f );
			gunParts.SetBoneTransform( belt[i], holder.ToWorld( place ) );
		}
	}

	/// <summary>A bone of the gun's parts in the model's space this frame: its animated place relative to its parent, composed up to the root.</summary>
	bool TryGetModelSpace( BoneCollection.Bone bone, out global::Transform place )
	{
		place = global::Transform.Zero;
		bool first = true;
		for ( ; bone is not null; bone = bone.Parent )
		{
			if ( !gunParts.TryGetBoneTransformLocal( bone.Name, out var local ) ) return false;
			place = first ? local : local.ToWorld( place );
			first = false;
		}
		return true;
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
		if ( shot.NoEvents ) return;
		if ( ( Owner?.GameObject ?? Attacker ) is { } shooter && shooter.IsValid() )
			FoxPerception.Gunshot( Scene, shooter.WorldPosition, shooter, SoldierArms.IsSuppressed( SoundRoot ) );
		if ( Application.IsDedicatedServer ) return;
		var muzzle = GetMuzzleTransform();
		// The flame along the shot: through the owner's own eyes, where he looks (a shot into the sky hits nothing to aim at);
		// else the way the engine says the shot went
		var direction = FirstPerson && Holder is PlayerController pc ? pc.EyeAngles.Forward : GetShotDirection( ref shot );
		if ( direction.IsNearZeroLength ) direction = muzzle.Rotation.Forward;
		if ( Flash is not null ) MgsvEffects.Play( Flash, muzzle.Position, Rotation.LookAt( direction ) );
		// A launcher's back blast, out of the back of the tube
		if ( BackFire is not null && ( FirstPerson ? viewGun : WorldModel ) is { } shown && shown.IsValid() )
			MgsvEffects.Play( BackFire, shown.WorldTransform.PointToWorld( BackFirePoint ), Rotation.LookAt( -direction ) );
		if ( arms.IsValid() ) PlayArms( Resource.PlayerArmsLoader.Fire, PrimaryDelay );
		else PlayParts( PartsClip( Resource.PlayerArmsLoader.Fire ), 1f );
		SoldierArms.PlayShot( SoundRoot, muzzle.Position, player: true, volume: Volume );
	}

	/// <summary>
	/// Bullets as the engine fires them; a launcher's round flies from the muzzle toward what the eye is on
	/// (<see cref="MgsvProjectile"/>), a guided one at what it's locked on to, a salvo one round a lock.
	/// </summary>
	public override void PrimaryAttack()
	{
		ApplyDamageScale();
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
		// From the muzzle, unless that's behind a wall the eye is past; toward the point under the crosshair
		var origin = ray.Position + ray.Forward * 24f;
		var direction = ( tr.EndPosition - origin ).Normal;
		if ( direction.IsNearZeroLength || Vector3.Dot( direction, ray.Forward ) < 0.5f ) direction = ray.Forward;
		var targets = locks.Where( t => t.IsValid() ).ToList();
		Launch( origin, direction, targets.ElementAtOrDefault( 0 ), targets.ElementAtOrDefault( 1 ), targets.ElementAtOrDefault( 2 ), targets.ElementAtOrDefault( 3 ) );
		locks.Clear();
		lockProgress = 0f;
	}

	/// <summary>Host: the round(s) leave; a salvo fans out a little, each after the next lock (or all at the one).</summary>
	[Rpc.Host]
	void Launch( Vector3 origin, Vector3 direction, GameObject first, GameObject second, GameObject third, GameObject fourth )
	{
		// The shot must leave from near its holder
		if ( Owner is { } holder && holder.GameObject.IsValid() && holder.GameObject.WorldPosition.Distance( origin ) > 200f ) return;
		var targets = new[] { first, second, third, fourth }.Where( t => t.IsValid() ).ToList();
		int count = Math.Clamp( Salvo, 1, 8 );
		var basis = Rotation.LookAt( direction );
		for ( int i = 0; i < count; i++ )
		{
			var target = Guided && targets.Count > 0 ? targets[i % targets.Count] : null;
			// The salvo spreads round the aim (a ring of a few degrees), each from its own place in the pod
			var spread = count > 1 ? Rotation.From( -3f + 2f * ( i / 2 ), ( i % 2 == 0 ? -1f : 1f ) * 3f, 0f ) : Rotation.Identity;
			var offset = count > 1 ? basis * new Vector3( 0f, ( i % 2 == 0 ? -1f : 1f ) * 3f, ( i / 2 ) * 3f ) : Vector3.Zero;
			MgsvProjectile.Launch( this, origin + offset, ( basis * spread ).Forward, target );
		}
	}

	/// <summary>Who its rounds are fired by (the blast's attacker).</summary>
	internal GameObject Shooter => Attacker;

	// Lock-on (a guided launcher, on its holder's machine): what's locked, what the aim is on and for how long

	readonly List<GameObject> locks = new();
	GameObject lockCandidate;
	float lockProgress;

	/// <summary>Seconds on a target to lock it; how far off the aim (degrees) a target can be.</summary>
	const float LockSeconds = 1f, LockCone = 4f;

	/// <summary>The targets locked on to (for the HUD), and the one being locked and how far (0-1).</summary>
	public IReadOnlyList<GameObject> Locks => locks;
	public GameObject Locking => lockCandidate;
	public float LockProgress => lockProgress;

	/// <summary>Raised to the eye: the aim held on a target locks it, up to <see cref="Salvo"/> of them; lowered, the locks go.</summary>
	void UpdateLocks()
	{
		locks.RemoveAll( t => !t.IsValid() || IsDead( t ) );
		if ( !Guided || !Aiming )
		{
			locks.Clear();
			lockCandidate = null;
			lockProgress = 0f;
			return;
		}
		var candidate = FindLockTarget();
		if ( candidate != lockCandidate ) lockProgress = 0f;
		lockCandidate = candidate;
		if ( candidate is null || locks.Contains( candidate ) && locks.Count >= Math.Max( Salvo, 1 ) ) return;
		lockProgress += Time.Delta / LockSeconds;
		if ( lockProgress < 1f ) return;
		lockProgress = 0f;
		locks.Add( candidate );
		while ( locks.Count > Math.Max( Salvo, 1 ) ) locks.RemoveAt( 0 );
		SoldierArms.PlayEvent( LockSound, WorldPosition, HandlingVolume );
	}

	/// <summary>The lock-on tone (the HUD's lock sound in the game's banks; nothing when it isn't there).</summary>
	static readonly uint LockSound = 0;

	static bool IsDead( GameObject target ) => target.Components.Get<Sandbox.Npcs.BaseNpc>() is { } npc && npc.Health <= 0;

	/// <summary>
	/// What the aim is on, within <see cref="LockCone"/> and the launcher's range and in sight: a soldier or other NPC
	/// (the UAV), another player, or anything heavy that moves (a vehicle's body).
	/// </summary>
	GameObject FindLockTarget()
	{
		var ray = AimRay;
		float range = RoundMaxDistance > 0f ? RoundMaxDistance : 250f * SoldierSettings.Metre;
		var self = ( Owner?.GameObject ?? GameObject ).Root;
		GameObject best = null;
		float bestAngle = LockCone;
		var candidates = Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Where( n => n.Health > 0 ).Select( n => n.GameObject )
			.Concat( Scene.GetAllComponents<PlayerController>().Select( p => p.GameObject ) )
			.Concat( Scene.GetAllComponents<Rigidbody>().Where( b => b.Mass >= 400f ).Select( b => b.GameObject ) )
			.Where( g => g.IsValid() && g.Root != self ).Distinct();
		foreach ( var go in candidates )
		{
			var bounds = go.GetBounds();
			var point = bounds.Size.Length > 1f ? bounds.Center : go.WorldPosition + Vector3.Up * SoldierSettings.Metre;
			var to = point - ray.Position;
			float distance = to.Length;
			if ( distance > range || distance < 1f ) continue;
			float angle = MathF.Acos( Math.Clamp( Vector3.Dot( to / distance, ray.Forward ), -1f, 1f ) ) * 180f / MathF.PI;
			if ( angle >= bestAngle ) continue;
			var sight = Scene.Trace.Ray( ray.Position, point ).IgnoreGameObjectHierarchy( self ).WithoutTags( "trigger", "playerclip", "debris" ).Run();
			if ( sight.Hit && sight.GameObject is { } blocker && blocker.Root != go.Root ) continue;
			best = go;
			bestAngle = angle;
		}
		return best;
	}

	/// <summary>Raised to the eye: a little closer; through a scope, its zoom.</summary>
	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( raise <= 0f ) return;
		float zoom = ScopeZoom > 1f ? ( zoomNow >= 1f ? zoomNow : ScopeZoom ) : 1.25f;
		float t = raise * raise * ( 3f - 2f * raise );
		view.FieldOfView = MathX.Lerp( view.FieldOfView, view.FieldOfView / zoom, t );
	}

	// The HUD: the game's crosshair at the hip (its arms out with the bloom), its scope through a scope, the lock-on markers

	/// <summary>Raised far enough that the scope's view replaces the gun.</summary>
	bool Scoped => ScopeZoom > 1f && raise > 0.95f;

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( Scoped )
		{
			if ( !MgsvHud.DrawScope( painter, ScopeLayout, crosshair ) ) base.DrawHud( painter, crosshair );
			// The zoom, right of the lens as the game shows it
			using var text = painter.Scope();
			float size = crosshair.y * 2f / 36f;
			painter.TextStyle = new TextStyle( "Roboto", size, Color.White ) { Alignment = TextFlag.Right | TextFlag.CenterVertically };
			float zoom = zoomNow >= 1f ? zoomNow : ScopeZoom;
			painter.Text( $"ZOOM\nX{zoom:0.0}", new Rect( crosshair.x + crosshair.y * 1.45f - size * 6f, crosshair.y - size * 1.5f, size * 6f, size * 3f ) );
		}
		else if ( DotSight && ScopeLayout != null && raise > 0.9f ) MgsvHud.DrawScope( painter, ScopeLayout, crosshair, frame: false );
		else base.DrawHud( painter, crosshair );
		DrawLocks( painter, crosshair );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		// Raised, the sights (or the scope) are the crosshair
		if ( raise > 0.3f ) return;
		if ( Crosshair is null || !MgsvHud.DrawCrosshair( painter, Crosshair, center, SpreadPixels( center ), CanPrimaryAttack() || NextPrimaryFire > 0 ? 1f : 0.5f ) )
			base.DrawCrosshair( painter, center );
	}

	/// <summary>The bloom's cone at the screen, pixels from the centre (the camera's field of view is across the width).</summary>
	float SpreadPixels( Vector2 center )
	{
		if ( Scene.Camera is not { } camera ) return 0f;
		float spread = MathF.Max( CurrentSpread.x, CurrentSpread.y ) * MathF.PI / 180f;
		float half = camera.FieldOfView * 0.5f * MathF.PI / 180f;
		return MathF.Tan( spread ) / MathF.Max( MathF.Tan( half ), 0.01f ) * center.x;
	}

	/// <summary>The lock-on markers: on each locked target, and growing in on the one being locked.</summary>
	void DrawLocks( Painter painter, Vector2 center )
	{
		if ( !Guided || Scene.Camera is not { } camera ) return;
		foreach ( var target in locks )
			if ( target.IsValid() && Screen( camera, target, center ) is { } at ) MgsvHud.DrawLockOn( painter, at, center, 1f, 1f );
		if ( lockCandidate.IsValid() && !locks.Contains( lockCandidate ) && lockProgress > 0f && Screen( camera, lockCandidate, center ) is { } aiming )
			MgsvHud.DrawLockOn( painter, aiming, center, MathX.Lerp( 2.5f, 1f, lockProgress ), MathX.Lerp( 0.3f, 0.9f, lockProgress ) );
	}

	/// <summary>Where a target's middle is on the HUD, or null when it's behind.</summary>
	static Vector2? Screen( CameraComponent camera, GameObject target, Vector2 center )
	{
		var bounds = target.GetBounds();
		var point = bounds.Size.Length > 1f ? bounds.Center : target.WorldPosition + Vector3.Up * SoldierSettings.Metre;
		if ( Vector3.Dot( point - camera.WorldPosition, camera.WorldRotation.Forward ) <= 0f ) return null;
		var normal = camera.PointToScreenNormal( point );
		return new Vector2( normal.x * center.x * 2f, normal.y * center.y * 2f );
	}
}
