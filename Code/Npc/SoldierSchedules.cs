using FoxEngine.Formats;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

// A soldier's behaviours as engine schedules. He picks them himself (MgsvSoldier.SelectSchedule) and re-picks when
// his awareness changes, so none of them is interruptible by the engine's own senses.

/// <summary>At ease at his post: walks back to it if he was drawn away, turns the way he was posted, and stands.</summary>
public sealed class SoldierPostSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not MgsvSoldier soldier ) return;
		if ( soldier.WorldPosition.Distance( soldier.Post ) > 40f )
			AddTask( new MoveToTask( soldier.Post, 16f ) { Speed = soldier.WalkSpeed } );
		AddTask( new SoldierFaceTask { Direction = soldier.PostRotation.Forward } );
		AddTask( new WaitTask( 5f ) );
		if ( soldier.RoutineDue() ) AddTask( new SoldierRoutineTask() );
	}
}

/// <summary>What a calm soldier does: stand guard at his post, or patrol.</summary>
public enum SoldierDuty { Auto, Sentry, Patrol }

/// <summary>
/// On patrol: walks to the next point of his route (or, with none, a random reachable point round his post, as the
/// game's soldiers walk their routes between stops), then stops there a few seconds facing the way he came in, now and
/// then playing an idle routine. On caution he walks at the ready.
/// </summary>
public sealed class SoldierPatrolSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not MgsvSoldier soldier ) return;
		var point = Next( soldier );
		float speed = soldier.Phase >= SoldierPhase.Caution ? soldier.CautionSpeed : soldier.WalkSpeed;
		if ( point is { } to && to.Distance( soldier.WorldPosition ) > 40f )
		{
			var heading = ( to - soldier.WorldPosition ).WithZ( 0 ).Normal;
			AddTask( new MoveToTask( to, 16f ) { Speed = speed } );
			AddTask( new SoldierFaceTask { Direction = heading } );
		}
		AddTask( new WaitTask( Game.Random.Float( SoldierSettings.PatrolPause * 0.5f, SoldierSettings.PatrolPause * 1.5f ) ) );
		if ( soldier.RoutineDue() ) AddTask( new SoldierRoutineTask() );
	}

	/// <summary>The next route point, or a wander point 5 m or more away within the patrol radius of his post.</summary>
	static Vector3? Next( MgsvSoldier soldier )
	{
		var route = soldier.PatrolRoute;
		if ( route is { Count: > 0 } )
		{
			for ( int tries = 0; tries < route.Count; tries++ )
			{
				var point = route[soldier.RouteIndex % route.Count];
				soldier.RouteIndex = ( soldier.RouteIndex + 1 ) % route.Count;
				if ( point.IsValid() ) return soldier.Scene.NavMesh.GetClosestPoint( point.WorldPosition ) ?? point.WorldPosition;
			}
			return null;
		}
		float metre = SoldierSettings.Metre;
		for ( int tries = 0; tries < 6; tries++ )
		{
			if ( soldier.Scene.NavMesh.GetRandomPoint( soldier.Post, SoldierSettings.PatrolRadius * metre ) is not Vector3 point ) continue;
			if ( point.Distance( soldier.WorldPosition ) >= 5f * metre ) return point;
		}
		return soldier.Post;
	}
}

/// <summary>
/// One of the game's idle routines at his post: a one-shot (a stretch, wiping his brow...), or a start, a loop he keeps
/// up for a while and an end (smoking, shading his eyes to look out). Anything that ends the schedule (a noise, a
/// glimpse) cuts it short: he drops it and reacts.
/// </summary>
public sealed class SoldierRoutineTask : BaseTask
{
	/// <summary>The routines: their parts in order, and how long a loop part lasts (seconds, min and max; 0 for a one-shot).</summary>
	static readonly (string Role, float Min, float Max)[][] routines =
	{
		new[] { (MotionRoles.RoutineSmokeStart, 0f, 0f), (MotionRoles.RoutineSmoke, 12f, 25f), (MotionRoles.RoutineSmokeEnd, 0f, 0f) },
		new[] { (MotionRoles.RoutineShadeStart, 0f, 0f), (MotionRoles.RoutineShade, 4f, 8f), (MotionRoles.RoutineShadeEnd, 0f, 0f) },
		new[] { (MotionRoles.RoutineWinded, 0f, 0f), (MotionRoles.RoutineWindedEnd, 0f, 0f) },
		new[] { (MotionRoles.RoutineStretch, 0f, 0f) },
		new[] { (MotionRoles.RoutineNeck, 0f, 0f) },
		new[] { (MotionRoles.RoutineBrow, 0f, 0f) },
		new[] { (MotionRoles.RoutineYawn, 0f, 0f) },
		new[] { (MotionRoles.RoutineWeapon, 0f, 0f) },
		new[] { (MotionRoles.RoutineWatch, 0f, 0f) },
	};

