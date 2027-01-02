namespace FoxEngine.Npc;

/// <summary>
/// How a soldier fires the kind of gun he holds: rounds to a burst and between bursts, how true they fly, what they do
/// (as shares of <see cref="SoldierSettings.Damage"/> and the rifle's spread), and how far off he opens fire. The game's
/// rates for its enemies' guns are in its code, not its tables: these are ours, by what the gun is.
/// </summary>
internal sealed record SoldierFireStyle
{
	public int Least = 3, Most = 6, Pellets = 1;

	/// <summary>Rounds in the magazine; 0: <see cref="SoldierSettings.Magazine"/>.</summary>
	public int Magazine;
	public float PerSecond = 10f, PauseMin = 0.6f, PauseMax = 1.4f, Spread = 1f, Damage = 1f;

	/// <summary>Metres.</summary>
	public float Range = MgsvSoldier.FireRange;
	public bool Sniper;

	public static readonly SoldierFireStyle Rifle = new();
	static readonly Dictionary<string, SoldierFireStyle> byGroup = new( StringComparer.Ordinal )
	{
		["Submachine guns"] = new() { Least = 4, Most = 8, PerSecond = 13f, PauseMin = 0.5f, PauseMax = 1.1f, Spread = 1.25f, Damage = 0.8f, Range = 45f },
		["Machine guns"] = new() { Least = 8, Most = 16, PauseMin = 0.8f, PauseMax = 1.7f, Spread = 1.3f, Magazine = 100, Range = 80f },
		["Shotguns"] = new() { Least = 1, Most = 1, PauseMin = 1f, PauseMax = 1.7f, Spread = 1.6f, Damage = 0.8f, Pellets = 7, Magazine = 6, Range = 30f },
		["Handguns"] = new() { Least = 1, Most = 3, PerSecond = 4f, PauseMin = 0.5f, PauseMax = 1.1f, Spread = 1.1f, Damage = 0.8f, Magazine = 8, Range = 40f },
		["Sniper rifles"] = new() { Least = 1, Most = 1, PauseMin = 2.2f, PauseMax = 3.4f, Spread = 0.02f, Magazine = 5, Range = 200f, Sniper = true },
	};

	public static SoldierFireStyle Of( string group ) => group is not null && byGroup.TryGetValue( group, out var style ) ? style : Rifle;
}
