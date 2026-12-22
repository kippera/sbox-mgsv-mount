using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// A Survive bow in the player's hands (stage S5): held down, the primary button draws (over the length of the game's
/// draw clip); let go, the arrow flies (<see cref="SurviveProjectile"/>, drawn with the game's arrow model) at the
/// arrow's shell speed and falls at its gravity, and hits for the bow's attack × the arrow's share of it. A bow let go
/// before full draw sends the arrow slower and weaker (our choice: the game's partial draw isn't in its tables). The
/// next arrow can be drawn after the release clip. Arrows come from a shared reserve (ammo/survive_arrows.ammo). In
/// first person the survivor's arms play the bow's clips in step with the draw (drawn over the draw's time, held at
/// full draw, the release, the recovery), the bow in the left hand turned along the arrow, the nocked arrow and the
/// string's nock following the right hand back; without arms the bow is drawn on its own.
/// </summary>
[Title( "Survive Bow" ), Category( "Metal Gear Survive" ), Icon( "north_east" )]
public sealed class SurviveBow : SurviveHeldWeapon
{
	/// <summary>The arrow's model (a mount:// model built from the shell's .parts), and where its nock sits on the string.</summary>
	[Property, Group( "Survive" )] public string ArrowModel { get; set; }
	[Property, Group( "Survive" )] public Vector3 StringPoint { get; set; }

	/// <summary>The bow's model with its string's bone (first person with arms: the nock drawn back by the hand); none: the plain model, the string still.</summary>
	[Property, Group( "Survive" )] public string StringModel { get; set; }

	/// <summary>The effect at the string as it's loosed (the bow's "Attack": a puff).</summary>
	[Property, Group( "Survive" )] public string ReleaseEffect { get; set; }

	/// <summary>The least draw that looses an arrow, and the share of speed and damage of one loosed at that least draw.</summary>
	const float MinDraw = 0.2f, WeakestShot = 0.35f;

	/// <summary>How far back the string comes at full draw, engine units (inferred from the model's size).</summary>
	const float StringPull = 9f;

	/// <summary>With arms: the most the nock follows the hand back (a full draw is about 23 in), and how far off the arrow's line the hand may be (inches).</summary>
	const float MostDraw = 26f, StringReach = 6f;

	SkinnedModelRenderer stringRenderer;
	BoneCollection.Bone stringBone;
	bool armsRelease;

	bool drawing, drawnFull;
	// With arms: where the left hand holds the bow (its space)
	Vector3 gripInBow;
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
		armsRelease = true;
	}

	protected override void OnShootImpact( in ShotEffect shot ) { }

	/// <summary>A little closer while drawn.</summary>
	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( draw <= 0f ) return;
		view.FieldOfView = MathX.Lerp( view.FieldOfView, view.FieldOfView / 1.2f, draw );
	}

	// In view with arms: the bow on the left hand by its grip, turned along the arrow as the full draw holds it

	private protected override bool PlaceInHand( Resource.SurviveArmsLoader.Info info, Model model, out global::Transform inHand, out bool left )
	{
		left = true;
		var point = Resource.WeaponLoader.InfoOf( model )?.Points.TryGetValue( "left_hand", out var p ) == true ? p.Position : GripPoint;
		gripInBow = point;
		inHand = info.BowGrip.ToWorld( new global::Transform( -point ) );
		return true;
	}

	/// <summary>The bow with its string's bone, when that model builds and has the bone.</summary>
	protected override bool CreateHeldRenderer( GameObject weapon )
	{
		stringRenderer = null;
		stringBone = null;
		if ( string.IsNullOrEmpty( StringModel ) || Model.Load( StringModel ) is not { IsError: false } model ) return false;
		var bone = model.Bones?.AllBones?.FirstOrDefault( b => b.Name.EndsWith( SurviveArms.StringBone, StringComparison.OrdinalIgnoreCase ) );
		if ( bone is null ) return false;
		stringRenderer = weapon.AddComponent<SkinnedModelRenderer>();
		stringRenderer.Model = model;
		stringRenderer.UseAnimGraph = false;
		stringRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		stringBone = bone;
		return true;
	}

	/// <summary>
	/// The arms' clip for the draw: drawn over the draw's time (as <see cref="draw"/> grows), held at full draw, the
	/// release as the arrow goes and its recovery, the idle otherwise (and when let go too soon).
	/// </summary>
	protected override void UpdateArms()
	{
		string now = ArmsClip;
		if ( armsRelease )
		{
			armsRelease = false;
			PlayArms( SurviveArms.Names.BowRelease );
			return;
		}
		if ( drawing )
		{
			if ( now != SurviveArms.Names.BowDraw && now != SurviveArms.Names.BowHold )
			{
				float length = ArmsLength( SurviveArms.Names.BowDraw );
				PlayArms( SurviveArms.Names.BowDraw, length > 0f ? length / MathF.Max( DrawSeconds, 0.05f ) : 1f );
			}
			else if ( now == SurviveArms.Names.BowDraw && ArmsClipDone ) PlayArms( SurviveArms.Names.BowHold, looping: true );
			return;
		}
		if ( now == SurviveArms.Names.BowDraw || now == SurviveArms.Names.BowHold )
		{
			PlayArms( SurviveArms.Names.Idle, looping: true );
			return;
		}
		if ( now == SurviveArms.Names.BowRelease && ArmsClipDone )
		{
			if ( !PlayArms( SurviveArms.Names.BowRecover ) ) PlayArms( SurviveArms.Names.Idle, looping: true );
			return;
		}
		base.UpdateArms();
	}

	/// <summary>With arms: the nock (and the arrow on it) follows the right hand back along the arrow while drawing.</summary>
	protected override void OnWeaponPlaced()
	{
		var nock = StringPoint;
		bool onString = true;
		if ( TryGetArmsBone( PlayerArms.RightHand, out var hand ) && armsInfo is not null )
		{
			// The right hand's point in the bow's own space
			var grip = hand.ToWorld( armsInfo.RightPoint ).Position;
			var inBow = Inverse( viewWeapon.LocalTransform ).PointToWorld( grip );
			var rest = new System.Numerics.Vector3( StringPoint.x, StringPoint.y, StringPoint.z );
			var held = new System.Numerics.Vector3( inBow.x, inBow.y, inBow.z );
			var at = SurviveArms.Nock( rest, held, MostDraw, StringReach );
			nock = new Vector3( at.X, at.Y, at.Z );
			onString = SurviveArms.OnString( rest, held, MostDraw, StringReach );
		}
		if ( viewArrow.IsValid() )
		{
			// The arrow nocked once the hand is on the string (not before it gets there)
			viewArrow.Enabled = ( drawing || ArmsClip == SurviveArms.Names.BowHold ) && onString;
			viewArrow.LocalPosition = nock;
			// Past the riser's right side
			viewArrow.LocalRotation = armsInfo is not null ? Rotation.FromYaw( SurviveArms.ArrowYaw( new System.Numerics.Vector3( nock.x, nock.y, nock.z ), new System.Numerics.Vector3( gripInBow.x, gripInBow.y, gripInBow.z ) ) ) : Rotation.Identity;
		}
		if ( stringRenderer.IsValid() && stringBone is not null && TryGetModelSpace( stringRenderer, stringBone.Name, out var place ) )
			stringRenderer.SetBoneTransform( stringBone, place.WithPosition( nock ) );
	}

	// In view without arms: the bow upright in the left hand; drawing brings it to the middle with the arrow pulled back to the eye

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
