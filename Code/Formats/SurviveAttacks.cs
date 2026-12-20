using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>The shape of one of Metal Gear Survive's attacks (stage 3c).</summary>
	public enum AttackKind
	{
		/// <summary>A blow in front: everyone hostile within <see cref="SurviveAttack.Reach"/> and <see cref="SurviveAttack.Arc"/> at each hit frame.</summary>
		Strike,

		/// <summary>A strike that closes the distance first: the clip's root travel (which the baker leaves out) is covered by the mover.</summary>
		Lunge,

		/// <summary>A strike that, when it lands on someone, holds them (the grab-hold loop) and bites every <see cref="SurviveAttack.Tick"/> while they stay close.</summary>
		Grab,

		/// <summary>A blow that lands in a circle (<see cref="SurviveAttack.Radius"/>) <see cref="SurviveAttack.Reach"/> in front, and throws people back.</summary>
		Slam,

		/// <summary>Hitscan rounds at the target: <see cref="SurviveAttack.Rounds"/> of them, <see cref="SurviveAttack.Interval"/> apart, after a windup.</summary>
		Burst,

		/// <summary>A long blow along a line straight ahead (<see cref="SurviveAttack.Reach"/> long, <see cref="SurviveAttack.Radius"/> either side).</summary>
		Line,

		/// <summary>A cloud in a cone ahead that hurts by the second (<see cref="SurviveAttack.Damage"/> per second for <see cref="SurviveAttack.Duration"/>).</summary>
		Breath,

		/// <summary>A blow everyone within <see cref="SurviveAttack.Reach"/> of the body feels, after a windup, and is thrown back by.</summary>
		Shockwave,
	}

	/// <summary>
	/// One attack of a Survive wanderer, creature or boss (stage 3c). Distances are metres, times seconds, frames the
	/// clip's own at 60 fps. Which clip and the hit frames are the game's (the clip's own motion events and our renders);
	/// damage, ranges and cooldowns are ours: the game keeps them in C++, and no data file carries them.
	/// </summary>
	public sealed class SurviveAttack
	{
		/// <summary>Short name, for the debug overlay and messages ("swipe", "grab", ...).</summary>
		public string Name;

		public AttackKind Kind;

		/// <summary>The one-shot it plays (<see cref="MotionRoles"/>), or null for one with no clip (it keeps its idle or stance).</summary>
		public string Role;

		/// <summary>The clip's length in frames (checked against the archive by the verify tool); 0 with no clip.</summary>
		public int Frames;

		/// <summary>The frames it hurts at (a <see cref="AttackKind.Breath"/> starts at the first).</summary>
		public int[] HitFrames = Array.Empty<int>();

		/// <summary>Damage per hit (per round, per bite; per second for a breath).</summary>
		public float Damage;

		/// <summary>It starts this attack only with the target this far away (flat distance from its centre).</summary>
		public float MinRange, MaxRange;

		/// <summary>How far the blow reaches from its centre (a slam: where its circle lands); a line's length; a shockwave's radius.</summary>
		public float Reach;

		/// <summary>The full angle in front it hurts in (degrees); 360 all round. For a statue's tail sweep, the cone behind is used (<see cref="Behind"/>).</summary>
		public float Arc = 120f;

		/// <summary>True when the target must be beside or behind it (a tail sweep), not in front.</summary>
		public bool Behind;

		/// <summary>A slam's circle, a line's half width.</summary>
		public float Radius;

		/// <summary>Seconds before it may pick this attack again (after the clip ends).</summary>
		public float Cooldown;

		/// <summary>The odds among the attacks that are ready and in range.</summary>
		public float Weight = 1f;

		/// <summary>Metres of root travel the mover covers, between these two frames (the clip plays in place).</summary>
		public float Travel;
		public int TravelFrom, TravelTo;

		/// <summary>A grab: seconds between bites, and the longest hold.</summary>
		public float Tick, HoldMax;

		/// <summary>A burst: rounds, seconds between them, and the windup before the first (a clip-less one).</summary>
		public int Rounds;
		public float Interval, Windup;

		/// <summary>A breath: how long it blows, seconds.</summary>
		public float Duration;

		/// <summary>True when a hit throws the target back (tagged as an explosion, which the sandbox player is pushed by).</summary>
		public bool Knockback;

		/// <summary>Where the clip and timing come from, for the README and messages.</summary>
		public string Source;

		/// <summary>How long the attack takes: the clip, or a clip-less one's windup plus its rounds or breath.</summary>
		public float Seconds => Frames > 0 ? Frames / 60f : Windup + Math.Max( Rounds - 1, 0 ) * Interval + Duration + 0.2f;

		/// <summary>The seconds of its first hit (a clip-less one: after its windup).</summary>
		public float FirstHit => HitFrames.Length > 0 ? HitFrames[0] / 60f : Windup;

		/// <summary>Metres per second the mover goes to cover <see cref="Travel"/>; 0 for none.</summary>
		public float TravelSpeed => Travel > 0 && TravelTo > TravelFrom ? Travel / ( ( TravelTo - TravelFrom ) / 60f ) : 0f;

		public override string ToString() =>
			$"{Name} ({Kind}{( Role != null ? ", " + Role + " " + Frames + " f, hit " + string.Join( "/", HitFrames ) : ", no clip" )}): " +
			$"{MinRange}-{MaxRange} m, {Damage} dmg{( Kind == AttackKind.Breath ? "/s" : "" )}, cooldown {Cooldown} s" +
			( Travel > 0 ? $", travel {Travel} m f{TravelFrom}-{TravelTo}" : "" );
	}

	/// <summary>
	/// The stage 3c attacks of Survive's huge characters, which stand as statues (CharacterPrefab): what each does from
	/// where it stands, by motion set. Lord of Dust's attacks play no clip: each segment of its chain plays the same idle
	/// so they meet, and any other clip would pull them apart. REX and Shagohod have none: in Survive they are support
	/// summons on the player's side.
	/// </summary>
	public static class BossProfiles
	{
		static readonly Dictionary<string, List<SurviveAttack>> bySet = new Dictionary<string, List<SurviveAttack>>( StringComparer.OrdinalIgnoreCase );

		/// <summary>The sets with attacks.</summary>
		public static IEnumerable<KeyValuePair<string, List<SurviveAttack>>> All => bySet;

		/// <summary>The attacks of a statue's motion set, or null (it stays still).</summary>
		public static IReadOnlyList<SurviveAttack> Find( string set ) => set != null && bySet.TryGetValue( set, out var list ) ? list : null;

		static BossProfiles()
		{
			// Gluttony ("Big Mouth"): the lunging bite (#37: rears up by f44, the head comes down f70-87) and the tail
			// sweep (#6: the tail whips round behind, f84-150). Its 6.5 m of lunge travel is left out: it bites from where it stands
			bySet["ssd_gluttony"] = new List<SurviveAttack>
			{
				new SurviveAttack { Name = "bite", Kind = AttackKind.Strike, Role = MotionRoles.Attack, Frames = 219, HitFrames = new[] { 78 },
					Damage = 45, MinRange = 0, MaxRange = 10, Reach = 11, Arc = 60, Cooldown = 6, Weight = 2,
					Source = "Gluttony_layers #37 0xfc5281ddf31965d2" },
				new SurviveAttack { Name = "tail sweep", Kind = AttackKind.Strike, Role = MotionRoles.Attack2, Frames = 220, HitFrames = new[] { 100, 140 },
					Damage = 30, MinRange = 0, MaxRange = 8, Reach = 8.5f, Arc = 220, Behind = true, Cooldown = 8, Knockback = true,
					Source = "Gluttony_layers #6 0xfc50488c3fd12798" },
			};
			// Aerial ("Frostbite"): a tentacle shot straight ahead (#30: out to about 14 m at f21-30), and a clip-less
			// frost breath further out (the game's Breath effects at its mouth)
			bySet["ssd_aerial"] = new List<SurviveAttack>
			{
				new SurviveAttack { Name = "tentacle pierce", Kind = AttackKind.Line, Role = MotionRoles.Attack, Frames = 60, HitFrames = new[] { 24 },
					Damage = 35, MinRange = 0, MaxRange = 13, Reach = 14, Radius = 1.5f, Cooldown = 4, Weight = 2,
					Source = "Aerial_layers #30 0xfc5240e27c91c87a" },
				new SurviveAttack { Name = "frost breath", Kind = AttackKind.Breath, Windup = 1.5f, Duration = 2.5f,
					Damage = 10, MinRange = 8, MaxRange = 25, Reach = 25, Arc = 30, Cooldown = 10,
					Source = "no clip (Breath effect parts at CNP_MOUTH)" },
			};
			// Lord of Dust: a dust breath from the head of the chain and a stamp felt around every segment, no clips
			bySet["ssd_kaiju"] = new List<SurviveAttack>
			{
				new SurviveAttack { Name = "dust breath", Kind = AttackKind.Breath, Windup = 2f, Duration = 3f,
					Damage = 12, MinRange = 0, MaxRange = 35, Reach = 35, Arc = 35, Cooldown = 15, Weight = 2,
					Source = "no clip (Breath effect part at CNP_FRONT)" },
				new SurviveAttack { Name = "stamp", Kind = AttackKind.Shockwave, Windup = 1f,
					Damage = 25, MinRange = 0, MaxRange = 10, Reach = 10, Arc = 360, Cooldown = 8, Knockback = true,
					Source = "no clip (FootStamp effect part)" },
			};
		}
	}
}
