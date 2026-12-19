using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Firing, as a placeholder until Stage 5 brings the game's weapons: bursts of hitscan rounds from about where his
/// rifle is, spread wider with distance and against a crouched or moving target, a tracer line, and a gunshot every
/// other NPC can hear. He holds fire when a friend is in the way.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>Rounds per second within a burst (an assault rifle's ~600 rpm).</summary>
	const float RoundsPerSecond = 10f;

	/// <summary>Never fires beyond this, metres (stage 3c holds his ground and closes in past it).</summary>
	public const float FireRange = 60f;

	TimeUntil nextRound;
	int roundsLeft;

	/// <summary>
	/// Fires at <paramref name="target"/> when it's his turn: bursts of 3-6, a pause of 0.6-1.4 s between. False when he
	/// can't (out of range, out of view, a friend in the way); true while firing or between bursts.
	/// </summary>
	internal bool FireAt( GameObject target )
	{
		if ( !SoldierSettings.Shoot || !target.IsValid() ) return false;
		var muzzle = Muzzle();
		var aim = CalculateAimPoint( target );
		if ( muzzle.Distance( aim ) > FireRange * SoldierSettings.Metre ) return false;

		// Fire discipline: not through a friend, and not at what he can't see
		var check = Scene.Trace.Ray( muzzle, aim ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( check.Hit && ( !check.GameObject.IsValid() || check.GameObject.Root != target.Root ) ) return false;

		if ( nextRound > 0 ) return true;
		if ( roundsLeft <= 0 )
		{
			roundsLeft = Game.Random.Int( 3, 6 );
		}
		Round( muzzle, aim, target );
		roundsLeft--;
		nextRound = roundsLeft > 0 ? 1f / RoundsPerSecond : Game.Random.Float( 0.6f, 1.4f );
		return true;
	}

	Vector3 Muzzle() => WorldPosition + Vector3.Up * MathF.Max( EyeHeight - 10f, 30f ) + WorldRotation.Forward * 18f + WorldRotation.Right * 6f;

	void Round( Vector3 muzzle, Vector3 aim, GameObject target )
	{
		float metres = muzzle.Distance( aim ) / SoldierSettings.Metre;
		float visibility = target.GetComponent<PlayerController>() is { } player ? FoxPerception.Visibility( player ) : 1f;
		// Degrees off: a steady base, wider with distance, narrower against someone hard to see
		float spread = ( 1.5f + metres * 0.06f ) * MathX.Lerp( 0.8f, 1.3f, Math.Clamp( visibility - 0.3f, 0, 1 ) );
		var direction = ( aim - muzzle ).Normal;
		var off = Rotation.From( Game.Random.Float( -spread, spread ), Game.Random.Float( -spread, spread ), 0 );
		direction = ( Rotation.LookAt( direction ) * off ).Forward;
		var end = muzzle + direction * FireRange * SoldierSettings.Metre * 1.2f;

		var trace = Scene.Trace.Ray( muzzle, end ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().Run();
		if ( trace.Hit ) end = trace.HitPosition;
		DebugOverlay.Line( muzzle, end, new Color( 1f, 0.85f, 0.4f, 0.9f ), 0.05f, default, false );
		EmitStimulus( StimulusKinds.Gunshot, 3000f, 1.5f );

		if ( !trace.Hit || !trace.GameObject.IsValid() ) return;
		var damageable = trace.GameObject.GetComponentInParent<Component.IDamageable>();
		if ( damageable is null ) return;
		var hit = new DamageInfo( SoldierSettings.Damage, GameObject, null )
		{
			Origin = muzzle,
			Position = trace.HitPosition,
			Normal = trace.Normal,
			Shape = trace.Shape,
		};
		damageable.OnDamage( hit );
	}
}
