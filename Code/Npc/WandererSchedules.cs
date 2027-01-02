using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

// A wanderer's behaviours as engine schedules. It picks them itself (SurviveWanderer.SelectSchedule) and re-picks when
// its mood changes, so none of them is interruptible by the engine's own senses.

/// <summary>
/// Calm: stands a while, then shambles to another spot near where it was put (the game walks its wanderers along
/// routes; a random point near home stands in for one). One that doesn't wander walks back home and faces the way it was put;
/// a burrower (the Mimic) then goes back under after a moment, unless someone is near.
/// </summary>
public sealed class WandererIdleSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not SurviveWanderer wanderer ) return;
		if ( wanderer.Flies )
		{
			// A flyer patrols by itself (SurviveFlyer)
			AddTask( new WaitTask( 5f ) );
			return;
		}
		if ( wanderer.Profile.Kind == Formats.WandererKind.Sentinel )
		{
			// A sentinel never moves: it turns back the way it was put and waits
			AddTask( new WandererFaceTask { Point = wanderer.WorldPosition + wanderer.HomeRotation.Forward * 100f } );
			AddTask( new WaitTask( 5f ) );
			return;
		}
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
		if ( wanderer.Profile.Buried )
		{
			AddTask( new WaitTask( Game.Random.Float( 1.5f, 3f ) ) );
			AddTask( new WandererBuryTask() );
		}
		AddTask( new WaitTask( 5f ) );
	}
}

/// <summary>
/// A burrower (the Mimic) buried, coming out or going under, or one coming down from a wormhole: it stays where it is until
/// it is out, or on its feet (the wanderer ends this then, and picks again).
/// </summary>
public sealed class WandererBurrowSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		Npc.Movement?.Stop();
		AddTask( new WandererBurrowTask() );
	}
}

/// <summary>Waits while the wanderer is not out of the ground or not down on it, running a grab from under the floor meanwhile.</summary>
public sealed class WandererBurrowTask : BaseTask
{
	protected override TaskResult OnUpdate()
	{
		if ( Npc is not SurviveWanderer wanderer ) return TaskResult.Success;
		wanderer.UpdateGroundGrab();
		return wanderer.Burrow != BurrowState.Out || wanderer.Fall != WandererFall.None ? TaskResult.Running : TaskResult.Success;
	}
}

/// <summary>Back home and calm: a burrower goes under (the idle's last wait covers it; the next pick is the burrow).</summary>
public sealed class WandererBuryTask : BaseTask
{
	protected override TaskResult OnUpdate()
	{
		if ( Npc is SurviveWanderer wanderer ) wanderer.StartBurying();
		return TaskResult.Success;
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
		bool moves = wanderer.Profile.Kind != Formats.WandererKind.Sentinel;
		if ( moves && reachable && wanderer.WorldPosition.WithZ( 0 ).Distance( Point.WithZ( 0 ) ) > 60f )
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

/// <summary>
/// It has seen someone: goes for them at its run and attacks (<see cref="WandererFightTask"/>); with attacks off
/// (mgsv_ai_attack 0) or none in its profile it stands facing them a step away, as in stage 3b.
/// </summary>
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
		if ( WandererSettings.Attack && wanderer.Profile.Attacks.Count > 0 )
		{
			AddTask( new WandererFightTask { Target = Target } );
			return;
		}
		AddTask( new MoveToTask( Target, wanderer.StopDistance ) { Speed = wanderer.RunSpeed } );
		AddTask( new WandererHoldTask { Target = Target } );
	}

	protected override void OnEnd()
	{
		backOff = !Held && started < 1f;
		if ( Npc is SurviveWanderer wanderer ) wanderer.CancelAttack();
	}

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

/// <summary>
/// Goes for its target and attacks (stage 3c): runs at them (re-routing twice a second), starts whichever of its
/// attacks is ready and in range on the way (a Dasher's blow from its sprint, a Mimic's leap, a Gecko's gatling), and
/// stands facing them at its <see cref="SurviveWanderer.AttackDistance"/> between blows. An attack runs to its end
/// before anything else. Fails when there is no way to them; succeeds when attacks are turned off (the schedule is
/// picked again and goes the stage 3b way).
/// </summary>
public sealed class WandererFightTask : BaseTask
{
	public GameObject Target { get; set; }

