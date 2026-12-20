using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// What a soldier wears that can be shot at or knocked off (stage 3d): which body group switches a piece of equipment
	/// (the variation's choice kinds: helmet 201, body armour 211) and which of its choices show it, and the meshes that
	/// are the helmet itself.
	/// </summary>
	public static class SoldierGear
	{
		public const int HelmetKind = 201, ArmourKind = 211;

		/// <summary>The body group switching <paramref name="kind"/> and, per choice, whether it shows that gear (nulls when none does).</summary>
		public static (string Group, bool[] On) WornBy( CharacterGeometry geometry, int kind )
		{
			var group = geometry.BodyGroups.Find( g => g.Kinds.Contains( kind ) );
			if ( group == null ) return (null, null);
			string name = FovaOutfit.Equipment.TryGetValue( kind, out var known ) ? known.Name : null;
			// Choice 0 is the outfit as built: its label lists what is worn ("helmet", "cap + goggles")
			bool built = name != null && group.Choices.Count > 0 && group.Choices[0].Label.IndexOf( name, StringComparison.OrdinalIgnoreCase ) >= 0;
			var on = new bool[group.Choices.Count];
			for ( int c = 0; c < on.Length; c++ )
			{
				var (_, choiceKind, option) = group.Choices[c];
				on[c] = c == 0 ? built : choiceKind == kind ? option != FovaOutfit.None : built;
			}
			return (group.Name, on);
		}

		/// <summary>
		/// The batches that are the helmet: in the headgear group, drawn by the first choice that wears it and not by the
		/// first that doesn't (hair under it, drawn bare-headed only, is left out). Empty with no helmet to take off.
		/// </summary>
		public static List<int> HelmetBatches( CharacterGeometry geometry )
		{
			var result = new List<int>();
			var (groupName, on) = WornBy( geometry, HelmetKind );
			if ( groupName == null ) return result;
			int group = geometry.BodyGroups.FindIndex( g => g.Name == groupName );
			int worn = Array.FindIndex( on, o => o ), bare = Array.FindIndex( on, o => !o );
			if ( group < 0 || worn < 0 || bare < 0 ) return result;
			for ( int b = 0; b < geometry.Batches.Count; b++ )
			{
				var batch = geometry.Batches[b];
				if ( batch.BodyGroup == group && batch.Choices.Contains( worn ) && !batch.Choices.Contains( bare ) ) result.Add( b );
			}
			return result;
		}
	}
}
