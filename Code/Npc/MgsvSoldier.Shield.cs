using FoxEngine.Formats;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>
/// A soldier with a riot shield. Calm, it hangs on his back (and stops what comes from there); alert, he holds it up in
/// front and walks at whoever he has seen with his gun beside it. What hits it does him nothing, until enough of it in
/// quick succession, one heavy round or a blast knocks it aside and leaves him open. Close up he strikes with it.
/// Round the side, over his legs and from behind he is like any other.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>The hitbox tag of his shield.</summary>
	internal const string ShieldTag = "shield";

	GameObject shieldBlock;
	float shieldStrain;
	TimeSince sinceStrain;
	bool shieldHeavyHit;

	/// <summary>A hitbox of its size on the shield itself, his own (every machine: whoever shoots traces at home).</summary>
	void MakeShieldBlock( Model model )
	{
		shieldBlock = new GameObject( false, "shield block" );
		shieldBlock.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		shieldBlock.SetParent( GameObject, false );
		var box = shieldBlock.AddComponent<ManualHitbox>();
		box.Target = GameObject;
		box.Shape = ManualHitbox.HitboxShape.Box;
		// (the middle and the whole size)
		box.CenterA = model.Bounds.Center;
		box.CenterB = Vector3.Max( model.Bounds.Size, 2f );
		box.HitboxTags.Add( ShieldTag );
		shieldBlock.Enabled = true;
	}

	void UpdateShieldBlock()
	{
		if ( !shieldBlock.IsValid() ) return;
		bool on = !IsSeated && Health > 0;
		if ( shieldBlock.Enabled != on ) shieldBlock.Enabled = on;
		// Where nothing is drawn nothing else moves it
		if ( on && Application.IsDedicatedServer ) PlaceHeavy();
	}

	/// <summary>Host: a round on his shield.</summary>
	void TakeOnShield( in DamageInfo hit )
	{
		shieldStrain = MathF.Max( 0f, shieldStrain - sinceStrain * 60f ) + hit.Damage;
		sinceStrain = 0;
		if ( hit.Damage >= SoldierSettings.ArmourPierce ) shieldHeavyHit = true;
		deflected++;
		hit.Damage = 0;
		var back = hit.Origin - hit.Position;
		Effects.MgsvEffects.Broadcast( Effects.MgsvEffects.Ricochet, hit.Position, Rotation.LookAt( back.IsNearZeroLength ? WorldRotation.Forward : back ) );
	}

	/// <summary>His shield is up between him and <paramref name="from"/>.</summary>
	bool ShieldFaces( Vector3 from ) => ShieldInHand && reactionPlaying != MotionRoles.ShieldStagger
		&& Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), ( from - WorldPosition ).WithZ( 0 ) ) < 65f;

	/// <summary>Host, after a hit with the shield up: knocked aside if that was too much for it. True when there is nothing more to show.</summary>
	bool MindShield( bool hurt )
	{
		if ( shieldHeavyHit || shieldStrain >= MathF.Max( SoldierSettings.ShieldBreak, 1f ) )
		{
			shieldHeavyHit = false;
			shieldStrain = 0;
			if ( reactionPlaying is not (MotionRoles.ShieldStagger or MotionRoles.ShieldRecover) )
			{
				Grunt( false );
				Start( (MotionRoles.ShieldStagger, 0f), (MotionRoles.ShieldRecover, 0f) );
			}
			return true;
		}
		// Open already: another hit doesn't put him back on his guard
		return !hurt || reactionPlaying is MotionRoles.ShieldStagger;
	}

	// The blow ---------------------------------------------------------------------------------------------------------

	GameObject bashing;
	TimeUntil nextBash;

	/// <summary>How near he strikes with it, and how far it reaches, metres.</summary>
	const float BashNear = 1.6f, BashReach = 2.1f;

	/// <summary>Host: strikes at <paramref name="target"/> with the shield.</summary>
	internal void Bash( GameObject target )
	{
		bashing = target;
		nextBash = Game.Random.Float( 2.5f, 4f );
		Start( (MotionRoles.ShieldBash, 0f) );
	}

	/// <summary>Host: near enough to strike, and ready to.</summary>
	internal bool CanBash( GameObject target ) => ShieldInHand && !HandsFull && nextBash <= 0 && target.IsValid()
		&& target.WorldPosition.Distance( WorldPosition ) < BashNear * SoldierSettings.Metre
		&& Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), ( target.WorldPosition - WorldPosition ).WithZ( 0 ) ) < 50f;

	void UpdateBash()
	{
		if ( bashing is null ) return;
		if ( reactionPlaying != MotionRoles.ShieldBash || !bashing.IsValid() ) { bashing = null; return; }
		var to = ( bashing.WorldPosition - WorldPosition ).WithZ( 0 );
		if ( inReaction < MotionRoles.BashContact )
		{
			if ( to.Length > 1f ) WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( to.Normal ), MathF.Min( 1f, Time.Delta * 8f ) );
			return;
		}
		var who = bashing;
		bashing = null;
		if ( to.Length > BashReach * SoldierSettings.Metre || Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), to ) > 55f
			|| !FoxPerception.CanSee( this, EyePosition, CalculateAimPoint( who ), who ) ) return;
		var tags = new TagSet();
		tags.Add( "melee" );
		who.GetComponentInParent<Component.IDamageable>()?.OnDamage( new DamageInfo( SoldierSettings.ShieldBash, GameObject, null )
		{
			Origin = EyePosition, Position = CalculateAimPoint( who ), Tags = tags, Impulse = to.Normal * 20000f,
		} );
		if ( who.GetComponentInParent<PlayerController>() is { } player ) Shove( player, to.Normal * 260f + Vector3.Up * 130f );
	}

	/// <summary>Pushes a player back, on their own machine.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Shove( PlayerController player, Vector3 velocity )
	{
		if ( !player.IsValid() || player.IsProxy || !player.Body.IsValid() ) return;
		player.PreventGrounding( 0.2f );
		player.Body.Velocity = velocity;
	}

	/// <summary>With his shield, and somebody in sight: on towards them. Null: as any soldier.</summary>
	BaseSchedule SelectShield()
	{
		if ( !HasShield || Awareness != SoldierAwareness.Spotted || !SpottedTarget.IsValid() || Following ) return null;
		SquadFire.Release( this );
		SquadSystem.ReleaseClaim( this );
		return GetSchedule<SoldierShieldSchedule>();
	}
}