	(string Role, float Min, float Max)[] parts;
	int part;
	float partLength;
	TimeSince inPart;

	protected override void OnStart()
	{
		parts = null;
		if ( Npc is not MgsvSoldier soldier ) return;
		var usable = routines.Where( r => r.All( p => soldier.HasSequenceSafe( p.Role ) ) ).ToList();
		if ( usable.Count == 0 ) return;
		Npc.Movement?.Stop();
		parts = Game.Random.FromList( usable );
		part = -1;
		Next( soldier );
	}

	void Next( MgsvSoldier soldier )
	{
		part++;
		if ( part >= parts.Length ) return;
		var (role, min, max) = parts[part];
		float seconds = max > 0 ? Game.Random.Float( min, max ) : 0f;
		soldier.PlayAction( role, seconds );
		partLength = seconds > 0 ? seconds : soldier.ActionLength( role );
		inPart = 0;
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || parts is null ) return TaskResult.Success;
		// Next part a moment before this one ends, so the graph moves straight from one to the other
		if ( inPart < partLength - 0.1f ) return TaskResult.Running;
		Next( soldier );
		return part >= parts.Length ? TaskResult.Success : TaskResult.Running;
	}

	protected override void OnEnd()
	{
		// Pulled out of it (a noise, a glimpse): drop it at once
		if ( Npc is MgsvSoldier soldier && parts is not null && part < parts.Length && soldier.RoutinePlaying ) soldier.StopAction();
	}
}

/// <summary>
/// Checking something: a start at it ("?", the notice clip, turning to it) unless he was already on alert, then over
/// with his rifle up (running if it was a gunshot or where he lost sight of you), a look around for a few seconds,
/// and he stands down. A new sighting or sound moves the spot and starts this again.
/// </summary>
public sealed class SoldierCheckSchedule : BaseSchedule
{
	public Vector3 Point { get; set; }
	public bool Urgent { get; set; }
	public bool Startle { get; set; }

	public override int Priority => SchedulePriorities.Alert;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not MgsvSoldier soldier ) return;
		if ( Startle ) AddTask( new SoldierNoticeTask { Point = Point } );
		float speed = Urgent ? soldier.RunSpeed : soldier.CautionSpeed;
		if ( SoldierSpread.SomeoneElseChecks( soldier, Point ) )
		{
			// Someone nearer is going to look: he covers him from a few metres short, spread from the others
			float metre = SoldierSettings.Metre;
			var away = ( soldier.WorldPosition - Point ).WithZ( 0 );
			float stand = SoldierSettings.WatchDistance * metre;
			var spot = away.Length > stand + 2f * metre ? Point + away.Normal * stand : soldier.WorldPosition;
			spot = SoldierSpread.Near( soldier, spot, 3f );
			if ( soldier.WorldPosition.WithZ( 0 ).Distance( spot.WithZ( 0 ) ) > 60f )
				AddTask( new MoveToTask( spot, 40f ) { Speed = speed } );
			AddTask( new SoldierWatchTask { Point = Point, Duration = Game.Random.Float( 6f, 8f ) } );
		}
		else
		{
			if ( SoldierRadio.Report( soldier, soldier.CheckCall ?? RadioLines.Glimpsed ) ) soldier.CheckReported = true;
			var spot = SoldierSpread.Near( soldier, Point, 3f );
			if ( soldier.WorldPosition.WithZ( 0 ).Distance( spot.WithZ( 0 ) ) > 80f )
				AddTask( new MoveToTask( spot, 60f ) { Speed = speed } );
			AddTask( new SoldierLookAroundTask { Duration = Game.Random.Float( 5f, 7f ) } );
		}
		AddTask( new SoldierStandDownTask() );
	}

	protected override void OnEnd()
	{
		if ( Npc is MgsvSoldier soldier && soldier.ActiveSchedule == this ) soldier.Checking = false;
	}

}

