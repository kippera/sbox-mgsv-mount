using FoxEngine.Formats;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

// A squad member's behaviours (stage 3c). The squad's leader sets each member's role (SoldierSquad.Think); a member
// picks the schedule for his role here, ahead of his own fight / hunt / search (MgsvSoldier.SelectSchedule).

/// <summary>Picks the schedule for a squad member's role, or null to let him act on his own.</summary>
internal static class SquadSchedules
{
	public static BaseSchedule Select( MgsvSoldier soldier )
	{
		if ( !SoldierSettings.Squads || soldier.Squad is not { } squad ) return null;
		if ( soldier.Gestures.Count > 0 ) return soldier.Schedule<SquadGestureSchedule>();
		if ( Time.Now < soldier.ReleaseAt && squad.Leader != soldier ) return soldier.Schedule<SquadAwaitSignalSchedule>();
		bool alert = soldier.Phase == SoldierPhase.Alert && squad.LastKnown is not null;
		return soldier.Role switch
		{
			SquadRole.Grenade when soldier.Grenade is not null => soldier.Schedule<SquadGrenadeSchedule>(),
			SquadRole.Flank when alert && soldier.OrderPoint is not null => soldier.Schedule<SquadFlankSchedule>(),
			SquadRole.Advance when alert => soldier.Schedule<SquadBoundSchedule>(),
			SquadRole.Hold or SquadRole.Suppress when alert => soldier.Schedule<SquadCoverFireSchedule>(),
			SquadRole.Search when soldier.Phase == SoldierPhase.Evasion => soldier.Schedule<SquadSearchSchedule>(),
			SquadRole.Follow when soldier.Phase == SoldierPhase.Evasion && soldier.Partner.IsValid() => soldier.Schedule<SquadFollowSchedule>(),
			_ => null,
		};
	}

	/// <summary>Where the squad last saw its enemy (updated every look while anyone sees them; never through cover).</summary>
	internal static Vector3? Threat( MgsvSoldier soldier ) => soldier.Squad?.LastKnown;

	/// <summary>
	/// A quick step out of the enemy's line of fire (in the open, with no cover to go to): a few metres to one side,
	/// across the line to the threat, reachable on the navigation mesh; he keeps facing the threat as he goes.
	/// </summary>
	internal static void Sidestep( MgsvSoldier soldier, Vector3 threat )
	{
		float metre = SoldierSettings.Metre;
		var toThreat = ( threat - soldier.WorldPosition ).WithZ( 0 ).Normal;
		var across = new Vector3( -toThreat.y, toThreat.x, 0 ) * ( Game.Random.Float() < 0.5f ? 1f : -1f );
		for ( int tries = 0; tries < 2; tries++, across = -across )
		{
			var want = soldier.WorldPosition + across * Game.Random.Float( 3f, 6f ) * metre - toThreat * Game.Random.Float( 0f, 1.5f ) * metre;
			if ( soldier.Scene.NavMesh.GetClosestPoint( want ) is not Vector3 point || point.WithZ( 0 ).Distance( want.WithZ( 0 ) ) > 1.5f * metre ) continue;
			soldier.Movement?.MoveTo( point, 16f, soldier.RunSpeed );
			return;
		}
	}

	/// <summary>Stands up out of cover (moving, gesturing, throwing).</summary>
	internal static void Rise( MgsvSoldier soldier )
	{
		soldier.Crouched = false;
		soldier.InCover = false;
	}
}

/// <summary>Every squad schedule: combat priority, re-planned by the squad (never by the engine's senses).</summary>
public abstract class SquadSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	protected MgsvSoldier Soldier => Npc as MgsvSoldier;
}

/// <summary>Takes cover from the enemy, then fires from it in the game's rhythm: down a few seconds, up a couple.</summary>
public sealed class SquadCoverFireSchedule : SquadSchedule
{
	protected override void OnStart()
	{
		AddTask( new SquadTakeCoverTask { Mode = CoverMode.Hold } );
		AddTask( new SquadCoverFireTask() );
	}
}

/// <summary>Bounding overwatch: waits for his partner to cover him, says so, and runs to cover closer to the enemy.</summary>
public sealed class SquadBoundSchedule : SquadSchedule
{
	protected override void OnStart() => AddTask( new SquadBoundTask() );
}

