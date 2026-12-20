using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>One loop a mover plays while it moves: its role, and how fast its own root travels (metres a second).</summary>
	public sealed class MachineGait
	{
		public string Role;
		public float ClipSpeed;
		public MachineGait( string role, float clipSpeed ) { Role = role; ClipSpeed = clipSpeed; }
	}

	/// <summary>
	/// How one of Survive's huge characters moves by itself over open ground (stage 3c): one too big for the navigation
	/// mesh's agent (the mesh is baked for a 1 m one) goes in straight lines, tracing ahead for what is in its way and
	/// turning by itself. The Shagohod (22 m long, 8 m wide) drives; Gluttony and the Lord of Dust walk
	/// (<see cref="Walks"/>). Speeds in metres per second, turns in degrees per second, distances in metres. The numbers
	/// are ours: the game moves its bosses and summons in C++, and no data file carries them; the clips' speeds are their
	/// own root travel.
	/// </summary>
	public sealed class MachineProfile
	{
		/// <summary>The motion set (<see cref="MotionCatalog"/>) whose idle and <see cref="Gaits"/> it plays.</summary>
		public string Set;

		/// <summary>
		/// A creature that walks, not a machine: it stands for its attacks (one that carries root travel,
		/// <see cref="SurviveAttack.Travel"/>, takes it along), and its arrival distances grow with its turning circle.
		/// </summary>
		public bool Walks;

		/// <summary>Its speed going for someone, and how fast it speeds up and slows down (per second).</summary>
		public float DriveSpeed, Acceleration, Braking;

		/// <summary>Its speed with no one to go for (0: <see cref="DriveSpeed"/>).</summary>
		public float WanderSpeed;

		/// <summary>Its speed going for someone further than <see cref="RunBeyond"/> metres (0: never faster than <see cref="DriveSpeed"/>).</summary>
		public float RunSpeed, RunBeyond;

		/// <summary>How fast it turns while moving, and standing (it pivots).</summary>
		public float TurnRate, PivotRate;

		/// <summary>
		/// The tightest circle it turns on, metres (0: none, it pivots on the spot): it turns only as it moves, and to turn
		/// round it creeps on at half its wandering speed. A chain's head (Lord of Dust), whose segments would fold into it.
		/// </summary>
		public float TurnRadius;

		/// <summary>
		/// The loops it moves with, slowest first: the fastest whose clip speed it is over by a tenth plays (and stays down
		/// to that clip speed). Each plays at the speed over its <see cref="MachineGait.ClipSpeed"/>, so its feet keep
		/// pace with the ground, between <see cref="MinPlayback"/> and <see cref="MaxPlayback"/>.
		/// </summary>
		public MachineGait[] Gaits = Array.Empty<MachineGait>();
		public float MinPlayback = 0.35f, MaxPlayback = 1f;

		/// <summary>How far it sees someone (with a clear line), and how near it goes to them before it stops and faces them.</summary>
		public float SightRange, StopRange;

		/// <summary>
		/// With no one to go for: each leg it goes, how far it strays from where it was put, the pause between legs (seconds),
		/// and how far to either side of where it faces a leg may turn (degrees).
		/// </summary>
		public float WanderLeg, WanderRadius, WanderPause, WanderArc = 120f;

		/// <summary>How much open ground it needs, in some direction, to move at all: with less where it is put, it stands as a statue.</summary>
		public float OpenGround;

		/// <summary>The highest step it goes up (anything taller in its way is a wall) and the deepest drop it goes down.</summary>
		public float Step, Drop;

		/// <summary>Where the numbers come from, for messages.</summary>
		public string Source;

		/// <summary>Its speed with no one to go for.</summary>
		public float Cruise => WanderSpeed > 0 ? WanderSpeed : DriveSpeed;

		/// <summary>The gait (index into <see cref="Gaits"/>) to play at <paramref name="speed"/> metres a second, from <paramref name="current"/>.</summary>
		public int GaitFor( float speed, int current )
		{
			int gait = Math.Max( 0, Math.Min( current, Gaits.Length - 1 ) );
			while ( gait + 1 < Gaits.Length && speed > Gaits[gait + 1].ClipSpeed * 1.1f ) gait++;
			while ( gait > 0 && speed < Gaits[gait].ClipSpeed ) gait--;
			return gait;
		}

		/// <summary>How fast gait <paramref name="gait"/> plays at <paramref name="speed"/> metres a second.</summary>
		public float Playback( float speed, int gait ) =>
			gait >= 0 && gait < Gaits.Length && Gaits[gait].ClipSpeed > 0 ? Math.Max( MinPlayback, Math.Min( MaxPlayback, speed / Gaits[gait].ClipSpeed ) ) : 1f;

		public override string ToString() =>
			$"{Set}: {( Walks ? "walks" : "drives" )} {DriveSpeed} m/s{( RunSpeed > 0 ? $" ({RunSpeed} beyond {RunBeyond} m)" : "" )}{( WanderSpeed > 0 ? $", wanders at {WanderSpeed}" : "" )} (+{Acceleration}/-{Braking} m/s2), " +
			$"turns {TurnRate} deg/s ({( TurnRadius > 0 ? $"on {TurnRadius} m at the tightest" : $"{PivotRate} standing" )}), loops {string.Join( ", ", Array.ConvertAll( Gaits, g => $"{g.Role} {g.ClipSpeed} m/s" ) )} played x{MinPlayback}-{MaxPlayback}, " +
			$"sees {SightRange} m, stops {StopRange} m away, wanders {WanderLeg} m legs within {WanderRadius} m, needs {OpenGround} m open, step {Step} m, drop {Drop} m";
	}

	/// <summary>The huge characters that move by themselves (<see cref="MachineProfile"/>), by motion set: Shagohod, Gluttony, Lord of Dust.</summary>
	public static class MachineProfiles
	{
		static readonly Dictionary<string, MachineProfile> bySet = new Dictionary<string, MachineProfile>( StringComparer.OrdinalIgnoreCase );

		/// <summary>Every one that moves.</summary>
		public static IEnumerable<MachineProfile> All => bySet.Values;

		/// <summary>The machine profile of a motion set, or null (it doesn't drive).</summary>
		public static MachineProfile Find( string set ) => set != null && bySet.TryGetValue( set, out var profile ) ? profile : null;

		static MachineProfiles()
		{
			// Shagohod: its drive loop (Shagohod_layers #5, frames 609-705) covers 83 m in 1.6 s as the rampage run slows
			// down (63 m/s to 25); driven at 8 m/s the loop plays at a third of its speed (its least), the screws churning
			Add( new MachineProfile
			{
				Set = "ssd_shagohod", DriveSpeed = 8f, Acceleration = 3f, Braking = 8f, TurnRate = 25f, PivotRate = 12f,
				Gaits = new[] { new MachineGait( MotionRoles.Run, 52f ) }, SightRange = 120f, StopRange = 25f, WanderLeg = 60f, WanderRadius = 150f, WanderPause = 4f,
				OpenGround = 30f, Step = 1.5f, Drop = 3f,
				Source = "ours (drive loop: Shagohod_layers #5 frames 609-705, 83 m in 96 frames)",
			} );
			// Gluttony: its walk (#16) covers 6.0 m in 159 frames (2.26 m/s), its run (#29) 5.5 m in 119 (2.77 m/s). It
			// ambles about at 1.8 m/s, walks at whoever it sees, and runs at 4.2 m/s (the run 1.5 times as fast) at one
			// further than 25 m; it stops 8 m short (its jaws are 7 m in front of its middle), in reach of its bite
			Add( new MachineProfile
			{
				Set = "ssd_gluttony", Walks = true, DriveSpeed = 2.26f, WanderSpeed = 1.8f, RunSpeed = 4.2f, RunBeyond = 25f,
				Acceleration = 2f, Braking = 4f, TurnRate = 40f, PivotRate = 30f,
				Gaits = new[] { new MachineGait( MotionRoles.Walk, 2.26f ), new MachineGait( MotionRoles.Run, 2.77f ) }, MaxPlayback = 1.6f,
				SightRange = 60f, StopRange = 8f, WanderLeg = 25f, WanderRadius = 60f, WanderPause = 4f,
				OpenGround = 15f, Step = 1.2f, Drop = 3f,
				Source = "ours (walk: Gluttony_layers #16, 6.0 m in 159 frames; run: #29, 5.5 m in 119 frames)",
			} );
			// Lord of Dust: the head of its chain walks (Kaiju_layers #3: 18.0 m in 579 frames, 1.87 m/s) and the other three
			// segments follow its trail. It wanders at 1.5 m/s and goes for whoever it sees at 2.4 m/s, turning at up to 2
			// degrees a second and on a circle no tighter than 70 m across its radius (a 50 m segment's chord then sits under
			// 5 m inside the trail); it never turns on the spot, which would fold the segments behind into the head
			Add( new MachineProfile
			{
				Set = "ssd_kaiju", Walks = true, DriveSpeed = 2.4f, WanderSpeed = 1.5f, Acceleration = 0.5f, Braking = 1f,
				TurnRate = 2f, PivotRate = 1.5f, TurnRadius = 70f,
				Gaits = new[] { new MachineGait( MotionRoles.Walk, 1.87f ) }, MaxPlayback = 1.4f,
				SightRange = 150f, StopRange = 30f, WanderLeg = 150f, WanderRadius = 300f, WanderPause = 10f, WanderArc = 50f,
				OpenGround = 60f, Step = 3f, Drop = 6f,
				Source = "ours (walk: Kaiju_layers #3, 18.0 m in 579 frames)",
			} );
		}

		static void Add( MachineProfile profile ) => bySet[profile.Set] = profile;
	}
}
