using FoxEngine.Effects;
using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// A Survive gun in the player's hands (stage S5): the engine's weapon with the game's numbers (rate, trigger,
/// magazine, wobble as spread, the round's damage and its fall-off with distance; set by
/// <see cref="Resource.SurviveWeaponRegistry"/> from <see cref="SurviveWeapons"/>). Bullets and shotgun pellets are the
/// engine's networked shots through hitboxes (weak points count); a grenade launcher's or missile launcher's shell
/// and the slingshot's stone fly as <see cref="SurviveProjectile"/>s. It plays the game's player fire sound
/// (sfx_w_p_&lt;code&gt;_active) and the weapon's own muzzle flash, and the secondary button raises it to the eye (a
/// sniper rifle zooms). In first person the survivor's arms hold it, playing the player gun clips Survive ships for its
/// family (The Phantom Pain's, the slingshot's own: the aim, the shot, the reload fitted to the reload time), raised
/// to the eye by moving the arms; its moving parts and magazine stay still. Without arms its own model shows alone.
/// (The MGSV gun's machinery is The Phantom Pain's: its sounds, flashes and HUD come from that mount.)
/// </summary>
[Title( "Survive Gun" ), Category( "Metal Gear Survive" ), Icon( "gps_fixed" )]
public sealed class SurviveGun : SurviveHeldWeapon
{
	/// <summary>Its muzzle flash (a .vfx name), and its launcher back blast and where it leaves the model.</summary>
	[Property, Group( "Survive" )] public string Flash { get; set; }
	[Property, Group( "Survive" )] public string BackFire { get; set; }
	[Property, Group( "Survive" )] public Vector3 BackFirePoint { get; set; }

	/// <summary>Pellets a shot (a shotgun's spread), and their cone (degrees).</summary>
	[Property, Group( "Survive" )] public int Pellets { get; set; } = 1;
	[Property, Group( "Survive" )] public float PelletCone { get; set; }

	/// <summary>The zoom raised to the eye (a sniper rifle's scope; 1.25 the rest).</summary>
	[Property, Group( "Survive" )] public float Zoom { get; set; } = 1.25f;

	/// <summary>A shell or stone launched rather than a bullet: its model, speed (m/s), fall (m/s²), burst radius (m), effects.</summary>
	[Property, Group( "Survive Round" )] public bool Launches { get; set; }
	[Property, Group( "Survive Round" )] public string RoundModel { get; set; }
	[Property, Group( "Survive Round" )] public float RoundSpeed { get; set; }
	[Property, Group( "Survive Round" )] public float RoundGravity { get; set; }
	[Property, Group( "Survive Round" )] public float BlastMetres { get; set; }
	[Property, Group( "Survive Round" )] public string RoundBlast { get; set; }
	[Property, Group( "Survive Round" )] public string RoundTrail { get; set; }
	[Property, Group( "Survive Round" )] public float RoundMaxMetres { get; set; }

	[ConVar( "survive_gun_volume", Help = "Volume of the MGS Survive player guns' shots (0-1)" )]
	public static float Volume { get; set; } = 0.9f;

	/// <summary>Where the gun sits in view (forward, right, up from the eye), at the hip and raised to the eye (as the MGSV guns).</summary>
	static readonly Vector3 HipOffset = new( 16f, 7f, -8f ), EyeOffset = new( 12f, 0f, -3.2f );

	/// <summary>The farthest a bullet goes, metres.</summary>
	const float RangeMetres = 400f;

	float raise;
	bool wasReloading;
	uint fireSound, reloadSound;

	protected override IEnumerable<uint> Sounds
	{
		get
		{
			ResolveSounds();
			return base.Sounds.Concat( new[] { fireSound, reloadSound } );
		}
	}

	protected override IEnumerable<string> EffectNames => base.EffectNames.Concat( new[] { Flash, BackFire, RoundTrail } );

