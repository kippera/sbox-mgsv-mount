using FoxEngine.Effects;
using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// A Survive melee weapon in the player's hands (stage S5): a machete, axe, bat, spear or hammer with the game's numbers.
/// The primary button swings the combo (the game's COMBO_1-3 of the weapon's move set, each on the timing of the
/// player clip for it: the blow lands in the clip's hit window, at the move's speed); holding the secondary button
/// charges, and letting go once charged brings down the charged strike (STRONG_1 on its clip). A blow's damage is the
/// weapon's attack row × (1 + the move's damage rate), reaching as far as the arm and weapon and the move's length,
/// and it lands on Survive's creatures through their hitboxes (a head or crystal multiplies it as for bullets). It
/// plays the game's swing, hit and charge sounds and the weapon's own swing effect. In first person the survivor's arms
/// play the class's clips for each of these (the combo blow's own clip at the move's speed, so the blade crosses the
/// view as the blow lands; the charge's start and hold; the charged strike; the draw on taking it out); without arms the
/// weapon swings on its own.
/// </summary>
[Title( "Survive Melee Weapon" ), Category( "Metal Gear Survive" ), Icon( "hardware" )]
public sealed class SurviveMelee : SurviveHeldWeapon
{
	/// <summary>The weapon's swing and charged-strike effects (.vfx names; played at <see cref="SurviveHeldWeapon.EffectPoint"/>).</summary>
	[Property, Group( "Survive" )] public string SwingEffect { get; set; }
	[Property, Group( "Survive" )] public string StrongEffect { get; set; }

	[ConVar( "survive_melee_speed", Help = "Speed of the MGS Survive melee weapons' swings (1: the game's clip timing)" )]
	public static float SpeedScale { get; set; } = 1f;

	/// <summary>Metres the arm adds to the weapon's own length (shoulder to grip, inferred).</summary>
	const float ArmMetres = 0.55f;

	/// <summary>Seconds after a blow before the weapon is back at rest, and how long after that the next press still continues the combo.</summary>
	const float RecoverSeconds = 0.3f, ComboSeconds = 0.8f;

	SurviveMeleeClips Clips => Data is { } data ? SurviveWeaponClips.For( data.Class ) : null;

	// The swing under way (owner): its move, clip, playback rate and when it started; the combo step; the charge
	SurviveMeleeMove move;
	SurviveClip clip;
	float rate = 1f;
	TimeSince swingTime;
	bool struck, strong, swinging;
	int comboStep = -1;
	TimeSince sinceSwing;
	bool charging, chargeFull;
	TimeSince chargeTime;

	// The swing as everyone sees it in view: its shape, when it strikes, ends and recovers (seconds from its start)
	int shape;
	float windEnd, strikeEnd, recoverEnd;

	// The swing the arms last started (each swing has its own number), so a new one plays its clip from the start
	int swingNumber, armsSwing;

	uint swingSound, hitSound, chargeSound;

	protected override IEnumerable<uint> Sounds
	{
		get
		{
			ResolveSounds();
			return base.Sounds.Concat( new[] { swingSound, hitSound, chargeSound, Data?.SfxRecoil ?? 0u } );
		}
	}

	protected override IEnumerable<string> EffectNames => base.EffectNames.Concat( new[] { SwingEffect, StrongEffect } );

