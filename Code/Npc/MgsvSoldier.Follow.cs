using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>
/// A friendly soldier (Diamond Dogs' staff) who follows a player: pressed, he comes along, pressed again, he stays where
/// he is. Following, he keeps to his leader's pace and stance, takes a free seat in whatever the leader sits in (at the
/// guns first) and gets out after them, mans guns nearby in a fight, and otherwise fights from where he is without
/// straying. While the leader crouches he holds his fire at those who haven't noticed anything. The driver's seat he
/// leaves alone.
/// </summary>
public sealed partial class MgsvSoldier : Component.IPressable
{
	/// <summary>Further than this from his leader he drops what he's doing and catches up, till he's this near again; metres.</summary>
	const float Leash = 20f, LeashBack = 9f;

	/// <summary>How far he runs to a vehicle his leader sits in, metres.</summary>
	const float RideReach = 40f;

	/// <summary>How long he stays on alert once nobody is in sight, seconds: he comes along rather than hunting.</summary>
	const float FollowerCalms = 10f;

	/// <summary>The player he follows, or null.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject Leader { get; private set; }

	internal bool Following => Leader.IsValid();
	internal PlayerController LeaderPlayer => Leader.IsValid() ? Leader.GetComponent<PlayerController>() : null;
	internal bool CanFollow => Faction == Factions.Ally && !KnockedOut && !HeldUp && Health > 0;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( OrdersDown( e.Source as PlayerController ) ) return new IPressable.Tooltip( "Get Down!", "arrow_downward", null );
		if ( e.Source is PlayerController close && CqcWithin( close ) )
			return CqcFromBehind( close ) ? new IPressable.Tooltip( "Grab", "pan_tool", null ) : new IPressable.Tooltip( "Throw", "sports_martial_arts", null );
		if ( !CanFollow || e.Source is not PlayerController player ) return null;
		return Leader == player.GameObject ? new IPressable.Tooltip( "Stop Following", "person_off", null ) : new IPressable.Tooltip( "Follow", "follow_the_signs", null );
	}

	bool IPressable.CanPress( IPressable.Event e ) => e.Source is PlayerController player && ( CanFollow || OrdersDown( player ) || CqcWithin( player ) );

	/// <summary>Held up, whoever is in front of him tells him to lie down; from behind they take hold of him.</summary>
	bool OrdersDown( PlayerController player ) => CanOrderDown && player.IsValid() && !( CqcWithin( player ) && CqcFromBehind( player ) );

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source as PlayerController;
		if ( OrdersDown( player ) ) OrderDown( e.Source.GameObject );
		else if ( CqcWithin( player ) ) Scene.GetSystem<SoldierCqc>()?.Begin( this, player );
		else ToggleFollow( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void ToggleFollow( GameObject presser )
	{
		if ( !CanFollow || !presser.IsValid() || presser.GetComponent<PlayerController>() is not { } player ) return;
		// Only for oneself
		if ( Rpc.Caller is not null && player.Network.Owner != Rpc.Caller ) return;
		if ( Leader == player.GameObject ) StopFollowing();
		else Follow( player.GameObject );
	}

	bool followed, strayed;
	TimeSince sinceTogether;
	TimeUntil rideRest, nextGunLook;

	/// <summary>Host: comes along with <paramref name="player"/>.</summary>
	void Follow( GameObject player )
	{
		LeaveSquad();
		StandDownFromCheck();
		Leader = player;
		followed = true;
		strayed = false;
		sinceTogether = 0;
		SoldierVoice.Say( this, Callouts.Moving );
		if ( !Reacting ) EndCurrentSchedule();
	}

	/// <summary>Host: stays where he is from now on (in his seat, if he's in one).</summary>
	void StopFollowing()
	{
		Leader = null;
		followed = false;
		Crouched = false;
		KeepPost();
		if ( !Reacting ) EndCurrentSchedule();
	}

	/// <summary>Where he stands is his post now.</summary>
	void KeepPost()
	{
		Post = WorldPosition;
		PostRotation = Rotation.FromYaw( WorldRotation.Yaw() );
	}

	/// <summary>Host, a few times a second: is his leader still there, is he getting in or out, is there something better to do?</summary>
	void MindLeader()
	{
		if ( !followed ) return;
		// Gone, dead, or he has changed sides
		if ( Faction != Factions.Ally || LeaderPlayer is null || !IsLiveTarget( Leader ) ) { StopFollowing(); return; }
		if ( IsSeated ) { MindRide(); return; }
		if ( Reacting ) return;

		float gap = Leader.WorldPosition.Distance( WorldPosition ) / SoldierSettings.Metre;
		if ( gap > Leash ) strayed = true;
		else if ( gap < LeashBack ) strayed = false;
		bool fight = ShouldFight;
		if ( ActiveSchedule is SoldierFollowSchedule )
		{
			if ( SeatToTake() is not null || !strayed && ( fight || GunNow() is not null ) ) EndCurrentSchedule();
		}
		else if ( ActiveSchedule is SoldierFightSchedule )
		{
			if ( strayed || !fight || SeatToTake() is not null || GunNow() is not null ) EndCurrentSchedule();
		}
		else if ( strayed && ActiveSchedule is SoldierManGunSchedule ) EndCurrentSchedule();
	}

	/// <summary>A gun to man in this fight (looked for once a second).</summary>
	MgsvVehicleDrive GunNow()
	{
		if ( nextGunLook > 0 || HoldsFire ) return null;
		nextGunLook = 1f;
		return GunToMan();
	}

	/// <summary>What he does while he follows somebody; null when he doesn't.</summary>
	BaseSchedule SelectFollowing()
	{
		if ( !Following ) return null;
		if ( SeatToTake() is { } seat )
		{
			var board = GetSchedule<SoldierBoardSchedule>();
			board.Seat = seat;
			return board;
		}
		if ( !strayed && !HoldsFire && GunToMan() is { } gun )
		{
			var man = GetSchedule<SoldierManGunSchedule>();
			man.Gun = gun;
			return man;
		}
		if ( !strayed && ShouldFight )
		{
			var fight = GetSchedule<SoldierFightSchedule>();
			fight.Target = SpottedTarget;
			return fight;
		}
		return GetSchedule<SoldierFollowSchedule>();
	}

	/// <summary>Following, he stops to fight only those he may shoot at and can reach from where he is.</summary>
	bool ShouldFight => Awareness == SoldierAwareness.Spotted && SpottedTarget.IsValid() && !HoldsFire
		&& SpottedTarget.WorldPosition.Distance( WorldPosition ) < Reach * 0.85f * SoldierSettings.Metre;

	/// <summary>His leader is sneaking (crouched) and whom he sees suspects nothing: he keeps quiet, unless he's shot at.</summary>
	internal bool HoldsFire => LeaderPlayer is { IsDucking: true } leader && !leader.GetComponentInParent<BaseChair>().IsValid() && SinceShotAt > 5f
		&& ( !SpottedTarget.IsValid() || SpottedTarget.GetComponent<MgsvSoldier>() is { Phase: < SoldierPhase.Evasion } );

	// Riding along ------------------------------------------------------------------------------------------------

	/// <summary>The seat he is on his way to, so that no other takes it.</summary>
	internal BaseChair RideTarget { get; set; }

	/// <summary>Host: he went to the gun he sits at by himself (<see cref="GunToMan"/>), not along with anyone.</summary>
	internal bool MansAlone { get; set; }

	internal void GiveUpRide( float seconds ) => rideRest = seconds;

	static bool Slow( GameObject root ) => root.GetComponent<Rigidbody>() is not { } body || !body.IsValid() || body.Velocity.Length < 3f * SoldierSettings.Metre;

	/// <summary>Host: a free seat in what his leader sits in: the gunner's if it has guns, else the nearest; never the driver's.</summary>
	BaseChair SeatToTake()
	{
		if ( IsSeated || !rideRest || !Following || Leader.GetComponentInParent<BaseChair>() is not { } his ) return null;
		var root = his.GameObject.Root;
		if ( !Slow( root ) || root.WorldPosition.Distance( WorldPosition ) > RideReach * SoldierSettings.Metre ) return null;
		var drive = root.GetComponentInChildren<MgsvVehicleDrive>();
		if ( drive.IsValid() && drive.Disabled ) return null;
		BaseChair best = null;
		float nearest = float.MaxValue;
		foreach ( var chair in root.GetComponentsInChildren<BaseChair>() )
		{
			if ( chair == his || chair.IsOccupied || drive.IsValid() && chair == drive.Seat ) continue;
			if ( Scene.GetAllComponents<MgsvSoldier>().Any( s => s != this && s.RideTarget == chair ) ) continue;
			float far = chair.WorldPosition.Distance( WorldPosition );
			if ( drive.IsValid() && chair == drive.GunnerSeat && drive.Armed ) far -= 1e5f;
			if ( far < nearest ) { nearest = far; best = chair; }
		}
		return best;
	}

	/// <summary>Host, seated: out again once his leader is, when it has slowed down and there is ground to step on.</summary>
	void MindRide()
	{
		if ( Leader.GetComponentInParent<BaseChair>() is { } his && his.GameObject.Root == GameObject.Root )
		{
			sinceTogether = 0;
			MansAlone = false;
			return;
		}
		if ( MansAlone && Leader.WorldPosition.Distance( WorldPosition ) < Leash * SoldierSettings.Metre ) return;
		if ( sinceTogether < 1f || !Slow( GameObject.Root ) || Seat is not { } chair ) return;
		var step = chair.FindBestExitPoint();
		if ( !Scene.Trace.Ray( step + Vector3.Up * 20f, step + Vector3.Down * 2.5f * SoldierSettings.Metre ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger", "playerclip" ).Run().Hit ) return;
		rideRest = 2f;
		ExitSeat( null );
	}
}

/// <summary>Along with his leader, until something else comes up (<see cref="MgsvSoldier"/> ends it).</summary>
public sealed class SoldierFollowSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Ambient;
	public override bool Interruptible => false;
	protected override void OnStart() => AddTask( new SoldierFollowTask() );
	protected override bool ShouldCancel() => Npc is not MgsvSoldier { Following: true };
}

/// <summary>
/// Keeps a few metres from the leader at their pace, crouched when they are, a little further behind the faster they go;
/// makes room when they walk into him; standing, he watches a side the leader doesn't.
/// </summary>
public sealed class SoldierFollowTask : BaseTask
{
	// Each keeps a slightly different distance and side, so that several don't stand on one spot
	readonly float own = Game.Random.Float();
	readonly float side = Game.Random.Int( 1 ) == 0 ? -1f : 1f;

	bool walking, turning;
	float room;
	TimeUntil nextRoute, stepping;
	TimeSince still;

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || soldier.LeaderPlayer is not { } leader || !soldier.Movement.IsValid() ) return TaskResult.Failed;
		float metre = SoldierSettings.Metre;
		var to = leader.WorldPosition - soldier.WorldPosition;
		bool aboard = leader.GetComponentInParent<BaseChair>().IsValid();
		float gap = MathF.Max( 0f, to.Length / metre - ( aboard ? room : 0f ) );
		float stop = 2.2f + own * 1.3f;
		float pace = leader.Velocity.WithZ( 0 ).Length;

		if ( !walking && gap > stop + 1.8f ) { walking = true; nextRoute = 0; }
		else if ( walking && gap <= stop ) { walking = false; soldier.Movement.Stop(); still = 0; }

		bool crouched = leader.IsDucking && !aboard && gap < 10f && ( !walking || soldier.CanCrouchWalk );
		if ( soldier.Crouched != crouched ) soldier.Crouched = crouched;

		if ( walking )
		{
			if ( nextRoute > 0 ) return TaskResult.Running;
			// No way there (they are on a roof, or in the air): he waits, and tries again now and then
			bool lost = soldier.Movement.Status == MovementLayer.MovementStatus.Failed;
			nextRoute = lost ? 1.5f : 0.35f;
			if ( aboard ) room = leader.GameObject.Root.GetBounds().Size.WithZ( 0 ).Length * 0.5f / metre;
			// Their pace, faster the further behind he is, so that he trails them rather than stopping and starting
			float speed = MathF.Max( pace * ( 0.85f + 0.15f * ( gap - stop ) ), MathX.Lerp( soldier.WalkSpeed, soldier.RunSpeed, Math.Clamp( ( gap - stop - 1f ) / 6f, 0f, 1f ) ) );
			speed = crouched ? Math.Clamp( speed, soldier.CrouchSpeed, soldier.CrouchSpeed * 1.8f ) : Math.Clamp( speed, soldier.WalkSpeed, soldier.RunSpeed * 1.4f );
			soldier.Movement.MoveTo( soldier.Scene.NavMesh.GetClosestPoint( leader.WorldPosition, 200f ) ?? leader.WorldPosition, ( stop - 0.2f + ( aboard ? room : 0f ) ) * metre, speed );
			return TaskResult.Running;
		}

		// They walk into him: a step back, his eyes on them
		if ( !aboard && stepping <= 0 && to.WithZ( 0 ).Length < 0.9f * metre && MathF.Abs( to.z ) < 1.5f * metre )
		{
			stepping = 0.8f;
			soldier.SteppingBack = 0.8f;
			var away = to.WithZ( 0 ).Length > 1f ? -to.WithZ( 0 ).Normal : -soldier.WorldRotation.Forward;
			soldier.Movement.MoveTo( soldier.WorldPosition + away * 1.4f * metre, 8f, soldier.WalkSpeed, leader.GameObject );
			return TaskResult.Running;
		}
		if ( stepping > 0 ) return TaskResult.Running;

		if ( soldier.Awareness == SoldierAwareness.Spotted ) soldier.TurnToward( soldier.TargetPoint );
		else if ( still > 1.2f )
		{
			var way = Rotation.FromYaw( leader.EyeAngles.yaw + side * ( 35f + own * 55f ) );
			if ( soldier.WorldRotation.Distance( way ) > 50f ) turning = true;
			if ( turning ) turning = !soldier.TurnToward( soldier.WorldPosition + way.Forward * 100f );
		}
		return TaskResult.Running;
	}

	protected override void OnEnd()
	{
		Npc.Movement?.Stop();
		if ( Npc is MgsvSoldier soldier ) soldier.Crouched = false;
	}
}

