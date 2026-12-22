using FoxEngine.Formats;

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
		if ( KnockedOut ) { nextScan = ScanInterval; return; }
		if ( nextScan > 0 ) return;
		float dt = ScanInterval - nextScan;
		nextScan = ScanInterval;
		Look( MathF.Min( dt, 0.5f ) );
		Listen();
		UpdatePhase();
		MindGun();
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
	}

	/// <summary>The loop he sits by (every machine): his seat's in one of the game's vehicles, else a passenger's; null on his feet.</summary>
	string SeatedMotion()
	{
		if ( !IsSeated ) return null;
		var role = GetComponentInParent<MgsvVehicle>()?.PoseOf( Seat ) ?? MotionRoles.SitRide;
		return HasSequenceSafe( role ) ? role : MotionRoles.CrouchIdle;
	}
}
