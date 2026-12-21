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
	}
}
