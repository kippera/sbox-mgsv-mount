namespace FoxEngine.Npc;

/// <summary>
/// The enemy UAV's numbers (<see cref="MgsvUav"/>, stage 3e). The game keeps its UAV's health, sight, speed, height and
/// rate of fire in C++, not in its data, so these are our own tuning, set from the console; read when a UAV spawns
/// (height, radius, health, variant, battery drain) or as it goes (the rest).
/// </summary>
public static class UavSettings
{
	const float Metre = SoldierSettings.Metre;

	[ConVar( "mgsv_uav_height", Help = "Metres an MGSV UAV hovers above the ground" )]
	public static float Height { get; set; } = 8f;

	[ConVar( "mgsv_uav_radius", Help = "Metres around where it was spawned an MGSV UAV patrols" )]
	public static float Radius { get; set; } = 25f;

	[ConVar( "mgsv_uav_speed", Help = "MGSV UAV patrol speed, metres per second (tracking is twice that)" )]
	public static float Speed { get; set; } = 4f;

	[ConVar( "mgsv_uav_sight", Help = "How far an MGSV UAV's camera sees, metres" )]
	public static float Sight { get; set; } = 45f;

	[ConVar( "mgsv_uav_fov", Help = "An MGSV UAV camera's field of view, degrees across" )]
	public static float FieldOfView { get; set; } = 70f;

	[ConVar( "mgsv_uav_variant", Help = "What a newly spawned MGSV UAV carries: lethal (machine gun), smoke, sleep (gas shells) or unarmed" )]
	public static string Variant { get; set; } = "lethal";

	[ConVar( "mgsv_uav_emp", Help = "Battery-drain level of a newly spawned MGSV UAV, 0 to 3 (shown only: s&box players have no batteries)" )]
	public static int BatteryDrain { get; set; }

	[ConVar( "mgsv_uav_health", Help = "Health of a newly spawned MGSV UAV" )]
	public static float Health { get; set; } = 150f;

	[ConVar( "mgsv_uav_weakpoint", Help = "Damage multiplier for hits on an MGSV UAV's camera" )]
	public static float WeakPoint { get; set; } = 3f;

	[ConVar( "mgsv_uav_shoot", Help = "MGSV UAVs open fire on whoever they have spotted" )]
	public static bool Shoot { get; set; } = true;

	[ConVar( "mgsv_uav_damage", Help = "Damage per MGSV UAV machine-gun round that hits" )]
	public static float Damage { get; set; } = 6f;

	[ConVar( "mgsv_uav_fire_range", Help = "Furthest an MGSV UAV fires at someone, metres" )]
	public static float FireRange { get; set; } = 50f;

	[ConVar( "mgsv_uav_shell_gap", Help = "Seconds between an MGSV UAV's smoke or sleep shells" )]
	public static float ShellGap { get; set; } = 6f;

	[ConVar( "mgsv_uav_shell_speed", Help = "MGSV UAV shell speed, metres per second (the game's data says 180; slower to see the arc)" )]
	public static float ShellSpeed { get; set; } = 45f;

	[ConVar( "mgsv_uav_cloud_radius", Help = "Radius of an MGSV UAV's smoke or gas cloud, metres" )]
	public static float CloudRadius { get; set; } = 6f;

	[ConVar( "mgsv_uav_smoke_time", Help = "Seconds an MGSV UAV's smoke cloud lasts" )]
	public static float SmokeTime { get; set; } = 25f;

	[ConVar( "mgsv_uav_gas_time", Help = "Seconds an MGSV UAV's sleep-gas cloud lasts" )]
	public static float GasTime { get; set; } = 15f;

	[ConVar( "mgsv_uav_gas_drain", Help = "Stamina per second MGSV UAV sleep gas takes from a soldier inside it (his stamina is 3000)" )]
	public static float GasDrain { get; set; } = 1000f;

	[ConVar( "mgsv_uav_blast_damage", Help = "Damage at the centre of a downed MGSV UAV's explosion" )]
	public static float BlastDamage { get; set; } = 80f;

	[ConVar( "mgsv_uav_blast_radius", Help = "Radius of a downed MGSV UAV's explosion, metres" )]
	public static float BlastRadius { get; set; } = 5f;

	/// <summary>The battery-drain field's reach at a level (1 to 3), engine units; 0 below 1.</summary>
	public static float DrainRange( int level ) => level switch { 1 => 50f, 2 => 75f, >= 3 => 100f, _ => 0f } * Metre;
}
