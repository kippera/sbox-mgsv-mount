namespace FoxEngine.Npc;

/// <summary>
/// How a Survive grab's hold can be broken (see the Hold part of <see cref="SurviveWanderer"/>). The host's values
/// are used everywhere: the held player's machine counts the presses by them.
/// </summary>
public static class GrabSettings
{
	/// <summary>Presses of Jump, Use or Attack that break a held player free; 0 and they can't struggle out.</summary>
	[ConVar( "mgsv_ai_grab_escape", ConVarFlags.Replicated | ConVarFlags.Server, Help = "Presses of jump, use or attack that break you free of a Metal Gear Survive grab (0: you can't struggle free)" )]
	public static int EscapePresses { get; set; } = 6;

	/// <summary>Seconds a grabber that was struggled free of waits before any attack (a grab at least <see cref="RegrabSeconds"/>).</summary>
	[ConVar( "mgsv_ai_grab_stagger", ConVarFlags.Replicated | ConVarFlags.Server, Help = "Seconds a Metal Gear Survive grabber you struggled free of staggers before it attacks again" )]
	public static float StaggerSeconds { get; set; } = 1.5f;

	/// <summary>The least time before a grabber that was struggled free of may grab again.</summary>
	public const float RegrabSeconds = 2.5f;

	/// <summary>How hard the held one is pulled to the grab point: per second of offset, and the top speed (inches per second).</summary>
	public const float PullRate = 8f, PullSpeed = 160f;
}