	void ResolveSounds()
	{
		if ( Data is not { } data ) return;
		if ( swingSound == 0 ) swingSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.Swing( data ) );
		if ( hitSound == 0 ) hitSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.Hit( data ) );
		if ( chargeSound == 0 ) chargeSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.Charge( data ) );
	}

	/// <summary>Reach of a move, engine units: the arm, the weapon from grip to tip, and the move's own length.</summary>
	float Reach( SurviveMeleeMove m ) => ArmMetres * SoldierSettings.Metre + ( TipPoint - GripPoint ).Length + ( m?.Length ?? 0.3f ) * SoldierSettings.Metre;

	/// <summary>The playback rate of a move: the game's base speed offset (1 + base), times survive_melee_speed.</summary>
	static float RateOf( SurviveMeleeMove m ) => Math.Clamp( ( 1f + ( m?.BaseSpeed ?? 0f ) ) * Math.Clamp( SpeedScale, 0.25f, 4f ), 0.25f, 6f );

	// Input: the primary button swings (a press each); the secondary is read in Think (hold to charge)
	protected override bool WantsPrimaryAttack() => Input.Pressed( "attack1" ) && !charging;
	protected override bool WantsSecondaryAttack() => false;
	protected override bool WantsReload() => false;

	public override bool CanPrimaryAttack() => base.CanPrimaryAttack() && !charging && Data is not null && Clips is not null;

	/// <summary>The next swing of the combo (back to the first after a pause or after the third).</summary>
	public override void PrimaryAttack()
	{
		var clips = Clips;
		if ( Data is null || clips is null ) return;
		bool continues = comboStep >= 0 && comboStep < 2 && ( swinging || sinceSwing < ComboSeconds );
		comboStep = continues ? comboStep + 1 : 0;
		StartSwing( Data.Move( $"COMBO_{comboStep + 1}" ), clips.Combo[Math.Min( comboStep, clips.Combo.Length - 1 )], false );
	}

	void StartSwing( SurviveMeleeMove m, SurviveClip c, bool isStrong )
	{
		move = m;
		clip = c;
		strong = isStrong;
		rate = RateOf( m );
		swingTime = 0;
		swingNumber++;
		struck = false;
		swinging = true;
		Shape( isStrong ? 3 : comboStep, c, rate );
		// The next blow can follow once this one has landed
		SetNextPrimaryFire( strikeEnd + 0.05f );
	}

	/// <summary>The swing's timing from its clip (60 frames a second): the blow lands in its hit window.</summary>
	void Shape( int which, SurviveClip c, float r )
	{
		shape = which;
		float start = c?.HitStart >= 0 ? c.HitStart : 20;
		float end = c?.HitEnd >= 0 ? c.HitEnd : start + 6;
		windEnd = start / SurviveClip.FramesPerSecond / r;
		strikeEnd = MathF.Max( end / SurviveClip.FramesPerSecond / r, windEnd + 0.06f );
		recoverEnd = strikeEnd + RecoverSeconds;
	}

	protected override void Think()
	{
		base.Think();
		var clips = Clips;
		if ( Data is null || clips is null ) return;

		// Charging: held, the charge builds for the clip's length; let go charged, the strong blow, else nothing
		if ( !swinging && !charging && Input.Pressed( "attack2" ) && NextPrimaryFire <= 0 )
		{
			charging = true;
			chargeFull = false;
			chargeTime = 0;
			comboStep = -1;
			PlayForAll( chargeSound, 0.7f );
		}
		if ( charging )
		{
			float needed = ( clips.ChargeStart?.Seconds ?? 0.6f ) / RateOf( Data.Move( "STRONG_1" ) );
			if ( !chargeFull && chargeTime >= needed ) chargeFull = true;
			if ( !Input.Down( "attack2" ) )
			{
				charging = false;
				if ( chargeFull ) StartSwing( Data.Move( "STRONG_1" ), clips.ChargedStrike ?? clips.Combo[0], true );
			}
		}

		if ( !swinging ) return;
		// The blow, in the middle of the clip's hit window
		if ( !struck && swingTime >= ( windEnd + strikeEnd ) * 0.5f )
		{
			struck = true;
			Strike();
		}
		if ( swingTime >= recoverEnd )
		{
			swinging = false;
			sinceSwing = 0;
		}
	}

	protected override void ResetAction()
	{
		swinging = false;
		charging = false;
		chargeFull = false;
		struck = true;
		comboStep = -1;
	}

	/// <summary>The blow: along the aim as far as the weapon reaches, then wider by the move's hit radius; the game's damage, its kind's tags.</summary>
	void Strike()
	{
		var ray = EyeAimRay;
		float reach = Reach( move );
		var tr = BulletTrace( ray, reach, 0f ).Run();
		if ( !tr.Hit )
		{
			float radius = Math.Clamp( ( move?.Radius ?? 0.4f ) * SoldierSettings.Metre * 0.6f, 2f, 14f );
			tr = BulletTrace( ray, reach, radius ).Run();
		}
		var lead = new ShotEffect( default, false, strong ? Vector3.Up : Vector3.Zero, null, null );
		if ( !tr.Hit )
		{
			ShootEffects( lead );
			return;
		}
		var data = Data;
		float damage = SandboxDamage( data.MoveDamage( move ) );
		var row = move is { SecondAttack: true } && data.Attack2 is not null ? data.Attack2 : data.Attack;
		var tags = new TagSet();
		tags.Add( "ssd_melee" );
		tags.Add( row?.Kind ?? "strike" );
		float force = Math.Clamp( ( row?.Impact ?? 1000f ) * 0.2f, 100f, 1500f ) * ( strong ? 1.5f : 1f );
		ShootBullet( tr, damage, force, tags, hitboxTags: true );
		ShootEffects( new[] { lead, new ShotEffect( tr.HitPosition, true, tr.Normal, tr.GameObject, tr.Surface, NoEvents: true ) } );
	}

	/// <summary>
	/// Every machine: the swing (the lead shot: its whoosh and the weapon's swing effect, the charged one's when its
	/// normal is up) and the blow landing (the hit shot).
	/// </summary>
	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents || Application.IsDedicatedServer ) return;
		ResolveSounds();
		bool isStrong = shot.Normal.z > 0.5f;
		SurviveWeaponSounds.Play( swingSound, PointOnShown( TipPoint ), 0.8f );
		PlayOnWeapon( isStrong && !string.IsNullOrEmpty( StrongEffect ) ? StrongEffect : SwingEffect, EffectPoint );
	}

	/// <summary>A blow landing: on something that can be hurt, the weapon's hit sound; on anything else, its recoil.</summary>
	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( !shot.Hit || Application.IsDedicatedServer ) return;
		ResolveSounds();
		bool body = shot.HitObject.IsValid() && shot.HitObject.GetComponentInParent<IDamageable>() is not null;
		SurviveWeaponSounds.Play( body ? hitSound : Data?.SfxRecoil ?? 0, shot.HitPosition );
	}

	/// <summary>
	/// The arms' clip for what the weapon is doing: a new swing plays its clip (the combo step's, the charged strike's)
	/// from the start at the swing's rate, so its hit frames come as the blow lands, and the arms go back to the idle
	/// as the swing recovers; a charge plays its start, then holds; a charge let go too soon, its cancel.
	/// </summary>
	protected override void UpdateArms()
	{
		string now = ArmsClip;
		bool chargeClip = now is SurviveArms.Names.ChargeStart or SurviveArms.Names.ChargeLoop or SurviveArms.Names.ChargeHold;
		if ( swinging )
		{
			if ( armsSwing != swingNumber )
			{
				armsSwing = swingNumber;
				string clipName = strong ? SurviveArms.Names.Charged : $"combo{Math.Clamp( comboStep, 0, 2 ) + 1}";
				if ( !PlayArms( clipName, rate ) && strong ) PlayArms( SurviveArms.Names.Combo1, rate );
			}
			return;
		}
		if ( charging )
		{
			float strongRate = RateOf( Data?.Move( "STRONG_1" ) );
			if ( !chargeClip ) PlayArms( SurviveArms.Names.ChargeStart, strongRate );
			else if ( now == SurviveArms.Names.ChargeStart && ArmsClipDone && !PlayArms( SurviveArms.Names.ChargeHold, 1f, looping: true ) )
				PlayArms( SurviveArms.Names.ChargeLoop, 1f, looping: true );
			return;
		}
		if ( chargeClip )
		{
			if ( !PlayArms( SurviveArms.Names.ChargeCancel ) ) PlayArms( SurviveArms.Names.Idle, looping: true );
			return;
		}
		// A swing's clip runs on past its recovery (to a stance with the arms down): back to the idle there
		if ( now is SurviveArms.Names.Combo1 or SurviveArms.Names.Combo2 or SurviveArms.Names.Combo3 or SurviveArms.Names.Charged )
		{
			PlayArms( SurviveArms.Names.Idle, looping: true );
			return;
		}
		base.UpdateArms();
	}

	// In view without arms: at rest raised in the right hand; a swing winds up, cuts across and comes back; the charge draws back

	protected override global::Transform RestPose => Data?.Class switch
	{
		SurviveWeaponClass.Spear => new global::Transform( new Vector3( 10f, 6f, -12f ), Rotation.From( -8f, 4f, 0f ) ),
		SurviveWeaponClass.TwoHanded or SurviveWeaponClass.Hammer => new global::Transform( new Vector3( 16f, 7f, -14f ), Rotation.From( -55f, -10f, 20f ) ),
		_ => new global::Transform( new Vector3( 17f, 8f, -11f ), Rotation.From( -60f, -8f, 15f ) ),
	};

	protected override global::Transform Motion()
	{
		bool spear = Data?.Class == SurviveWeaponClass.Spear;
		if ( charging )
		{
			// Drawn back, trembling a little once full
			float t = Math.Clamp( chargeTime / 0.4f, 0f, 1f );
			float shake = chargeFull ? MathF.Sin( Time.Now * 40f ) * 0.3f : 0f;
			return spear
				? new global::Transform( new Vector3( -8f * t, 0f, 1f * t + shake ), Rotation.From( -4f * t, 0f, 0f ) )
				: new global::Transform( new Vector3( -4f * t, 2f * t, 4f * t + shake ), Rotation.From( -40f * t, -15f * t, 10f * t ) );
		}
		if ( !swinging ) return global::Transform.Zero;
		float time = swingTime;
		if ( time >= recoverEnd ) return global::Transform.Zero;
		// Phases: wind up (to the back pose), strike (to the follow-through), recover (back to rest)
		var (back, through) = Poses( spear, shape );
		if ( time < windEnd )
		{
			float t = Ease( time / MathF.Max( windEnd, 0.01f ) );
			return Lerp( global::Transform.Zero, back, t );
		}
		if ( time < strikeEnd )
		{
			float t = ( time - windEnd ) / MathF.Max( strikeEnd - windEnd, 0.01f );
			return Lerp( back, through, t * t * ( 3f - 2f * t ) );
		}
		return Lerp( through, global::Transform.Zero, Ease( ( time - strikeEnd ) / MathF.Max( recoverEnd - strikeEnd, 0.01f ) ) );
	}

	/// <summary>The wound-up and followed-through poses of a swing shape (0-2 the combo, 3 the charged strike).</summary>
	static (global::Transform Back, global::Transform Through) Poses( bool spear, int which )
	{
		if ( spear )
			return which switch
			{
				// Thrusts: drawn back, then driven out along the aim; the third a sweep
				2 => (new( new Vector3( -4f, 8f, 2f ), Rotation.From( 0f, -40f, 0f ) ), new( new Vector3( 10f, -14f, 2f ), Rotation.From( 0f, 55f, 0f ) )),
				3 => (new( new Vector3( -12f, 0f, 4f ), Rotation.From( -6f, 0f, 0f ) ), new( new Vector3( 26f, -4f, 6f ), Rotation.From( 4f, 0f, 0f ) )),
				_ => (new( new Vector3( -9f, 0f, 1f ), Rotation.From( -3f, 0f, 0f ) ), new( new Vector3( 20f, -4f, 5f ), Rotation.From( 3f, 0f, 0f ) )),
			};
		return which switch
		{
			// A forehand cut from the right shoulder down across, a backhand return, an overhead blow; the charged one bigger
			1 => (new( new Vector3( -2f, -14f, 4f ), Rotation.From( -20f, 50f, -60f ) ), new( new Vector3( 6f, 10f, -6f ), Rotation.From( 70f, -40f, -20f ) )),
			2 => (new( new Vector3( -4f, -4f, 10f ), Rotation.From( -55f, 0f, 0f ) ), new( new Vector3( 8f, -6f, -10f ), Rotation.From( 110f, 5f, 0f ) )),
			3 => (new( new Vector3( -6f, 0f, 12f ), Rotation.From( -70f, -10f, 20f ) ), new( new Vector3( 10f, -8f, -12f ), Rotation.From( 120f, 20f, 0f ) )),
			_ => (new( new Vector3( -3f, 4f, 6f ), Rotation.From( -40f, -35f, 40f ) ), new( new Vector3( 8f, -14f, -6f ), Rotation.From( 75f, 45f, 20f ) )),
		};
	}

	static float Ease( float t )
	{
		t = Math.Clamp( t, 0f, 1f );
		return t * t * ( 3f - 2f * t );
	}

	static global::Transform Lerp( global::Transform a, global::Transform b, float t ) =>
		new( Vector3.Lerp( a.Position, b.Position, t ), Rotation.Slerp( a.Rotation, b.Rotation, t ) );
}
