using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

// A wanderer's behaviours as engine schedules. It picks them itself (SurviveWanderer.SelectSchedule) and re-picks when
// its mood changes, so none of them is interruptible by the engine's own senses.

/// <summary>
/// Calm: stands a while, then shambles to another spot near where it was put (the game walks its wanderers along
/// routes; a random point near home stands in for one). One that doesn't wander walks back home and faces the way it was put.
/// </summary>
public sealed class WandererIdleSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not SurviveWanderer wanderer ) return;
		if ( wanderer.WanderRadius > 0 )
		{
			AddTask( new WaitTask( Game.Random.Float( 4f, 12f ) ) );
			if ( wanderer.PickWanderPoint() is { } point )
				AddTask( new MoveToTask( point, 16f ) { Speed = wanderer.WalkSpeed } );
			return;
		}
		if ( wanderer.WorldPosition.Distance( wanderer.Home ) > 40f )
		{
			// A pause first: a move that fails (no path home) ends the schedule, and this one is picked again at once
			AddTask( new WaitTask( Game.Random.Float( 1f, 3f ) ) );
			AddTask( new MoveToTask( wanderer.Home, 16f ) { Speed = wanderer.WalkSpeed } );
		}
		AddTask( new WandererFaceTask { Point = wanderer.WorldPosition + wanderer.HomeRotation.Forward * 100f } );
		AddTask( new WaitTask( 5f ) );
	}
}

/// <summary>
/// Something noticed: it turns to it (the game has no notice clip for wanderers), shambles over (hurries, if it was a
/// gunshot or where it lost someone), stands swaying there for a while, and loses interest. A new sighting or sound
/// moves the spot and starts this again.
/// </summary>
public sealed class WandererInvestigateSchedule : BaseSchedule
{
	public Vector3 Point { get; set; }
	public bool Urgent { get; set; }

	public override int Priority => SchedulePriorities.Alert;
	public override bool Interruptible => false;

	/// <summary>Set when it got as far as standing at the spot (the move, if any, is behind it).</summary>
	internal bool Lingered { get; set; }

	// A spot it couldn't find a way to: it looks from where it stands instead of trying again every frame
	Vector3? unreachable;

	protected override void OnStart()
	{
		if ( Npc is not SurviveWanderer wanderer ) return;
		Lingered = false;
		Npc.Movement?.Stop();
		AddTask( new WandererFaceTask { Point = Point } );
		bool reachable = unreachable is not { } bad || bad.Distance( Point ) > 1f;
		if ( reachable && wanderer.WorldPosition.WithZ( 0 ).Distance( Point.WithZ( 0 ) ) > 60f )
			AddTask( new MoveToTask( Point, 50f ) { Speed = Urgent ? wanderer.RunSpeed : wanderer.WalkSpeed } );
		AddTask( new WandererLingerTask { Duration = Game.Random.Float( 6f, 10f ) } );
		AddTask( new WandererLoseInterestTask() );
	}

	protected override void OnEnd()
	{
		if ( Npc is not SurviveWanderer wanderer ) return;
		if ( wanderer.ActiveSchedule == this ) wanderer.Checking = false;
		// Ended before standing there with the spot unchanged and still curious: the move failed (a new spot, a sighting
		// or losing someone end it on purpose, and change the spot or the mood first)
		bool failed = !Lingered && wanderer.Mood == WandererMood.Curious && wanderer.InterestPoint is { } point && point == Point;
		unreachable = failed ? Point : null;
	}
}

/// <summary>It has seen someone: goes for them at its run and stands facing them a step away (stage 3c attacks).</summary>
public sealed class WandererPursueSchedule : BaseSchedule
{
	public GameObject Target { get; set; }

	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	/// <summary>Set once it stands facing them (the move is behind it).</summary>
	internal bool Held { get; set; }

	TimeSince started;
	bool backOff;

	protected override void OnStart()
	{
		if ( Npc is not SurviveWanderer wanderer || !Target.IsValid() ) return;
		// The last go ended at once without getting there (no path to them): face them a moment before trying again,
		// rather than asking for a path every frame
		if ( backOff )
		{
			AddTask( new WandererFaceTask { Point = Target.WorldPosition } );
			AddTask( new WaitTask( 1f ) );
		}
		backOff = false;
		Held = false;
		started = 0;
		AddTask( new MoveToTask( Target, wanderer.StopDistance ) { Speed = wanderer.RunSpeed } );
		AddTask( new WandererHoldTask { Target = Target } );
	}

	protected override void OnEnd() => backOff = !Held && started < 1f;

	protected override bool ShouldCancel() => !Target.IsValid();
}

/// <summary>Turns on the spot to face a point (at most a few seconds).</summary>
public sealed class WandererFaceTask : BaseTask
{
	public Vector3 Point { get; set; }

	TimeSince started;

	protected override void OnStart() => started = 0;

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not SurviveWanderer wanderer ) return TaskResult.Failed;
		return wanderer.TurnToward( Point ) || started > 3f ? TaskResult.Success : TaskResult.Running;
	}
}

/// <summary>Stands where it came to look, swaying (the Check loop) and turning a little one way and the other.</summary>
public sealed class WandererLingerTask : BaseTask
{
	public float Duration { get; set; } = 8f;

	TimeSince started;
	Rotation facing;
	float nextTurnAt;
	float yaw;

	protected override void OnStart()
	{
		started = 0;
		nextTurnAt = Game.Random.Float( 1.5f, 3f );
		Npc.Movement?.Stop();
		facing = Npc.WorldRotation;
		if ( Npc is SurviveWanderer wanderer ) wanderer.Checking = true;
		if ( Npc.ActiveSchedule is WandererInvestigateSchedule investigate ) investigate.Lingered = true;
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not SurviveWanderer wanderer ) return TaskResult.Failed;
		if ( started >= nextTurnAt )
		{
			nextTurnAt = started + Game.Random.Float( 2.5f, 4f );
			yaw = Game.Random.Float( -50f, 50f );
		}
		wanderer.TurnToward( wanderer.WorldPosition + ( facing * Rotation.FromYaw( yaw ) ).Forward * 100f );
		return started >= Duration ? TaskResult.Success : TaskResult.Running;
	}

	protected override void OnEnd()
	{
		if ( Npc is SurviveWanderer wanderer ) wanderer.Checking = false;
	}
}

/// <summary>The look is over: calm again, so the next pick is wandering.</summary>
public sealed class WandererLoseInterestTask : BaseTask
{
	protected override TaskResult OnUpdate()
	{
		if ( Npc is SurviveWanderer wanderer ) wanderer.LoseInterest();
		return TaskResult.Success;
	}
}

/// <summary>Stands facing whoever it went for while they stay close; when they get away the schedule ends and it goes after them again.</summary>
public sealed class WandererHoldTask : BaseTask
{
	public GameObject Target { get; set; }

	protected override void OnStart()
	{
		Npc.Movement?.Stop();
		if ( Npc.ActiveSchedule is WandererPursueSchedule pursue ) pursue.Held = true;
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not SurviveWanderer wanderer || !Target.IsValid() ) return TaskResult.Failed;
		wanderer.TurnToward( Target.WorldPosition, 5f );
		bool away = wanderer.WorldPosition.WithZ( 0 ).Distance( Target.WorldPosition.WithZ( 0 ) ) > wanderer.StopDistance + 40f;
		return away ? TaskResult.Success : TaskResult.Running;
	}
}
