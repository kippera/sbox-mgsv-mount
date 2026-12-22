using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>A place a route has a soldier shine a searchlight on, and how long, seconds.</summary>
public sealed class SoldierSweepPoint
{
	public Vector3 Position { get; set; }
	public float Seconds { get; set; }
}

/// <summary>
/// A soldier at a searchlight (<see cref="MgsvMapSearchlight"/>), by night, where his route puts him: he sweeps it over the
/// places the game gives him. Something noticed, he shines it there; on alert he keeps it on them, or on where he last
/// knew them to be, for the others to see by, as long as it reaches and they aren't right below him.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>How near he must stand to work one, and whom he'd rather shoot at, metres.</summary>
	const float SearchlightReach = 2.5f, SearchlightNearest = 15f;

	/// <summary>Host: the searchlight he stands at, free for him to work; null by day.</summary>
	internal MgsvMapSearchlight SearchlightHere()
	{
		if ( !SoldierSettings.Night ) return null;
		return Scene.GetAllComponents<MgsvMapSearchlight>().Where( l => l.IsFree( this ) && l.Head.WorldPosition.Distance( WorldPosition + Vector3.Up * 40f ) < SearchlightReach * SoldierSettings.Metre )
			.MinBy( l => l.Head.WorldPosition.Distance( WorldPosition ) );
	}

	/// <summary>Host: what he'd keep the light on: whom he is after, or what he noticed.</summary>
	internal Vector3? SearchlightGoal => Phase >= SoldierPhase.Evasion || Awareness == SoldierAwareness.Spotted ? Threat : CheckPoint;

	/// <summary>Host: at a searchlight, with something to shine it on.</summary>
	bool KeepsSearchlight() => Route is { Count: > 0 } && SearchlightGoal is { } goal && SearchlightHere() is { } light && light.CanReach( goal )
		&& goal.Distance( WorldPosition ) > SearchlightNearest * SoldierSettings.Metre;

	/// <summary>The searchlight he works, for what he sees by it.</summary>
	MgsvMapSearchlight Searchlight => Scene.GetAllComponents<MgsvMapSearchlight>().FirstOrDefault( l => l.Operator == this && l.On );
}

/// <summary>Works the searchlight he stands at, as his route has it: from one place to the next, for as long as he is to.</summary>
public sealed class SoldierSearchlightTask : BaseTask
{
	public SoldierRouteStop Stop { get; set; }

	/// <summary>How fast he sweeps it, degrees a second.</summary>
	const float SweepSpeed = 10f;

	int point;
	bool there;
	TimeUntil leaves;
	TimeSince started;

	protected override void OnStart()
	{
		started = 0;
		there = false;
		point = 0;
		Npc.Movement?.Stop();
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		if ( !Stop.Forever && started > Stop.Seconds ) return TaskResult.Success;
		var ahead = Rotation.FromYaw( Stop.Yaw ).Forward;
		if ( soldier.SearchlightHere() is not { } light )
		{
			// Broken, or no power: he only stands guard
			soldier.TurnToward( soldier.WorldPosition + ahead * 100f );
			return started > 5f ? TaskResult.Success : TaskResult.Running;
		}
		// Nowhere given: straight ahead, at the ground some way off
		var target = Stop.Sweep is { Count: > 0 } sweep ? sweep[point % sweep.Count].Position : light.Head.WorldPosition + ( ahead * 25f + Vector3.Down * 5f ) * SoldierSettings.Metre;
		soldier.TurnToward( target );
		if ( !light.Work( soldier, target, SweepSpeed ) ) return TaskResult.Running;
		if ( !there )
		{
			there = true;
			leaves = Stop.Sweep is { Count: > 0 } way ? MathF.Max( way[point % way.Count].Seconds, 0.5f ) : 5f;
		}
		else if ( leaves )
		{
			there = false;
			point++;
		}
		return TaskResult.Running;
	}
}

/// <summary>Keeps the searchlight on whom he is after, or on what he noticed until he is satisfied there is nothing.</summary>
public sealed class SoldierSearchlightSchedule : BaseSchedule
{
	public override bool Interruptible => false;

	/// <summary>He starts first, at something at this point.</summary>
	public Vector3? Startle { get; set; }

	protected override void OnStart()
	{
		if ( Startle is { } at ) AddTask( new SoldierNoticeTask { Point = at } );
		AddTask( new SoldierFollowLightTask() );
	}
}

public sealed class SoldierFollowLightTask : BaseTask
{
	/// <summary>How fast he swings it onto something, degrees a second, and how long he looks at a place where he noticed something.</summary>
	const float FollowSpeed = 40f, CheckSeconds = 10f;

	/// <summary>Not knowing where they are now, he searches this far round where they were, metres.</summary>
	const float SearchMetres = 5f;

	TimeSince started;
	TimeUntil next;
	Vector3 off;

	protected override void OnStart()
	{
		started = 0;
		next = 2f;
		off = Vector3.Zero;
		Npc.Movement?.Stop();
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		if ( soldier.SearchlightGoal is not { } goal || soldier.SearchlightHere() is not { } light || !light.CanReach( goal ) ) return TaskResult.Success;
		if ( soldier.SeesTarget ) off = Vector3.Zero;
		else if ( next )
		{
			next = Game.Random.Float( 1.5f, 3f );
			off = ( Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * Game.Random.Float( 0f, SearchMetres ) * SoldierSettings.Metre ).WithZ( 0 );
		}
		light.Work( soldier, goal + off, FollowSpeed );
		soldier.TurnToward( goal );
		if ( soldier.Phase >= SoldierPhase.Evasion || soldier.Awareness == SoldierAwareness.Spotted ) return started > 5f ? TaskResult.Success : TaskResult.Running;
		if ( started < CheckSeconds ) return TaskResult.Running;
		soldier.StandDownFromCheck();
		return TaskResult.Success;
	}
}
