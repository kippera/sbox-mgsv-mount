using Sandbox.Animation;

namespace FoxEngine.Npc;

/// <summary>
/// One sound event of a soldier's clip, baked into the clip his animation graph plays (<see cref="Resource.SoldierGraphLoader"/>),
/// so the graph fires it on the renderer at its frame, on every machine, whatever blend or one-shot plays it
/// (<see cref="MgsvSoldier"/> receives it and plays it from TPP's banks). Either a Wwise event the clip posts directly
/// (<see cref="Wwise"/>) or a SoundDaemon anim event (<see cref="Anim"/>: FOOT_GROUND_L, RATTLE_SUIT ...) that
/// SoundTppSoldier.lua maps to one.
/// </summary>
public sealed class SoldierSoundCue : AnimationEvent
{
	/// <summary>The Wwise event id, 0 for an anim event.</summary>
	public uint Wwise { get; set; }

	/// <summary>The anim event's name, or null.</summary>
	public string Anim { get; set; }

	/// <summary>The bone it sounds at, or null for the soldier's root.</summary>
	public string Bone { get; set; }

	/// <summary>The clip's role (walk, run, reload ...) and frame: for the debug log.</summary>
	public string Role { get; set; }

	public int Frame { get; set; }
}