/// <summary>Goes round the side of the enemy, takes cover there and fires from it.</summary>
public sealed class SquadFlankSchedule : SquadSchedule
{
	protected override void OnStart()
	{
		AddTask( new SquadFlankTask() );
		AddTask( new SquadTakeCoverTask { Mode = CoverMode.Flank } );
		AddTask( new SquadCoverFireTask() );
	}
}

/// <summary>Throws the grenade the squad told him to.</summary>
public sealed class SquadGrenadeSchedule : SquadSchedule
{
	protected override void OnStart() => AddTask( new SquadThrowGrenadeTask() );
}

/// <summary>The leader gives his hand signals, one after the other.</summary>
public sealed class SquadGestureSchedule : SquadSchedule
{
	public override int Priority => SchedulePriorities.Alert;

	protected override void OnStart() => AddTask( new SquadGestureTask() );

	protected override void OnEnd()
	{
		if ( Soldier is { } soldier ) soldier.GestureNow = null;
	}
}

/// <summary>Watches the leader until his signal is done.</summary>
public sealed class SquadAwaitSignalSchedule : SquadSchedule
{
	public override int Priority => SchedulePriorities.Alert;

	protected override void OnStart() => AddTask( new SquadAwaitSignalTask() );
}

/// <summary>Leads his pair to a search point, rifle ready, and looks around there.</summary>
public sealed class SquadSearchSchedule : SquadSchedule
{
	public override int Priority => SchedulePriorities.Alert;

	protected override void OnStart()
	{
		if ( Soldier is not { } soldier ) return;
		SquadSchedules.Rise( soldier );
		if ( soldier.OrderPoint is { } point )
		{
			AddTask( new MoveToTask( SoldierSpread.Near( soldier, point, 3f ), 40f ) { Speed = soldier.CautionSpeed } );
			AddTask( new SoldierLookAroundTask { Duration = Game.Random.Float( 4f, 6f ) } );
			AddTask( new SquadReachedTask() );
		}
		else AddTask( new SoldierLookAroundTask { Duration = 3f } );
	}
}

/// <summary>Follows his partner 3 m behind, covering his own sector.</summary>
public sealed class SquadFollowSchedule : SquadSchedule
{
	public override int Priority => SchedulePriorities.Alert;

	protected override void OnStart()
	{
		if ( Soldier is { } soldier ) SquadSchedules.Rise( soldier );
		AddTask( new SquadFollowTask() );
	}
}

// Tasks ---------------------------------------------------------------------------------------------------------------

/// <summary>Finds cover (or keeps the cover he has, if it still hides him) and runs there; crouches in the open if none.</summary>
public sealed class SquadTakeCoverTask : BaseTask
{
	public CoverMode Mode { get; set; }

	TimeSince started;
	Vector3? destination;

	protected override void OnStart()
	{
		started = 0;
		destination = null;
		if ( Npc is not MgsvSoldier soldier ) return;
		SquadFire.Release( soldier );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || SquadSchedules.Threat( soldier ) is not { } threat ) return TaskResult.Failed;
		var target = soldier.Squad?.Target;
		float metre = SoldierSettings.Metre;

		if ( destination is null )
		{
			// The cover he has still works: back into it
			if ( soldier.Cover is { } kept && kept.Position.Distance( threat ) > SoldierSettings.CoverMinEnemy * metre
				&& CoverFinder.Hides( soldier.Scene, kept.Position, target.IsValid() ? Sandbox.Npcs.BaseNpc.CalculateEyePosition( target ) : threat + Vector3.Up * 64f, target ) )
				destination = kept.Position;
			else
			{
				if ( !SquadSystem.TakeCoverBudget( soldier.Scene ) )
				{
					if ( started < 1f ) return TaskResult.Running;
				}
				else
				{
					var near = Mode == CoverMode.Flank ? soldier.WorldPosition : (Vector3?)null;
					soldier.Cover = CoverFinder.Find( soldier, threat, target, Mode, near );
				}
				if ( soldier.Cover is not { } found )
				{
					// No cover: kneeling in the open hides nothing, so he stays up and steps out of the line of fire
					SquadSystem.ReleaseClaim( soldier );
					SquadSchedules.Rise( soldier );
					SquadSchedules.Sidestep( soldier, threat );
					return TaskResult.Success;
				}
				SquadSystem.Claim( soldier, found.Position );
				destination = found.Position;
			}
			// Cover a few steps away he moves to crouched (where his set has the crouched walk); further, he runs
			if ( soldier.CanCrouchWalk && soldier.WorldPosition.Distance( destination.Value ) < SoldierSettings.CrouchMove * metre )
			{
				soldier.Crouched = true;
				soldier.InCover = false;
				if ( soldier.WorldPosition.Distance( destination.Value ) > 24f )
					soldier.Movement?.MoveTo( destination.Value, 16f, soldier.CrouchSpeed );
			}
			else
			{
				SquadSchedules.Rise( soldier );
				if ( soldier.WorldPosition.Distance( destination.Value ) > 24f )
					soldier.Movement?.MoveTo( destination.Value, 16f, soldier.RunSpeed );
			}
		}