/// <summary>Behind his shield: walks at his enemy, firing past it, and strikes when he gets there.</summary>
public sealed class SoldierShieldSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		Npc.Movement?.Stop();
		AddTask( new SoldierShieldTask() );
	}
}

public sealed class SoldierShieldTask : BaseTask
{
	/// <summary>He stops this near to them, goes on again when they are this far, and hurries from further than that, metres.</summary>
	const float Near = 1.2f, Far = 2f, Hurries = 30f;

	TimeSince started;
	TimeUntil nextRoute;
	bool walking;

	protected override void OnStart()
	{
		started = 0;
		nextRoute = 0;
		walking = false;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		var target = soldier.SpottedTarget;
		if ( !target.IsValid() || !soldier.HasShield || soldier.Reacting ) return TaskResult.Success;
		// (taking it off his back)
		if ( !soldier.ShieldInHand ) { soldier.TurnToward( target.WorldPosition ); return started > 6f ? TaskResult.Failed : TaskResult.Running; }
		if ( soldier.CanBash( target ) )
		{
			soldier.Bash( target );
			return TaskResult.Success;
		}
		float metres = target.WorldPosition.Distance( soldier.WorldPosition ) / SoldierSettings.Metre;
		if ( walking ? metres < Near : metres < Far )
		{
			if ( walking ) soldier.Movement?.Stop();
			walking = false;
		}
		else if ( nextRoute <= 0 )
		{
			nextRoute = 0.6f;
			walking = true;
			var to = soldier.SeesTarget ? target.WorldPosition : soldier.TargetPoint;
			soldier.Movement?.MoveTo( soldier.Scene.NavMesh.GetClosestPoint( to ) ?? to, Near * 0.8f * SoldierSettings.Metre, metres > Hurries ? soldier.RunSpeed : soldier.CautionSpeed * 1.25f );
		}
		if ( metres <= Hurries && soldier.TurnToward( soldier.TargetPoint, 12f ) && soldier.SeesTarget ) soldier.FireAt( target );
		return TaskResult.Running;
	}
}
