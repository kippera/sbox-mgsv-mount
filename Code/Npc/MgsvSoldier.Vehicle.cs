using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

public sealed partial class MgsvSoldier
{
	/// <summary>
	/// Host, while he sits in a chair (a vehicle's crew, <see cref="MgsvVehicle"/>): he keeps looking and listening as he
	/// does on foot (his alert phase too), so the vehicle he mans can aim its guns at whom he's spotted
	/// (<see cref="MgsvVehicleDrive.GunnerSeat"/>); he picks no schedule till he's out.
	/// </summary>
	protected override void SeatedThink()
	{
		if ( KnockedOut ) { nextScan = ScanInterval; SeatFiring = false; return; }
		FireFromSeat();
		if ( nextScan > 0 ) return;
		float dt = ScanInterval - nextScan;
		nextScan = ScanInterval;
		Look( MathF.Min( dt, 0.5f ) );
		Listen();
		UpdatePhase();
		MindGun();
		if ( IsSeated ) MindLeader();
	}

	/// <summary>
	/// Up in his seat with his own gun, on somebody: a passenger where weapons may be out (a jeep, a truck's bed, the
	/// Blackfoot's cabin; <see cref="BaseChair.AllowWeapons"/>). Synced for his pose and his gun.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool SeatFiring { get; set; }

	TimeSince sinceSeatFiring;

	/// <summary>Whether his hands are free where he sits: not at the wheel nor at the guns, nor shut in.</summary>
	bool HandsFree()
	{
		if ( Seat is not { AllowWeapons: true } seat || gunInfo is null ) return false;
		if ( GetComponentInParent<MgsvVehicle>() is { } vehicle && ( vehicle.HidesCrew || vehicle.Wrecked ) ) return false;
		return GetComponentInParent<MgsvVehicleDrive>() is not { } drive || seat != drive.Seat && ( seat != drive.GunnerSeat || !drive.Armed );
	}

	/// <summary>Host, each frame in a seat: fires his own gun from it at whom he's spotted.</summary>
	void FireFromSeat()
	{
		bool up = Awareness == SoldierAwareness.Spotted && SpottedTarget.IsValid() && !HoldsFire
			&& SpottedTarget.WorldPosition.Distance( WorldPosition ) < Reach * SoldierSettings.Metre && HandsFree();
		if ( up != SeatFiring ) { SeatFiring = up; sinceSeatFiring = 0; }
		if ( up && SeesTarget && sinceSeatFiring > 0.6f ) FireAt( SpottedTarget );
	}

	float seatYaw;

	/// <summary>Host, after the engine has put him square in his seat: turned to whom he shoots at from it.</summary>
	void UpdateSeatedAim()
	{
		if ( IsProxy ) return;
		if ( !IsSeated ) { seatYaw = 0f; SeatFiring = false; return; }
		float want = 0f;
		if ( SeatFiring && GameObject.Parent is { } seat )
		{
			var local = seat.WorldRotation.Inverse * ( TargetPoint - WorldPosition );
			want = MathF.Atan2( local.y, local.x ).RadianToDegree();
		}
		if ( want == 0f && MathF.Abs( seatYaw ) < 0.5f ) { seatYaw = 0f; return; }
		float off = global::Angles.NormalizeAngle( want - seatYaw );
		seatYaw = global::Angles.NormalizeAngle( seatYaw + Math.Clamp( off, -TurnRate * Time.Delta, TurnRate * Time.Delta ) );
		LocalRotation = Rotation.FromYaw( seatYaw );
	}

	/// <summary>Eyes over the seat, sitting (units).</summary>
	const float SeatedEye = 30f;

	/// <summary>What his vehicle hid of him while he sits in it (this machine), to show again.</summary>
	List<Component> unseen;

	/// <summary>
	/// Every machine, each frame: out of sight in a vehicle that shows no crew (<see cref="MgsvVehicle.HidesCrew"/>: a tank,
	/// an APC, a helicopter), with nothing to hit through its hull; seen again once he's out.
	/// </summary>
	void UpdateSeatedLook()
	{
		bool hide = IsSeated && GetComponentInParent<MgsvVehicle>() is { HidesCrew: true };
		if ( hide == unseen is not null ) return;
		if ( !hide ) { ShowAgain(); return; }
		unseen = new();
		foreach ( var part in GetComponentsInChildren<Renderer>().Cast<Component>().Concat( GetComponentsInChildren<ModelHitboxes>() ).ToList() )
		{
			// The gun is put away by itself (UpdateGun)
			if ( part == gunRenderer ) continue;
			part.Enabled = false;
			unseen.Add( part );
		}
	}

	void ShowAgain()
	{
		if ( unseen is null ) return;
		foreach ( var part in unseen ) if ( part.IsValid() ) part.Enabled = true;
		unseen = null;
	}

	/// <summary>Host: out, he's seen at once (the blast that threw him out may kill him before the next frame).</summary>
	protected override void OnSeatExit( BaseChair chair )
	{
		base.OnSeatExit( chair );
		ShowAgain();
		SeatFiring = false;
		MansAlone = false;
		// Where a friendly soldier was taken is where he stays
		if ( Faction == Factions.Ally && !Following ) KeepPost();
	}

	/// <summary>The loop he sits by (every machine): his seat's in one of the game's vehicles, else a passenger's; null on his feet.</summary>
	string SeatedMotion()
	{
		if ( !IsSeated ) return null;
		if ( SeatFiring ) return MotionRoles.CrouchIdle;
		var role = GetComponentInParent<MgsvVehicle>()?.PoseOf( Seat ) ?? MotionRoles.SitRide;
		if ( role == MotionRoles.ManMortar && MgsvVehicle.Manned( Seat ) is { Working: true } ) role = MotionRoles.ManMortarFire;
		return HasSequenceSafe( role ) ? role : MotionRoles.CrouchIdle;
	}
}
