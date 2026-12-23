using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>
/// A soldier and the anti-aircraft guns that stand about (<see cref="MgsvVehicleDrive.Fixed"/>): on alert, he runs to an
/// empty one nearby that can reach whoever it is, sits down at it and fires it, until the alert is over, they come too
/// close, or he hasn't seen them for a while.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>How far he runs for a gun, and how far from it whom he is after must be, metres.</summary>
	const float GunReach = 25f, GunNearest = 10f, GunFarthest = 300f;

	/// <summary>Driven off a gun, or not getting to one, he leaves guns alone this long; seeing nobody this long, he gets up; seconds.</summary>
	const float GunRest = 20f, GunPatience = 15f;

	TimeUntil gunRest;
	TimeSince sinceCrowded, sinceGunTarget;

	Vector3? Threat => Awareness == SoldierAwareness.Spotted && SpottedTarget.IsValid() ? TargetPoint : LastKnown + Vector3.Up * 40f;

	/// <summary>Host: the gun he would man now; null when there is none, or no need.</summary>
	MgsvVehicleDrive GunToMan()
	{
		if ( Phase != SoldierPhase.Alert || !gunRest || Threat is not { } threat ) return null;
		float metre = SoldierSettings.Metre;
		return Scene.GetAllComponents<MgsvVehicleDrive>().Where( g => g.WorldPosition.Distance( WorldPosition ) < GunReach * metre
			&& IsFree( g, Faction == Factions.Ally ) && ( !g.Coming.IsValid() || g.Coming == this || g.ComingUntil )
			&& ( !Following || Leader.WorldPosition.Distance( g.WorldPosition ) < Leash * metre )
			&& threat.Distance( g.WorldPosition ) is var far && far > GunNearest * metre && far < GunFarthest * metre && Reaches( g, threat ) )
			.MinBy( g => g.WorldPosition.Distance( WorldPosition ) );
	}

	/// <summary>
	/// A gun nobody is at: one that stands still, or (<paramref name="parked"/>, for the friendly ones: a level's own
	/// soldiers leave its vehicles be) a parked vehicle's, where the gunner's seat isn't the driver's.
	/// </summary>
	internal static bool IsFree( MgsvVehicleDrive gun, bool parked ) => gun.IsValid() && !gun.Disabled && gun.GunnerSeat.IsValid() && !gun.GunnerSeat.IsOccupied
		&& ( gun.Fixed || parked && gun.Wheels.Count > 0 && gun.GunnerSeat != gun.Seat && !( gun.Seat.IsValid() && gun.Seat.IsOccupied ) && Slow( gun.GameObject ) && gun.Armed );

	/// <summary>Nothing of the level stands between the gun and there.</summary>
	bool Reaches( MgsvVehicleDrive gun, Vector3 threat )
	{
		var hit = Scene.Trace.Ray( gun.WorldPosition + Vector3.Up * 62f, threat ).WithTag( "world" ).WithoutTags( "playerclip", "noclip" ).Run();
		return !hit.Hit || hit.Fraction > 0.95f;
	}

	/// <summary>Host: the gun took him too long, or there is no way to it.</summary>
	internal void GiveUpGun() => gunRest = GunRest;

	protected override void OnSeatEnter( BaseChair chair )
	{
		base.OnSeatEnter( chair );
		sinceCrowded = 0;
		sinceGunTarget = 0;
	}

	/// <summary>Host, sitting at such a gun: gets up when there is nothing more to do there.</summary>
	void MindGun()
	{
		if ( GetComponentInParent<MgsvVehicleDrive>() is not { } gun || !gun.Fixed && !MansAlone ) return;
		if ( SeesTarget ) sinceGunTarget = 0;
		if ( Threat is not { } threat || threat.Distance( gun.WorldPosition ) > GunNearest * 0.6f * SoldierSettings.Metre ) sinceCrowded = 0;
		if ( Phase == SoldierPhase.Alert && sinceCrowded < 1.5f && sinceGunTarget < GunPatience ) return;
		gunRest = GunRest;
		ExitSeat( null );
	}
}

/// <summary>Runs to a gun and sits down at it.</summary>
public sealed class SoldierManGunSchedule : BaseSchedule
{
	public MgsvVehicleDrive Gun { get; set; }
	public override bool Interruptible => false;

	/// <summary>He got there.</summary>
	internal bool There { get; set; }

	protected override void OnStart()
	{
		There = false;
		if ( Npc is not MgsvSoldier soldier || !Gun.IsValid() ) return;
		Gun.Coming = soldier;
		Gun.ComingUntil = SoldierGunTask.Longest;
		AddTask( new SoldierGunTask { Schedule = this } );
	}

	bool Free => MgsvSoldier.IsFree( Gun, Npc is MgsvSoldier { Faction: Factions.Ally } );

	protected override bool ShouldCancel() => !Free;

	protected override void OnEnd()
	{
		if ( Npc is not MgsvSoldier { IsSeated: false } soldier ) return;
		if ( Gun.IsValid() && Gun.Coming == soldier ) Gun.Coming = null;
		if ( !There || !Free ) return;
		if ( soldier.EnterSeat( Gun.GunnerSeat ) ) soldier.MansAlone = true;
		else soldier.GiveUpGun();
	}
}

/// <summary>The run to the gun: to behind its seat, or as near as he gets.</summary>
public sealed class SoldierGunTask : BaseTask
{
	internal const float Longest = 12f;

	public SoldierManGunSchedule Schedule { get; set; }

	const float Near = 110f;
	TimeSince running;

	protected override void OnStart()
	{
		running = 0;
		if ( Npc is not MgsvSoldier soldier || !Schedule.Gun.IsValid() ) return;
		var behind = Schedule.Gun.GunnerSeat.ExitPoints?.FirstOrDefault() is { } exit && exit.IsValid() ? exit.WorldPosition : Schedule.Gun.WorldPosition;
		soldier.Movement?.MoveTo( soldier.Scene.NavMesh.GetClosestPoint( behind, 100f ) ?? behind, 24f, soldier.RunSpeed );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || !Schedule.Gun.IsValid() || !soldier.Movement.IsValid() ) return TaskResult.Failed;
		var seat = Schedule.Gun.GunnerSeat.WorldPosition;
		if ( soldier.WorldPosition.WithZ( 0 ).Distance( seat.WithZ( 0 ) ) < Near && MathF.Abs( soldier.WorldPosition.z - Schedule.Gun.WorldPosition.z ) < 60f )
		{
			Schedule.There = true;
			return TaskResult.Success;
		}
		if ( running < 0.5f || running < Longest && soldier.Movement.Status == MovementLayer.MovementStatus.Moving ) return TaskResult.Running;
		soldier.GiveUpGun();
		return TaskResult.Failed;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}
