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

		/// <summary>
		/// Missiles at the target: <see cref="SurviveAttack.Rounds"/> of them, <see cref="SurviveAttack.Interval"/> apart,
		/// after a windup, each flying at <see cref="SurviveAttack.Speed"/> and turning toward the target by
		/// <see cref="SurviveAttack.Homing"/>; each bursts on what it hits (or near someone), hurting everyone within
		/// <see cref="SurviveAttack.Radius"/> by up to <see cref="SurviveAttack.Damage"/>.
		/// </summary>
		Missile,

		/// <summary>
		/// A beam from a muzzle (<see cref="SurviveAttack.Muzzles"/>), swept the way the clip turns it: on between each pair
		/// of hit frames (from the first to the second, the third to the fourth...), <see cref="SurviveAttack.Reach"/> long and
		/// <see cref="SurviveAttack.Radius"/> either side, hurting <see cref="SurviveAttack.Damage"/> per second whoever it
		/// crosses. It dips to the target's distance.
		/// </summary>
		Beam,

		/// <summary>
		/// A charge (a machine that drives, <see cref="MachineProfiles"/>): after <see cref="SurviveAttack.Windup"/>, in
		/// which its jets (<see cref="SurviveAttack.Muzzles"/>, pointing back) light, it runs straight at where the target
		/// was at <see cref="SurviveAttack.Speed"/> for up to <see cref="SurviveAttack.Duration"/> seconds; everyone its
		/// front meets (its width, and <see cref="SurviveAttack.Reach"/> ahead of it) is hurt once and thrown aside.
		/// </summary>
		Ram,

		/// <summary>A show of force: it plays its clip and hurts no one.</summary>
		Taunt,
	}

	/// <summary>
	/// Where a gun or a launcher fires from (stage 3c): a point on one of the body's bones, as the game's connection points
	/// place it. A weapon hung on the body (the Gecko's gatling and missile pod are separate parts at its arms' CNP_WP_R and
	/// CNP_WP_L) is a chain of points: the body's point on its bone, then the weapon's own point (on the weapon's root,
	/// or on one of its bones, whose bind place counts). Fox models carry no bind rotations, so the offset is in the bone's
	/// frame as the model's frame moved to the bone, and the animation's turn of the bone carries the point.
	/// The numbers are written in; SENSES=1 recomputes them from the .fcnp and .fmdl files of <see cref="Chain"/>.
	/// A point of our own on a body with no connection point there (RAY's leg tubes) names only the body's model in its
	/// chain (<see cref="Placed"/>); SENSES then checks only that the bone is the model's.
	/// </summary>
	public sealed class MuzzlePoint
	{
		/// <summary>Short name, for messages ("pod A").</summary>
		public string Name;

		/// <summary>The body's bone it rides on ("SKL_010_ARML").</summary>
		public string Bone;

		/// <summary>The point in the bone's frame, Fox metres (Y up, +Z forward, +X the model's left).</summary>
		public System.Numerics.Vector3 Offset;

		/// <summary>The way it fires, in the bone's frame, Fox axes.</summary>
		public System.Numerics.Vector3 Forward = System.Numerics.Vector3.UnitZ;

		/// <summary>
		/// Where the numbers come from, body first: "&lt;.fcnp stem&gt;#&lt;point&gt;" for each link ("gec0_main0_def#CNP_WP_L",
		/// "gec0_ltwo0_def#CNP_MUZZLE_FLASH_A"). Each later link's file is the weapon part hung at the point before.
		/// </summary>
		public string[] Chain = Array.Empty<string>();

		/// <summary>
		/// A beam's heading comes from the bone's side (Fox X, square to it on the level) rather than from its own way:
		/// RAY's head bows so far that the water cutter's way points nearly straight down, and its level part then swings
		/// wildly, while the head's side axis stays level and follows where the head faces (within about 15 deg, posed offline).
		/// </summary>
		public bool HeadingFromSide;

		/// <summary>True for a point placed by us, not read from a connection point: its chain is only the body's model stem.</summary>
		public bool Placed => Chain.Length == 1 && Chain[0].IndexOf( '#' ) < 0;

		/// <summary>The bone's name as a built model has it when no dictionary names it: "SKL_" and its 48-bit hash.</summary>
		public string HashedBone => "SKL_" + FmdlNames.Hash( Bone ).ToString( "x12" );

		/// <summary><see cref="Offset"/> in s&amp;box space (inches, Z up, +X forward), in the bone's frame.</summary>
		public System.Numerics.Vector3 EngineOffset => FmdlCoordinates.Position( Offset );

		/// <summary><see cref="Forward"/> in s&amp;box axes, in the bone's frame.</summary>
		public System.Numerics.Vector3 EngineForward => FmdlCoordinates.Direction( Forward );

		public override string ToString() => $"{Name} on {Bone} at ({Offset.X:0.###}, {Offset.Y:0.###}, {Offset.Z:0.###})";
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

		/// <summary>The frames it hurts at (a <see cref="AttackKind.Breath"/> starts at the first; a <see cref="AttackKind.Beam"/> burns from each odd one to the next).</summary>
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

		/// <summary>A slam's circle, a line's half width, a missile's blast.</summary>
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

		/// <summary>A burst or missiles: rounds, seconds between them, and the windup before the first (with a clip: the seconds into it).</summary>
		public int Rounds;
		public float Interval, Windup;

		/// <summary>
		/// A burst or missiles: the points they leave from, taken in turn (none: the front of the body, about its eyes;
		/// a statue: the front of its head part).
		/// </summary>
		public MuzzlePoint[] Muzzles = Array.Empty<MuzzlePoint>();

		/// <summary>A burst: degrees each round may stray (0: the attacker's own default).</summary>
		public float Spread;

		/// <summary>Missiles: metres per second, and degrees per second each turns toward its target.</summary>
		public float Speed, Homing;

		/// <summary>Missiles: degrees above the muzzle's way they leave at (they arc, then home in).</summary>
		public float Loft;

		/// <summary>True for an attack that hurts no one (<see cref="AttackKind.Taunt"/>): it needs no damage.</summary>
		public bool Harmless => Kind == AttackKind.Taunt;

		/// <summary>
		/// True for an attack made only from under the floor (its clip has a <see cref="MotionRoles.Underground"/> role):
		/// the buried Mimic's ground grab. Never picked out of the ground.
		/// </summary>
		public bool FromBelow => Role != null && MotionRoles.IsUnderground( Role );

		/// <summary>True for an attack fired from range (a burst or missiles): it needs a clear line, not a level target.</summary>
		public bool Ranged => Kind == AttackKind.Burst || Kind == AttackKind.Missile;

		/// <summary>A breath: how long it blows, seconds.</summary>
		public float Duration;

		/// <summary>True when a hit throws the target back (tagged as an explosion, which the sandbox player is pushed by).</summary>
		public bool Knockback;

		/// <summary>Where the clip and timing come from, for the README and messages.</summary>
		public string Source;

		/// <summary>How long the attack takes: the clip, or a clip-less one's windup plus its rounds or breath.</summary>
		public float Seconds => Math.Max( Frames / 60f, Frames > 0 && !Ranged ? 0f : Windup + Math.Max( Rounds - 1, 0 ) * Interval + Duration + 0.2f );

		/// <summary>The seconds of its first hit (a clip-less one: after its windup).</summary>
		public float FirstHit => HitFrames.Length > 0 ? HitFrames[0] / 60f : Windup;

		/// <summary>Missiles: the longest a missile flies before it bursts on its own, seconds.</summary>
		public float Flight => Speed > 0 ? ( MaxRange * 1.3f + 5f ) / Speed : 0f;

		/// <summary>Metres per second the mover goes to cover <see cref="Travel"/>; 0 for none.</summary>
		public float TravelSpeed => Travel > 0 && TravelTo > TravelFrom ? Travel / ( ( TravelTo - TravelFrom ) / 60f ) : 0f;

		public override string ToString() =>
			$"{Name} ({Kind}{( Role != null ? ", " + Role + " " + Frames + " f, hit " + string.Join( "/", HitFrames ) : ", no clip" )}): " +
			$"{MinRange}-{MaxRange} m, {Damage} dmg{( Kind == AttackKind.Breath || Kind == AttackKind.Beam ? "/s" : "" )}, cooldown {Cooldown} s" +
			( Travel > 0 ? $", travel {Travel} m f{TravelFrom}-{TravelTo}" : "" ) +
			( Kind == AttackKind.Missile ? $", {Rounds} x {Speed} m/s homing {Homing} deg/s, blast {Radius} m" : "" ) +
			( Muzzles.Length > 0 ? $", from {Muzzles.Length} muzzle{( Muzzles.Length > 1 ? "s" : "" )} on {Muzzles[0].Bone}" : "" );
	}

	/// <summary>
	/// The stage 3c attacks of Survive's huge characters, which stand as statues (CharacterPrefab): what each does from
	/// where it stands, by motion set. Lord of Dust's attacks play no clip: each segment of its chain plays the same idle
	/// so they meet, and any other clip would pull them apart. REX and RAY are support summons on the player's side in
	/// Survive: their attacks are our own design on their clips and connection points. Shagohod, also a summon there, drives
	/// (<see cref="MachineProfiles"/>) and attacks on the move, with attacks of ours too.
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
			// Metal Gear REX: in Survive a summon on the player's side, so its attacks are ours, built on its own clips and
			// connection points. The crouched sweep (#1: the head swings 17 deg right by f80, 12 deg left by f150, back by
			// f200) sweeps the laser under its cockpit (CNP_LAS) from f50 to f190; the twin vulcans at the sides of its head
			// (CNP_bal_def_a/b) fire with no clip; in the lower rear-up (#3: highest f100-140) the leg pods (CNP_mis_def_a-f
			// on the right leg, g-l on the left, the tubes pointed up and forward) fire, and in the higher one (#4: highest
			// f110-150) the eight vertical cells on its back (CNP_mis_def_p-w, straight up); a stomp shakes the ground near
			// it with no clip. Against the player's 100 HP: each attack alone, all of it landing, leaves them alive
			bySet["ssd_rex"] = new List<SurviveAttack>
			{
				new SurviveAttack { Name = "laser sweep", Kind = AttackKind.Beam, Role = MotionRoles.Attack, Frames = 240, HitFrames = new[] { 50, 190 },
					Damage = 40, MinRange = 8, MaxRange = 40, Reach = 45, Radius = 0.5f, Arc = 50, Cooldown = 12, Weight = 2,
					Muzzles = new[] { RexLaser }, Source = "Rex_layers #1 0xfc50d1bfd4748628 (CNP_LAS)" },
				new SurviveAttack { Name = "vulcans", Kind = AttackKind.Burst, Windup = 0.8f, Rounds = 20, Interval = 0.08f, Spread = 3f,
					Damage = 3, MinRange = 6, MaxRange = 35, Arc = 60, Cooldown = 5, Weight = 2,
					Muzzles = RexGuns, Source = "no clip (CNP_bal_def_a/b)" },
				new SurviveAttack { Name = "leg missiles", Kind = AttackKind.Missile, Role = MotionRoles.Attack2, Frames = 240, HitFrames = new[] { 90 },
					Windup = 1.5f, Rounds = 6, Interval = 0.2f, Damage = 12, Radius = 3f, Speed = 20f, Homing = 45f, Loft = 30f,
					MinRange = 12, MaxRange = 50, Arc = 90, Cooldown = 14,
					Muzzles = RexLegCells, Source = "Rex_layers #3 0xfc51ed772d02c52e (CNP_mis_def_a-l)" },
				new SurviveAttack { Name = "missile salvo", Kind = AttackKind.Missile, Role = MotionRoles.Attack3, Frames = 250, HitFrames = new[] { 100 },
					Windup = 100 / 60f, Rounds = 8, Interval = 0.15f, Damage = 10, Radius = 4f, Speed = 18f, Homing = 90f, Loft = 70f,
					MinRange = 15, MaxRange = 60, Arc = 120, Cooldown = 18,
					Muzzles = RexSiloCells, Source = "Rex_layers #4 0xfc5294b7a93776dc (CNP_mis_def_p-w)" },
				new SurviveAttack { Name = "stomp", Kind = AttackKind.Shockwave, Windup = 1.2f,
					Damage = 30, MinRange = 0, MaxRange = 8, Reach = 8, Arc = 360, Cooldown = 7, Weight = 1.5f, Knockback = true,
					Source = "no clip" },
			};
			// Metal Gear RAY: also a summon on the player's side in Survive, so its attacks are ours too. Its roar (#2, 1060 f)
			// turns the head (posed offline, neck to head): about 10 deg left at f180, 49 deg by f240, held to f480, back to
			// 5 deg by f555, then 40 deg right f780-825, held to the end. The water cutter from under its head (CNP_CUT, where
			// the game hangs its WaterJet effect) burns through each of the three turns as the head swings it. Its legs carry
			// no launcher points (ray0_main0_def.fcnp has only toe and heel points, CNP_CUT and CNP_EYELAMP), so the four
			// missiles of MGS2's RAY leave from tubes we place on the outer face of each thigh plate, two a leg, taking turns
			// left and right, with no clip (no clip of the archive fires anything); the landing shockwave (the game's
			// LandingShockWave effect part) has no clip either. Against the player's 100 HP each attack alone, all of it
			// landing, leaves them alive
			bySet["ssd_ray"] = new List<SurviveAttack>
			{
				new SurviveAttack { Name = "water cutter", Kind = AttackKind.Beam, Role = MotionRoles.Attack, Frames = 1060,
					HitFrames = new[] { 180, 300, 495, 560, 775, 860 },
					Damage = 20, MinRange = 10, MaxRange = 50, Reach = 60, Radius = 0.5f, Arc = 60, Cooldown = 22, Weight = 2,
					Muzzles = new[] { RayCutter }, Source = "Ray_layers #2 0xfc51207433d64f37 (CNP_CUT)" },
				new SurviveAttack { Name = "leg missiles", Kind = AttackKind.Missile, Windup = 1.2f, Rounds = 4, Interval = 0.3f,
					Damage = 12, Radius = 3.5f, Speed = 22f, Homing = 60f, Loft = 45f,
					MinRange = 12, MaxRange = 60, Arc = 120, Cooldown = 12, Weight = 2,
					Muzzles = RayLegTubes, Source = "no clip (tubes of ours on SKL_053_l_knee / SKL_074_r_knee)" },
				new SurviveAttack { Name = "landing shockwave", Kind = AttackKind.Shockwave, Windup = 1.2f,
					Damage = 30, MinRange = 0, MaxRange = 10, Reach = 10, Arc = 360, Cooldown = 8, Weight = 1.5f, Knockback = true,
					Source = "no clip (LandingShockWave effect part)" },
			};
			// Shagohod: a summon on the player's side in Survive too, so its attacks are ours. It drives (MachineProfiles,
			// SurviveMover) and attacks on the move: its two machine guns (CNP_MZF_L/R at the muzzles of SKL_101_GUN_L and
			// SKL_111_GUN_R, beside its front, fixed to fire ahead) rake whoever is in front; a charge on its jets
			// (CNP_JET_L/R at the back of the engine pods, pointing back) runs down whoever is ahead at 30 m/s; and, standing,
			// it raises its launcher (#0, 239 f: from down to the idle's raised pose, up by f150) as a taunt. Against the
			// player's 100 HP each attack alone, all of it landing, leaves them alive
			bySet["ssd_shagohod"] = new List<SurviveAttack>
			{
				new SurviveAttack { Name = "machine guns", Kind = AttackKind.Burst, Windup = 0.6f, Rounds = 24, Interval = 0.07f, Spread = 2.5f,
					Damage = 3, MinRange = 4, MaxRange = 45, Arc = 40, Cooldown = 5, Weight = 2,
					Muzzles = ShagohodGuns, Source = "no clip (CNP_MZF_L/R)" },
				new SurviveAttack { Name = "jet ram", Kind = AttackKind.Ram, Windup = 1.2f, Duration = 3f, Speed = 30f, Reach = 1.5f,
					Damage = 45, MinRange = 15, MaxRange = 70, Arc = 30, Cooldown = 15, Weight = 1.5f, Knockback = true,
					Muzzles = ShagohodJets, Source = "the drive loop, faster (CNP_JET_L/R)" },
				new SurviveAttack { Name = "launcher raise", Kind = AttackKind.Taunt, Role = MotionRoles.Attack, Frames = 239, HitFrames = new[] { 150 },
					MinRange = 15, MaxRange = 80, Arc = 120, Cooldown = 25, Weight = 0.5f,
					Source = "Shagohod_layers #0 0xfc500b919a634463" },
			};
		}

		static MuzzlePoint Shagohod( string name, string point, string bone, float x, float y, float z, float forward ) => new MuzzlePoint
		{
			Name = name, Bone = bone, Offset = new System.Numerics.Vector3( x, y, z ), Chain = new[] { "shh0_main0_def#" + point },
			Forward = new System.Numerics.Vector3( 0f, 0f, forward ),
		};

		static readonly MuzzlePoint[] ShagohodGuns =
		{
			Shagohod( "left gun", "CNP_MZF_L", "SKL_101_GUN_L", 0.006f, 0f, 2.043f, 1f ),
			Shagohod( "right gun", "CNP_MZF_R", "SKL_111_GUN_R", 0f, 0f, 2.043f, 1f ),
		};

		/// <summary>Shagohod's jets: the back of each engine pod, pointing back (where the game hangs its Jet effects).</summary>
		static readonly MuzzlePoint[] ShagohodJets =
		{
			Shagohod( "left jet", "CNP_JET_L", "SKL_070_ENG_L", 0f, 0.003f, -2.69f, -1f ),
			Shagohod( "right jet", "CNP_JET_R", "SKL_080_ENG_R", 0f, 0.003f, -2.69f, -1f ),
		};

		static readonly MuzzlePoint RayCutter = new MuzzlePoint
		{
			Name = "water cutter", Bone = "SKL_020_head", Offset = new System.Numerics.Vector3( 0f, 0.163f, 2.407f ), Chain = new[] { "ray0_main0_def#CNP_CUT" },
			HeadingFromSide = true,
		};

		/// <summary>
		/// One of RAY's leg tubes (ours): on the outer face of the thigh plate the knee bone carries, 1.26 m out from the bone
		/// (where the plate's face is in the bind pose). Its way is set so that in the idle stance, where the plate lies
		/// nearly flat, it points up (55 deg), forward and out: the two legs stand differently, so each has its own.
		/// </summary>
		static MuzzlePoint LegTube( string name, bool left, float forward ) => new MuzzlePoint
		{
			Name = name, Bone = left ? "SKL_053_l_knee" : "SKL_074_r_knee", Chain = new[] { "ray0_main0_def" },
			Offset = new System.Numerics.Vector3( left ? LegTubeOut : -LegTubeOut, LegTubeDown, forward ),
			Forward = left ? new System.Numerics.Vector3( 0.174f, 0.632f, -0.755f ) : new System.Numerics.Vector3( -0.355f, 0.664f, -0.658f ),
		};

		const float LegTubeOut = 1.258f, LegTubeDown = -0.098f, LegTubeFront = 2.283f, LegTubeBack = 1.394f;

		static readonly MuzzlePoint[] RayLegTubes =
		{
			LegTube( "left tube A", true, LegTubeFront ), LegTube( "right tube A", false, LegTubeFront ),
			LegTube( "left tube B", true, LegTubeBack ), LegTube( "right tube B", false, LegTubeBack ),
		};

		static MuzzlePoint Rex( string name, string point, string bone, float x, float y, float z, float upward = 0f, float forward = 1f ) => new MuzzlePoint
		{
			Name = name, Bone = bone, Offset = new System.Numerics.Vector3( x, y, z ), Chain = new[] { "rex0_main0_def#" + point },
			Forward = new System.Numerics.Vector3( 0f, upward, forward ),
		};

		static readonly MuzzlePoint RexLaser = Rex( "laser", "CNP_LAS", "SKL_081_MACHIINEGUN", 0f, -0.718f, 1.909f );

		static readonly MuzzlePoint[] RexGuns =
		{
			Rex( "vulcan A", "CNP_bal_def_a", "SKL_005_HEAD", -2.359f, -0.19f, 0.523f, -0.159f, 0.987f ),
			Rex( "vulcan B", "CNP_bal_def_b", "SKL_005_HEAD", 2.359f, -0.14f, 0.359f, -0.178f, 0.984f ),
		};

		static MuzzlePoint LegCell( string cell, bool left, float x, float y, float z ) =>
			Rex( "cell " + cell, "CNP_mis_def_" + cell, left ? "SKL_031_LLEG" : "SKL_041_RLEG", x, y, z, left ? 0.651f : 0.637f, left ? 0.759f : 0.771f );

		static readonly MuzzlePoint[] RexLegCells =
		{
			LegCell( "a", false, 0.197f, -0.153f, 4.848f ), LegCell( "g", true, -0.543f, -0.442f, 4.93f ),
			LegCell( "b", false, 0.462f, -0.304f, 4.971f ), LegCell( "h", true, -0.343f, -0.538f, 5.012f ),
			LegCell( "c", false, 0.728f, -0.153f, 4.848f ), LegCell( "i", true, -0.143f, -0.442f, 4.93f ),
			LegCell( "d", false, 0.197f, -0.96f, 5.525f ), LegCell( "j", true, 0.139f, -0.731f, 5.179f ),
			LegCell( "e", false, 0.462f, -1.11f, 5.648f ), LegCell( "k", true, 0.341f, -0.83f, 5.264f ),
			LegCell( "f", false, 0.728f, -0.96f, 5.525f ), LegCell( "l", true, 0.539f, -0.731f, 5.179f ),
		};

		static MuzzlePoint Silo( string cell, float x, float z ) => Rex( "cell " + cell, "CNP_mis_def_" + cell, "SKL_010_NUCLEARUNIT", x, 1.628f, z, 1f, 0f );

		static readonly MuzzlePoint[] RexSiloCells =
		{
			Silo( "p", 1.411f, -0.784f ), Silo( "t", -1.404f, -0.784f ), Silo( "q", 1.411f, -1.335f ), Silo( "u", -1.404f, -1.335f ),
			Silo( "r", 1.411f, -1.893f ), Silo( "v", -1.404f, -1.893f ), Silo( "s", 1.411f, -2.45f ), Silo( "w", -1.404f, -2.45f ),
		};
	}
}