/// <summary>Runs to a free seat in what his leader sits in, and gets in.</summary>
public sealed class SoldierBoardSchedule : BaseSchedule
{
	public BaseChair Seat { get; set; }
	public override bool Interruptible => false;

	/// <summary>He got there; or there is no way.</summary>
	internal bool There { get; set; }
	internal bool Stuck { get; set; }

	protected override void OnStart()
	{
		There = Stuck = false;
		if ( Npc is not MgsvSoldier soldier || !Seat.IsValid() ) return;
		soldier.RideTarget = Seat;
		AddTask( new SoldierBoardTask { Schedule = this } );
	}

	protected override bool ShouldCancel() => !Seat.IsValid() || Seat.IsOccupied || Npc is not MgsvSoldier { Following: true };

	protected override void OnEnd()
	{
		if ( Npc is not MgsvSoldier soldier ) return;
		soldier.RideTarget = null;
		if ( soldier.IsSeated ) return;
		if ( Stuck ) soldier.GiveUpRide( 4f );
		else if ( There && Seat.IsValid() && !Seat.IsOccupied && !soldier.EnterSeat( Seat ) ) soldier.GiveUpRide( 1f );
	}
}

/// <summary>The run to the vehicle: beside the seat's way in, or against its side.</summary>
public sealed class SoldierBoardTask : BaseTask
{
	const float Longest = 15f;

