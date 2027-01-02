using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// One of a Phantom Pain vehicle's guns (stage 6): a tank's main gun or its cupola's 12.7 mm, an APC's autocannon or
/// 105 mm, the ZHUK RS-ZO's rocket pod. Its numbers are the game's:
/// <list type="bullet">
/// <item>The vehicle's TppVehicle2WeaponParameter gives its bones (the turret turns, the barrel elevates), its
/// elevation limits, how fast it turns, and its interval between shots.</item>
/// <item>The bullet row gives its round's speed, fall and kind: a shell flies as a <see cref="MgsvProjectile"/>, a
/// bullet is a trace. The blast row gives the radius.</item>
/// <item>The attack row (DamageParameterTables) gives the damage to people and the damage and impact to vehicles.</item>
/// </list>
/// The driver aims with the view and fires with primary (<see cref="Slot"/> 0) or secondary (slot 1). The gun swings
/// round to where the view looks at its own speed and fires where its barrel points; its crosshair shows where that is.
/// The host aims and fires; every machine turns the bones from the synced angles.
/// </summary>
public sealed class MgsvVehicleGun : Component
{
	[Property] public string Title { get; set; }
	/// <summary>Which trigger fires it: 0 primary, 1 secondary.</summary>
	[Property] public int Slot { get; set; }

	/// <summary>The model whose bones it turns (the body, or a turret fitted on it).</summary>
	[Property] public MgsvVehiclePose Pose { get; set; }
	[Property] public string TurretBone { get; set; }
	[Property] public string BarrelBone { get; set; }
	/// <summary>The gun's own model, when it's a separate one hung on the turret bone (a cupola's machine gun).</summary>
	[Property] public GameObject Mounted { get; set; }
	/// <summary>Where <see cref="Mounted"/> hangs, from the turret bone (model axes), and how it's turned there (before it elevates).</summary>
	[Property] public Vector3 MountOffset { get; set; }
	[Property] public Rotation MountTurn { get; set; } = Rotation.Identity;
	/// <summary>
	/// <see cref="Mounted"/>'s own rig, when it has one: its <see cref="MuzzlePoint"/> is the muzzle, and a rotary gun's
	/// barrels (<see cref="SpinBone"/>, else one of <see cref="Pose"/>'s) spin on it, up to <see cref="SpinRate"/> degrees a second while it fires and
	/// running down after.
	/// </summary>
	[Property] public MgsvVehiclePose MountedPose { get; set; }
	[Property] public string SpinBone { get; set; }
	[Property] public float SpinRate { get; set; } = 1800f;
	/// <summary>What <see cref="Mounted"/> tilts about, from where it hangs (its own axes): a machine gun's pin on its tripod.</summary>
	[Property] public Vector3 MountPivot { get; set; }
	/// <summary>How high the barrel points as the model is made (degrees): a mortar's tube stands straight up.</summary>
	[Property] public float RestElevation { get; set; }
	/// <summary>A mortar's legs, hinged on the tube: they swing so that their feet, this far below the hinge, stay on the ground.</summary>
	[Property] public string LegBone { get; set; }
	[Property] public float LegLength { get; set; }
	/// <summary>The connection point its gunner looks from in first person, a little ahead of it (an iron sight); null: CNP_FPSV or above the barrel.</summary>
	[Property] public string SightPoint { get; set; }
	/// <summary>The muzzle: a connection point of <see cref="Pose"/>'s model (CNP_mzf_cann), else this far along the barrel.</summary>
	[Property] public string MuzzlePoint { get; set; }
	[Property] public float MuzzleLength { get; set; } = 40f;
	/// <summary>A rocket pod's tubes (connection points): each shot is a salvo, one round from each, <see cref="SalvoGap"/> apart.</summary>
	[Property] public List<string> Tubes { get; set; } = new();
	[Property] public float SalvoGap { get; set; } = 0.12f;

	/// <summary>Elevation limits (degrees, up positive) and turning speed (degrees a second).</summary>
	[Property, Group( "Aim" )] public float MinElevation { get; set; } = -5f;
	[Property, Group( "Aim" )] public float MaxElevation { get; set; } = 45f;
	[Property, Group( "Aim" )] public float TurnSpeed { get; set; } = 22f;
	/// <summary>How far the turret turns either way (degrees, left positive): a door gun's arc. Aimed outside it, it holds its fire.</summary>
	[Property, Group( "Aim" )] public Vector2 YawRange { get; set; } = new Vector2( -180f, 180f );

