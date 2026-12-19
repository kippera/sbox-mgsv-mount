using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>How a Survive creature acts on what it notices (stage 3b: noticing and going to look, no attacks).</summary>
	public enum WandererKind
	{
		/// <summary>Wanders near where it was put; walks over to what it noticed; goes for whoever it has seen.</summary>
		Shambler,

		/// <summary>Stays where it is until something comes near (the middle sight band) or makes a noise; then as a shambler.</summary>
		Ambusher,
	}

	/// <summary>Which of Survive's perception tables a creature sees by.</summary>
	public enum WandererTable
	{
		/// <summary>Soldier2ParameterTables.lua (<see cref="SoldierSenses.Script"/>, Survive's copy): the soldiers' and wanderers' table.</summary>
		Soldier,

		/// <summary>BossParameterTables.lua (<see cref="SoldierSenses.BossScript"/>): bosses and creatures.</summary>
		Boss,
	}

	/// <summary>
	/// How one of Metal Gear Survive's wanderer or creature motion sets behaves in stage 3b. The sight cones are the
	/// game's (the set named here, in the table named here). The speeds are each set's own clips' root travel (the clips
	/// play in place, so moving at their speed keeps the feet from sliding). The rest (turning, how far it wanders,
	/// which kind) is ours: the game keeps its wanderers' and creatures' behaviour in C++ and its parameter files only
	/// point at parts and archives.
	/// </summary>
	public sealed class WandererProfile
	{
		/// <summary>The motion set it is for (<see cref="MotionSet.Name"/>, e.g. "ssd_wanderer").</summary>
		public string Set;

		public WandererKind Kind;

		/// <summary>The table it sees by, and the sight set in it ("zombie" for the wanderers' own cones, "base" ...).</summary>
		public WandererTable Table;
		public string Sight;

		/// <summary>Walking pace (wandering, going to look) and running pace (going for someone it has seen), metres per second; 0 for no run (it walks).</summary>
		public float Walk, Run;

		/// <summary>How fast it turns on the spot, degrees per second.</summary>
		public float TurnRate;

		/// <summary>How far from where it was put it wanders, metres; 0 for not at all.</summary>
		public float WanderRadius;

		/// <summary>True for a person-shaped body on the human rig (a narrow standing hull); false for a creature sized by its model.</summary>
		public bool Human;

		/// <summary>What it is, for messages and the README.</summary>
		public string Description;

		/// <summary>The pace it goes for someone at, metres per second.</summary>
		public float PursuitSpeed => Run > 0 ? Run : Walk;

		public override string ToString() =>
			$"{Set}: {Kind}, sight {Table}.{Sight}, walk {Walk} m/s, run {( Run > 0 ? Run + " m/s" : "none" )}, turn {TurnRate} deg/s, wander {WanderRadius} m";
	}

	/// <summary>The stage 3b behaviour of Survive's wanderers and the creatures that walk, by motion set.</summary>
	public static class WandererProfiles
	{
		static readonly List<WandererProfile> all = new List<WandererProfile>();
		static readonly Dictionary<string, WandererProfile> bySet = new Dictionary<string, WandererProfile>( StringComparer.OrdinalIgnoreCase );

		public static IReadOnlyList<WandererProfile> All => all;

		/// <summary>The profile for a motion set (<see cref="MotionSet.Name"/>), or null: that character keeps standing.</summary>
		public static WandererProfile Find( string set ) => set != null && bySet.TryGetValue( set, out var profile ) ? profile : null;

		static WandererProfiles()
		{
			// Wanderers: the game's zombie sight set; walk enetzmb_s_wlk_non_a 0.53 m/s, run enetzmb_s_run_non_a 2.51 m/s
			Add( "ssd_wanderer", WandererKind.Shambler, WandererTable.Soldier, "zombie", 0.53f, 2.51f, 120f, 6f, true,
				"Wanderers (and the Bomber, Pack, armoured and gunner types, which share the set)" );
			// The Dasher shambles like the others and sprints (the Skulls' wmu0_s_dsh_spr_a, 8.47 m/s) only at someone it has seen
			Add( "ssd_dasher", WandererKind.Shambler, WandererTable.Soldier, "zombie", 0.53f, 8.47f, 120f, 6f, true,
				"Dasher" );
			// Shell: Volgin's heavy walk (vol0non_s_wlk_f_a, 0.97 m/s), the wanderer run; turns slower in its armour
			Add( "ssd_shell", WandererKind.Shambler, WandererTable.Soldier, "zombie", 0.97f, 2.51f, 90f, 6f, true,
				"Shell wanderers and the infected Seth" );

			// Creatures that walk. Which sight set the insects use is our choice (the boss table is for bosses)
			Add( "ssd_spider", WandererKind.Shambler, WandererTable.Soldier, "zombie", 3.0f, 3.0f, 180f, 5f, false,
				"Spider: walk and run clips both travel 3 m/s" );
			Add( "ssd_mimic", WandererKind.Ambusher, WandererTable.Soldier, "zombie", 0.75f, 0f, 90f, 0f, false,
				"Mimic: waits; walks (0.75 m/s) to what comes near or makes a noise" );
			Add( "ssd_gekkou", WandererKind.Shambler, WandererTable.Boss, "base", 1.91f, 4.32f, 90f, 5f, false,
				"Gecko: the boss table's base sight; walk 1.91 m/s, run 4.32 m/s" );
		}

		static void Add( string set, WandererKind kind, WandererTable table, string sight, float walk, float run, float turn, float wander, bool human, string description )
		{
			var profile = new WandererProfile
			{
				Set = set, Kind = kind, Table = table, Sight = sight, Walk = walk, Run = run, TurnRate = turn,
				WanderRadius = wander, Human = human, Description = description,
			};
			all.Add( profile );
			bySet[set] = profile;
		}
	}
}
