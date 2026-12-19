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
		if ( soldier.WorldPosition.WithZ( 0 ).Distance( Point.WithZ( 0 ) ) > 80f )
			AddTask( new MoveToTask( Point, 60f ) { Speed = Urgent ? soldier.RunSpeed : soldier.CautionSpeed } );
		AddTask( new SoldierLookAroundTask { Duration = Game.Random.Float( 5f, 7f ) } );
		AddTask( new SoldierStandDownTask() );
	}

	protected override void OnEnd()
	{
		if ( Npc is MgsvSoldier soldier && soldier.ActiveSchedule == this ) soldier.Checking = false;
	}

}

/// <summary>He has seen you: stands with his rifle raised, turned to you, until he loses sight of you (stage 3c fights).</summary>
public sealed class SoldierWatchSchedule : BaseSchedule
{
	public GameObject Target { get; set; }

	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		Npc.Movement?.Stop();
		AddTask( new SoldierTrackTask { Target = Target } );
	}

	protected override bool ShouldCancel() => !Target.IsValid();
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

	/// <summary>Ground Zeroes' notice clip runs on for 11 s of looking; the start itself is over well before.</summary>
	const float MaxSeconds = 2.5f;

	TimeSince started;

	protected override void OnStart()
	{
		started = 0;
		Npc.Movement?.Stop();
		if ( Npc is MgsvSoldier soldier ) soldier.PlayAction( MotionRoles.Notice );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		soldier.TurnToward( Point );
		var sequence = soldier.Renderer.IsValid() ? soldier.Renderer.Sequence : null;
		bool done = started > MaxSeconds || ( started > 0.3f && sequence is not null && ( sequence.Name != MotionRoles.Notice || sequence.IsFinished ) );
		return done ? TaskResult.Success : TaskResult.Running;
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
		}
		soldier.TurnToward( soldier.WorldPosition + ( facing * Rotation.FromYaw( yaw ) ).Forward * 100f );
		return started >= Duration ? TaskResult.Success : TaskResult.Running;
	}

	protected override void OnEnd()
	{
		if ( Npc is MgsvSoldier soldier ) soldier.Checking = false;
	}
}

/// <summary>Keeps turned toward a target, rifle up.</summary>
public sealed class SoldierTrackTask : BaseTask
{
	public GameObject Target { get; set; }

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || !Target.IsValid() ) return TaskResult.Failed;
		soldier.TurnToward( Target.WorldPosition, 3f );
		return TaskResult.Running;
	}
}
