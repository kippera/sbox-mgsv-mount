using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// A Survive bow in the player's hands (stage S5): held down, the primary button draws (over the length of the game's
/// draw clip); let go, the arrow flies (<see cref="SurviveProjectile"/>, drawn with the game's arrow model) at the
/// arrow's shell speed and falls at its gravity, and hits for the bow's attack × the arrow's share of it. A bow let go
/// before full draw sends the arrow slower and weaker (our choice: the game's partial draw isn't in its tables). The
/// next arrow can be drawn after the release clip. Arrows come from a shared reserve (ammo/survive_arrows.ammo).
/// </summary>
[Title( "Survive Bow" ), Category( "Metal Gear Survive" ), Icon( "north_east" )]
public sealed class SurviveBow : SurviveHeldWeapon
{
	/// <summary>The arrow's model (a mount:// model built from the shell's .parts), and where its nock sits on the string.</summary>
	[Property, Group( "Survive" )] public string ArrowModel { get; set; }
	[Property, Group( "Survive" )] public Vector3 StringPoint { get; set; }

	/// <summary>The effect at the string as it's loosed (the bow's "Attack": a puff).</summary>
	[Property, Group( "Survive" )] public string ReleaseEffect { get; set; }

	/// <summary>The least draw that looses an arrow, and the share of speed and damage of one loosed at that least draw.</summary>
	const float MinDraw = 0.2f, WeakestShot = 0.35f;

	/// <summary>How far back the string comes at full draw, engine units (inferred from the model's size).</summary>
	const float StringPull = 9f;

	bool drawing, drawnFull;
	TimeSince drawTime;
	float draw, loosed;

	uint drawSound, fullSound, fireSound, hitSound, missSound;
	GameObject viewArrow;

	SurviveAmmo Arrow => Data?.Ammo.FirstOrDefault();

	float DrawSeconds => SurviveWeaponClips.Bow.Draw?.Seconds ?? 1.1f;

	protected override IEnumerable<uint> Sounds
	{
		get
		{
			ResolveSounds();
			return base.Sounds.Concat( new[] { drawSound, fullSound, fireSound, hitSound, missSound } );
		}
	}

	protected override IEnumerable<string> EffectNames => base.EffectNames.Append( ReleaseEffect );