		if ( soldier.WorldPosition.WithZ( 0 ).Distance( destination.Value.WithZ( 0 ) ) > 28f && started < 8f ) return TaskResult.Running;
		soldier.Movement?.Stop();
		if ( !soldier.TurnToward( threat, 15f ) && started < 9f ) return TaskResult.Running;
		soldier.InCover = soldier.Cover is not null;
		soldier.Crouched = soldier.InCover;
		return TaskResult.Success;
	}
}

/// <summary>
/// Fighting from cover in the game's threat rhythm (TppEnemyCombatDefaultParameter threatRizeTime / threatDownTime): down
/// for a few seconds, then, given a turn to fire, up (over low cover, or out to the peek point) firing at the enemy, or at
/// where he was if suppressing; without a turn he sometimes just takes a look. Fails when the cover stops hiding him.
/// </summary>
public sealed class SquadCoverFireTask : BaseTask
{
	enum Stage { Down, Rising, Up, Peeking, Returning }

	Stage stage;
	TimeSince inStage;
	float downFor;
	TimeSince started;
	TimeUntil nextCheck;
	bool saidSuppressing;

	protected override void OnStart()
	{
		started = 0;
		saidSuppressing = false;
		Down();
	}

	void Down()
	{
		stage = Stage.Down;
		inStage = 0;
		downFor = SoldierSettings.CoverDown + Game.Random.Float( -1f, 1f );
		if ( Npc is MgsvSoldier soldier )
		{
			SquadFire.Release( soldier );
			soldier.InCover = soldier.Cover is not null;
			soldier.Crouched = soldier.InCover;
		}
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || soldier.Squad is not { } squad || SquadSchedules.Threat( soldier ) is not { } threat ) return TaskResult.Failed;
		if ( started > 15f && stage == Stage.Down ) return TaskResult.Success; // re-think now and then
		// In the open: look for cover again every few seconds, and at once when shot at
		if ( soldier.Cover is null && stage == Stage.Down && ( started > SoldierSettings.OpenRethink || soldier.SinceShotAt < 0.5f && started > 0.5f ) )
			return TaskResult.Failed;
		float metre = SoldierSettings.Metre;
		var target = squad.Target;
		var spotted = soldier.Awareness == SoldierAwareness.Spotted && soldier.SpottedTarget.IsValid() ? soldier.SpottedTarget : null;

		// Still hidden here? (and the enemy not on top of him)
		if ( nextCheck <= 0 && stage == Stage.Down )
		{
			nextCheck = 1f;
			bool close = soldier.WorldPosition.Distance( threat ) < SoldierSettings.CoverMinEnemy * metre;
			bool seen = soldier.Cover is { } cover && target.IsValid() && squad.SinceSeen < 1f
				&& !CoverFinder.Hides( soldier.Scene, cover.Position, Sandbox.Npcs.BaseNpc.CalculateEyePosition( target ), target );
			// Hit behind cover that should hide him: it doesn't
			bool hit = soldier.SinceShotAt < 1f && started > 1f;
			// In the open (no cover found) there is nothing to leave here: the re-think above looks for cover again
			if ( soldier.Cover is not null && ( close || seen || hit ) )
			{
				soldier.Cover = null;
				SquadSystem.ReleaseClaim( soldier );
				SquadCallouts.Say( soldier, Callouts.Moving );
				SquadSchedules.Rise( soldier );
				return TaskResult.Failed;
			}
		}

