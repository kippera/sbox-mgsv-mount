namespace FoxEngine;

/// <summary>
/// An MGSV level's invisible walls, which keep people and vehicles on the land the game is played on; shots pass through.
/// mgsv_map_walls 0 takes them away.
/// </summary>
[Title( "MGSV Map Walls" ), Category( "Metal Gear Solid V" ), Icon( "fence" )]
public sealed class MgsvMapWalls : Component
{
	[ConVar( "mgsv_map_walls", ConVarFlags.Saved | ConVarFlags.Replicated, Help = "The invisible walls round MGSV maps: 1 as in the game, 0 none, so you can climb and walk anywhere" )]
	public static bool Wanted { get; set; } = true;

	[Property] public Collider Solid { get; set; }

	protected override void OnUpdate()
	{
		if ( Solid.IsValid() && Solid.Enabled != Wanted ) Solid.Enabled = Wanted;
	}
}
