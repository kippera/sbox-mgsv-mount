using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// What every MGSV soldier sees and hears by: the game's own tables (<see cref="SoldierSenses"/>, read from TPP when
/// a soldier is first made), and the world's light and weather, which s&amp;box maps don't carry, so they are set from
/// the console.
/// </summary>
public static class SoldierSettings
{
	/// <summary>Metres to engine units (inches).</summary>
	public const float Metre = FmdlCoordinates.Scale;

	/// <summary>Night: soldiers use the game's night sight (shorter, narrower, no far cone).</summary>
	[ConVar( "mgsv_ai_night", Help = "MGSV soldiers see by the game's night sight (1) or day sight (0)" )]
	public static bool Night { get; set; }

	/// <summary>The weather: clear, rain, fog or sandstorm. Fog and sandstorm shorten sight; rain and sandstorm mute quiet noises.</summary>
	[ConVar( "mgsv_ai_weather", Help = "Weather for MGSV soldiers' sight and hearing: clear, rain, fog, sandstorm" )]
	public static string Weather { get; set; } = "clear";

	/// <summary>Draws each soldier's state, notice meter and sight band above him, and the spot he is checking.</summary>
	[ConVar( "mgsv_ai_debug", Help = "Show MGSV soldiers' awareness above their heads" )]
	public static bool Debug { get; set; }

	/// <summary>Soldiers animate through their run-time graph (blended); 0 plays the baked clips by name, as in stage 3a.</summary>
	[ConVar( "mgsv_ai_animgraph", Help = "MGSV soldiers use their blended animation graph (1) or play clips by name (0)" )]
	public static bool AnimGraph { get; set; } = true;

	static SoldierSenses senses;

	/// <summary>The game's sight and hearing tables, or TPP's values when no TPP install has been read.</summary>
	public static SoldierSenses Senses => senses ??= SoldierSenses.Defaults();

	/// <summary>Called when a mount makes its soldiers: TPP's own table replaces the defaults once read.</summary>
	internal static void Offer( SoldierSenses read )
	{
		if ( read is null || senses?.Source == SoldierSenses.Script ) return;
		senses = read;
	}

	/// <summary>The game's name for the weather's sight multipliers ("foggy", "sandstorm" ...), or null for clear.</summary>
	internal static string SightWeather => Weather?.Trim().ToLowerInvariant() switch
	{
		"fog" or "foggy" => "foggy",
		"sandstorm" or "sand" => "sandstorm",
		"rain" or "rainy" => "rain",
		_ => null,
	};

	/// <summary>The game's name for the weather's hearing ranges ("normal", "rain", "sandstorm").</summary>
	internal static string HearingWeather => Weather?.Trim().ToLowerInvariant() switch
	{
		"sandstorm" or "sand" => "sandstorm",
		"rain" or "rainy" => "rain",
		_ => "normal",
	};
}
