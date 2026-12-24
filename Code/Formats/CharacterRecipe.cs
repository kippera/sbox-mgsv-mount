using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// How to put one person (or animal) together the way the game does: which models, which form variations, which
	/// rig. The game never stores a finished person; it assembles one at runtime from a body, a face or head, hair and
	/// gear, named by .parts files and by tables such as Soldier2FaceAndBodyData.lua. A recipe is that assembly written
	/// down, and the mount builds it into a single model on one merged skeleton (bones are matched by their hashed names,
	/// which every piece shares), so no bone-merging is needed at spawn time.
	/// </summary>
	public sealed class CharacterRecipe
	{
		/// <summary>
		/// Resource path under the mount, without extension and without a leading slash, e.g.
		/// "characters/soldiers/svs0_main0_def_face012". Unique within a game.
		/// </summary>
		public string Id;

		/// <summary>Spawn menu title, e.g. "Soviet soldier (face 12)".</summary>
		public string Title;

		/// <summary>Spawn menu group, e.g. "Soldiers", "Mother Base staff", "Main characters", "Animals".</summary>
		public string Group;

		/// <summary>The .fmdl files, by full game path. The first is the main body: its skeleton is the base the others join.</summary>
		public readonly List<string> Models = new List<string>();

		/// <summary>
		/// The .fv2 / .fova form variations to apply, by full game path, in order (texture swaps and mesh-group show/hide).
		/// Applied after each model's own default variation, so later entries win.
		/// </summary>
		public readonly List<string> Variations = new List<string>();

		/// <summary>
		/// The option to wear for a choice in <see cref="Variations"/>, by choice kind (<see cref="FovaChoice.Kind"/>):
		/// the option's index, or <see cref="FovaOutfit.None"/> (-1) for none. A kind not listed takes
		/// <see cref="FovaOutfit.Pick"/>'s default: the first option of a look (clothes, skin, eyes), and for equipment
		/// (kinds 200 and up: helmet, cap, goggles, gas mask, chest rig, armour) the plain soldier's set. Empty for most
		/// recipes. E.g. { 201: 0 } puts the steel helmet on (200 is the cap).
		/// </summary>
		public readonly SortedDictionary<int, int> Choices = new SortedDictionary<int, int>();

		/// <summary>The .frig the game animates this character with, when known (stage 3 uses it); null otherwise.</summary>
		public string Rig;

		/// <summary>
		/// The staff photo of the face the recipe wears (Soldier2FaceAndBodyData's column 12, "ui_face_380": the texture
		/// /Assets/tpp/ui/texture/StaffImage/ui_face_380_0.ftex), or null when it wears no table face.
		/// </summary>
		public string Portrait;

		/// <summary>A woman's body (a staff member's or prisoner's female body, a nurse, Quiet, Paz ...).</summary>
		public bool Female;

		/// <summary>Where the recipe came from, for messages: a .parts path, a table row, a hand-written entry.</summary>
		public string Source;

		public override string ToString() => $"{Id} ({Models.Count} models, {Variations.Count} variations{( Choices.Count > 0 ? $", {Choices.Count} choices" : "" )}, from {Source})";
	}
}