		if ( soldier.ActionPlaying ) return TaskResult.Running; // reloading

		switch ( stage )
		{
			case Stage.Down:
				soldier.TurnToward( threat, 20f );
				// In the open he keeps moving: a sidestep now and then, so he isn't a standing target
				if ( soldier.Cover is null && inStage > 1.5f && Game.Random.Float() < Time.Delta / 3f ) SquadSchedules.Sidestep( soldier, threat );
				if ( inStage < downFor ) break;
				bool canFire = soldier.Cover is not { } c || c.CanFire;
				var fireAt = spotted ?? target;
				bool suppress = spotted is null && soldier.Role == SquadRole.Suppress && squad.SinceSeen < SoldierSettings.SuppressTime;
				if ( canFire && ( spotted is not null || suppress || squad.SinceSeen < 1f ) && ( !fireAt.IsValid() || SquadFire.TryTakeToken( soldier, fireAt ) ) )
				{
					Rise( soldier );
					stage = Stage.Rising;
				}
				else if ( canFire && Game.Random.Float() < 0.3f )
				{
					Rise( soldier );
					stage = Stage.Peeking;
				}
				else downFor = Game.Random.Float( 0.8f, 1.5f ); // try again shortly
				inStage = 0;
				break;

			case Stage.Rising:
				// High cover: step out to the peek point first
				if ( soldier.Cover is { Peek: { } peek } && soldier.WorldPosition.WithZ( 0 ).Distance( peek.WithZ( 0 ) ) > 20f && inStage < 1.5f ) break;
				soldier.Movement?.Stop();
				stage = Stage.Up;
				inStage = 0;
				break;

			case Stage.Up:
				if ( spotted is not null )
				{
					if ( soldier.TurnToward( spotted.WorldPosition, 12f ) ) soldier.FireAt( spotted );
				}
				else if ( soldier.Role == SquadRole.Suppress && squad.LastKnown is { } known && squad.SinceSeen < SoldierSettings.SuppressTime )
				{
					if ( soldier.TurnToward( known, 12f ) && soldier.SuppressAt( target, known ) && !saidSuppressing )
						saidSuppressing = SquadCallouts.Say( soldier, Callouts.Suppressing, attempted: true );
				}
				else soldier.TurnToward( threat, 12f );
				if ( inStage >= SoldierSettings.CoverUp + Game.Random.Float( 0f, 0.5f ) ) Back( soldier );
				break;

			case Stage.Peeking:
				soldier.TurnToward( threat, 12f );
				if ( inStage >= 1f ) Back( soldier );
				break;

			case Stage.Returning:
				if ( soldier.Cover is { } home && soldier.WorldPosition.WithZ( 0 ).Distance( home.Position.WithZ( 0 ) ) > 20f && inStage < 1.5f ) break;
				soldier.Movement?.Stop();
				Down();
				break;
		}
		return TaskResult.Running;
	}

	void Rise( MgsvSoldier soldier )
	{
		soldier.Crouched = false;
		if ( soldier.Cover is { Peek: { } peek } ) soldier.Movement?.MoveTo( peek, 8f, soldier.CautionSpeed );
	}

	void Back( MgsvSoldier soldier )
	{
		SquadFire.Release( soldier );
		if ( soldier.Cover is { Peek: not null } cover )
		{
			// Back behind cover crouched, where his set has the crouched walk
			soldier.Crouched = soldier.CanCrouchWalk;
			soldier.Movement?.MoveTo( cover.Position, 8f, soldier.CanCrouchWalk ? soldier.CrouchSpeed : soldier.CautionSpeed );
			stage = Stage.Returning;
			inStage = 0;
		}
		else Down();
	}

	protected override void OnEnd()
	{
		if ( Npc is MgsvSoldier soldier ) SquadFire.Release( soldier );
	}
}

/// <summary>One bound: wait for cover from his partner, call it, run to cover closer to the enemy, then hold there.</summary>
public sealed class SquadBoundTask : BaseTask
{
	TimeSince started;
	Vector3? destination;
	bool spoke;

	protected override void OnStart()
	{
		started = 0;
		destination = null;
		spoke = false;
		if ( Npc is not MgsvSoldier soldier ) return;
		SquadFire.Release( soldier );
		SquadSystem.ReleaseClaim( soldier );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || SquadSchedules.Threat( soldier ) is not { } threat ) return TaskResult.Failed;
		float metre = SoldierSettings.Metre;