	void ResolveSounds()
	{
		if ( Data is not { } data ) return;
		if ( fireSound == 0 ) fireSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.Fire( data.SoundCode ) );
		if ( reloadSound == 0 ) reloadSound = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.Reload( data.SoundCode ) );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsReloading != wasReloading )
		{
			wasReloading = IsReloading;
			ResolveSounds();
			if ( IsReloading ) SurviveWeaponSounds.Play( reloadSound, WorldPosition, 0.7f );
		}
		if ( IsProxy ) return;
		bool aiming = IsHeld && Input.Down( "attack2" ) && !IsReloading;
		raise = MathX.Approach( raise, aiming ? 1f : 0f, Time.Delta * 6f );
	}

	protected override bool WantsSecondaryAttack() => false;

	protected override void ResetAction() => raise = 0f;

	// With arms: the gun on the right hand as the clips have it; raised, the arms move it from rest to under the eye

	bool armsFire, armsReloading, armsEmpty;

	private protected override bool PlaceInHand( Resource.SurviveArmsLoader.Info info, Model model, out global::Transform inHand, out bool left )
	{
		left = false;
		inHand = info.GunInHand;
		return info.Lengths.ContainsKey( SurviveArms.Names.Idle ) && info.RestingGun.Rotation.Forward.x > 0.5f;
	}

	/// <summary>A bolt worked by the right hand: the gun stays with the left (the clip's own move off the hand, by frame).</summary>
	protected override void OnWeaponPlaced()
	{
		if ( armsInfo is null || !viewWeapon.IsValid() || ArmsClip is not { } clip || !armsInfo.GunShifts.TryGetValue( clip, out var shifts ) || shifts.Length == 0 ) return;
		int frame = Math.Clamp( (int)( viewArms.Sequence.Time * 60f ), 0, shifts.Length - 1 );
		viewWeapon.LocalTransform = viewWeapon.LocalTransform.ToWorld( shifts[frame] );
	}

	protected override global::Transform ArmsShift()
	{
		float t = raise * raise * ( 3f - 2f * raise );
		var resting = armsInfo?.RestingGun ?? global::Transform.Zero;
		var aim = new global::Transform( new Vector3( MathF.Max( resting.Position.x, 4f ), 0f, EyeOffset.z ) );
		var turn = aim.Rotation * resting.Rotation.Inverse;
		var shift = aim.Position - turn * resting.Position;
		float since = TimeSinceShoot;
		float kick = since < 0.12f ? 1f - since / 0.12f : 0f;
		return new global::Transform( Vector3.Lerp( Vector3.Zero, shift, t ) + new Vector3( -1.2f * kick, 0f, 0.2f * kick ),
			Rotation.Slerp( Rotation.Identity, turn, t ) * Rotation.From( -1.5f * kick, 0f, 0f ) );
	}

	/// <summary>The arms' clip: the shot as it's fired (hurried when the next comes sooner), the reload (from empty, its own) fitted to the reload time.</summary>
	protected override void UpdateArms()
	{
		if ( IsReloading && !armsReloading )
		{
			string clip = armsEmpty && HasArmsClip( GunMotion.ReloadEmpty ) ? GunMotion.ReloadEmpty : Resource.PlayerArmsLoader.Reload;
			float length = ArmsLength( clip );
			PlayArms( clip, length > 0f && ReloadTime > 0f ? length / ReloadTime : 1f );
		}
		if ( !IsReloading ) armsEmpty = Clip1 == 0;
		bool reloadClip = ArmsClip is Resource.PlayerArmsLoader.Reload or GunMotion.ReloadEmpty;
		if ( armsReloading && !IsReloading && reloadClip ) PlayArms( SurviveArms.Names.Idle, looping: true );
		armsReloading = IsReloading;
		if ( armsFire && !IsReloading )
		{
			float length = ArmsLength( Resource.PlayerArmsLoader.Fire );
			float next = MathF.Max( PrimaryDelay, 0.03f );
			PlayArms( Resource.PlayerArmsLoader.Fire, length > next ? length / next : 1f );
		}
		armsFire = false;
		base.UpdateArms();
	}

	/// <summary>
	/// Every machine: its round's burst may be broadcast here (the host sends it by name; each machine plays only the
	/// names it knows; the prefab's loader, which allows it first, runs only where the prefab is loaded, so a client
	/// seeing someone else's launcher wouldn't know it).
	/// </summary>
	protected override void OnAwake()
	{
		base.OnAwake();
		if ( Launches && !string.IsNullOrEmpty( RoundBlast ) ) SurviveEffects.Allow( new[] { RoundBlast } );
	}

	/// <summary>
	/// A shot: each pellet traced from the eye within the spread, its damage a share of the round's (the pellets of one shot together deal the round's), over the sandbox's scale and
	/// fallen off with its distance as the game's bullet row says; a launcher's round flies instead.
	/// </summary>
	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		if ( Data is not { } data ) return;
		var ammo = data.Ammo.FirstOrDefault();
		var ray = AimRay;
		if ( Launches )
		{
			ray = EyeAimRay;
			var tr = Scene.Trace.Ray( ray, 300f * SoldierSettings.Metre )
				.IgnoreGameObjectHierarchy( ( Owner?.GameObject ?? GameObject ).Root )
				.WithoutTags( "trigger", "playerclip" )
				.Run();
			ShootEffects( new ShotEffect( default, false, Vector3.Zero, null, null ) );
			TimeSinceShoot = 0;
			var origin = ray.Position + ray.Forward * 24f;
			var direction = ( tr.EndPosition - origin ).Normal;
			if ( direction.IsNearZeroLength || Vector3.Dot( direction, ray.Forward ) < 0.5f ) direction = ray.Forward;
			Launch( origin, direction );
			return;
		}
		var spread = CurrentSpread;
		float damage = SandboxDamage( data.RoundDamage( ammo ) );
		float force = Math.Clamp( ( ammo?.Damage?.Impact ?? data.Attack?.Impact ?? 1000f ) * 0.3f, 50f, 2000f );
		var tags = new TagSet();
		tags.Add( "bullet" );
		tags.Add( "ssd_bullet" );
		int count = Math.Clamp( Pellets, 1, 16 );
		var volley = new ShotEffect[count];
		for ( int i = 0; i < count; i++ )
		{
			var angles = new Vector2( Game.Random.Float( -1f, 1f ) * spread.x, Game.Random.Float( -1f, 1f ) * spread.y ) * 0.5f;
			if ( count > 1 ) angles += new Vector2( Game.Random.Float( -1f, 1f ), Game.Random.Float( -1f, 1f ) ) * PelletCone;
			var way = ( Rotation.LookAt( ray.Forward ) * Rotation.From( angles.y, angles.x, 0f ) ).Forward;
			var tr = BulletTrace( new Ray( ray.Position, way ), RangeMetres * SoldierSettings.Metre, 0.5f ).Run();
			float metres = tr.Distance / SoldierSettings.Metre;
			if ( tr.Hit ) ShootBullet( tr, damage / count * ( ammo?.FalloffAt( metres ) ?? 1f ), force / count, tags, hitboxTags: true );
			volley[i] = new ShotEffect( tr.EndPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, NoEvents: i > 0 );
		}
		TimeSinceShoot = 0;
		ShootEffects( volley );
	}

	/// <summary>Host: a launcher's round leaves.</summary>
	[Rpc.Host]
	void Launch( Vector3 origin, Vector3 direction )
	{
		if ( Owner is { } holder && holder.GameObject.IsValid() && holder.GameObject.WorldPosition.Distance( origin ) > 200f ) return;
		if ( Data is not { } data ) return;
		var ammo = data.Ammo.FirstOrDefault();
		float speed = MathF.Max( RoundSpeed, 5f ) * SoldierSettings.Metre;
		float damage = SandboxDamage( data.RoundDamage( ammo ) );
		bool blast = BlastMetres > 0f;
		var attacker = Attacker;
		var weapon = GameObject;
		uint thud = SurviveWeaponSounds.Find( SurviveWeaponSoundNames.ArrowMiss );
		SurviveProjectile.Launch( RoundModel, origin, direction.Normal * speed, round =>
		{
			round.Gravity = RoundGravity * SoldierSettings.Metre;
			round.Damage = blast ? 0f : damage;
			round.Force = Math.Clamp( ( data.Attack?.Impact ?? ammo?.Damage?.Impact ?? 1000f ) * 0.3f, 50f, 2000f );
			round.DamageTags = blast ? "explosion" : "ssd_bullet";
			round.BlastRadius = BlastMetres * SoldierSettings.Metre;
			round.BlastDamage = blast ? damage : 0f;
			round.BlastEffect = RoundBlast;
			round.TrailEffect = RoundTrail;
			round.MaxDistance = RoundMaxMetres * SoldierSettings.Metre;
			round.MissSound = blast ? 0u : thud;
			round.Attacker = attacker;
			round.Weapon = weapon;
		} );
	}

	/// <summary>Every machine: the engine's shot (impact, tracer), the muzzle flash, a launcher's back blast, the game's fire sound.</summary>
	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents || Application.IsDedicatedServer ) return;
		ResolveSounds();
		var muzzle = GetMuzzleTransform();
		var direction = FirstPerson && Holder is PlayerController pc ? pc.EyeAngles.Forward : muzzle.Rotation.Forward;
		if ( !string.IsNullOrEmpty( Flash ) ) SurviveEffects.Play( Flash, muzzle.Position, Rotation.LookAt( direction ) );
		if ( !string.IsNullOrEmpty( BackFire ) && Shown is { } shown )
			SurviveEffects.Play( BackFire, shown.WorldTransform.PointToWorld( BackFirePoint ), Rotation.LookAt( -direction ) );
		SurviveWeaponSounds.Play( fireSound, muzzle.Position, Volume );
		armsFire = true;
	}

	/// <summary>Raised to the eye: a little closer; a sniper rifle through its zoom.</summary>
	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( raise <= 0f ) return;
		float t = raise * raise * ( 3f - 2f * raise );
		view.FieldOfView = MathX.Lerp( view.FieldOfView, view.FieldOfView / MathF.Max( Zoom, 1f ), t );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( raise > 0.3f && Zoom <= 2f ) return;
		base.DrawCrosshair( painter, center );
	}

	// In view: at the hip, raised toward the eye, kicked back by each shot, dipped while reloading

	protected override global::Transform RestPose => new( HipOffset );

	protected override bool ViewVisible => !( Zoom > 2f && raise > 0.95f );

	protected override float SwayDamping => MathX.Lerp( 1f, 0.12f, raise );

	protected override global::Transform Motion()
	{
		float t = raise * raise * ( 3f - 2f * raise );
		var aim = Vector3.Lerp( Vector3.Zero, EyeOffset - HipOffset, t );
		float since = TimeSinceShoot;
		float kick = since < 0.12f ? 1f - since / 0.12f : 0f;
		float reload = IsReloading ? 1f : 0f;
		reloadDip = MathX.Approach( reloadDip, reload, Time.Delta * 5f );
		var position = aim + new Vector3( -1.6f * kick, 0f, 0.25f * kick - 5f * reloadDip );
		var rotation = Rotation.From( -2.5f * kick + 25f * reloadDip, 0f, -20f * reloadDip );
		return new global::Transform( position, rotation );
	}

	float reloadDip;
}