/// <summary>
/// He sees you, alert: turns to you and fires in bursts; if you are beyond his firing range he runs closer first.
/// Losing sight of you for a moment ends this (the soldier then hunts where you were).
/// </summary>
public sealed class SoldierFightSchedule : BaseSchedule
{
	public GameObject Target { get; set; }

	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		Npc.Movement?.Stop();
		AddTask( new SoldierFightTask { Target = Target } );
	}

	protected override bool ShouldCancel() => !Target.IsValid();
}

/// <summary>
/// Alert, but nobody in sight: runs to where the enemy was last known, then looks around there. Repeats (the soldier
/// re-picks it) until the alert times out into evasion or he spots someone.
/// </summary>
public sealed class SoldierHuntSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not MgsvSoldier soldier || soldier.LastKnown is not { } where ) return;
		// Not all to the exact spot: each takes his own point round it, apart from the others
		var point = SoldierSpread.Near( soldier, where, 4f );
		if ( soldier.WorldPosition.WithZ( 0 ).Distance( point.WithZ( 0 ) ) > 60f )
			AddTask( new MoveToTask( point, 40f ) { Speed = soldier.RunSpeed } );
		AddTask( new SoldierLookAroundTask { Duration = Game.Random.Float( 2.5f, 4f ) } );
	}
}

/// <summary>
/// Evasion: searches around where the enemy was last known, rifle ready: walks to a point within ~15 m of it, looks
/// around, and picks another, until evasion times out into caution.
/// </summary>
public sealed class SoldierSearchSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Alert;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not MgsvSoldier soldier || soldier.LastKnown is not { } where ) return;
		var point = SoldierSpread.Near( soldier, Around( soldier, where, 15f ), 4f );
		AddTask( new MoveToTask( point, 40f ) { Speed = soldier.CautionSpeed } );
		AddTask( new SoldierLookAroundTask { Duration = Game.Random.Float( 4f, 6f ) } );
	}

	/// <summary>A reachable point up to <paramref name="metres"/> from <paramref name="where"/>, or the spot itself.</summary>
	internal static Vector3 Around( MgsvSoldier soldier, Vector3 where, float metres )
	{
		return soldier.Scene.NavMesh.GetRandomPoint( where, metres * SoldierSettings.Metre ) ?? where;
	}
}

/// <summary>The check is over: calm again, so the next pick is his post.</summary>
public sealed class SoldierStandDownTask : BaseTask
{
	protected override TaskResult OnUpdate()
	{
		if ( Npc is MgsvSoldier soldier ) soldier.StandDownFromCheck();
		return TaskResult.Success;
	}
}

/// <summary>Turns on the spot to face a direction.</summary>
public sealed class SoldierFaceTask : BaseTask
{
	public Vector3 Direction { get; set; }

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		return soldier.TurnToward( soldier.WorldPosition + Direction * 100f ) ? TaskResult.Success : TaskResult.Running;
	}
}

/// <summary>The start at something: the notice clip while turning to it, at most a few seconds.</summary>
public sealed class SoldierNoticeTask : BaseTask
{
	public Vector3 Point { get; set; }

	TimeSince started;

	protected override void OnStart()
	{
		started = 0;
		Npc.Movement?.Stop();
		if ( Npc is MgsvSoldier soldier )
		{
			soldier.PlayAction( MotionRoles.Notice );
			SquadCallouts.Say( soldier, Callouts.Notice );
		}
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		soldier.TurnToward( Point );
		// The soldier's own clock (the same on the graph and with clips by name), with a margin for the first frame
		bool done = started > 0.2f && !soldier.ActionPlaying || started > MgsvSoldier.ActionSeconds + 0.5f;
		return done ? TaskResult.Success : TaskResult.Running;
	}
}