		if ( destination is null )
		{
			var partner = soldier.Partner;
			bool covered = !partner.IsValid() || SquadFire.Holds( partner ) || partner.InCover;
			if ( !covered && started < 2f ) return TaskResult.Running;
			if ( !spoke )
			{
				spoke = true;
				if ( !SquadCallouts.Say( soldier, Callouts.CoverMe, attempted: true ) ) SquadCallouts.Say( soldier, Callouts.Moving );
			}
			if ( !SquadSystem.TakeCoverBudget( soldier.Scene ) && started < 2.5f ) return TaskResult.Running;

			soldier.Cover = CoverFinder.Find( soldier, threat, soldier.Squad?.Target, CoverMode.Advance );
			if ( soldier.Cover is { } found )
			{
				SquadSystem.Claim( soldier, found.Position );
				destination = found.Position;
			}
			else
			{
				var toward = ( threat - soldier.WorldPosition ).WithZ( 0 ).Normal;
				destination = soldier.Movement?.ProjectPoint( soldier.WorldPosition + toward * 6f * metre ) ?? soldier.WorldPosition;
			}
			SquadSchedules.Rise( soldier );
			soldier.Movement?.MoveTo( destination.Value, 16f, soldier.RunSpeed );
		}

		bool close = soldier.Squad is { } squad && squad.SinceSeen < 1f && soldier.WorldPosition.Distance( threat ) < SoldierSettings.BoundStop * metre;
		bool arrived = soldier.WorldPosition.WithZ( 0 ).Distance( destination.Value.WithZ( 0 ) ) < 28f;
		if ( !arrived && !close && started < 10f ) return TaskResult.Running;

		soldier.Movement?.Stop();
		soldier.InCover = soldier.Cover is not null && arrived;
		soldier.Crouched = soldier.InCover;
		soldier.SettleRole( SquadRole.Hold );
		return TaskResult.Success;
	}
}

/// <summary>Runs round to the flank point (giving up if the enemy moves off: the squad changes his role).</summary>
public sealed class SquadFlankTask : BaseTask
{
	TimeSince started;
	TimeUntil nextRoute;

	protected override void OnStart()
	{
		started = 0;
		nextRoute = 0;
		if ( Npc is not MgsvSoldier soldier ) return;
		SquadFire.Release( soldier );
		SquadSystem.ReleaseClaim( soldier );
		SquadSchedules.Rise( soldier );
		SquadCallouts.Say( soldier, Callouts.Flanking );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || soldier.OrderPoint is not { } point ) return TaskResult.Failed;
		if ( nextRoute <= 0 )
		{
			nextRoute = 1f;
			soldier.Movement?.MoveTo( point, 40f, soldier.RunSpeed );
		}
		if ( soldier.WorldPosition.WithZ( 0 ).Distance( point.WithZ( 0 ) ) > 60f && started < 25f ) return TaskResult.Running;
		soldier.Movement?.Stop();
		soldier.SettleRole( SquadRole.Suppress );
		return TaskResult.Success;
	}
}

/// <summary>
/// Stops, faces the target, calls "grenade", plays the throw clip, lets go partway through it, and waits for it to end.
/// </summary>
public sealed class SquadThrowGrenadeTask : BaseTask
{
	TimeSince started, sinceThrow;
	bool throwing, thrown;
	float release, length;

	protected override void OnStart()
	{
		started = 0;
		throwing = thrown = false;
		Npc.Movement?.Stop();
		if ( Npc is MgsvSoldier soldier ) SquadSchedules.Rise( soldier );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || soldier.Grenade is not { } plan ) return TaskResult.Failed;
		if ( !throwing )
		{
			bool facing = soldier.TurnToward( plan.Target, 10f );
			var target = soldier.Squad?.Target;
			bool token = !target.IsValid() || SquadFire.TryTakeToken( soldier, target );
			if ( ( !facing || !token ) && started < 2f ) return TaskResult.Running;
			if ( !token ) return Done( soldier );
			// Worked out again from where he stands now
			if ( GrenadePlan.Solve( soldier, plan.Target ) is { } fresh ) soldier.Grenade = plan = fresh;
			throwing = true;
			sinceThrow = 0;
			length = soldier.ActionLength( plan.Clip );
			release = length * plan.ReleaseFraction;
			SquadCallouts.Say( soldier, Callouts.GrenadeOut );
			soldier.PlayAction( plan.Clip );
		}
		if ( !thrown && sinceThrow >= release )
		{
			thrown = true;
			SoldierGrenade.Throw( soldier, plan );
		}
		return sinceThrow >= length ? Done( soldier ) : TaskResult.Running;
	}

	TaskResult Done( MgsvSoldier soldier )
	{
		SquadFire.Release( soldier );
		soldier.Grenade = null;
		soldier.SettleRole( SquadRole.Hold );
		return TaskResult.Success;
	}
}

