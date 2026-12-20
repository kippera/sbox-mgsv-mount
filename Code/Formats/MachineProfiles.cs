using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// How one of Survive's machines drives (stage 3c): one too big for the navigation mesh's agent (Shagohod is 22 m long
	/// and 8 m wide; the mesh is baked for a 1 m one) drives itself in straight lines over open ground, tracing ahead for
	/// what is in its way and turning by itself. Speeds in metres per second, turns in degrees per second, distances in
	/// metres. The numbers are ours: the game drives its summons in C++, and no data file carries them.
	/// </summary>
	public sealed class MachineProfile
	{
		/// <summary>The motion set (<see cref="MotionCatalog"/>) whose idle and drive (<see cref="MotionRoles.Run"/>) loops it plays.</summary>
		public string Set;

		/// <summary>Its cruising speed, and how fast it speeds up and slows down (per second).</summary>
		public float DriveSpeed, Acceleration, Braking;

		/// <summary>How fast it turns while driving, and standing (it pivots on its screws).</summary>
		public float TurnRate, PivotRate;

		/// <summary>
		/// How fast the drive loop's own root travels (its stretch of the clip covered this many metres a second): the loop
		/// plays at the speed over this, never slower than <see cref="MinPlayback"/> nor faster than 1.
		/// </summary>
		public float ClipSpeed, MinPlayback = 0.35f;

		/// <summary>How far it sees someone (with a clear line), and how near it drives to them before it stops and faces them.</summary>
		public float SightRange, StopRange;

		/// <summary>With no one to go for: each leg it drives, how far it strays from where it was put, and the pause between legs (seconds).</summary>
		public float WanderLeg, WanderRadius, WanderPause;

		/// <summary>How much open ground it needs, in some direction, to drive at all: with less where it is put, it stands as a statue.</summary>
		public float OpenGround;

		/// <summary>The highest step it drives up (anything taller in its way is a wall) and the deepest drop it drives down.</summary>
		public float Step, Drop;

		/// <summary>Where the numbers come from, for messages.</summary>
		public string Source;

		/// <summary>Seconds of the drive loop per second played at <paramref name="speed"/> metres a second.</summary>
		public float Playback( float speed ) => ClipSpeed > 0 ? Math.Max( MinPlayback, Math.Min( 1f, speed / ClipSpeed ) ) : 1f;

		public override string ToString() =>
			$"{Set}: drives {DriveSpeed} m/s (+{Acceleration}/-{Braking} m/s2), turns {TurnRate} deg/s ({PivotRate} standing), drive loop {ClipSpeed} m/s, " +
			$"sees {SightRange} m, stops {StopRange} m away, wanders {WanderLeg} m legs within {WanderRadius} m, needs {OpenGround} m open, step {Step} m, drop {Drop} m";
	}

	/// <summary>The machines that drive (<see cref="MachineProfile"/>), by motion set: Shagohod.</summary>
	public static class MachineProfiles
	{
		static readonly Dictionary<string, MachineProfile> bySet = new Dictionary<string, MachineProfile>( StringComparer.OrdinalIgnoreCase );

		/// <summary>Every machine that drives.</summary>
		public static IEnumerable<MachineProfile> All => bySet.Values;

		/// <summary>The machine profile of a motion set, or null (it doesn't drive).</summary>
		public static MachineProfile Find( string set ) => set != null && bySet.TryGetValue( set, out var profile ) ? profile : null;

		static MachineProfiles()
		{
			// Shagohod: its drive loop (Shagohod_layers #5, frames 609-705) covers 83 m in 1.6 s as the rampage run slows
			// down (63 m/s to 25); driven at 8 m/s the loop plays at a third of its speed, the screws churning
			Add( new MachineProfile
			{
				Set = "ssd_shagohod", DriveSpeed = 8f, Acceleration = 3f, Braking = 8f, TurnRate = 25f, PivotRate = 12f,
				ClipSpeed = 52f, SightRange = 120f, StopRange = 25f, WanderLeg = 60f, WanderRadius = 150f, WanderPause = 4f,
				OpenGround = 30f, Step = 1.5f, Drop = 3f,
				Source = "ours (drive loop: Shagohod_layers #5 frames 609-705, 83 m in 96 frames)",
			} );
		}

		static void Add( MachineProfile profile ) => bySet[profile.Set] = profile;
	}
}