	/// <summary>Seconds between shots.</summary>
	[Property, Group( "Round" )] public float Interval { get; set; } = 5f;
	/// <summary>A round that flies (a shell, a rocket, an autocannon's bursting round); else a bullet.</summary>
	[Property, Group( "Round" )] public bool Shell { get; set; } = true;
	/// <summary>Speed and fall (s&amp;box units a second, and squared), the farthest it flies, its blast's radius (units).</summary>
	[Property, Group( "Round" )] public float RoundSpeed { get; set; }
	[Property, Group( "Round" )] public float RoundGravity { get; set; }
	[Property, Group( "Round" )] public float MaxRange { get; set; }
	[Property, Group( "Round" )] public float BlastRadius { get; set; }
	[Property, Group( "Round" )] public float RoundScale { get; set; } = 0.08f;
	/// <summary>A bullet's spread, degrees.</summary>
	[Property, Group( "Round" )] public float Spread { get; set; }
	/// <summary>The attack row: life taken from people (game units), and damage and impact to vehicles.</summary>
	[Property, Group( "Round" )] public float Lethal { get; set; }
	[Property, Group( "Round" )] public float VehicleDamage { get; set; }
	[Property, Group( "Round" )] public float VehicleImpact { get; set; }
	/// <summary>
	/// A mortar: it lobs its round onto the point aimed at, whatever stands between. The nearer that is the steeper the tube
	/// (from <see cref="MaxElevation"/> down to <see cref="MinElevation"/>), and the round leaves as fast as it must to come
	/// down there, up to <see cref="RoundSpeed"/>.
	/// </summary>
	[Property, Group( "Round" )] public bool Lobbed { get; set; }
	/// <summary>The nearest it lobs (units).</summary>
	[Property, Group( "Round" )] public float MinRange { get; set; }
	/// <summary>Seconds from the trigger till its gunner has dropped the round in and it goes off (then <see cref="Interval"/> till the next); a soldier's own two.</summary>
	[Property, Group( "Round" )] public float LoadSeconds { get; set; }
	[Property, Group( "Round" )] public float CrewLoadSeconds { get; set; }
	[Property, Group( "Round" )] public float CrewInterval { get; set; }
	/// <summary>The round's own model; null: a plain ball.</summary>
	[Property, Group( "Round" )] public string RoundModel { get; set; }
	/// <summary>A Wwise event the round makes as it comes down.</summary>
	[Property, Group( "Effects" )] public string FallEvent { get; set; }
	/// <summary>Kick back on the vehicle per shot (metres a second its mass is pushed).</summary>
	[Property, Group( "Round" )] public float Recoil { get; set; }

	[Property, Group( "Effects" )] public string MuzzleFlash { get; set; }
	[Property, Group( "Effects" )] public string TrailEffect { get; set; }
	[Property, Group( "Effects" )] public string BlastEffect { get; set; }
	/// <summary>Its crosshair (a .uif of hud_reticle: UI_rtcl_gndr ...).</summary>
	[Property, Group( "Effects" )] public string Crosshair { get; set; }
	/// <summary>Its own sight in first person (UI_wpscope_vehicle_*), when not the vehicle's (a rocket pod's).</summary>
	[Property, Group( "Effects" )] public string Sight { get; set; }
	/// <summary>The root of its gunshot sound (sfx_w_e_&lt;root&gt;_m_active), for a bullet gun.</summary>
	[Property, Group( "Effects" )] public string ShotSound { get; set; }
	/// <summary>Its own vehicle sounds (Wwise events of the vehicle bank): the shot, the reload after it, the turret turning and stopping.</summary>
	[Property, Group( "Effects" )] public string ShotEvent { get; set; }
	[Property, Group( "Effects" )] public string ReloadEvent { get; set; }
	/// <summary>A Wwise event the round's blast posts where it lands.</summary>
	[Property, Group( "Effects" )] public string BlastEvent { get; set; }
	[Property, Group( "Effects" )] public float ReloadDelay { get; set; } = 1.2f;
	[Property, Group( "Effects" )] public string TurnEvent { get; set; }
	[Property, Group( "Effects" )] public string TurnStopEvent { get; set; }
	/// <summary>A sound that loops while it fires and the one that ends it (a minigun's), instead of one a shot.</summary>
	[Property, Group( "Effects" )] public string FireLoopEvent { get; set; }
	[Property, Group( "Effects" )] public string FireStopEvent { get; set; }

	/// <summary>
	/// A gun that charges (the Battle Gear's railgun, as Metal Gear REX's in MGS4): held, the trigger charges it a level
	/// every <see cref="ChargeSeconds"/> up to <see cref="ChargeLevels"/>; let go, it fires at the level reached, its round's
	/// damage, impact, blast and size that level's part of the full shot (<see cref="ChargePower"/>). Let go before the
	/// first level, nothing fires. Each level reached posts <see cref="ChargeEvent"/> (louder each time) and shows
	/// <see cref="ChargeEffect"/> at the muzzle. A soldier crewing it fires once it's fully charged. 0: fires on the pull.
	/// </summary>
	[Property, Group( "Charge" )] public int ChargeLevels { get; set; }
	[Property, Group( "Charge" )] public float ChargeSeconds { get; set; } = 1f;
	[Property, Group( "Charge" )] public List<float> ChargePower { get; set; } = new() { 0.35f, 0.65f, 1f };
	[Property, Group( "Charge" )] public string ChargeEvent { get; set; }
	[Property, Group( "Charge" )] public string ChargeEffect { get; set; }

	/// <summary>
	/// A charge's sounds, as the game's railgun (se_e_mgs, se_e_btlg) makes them: <see cref="ChargeEvent"/> once as the
	/// charge starts; a whine looped from one of its sounds (<see cref="ChargeWhineWem"/>) fading in after half a second
	/// and rising +800 cents from 1 s to the full charge, as the game ramps it; a ping at each level
	/// (<see cref="ChargeLevelEvent"/>, louder each time); at full charge a ready tone (<see cref="ChargeFullEvent"/>) and
	/// a hum (<see cref="ChargeHumWem"/>) under the whine. Fired, they stop; let die, the whine falls 1200 cents as it fades
	/// over 3 s (the game's rgun_none). The shot and its blast by level (<see cref="ChargeShotEvents"/>,
	/// <see cref="ChargeBlastEvents"/>: events with an optional @volume, spaces between), else <see cref="ShotEvent"/>.
	/// An event no name is known for is given by its number. Without <see cref="ChargeLevelEvent"/>, each level posts
	/// <see cref="ChargeEvent"/> again instead.
	/// </summary>
	[Property, Group( "Charge sounds" )] public uint ChargeWhineWem { get; set; }
	[Property, Group( "Charge sounds" )] public uint ChargeHumWem { get; set; }
	[Property, Group( "Charge sounds" )] public string ChargeLevelEvent { get; set; }
	[Property, Group( "Charge sounds" )] public string ChargeFullEvent { get; set; }
	[Property, Group( "Charge sounds" )] public List<string> ChargeShotEvents { get; set; } = new();
	[Property, Group( "Charge sounds" )] public List<string> ChargeBlastEvents { get; set; } = new();

