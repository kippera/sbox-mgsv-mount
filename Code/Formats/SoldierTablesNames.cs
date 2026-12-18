using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FoxEngine.Formats
{
	/// <summary>What a body is, for titles and face choice.</summary>
	public sealed class BodyKind
	{
		public string Title;
		public string Group;
		public bool Female;

		/// <summary>"afgh" or "mafr" when the game dresses this body with that map's face groups; null otherwise.</summary>
		public string Region;

		/// <summary>False for bodies whose model has its own head (named characters, patients ...).</summary>
		public bool NeedsHead = true;
	}

	public static partial class SoldierTables
	{
		// Prefix of the body variation's name (or body id name), title, group, region, female, needs a head.
		// Prefixes are tried longest first. Sources: the variation and package paths, TppEnemyBodyId names, the area
		// setup in TppEneFova.lua (which bodies each map uses, which .parts are "type 1" (women) and "type 2" (children),
		// which armour goes with ZRS/CFA/RC) and the comments in TinManTex's deminified scripts.
		static readonly (string Prefix, string Title, string Group, string Region, bool Female, bool Head)[] Kinds =
		{
			("svs0_dds0", "Lost MSF soldier (Soviet uniform)", "Soldiers", "afgh", false, true),
			("svs0_unq", "Soviet soldier, unique outfit", "Soldiers", "afgh", false, true),
			("svs0", "Soviet soldier", "Soldiers", "afgh", false, true),
			("sva0", "Soviet armoured soldier", "Soldiers", "afgh", false, true),
			("pfs0_dds0", "Lost MSF soldier (PF uniform)", "Soldiers", "mafr", false, true),
			("pfs0_unq", "PF soldier, unique outfit", "Soldiers", "mafr", false, true),
			("pfs0", "PF soldier", "Soldiers", "mafr", false, true),
			("pfa0", "PF armoured soldier", "Soldiers", "mafr", false, true),
			("wss", "XOF soldier", "Soldiers", null, false, true),
			// Children carry their own heads in the body model (chd0/1/2_main0_def); their variations pick one. An adult
			// table face on top made them look big-headed. BuildRecipes also checks every body's head vertices.
			("chd", "Child soldier", "Soldiers", "mafr", false, false),
			("prs2", "Prisoner (Afghanistan)", "Prisoners", "afgh", false, true),
			("prs3", "Prisoner (Afghanistan)", "Prisoners", "afgh", true, true),
			("prs5", "Prisoner (Africa)", "Prisoners", "mafr", false, true),
			("prs6", "Prisoner (Africa)", "Prisoners", "mafr", true, true),
			("prs7", "Prisoner (Diamond Dogs fatigues)", "Prisoners", null, false, true),
			("plh", "Infected prisoner", "Prisoners", null, false, true),
			("dds0", "Diamond Dogs soldier", "Mother Base staff", null, false, true),
			("dds3", "Mother Base staff (Diamond Dogs)", "Mother Base staff", null, false, true),
			("dds4_enef", "Mother Base staff (sneaking suit)", "Mother Base staff", null, true, true),
			("dds4_enem", "Mother Base staff (sneaking suit)", "Mother Base staff", null, false, true),
			("dds5_enef", "Mother Base staff (battle dress)", "Mother Base staff", null, true, true),
			("dds5_enem", "Mother Base staff (battle dress)", "Mother Base staff", null, false, true),
			("dds5", "Mother Base staff (Diamond Dogs, combat)", "Mother Base staff", null, false, true),
			("dds6", "Mother Base staff (Diamond Dogs)", "Mother Base staff", null, true, true),
			("dds8", "Mother Base staff (Diamond Dogs, combat)", "Mother Base staff", null, true, true),
			("ddr0", "Mother Base researcher", "Mother Base staff", null, false, true),
			("ddr1", "Mother Base researcher", "Mother Base staff", null, true, true),
			("dla", "Mother Base staff (DLC outfit dla)", "Mother Base staff", null, false, true),
			("dlb", "Mother Base staff (DLC outfit dlb)", "Mother Base staff", null, false, true),
			("dlc", "Mother Base staff (DLC outfit dlc)", "Mother Base staff", null, true, true),
			("dld", "Mother Base staff (DLC outfit dld)", "Mother Base staff", null, false, true),
			("dle", "Mother Base staff (DLC outfit dle)", "Mother Base staff", null, true, true),
			("dlf_enef", "Mother Base staff (swimsuit dlf)", "Mother Base staff", null, true, true),
			("dlg_enef", "Mother Base staff (swimsuit dlg)", "Mother Base staff", null, true, true),
			("dlh_enef", "Mother Base staff (swimsuit dlh)", "Mother Base staff", null, true, true),
			("dlf", "Mother Base staff (swimsuit dlf)", "Mother Base staff", null, false, true),
			("dlg", "Mother Base staff (swimsuit dlg)", "Mother Base staff", null, false, true),
			("dlh", "Mother Base staff (swimsuit dlh)", "Mother Base staff", null, false, true),
			("ptn", "Hospital patient", "Civilians", null, false, true),
			("nrs", "Nurse", "Civilians", null, true, true),
			("dct", "Doctor", "Civilians", null, false, true),
			("oce", "Ocelot", "Main characters", null, false, false),
			("wsp", "Skull Face", "Main characters", null, false, false),
			("hyu", "Huey", "Main characters", null, false, false),
			("ish", "Ishmael", "Main characters", null, false, false),
		};

		static readonly Dictionary<string, string> Roles = new Dictionary<string, string>( StringComparer.Ordinal )
		{
			["rfl"] = "rifleman", ["mcg"] = "machine gunner", ["snp"] = "sniper", ["rdo"] = "radio operator",
		};

		// PF letters: TppEneFova gives TYPE_ZRS armour pfa0_v00_a, TYPE_CFA pfa0_v00_b and TYPE_RC pfa0_v00_c; the same
		// letters on the pfs0 bodies are assumed to mean the same company (not confirmed by any table).
		static readonly Dictionary<string, string> PfLetters = new Dictionary<string, string>( StringComparer.Ordinal )
		{
			["a"] = "ZRS", ["b"] = "CFA", ["c"] = "RC",
		};

		static readonly Regex SoldierName = new Regex( @"^(svs0|pfs0)_(rfl|mcg|snp|rdo)_v(\d\d)_([abc])$", RegexOptions.CultureInvariant );
		static readonly Regex ArmourName = new Regex( @"^(sva0|pfa0)_v(\d\d)_([abc])$", RegexOptions.CultureInvariant );
		static readonly Regex VersionName = new Regex( @"_v(\d+)$", RegexOptions.CultureInvariant );

		/// <summary>Title, spawn-menu group, sex and region of a body, from its body id name or variation name.</summary>
		public static BodyKind Describe( SoldierBody body )
		{
			string name = body.Name ?? Stem( body.Variation );
			string stem = Stem( body.Variation );
			var kind = new BodyKind { Title = name, Group = "Other people" };
			int bestLength = -1;
			foreach ( var entry in Kinds )
			{
				bool hit = name.StartsWith( entry.Prefix, StringComparison.OrdinalIgnoreCase ) || stem.StartsWith( entry.Prefix, StringComparison.OrdinalIgnoreCase );
				if ( !hit || entry.Prefix.Length <= bestLength ) continue;
				bestLength = entry.Prefix.Length;
				kind.Title = entry.Title;
				kind.Group = entry.Group;
				kind.Region = entry.Region;
				kind.Female = entry.Female;
				kind.NeedsHead = entry.Head;
			}
			if ( stem.Contains( "_f_" ) || name.Contains( "_enef" ) || name.Contains( "_plyf" ) ) kind.Female = true;

			var soldier = SoldierName.Match( stem );
			var armour = ArmourName.Match( stem );
			if ( soldier.Success )
			{
				bool pf = soldier.Groups[1].Value == "pfs0";
				string letter = soldier.Groups[4].Value;
				kind.Title = pf ? $"PF soldier ({PfLetters[letter]}), {Roles[soldier.Groups[2].Value]} {soldier.Groups[3].Value}"
					: $"Soviet soldier ({letter.ToUpperInvariant()}), {Roles[soldier.Groups[2].Value]} {soldier.Groups[3].Value}";
			}
			else if ( armour.Success )
			{
				string letter = armour.Groups[3].Value;
				kind.Title += armour.Groups[1].Value == "pfa0" ? $" ({PfLetters[letter]})" : "";
			}
			else
			{
				// Keep variants apart: "Hospital patient 07", "Huey 01"
				var version = VersionName.Match( stem );
				if ( version.Success && kind.Title != name ) kind.Title += " " + version.Groups[1].Value;
				else if ( stem.StartsWith( "wsp_" ) ) kind.Title += stem == "wsp_dam" ? " (damaged)" : "";
			}
			if ( kind.Group == "Other people" ) kind.Title = "Person " + name;
			return kind;
		}

		/// <summary>
		/// Readable names for the three-letter character folder codes under /Assets/tpp/chara/ (and the same codes in
		/// fova, parts and motion paths). "?" marks a guess from the folder's contents (model and file names) rather than
		/// from a table, script or comment that says so.
		/// </summary>
		public static readonly IReadOnlyDictionary<string, string> CharacterCodes = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			// People: evidence from the soldier tables, TppEneFova.lua, .parts and pack names
			["sna"] = "Snake (the player)",
			["avm"] = "Player avatar (custom face)",
			["oce"] = "Ocelot",
			["kaz"] = "Kazuhira Miller",
			["qui"] = "Quiet",
			["hyu"] = "Huey",
			["cdt"] = "Code Talker",
			["ish"] = "Ishmael",
			["wsp"] = "Skull Face",
			["wss"] = "XOF soldier",
			["svs"] = "Soviet soldier",
			["sva"] = "Soviet armoured soldier",
			["pfs"] = "PF soldier",
			["pfa"] = "PF armoured soldier",
			["dds"] = "Diamond Dogs soldier / Mother Base staff",
			["ddr"] = "Diamond Dogs researcher",
			["prs"] = "Prisoner (hostage)",
			["chd"] = "Child soldier",
			["ptn"] = "Hospital patient",
			["nrs"] = "Nurse",
			["dct"] = "Doctor",
			["plh"] = "Infected prisoner",
			["nin"] = "Ninja (player outfit, plparts_ninja)",
			["rai"] = "Raiden (player outfit, plparts_raiden)",
			["wmu"] = "Skulls (parasite unit)",
			["dla"] = "DLC outfit dla", ["dlb"] = "DLC outfit dlb", ["dlc"] = "DLC outfit dlc", ["dld"] = "DLC outfit dld",
			["dle"] = "DLC outfit dle", ["dlf"] = "Swimsuit (DLC dlf)", ["dlg"] = "Swimsuit (DLC dlg)", ["dlh"] = "Swimsuit (DLC dlh)",
			// Guesses from model names only
			["lqd"] = "Eli (Liquid)?",
			["vol"] = "Man on Fire (Volgin)?",
			["mnt"] = "Mantis (Psycho Mantis)?",
			["paz"] = "Paz?",
			["chi"] = "Chico?",
			["san"] = "Rat",
			["ddg"] = "D-Dog",
			["hrs"] = "D-Horse / horse",
			["olm"] = "Online (FOB) objects: decoys, threat markers?",
			["cps"] = "Corpses (static)?",
			["mbd"] = "Bird (Mother Base)",
			["uss"] = "US soldier (Ground Zeroes)?", ["bkr"] = "unknown (Ground Zeroes)", ["dar"] = "unknown (Ground Zeroes)", ["gns"] = "unknown (Ground Zeroes)",
			["hgh"] = "Rat", ["ooc"] = "Ocelot? (its model uses Ocelot's face and hair textures)", ["vlt"] = "Vulture", ["avr"] = "Avatar stage?",
			// Animals: from the names, the game's rig for each, and how the game spawns them (Mother Base's animal platforms:
			// san0, apk0, hgh0/1 are spawned as rats, hnb0 as a bird, mte0/mbd1 and vlt0/1 with the eagle motions).
			// Before that: (bor, csm, kkl, nbn and got all use tpp_goat.frig, the game's
			// livestock; the user confirmed bor0 is a goat). The rest are guesses from the names.
			["zbr"] = "Zebra?", ["wlf"] = "Wolf?", ["jcl"] = "Jackal?", ["dnk"] = "Donkey?", ["got"] = "Goat",
			["bor"] = "Boer goat", ["ber"] = "Bear?", ["okp"] = "Okapi?", ["rat"] = "Rat?", ["rvn"] = "Raven?",
			["lyc"] = "African wild dog (Lycaon)?", ["whl"] = "Whale?", ["btf"] = "Butterfly?", ["pgn"] = "Pigeon?",
			["stk"] = "Stork?", ["vpr"] = "Viper (snake)?", ["hnb"] = "Bird", ["nbn"] = "Nubian goat",
			["kkl"] = "Karakul sheep", ["csm"] = "Cashmere goat", ["cns"] = "Jackal", ["ctn"] = "unknown animal?",
			["emt"] = "unknown animal?", ["equ"] = "Zebra (equ0)?", ["apk"] = "Rat", ["mte"] = "Eagle",
		};
	}
}
