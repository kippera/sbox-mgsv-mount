using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Firing: bursts of hitscan rounds from his gun's muzzle (<see cref="Gun"/>, stage 5b; the rounds, spread and damage
/// are still placeholders until 5c brings the game's stats), spread wider with distance and against a crouched or moving
/// target, a tracer line, the gun's own flash and gunshot, and a gunshot every other NPC can hear. He holds fire when a
/// friend is in the way.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>Rounds per second within a burst (an assault rifle's ~600 rpm).</summary>
	const float RoundsPerSecond = 10f;

	/// <summary>Never fires beyond this, metres (stage 3c holds his ground and closes in past it).</summary>
	public const float FireRange = 60f;

	TimeUntil nextRound;
	int roundsLeft;

	/// <summary>What his rounds pass by: himself, and what he sits in.</summary>
	GameObject Own => IsSeated ? GameObject.Root : GameObject;

	/// <summary>Since nobody of his own stood in his line of fire (following somebody, he steps aside).</summary>
	internal TimeSince SinceLineClear { get; set; }

	/// <summary>
	/// Fires at <paramref name="target"/> when it's his turn: bursts of 3-6, a pause of 0.6-1.4 s between. False when he
	/// can't (out of range, out of view, a friend in the way); true while firing or between bursts.
	/// </summary>
	internal bool FireAt( GameObject target )
	{
		if ( !SoldierSettings.Shoot || !target.IsValid() || ActionPlaying || HoldsFire ) return false;
		var muzzle = Muzzle();
		var aim = CalculateAimPoint( target );
		if ( muzzle.Distance( aim ) > FireRange * SoldierSettings.Metre ) return false;

		// Fire discipline: not through a friend, and not at what he can't see
		if ( SquadFire.FriendInLine( this, muzzle, aim, Spread( muzzle.Distance( aim ), 1f ) ) ) return false;
		SinceLineClear = 0;
		var check = Scene.Trace.Ray( muzzle, aim ).IgnoreGameObjectHierarchy( Own ).Run();
		if ( check.Hit && ( !check.GameObject.IsValid() || check.GameObject.Root != target.Root ) ) { SquadFire.Release( this ); return false; }
		// ... and only two at a time on one target
		if ( !SquadFire.TryTakeToken( this, target ) ) return false;

		return Burst( muzzle, aim, target, 1f, 3, 6 );
	}

	/// <summary>
	/// Suppressing fire at where <paramref name="target"/> was last known (<paramref name="point"/>): wider, shorter
	/// bursts at chest height. Only if the shot would reach most of the way there (into the enemy's cover, not his own).
	/// </summary>
	internal bool SuppressAt( GameObject target, Vector3 point )
	{
		if ( !SoldierSettings.Shoot || ActionPlaying ) return false;
		var muzzle = Muzzle();
		var aim = point + Vector3.Up * 40f;
		float distance = muzzle.Distance( aim );
		if ( distance > FireRange * SoldierSettings.Metre ) return false;
		var check = Scene.Trace.Ray( muzzle, aim ).IgnoreGameObjectHierarchy( Own ).WithoutTags( "npc", "ragdoll", "trigger", "debris" ).Run();
		if ( check.Hit && check.Distance < distance * 0.7f ) return false;
		if ( SquadFire.FriendInLine( this, muzzle, aim, Spread( distance, 2f ) ) ) return false;
		if ( !target.IsValid() || !SquadFire.TryTakeToken( this, target ) ) return false;
		return Burst( muzzle, aim, target, 2f, 2, 4 );
	}

	bool Burst( Vector3 muzzle, Vector3 aim, GameObject target, float spreadScale, int least, int most )
	{
		if ( Magazine < 0 ) Magazine = Math.Max( 1, SoldierSettings.Magazine );
		if ( nextRound > 0 ) return true;
		if ( roundsLeft <= 0 )
		{
			roundsLeft = Game.Random.Int( least, most );
		}
		Round( muzzle, aim, target, spreadScale );
		roundsLeft--;
		nextRound = roundsLeft > 0 ? 1f / RoundsPerSecond : Game.Random.Float( 0.6f, 1.4f );
		if ( --Magazine <= 0 )
		{
			roundsLeft = 0;
			StartReload();
			// Seated, his reload isn't played: he pauses as long
			if ( IsSeated ) nextRound = ActionLength( FoxEngine.Formats.MotionRoles.Reload );
		}
		return true;
	}

	/// <summary>Degrees off: a steady base, wider with distance.</summary>
	static float Spread( float distance, float scale ) => ( 1.5f + distance / SoldierSettings.Metre * 0.06f ) * scale;

	/// <summary>Where his rounds leave: his gun's muzzle (stage 5b), or about where a rifle would be when he holds none.</summary>
	Vector3 Muzzle() => GunMuzzle( out var muzzle, out _ ) ? muzzle
		: WorldPosition + Vector3.Up * MathF.Max( EyeHeight - 10f, 30f ) + WorldRotation.Forward * 18f + WorldRotation.Right * 6f;

	void Round( Vector3 muzzle, Vector3 aim, GameObject target, float spreadScale )
	{
		float visibility = target.IsValid() && target.GetComponent<PlayerController>() is { } player ? FoxPerception.Visibility( player ) : 1f;
		// Narrower against someone hard to see
		float spread = Spread( muzzle.Distance( aim ), spreadScale ) * MathX.Lerp( 0.8f, 1.3f, Math.Clamp( visibility - 0.3f, 0, 1 ) );
		var direction = ( aim - muzzle ).Normal;
		var off = Rotation.From( Game.Random.Float( -spread, spread ), Game.Random.Float( -spread, spread ), 0 );
		direction = ( Rotation.LookAt( direction ) * off ).Forward;
		var end = muzzle + direction * FireRange * SoldierSettings.Metre * 1.2f;

		// As the sandbox's guns trace: past movement hulls, onto hitboxes (where a body was hit, flesh or armour)
		var trace = Scene.Trace.Ray( muzzle, end ).IgnoreGameObjectHierarchy( Own ).WithoutTags( "playercontroller", "trigger", "playerclip" ).UseHitboxes().Run();
		if ( trace.Hit ) end = trace.HitPosition;
		DebugOverlay.Line( muzzle, end, new Color( 1f, 0.85f, 0.4f, 0.9f ), 0.05f, default, false );
		// His gun's own flash and gunshot where the round leaves, and a ricochet off metal
		GunFired( muzzle, direction );
		Effects.MgsvEffects.RicochetIfMetal( trace );
		if ( SoldierArms.IsSuppressed( gunSound ) ) FoxPerception.Gunshot( Scene, WorldPosition, GameObject, suppressed: true );
		else EmitStimulus( StimulusKinds.Gunshot, 3000f, 1.5f );

		if ( !trace.Hit || !trace.GameObject.IsValid() ) return;
		var damageable = trace.GameObject.GetComponentInParent<Component.IDamageable>();
		if ( damageable is null ) return;
		var tags = new TagSet();
		tags.Add( "bullet" );
		if ( trace.Hitbox?.Tags is { } hitboxTags ) tags.Add( hitboxTags );
		var hit = new DamageInfo( SoldierSettings.Damage, GameObject, null )
		{
			Origin = muzzle,
			Position = trace.HitPosition,
			Normal = trace.Normal,
			Shape = trace.Shape,
			Hitbox = trace.Hitbox,
			Tags = tags,
			Impulse = direction * 2000f,
		};
		if ( !damageable.OnTraceAttack( hit ) ) damageable.OnDamage( hit );
	}
}
