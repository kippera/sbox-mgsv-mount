using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// How one of Survive's flying creatures flies (stage 3c): the Siren camera and Aerial. It hovers a set height above
	/// whatever is under it, flies straight (tracing ahead for walls and up for ceilings, never on the navigation mesh),
	/// turns smoothly and bobs gently. Its clips are baked where the game puts the body (<see cref="MotionClipRef.AsAuthored"/>):
	/// the model's origin is the body in the air, and the flyer sets its height. Distances in metres (the hover height is
	/// the origin's above the ground), speeds in metres a second, turns in degrees a second. The numbers are ours: the
	/// game flies them in C++, and no data file carries them; the clearances are the clips' own reach, posed offline.
	/// </summary>
	public sealed class FlyerProfile
	{
		/// <summary>The motion set (<see cref="MotionCatalog"/>) it flies for.</summary>
		public string Set;

		/// <summary>The origin's height above the ground it hovers at, lowest and highest (a new one is picked for each leg).</summary>
		public float HoverLow, HoverHigh;

		/// <summary>How far the body reaches below and above its origin in its loops (posed): it keeps that much off floors and ceilings.</summary>
		public float Below, Above;

		/// <summary>Its pace on patrol, its pace going somewhere (after someone, or back), how fast it speeds up and slows down, and how fast it turns.</summary>
		public float Cruise, Fast, Acceleration, TurnRate;

		/// <summary>How high and how slow its bob is (metres up and down, seconds a cycle).</summary>
		public float Bob, BobPeriod;

		/// <summary>With no one to watch: how far from where it was put it patrols, and the pause at each point (seconds).</summary>
		public float PatrolRadius, PatrolPause;

		/// <summary>A watcher (the Siren camera) follows whoever it watches this far off (flat), within this much either way.</summary>
		public float FollowDistance, FollowSlack;

		/// <summary>
		/// A circler (Aerial): with no one to go for it circles where it was put, else its target, this far out; it then
		/// swoops (<see cref="SwoopHeight"/>, <see cref="SwoopDistance"/>) every <see cref="SwoopEvery"/> seconds.
		/// 0 for a flyer that doesn't circle.
		/// </summary>
		public float CircleRadius;

		/// <summary>A swoop: down to this origin height, in to this flat distance from the target, for at most this long (seconds).</summary>
		public float SwoopHeight, SwoopDistance, SwoopTime, SwoopEvery;

		/// <summary>How far it sees someone (with a clear line) to circle and swoop at (a circler; a watcher sees as a wanderer).</summary>
		public float SightRange;

		/// <summary>The least room (floor to ceiling, in some direction) it needs to fly about: with less, it hovers where it is.</summary>
		public float OpenRoom;

		/// <summary>Where the numbers come from, for messages.</summary>
		public string Source;

		/// <summary>True for one that circles and swoops (Aerial) rather than patrols and watches (the Siren camera).</summary>
		public bool Circles => CircleRadius > 0;

		public override string ToString() =>
			$"{Set}: hovers {HoverLow}-{HoverHigh} m up (body {Below} m below, {Above} m above), flies {Cruise}/{Fast} m/s (+-{Acceleration} m/s2), " +
			$"turns {TurnRate} deg/s, bobs {Bob} m every {BobPeriod} s, " +
			( Circles ? $"circles {CircleRadius} m out, swoops to {SwoopHeight} m within {SwoopDistance} m every {SwoopEvery} s, sees {SightRange} m"
				: $"patrols {PatrolRadius} m, follows {FollowDistance} m off" ) + $", needs {OpenRoom} m of room";
	}

	/// <summary>The creatures that fly (<see cref="FlyerProfile"/>), by motion set: the Siren camera and Aerial.</summary>
	public static class FlyerProfiles
	{
		static readonly Dictionary<string, FlyerProfile> bySet = new Dictionary<string, FlyerProfile>( StringComparer.OrdinalIgnoreCase );

		/// <summary>Every flyer.</summary>
		public static IEnumerable<FlyerProfile> All => bySet.Values;

		/// <summary>The flyer profile of a motion set, or null (it doesn't fly).</summary>
		public static FlyerProfile Find( string set ) => set != null && bySet.TryGetValue( set, out var profile ) ? profile : null;

		static FlyerProfiles()
		{
			// Siren camera: a moth-sized flyer (1.7 m across the wings). Posed as stored, its body is about its origin, the
			// wings reaching 0.8 m below and 0.9 m above in the wing-beat loop (#12, which bobs 0.14 m itself) and the idle
			Add( new FlyerProfile
			{
				Set = "ssd_sirencamera", HoverLow = 2.5f, HoverHigh = 3.5f, Below = 0.85f, Above = 0.9f,
				Cruise = 1.5f, Fast = 4.5f, Acceleration = 3f, TurnRate = 140f, Bob = 0.12f, BobPeriod = 1.6f,
				PatrolRadius = 8f, PatrolPause = 2.5f, FollowDistance = 8f, FollowSlack = 2.5f, OpenRoom = 2.2f,
				Source = "ours (clearances: SirenCamera_layers #1, #0, #12 posed as stored)",
			} );
			// Aerial: 13 m tall as stored, the tentacles hanging 9 m below the body in the calm hover (#20) and 7.3 m in the
			// busier one (#5), the head 4.4 m above; in the pierce (#30) they draw up to 3.4 m below and one shoots 12 m
			// ahead about 2 m below the body. It flies high (tentacle tips 5 m off the ground), and swoops to 8 m (the busier
			// hover's tips just clear the ground) to pierce
			Add( new FlyerProfile
			{
				Set = "ssd_aerial", HoverLow = 13.5f, HoverHigh = 15f, Below = 9.2f, Above = 4.5f,
				Cruise = 5f, Fast = 9f, Acceleration = 3f, TurnRate = 35f, Bob = 0.6f, BobPeriod = 5f,
				PatrolRadius = 20f, PatrolPause = 0f, CircleRadius = 18f, SightRange = 60f,
				SwoopHeight = 8f, SwoopDistance = 9f, SwoopTime = 6f, SwoopEvery = 9f, OpenRoom = 14f,
				Source = "ours (clearances: Aerial_layers #20, #5, #30 posed as stored)",
			} );
		}

		static void Add( FlyerProfile profile ) => bySet[profile.Set] = profile;
	}
}