	/// <summary>Host: the charge level reached so far (0 none), for every machine's crosshair.</summary>
	[Sync( SyncFlags.FromHost )] public int Charge { get; private set; }
	/// <summary>Host: the trigger's held and it's charging, for every machine's charge sounds.</summary>
	[Sync( SyncFlags.FromHost )] public bool Charging { get; private set; }

	/// <summary>Where it's turned (degrees from straight ahead, left positive) and elevated (up positive).</summary>
	/// <summary>Switched away from (the Battle Gear carries more guns than triggers): it neither fires nor shows its crosshair.</summary>
	[Sync( SyncFlags.FromHost )] public bool Stowed { get; set; }
	[Sync( SyncFlags.FromHost )] public float Yaw { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Elevation { get; private set; }

	/// <summary>Host: where a mortar's round would come down now.</summary>
	[Sync( SyncFlags.FromHost )] public Vector3 Landing { get; private set; }
	/// <summary>Host: its gunner is dropping a round in.</summary>
	[Sync( SyncFlags.FromHost )] public bool Loading { get; private set; }
	/// <summary>Host: a soldier is at it, who takes his own time over a round.</summary>
	[Sync( SyncFlags.FromHost )] bool ByCrew { get; set; }

	/// <summary>Every machine: its gunner is at work (the gun shakes in his hands, or he loads it and ducks): how he stands there.</summary>
	public bool Working => Loading || sinceShot < ( Lobbed ? ( ByCrew ? CrewInterval : Interval ) - 0.15f : Interval + 0.1f );

	/// <summary>Host: rounds fired so far.</summary>
	internal int Shots { get; private set; }

	/// <summary>Every machine: how high it points, as drawn.</summary>
	internal float ShownElevation => shownElevation;

	TimeUntil loaded;

	const float Metre = SoldierSettings.Metre;
	TimeSince sinceShot, sinceTube;
	int salvoLeft;
	float charging;
	bool aligned, outOfArc;
	WwiseLoop turning, firing;
	float lastYaw;
	float shownYaw, shownElevation;
	bool shownOnce;
	TimeSince sinceTurned;
	float spin, spinSpeed;
	// Every machine: the charge's sounds
	WemLoop whine, hum;
	bool wasCharging, humming;
	float chargeClock, whinePitch;
	TimeSince sinceChargeShot = 10f;
	readonly List<(SoundHandle Handle, float Pitch, TimeSince Since)> dying = new();

	MgsvVehicleDrive Drive => GetComponent<MgsvVehicleDrive>();

	protected override void OnStart()
	{
		// Ready to fire, without the spawn counting as a shot (the barrels would spin, the fire loop start)
		sinceShot = MathF.Max( Interval, CrewInterval ) + 1f;
		if ( Lobbed && Networking.IsHost ) Elevation = MaxElevation;
		var effects = new[] { MuzzleFlash, TrailEffect, BlastEffect, ChargeEffect }.Where( n => !string.IsNullOrEmpty( n ) ).ToList();
		MgsvEffects.AllowBroadcast( effects );
		MgsvEffects.Preload( effects );
		if ( !string.IsNullOrEmpty( TurnEvent ) ) turning = new WwiseLoop( TurnEvent ) { Distance = 40f * Metre, MinDistance = 3f * Metre };
		if ( !string.IsNullOrEmpty( FireLoopEvent ) ) firing = new WwiseLoop( FireLoopEvent ) { Distance = 300f * Metre, MinDistance = 6f * Metre };
		if ( ChargeLevels > 0 && !Application.IsDedicatedServer )
		{
			if ( ChargeWhineWem != 0 ) whine = new WemLoop( ChargeWhineWem ) { Distance = 120f * Metre, MinDistance = 6f * Metre };
			if ( ChargeHumWem != 0 ) hum = new WemLoop( ChargeHumWem ) { Distance = 80f * Metre, MinDistance = 6f * Metre };
		}
		lastYaw = Yaw;
	}

	bool prepared, firePrepared;

	protected override void OnDestroy()
	{
		turning?.Stop();
		firing?.Stop();
		whine?.Stop( 0.1f );
		hum?.Stop( 0.1f );
		foreach ( var (handle, _, _) in dying ) if ( handle.IsValid() ) handle.Stop( 0.1f );
		dying.Clear();
	}

	/// <summary>Events and volumes from "event@volume event ..." (volume 1 when left out).</summary>
	static IEnumerable<(string Event, float Volume)> Events( string list ) =>
		( list ?? "" ).Split( ' ', StringSplitOptions.RemoveEmptyEntries ).Select( e =>
		{
			int at = e.IndexOf( '@' );
			return at < 0 ? (e, 1f) : (e.Substring( 0, at ), float.TryParse( e.Substring( at + 1 ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : 1f);
		} );

	/// <summary>Every machine: the charge's whine and hum while it charges; on the shot they stop, let die they spin down.</summary>
	void ChargeSound()
	{
		if ( ChargeLevels == 0 ) return;
		if ( Networking.IsHost ) Charging = charging > 0f;
		if ( Application.IsDedicatedServer ) return;
		float dt = Time.Delta;
		var at = Muzzle( out _ );
		if ( Charging && !wasCharging )
		{
			chargeClock = 0f;
			humming = false;
			MgsvVehicleSounds.Prepare( new[] { ChargeEvent, ChargeLevelEvent, ChargeFullEvent }
				.Concat( ChargeShotEvents.Concat( ChargeBlastEvents ).SelectMany( l => Events( l ).Select( e => e.Event ) ) ) );
			hum?.Prepare();
			// The spin-up once (without a ping a level, it's posted at each level instead: Charged)
			if ( !string.IsNullOrEmpty( ChargeLevelEvent ) ) MgsvVehicleSounds.Play( ChargeEvent, at, 0.8f, 120f );
		}
		if ( Charging )
		{
			chargeClock += dt;
			// Faded in from half a second, rising +800 cents from 1 s to the full charge
			float fade = Math.Clamp( ( chargeClock - 0.5f ) / 0.5f, 0f, 1f );
			float full = MathF.Max( ChargeSeconds * ChargeLevels, 1.5f );
			float rise = Math.Clamp( ( chargeClock - 1f ) / ( full - 1f ), 0f, 1f );
			whinePitch = MathF.Pow( 2f, 800f * rise / 1200f );
			whine?.Set( at, 0.7f * fade * ( 0.6f + 0.4f * rise ), whinePitch );
			if ( humming ) hum?.Set( at, 0.7f, 1f );
		}
		else if ( wasCharging && sinceChargeShot > 0.3f )
		{
			// Let die: the whine falls as it fades, the hum fades
			if ( whine?.Release() is { } released ) { released.Stop( 3f ); dying.Add( (released, whinePitch, 0) ); }
			hum?.Stop( 1f );
			humming = false;
		}
		wasCharging = Charging;
		for ( int i = dying.Count - 1; i >= 0; i-- )
		{
			var (handle, pitch, since) = dying[i];
			if ( !handle.IsValid() || since > 3.2f ) { dying.RemoveAt( i ); continue; }
			handle.Pitch = pitch * MathF.Pow( 2f, -MathF.Min( since / 3f, 1f ) );
		}
	}

	/// <summary>Every machine: the fire loop while shots keep coming, its tail when they stop.</summary>
	void FireSound()
	{
		if ( firing is null || Application.IsDedicatedServer ) return;
		if ( !firePrepared ) firePrepared = MgsvVehicleSounds.Prepare( new[] { FireLoopEvent, FireStopEvent } );
		var at = Muzzle( out _ );
		if ( sinceShot < Interval + 0.15f )
		{
			if ( firing.Start( at, oneShots: false ) ) firing.Set( at, 1f, 1f );
		}
		else if ( firing.Playing )
		{
			firing.Stop();
			MgsvVehicleSounds.Play( FireStopEvent, at, 1f, 300f );
		}
	}

	/// <summary>Every machine: the turret's whine while it turns, its clunk when it stops.</summary>
	void TurnSound()
	{
		if ( turning is null || Application.IsDedicatedServer ) return;
		if ( !prepared ) prepared = MgsvVehicleSounds.Prepare( new[] { ShotEvent, ReloadEvent, TurnEvent, TurnStopEvent } );
		float rate = MathF.Abs( Angles.NormalizeAngle( Yaw - lastYaw ) ) / MathF.Max( Time.Delta, 1e-4f );
		lastYaw = Yaw;
		if ( rate > 2f ) sinceTurned = 0;
		var at = Pose.IsValid() && !string.IsNullOrEmpty( TurretBone ) ? Pose.World( TurretBone ).Position : WorldPosition;
		if ( sinceTurned < 0.15f )
		{
			if ( turning.Start( at, oneShots: true ) ) turning.Set( at, 0.7f, 1f );
		}
		else if ( turning.Playing )
		{
			turning.Stop();
			MgsvVehicleSounds.Play( TurnStopEvent, at, 0.7f, 40f );
		}
	}

	protected override void OnUpdate()
	{
		// Every machine: the bones (and the hung gun) where the angles say
		if ( !Pose.IsValid() ) return;
		TurnSound();
		ChargeSound();
		FireSound();
		// Its angles come in steps, one a physics tick (or a network one): drawn as such, it and its crosshair shook
		float near = shownOnce ? 1f - MathF.Exp( -Time.Delta * 30f ) : 1f;
		shownOnce = true;
		shownYaw = Angles.NormalizeAngle( shownYaw + Angles.NormalizeAngle( Yaw - shownYaw ) * near );
		shownElevation += ( Elevation - shownElevation ) * near;
		if ( !string.IsNullOrEmpty( TurretBone ) ) Pose.Turn( TurretBone, Rotation.FromYaw( shownYaw ) );
		if ( !string.IsNullOrEmpty( BarrelBone ) && Pose.HasBone( BarrelBone ) ) Pose.Turn( BarrelBone, Rotation.FromPitch( RestElevation - shownElevation ) );
		Legs();
		if ( Mounted.IsValid() )
		{
			var on = Pose.World( TurretBone );
			Mounted.WorldRotation = on.Rotation * Rotation.FromPitch( -shownElevation ) * MountTurn;
			Mounted.WorldPosition = on.PointToWorld( MountOffset + MountPivot ) - Mounted.WorldRotation * MountPivot;
		}
		Spin();
	}

	/// <summary>Every machine: a mortar's legs from their hinge on the tube to the ground ahead of it, as the tube leans.</summary>
	void Legs()
	{
		if ( string.IsNullOrEmpty( LegBone ) || LegLength <= 0f || !Pose.HasBone( LegBone ) ) return;
		float lean = RestElevation - shownElevation;
		float high = Pose.ModelSpace( LegBone ).Position.z;
		float swing = MathF.Acos( Math.Clamp( high / LegLength, 0f, 1f ) ).RadianToDegree();
		Pose.Turn( LegBone, Rotation.FromPitch( -swing - lean ) );
	}

	/// <summary>Every machine: a rotary gun's barrels spinning up while shots come, running down after.</summary>
	void Spin()
	{
		if ( string.IsNullOrEmpty( SpinBone ) || ( MountedPose.IsValid() ? MountedPose : Pose ) is not { } on ) return;
		bool shooting = sinceShot < Interval + 0.15f;
		spinSpeed = MathX.Approach( spinSpeed, shooting ? SpinRate : 0f, SpinRate * Time.Delta * ( shooting ? 3f : 0.8f ) );
		if ( spinSpeed <= 0f ) return;
		spin = ( spin + spinSpeed * Time.Delta ) % 360f;
		on.Turn( SpinBone, Rotation.FromRoll( spin ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Pose.IsValid() ) return;
		if ( Drive is not { } drive || !drive.Aiming )
		{
			// Nobody at it: a charge dies with them, rather than firing for whoever aims it next
			charging = 0f;
			if ( Charge != 0 ) Charge = 0;
			if ( Loading ) Loading = false;
			return;
		}
		float dt = Time.Delta;
		ByCrew = drive.CrewAiming;
		var aim = drive.AimPoint;
		// A player swings a gun that stands still as fast as he looks; a soldier at it is slower
		float turnSpeed = drive.Fixed && drive.CrewAiming ? MathF.Min( TurnSpeed, 90f ) : TurnSpeed;

		// Turn: in the frame the turret turns in (its parent's)
		if ( !string.IsNullOrEmpty( TurretBone ) )
		{
			var frame = Pose.World( Pose.ParentOf( TurretBone ) );
			var pivot = Pose.World( TurretBone ).Position;
			var local = frame.Rotation.Inverse * ( aim - pivot );
			float want = MathF.Atan2( local.y, local.x ).RadianToDegree();
			bool arc = YawRange.y - YawRange.x < 359f;
			float held = arc ? Math.Clamp( want, YawRange.x, YawRange.y ) : want;
			outOfArc = arc && MathF.Abs( held - want ) > 5f;
			Yaw = arc ? Math.Clamp( Yaw + Math.Clamp( held - Yaw, -turnSpeed * dt, turnSpeed * dt ), YawRange.x, YawRange.y ) : Approach( Yaw, want, turnSpeed * dt );
			aligned = MathF.Abs( Angles.NormalizeAngle( held - Yaw ) ) < 2f;
		}
		else aligned = true;

		if ( Lobbed )
		{
			Lob( drive, aim, turnSpeed * dt );
			return;
		}

		// Elevate: in the turned turret's frame, lobbed for the round's fall
		var muzzle = Muzzle( out _ );
		var turret = string.IsNullOrEmpty( TurretBone ) ? Pose.World( Pose.ParentOf( BarrelBone ) ) : Pose.World( TurretBone );
		// From the pivot at a gun that stands still: its long barrels move the muzzle, and near things were chased up and down
		var toAim = turret.Rotation.Inverse * ( aim - ( drive.Fixed ? Pose.World( BarrelBone ).Position : muzzle ) );
		float flat = MathF.Max( new Vector2( toAim.x, toAim.y ).Length, 1f );
		float elevation = MathF.Atan2( toAim.z, flat ).RadianToDegree();
		if ( Shell && RoundGravity > 0f && RoundSpeed > 0f )
		{
			float lob = RoundGravity * flat / ( RoundSpeed * RoundSpeed );
			if ( lob < 1f ) elevation += 0.5f * MathF.Asin( lob ).RadianToDegree();
		}
		float wantElevation = Math.Clamp( elevation, MinElevation, MaxElevation );
		Elevation = MathX.Approach( Elevation, wantElevation, turnSpeed * 1.5f * dt );
		aligned &= MathF.Abs( wantElevation - Elevation ) < 2f;
		// A soldier at the guns fires only once it's on them, and within reach
		// Stowed: its charge dies and an unfinished salvo is dropped (not fired the moment it's out again)
		if ( Stowed ) { charging = 0f; Charge = 0; salvoLeft = 0; }
		if ( ChargeLevels > 0 && Charge > 0 && !drive.TriggerDown( Slot ) && !Stowed )
		{
			// Let go: the pilot fires at the level reached; a soldier crewing it (who lost sight of his target) lets it die,
			// firing only once full, on target and in reach (below)
			if ( drive.CrewAiming ) { charging = 0f; Charge = 0; }
			else Fire( drive, Charge );
			return;
		}
		if ( drive.CrewAiming && ( !aligned || aim.Distance( muzzle ) > MaxRange ) ) return;
		// One that doesn't turn (a helicopter's rocket pods) only while the whole vehicle points at them
		if ( drive.CrewAiming && string.IsNullOrEmpty( TurretBone ) )
		{
			var tip = Muzzle( out var way );
			if ( Vector3.GetAngle( way, aim - tip ) > 4f ) return;
		}
		if ( outOfArc || Stowed ) return;

		if ( ChargeLevels > 0 )
		{
			if ( !drive.TriggerDown( Slot ) || sinceShot < Interval ) { charging = 0f; return; }
			charging += dt;
			int level = Math.Min( ChargeLevels, (int)( charging / MathF.Max( ChargeSeconds, 0.05f ) ) );
			if ( level > Charge )
			{
				Charge = level;
				Charged( level );
				if ( !string.IsNullOrEmpty( ChargeEffect ) )
				{
					var at = Muzzle( out var way );
					MgsvEffects.Broadcast( ChargeEffect, at, Rotation.LookAt( way ) );
				}
			}
			if ( Charge == ChargeLevels && drive.CrewAiming ) Fire( drive, Charge );
			return;
		}
		if ( salvoLeft > 0 && sinceTube >= SalvoGap ) Tube( drive );
		else if ( salvoLeft == 0 && drive.TriggerDown( Slot ) && sinceShot >= Interval )
		{
			if ( Tubes.Count > 0 ) { salvoLeft = Tubes.Count; sinceShot = 0; Tube( drive ); }
			else Fire( drive );
		}
	}

	/// <summary>Host: a mortar's tube to the steepness for the distance, and its round dropped in and away.</summary>
	void Lob( MgsvVehicleDrive drive, Vector3 aim, float step )
	{
		var pivot = Pose.World( BarrelBone ).Position;
		float flat = Math.Clamp( ( aim - pivot ).WithZ( 0f ).Length, MinRange, MaxRange );
		float want = MathX.Lerp( MaxElevation, MinElevation, Math.Clamp( ( flat / Metre - 60f ) / 190f, 0f, 1f ) );
		Elevation = MathX.Approach( Elevation, want, step );
		aligned &= MathF.Abs( want - Elevation ) < 1f;
		// Along the way the tube points, at the height of what's aimed at
		var ahead = ( Pose.World( Pose.ParentOf( TurretBone ) ).Rotation * Rotation.FromYaw( Yaw ) ).Forward.WithZ( 0f ).Normal;
		Landing = ( pivot + ahead * flat ).WithZ( aim.z );
		if ( Loading )
		{
			if ( !loaded ) return;
			Loading = false;
			Fire( drive );
			return;
		}
		if ( Stowed || !aligned || !drive.TriggerDown( Slot ) || sinceShot < ( drive.CrewAiming ? CrewInterval : Interval ) ) return;
		Loading = true;
		loaded = drive.CrewAiming ? CrewLoadSeconds : LoadSeconds;
	}

	/// <summary>How fast a round must leave <paramref name="from"/> along <paramref name="direction"/> to come down at <paramref name="to"/>, and how long it takes.</summary>
	(float Speed, float Seconds) LobSpeed( Vector3 from, Vector3 direction, Vector3 to )
	{
		float flat = MathF.Max( ( to - from ).WithZ( 0f ).Length, 1f ), rise = to.z - from.z;
		float cos = MathF.Max( direction.WithZ( 0f ).Length, 0.01f ), tan = direction.z / cos;
		float under = 2f * cos * cos * ( flat * tan - rise );
		// Higher than it can lob at this steepness: as hard as it goes
		float speed = under > 1f ? MathF.Min( MathF.Sqrt( RoundGravity * flat * flat / under ), RoundSpeed ) : RoundSpeed;
		return (speed, flat / MathF.Max( speed * cos, 1f ));
	}

	/// <summary>Host: the salvo's next rocket, from its own tube.</summary>
	void Tube( MgsvVehicleDrive drive )
	{
		sinceTube = 0;
		string tube = Tubes[Tubes.Count - salvoLeft];
		salvoLeft--;
		Muzzle( out var direction );
		var at = ( MountedPose.IsValid() ? MountedPose.Point( tube ) : null ) ?? Pose.Point( tube ) ?? Muzzle( out _ );
		// A little scatter, as a salvo has
		direction = ( Rotation.LookAt( direction ) * Rotation.From( Game.Random.Float( -1f, 1f ), Game.Random.Float( -1f, 1f ), 0f ) ).Forward;
		if ( !string.IsNullOrEmpty( MuzzleFlash ) ) MgsvEffects.Broadcast( MuzzleFlash, at, Rotation.LookAt( direction ) );
		Shot( at );
		MgsvProjectile.Launch( this, at + direction * 20f, direction, GameObject.Root );
	}

	/// <summary>Where the gunner's sight looks from: the model's CNP_FPSV, else just above the barrel's pivot.</summary>
	public Vector3 SightPosition()
	{
		if ( MountedPose.IsValid() && MountedPose.Point( SightPoint ) is { } rear ) return rear - Mounted.WorldRotation.Forward * 8f + Mounted.WorldRotation.Up * 1.5f;
		if ( Pose.Point( SightPoint ) is { } iron ) return iron + Pose.World( BarrelBone ).Rotation.Forward * 6f;
		if ( Pose.Point( "CNP_FPSV" ) is { } sight ) return sight;
		if ( Mounted.IsValid() ) return Mounted.WorldPosition + Mounted.WorldRotation.Up * 12f - Mounted.WorldRotation.Forward * 10f;
		var barrel = Pose.World( !string.IsNullOrEmpty( BarrelBone ) && Pose.HasBone( BarrelBone ) ? BarrelBone : TurretBone );
		return barrel.Position + barrel.Rotation.Up * 30f;
	}

	/// <summary>The muzzle's place and the barrel's way, as the bones are now.</summary>
	public Vector3 Muzzle( out Vector3 direction )
	{
		if ( Mounted.IsValid() )
		{
			direction = Mounted.WorldRotation.Forward;
			if ( MountedPose.IsValid() && MountedPose.Point( MuzzlePoint ) is { } tip ) return tip;
			return Mounted.WorldPosition + direction * MuzzleLength;
		}
		var barrel = Pose.World( !string.IsNullOrEmpty( BarrelBone ) && Pose.HasBone( BarrelBone ) ? BarrelBone : TurretBone );
		direction = ( barrel.Rotation * Rotation.FromPitch( -RestElevation ) ).Forward;
		return Pose.Point( MuzzlePoint ) ?? barrel.Position + direction * MuzzleLength;
	}

	/// <summary>Every machine: a charge level reached, louder each time.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Charged( int level )
	{
		var at = Muzzle( out _ );
		// A ping a level, louder each time (else the charge event again); full, the ready tone and the hum
		if ( !string.IsNullOrEmpty( ChargeLevelEvent ) ) MgsvVehicleSounds.Play( ChargeLevelEvent, at, 0.3f + 0.6f * level / MathF.Max( ChargeLevels, 1 ), 80f );
		else if ( !string.IsNullOrEmpty( ChargeEvent ) ) MgsvVehicleSounds.Play( ChargeEvent, at, 0.4f + 0.6f * level / MathF.Max( ChargeLevels, 1 ), 60f );
		if ( level >= ChargeLevels )
		{
			MgsvVehicleSounds.Play( ChargeFullEvent, at, 1f, 80f );
			humming = true;
		}
	}

	/// <summary>Every machine: a charged shot's sound by its level; the charge's whine and hum stop with it.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ChargeShot( Vector3 muzzle, int level )
	{
		sinceChargeShot = 0;
		whine?.Stop( 0.05f );
		hum?.Stop( 0.05f );
		humming = false;
		foreach ( var (handle, _, _) in dying ) if ( handle.IsValid() ) handle.Stop( 0.05f );
		dying.Clear();
		if ( ChargeShotEvents.Count == 0 ) return;
		foreach ( var (name, volume) in Events( ChargeShotEvents[Math.Clamp( level, 1, ChargeShotEvents.Count ) - 1] ) )
			MgsvVehicleSounds.Play( name, muzzle, volume, 400f );
	}

	/// <summary>Host: one shot where the barrel points; a charging gun's at the level it reached (1 up).</summary>
	void Fire( MgsvVehicleDrive drive, int level = 0 )
	{
		float power = level > 0 && ChargePower.Count > 0 ? ChargePower[Math.Min( level, ChargePower.Count ) - 1] : 1f;
		charging = 0f;
		Charge = 0;
		sinceShot = 0;
		Shots++;
		var muzzle = Muzzle( out var direction );
		if ( Spread > 0f ) direction = ( Rotation.LookAt( direction ) * Rotation.From( Game.Random.Float( -Spread, Spread ), Game.Random.Float( -Spread, Spread ), 0f ) ).Forward;
		// Heard by soldiers near and far when a player fires it (a crew's fight is on the radio already)
		var shooter = drive.Shooter;
		if ( drive.Driver.IsValid() || shooter.GetComponent<MgsvSoldier>() is { Faction: Sandbox.Npcs.Factions.Ally } ) FoxPerception.Gunshot( Scene, muzzle, shooter, suppressed: false );
		if ( !string.IsNullOrEmpty( MuzzleFlash ) ) MgsvEffects.Broadcast( MuzzleFlash, muzzle, Rotation.LookAt( direction ) );
		bool levelled = level > 0 && ChargeShotEvents.Count > 0;
		if ( level > 0 ) ChargeShot( muzzle, level );
		Shot( muzzle, !levelled );
		if ( Recoil > 0f && GetComponent<Rigidbody>() is { PhysicsBody: { } body } ) body.ApplyImpulseAt( muzzle, -direction * body.Mass * Recoil * power * Metre );
		var (speed, seconds) = Lobbed ? LobSpeed( muzzle, direction, Landing ) : (RoundSpeed, 0f);
		var launched = Shell ? MgsvProjectile.Launch( this, muzzle, direction, GameObject.Root, speed, seconds ) : null;
		// The blast heard by the level (the full shot's is the game's heavier impact)
		if ( launched is not null && level > 0 && ChargeBlastEvents.Count > 0 )
		{
			var (blast, _) = Events( ChargeBlastEvents[Math.Clamp( level, 1, ChargeBlastEvents.Count ) - 1] ).FirstOrDefault();
			if ( !string.IsNullOrEmpty( blast ) ) launched.BlastEvent = blast;
		}
		if ( launched is { } round && power != 1f )
		{
			round.BlastDamage *= power;
			round.VehicleDamage *= power;
			round.VehicleImpact *= power;
			round.BlastRadius *= MathF.Sqrt( power );
			round.WorldScale *= MathF.Sqrt( power );
		}
		else if ( !Shell ) Bullet( muzzle, direction, drive );
	}

	/// <summary>Every machine: a shot's sound (and the reload's after a cannon's), and the crosshair dims till the next.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Shot( Vector3 muzzle, bool sound = true )
	{
		if ( salvoLeft == 0 || Tubes.Count == 0 ) sinceShot = 0;
		if ( !sound ) { }
		else if ( !string.IsNullOrEmpty( ShotEvent ) ) MgsvVehicleSounds.Play( ShotEvent, muzzle, 1f, 400f );
		else if ( !string.IsNullOrEmpty( ShotSound ) ) SoldierArms.PlayShot( ShotSound, muzzle, volume: MgsvVehicleSounds.Volume );
		if ( !string.IsNullOrEmpty( ReloadEvent ) ) _ = Reloading();
	}

	async Task Reloading()
	{
		await Task.DelaySeconds( ReloadDelay );
		if ( IsValid ) MgsvVehicleSounds.Play( ReloadEvent, Pose.IsValid() && !string.IsNullOrEmpty( TurretBone ) ? Pose.World( TurretBone ).Position : WorldPosition, 0.8f, 40f );
	}

	/// <summary>Host: a bullet: people take its lethal damage (as the soldiers' guns turn it), vehicles its vehicle columns.</summary>
	void Bullet( Vector3 muzzle, Vector3 direction, MgsvVehicleDrive drive )
	{
		var end = muzzle + direction * MathF.Max( MaxRange, 100f * Metre );
		var trace = Scene.Trace.Ray( muzzle, end ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger", "playerclip" ).UseHitboxes().Run();
		if ( trace.Hit ) end = trace.HitPosition;
		DebugOverlay.Line( muzzle, end, new Color( 1f, 0.85f, 0.4f, 0.9f ), 0.05f, default, false );
		MgsvEffects.RicochetIfMetal( trace );
		if ( !trace.Hit || !trace.GameObject.IsValid() ) return;
		var shooter = drive.Shooter;
		if ( trace.GameObject.GetComponentInParent<MgsvVehicle>() is { } vehicle )
		{
			vehicle.GetComponent<MgsvVehicleDrive>()?.ShotAt( trace.HitPosition, VehicleDamage, VehicleImpact );
			vehicle.GameHit( VehicleDamage, VehicleImpact, bullet: true, shooter );
			return;
		}
		if ( trace.GameObject.GetComponentInParent<Component.IDamageable>() is not { } damageable ) return;
		var tags = new TagSet();
		tags.Add( "bullet" );
		if ( trace.Hitbox?.Tags is { } hitboxTags ) tags.Add( hitboxTags );
		var hit = new DamageInfo( GameDamage.Sandbox( Lethal, GameDamageScale.Soldier ), shooter, null )
		{
			Origin = muzzle,
			Position = trace.HitPosition,
			Normal = trace.Normal,
			Shape = trace.Shape,
			Hitbox = trace.Hitbox,
			Tags = tags,
			Impulse = direction * 4000f,
		};
		if ( !damageable.OnTraceAttack( hit ) ) damageable.OnDamage( hit );
	}

	/// <summary>The driver's crosshair for this gun: where its barrel points, dimmed while it reloads.</summary>
	public void DrawHud( Painter painter, CameraComponent camera )
	{
		if ( !Pose.IsValid() || Stowed ) return;
		var point = Landing;
		if ( !Lobbed )
		{
			var muzzle = Muzzle( out var direction );
			var trace = Scene.Trace.Ray( muzzle, muzzle + direction * 800f * Metre ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger", "playerclip" ).Run();
			point = trace.Hit ? trace.HitPosition : trace.EndPosition;
		}
		if ( Vector3.Dot( point - camera.View.Position, camera.View.Rotation.Forward ) <= 0f ) return;
		var size = Screen.Size;
		var normal = camera.PointToScreenNormal( point );
		var at = new Vector2( normal.x * size.x, normal.y * size.y );
		float ready = Loading ? 0f : Math.Clamp( sinceShot / MathF.Max( Interval, 0.01f ), 0f, 1f );
		float opacity = ready >= 1f ? 1f : 0.35f;
		if ( Crosshair is null || !MgsvHud.DrawCrosshair( painter, Crosshair, at, size.y * 0.01f, opacity ) )
		{
			painter.Fill = Color.White.WithAlpha( opacity );
			painter.Circle( at, Slot == 0 ? 6f : 3f );
		}
		// A charging gun's levels: a pip each under the crosshair, lit as it reaches them
		for ( int i = 0; i < ChargeLevels; i++ )
		{
			float r = size.y * 0.006f;
			painter.Fill = ( i < Charge ? new Color( 0.55f, 0.85f, 1f ) : Color.White.WithAlpha( 0.25f ) ).WithAlpha( i < Charge ? 1f : 0.25f * opacity );
			painter.Circle( at + new Vector2( ( i - ( ChargeLevels - 1 ) * 0.5f ) * r * 3f, size.y * 0.035f ), r );
		}
	}

	static float Approach( float from, float to, float step )
	{
		float delta = Angles.NormalizeAngle( to - from );
		return Angles.NormalizeAngle( from + Math.Clamp( delta, -step, step ) );
	}
}
