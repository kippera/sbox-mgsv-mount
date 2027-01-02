using FoxEngine.Formats;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>
/// A soldier and the guns that stand about (<see cref="MgsvVehicleDrive.Fixed"/>: anti-aircraft guns, machine guns on
/// tripods, mortars): on alert, he runs to an empty one nearby that can reach whoever it is, mans it and fires it, until
/// the alert is over, they come too close, or he hasn't seen them for a while. A mortar needs nobody in sight: one of
/// those in the fight asks for it over the radio, or the post orders it, and its gunner shells where they were last
/// known to be (<see cref="SoldierSettings.Mortars"/>).
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>How far he runs for a gun, and how far from it whom he is after must be, metres.</summary>
	const float GunReach = 25f, GunNearest = 10f, GunFarthest = 300f;

	/// <summary>Driven off a gun, or not getting to one, he leaves guns alone this long; seeing nobody this long, he gets up; seconds.</summary>
	const float GunRest = 20f, GunPatience = 15f;

	/// <summary>How far he runs for a mortar, how far from it whom it's for must be (and how near they drive him off it), and how near his own a round may come down, metres.</summary>
	const float MortarReach = 40f, MortarNearest = 40f, MortarCrowded = 18f, MortarFarthest = 380f, MortarClear = 14f;

	/// <summary>Seconds he waits for the word to begin, from reaching the mortar at the longest.</summary>
	const float MortarWord = 9f;

	bool lobReported;
	TimeSince sinceAtGun, sinceLobWord;
	int lobsBefore;

	/// <summary>Host: where a mortar he mans shells: whom he sees, else where his side last knew them to be.</summary>
	internal Vector3? LobTarget => Phase != SoldierPhase.Alert ? null : Awareness == SoldierAwareness.Spotted && SpottedTarget.IsValid() ? SpottedTarget.WorldPosition : LastKnown;

	/// <summary>Host: he has the word to fire, it's in reach, nothing is over the muzzle and none of his own are near where it comes down.</summary>
	internal bool MayLob( Vector3 at, MgsvVehicleGun mortar )
	{
		float metre = SoldierSettings.Metre;
		if ( !lobReported || sinceLobWord < 2.5f || HoldsFire ) return false;
		float far = at.WithZ( 0f ).Distance( mortar.WorldPosition.WithZ( 0f ) );
		if ( far < mortar.MinRange || far > mortar.MaxRange ) return false;
		if ( Scene.GetAllComponents<MgsvSoldier>().Any( s => s != this && s.Health > 0 && s.Faction == Faction && s.WorldPosition.Distance( at ) < MortarClear * metre ) ) return false;
		if ( Faction == Factions.Ally && Scene.GetAllComponents<PlayerController>().Any( p => p.WorldPosition.Distance( at ) < MortarClear * metre ) ) return false;
		var muzzle = mortar.Muzzle( out var way );
		return !Scene.Trace.Ray( muzzle + way * 12f, muzzle + way * 15f * metre ).WithTag( "world" ).WithoutTags( "playerclip", "noclip" ).Run().Hit;
	}

	/// <summary>Host: a mortar is worth manning: someone else is there to fight meanwhile, and he isn't in the thick of it himself.</summary>
	bool WantsMortar( MgsvVehicleDrive mortar, Vector3 threat )
	{
		float metre = SoldierSettings.Metre;
		if ( !SoldierSettings.Mortars || LobTarget is null || SeesTarget && threat.Distance( WorldPosition ) < MortarNearest * metre ) return false;
		return Scene.GetAllComponents<MgsvSoldier>().Any( s => s != this && s.Health > 0 && !s.KnockedOut && !s.IsSeated && s.Faction == Faction && s.Phase == SoldierPhase.Alert
			&& s.WorldPosition.Distance( mortar.WorldPosition ) < SoldierSettings.RadioRange * metre );
	}

	/// <summary>Host: he sets off for a mortar: who sees them asks for it over the radio, else the post orders it.</summary>
	internal void OrderMortar()
	{
		var asks = Scene.GetAllComponents<MgsvSoldier>().Where( s => s != this && s.Faction == Faction && s.Health > 0 && s.SeesTarget && !s.IsSeated )
			.MinBy( s => s.WorldPosition.Distance( WorldPosition ) );
		if ( asks is null || !SoldierRadio.Report( asks, RadioLines.MortarAsk ) ) SoldierRadio.Report( this, RadioLines.MortarOrder );
	}

	/// <summary>Host: he sits at a mortar that has shelled them.</summary>
	bool Shelled => IsSeated && MgsvVehicle.Manned( Seat ) is { Lobbed: true } mortar && mortar.Shots > lobsBefore;

	/// <summary>He mans what one stands at (a machine gun on its tripod, a mortar).</summary>
	bool StandsManning => IsSeated && Seat is { SitPose: BaseChair.AnimatorSitPose.Standing };

	TimeUntil gunRest;
	TimeSince sinceCrowded, sinceGunTarget;

	Vector3? Threat => Awareness == SoldierAwareness.Spotted && SpottedTarget.IsValid() ? TargetPoint : LastKnown + Vector3.Up * 40f;

	/// <summary>Host: the gun he would man now; null when there is none, or no need.</summary>
	MgsvVehicleDrive GunToMan()
	{
		if ( Phase != SoldierPhase.Alert || !gunRest || Threat is not { } threat ) return null;
		float metre = SoldierSettings.Metre;
		return Scene.GetAllComponents<MgsvVehicleDrive>().Where( g => g.WorldPosition.Distance( WorldPosition ) < ( g.Lobs ? MortarReach : GunReach ) * metre
			&& IsFree( g, Faction == Factions.Ally ) && ( !g.Coming.IsValid() || g.Coming == this || g.ComingUntil )
			&& ( !Following || Leader.WorldPosition.Distance( g.WorldPosition ) < Leash * metre )
			&& threat.Distance( g.WorldPosition ) is var far && ( g.Lobs
				? far > MortarNearest * metre && far < MortarFarthest * metre && WantsMortar( g, threat )
				: far > GunNearest * metre && far < GunFarthest * metre && Reaches( g, threat ) ) )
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
		sinceAtGun = 0;
		lobReported = false;
		lobsBefore = MgsvVehicle.Manned( chair )?.Shots ?? 0;
	}

	/// <summary>Host, sitting at such a gun: gets up when there is nothing more to do there.</summary>
	void MindGun()
	{
		if ( GetComponentInParent<MgsvVehicleDrive>() is not { } gun || !gun.Fixed && !MansAlone ) return;
		if ( gun.Lobs && Phase == SoldierPhase.Alert && !lobReported && ( SoldierRadio.Report( this, RadioLines.MortarReady ) || sinceAtGun > MortarWord ) )
		{
			lobReported = true;
			sinceLobWord = 0;
		}
		if ( SeesTarget || gun.Lobs ) sinceGunTarget = 0;
		if ( Threat is not { } threat || threat.Distance( gun.WorldPosition ) > ( gun.Lobs ? MortarCrowded : GunNearest * 0.6f ) * SoldierSettings.Metre ) sinceCrowded = 0;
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
		if ( Gun.Lobs ) soldier.OrderMortar();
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

	/// <summary>How near he must get: to a seat he climbs into, or to where he stands.</summary>
	float Near => Schedule.Gun.GunnerSeat.SitPose == BaseChair.AnimatorSitPose.Standing ? 60f : 110f;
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
