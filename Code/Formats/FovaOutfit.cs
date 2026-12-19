using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Which option of each <see cref="FovaChoice"/> a variation is worn with: one coherent outfit instead of every
	/// alternative at once.
	/// <para>
	/// A TPP .fv2's "variable" entries are of two sorts, told apart by their type byte (<see cref="FovaChoice.Kind"/>):
	/// <list type="bullet">
	/// <item>below 200, looks the game picks one of at random per person: kinds 1 to 18 switch clothes (sleeves, hood,
	/// gloves, trousers, pouches) or camouflage layers, 100 the skin colour, 110 the eyes. One option always applies;
	/// the first is used unless a recipe says otherwise.</item>
	/// <item>200 and up, equipment the game puts on per soldier from its mission settings (TppEnemy.lua's power settings
	/// HELMET, NVG, GAS_MASK, SOFT_ARMOR, sent as "SetWearEquip"): each option shows that piece of gear. Only soldier
	/// variations (svs, pfs, wss, chd, ddr) have them. Applying the first option of every one, as the mount did before,
	/// put a helmet, a cap, night-vision goggles, a gas mask and two kinds of chest gear on every soldier together.</item>
	/// </list>
	/// What each equipment kind is was worked out from the mesh groups it shows on the Soviet (svs0_main0_def) and PF
	/// (pfs0_main0_def) bodies, rendered one at a time (see <see cref="Equipment"/>).
	/// </para>
	/// Engine-neutral and immutable.
	/// </summary>
	public static class FovaOutfit
	{
		/// <summary>Equipment kinds this low and up are worn only when chosen.</summary>
		public const int FirstEquipment = 200;

		/// <summary>The option index that means "none of the options" in a choice list.</summary>
		public const int None = -1;

		/// <summary>
		/// The equipment kinds known, with what they show and the option worn by default (<see cref="None"/> for gear a
		/// plain soldier goes without). A kind not listed is worn only when a recipe asks for it.
		/// </summary>
		public static readonly IReadOnlyDictionary<int, (string Name, int Default)> Equipment = new Dictionary<int, (string, int)>
		{
			[200] = ("cap", None),
			[201] = ("helmet", None),
			[202] = ("night-vision goggles", None),
			[203] = ("gas mask", None),
			[205] = ("throat cover", None),
			[210] = ("chest rig", 0),
			[211] = ("body armour", None),
		};

		/// <summary>The skin colour look (a soldier body's hand textures, lightest c00 to darkest c04, then z00).</summary>
		public const int Skin = 100;

		/// <summary>
		/// The body group a choice kind is switched in on an assembled character: the cap (200) and helmet (201) share
		/// "headgear" (a soldier wears one or the other); other equipment by what it is ("goggles", "gas mask", "throat
		/// cover", "chest rig", "armour", or "equipment 2xx"); clothes looks "look N".
		/// </summary>
		public static string GroupName( int kind )
		{
			switch ( kind )
			{
				case 200:
				case 201: return "headgear";
				case 202: return "goggles";
				case 203: return "gas mask";
				case 205: return "throat cover";
				case 210: return "chest rig";
				case 211: return "armour";
			}
			return IsEquipment( kind ) ? "equipment " + kind : "look " + kind;
		}

		/// <summary>
		/// A short label for one option of a choice, for body group choices and logs: "none", the equipment's name (with
		/// the option's number when the kind has several, "chest rig 2"), or "option N" for a look.
		/// </summary>
		public static string OptionLabel( int kind, int option, int optionCount )
		{
			if ( option == None ) return "none";
			if ( Equipment.TryGetValue( kind, out var known ) ) return optionCount > 1 ? $"{known.Name} {option}" : known.Name;
			return "option " + option;
		}

		/// <summary>True for a choice the game makes per soldier from its equipment rather than at random.</summary>
		public static bool IsEquipment( int kind ) => kind >= FirstEquipment;

		/// <summary>A short name for a choice kind, for messages: "helmet", "look 3", "skin", "eyes" or "equipment 2xx".</summary>
		public static string Name( int kind )
		{
			if ( Equipment.TryGetValue( kind, out var known ) ) return known.Name;
			if ( IsEquipment( kind ) ) return "equipment " + kind;
			if ( kind == 100 ) return "skin";
			if ( kind == 110 ) return "eyes";
			return "look " + kind;
		}

		/// <summary>
		/// The option of <paramref name="choice"/> to apply, or <see cref="None"/>: the recipe's pick for its kind when
		/// <paramref name="picks"/> has one (an index past the last option counts as none), else the first option for a
		/// look and the listed default for equipment.
		/// </summary>
		public static int Pick( FovaChoice choice, IReadOnlyDictionary<int, int> picks )
		{
			if ( choice == null ) throw new ArgumentNullException( nameof( choice ) );
			int option;
			if ( picks != null && picks.TryGetValue( choice.Kind, out int picked ) ) option = picked;
			else if ( IsEquipment( choice.Kind ) ) option = Equipment.TryGetValue( choice.Kind, out var known ) ? known.Default : None;
			else option = 0;
			return option >= 0 && option < choice.Options.Count ? option : None;
		}

		/// <summary>
		/// The changes a variation makes with these picks: for a TPP .fv2, first every mesh group any choice's option shows
		/// is hidden (<see cref="Alternatives"/>); then its fixed part, then the picked option of each choice. Callers apply
		/// every hide before every show, so the picked options and the fixed part's shows switch their groups back on.
		/// </summary>
		public static IEnumerable<FovaChange> Applied( FormVariationFile file, IReadOnlyDictionary<int, int> picks )
		{
			if ( file == null ) yield break;
			if ( file.Magic == "FOV2" && Alternatives( file ) is { } alternatives ) yield return alternatives;
			yield return file.Fixed;
			foreach ( var choice in file.Choices )
			{
				int option = Pick( choice, picks );
				if ( option != None ) yield return choice.Options[option];
			}
		}

		/// <summary>
		/// A TPP choice's options are alternatives: only the picked one's mesh groups are worn. The body models store most
		/// of them shown (pfs0_main0_def: both the tan and the blue shirt of look 4, both trousers of look 8, every sleeve
		/// of look 3) and the fixed part doesn't hide them, so the game must hide the options not picked; leaving them at
		/// their stored state drew two overlapping outfits (pfs0_rdo_v00_b). This is a change hiding every group any option
		/// of any choice shows; null when there is none.
		/// </summary>
		public static FovaChange Alternatives( FormVariationFile file )
		{
			if ( file == null ) return null;
			var change = new FovaChange();
			var seen = new HashSet<uint>();
			foreach ( var choice in file.Choices )
				foreach ( var option in choice.Options )
					foreach ( uint code in option.ShowMeshGroups )
						if ( code != 0 && seen.Add( code ) ) change.HideMeshGroups.Add( code );
			return change.HideMeshGroups.Count > 0 ? change : null;
		}

		/// <summary>
		/// The picks as text, e.g. "helmet 0, chest rig none": every equipment kind the variation has, with the option
		/// applied, plus any look the recipe set. Empty when the variation has neither.
		/// </summary>
		public static string Describe( FormVariationFile file, IReadOnlyDictionary<int, int> picks )
		{
			if ( file == null ) return "";
			var parts = new List<string>();
			foreach ( var choice in file.Choices )
			{
				if ( !IsEquipment( choice.Kind ) && ( picks == null || !picks.ContainsKey( choice.Kind ) ) ) continue;
				int option = Pick( choice, picks );
				parts.Add( $"{Name( choice.Kind )} {( option == None ? "none" : option.ToString() )}" );
			}
			return string.Join( ", ", parts );
		}
	}
}
