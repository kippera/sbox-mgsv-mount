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

		/// <summary>The chances of each piece of gear a soldier the outfit doesn't already dress in it is given (0-1).</summary>
		public sealed class Odds
		{
			public double Helmet = 0.45, Cap = 0.25, Goggles = 0.1, GasMask = 0.1, ThroatCover = 0.15, Armour = 0.2;
		}

		/// <summary>One body group's choices and, per equipment kind it switches, which choices wear that kind.</summary>
		public sealed class Slot
		{
			public string Group;
			public int Count;
			/// <summary>Per equipment kind: per choice, worn or not. Empty for a clothes look (any choice will do).</summary>
			public readonly Dictionary<int, bool[]> Worn = new Dictionary<int, bool[]>();
		}

		/// <summary>What a soldier's body groups can dress him in: every group with more than one choice.</summary>
		public static List<Slot> Wardrobe( CharacterGeometry geometry )
		{
			var result = new List<Slot>();
			foreach ( var group in geometry.BodyGroups )
			{
				if ( group.Choices.Count < 2 ) continue;
				var slot = new Slot { Group = group.Name, Count = group.Choices.Count };
				foreach ( int kind in group.Kinds )
				{
					if ( kind < FovaOutfit.FirstEquipment ) continue;
					var (name, on) = WornBy( geometry, kind );
					if ( name == group.Name && on != null ) slot.Worn[kind] = on;
				}
				// A group of equipment whose kinds we can't read is left as built
				if ( slot.Worn.Count == 0 && group.Kinds.Exists( k => k >= FovaOutfit.FirstEquipment ) ) continue;
				result.Add( slot );
			}
			return result;
		}

		/// <summary>
		/// A random outfit, as the game dresses each soldier from its mission's settings (TppEnemy's HELMET, NVG, GAS_MASK,
		/// SOFT_ARMOR): a choice per group. Gear the outfit is built in stays on (XOF's helmets, a chest rig, though which
		/// rig varies); other gear is put on at <paramref name="odds"/>, a helmet or a cap but not both; clothes looks are
		/// any of their options. <paramref name="next"/> returns a number in [0, 1).
		/// </summary>
		public static Dictionary<string, int> Roll( List<Slot> wardrobe, Odds odds, Func<double> next )
		{
			var result = new Dictionary<string, int>();
			foreach ( var slot in wardrobe )
			{
				if ( slot.Worn.Count == 0 )
				{
					result[slot.Group] = Math.Min( slot.Count - 1, (int)( next() * slot.Count ) );
					continue;
				}
				// What to wear: built gear stays; the rest by its odds (helmet and cap share one roll)
				var want = new Dictionary<int, bool>();
				double head = next();
				foreach ( var pair in slot.Worn )
				{
					bool built = pair.Value[0];
					double chance = pair.Key switch
					{
						200 => head >= odds.Helmet && head < odds.Helmet + odds.Cap ? 1 : 0,
						201 => head < odds.Helmet ? 1 : 0,
						202 => odds.Goggles,
						203 => odds.GasMask,
						205 => odds.ThroatCover,
						211 => odds.Armour,
						_ => 0,
					};
					want[pair.Key] = built || ( pair.Key is 200 or 201 ? chance > 0 : next() < chance );
				}
				// A helmet built in wins over a rolled cap
				if ( want.ContainsKey( 200 ) && want.ContainsKey( 201 ) && want[200] && want[201] ) want[200] = slot.Worn[200][0];
				var fits = new List<int>();
				for ( int c = 0; c < slot.Count; c++ )
				{
					bool ok = true;
					foreach ( var pair in want ) if ( slot.Worn[pair.Key][c] != pair.Value ) { ok = false; break; }
					if ( ok ) fits.Add( c );
				}
				result[slot.Group] = fits.Count == 0 ? 0 : fits[Math.Min( fits.Count - 1, (int)( next() * fits.Count ) )];
			}
			return result;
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
