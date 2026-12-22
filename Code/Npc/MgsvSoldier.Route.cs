using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>One point of a route the game gives a soldier, on the ground.</summary>
public sealed class SoldierRoutePoint
{
	public Vector3 Position { get; set; }

	/// <summary>He runs from here to the next.</summary>
	public bool Run { get; set; }

	/// <summary>What he stops for here, in turn; empty when he walks on.</summary>
	public List<SoldierRouteStop> Stops { get; set; } = new();
}

public sealed class SoldierRouteStop
{
	public float Seconds { get; set; }

	/// <summary>He stays for good.</summary>
	public bool Forever { get; set; }

	/// <summary>The way he faces, degrees.</summary>
	public float Yaw { get; set; }

	/// <summary>By night he works the searchlight he stands at, over these places (null: straight ahead).</summary>
	public bool Searchlight { get; set; }
	public List<SoldierSweepPoint> Sweep { get; set; }
}

public sealed partial class MgsvSoldier
{
	/// <summary>The route he walks while nothing is up, round and round (host; <see cref="MgsvMapSoldiers"/> sets it). <see cref="RouteIndex"/> is the point he goes to next.</summary>
	internal IReadOnlyList<SoldierRoutePoint> Route { get; set; }

	/// <summary>Which of a level's soldiers he is; -1 for one spawned by hand. Synced so that a new host can give him his route back.</summary>
	[Sync( SyncFlags.FromHost )] public int MapPost { get; set; } = -1;
}

/// <summary>
/// On the route a level gives him: walks to the next point where there is something to do, does it (faces some way for a
/// while, or for good) and goes on. Drawn away by something, he picks the route up where he left it.
/// </summary>
public sealed class SoldierRouteSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not MgsvSoldier { Route: { Count: > 0 } route } soldier ) return;
		// To the next stop, or once round when there is none
		int stop = soldier.RouteIndex % route.Count;
		for ( int n = 1; n < route.Count && route[stop].Stops.Count == 0; n++ ) stop = ( stop + 1 ) % route.Count;
		AddTask( new SoldierRouteTask { Last = stop } );
		foreach ( var what in route[stop].Stops )
		{
			if ( what.Searchlight && SoldierSettings.Night )
			{
				AddTask( new SoldierSearchlightTask { Stop = what } );
				if ( what.Forever ) return;
				continue;
			}
			AddTask( new SoldierFaceTask { Direction = Rotation.FromYaw( what.Yaw ).Forward } );
			// For good is five seconds at a time
			AddTask( new WaitTask( what.Forever ? 5f : what.Seconds ) );
			if ( what.Forever ) break;
		}
		if ( route.Count == 1 && route[0].Stops.Count == 0 ) AddTask( new WaitTask( 5f ) );
		if ( ( route.Count == 1 || route[stop].Stops.Count > 0 ) && soldier.RoutineDue() ) AddTask( new SoldierRoutineTask() );
	}
}

/// <summary>Walks a soldier along his route to one of its points, without halting at those between.</summary>
public sealed class SoldierRouteTask : BaseTask
{
	public int Last { get; set; }

	const float Arrived = 16f, Passing = 40f;
	bool walking;
	TimeUntil waited;

	protected override void OnStart()
	{
		walking = false;
		if ( Npc is not MgsvSoldier { Route: { } route } soldier ) return;
		soldier.RouteIndex %= route.Count;
		// Standing there already
		if ( Distance( soldier, route ) < Passing && soldier.RouteIndex == Last ) return;
		Go( soldier, route );
	}

	static float Distance( MgsvSoldier soldier, IReadOnlyList<SoldierRoutePoint> route )
	{
		var way = route[soldier.RouteIndex].Position - soldier.WorldPosition;
		return MathF.Abs( way.z ) > 80f ? way.Length : way.WithZ( 0 ).Length;
	}

	void Go( MgsvSoldier soldier, IReadOnlyList<SoldierRoutePoint> route )
	{
		walking = true;
		waited = 2f;
		bool run = route[( soldier.RouteIndex + route.Count - 1 ) % route.Count].Run;
		float speed = soldier.Phase >= SoldierPhase.Caution ? soldier.CautionSpeed : run ? soldier.RunSpeed : soldier.WalkSpeed;
		Npc.Movement?.MoveTo( route[soldier.RouteIndex].Position, Arrived, speed );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier { Route: { Count: > 0 } route } soldier ) return TaskResult.Failed;
		if ( !walking ) return Done( soldier, route );
		if ( !Npc.Movement.IsValid() ) return TaskResult.Failed;
		bool last = soldier.RouteIndex == Last;
		if ( Distance( soldier, route ) < ( last ? Arrived : Passing ) || Npc.Movement.Status == MovementLayer.MovementStatus.Arrived )
		{
			if ( last ) return Done( soldier, route );
			soldier.RouteIndex = ( soldier.RouteIndex + 1 ) % route.Count;
			Go( soldier, route );
			return TaskResult.Running;
		}
		if ( Npc.Movement.Status == MovementLayer.MovementStatus.Moving )
		{
			waited = 2f;
			return TaskResult.Running;
		}
		// No way there (up a tower, or something stands in it): after a moment he does what is to be done where he is
		return waited ? Done( soldier, route ) : TaskResult.Running;
	}

	TaskResult Done( MgsvSoldier soldier, IReadOnlyList<SoldierRoutePoint> route )
	{
		// Where he is to stay he comes back to; else, whatever draws him away, he goes on from here
		soldier.RouteIndex = route[Last].Stops.Any( s => s.Forever ) ? Last : ( Last + 1 ) % route.Count;
		return TaskResult.Success;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}