	public SoldierBoardSchedule Schedule { get; set; }

	TimeSince running;
	TimeUntil nextRoute;

	protected override void OnStart() => running = 0;

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || !Schedule.Seat.IsValid() || !soldier.Movement.IsValid() ) return TaskResult.Failed;
		if ( running > Longest )
		{
			Schedule.Stuck = true;
			return TaskResult.Failed;
		}
		var seat = Schedule.Seat;
		var at = soldier.WorldPosition;
		var door = seat.ExitPoints?.Where( e => e.IsValid() ).Select( e => e.WorldPosition ).OrderBy( p => p.Distance( at ) ).Cast<Vector3?>().FirstOrDefault() ?? seat.WorldPosition;
		if ( nextRoute > 0 && soldier.Movement.Status == MovementLayer.MovementStatus.Moving && door.Distance( at ) > 70f ) return TaskResult.Running;

		var hull = seat.GameObject.Root.GetBounds();
		if ( door.Distance( at ) < 70f || hull.ClosestPoint( at + Vector3.Up * 30f ).Distance( at + Vector3.Up * 30f ) < 45f && MathF.Abs( hull.Mins.z - at.z ) < 80f )
		{
			Schedule.There = true;
			return TaskResult.Success;
		}
		if ( nextRoute > 0 ) return TaskResult.Running;
		nextRoute = 0.5f;
		soldier.Movement.MoveTo( soldier.Scene.NavMesh.GetClosestPoint( door, 150f ) ?? door, 20f, soldier.RunSpeed );
		return TaskResult.Running;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}
