using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>How a Survive creature acts on what it notices.</summary>
	public enum WandererKind
	{
		/// <summary>Wanders near where it was put; walks over to what it noticed; goes for whoever it has seen.</summary>
		Shambler,

		/// <summary>Stays where it is until something comes near (the middle sight band) or makes a noise; then as a shambler.</summary>
		Ambusher,

		/// <summary>Never moves: turns to what it notices, and watches (and raises the alarm about) whoever it has seen (the Siren camera).</summary>
		Sentinel,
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
	/// How one of Metal Gear Survive's wanderer or creature motion sets behaves (stages 3b and 3c). The sight cones are the
	/// game's (the set named here, in the table named here). The speeds are each set's own clips' root travel (the clips
	/// play in place, so moving at their speed keeps the feet from sliding). The rest (turning, how far it wanders,
	/// which kind) is ours: the game keeps its wanderers' and creatures' behaviour in C++ and its parameter files only
	/// point at parts and archives. So are the attacks' numbers (<see cref="SurviveAttack"/>); their clips and hit frames
	/// are the game's.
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

		/// <summary>Stage 3c: what it attacks with (none: it only goes for you and faces you).</summary>
		public readonly List<SurviveAttack> Attacks = new List<SurviveAttack>();

		/// <summary>How close it comes before standing to swing, metres (from its centre to the target's).</summary>
		public float Approach = 1.2f;

		/// <summary>The Bomber: it blows up when it is hurt or killed, this far (metres) and this hard at the centre.</summary>
		public float BlastRadius, BlastDamage;

		/// <summary>A sentinel that raises the alarm: every wanderer and creature this close (metres) is sent after whoever it sees.</summary>
		public float AlarmRange;

		/// <summary>
		/// The Mimic: it waits buried with only its lure above the floor (it looks like a plant), seeing nothing. Someone
		/// coming within <see cref="WakeRange"/> metres, a noise within <see cref="WakeNoise"/> metres or a hit brings it
		/// out (<see cref="EmergeSeconds"/> of its emerge clips); back home and calm, it burrows under again
		/// (<see cref="BurySeconds"/>). Ours: the game's own rules are C++.
		/// </summary>
		public bool Buried;

		/// <summary>A buried one comes out for someone this close (metres, across the ground) or a noise this close.</summary>
		public float WakeRange = 3f, WakeNoise = 6f;

		/// <summary>How long coming out and going back under take, seconds (its clips' lengths at 60 fps).</summary>
		public float EmergeSeconds, BurySeconds;

		/// <summary>How high its lure stands above the floor while buried, metres (its box shrinks to that).</summary>
		public float LureHeight = 0.9f;

		/// <summary>The fastest any attack's travel moves it, metres per second (the mover must allow it).</summary>
		public float FastestTravel
		{
			get
			{
				float fastest = 0;
				foreach ( var attack in Attacks ) fastest = Math.Max( fastest, attack.TravelSpeed );
				return fastest;
			}
		}

		/// <summary>Adds attacks (stage 3c); returns the profile.</summary>
		public WandererProfile With( params SurviveAttack[] attacks )
		{
			Attacks.AddRange( attacks );
			return this;
		}

		public override string ToString() =>
			$"{Set}: {Kind}, sight {Table}.{Sight}, walk {Walk} m/s, run {( Run > 0 ? Run + " m/s" : "none" )}, turn {TurnRate} deg/s, wander {WanderRadius} m" +
			$", {Attacks.Count} attacks{( BlastRadius > 0 ? $", blast {BlastDamage} dmg in {BlastRadius} m" : "" )}{( AlarmRange > 0 ? $", alarm {AlarmRange} m" : "" )}" +
			( Buried ? $", buried (wakes at {WakeRange} m, noise {WakeNoise} m; out {EmergeSeconds:0.##} s, under {BurySeconds:0.##} s)" : "" );
	}

	/// <summary>The behaviour of Survive's wanderers and the creatures that walk (stage 3b) and their attacks (3c), by motion set.</summary>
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
			var swipe = Swipe( 10 );
			Add( "ssd_wanderer", WandererKind.Shambler, WandererTable.Soldier, "zombie", 0.53f, 2.51f, 120f, 6f, true,
				"Wanderers (and the Pack, armoured and gunner types, which share the set)" ).With(
				swipe,
				// The charging blow: it runs at you 2.6 m with an arm coming down (68fa755c, the attack window, opens at f51)
				new SurviveAttack { Name = "charging blow", Kind = AttackKind.Lunge, Role = MotionRoles.Attack2, Frames = 168, HitFrames = new[] { 51 },
					Damage = 14, MinRange = 2f, MaxRange = 3.5f, Reach = 1.9f, Arc = 90, Cooldown = 3, Weight = 1.5f,
					Travel = 2.5f, TravelFrom = 0, TravelTo = 60, Source = "Zombie_layers #192 enetzmb_s_atk_blw_b" },
				// The grab: it lunges with its arms wide (f40-56; the clip's own "hit" sound at f55), and holds on and bites
				// (the atk_lp loop, whose motion events change state about every 0.75 s) while you stay close
				new SurviveAttack { Name = "grab", Kind = AttackKind.Grab, Role = MotionRoles.Grab, Frames = 90, HitFrames = new[] { 56 },
					Damage = 4, MinRange = 0.8f, MaxRange = 2.2f, Reach = 1.8f, Arc = 70, Cooldown = 5, Weight = 1,
					Travel = 1.6f, TravelFrom = 30, TravelTo = 60, Tick = 0.75f, HoldMax = 3f,
					Source = "Zombie_layers #66 enetzmb_s_atk_st_f, then #294 enetzmb_s_atk_lp" } );
			// The Dasher shambles like the others and sprints (the Skulls' wmu0_s_dsh_spr_a, 8.47 m/s) only at someone it
			// has seen, and comes in with the long charging blow (5 m, the blow at f50) from its sprint
			Add( "ssd_dasher", WandererKind.Shambler, WandererTable.Soldier, "zombie", 0.53f, 8.47f, 120f, 6f, true,
				"Dasher" ).With(
				new SurviveAttack { Name = "dash blow", Kind = AttackKind.Lunge, Role = MotionRoles.Lunge, Frames = 172, HitFrames = new[] { 50 },
					Damage = 18, MinRange = 2.5f, MaxRange = 5.5f, Reach = 2f, Arc = 90, Cooldown = 3, Weight = 3,
					Travel = 5f, TravelFrom = 0, TravelTo = 90, Source = "Zombie_layers #260 enetzmb_s_atk_blw_a" },
				Swipe( 10 ) );
			// Shell: Volgin's heavy walk (vol0non_s_wlk_f_a, 0.97 m/s), the wanderer run; turns slower in its armour. Its
			// own attacks are the crystal arm's: a low sideways sweep and a jump into a two-armed slam that throws you back
			Add( "ssd_shell", WandererKind.Shambler, WandererTable.Soldier, "zombie", 0.97f, 2.51f, 90f, 6f, true,
				"Shell wanderers and the infected Seth" ).With(
				Swipe( 12 ),
				new SurviveAttack { Name = "crystal sweep", Kind = AttackKind.Strike, Role = MotionRoles.Attack2, Frames = 290, HitFrames = new[] { 140 },
					Damage = 25, MinRange = 0, MaxRange = 2.2f, Reach = 2.6f, Arc = 140, Cooldown = 4, Weight = 1.5f,
					Travel = 1.5f, TravelFrom = 72, TravelTo = 135, Source = "ZombieShell_layers #356" },
				new SurviveAttack { Name = "crystal slam", Kind = AttackKind.Slam, Role = MotionRoles.Slam, Frames = 300, HitFrames = new[] { 132 },
					Damage = 35, MinRange = 1.5f, MaxRange = 3.5f, Reach = 1.6f, Radius = 2.2f, Cooldown = 5, Weight = 1.5f, Knockback = true,
					Travel = 2f, TravelFrom = 60, TravelTo = 128, Source = "ZombieShell_layers #440" } ).Approach = 1.4f;
			// Bomber: the wanderer's swipe, its head-and-sac slam (it rears back f64-150, walks in, slams f152-173), and the
			// blast when it is hurt (public guides: shooting one sets it off)
			var bomber = Add( "ssd_bomber", WandererKind.Shambler, WandererTable.Soldier, "zombie", 0.53f, 2.51f, 120f, 6f, true,
				"Bomber" ).With(
				Swipe( 10 ),
				new SurviveAttack { Name = "sac slam", Kind = AttackKind.Slam, Role = MotionRoles.Slam, Frames = 420, HitFrames = new[] { 160 },
					Damage = 20, MinRange = 0, MaxRange = 3f, Reach = 1.4f, Radius = 1.8f, Cooldown = 4, Weight = 2, Knockback = true,
					Travel = 3.8f, TravelFrom = 64, TravelTo = 160, Source = "Zombie_layers #341" } );
			bomber.BlastRadius = 5f;
			bomber.BlastDamage = 60f;
			bomber.Approach = 1.4f;

			// Creatures that walk. Which sight set the insects use is our choice (the boss table is for bosses)
			Add( "ssd_spider", WandererKind.Shambler, WandererTable.Soldier, "zombie", 3.0f, 3.0f, 180f, 5f, false,
				"Spider: walk and run clips both travel 3 m/s" ).With(
				// Rears both front legs up (f41) and slams them down (f47-60); the pounce scuttles 2.3 m and hops up at the end
				new SurviveAttack { Name = "leg slam", Kind = AttackKind.Strike, Role = MotionRoles.Attack, Frames = 104, HitFrames = new[] { 50 },
					Damage = 8, MinRange = 0, MaxRange = 1.6f, Reach = 1.8f, Arc = 100, Cooldown = 1.5f, Weight = 2,
					Source = "Spider_layers #39 0xfc5399b091e41359" },
				new SurviveAttack { Name = "pounce", Kind = AttackKind.Lunge, Role = MotionRoles.Lunge, Frames = 46, HitFrames = new[] { 44 },
					Damage = 10, MinRange = 2.5f, MaxRange = 4.5f, Reach = 1.4f, Arc = 100, Cooldown = 4, Weight = 2,
					Travel = 2.25f, TravelFrom = 0, TravelTo = 44, Source = "Spider_layers #41 0xfc53bc6d6431808b" } ).Approach = 1.1f;
			// Mimic: waits buried as a plant-like lure (Mimic_layers #3) and bursts out (#4, 40 f, then #21, 34 f) for
			// someone within 3 m, a noise within 6 m or a hit; back home and calm it burrows under (#27, 150 f, then #10,
			// 52 f). Out of the ground it shoots a tendril 1.9 m straight out (fully out by f22-24), or leaps 6 m (lands f72)
			var mimic = Add( "ssd_mimic", WandererKind.Ambusher, WandererTable.Soldier, "zombie", 0.75f, 0f, 90f, 0f, false,
				"Mimic: waits buried as a lure; comes out for what comes close, makes a noise or hurts it; walks (0.75 m/s)" ).With(
				new SurviveAttack { Name = "tendril lash", Kind = AttackKind.Strike, Role = MotionRoles.Attack, Frames = 25, HitFrames = new[] { 22 },
					Damage = 6, MinRange = 0, MaxRange = 2.6f, Reach = 2.8f, Arc = 40, Cooldown = 2.5f, Weight = 2,
					Source = "Mimic_layers #16 0xfc51cb3cb851cf7f" },
				new SurviveAttack { Name = "leap", Kind = AttackKind.Lunge, Role = MotionRoles.Lunge, Frames = 90, HitFrames = new[] { 72 },
					Damage = 12, MinRange = 4f, MaxRange = 7f, Reach = 1.6f, Arc = 120, Cooldown = 8, Weight = 2,
					Travel = 6f, TravelFrom = 20, TravelTo = 72, Source = "Mimic_layers #2 0xfc50190b8ddf3e1b" } );
			mimic.Approach = 1.8f;
			mimic.Buried = true;
			mimic.EmergeSeconds = ( 40 + 34 ) / 60f;
			mimic.BurySeconds = ( 150 + 52 ) / 60f;
			mimic.LureHeight = 0.9f;
			// Gecko: kicks close in (the leg is out 3 m ahead at f30), charges crouched 7.3 m from further out, and at range
			// fires its gatling (rgun0's muzzle flash part) in bursts, standing in its idle (no firing clip is known)
			Add( "ssd_gekkou", WandererKind.Shambler, WandererTable.Boss, "base", 1.91f, 4.32f, 90f, 5f, false,
				"Gecko: the boss table's base sight; walk 1.91 m/s, run 4.32 m/s" ).With(
				new SurviveAttack { Name = "kick", Kind = AttackKind.Strike, Role = MotionRoles.Attack, Frames = 160, HitFrames = new[] { 30 },
					Damage = 30, MinRange = 0, MaxRange = 3.5f, Reach = 3.8f, Arc = 100, Cooldown = 3, Weight = 1, Knockback = true,
					Source = "Gecko_layers #0 0xfc500ce39a21759e" },
				new SurviveAttack { Name = "kick (other leg)", Kind = AttackKind.Strike, Role = MotionRoles.Attack2, Frames = 160, HitFrames = new[] { 30 },
					Damage = 30, MinRange = 0, MaxRange = 3.5f, Reach = 3.8f, Arc = 100, Cooldown = 3, Weight = 1, Knockback = true,
					Source = "Gecko_layers #68 0xfc52f2d3d3b72ac1" },
				new SurviveAttack { Name = "charge", Kind = AttackKind.Lunge, Role = MotionRoles.Lunge, Frames = 132, HitFrames = new[] { 30, 50, 70 },
					Damage = 35, MinRange = 6f, MaxRange = 12f, Reach = 2.5f, Arc = 100, Cooldown = 10, Weight = 1.5f, Knockback = true,
					Travel = 7.3f, TravelFrom = 0, TravelTo = 80, Source = "Gecko_layers #79 0xfc5325e1a2196cb1" },
				new SurviveAttack { Name = "gatling", Kind = AttackKind.Burst, Windup = 0.8f, Rounds = 15, Interval = 0.1f,
					Damage = 3, MinRange = 8f, MaxRange = 35f, Cooldown = 3, Weight = 2,
					Source = "no clip (rgun0 MuzzleFlash part)" } ).Approach = 2.8f;
			// Siren camera: never moves; when it sees you it unfolds (#0), hovers (#12) with its red sight line on you, sends
			// every wanderer and creature near it after you, and fires weak shots (its neck MuzzleFlash part)
			var siren = Add( "ssd_sirencamera", WandererKind.Sentinel, WandererTable.Soldier, "zombie", 0f, 0f, 120f, 0f, false,
				"Siren camera: watches, raises the alarm, fires weak shots" ).With(
				new SurviveAttack { Name = "shots", Kind = AttackKind.Burst, Windup = 1.5f, Rounds = 3, Interval = 0.15f,
					Damage = 2, MinRange = 0, MaxRange = 30f, Cooldown = 2, Weight = 1,
					Source = "no clip (MuzzleFlash part at its neck)" } );
			siren.AlarmRange = 40f;
		}

		/// <summary>The wanderers' quick overhead swipe (#462: arm up by f40, flung across f44-52, the attack window 40-52).</summary>
		static SurviveAttack Swipe( float damage ) => new SurviveAttack
		{
			Name = "swipe", Kind = AttackKind.Strike, Role = MotionRoles.Attack, Frames = 56, HitFrames = new[] { 44 },
			Damage = damage, MinRange = 0, MaxRange = 1.7f, Reach = 1.9f, Arc = 120, Cooldown = 1.4f, Weight = 3,
			Travel = 0.9f, TravelFrom = 20, TravelTo = 50, Source = "Zombie_layers #462 0xfc53bd834f02782e (ZombieShell_layers #444)",
		};

		static WandererProfile Add( string set, WandererKind kind, WandererTable table, string sight, float walk, float run, float turn, float wander, bool human, string description )
		{
			var profile = new WandererProfile
			{
				Set = set, Kind = kind, Table = table, Sight = sight, Walk = walk, Run = run, TurnRate = turn,
				WanderRadius = wander, Human = human, Description = description,
			};
			all.Add( profile );
			bySet[set] = profile;
			return profile;
		}
	}
}