/// <summary>
/// The leader's hand signals, in turn: he stops, turns to the point (not for the left / right signals, which point
/// off to the side), plays the signal; without the clip he just turns to it for a moment.
/// </summary>
public sealed class SquadGestureTask : BaseTask
{
	(string Role, Vector3 At)? current;
	TimeSince inGesture;
	bool playing;
	float length;

	protected override void OnStart()
	{
		current = null;
		Npc.Movement?.Stop();
		if ( Npc is MgsvSoldier soldier )
		{
			SquadFire.Release( soldier );
			SquadSchedules.Rise( soldier );
		}
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		if ( current is null )
		{
			if ( !soldier.Gestures.TryDequeue( out var next ) ) return TaskResult.Success;
			current = next;
			inGesture = 0;
			playing = false;
			soldier.GestureNow = next.Role;
		}
		var (role, at) = current.Value;
		bool sideways = role is MotionRoles.SignalGoL or MotionRoles.SignalGoR;
		if ( !playing )
		{
			bool facing = sideways || soldier.TurnToward( at, 10f );
			if ( !facing && inGesture < 1.2f ) return TaskResult.Running;
			playing = true;
			inGesture = 0;
			bool has = soldier.HasSequenceSafe( role );
			length = has ? soldier.ActionLength( role ) : 1f;
			if ( has ) soldier.PlayAction( role );
		}
		if ( inGesture >= length + 0.1f ) current = null;
		return TaskResult.Running;
	}
}

/// <summary>Faces the leader while he signals, until he is done.</summary>
public sealed class SquadAwaitSignalTask : BaseTask
{
	TimeSince started;

	protected override void OnStart()
	{
		started = 0;
		Npc.Movement?.Stop();
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		if ( soldier.Squad?.Leader is { } leader && leader.IsValid() ) soldier.TurnToward( leader.WorldPosition, 10f );
		return Time.Now >= soldier.ReleaseAt || started > 8f ? TaskResult.Success : TaskResult.Running;
	}
}

/// <summary>Reached his search point: the leader gives the next.</summary>
public sealed class SquadReachedTask : BaseTask
{
	protected override TaskResult OnUpdate()
	{
		if ( Npc is MgsvSoldier soldier ) soldier.OrderPoint = null;
		return TaskResult.Success;
	}
}

/// <summary>Keeps 3 m behind his partner, and covers his sector (off the partner's facing) when they stop.</summary>
public sealed class SquadFollowTask : BaseTask
{
	TimeSince started;
	TimeUntil nextRoute;

	protected override void OnStart()
	{
		started = 0;
		nextRoute = 0;
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || !soldier.Partner.IsValid() ) return TaskResult.Failed;
		var partner = soldier.Partner;
		float metre = SoldierSettings.Metre;
		var behind = partner.WorldPosition - partner.WorldRotation.Forward * 3f * metre;
		float away = soldier.WorldPosition.WithZ( 0 ).Distance( behind.WithZ( 0 ) );
		if ( away > 1.5f * metre )
		{
			if ( nextRoute <= 0 )
			{
				nextRoute = 0.5f;
				soldier.Movement?.MoveTo( behind, 30f, away > 8f * metre ? soldier.RunSpeed : soldier.CautionSpeed );
			}
		}
		else
		{
			soldier.Movement?.Stop();
			soldier.TurnToward( soldier.WorldPosition + ( partner.WorldRotation * Rotation.FromYaw( soldier.AimYaw ) ).Forward * 100f, 10f );
		}
		return started > 30f ? TaskResult.Success : TaskResult.Running;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}