	void ResolveSounds()
	{
		if ( drawSound == 0 ) drawSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.BowDraw );
		if ( fullSound == 0 ) fullSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.BowFull );
		if ( fireSound == 0 ) fireSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.BowFire );
		if ( hitSound == 0 ) hitSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.ArrowHit );
		if ( missSound == 0 ) missSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.ArrowMiss );
	}

	// The primary button is read in Think: held draws, let go looses (through FirePrimary, for its ammo and cooldown)
	protected override bool WantsPrimaryAttack() => false;
	protected override bool WantsSecondaryAttack() => false;
	protected override bool WantsReload() => false;

	protected override void Think()
	{
		base.Think();
		if ( !drawing && Input.Pressed( "attack1" ) && NextPrimaryFire <= 0 && HasPrimaryAmmo() )
		{
			drawing = true;
			drawnFull = false;
			drawTime = 0;
			ResolveSounds();
			PlayForAll( drawSound, 0.8f );
		}
		if ( !drawing ) return;
		draw = Math.Clamp( drawTime / DrawSeconds, 0f, 1f );
		if ( !drawnFull && draw >= 1f )
		{
			drawnFull = true;
			PlayForAll( fullSound, 0.8f );
		}
		if ( Input.Down( "attack1" ) ) return;
		drawing = false;
		if ( draw >= MinDraw )
		{
			loosed = draw;
			FirePrimary();
		}
		draw = 0f;
	}

	protected override void ResetAction()
	{
		drawing = false;
		drawnFull = false;
		draw = 0f;
	}

	/// <summary>Looses the arrow: from just ahead of the eye toward what the crosshair is on.</summary>
	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		var ray = EyeAimRay;
		var tr = Scene.Trace.Ray( ray, 200f * SoldierSettings.Metre )
			.IgnoreGameObjectHierarchy( ( Owner?.GameObject ?? GameObject ).Root )
			.WithoutTags( "trigger", "playerclip" )
			.Run();
		ShootEffects( new ShotEffect( default, false, Vector3.Zero, null, null ) );
		var origin = ray.Position + ray.Forward * 12f;
		var direction = ( tr.EndPosition - origin ).Normal;
		if ( direction.IsNearZeroLength || Vector3.Dot( direction, ray.Forward ) < 0.5f ) direction = ray.Forward;
		Loose( origin, direction, loosed );
		// The next arrow after the release clip
		SetNextPrimaryFire( SurviveWeaponClips.Bow.Release?.Seconds ?? 0.6f );
	}

	/// <summary>Host: the arrow flies, as fast and hard as the draw.</summary>
	[Rpc.Host]
	void Loose( Vector3 origin, Vector3 direction, float drawn )
	{
		if ( Owner is { } holder && holder.GameObject.IsValid() && holder.GameObject.WorldPosition.Distance( origin ) > 200f ) return;
		if ( Data is not { } data || Arrow is not { } arrow ) return;
		ResolveSounds();
		float power = MathX.Lerp( WeakestShot, 1f, Math.Clamp( ( drawn - MinDraw ) / ( 1f - MinDraw ), 0f, 1f ) );
		float speed = ( arrow.ShellSpeed > 0f ? arrow.ShellSpeed : arrow.Speed > 0f ? arrow.Speed : 60f ) * SoldierSettings.Metre * power;
		float damage = SandboxDamage( data.RoundDamage( arrow ) ) * power;
		var attacker = Attacker;
		var weapon = GameObject;
		SurviveProjectile.Launch( ArrowModel, origin, direction.Normal * speed, round =>
		{
			round.Gravity = ( arrow.ShellGravity > 0f ? arrow.ShellGravity : 9.8f ) * SoldierSettings.Metre;
			round.Damage = damage;
			round.Force = Math.Clamp( ( arrow.Damage?.Impact ?? 1200f ) * 0.2f * power, 50f, 1000f );
			round.DamageTags = "ssd_arrow bullet";
			round.HitSound = hitSound;
			round.MissSound = missSound;
			round.StickSeconds = 10f;
			round.Attacker = attacker;
			round.Weapon = weapon;
		} );
	}

	/// <summary>Every machine: the bow's release sound and puff.</summary>
	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents || Application.IsDedicatedServer ) return;
		ResolveSounds();
		SurviveWeaponSounds.Play( fireSound, PointOnShown( StringPoint ), 0.9f );
		PlayOnWeapon( ReleaseEffect, StringPoint );
	}

	protected override void OnShootImpact( in ShotEffect shot ) { }

	/// <summary>A little closer while drawn.</summary>
	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( draw <= 0f ) return;
		view.FieldOfView = MathX.Lerp( view.FieldOfView, view.FieldOfView / 1.2f, draw );
	}

	// In view: the bow upright in the left hand; drawing brings it to the middle with the arrow pulled back to the eye

	protected override global::Transform RestPose => new( new Vector3( 20f, -5f, -7f ), Rotation.From( 0f, 0f, -12f ) );

	protected override global::Transform Motion()
	{
		float t = draw * draw * ( 3f - 2f * draw );
		if ( viewArrow.IsValid() )
		{
			viewArrow.Enabled = HasPrimaryAmmo() && NextPrimaryFire <= 0 || drawing;
			viewArrow.LocalPosition = StringPoint + new Vector3( -StringPull * t, 0f, 0f );
		}
		float since = TimeSinceShoot;
		float kick = since < 0.25f ? 1f - since / 0.25f : 0f;
		return new global::Transform( new Vector3( -2f * t - 1.5f * kick, 4.5f * t, 3.5f * t ), Rotation.From( -2f * kick, 0f, 12f * t ) );
	}

	protected override void OnViewModelCreated( GameObject weapon )
	{
		if ( string.IsNullOrEmpty( ArrowModel ) || Model.Load( ArrowModel ) is not { IsError: false } model ) return;
		viewArrow = new GameObject( weapon, true, "arrow" );
		viewArrow.LocalPosition = StringPoint;
		var renderer = viewArrow.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
	}
}