/// <summary>Covers a squadmate checking a spot: stands facing it, rifle ready, for a few seconds.</summary>
public sealed class SoldierWatchTask : BaseTask
{
	public Vector3 Point { get; set; }
	public float Duration { get; set; } = 6f;

	TimeSince started;

	protected override void OnStart()
	{
		started = 0;
		Npc.Movement?.Stop();
		if ( Npc is MgsvSoldier soldier ) soldier.Checking = true;
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		soldier.TurnToward( Point );
		return started >= Duration ? TaskResult.Success : TaskResult.Running;
	}
}

/// <summary>Stands looking around where he came to check, turning a little one way and the other.</summary>
public sealed class SoldierLookAroundTask : BaseTask
{
	public float Duration { get; set; } = 6f;

	TimeSince started;
	Rotation facing;
	float nextTurnAt;
	float yaw;

	protected override void OnStart()
	{
		started = 0;
		nextTurnAt = 0;
		Npc.Movement?.Stop();
		facing = Npc.WorldRotation;
		if ( Npc is MgsvSoldier soldier ) soldier.Checking = true;
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		if ( started >= nextTurnAt )
		{
			nextTurnAt = started + Game.Random.Float( 1.4f, 2.2f );
			yaw = Game.Random.Float( -70f, 70f );
			soldier.CheckingRight = yaw < 0; // negative yaw turns him right: the matching clip
		}
		soldier.TurnToward( soldier.WorldPosition + ( facing * Rotation.FromYaw( yaw ) ).Forward * 100f );
		return started >= Duration ? TaskResult.Success : TaskResult.Running;
	}

	protected override void OnEnd()
	{
		if ( Npc is MgsvSoldier soldier ) soldier.Checking = false;
	}
}

/// <summary>Turned toward a target and firing at it; runs closer while it is out of range.</summary>
public sealed class SoldierFightTask : BaseTask
{
	public GameObject Target { get; set; }

	bool closing;
	TimeUntil nextRoute;

	protected override void OnStart()
	{
		if ( Npc is MgsvSoldier soldier ) soldier.SinceLineClear = 0;
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || !Target.IsValid() ) return TaskResult.Failed;
		// Where he saw them, not where they are now (behind cover he only knows the first)
		var point = soldier.TargetPoint.WithZ( Target.WorldPosition.z );
		if ( !soldier.SeesTarget ) point = soldier.TargetPoint - Vector3.Up * 40f;
		float metres = soldier.WorldPosition.Distance( point ) / SoldierSettings.Metre;
		if ( metres > MgsvSoldier.FireRange * 0.85f && !soldier.Following )
		{
			closing = true;
			if ( nextRoute <= 0 )
			{
				nextRoute = 0.5f;
				soldier.Movement?.MoveTo( point, 40f, soldier.RunSpeed );
			}
			return TaskResult.Running;
		}
		if ( closing && nextRoute <= 0 ) { closing = false; soldier.Movement?.Stop(); }
		// Behind whom he follows: a few steps to the side they aren't on, for a clear line
		if ( soldier.LeaderPlayer is { } leader && soldier.SinceLineClear > 0.8f )
		{
			soldier.SinceLineClear = 0;
			closing = true;
			nextRoute = 1.2f;
			var right = Vector3.Cross( ( point - soldier.WorldPosition ).WithZ( 0 ).Normal, Vector3.Up );
			var aside = Vector3.Dot( leader.WorldPosition - soldier.WorldPosition, right ) > 0f ? -right : right;
			soldier.Movement?.MoveTo( soldier.WorldPosition + aside * 2f * SoldierSettings.Metre, 10f, soldier.CautionSpeed );
		}
		if ( soldier.TurnToward( point, 12f ) && soldier.SeesTarget ) soldier.FireAt( Target );
		return TaskResult.Running;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}

/// <summary>Hit, knocked down or out (stage 3d): holds him while the reaction plays (<see cref="MgsvSoldier.Reacting"/>).</summary>
public sealed class SoldierReactSchedule : BaseSchedule
{
	protected override void OnStart() => AddTask( new SoldierReactTask() );
}

public sealed class SoldierReactTask : BaseTask
{
	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || !soldier.Reacting ) return TaskResult.Success;
		Npc.Movement?.Stop();
		return TaskResult.Running;
	}
}