	bool chasing;
	TimeUntil nextRoute;
	TimeSince sinceRoute;

	protected override void OnStart()
	{
		chasing = false;
		nextRoute = 0;
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not SurviveWanderer wanderer || !Target.IsValid() ) return TaskResult.Failed;
		if ( wanderer.Attacking )
		{
			wanderer.UpdateAttack();
			return TaskResult.Running;
		}
		if ( !WandererSettings.Attack ) return TaskResult.Success;

		if ( wanderer.TryAttack( Target ) )
		{
			chasing = false;
			MarkHeld();
			return TaskResult.Running;
		}

		float distance = wanderer.WorldPosition.WithZ( 0 ).Distance( Target.WorldPosition.WithZ( 0 ) );
		if ( distance > wanderer.AttackDistance + ( chasing ? 0f : 24f ) )
		{
			if ( chasing && sinceRoute > 0.3f && wanderer.Movement?.Status == Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Failed )
				return TaskResult.Failed;
			if ( nextRoute <= 0 || !chasing )
			{
				nextRoute = 0.5f;
				sinceRoute = 0;
				wanderer.Movement?.MoveTo( Target.WorldPosition, wanderer.AttackDistance * 0.8f, wanderer.RunSpeed );
			}
			chasing = true;
			return TaskResult.Running;
		}

		if ( chasing ) { chasing = false; wanderer.Movement?.Stop(); }
		MarkHeld();
		wanderer.TurnToward( Target.WorldPosition, 5f );
		return TaskResult.Running;
	}

	void MarkHeld()
	{
		if ( Npc.ActiveSchedule is WandererPursueSchedule pursue ) pursue.Held = true;
	}

	protected override void OnEnd()
	{
		Npc.Movement?.Stop();
		if ( Npc is SurviveWanderer wanderer ) wanderer.CancelAttack();
	}
}

/// <summary>
/// A sentinel (the Siren camera) has seen someone: it unfolds (its alarm clip) and hovers, keeps them in its red sight
/// line, raises the alarm (every wanderer and creature within mgsv_ai_alarm_range goes for them) after a moment and
/// again every few seconds, and fires its weak shots. It doesn't walk: a flyer (<see cref="SurviveFlyer"/>) follows them
/// at a distance meanwhile.
/// </summary>
public sealed class WandererWatchSchedule : BaseSchedule
{
	public GameObject Target { get; set; }

	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		Npc.Movement?.Stop();
		AddTask( new WandererWatchTask { Target = Target } );
	}

	protected override void OnEnd()
	{
		if ( Npc is not SurviveWanderer wanderer ) return;
		wanderer.Watching = false;
		wanderer.WatchTarget = null;
		wanderer.CancelAttack();
	}

	protected override bool ShouldCancel() => !Target.IsValid();
}

/// <summary>The sentinel's watch (see <see cref="WandererWatchSchedule"/>).</summary>
public sealed class WandererWatchTask : BaseTask
{
	public GameObject Target { get; set; }

	/// <summary>Seconds of sight line before the first alarm, and between alarms.</summary>
	const float FirstAlarm = 1.5f, AlarmEvery = 5f;

	TimeSince watching;
	TimeUntil nextAlarm;

	protected override void OnStart()
	{
		watching = 0;
		nextAlarm = FirstAlarm;
		if ( Npc is not SurviveWanderer wanderer ) return;
		wanderer.Watching = true;
		wanderer.WatchTarget = Target;
		if ( WandererSettings.Attack ) wanderer.PlayAlarm();
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not SurviveWanderer wanderer || !Target.IsValid() ) return TaskResult.Failed;
		wanderer.TurnToward( Target.WorldPosition, 3f );
		if ( !WandererSettings.Attack ) return TaskResult.Running;

		wanderer.DrawSightLine( Target );
		if ( nextAlarm <= 0 && wanderer.Profile.AlarmRange > 0 )
		{
			nextAlarm = AlarmEvery;
			wanderer.RaiseAlarm( Target );
		}
		if ( watching > FirstAlarm && !wanderer.UpdateAttack() ) wanderer.TryAttack( Target );
		return TaskResult.Running;
	}
}
