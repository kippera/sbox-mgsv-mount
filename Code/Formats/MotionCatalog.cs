// The .mtar header and clip table layout follow kapuragu/FoxEngineTemplates (MIT): mtar.bt, gani.bt,
// common/anim_common.bt (TrackHeader, TRACK_UNIT_FLAGS) and common/FoxData_common.bt (FoxDataHeader, FoxDataNode).

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The clip list of one .mtar (motion archive), without the motion itself: which clips it holds (by the hashed path of
	/// each clip's .gani), how many frames each has and whether its tracks are flagged to loop. Enough to find a clip by
	/// name; decoding the curves is the animation decoder's job.
	/// <para>
	/// Two layouts exist. TPP's people and four-legged animals set the "mini" flag (0x1000): a 32-byte entry per clip, the
	/// clip's track block starting with its frame count and one flag byte per rig unit. The rest (every GZ archive, TPP's
	/// birds, facial and prop archives) hold a whole FoxData .gani per clip in a 16-byte entry; its first track node's
	/// header has the frame count.
	/// </para>
	/// </summary>
	public sealed class MtarClipList
	{
		/// <summary>Header flag: clips use the compact layout with a shared track layout ("mini").</summary>
		public const int FlagMini = 0x1000;

		/// <summary>Header flag: the archive lists the skeletons it drives.</summary>
		public const int FlagSkeletonList = 0x4000;

		/// <summary>Track unit flag: the unit loops.</summary>
		public const int UnitLoops = 0x1;

		public uint Version;
		public int UnitCount, SegmentCount, Flags;

		/// <summary>
		/// The "frame rate" byte of the track header (shared layout for mini archives, else the first clip). It reads 5 in
		/// every TPP and GZ archive, so it is probably not frames per second; kept for the decoder to explain.
		/// </summary>
		public int FrameRate;

		/// <summary>Segments (curves) in the shared layout of a mini archive; 0 for the FoxData layout.</summary>
		public int LayoutSegments;

		public bool Mini => ( Flags & FlagMini ) != 0;

		public readonly List<MtarClipInfo> Clips = new List<MtarClipInfo>();

		/// <summary>Version of Ground Zeroes' archives (The Phantom Pain's are 201403250).</summary>
		public const uint GroundZeroesVersion = 201304220;

		/// <summary>
		/// True for Ground Zeroes' archives: their clip keys are the older 48-bit name hash
		/// (<see cref="Hashing.HashFileNameLegacy"/> of the .gani path, "/Assets/" kept) under a 16-bit type, where The
		/// Phantom Pain's are <see cref="Hashing.HashFileName"/> (50 bits) under the .gani extension id.
		/// </summary>
		public bool LegacyNames => Version <= GroundZeroesVersion;

		readonly Dictionary<ulong, int> byPath = new Dictionary<ulong, int>();

		ulong Key( ulong hash ) => hash & ( LegacyNames ? 0xFFFFFFFFFFFFUL : Hashing.PathMask );

		/// <summary>The clip whose stored key matches <paramref name="pathHash"/> (only the name bits are compared), or null.</summary>
		public MtarClipInfo Find( ulong pathHash ) => byPath.TryGetValue( Key( pathHash ), out int i ) ? Clips[i] : null;

		/// <summary>
		/// The clip for a .gani path such as "/Assets/tpp/motion/SI_game/fani/bodies/enet/enetasr/enetasr_s_pat_idl_a", or
		/// for an unnamed clip's stored hash written "0x&lt;16 hex digits&gt;" (<see cref="MotionClipRef.IsHash"/>); null when absent.
		/// </summary>
		public MtarClipInfo Find( string ganiPath ) => Find( MotionClipRef.IsHash( ganiPath ) ? MotionClipRef.ParseHash( ganiPath ) : HashClip( ganiPath ) );

		/// <summary>The key this archive stores for a .gani path (TPP or GZ hashing, by <see cref="Version"/>).</summary>
		public ulong HashClip( string ganiPath ) => LegacyNames ? Hashing.HashFileNameLegacy( ganiPath ) : Hashing.HashFileName( ganiPath );

		/// <summary>Reads the header and clip table. Throws <see cref="InvalidDataException"/> on a damaged file.</summary>
		public static MtarClipList Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < 32 ) throw new InvalidDataException( "mtar: too short" );
			var list = new MtarClipList
			{
				Version = U32( data, 0 ),
				UnitCount = U16( data, 8 ),
				SegmentCount = U16( data, 10 ),
				Flags = U16( data, 18 ),
			};
			int count = (int)U32( data, 4 );
			uint commonInfo = U32( data, 20 );
			int entrySize = list.Mini ? 32 : 16;
			if ( count < 0 || 32L + (long)count * entrySize > data.Length ) throw new InvalidDataException( $"mtar: {count} clips don't fit" );

			// The mini layout's shared track layout (first common-info node): its segment count and rate byte
			if ( list.Mini && commonInfo != 0 && commonInfo + 16 + 17 <= data.Length && U32( data, (int)commonInfo ) == LayoutNodeName )
			{
				list.LayoutSegments = (int)U32( data, (int)commonInfo + 16 + 4 );
				list.FrameRate = data[(int)commonInfo + 16 + 16];
			}

			for ( int i = 0; i < count; i++ )
			{
				int at = 32 + i * entrySize;
				// Both entry kinds start with the path hash, the clip's offset and its size in 16-byte units
				var clip = new MtarClipInfo { Index = i, PathHash = U64( data, at ), DataOffset = (int)U32( data, at + 8 ), DataSize = U16( data, at + 12 ) << 4 };
				if ( list.Mini ) ReadMiniClip( data, clip, list.UnitCount, list.LayoutSegments );
				else
				{
					ReadGaniClip( data, clip );
					if ( list.FrameRate == 0 ) list.FrameRate = clip.FrameRate;
				}
				list.Clips.Add( clip );
				list.byPath[list.Key( clip.PathHash )] = i;
			}
			return list;
		}

		// StrCode32 of the node names the templates resolve
		const uint LayoutNodeName = 1337830127;
		const uint MotionNode = 143688520, SkelNode = 1889896775, UnitNode = 3337172921, MoveNode = 3150281601;

		/// <summary>
		/// Mini clip block: u32 frame count, u8 pad, u8 parameter count, u16 pad, 8 bytes per parameter, one flag byte per
		/// unit, then (4-byte aligned) one u32 per layout segment: bit size in the low 8 bits, data offset in the high 24
		/// (0 when the clip doesn't animate that segment).
		/// </summary>
		static void ReadMiniClip( ReadOnlySpan<byte> data, MtarClipInfo clip, int unitCount, int segments )
		{
			int at = clip.DataOffset;
			if ( at <= 0 || at + 8 > data.Length ) return;
			clip.FrameCount = (int)U32( data, at );
			int parameters = data[at + 5];
			int flags = at + 8 + parameters * 8;
			if ( flags + unitCount > data.Length ) return;
			for ( int u = 0; u < unitCount; u++ )
				if ( ( data[flags + u] & UnitLoops ) != 0 ) clip.LoopingUnits++;
			clip.Units = unitCount;

			int headers = ( flags + unitCount + 3 ) & ~3;
			if ( segments <= 0 || headers + segments * 4 > data.Length ) return;
			clip.Segments = segments;
			for ( int g = 0; g < segments; g++ )
				if ( ( U32( data, headers + g * 4 ) >> 8 ) != 0 ) clip.AnimatedSegments++;
		}

		/// <summary>A whole FoxData .gani: walks its nodes to the first track node (MOTION, SKEL, UNIT, MOVE) and reads that header.</summary>
		static void ReadGaniClip( ReadOnlySpan<byte> data, MtarClipInfo clip )
		{
			int start = clip.DataOffset;
			if ( start <= 0 || start + 32 > data.Length ) return;
			int nodes = start + (int)U32( data, start + 4 );
			var pending = new Stack<int>();
			pending.Push( nodes );
			int visited = 0;
			while ( pending.Count > 0 && visited++ < 4096 )
			{
				int node = pending.Pop();
				if ( node <= 0 || node + 40 > data.Length ) continue;
				uint name = U32( data, node );
				int dataOffset = I32( data, node + 12 );
				int child = I32( data, node + 24 ), next = I32( data, node + 32 );
				if ( next != 0 ) pending.Push( node + next );
				if ( child != 0 ) pending.Push( node + child );
				if ( dataOffset == 0 || ( name != MotionNode && name != SkelNode && name != UnitNode && name != MoveNode ) ) continue;

				int header = node + dataOffset;
				if ( header + 20 > data.Length ) continue;
				int units = I32( data, header );
				clip.FrameCount = (int)U32( data, header + 12 );
				clip.FrameRate = data[header + 16];
				clip.Units = Math.Max( 0, units );
				for ( int u = 0; u < units && header + 20 + u * 4 + 4 <= data.Length; u++ )
				{
					int unit = header + (int)U32( data, header + 20 + u * 4 );
					if ( unit + 6 <= data.Length && ( data[unit + 5] & UnitLoops ) != 0 ) clip.LoopingUnits++;
				}
				return;
			}
		}

		static uint U32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( at, 4 ) );
		static int I32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.Slice( at, 4 ) );
		static int U16( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at, 2 ) );
		static ulong U64( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt64LittleEndian( data.Slice( at, 8 ) );
	}

	/// <summary>One clip of an .mtar, as listed in its table.</summary>
	public sealed class MtarClipInfo
	{
		/// <summary>Position in the archive's table (the decoder's clip index).</summary>
		public int Index;

		/// <summary>The clip's .gani path hash as stored (extension id in the top bits, <see cref="Hashing.HashFileName"/> in the low 50).</summary>
		public ulong PathHash;

		/// <summary>Where the clip's track data starts in the archive, and its stored size.</summary>
		public int DataOffset, DataSize;

		public int FrameCount;

		/// <summary>Frame rate stored with the clip (FoxData layout only; 0 otherwise).</summary>
		public int FrameRate;

		/// <summary>Rig units, and how many of them carry the loop flag.</summary>
		public int Units, LoopingUnits;

		/// <summary>Mini layout only: layout segments, and how many of them this clip stores data for (fewer means a partial or additive clip).</summary>
		public int Segments, AnimatedSegments;

		/// <summary>True when the clip's tracks are flagged to loop (any unit).</summary>
		public bool Loops => LoopingUnits > 0;

		public override string ToString() => $"#{Index} 0x{PathHash:x16} {FrameCount} frames{( Loops ? ", loops" : "" )}{( Segments > 0 ? $", {AnimatedSegments}/{Segments} segments" : "" )}";
	}

	/// <summary>What a catalogued clip is for. The baker names the model's animations after these.</summary>
	public static class MotionRoles
	{
		public const string Idle = "idle", Walk = "walk", Run = "run", CrouchIdle = "crouch_idle", AimIdle = "aim_idle", Fly = "fly";

		/// <summary>
		/// Soldier behaviour (stage 3b): the start at something seen or heard (a one-shot), the weapon-raised walk used
		/// to go and check, and the standing look-around loop at the spot.
		/// </summary>
		public const string Notice = "notice", CautionWalk = "caution_walk", Check = "check";

		/// <summary>The look-around's other side: <see cref="Check"/> while turning left, this while turning right.</summary>
		public const string CheckAlt = "check_alt";

		/// <summary>Squads (stage 3c): crouched behind low cover (a loop), and the one-shots squad soldiers play.</summary>
		public const string CoverIdle = "cover_idle", Reload = "reload", Radio = "radio", GrenadeHigh = "grenade_high", GrenadeLow = "grenade_low";

		/// <summary>
		/// The game's hand signals (squads, silent phases): point / send forward, left, right; beckon ("come here");
		/// raised fist (hold) and lowering it; the caution "come with me".
		/// </summary>
		public const string SignalGoF = "signal_go_f", SignalGoL = "signal_go_l", SignalGoR = "signal_go_r", SignalComeF = "signal_come_f",
			SignalStop = "signal_stop", SignalStopEnd = "signal_stop_end", SignalWithMe = "signal_with_me";

		/// <summary>
		/// Soldier animation polish (stage 3c): the standing aim sheet (eight held frames, the rifle pointed up, level and
		/// down across left, centre and right; the graph places each by where its hands point), and the rifle-up walk in
		/// the seven other directions while facing forward (strafe left and right, back-pedal, the four diagonals).
		/// </summary>
		public const string ReloadSniper = "reload_sniper", AimSheet = "aim_sheet", CautionWalkB = "caution_walk_b", CautionWalkL = "caution_walk_l", CautionWalkR = "caution_walk_r",
			CautionWalkFL = "caution_walk_fl", CautionWalkFR = "caution_walk_fr", CautionWalkBL = "caution_walk_bl", CautionWalkBR = "caution_walk_br";

		// The aim sheet is a pose sheet (one held pose per frame), not a loop: the catalogue marks it not looping

		/// <summary>The crouched walk with the rifle ready (TPP's only crouched walk loop: forward, no strafes).</summary>
		public const string CrouchWalk = "crouch_walk";

		/// <summary>
		/// Idle routines a relaxed soldier plays now and then at his post (TPP's enetasr_s_pat_idl_act_*; Ground Zeroes
		/// has none): smoking and shading his eyes to look into the distance (each a start, a loop and an end), and
		/// one-shots: a big stretch, rubbing his neck, wiping his brow, a yawn, checking his rifle, a glance at his watch,
		/// and getting his breath back bent over (then wiping his brow). Named from posing them (POSE=1).
		/// </summary>
		public const string RoutineSmokeStart = "routine_smoke_start", RoutineSmoke = "routine_smoke", RoutineSmokeEnd = "routine_smoke_end",
			RoutineShadeStart = "routine_shade_start", RoutineShade = "routine_shade", RoutineShadeEnd = "routine_shade_end",
			RoutineStretch = "routine_stretch", RoutineNeck = "routine_neck", RoutineBrow = "routine_brow", RoutineYawn = "routine_yawn",
			RoutineWeapon = "routine_weapon", RoutineWatch = "routine_watch", RoutineWinded = "routine_winded", RoutineWindedEnd = "routine_winded_end";

		/// <summary>At ease with somebody: what his body does as he talks, a wave as he walks up, and the salute (up, held, down).</summary>
		public const string TalkLean = "talk_lean", TalkAnswer = "talk_answer", TalkShort = "talk_short", TalkWipe = "talk_wipe", TalkHand = "talk_hand",
			TalkPoint = "talk_point", TalkGlance = "talk_glance", Wave = "wave", SaluteStart = "salute_start", Salute = "salute", SaluteEnd = "salute_end";

		/// <summary>
		/// Hit reactions (stage 3d), one-shots: flinches standing (body hit from the front or the back, turning left or
		/// right; either arm; either leg; a small one for a round that glances off), and crouched (front, back, arms, leg);
		/// knocked down (thrown backward by a hit from the front, forward by one from behind); lying there (each fall's
		/// own get-up's first frame, held: the fall ends exactly on it) and the slow, groggy get-up from it. TPP and GZ
		/// name them alike (enetasr_ / enemasr_s_dm_rd_..., s_blow_rdyidl_f_bd_f to s_swn_get_up_a, s_blow_rdyidl_b_bd_b to
		/// s_swn_get_up_b); picked and paired by posing them (POSE=1). The quicker s_dwn_*_rise get-ups start from other
		/// poses, so they are not used.
		/// </summary>
		public const string HitFrontL = "hit_front_l", HitFrontR = "hit_front_r", HitBackL = "hit_back_l", HitBackR = "hit_back_r",
			HitArmL = "hit_arm_l", HitArmR = "hit_arm_r", HitLegL = "hit_leg_l", HitLegR = "hit_leg_r", HitSmall = "hit_small",
			CrouchHitFront = "crouch_hit_front", CrouchHitBack = "crouch_hit_back", CrouchHitArmL = "crouch_hit_arm_l", CrouchHitArmR = "crouch_hit_arm_r",
			CrouchHitLeg = "crouch_hit_leg", KnockdownFront = "knockdown_front", KnockdownBack = "knockdown_back",
			Down = "down", DownBack = "down_back", GetUp = "get_up", GetUpBack = "get_up_back";

		/// <summary>Every hit reaction (they chain into each other directly on the graph, and hold the soldier still).</summary>
		public static readonly string[] Reactions =
		{
			HitFrontL, HitFrontR, HitBackL, HitBackR, HitArmL, HitArmR, HitLegL, HitLegR, HitSmall,
			CrouchHitFront, CrouchHitBack, CrouchHitArmL, CrouchHitArmR, CrouchHitLeg, KnockdownFront, KnockdownBack, Down, DownBack, GetUp, GetUpBack,
			ShieldBash, ShieldStagger, ShieldRecover, ShieldHit, ShieldHitLegL, ShieldHitLegR,
		};

		/// <summary>
		/// A comrade down (one-shots): prodding him with a foot (<see cref="NudgeContact"/>), him being prodded and then getting
		/// up with a look about, from the two ways he lies (<see cref="Down"/>, <see cref="DownBack"/>); and getting one who was
		/// held up going again, standing or lying. Ground Zeroes' sleeper stirs as his comrade starts, with no clip of the prod itself.
		/// </summary>
		public const string WakeNudge = "wake_nudge", Nudged = "nudged", NudgedBack = "nudged_back", WokenUp = "woken_up", WokenUpBack = "woken_up_back",
			HelpUp = "help_up", HelpUpLying = "help_up_lying";

		/// <summary>Seconds into <see cref="WakeNudge"/> at which the foot lands (TPP, frame 123; measured by posing it).</summary>
		public const float NudgeContact = 2.05f;

		/// <summary>
		/// Held up: his gun laid down and his hands raised (TPP in two parts), that kept up; the hands slowly lowered when nobody
		/// watches, and quickly raised again; down on his face with his hands behind his head, and that kept up; and back to
		/// ready from either, at leisure or in a hurry. Then the knife he may go for (TPP).
		/// </summary>
		public const string HoldUp = "hold_up", HoldUpRise = "hold_up_rise", HandsUp = "hands_up", HandsLower = "hands_lower", HandsRaise = "hands_raise",
			LieDown = "lie_down", LieHeld = "lie_held", LieUp = "lie_up", LieUpFast = "lie_up_fast", HandsDown = "hands_down", HandsDownFast = "hands_down_fast",
			Knife = "knife";

		/// <summary>
		/// A rocket soldier (TPP): the gun put away for the launcher, the aim sheet with it on his shoulder (laid out as
		/// <see cref="AimSheet"/>), a new rocket fitted on one knee, and the launcher put back for the gun.
		/// </summary>
		public const string RocketReady = "rocket_ready", RocketSheet = "rocket_sheet", RocketReload = "rocket_reload", RocketStow = "rocket_stow";

		/// <summary>
		/// A soldier with a riot shield (TPP): taken off his back and put back, the aim sheet behind it with his gun in the
		/// other hand, the blow with it, knocked out of his guard and back into it, and hit in the body or a leg past it.
		/// </summary>
		public const string ShieldOut = "shield_out", ShieldAway = "shield_away", ShieldSheet = "shield_sheet", ShieldBash = "shield_bash",
			ShieldStagger = "shield_stagger", ShieldRecover = "shield_recover",
			ShieldHit = "shield_hit", ShieldHitLegL = "shield_hit_leg_l", ShieldHitLegR = "shield_hit_leg_r";

		/// <summary>Seconds into <see cref="RocketReady"/> and <see cref="RocketStow"/> at which the two change places, into the shield's at which his hand is at his back, and into the bash at which it lands (by posing them).</summary>
		public const float RocketReadySwap = 0.55f, RocketStowSwap = 0.75f, ShieldSwap = 0.5f, BashContact = 0.48f;

		/// <summary>Pose sheets: each frame a held pose for the graph to blend between, never played.</summary>
		public static bool IsSheet( string role ) => role is AimSheet or RocketSheet or ShieldSheet;

		/// <summary>The parts of being woken or held up: they follow each other and the hit reactions directly.</summary>
		public static readonly string[] Captive =
		{
			Nudged, NudgedBack, WokenUp, WokenUpBack, HoldUp, HoldUpRise, HandsUp, HandsLower, HandsRaise, LieDown, LieHeld, LieUp, LieUpFast, HandsDown, HandsDownFast, Knife,
		};

		/// <summary>
		/// Sitting in a vehicle (stage 6), loops: at a 4WD's wheel, beside its driver, on its sideways rear seats (left and
		/// right), at a truck's wheel and beside it, piloting a Walker Gear, at an anti-aircraft gun, and in the Blackfoot's
		/// open cabin (Snake's own cabin loop: the game has no soldier's). Baked from the mount's seats
		/// (<see cref="MotionClipRef.SeatAt"/>). The game has none for tanks, APCs and the Krokodil: nobody is seen in those.
		/// <see cref="SitHorse"/> names D-Horse's saddle, which only the player's graph has a loop for.
		/// </summary>
		public const string SitDrive = "sit_drive", SitRide = "sit_ride", SitTruck = "sit_truck", SitWalker = "sit_walker", SitGun = "sit_gun",
			SitRearLeft = "sit_rear_l", SitRearRight = "sit_rear_r", SitTruckRide = "sit_truck_ride", SitHeli = "sit_heli", SitHorse = "sit_horse";

		/// <summary>Every seated loop a soldier has.</summary>
		public static readonly string[] Seated = { SitDrive, SitRide, SitTruck, SitWalker, SitGun, SitRearLeft, SitRearRight, SitTruckRide, SitHeli, ManGun, ManMortar, ManMortarFire };

		/// <summary>
		/// Standing at a mounted machine gun (level, and as far up and down as its sheet goes: <see cref="ManGunTilt"/>), and
		/// beside a mortar, ready and dropping a shell in. They are "seated" too: the gun's seat carries them round with it.
		/// </summary>
		public const string ManGun = "man_gun", ManGunUp = "man_gun_up", ManGunDown = "man_gun_down", ManMortar = "man_mortar", ManMortarFire = "man_mortar_fire";

		/// <summary>How far up and down the gun points in <see cref="ManGunUp"/> and <see cref="ManGunDown"/> (degrees; measured: the hands 5.5 in lower and higher, 12 in behind its pivot).</summary>
		public const float ManGunTilt = 27f;

		/// <summary>The frame of <see cref="ManMortarFire"/> (60 a second) whose hands are at the muzzle, and its length.</summary>
		public const int MortarDrop = 158, MortarFrames = 350;

		/// <summary>Loops played on the one-shot layer for as long as the soldier says (the middle of a routine, lying out cold).</summary>
		public static readonly string[] ActionLoops = { RoutineSmoke, RoutineShade, Salute, Down, DownBack, HandsUp, LieHeld, CqcMoves.Hold, CqcMoves.Drag, CqcMoves.Choke, CqcMoves.Knife };

		/// <summary>True for a role that moves straight on to the next one on the graph (a routine's parts, the hit reactions).</summary>
		public static bool IsChained( string role ) => Array.IndexOf( Routines, role ) >= 0 || Array.IndexOf( Reactions, role ) >= 0;

		/// <summary>True when <paramref name="from"/> moves straight on to <paramref name="to"/> on the graph.</summary>
		public static bool Chains( string from, string to )
		{
			if ( from == to ) return false;
			if ( IsChained( from ) && IsChained( to ) ) return true;
			if ( CqcMoves.Is( from ) ) return CqcMoves.Is( to ) || to is Down or DownBack;
			bool held = Array.IndexOf( Captive, from ) >= 0;
			if ( Array.IndexOf( Captive, to ) >= 0 ) return held || from is Down or DownBack;
			return held && Array.IndexOf( Reactions, to ) >= 0;
		}

		/// <summary>True for a part another always follows (a routine's start and loop, going down): held till that one starts.</summary>
		public static bool Continues( string role ) => role is RoutineSmokeStart or RoutineSmoke or RoutineShadeStart or RoutineShade or RoutineWinded or SaluteStart or Salute
			or KnockdownFront or KnockdownBack or Down or DownBack or ShieldStagger
			or Nudged or NudgedBack or HoldUp or HoldUpRise or HandsUp or HandsLower or HandsRaise or LieDown or LieHeld
			|| role != CqcMoves.LetGo && CqcMoves.Is( role );

		/// <summary>True for a one-shot his arms do: on the move it plays from the waist up, over his walking legs (a soldier's graph).</summary>
		public static bool OverLegs( string role ) => role is Notice or Reload or ReloadSniper or ShieldOut or ShieldAway or Radio or GrenadeHigh or GrenadeLow
			or SignalGoF or SignalGoL or SignalGoR or SignalComeF or SignalStop or SignalStopEnd or SignalWithMe;

		/// <summary>True for a role played on the one-shot layer but looped (<see cref="ActionLoops"/>).</summary>
		public static bool IsActionLoop( string role ) => Array.IndexOf( ActionLoops, role ) >= 0;

		/// <summary>Every role of an idle routine (they chain into each other directly on the graph).</summary>
		public static readonly string[] Routines =
		{
			RoutineSmokeStart, RoutineSmoke, RoutineSmokeEnd, RoutineShadeStart, RoutineShade, RoutineShadeEnd,
			RoutineStretch, RoutineNeck, RoutineBrow, RoutineYawn, RoutineWeapon, RoutineWatch, RoutineWinded, RoutineWindedEnd,
			TalkLean, TalkAnswer, TalkShort, TalkWipe, TalkHand, TalkPoint, TalkGlance, Wave, SaluteStart, Salute, SaluteEnd,
		};

		/// <summary>The directional walks with the way each goes, facing forward: (forward, left), unit length.</summary>
		public static readonly (string Role, float Forward, float Left)[] CautionDirections =
		{
			(CautionWalk, 1, 0), (CautionWalkFL, 0.7071f, 0.7071f), (CautionWalkL, 0, 1), (CautionWalkBL, -0.7071f, 0.7071f),
			(CautionWalkB, -1, 0), (CautionWalkBR, -0.7071f, -0.7071f), (CautionWalkR, 0, -1), (CautionWalkFR, 0.7071f, -0.7071f),
		};

		/// <summary>
		/// Survive's attacks (stage 3c), one-shots: a close blow, a second one, one that closes the distance (its travel is
		/// the clip's root motion, which the baker leaves out: the mover covers it), a heavy blow that lands in a circle,
		/// the start of a grab, and the Siren camera's waking up when it spots someone. Only Survive's own sets use them.
		/// </summary>
		public const string Attack = "attack", Attack2 = "attack2", Lunge = "lunge", Slam = "slam", Grab = "grab", Alarm = "alarm";

		/// <summary>Survive: a third one-shot attack (REX's second rear-up).</summary>
		public const string Attack3 = "attack3";

		/// <summary>Survive: holding on to whoever a grab caught (a loop).</summary>
		public const string GrabHold = "grab_hold";

		/// <summary>
		/// Survive's Mimic, which waits buried with only its lure above the floor: the lure (a loop), bursting out (two
		/// one-shots: it flips out of its hole, then pulls the rest of itself out) and burrowing back (two: head first
		/// under until nothing shows, then the lure pushing up). Only the Mimic's set uses them.
		/// </summary>
		public const string Lure = "lure", Emerge = "emerge", EmergeEnd = "emerge_end", Bury = "bury", LureUp = "lure_up";

		/// <summary>
		/// Survive's Mimic grabbing from under the floor: from the lure pose a tendril shoots out along the floor from the
		/// hole (a one-shot that ends with it out; held while the grab holds).
		/// </summary>
		public const string GroundGrab = "ground_grab";

		/// <summary>
		/// Survive's wanderers coming out of a wormhole: tumbling through the air (a loop) and landing on their feet out of
		/// that loop's first pose (a one-shot, on the ground from <see cref="LandFrame"/>); the two pairs are each other's mirror.
		/// </summary>
		public const string Tumble = "tumble", TumbleLand = "tumble_land", Tumble2 = "tumble2", Tumble2Land = "tumble2_land";

		/// <summary>The frame of the landings (60 a second) their feet are on the ground at.</summary>
		public const int LandFrame = 20;

		/// <summary>
		/// Roles whose clips are baked where the game puts them, under the floor, rather than lifted onto it
		/// (<see cref="CharacterPose.LiftAboveFloor"/>): the Mimic's buried lure, the clips into and out of it, and its
		/// grab from under the floor. An attack with one of these roles is only made from under the floor.
		/// </summary>
		public static readonly string[] Underground = { Lure, Emerge, EmergeEnd, Bury, LureUp, GroundGrab };

		/// <summary>True for a role baked as stored, not lifted onto the floor (<see cref="Underground"/>).</summary>
		public static bool IsUnderground( string role ) => Array.IndexOf( Underground, role ) >= 0;

		/// <summary>The order clips are listed in: the idle first (the loop a spawned character plays), then the others.</summary>
		public static readonly string[] Order =
		{
			Idle, Walk, Run, CrouchIdle, AimIdle, Fly, Notice, CautionWalk, Check, CheckAlt,
			CoverIdle, Reload, Radio, GrenadeHigh, GrenadeLow, SignalGoF, SignalGoL, SignalGoR, SignalComeF, SignalStop, SignalStopEnd, SignalWithMe,
			AimSheet, CautionWalkB, CautionWalkL, CautionWalkR, CautionWalkFL, CautionWalkFR, CautionWalkBL, CautionWalkBR,
			CrouchWalk, RoutineSmokeStart, RoutineSmoke, RoutineSmokeEnd, RoutineShadeStart, RoutineShade, RoutineShadeEnd,
			RoutineStretch, RoutineNeck, RoutineBrow, RoutineYawn, RoutineWeapon, RoutineWatch, RoutineWinded, RoutineWindedEnd,
			TalkLean, TalkAnswer, TalkShort, TalkWipe, TalkHand, TalkPoint, TalkGlance, Wave, SaluteStart, Salute, SaluteEnd,
			HitFrontL, HitFrontR, HitBackL, HitBackR, HitArmL, HitArmR, HitLegL, HitLegR, HitSmall,
			CrouchHitFront, CrouchHitBack, CrouchHitArmL, CrouchHitArmR, CrouchHitLeg, KnockdownFront, KnockdownBack, Down, DownBack, GetUp, GetUpBack,
			ReloadSniper, WakeNudge, HelpUp, HelpUpLying, Nudged, NudgedBack, WokenUp, WokenUpBack,
			HoldUp, HoldUpRise, HandsUp, HandsLower, HandsRaise, LieDown, LieHeld, LieUp, LieUpFast, HandsDown, HandsDownFast, Knife,
			RocketSheet, RocketReady, RocketReload, RocketStow, ShieldSheet, ShieldOut, ShieldAway, ShieldBash, ShieldStagger, ShieldRecover, ShieldHit, ShieldHitLegL, ShieldHitLegR,
			Attack, Attack2, Lunge, Slam, Grab, GrabHold, Alarm, Lure, Emerge, EmergeEnd, Bury, LureUp, Attack3, GroundGrab,
			Tumble, TumbleLand, Tumble2, Tumble2Land,
			SitDrive, SitRide, SitTruck, SitWalker, SitGun, ManGun, ManGunUp, ManGunDown, ManMortar, ManMortarFire,
			CqcMoves.Grab, CqcMoves.Hold, CqcMoves.Drag, CqcMoves.ChokeStart, CqcMoves.Choke, CqcMoves.ChokeStop, CqcMoves.ChokeOut,
			CqcMoves.KnifeStart, CqcMoves.Knife, CqcMoves.KnifeStop, CqcMoves.KnifeKill, CqcMoves.LetGo, CqcMoves.SlamFront, CqcMoves.SlamBack,
			CqcMoves.ThrowFront, CqcMoves.ThrowBack, CqcMoves.ThrowLeft, CqcMoves.ThrowRight,
		};

		/// <summary>Every role played once rather than looped.</summary>
		public static readonly string[] OneShots =
		{
			Notice, Reload, Radio, GrenadeHigh, GrenadeLow, SignalGoF, SignalGoL, SignalGoR, SignalComeF, SignalStop, SignalStopEnd, SignalWithMe,
			RoutineSmokeStart, RoutineSmokeEnd, RoutineShadeStart, RoutineShadeEnd, RoutineStretch, RoutineNeck, RoutineBrow, RoutineYawn,
			RoutineWeapon, RoutineWatch, RoutineWinded, RoutineWindedEnd,
			TalkLean, TalkAnswer, TalkShort, TalkWipe, TalkHand, TalkPoint, TalkGlance, Wave, SaluteStart, SaluteEnd,
			HitFrontL, HitFrontR, HitBackL, HitBackR, HitArmL, HitArmR, HitLegL, HitLegR, HitSmall,
			CrouchHitFront, CrouchHitBack, CrouchHitArmL, CrouchHitArmR, CrouchHitLeg, KnockdownFront, KnockdownBack, GetUp, GetUpBack,
			ReloadSniper, WakeNudge, HelpUp, HelpUpLying, Nudged, NudgedBack, WokenUp, WokenUpBack,
			HoldUp, HoldUpRise, HandsLower, HandsRaise, LieDown, LieUp, LieUpFast, HandsDown, HandsDownFast, Knife,
			RocketReady, RocketReload, RocketStow, ShieldOut, ShieldAway, ShieldBash, ShieldStagger, ShieldRecover, ShieldHit, ShieldHitLegL, ShieldHitLegR,
			Attack, Attack2, Lunge, Slam, Grab, Alarm, Emerge, EmergeEnd, Bury, LureUp, Attack3, GroundGrab, TumbleLand, Tumble2Land,
			CqcMoves.Grab, CqcMoves.ChokeStart, CqcMoves.ChokeStop, CqcMoves.ChokeOut, CqcMoves.KnifeStart, CqcMoves.KnifeStop, CqcMoves.KnifeKill,
			CqcMoves.LetGo, CqcMoves.SlamFront, CqcMoves.SlamBack, CqcMoves.ThrowFront, CqcMoves.ThrowBack, CqcMoves.ThrowLeft, CqcMoves.ThrowRight,
		};

		/// <summary>Roles played once rather than looped.</summary>
		public static bool IsOneShot( string role ) => Array.IndexOf( OneShots, role ) >= 0;
	}

	/// <summary>
	/// The Walker Gear's loops (stage 6), on its own rig (tpp_walkergear.frig, walkergear2_layers.mtar, clips wkrg_*): it
	/// stands, steps with its weapon ready in four directions (rdywlk_*), jogs in four (rdyrun_*), and rolls on its feet'
	/// wheels (rol_mov_*: a cruise and a flat-out sprint, rol_idl_lp held). Each is baked in place; the walker moves itself.
	/// </summary>
	/// <summary>D-Horse's ridden clips (set "tpp_dhorse"), by gait.</summary>
	public static class HorseRoles
	{
		public const string Idle = MotionRoles.Idle, Walk = "walk", WalkBack = "walk_back", Trot = "trot", TrotLeft = "trot_l", TrotRight = "trot_r",
			Canter = "canter", CanterLeft = "canter_l", CanterRight = "canter_r", Gallop = "gallop", GallopLeft = "gallop_l", GallopRight = "gallop_r",
			TurnLeft = "turn_l", TurnRight = "turn_r", Rear = "rear", Dung = "dung", Jump = "jump", Fall = "fall", Down = "down", Idle2 = "idle_2", Idle3 = "idle_3";

		/// <summary>The ones played once (then the gait again); the rest loop.</summary>
		public static readonly string[] Once = { Rear, Dung, Jump, Fall, Idle2, Idle3 };

		public static bool IsOnce( string role ) => Array.IndexOf( Once, role ) >= 0;
	}

	/// <summary>
	/// The player's moveset (the "tpp_player" and "gz_player" sets: Snake's own snap* clips), for the player graph
	/// ("player.ag", Resource.PlayerGraphLoader) that player addons drive; never baked into a model, never picked for an
	/// NPC by <see cref="MotionCatalog.SetFor(CharacterRecipe, FoxGame)"/>. Stances stand, crouch and prone, each still or
	/// moving, unarmed or with a weapon ready (then in eight directions facing forward), the game's own moves between the
	/// stances, the dash, the dive, the prone roll, jumps and the fall, and the rifle's aim sheet standing and crouched;
	/// in The Phantom Pain also the cardboard box's moveset and the Phantom Cigar's.
	/// </summary>
	public static class PlayerRoles
	{
		public const string Idle = MotionRoles.Idle, Walk = MotionRoles.Walk, Run = MotionRoles.Run, Dash = "dash", DashStop = "dash_stop",
			CrouchIdle = MotionRoles.CrouchIdle, CrouchWalk = MotionRoles.CrouchWalk, CrouchRun = "crouch_run",
			ProneIdle = "prone_idle", Crawl = "crawl",
			StandToCrouch = "stand_to_crouch", CrouchToStand = "crouch_to_stand", CrouchToProne = "crouch_to_prone", ProneToCrouch = "prone_to_crouch",
			StandToProne = "stand_to_prone", ProneToStand = "prone_to_stand",
			Dive = "dive", DiveFall = "dive_fall", RollLeft = "roll_l", RollRight = "roll_r",
			Jump = "jump", JumpAir = "jump_air", Fall = "fall", Land = "land", LandRun = "land_run",
			ReadyIdle = "ready_idle", CrouchReadyIdle = "crouch_ready_idle", ProneReadyIdle = "prone_ready_idle",
			AimStand = "aim_sheet_stand", AimCrouch = "aim_sheet_crouch", AimProne = "aim_sheet_prone",
			HandgunAimStand = "hg_aim_sheet_stand", HandgunAimCrouch = "hg_aim_sheet_crouch", HandgunAimProne = "hg_aim_sheet_prone",
			HandgunReadyIdle = "hg_ready_idle", HandgunCrouchReadyIdle = "hg_crouch_ready_idle",
			WallAsr = "wall_asr", WallMissile = "wall_ms", MissileAimStand = "ms_aim_sheet_stand", MissileAimCrouch = "ms_aim_sheet_crouch",
			ThrowAim = "throw_aim", ThrowProne = "throw_prone", ThrowProneAim = "throw_prone_aim",
			SeatDrive = "seat_drive", SeatRide = "seat_ride", SeatRearLeft = "seat_rear_l", SeatRearRight = "seat_rear_r", SeatTruck = "seat_truck",
			SeatWalker = "seat_walker", SeatWalkerWalk = "seat_walker_walk", SeatWalkerRun = "seat_walker_run", SeatWalkerRoll = "seat_walker_roll",
			SeatWalkerRollIdle = "seat_walker_roll_idle", SeatWalkerRollFast = "seat_walker_roll_fast", SeatGun = "seat_gun", SeatHeli = "seat_heli",
			SeatManGun = "seat_man_gun", SeatManGunFire = "seat_man_gun_fire", SeatMortar = "seat_mortar", SeatMortarFire = "seat_mortar_fire",
			SeatHorse = "seat_horse", SeatHorseWalk = "seat_horse_walk", SeatHorseTrot = "seat_horse_trot", SeatHorseCanter = "seat_horse_canter", SeatHorseGallop = "seat_horse_gallop";

		/// <summary>
		/// In the cardboard box (the player graph's "item" box; The Phantom Pain only, player2_cbox with the crouched idle and
		/// the move in from player2_resident): his loops standing, crouched and prone in it (the c_* clips, measured prone:
		/// POSE_PLAYER gives each clip's waist height), the moves between those stances, and the one-shots the graph plays
		/// as actions: in and out, the dives, popping up out of it to aim, and smoking in it.
		/// </summary>
		public const string BoxIdle = "box_idle", BoxWalk = "box_walk", BoxRun = "box_run",
			BoxCrouchIdle = "box_crouch_idle", BoxCrouchWalk = "box_crouch_walk", BoxCrouchRun = "box_crouch_run",
			BoxProneIdle = "box_prone_idle", BoxCrawl = "box_crawl",
			BoxStandToCrouch = "box_stand_to_crouch", BoxCrouchToStand = "box_crouch_to_stand", BoxCrouchToProne = "box_crouch_to_prone", BoxProneToCrouch = "box_prone_to_crouch",
			BoxIn = "box_in", BoxOut = "box_out", BoxDive = "box_dive", BoxDiveSlide = "box_dive_slide", BoxDiveLand = "box_dive_land",
			BoxCrouchDive = "box_crouch_dive", BoxProneDive = "box_prone_dive", BoxPopOut = "box_pop_out", BoxCrouchPopOut = "box_crouch_pop_out",
			BoxSmokeStart = "box_smoke_start", BoxSmoke = "box_smoke", BoxSmokeEnd = "box_smoke_end";

		/// <summary>
		/// The Phantom Cigar (the player graph's "item" cigar; The Phantom Pain only): lighting it standing and crouched
		/// (player2_resident), the smoking loop and putting it away (player2_timecigarette).
		/// </summary>
		public const string CigarStart = "cigar_start", CigarCrouchStart = "cigar_crouch_start", CigarIdle = "cigar_idle", CigarCrouchIdle = "cigar_crouch_idle",
			CigarEnd = "cigar_end", CigarCrouchEnd = "cigar_crouch_end";

		/// <summary>The items the player graph's "item" plays ("none" besides), each offered only where the set has its clips.</summary>
		public const string ItemBox = "box", ItemCigar = "cigar";

		/// <summary>The box's loops by stance (stand, crouch, prone): still, then its gaits slowest first.</summary>
		public static readonly (string Stance, string Idle, string[] Gaits)[] BoxStances =
		{
			("stand", BoxIdle, new[] { BoxWalk, BoxRun }),
			("crouch", BoxCrouchIdle, new[] { BoxCrouchWalk, BoxCrouchRun }),
			("prone", BoxProneIdle, new[] { BoxCrawl }),
		};

		/// <summary>The cigar's start, loop and end by stance (standing and crouched: the game has none prone).</summary>
		public static readonly (string Stance, string Start, string Idle, string End)[] CigarStances =
		{
			("stand", CigarStart, CigarIdle, CigarEnd),
			("crouch", CigarCrouchStart, CigarCrouchIdle, CigarCrouchEnd),
		};

		/// <summary>
		/// The aim sheets, the rifle's (snapasr) and the handgun's (snaphg01): grids of held frames, frame = row * columns +
		/// column, the last frame of the grid missing. Measured on Snake (POSE_PLAYER, POSE_PLAYER_SHEETS=1) by where each
		/// frame points the right hand's barrel axis (<see cref="PlayerSheets"/>), the gun being held in that hand: the
		/// columns turn by 45 degrees, the rows hold one pitch each, to the degree.
		/// <para>
		/// Standing and crouched (s/q_fre_pose_25, 24 frames): 5 columns, 90 to -90 degrees (left positive), and 5 rows,
		/// 75, 37.5, 0, -37.5 and -75 degrees up. Prone (c_fre_pose: The Phantom Pain ships only the _35, 35 frames, Ground
		/// Zeroes only the _25, 26 frames): 9 columns all the way round, 180 to -180, his whole body turning with them (on
		/// his side at 90, on his back aiming past his feet at 180), and rows of 75, 37.5, 0 and (The Phantom Pain's only)
		/// -30 degrees.
		/// </para>
		/// </summary>
		public const int SheetColumns = 5, SheetRows = 5, ProneSheetColumns = 9;

		/// <summary>The columns of a sheet's grid.</summary>
		public static int ColumnsOf( string sheetRole ) => sheetRole == AimProne || sheetRole == HandgunAimProne ? ProneSheetColumns : SheetColumns;

		/// <summary>The turn a sheet frame's column gives it, degrees, left positive.</summary>
		public static float SheetYaw( int frame, int columns = SheetColumns ) => ( columns / 2 - frame % columns ) * 45f;

		/// <summary>The standing and crouched grids' centre frame (straight ahead, level).</summary>
		public static int SheetCentre => SheetRows / 2 * SheetColumns + SheetColumns / 2;

		/// <summary>The directions the ready walks, runs and crawls go, degrees from ahead (the game's own numbers; which side is left is measured).</summary>
		public static readonly int[] Directions = { 0, 45, 90, 135, 180, -45, -90, -135 };

		/// <summary>The ready move families: standing walk and run, crouched walk and run, the prone crawl.</summary>
		public const string ReadyWalk = "ready_walk", ReadyRun = "ready_run", CrouchReadyWalk = "crouch_ready_walk", CrouchReadyRun = "crouch_ready_run",
			ProneReadyCrawl = "prone_ready_crawl";

		/// <summary>A ready move's role in one direction: "ready_walk_45", "ready_walk_m45" (-45).</summary>
		public static string Directed( string family, int degrees ) => $"{family}_{( degrees < 0 ? "m" + -degrees : degrees.ToString( System.Globalization.CultureInfo.InvariantCulture ) )}";

		/// <summary>The ones played once; the rest loop (the aim sheets are pose sheets: neither).</summary>
		public static readonly string[] Once =
		{
			DashStop, StandToCrouch, CrouchToStand, CrouchToProne, ProneToCrouch, StandToProne, ProneToStand, Dive, DiveFall, Jump, JumpAir, Land, LandRun,
			BoxStandToCrouch, BoxCrouchToStand, BoxCrouchToProne, BoxProneToCrouch, BoxIn, BoxOut, BoxDive, BoxDiveLand, BoxCrouchDive, BoxProneDive,
			BoxPopOut, BoxCrouchPopOut, BoxSmokeStart, BoxSmokeEnd, CigarStart, CigarCrouchStart, CigarEnd, CigarCrouchEnd,
			CqcMoves.Grab, CqcMoves.ChokeStart, CqcMoves.ChokeStop, CqcMoves.ChokeOut, CqcMoves.KnifeStart, CqcMoves.KnifeStop, CqcMoves.KnifeKill,
			CqcMoves.LetGo, CqcMoves.SlamFront, CqcMoves.SlamBack, CqcMoves.ThrowFront, CqcMoves.ThrowBack, CqcMoves.ThrowLeft, CqcMoves.ThrowRight,
		};

		/// <summary>
		/// The one-shots the graph plays when asked ("action"), over whatever the stance is doing: the box's own among them
		/// (in and out, the dives, popping up to aim, smoking in it).
		/// </summary>
		public static readonly string[] Actions =
		{
			Dive, DiveFall, Jump, JumpAir, Fall, Land, LandRun, DashStop, RollLeft, RollRight,
			BoxIn, BoxOut, BoxDive, BoxDiveSlide, BoxDiveLand, BoxCrouchDive, BoxProneDive, BoxPopOut, BoxCrouchPopOut, BoxSmokeStart, BoxSmoke, BoxSmokeEnd,
			CqcMoves.Grab, CqcMoves.Hold, CqcMoves.Drag, CqcMoves.ChokeStart, CqcMoves.Choke, CqcMoves.ChokeStop, CqcMoves.ChokeOut,
			CqcMoves.KnifeStart, CqcMoves.Knife, CqcMoves.KnifeStop, CqcMoves.KnifeKill, CqcMoves.LetGo, CqcMoves.SlamFront, CqcMoves.SlamBack,
			CqcMoves.ThrowFront, CqcMoves.ThrowBack, CqcMoves.ThrowLeft, CqcMoves.ThrowRight,
		};

		/// <summary>
		/// Actions that loop for as long as they're asked for (falling, rolling over and over, the box's dive sliding along,
		/// smoking in the box).
		/// </summary>
		public static readonly string[] ActionLoops = { Fall, RollLeft, RollRight, BoxDiveSlide, BoxSmoke, CqcMoves.Hold, CqcMoves.Drag, CqcMoves.Choke, CqcMoves.Knife };

		public static readonly string[] Sheets = { AimStand, AimCrouch, AimProne, HandgunAimStand, HandgunAimCrouch, HandgunAimProne, MissileAimStand, MissileAimCrouch };

		/// <summary>
		/// Each weapon's aim sheets by stance (stand, crouch, prone), and the sheet its barrel is measured against (the
		/// standing one's centre frame is level and straight ahead).
		/// </summary>
		public static string SheetFor( string weapon, string stance ) => ( weapon, stance ) switch
		{
			("handgun", "stand") => HandgunAimStand, ("handgun", "crouch") => HandgunAimCrouch, ("handgun", "prone") => HandgunAimProne,
			(_, "stand") => AimStand, (_, "crouch") => AimCrouch, (_, "prone") => AimProne, _ => null,
		};

		/// <summary>The weapons the player graph tells apart ("weapon", <see cref="PlayerHolds"/>): the rifle's poses are the default.</summary>
		public static readonly string[] Weapons = PlayerHolds.All;

		/// <summary>A kind's hold (<see cref="PlayerHolds"/>): the first frame of its receiver's free-aim clip.</summary>
		public static string HoldOf( string kind ) => "hold_" + kind;

		/// <summary>A class's lowered wall pose (W) and its standing and crouched aim sheets (<see cref="PlayerHolds.ClassOf"/>).</summary>
		public static (string Wall, string Stand, string Crouch) ClassRoles( string cls ) => cls switch
		{
			"asr" => (WallAsr, AimStand, AimCrouch),
			"ms" => (WallMissile, MissileAimStand, MissileAimCrouch),
			"hg" => (HandgunCrouchReadyIdle, HandgunAimStand, HandgunAimCrouch),
			_ => (null, null, null),
		};

		/// <summary>
		/// Poses played as one held frame, as the sheets are: the handgun's ready poses, standing (the lowered pistol that
		/// snaphg01_s_fre0_ed ends on: its last frame) and crouched (q_fre0_wal_idl_0_p, one frame, kneeling, both hands low).
		/// </summary>
		public static readonly string[] Held =
		{
			HandgunReadyIdle, HandgunCrouchReadyIdle, WallAsr, WallMissile, ThrowAim, ThrowProne, ThrowProneAim,
			"hold_rifle", "hold_handgun", "hold_smg", "hold_shotgun", "hold_machinegun", "hold_missile", "hold_throw", "hold_shield",
		};

		/// <summary>
		/// The player graph's seats (its "seat" parameter: <see cref="MotionRoles"/>' Sit* names, those a vehicle's
		/// <see cref="Npc.MgsvVehicle.PoseOf"/> gives) and Snake's loop in each by the machine's gait ("seat_gait":
		/// <see cref="SeatGaits"/>; one loop for any gait where the seat has no others). The truck's passenger has no loop of
		/// his own in the game: the 4WD passenger's stands in.
		/// </summary>
		public static readonly (string Seat, (string Gait, string Loop)[] Loops)[] Seats =
		{
			(MotionRoles.SitDrive, new[] { ("idle", SeatDrive) }),
			(MotionRoles.SitRide, new[] { ("idle", SeatRide) }),
			(MotionRoles.SitRearLeft, new[] { ("idle", SeatRearLeft) }),
			(MotionRoles.SitRearRight, new[] { ("idle", SeatRearRight) }),
			(MotionRoles.SitTruck, new[] { ("idle", SeatTruck) }),
			(MotionRoles.SitTruckRide, new[] { ("idle", SeatRide) }),
			(MotionRoles.SitGun, new[] { ("idle", SeatGun) }),
			(MotionRoles.ManGun, new[] { ("idle", SeatManGun), ("fire", SeatManGunFire) }),
			(MotionRoles.ManMortar, new[] { ("idle", SeatMortar), ("fire", SeatMortarFire) }),
			(MotionRoles.SitHeli, new[] { ("idle", SeatHeli) }),
			(MotionRoles.SitWalker, new[] { ("idle", SeatWalker), ("walk", SeatWalkerWalk), ("run", SeatWalkerRun), ("roll_idle", SeatWalkerRollIdle), ("roll", SeatWalkerRoll), ("roll_fast", SeatWalkerRollFast) }),
			(MotionRoles.SitHorse, new[] { ("idle", SeatHorse), ("walk", SeatHorseWalk), ("trot", SeatHorseTrot), ("canter", SeatHorseCanter), ("gallop", SeatHorseGallop) }),
		};

		/// <summary>The gaits a seat's loops follow ("seat_gait"): the machine's pace under him; idle at rest and on a seat that doesn't move.</summary>
		public static readonly string[] SeatGaits = { "idle", "walk", "run", "roll_idle", "roll", "roll_fast", "trot", "canter", "gallop", "fire" };

		/// <summary>The frame of <see cref="SeatMortarFire"/> (60 a second) whose hand is at the muzzle, and its length.</summary>
		public const int MortarDrop = 55, MortarFrames = 117;

		/// <summary>
		/// Where each of Snake's seated loops has its seat (Fox metres in the clip's space) and its lean: so that his origin is
		/// the mount's chair, as the soldiers' clips are placed (theirs stand on the game's seat point, 4 in above the
		/// chair). Measured from the clips (POSE=1 tracks the hips against the soldiers' on the same seats): the 4WD's front
		/// and rear-left loops and the truck's are on the ground under the seat (its point 0.78, 0.96 and 1.60 m up), the
		/// rear-right and cabin loops on the seat point, as the soldiers'; the Walker Gear's on the walker's origin (the
		/// soldier's clip, placed as his; the walker's own bob and its crouch to roll already move the seat, which rides its
		/// body, so each moving loop is held at its average height, set so that it sits on the seat as the idle does: walk
		/// 0.5 in lower, run 4.9 higher, rolling 9.2 to 12.3 lower); the AA gun's 7.7 in below where the soldier's is;
		/// D-Horse's on the horse's waist, the saddle 9 in above it (the saddle rides the waist; the clips are its own
		/// already, no bob of the horse's in them).
		/// </summary>
		public static (System.Numerics.Vector3 At, float Pitch, bool Steady)? SeatAt( string role )
		{
			const float Chair = 0.1016f, Walker = 1.4318f, WalkerBack = -0.3234f, WalkerLean = 9.98f;
			System.Numerics.Vector3 Up( float metres ) => new( 0f, metres, 0f );
			(System.Numerics.Vector3, float, bool) OnWalker( float inches ) => (new( 0f, Walker + inches * 0.0254f, WalkerBack ), WalkerLean, inches != 0f);
			return role switch
			{
				SeatDrive or SeatRide => (Up( 0.7785f - Chair ), 0f, false),
				SeatRearLeft => (Up( 0.9611f - Chair ), 0f, false),
				SeatTruck => (Up( 1.5951f - Chair ), 0f, false),
				SeatRearRight or SeatHeli => (Up( -Chair ), 0f, false),
				SeatWalker => OnWalker( 0f ),
				SeatWalkerWalk => OnWalker( -0.52f ),
				SeatWalkerRun => OnWalker( 4.89f ),
				SeatWalkerRollIdle => OnWalker( -9.19f ),
				SeatWalkerRoll => OnWalker( -12.34f ),
				SeatWalkerRollFast => OnWalker( -12.27f ),
				SeatGun => (Up( 0.1956f ), 0f, false),
				// The mount's place for a soldier there: Snake stands 15.6 in nearer the gun, and crouches 2 in further back and 1.5 in to the left of it at the mortar
				SeatManGun or SeatManGunFire => (new( 0f, 0f, -0.397f ), 0f, false),
				SeatMortar or SeatMortarFire => (new( -0.038f, 0f, 0.05f ), 0f, false),
				SeatHorse or SeatHorseWalk or SeatHorseTrot or SeatHorseCanter or SeatHorseGallop => (Up( 0.2286f ), 0f, false),
				_ => null,
			};
		}

		public static bool IsOnce( string role ) => Array.IndexOf( Once, role ) >= 0;

		public static bool IsSheet( string role ) => Array.IndexOf( Sheets, role ) >= 0;

		/// <summary>A sheet or a held pose: frames to hold, not a clip to play.</summary>
		public static bool IsPose( string role ) => IsSheet( role ) || Array.IndexOf( Held, role ) >= 0;

		public static bool IsPlayerSet( string set ) => set is "tpp_player" or "gz_player";
	}

	/// <summary>
	/// The Phantom Pain's animals as NPCs (<see cref="AnimalProfiles"/>): besides the idle and gaits, their fidgets, grazing
	/// (or sniffing the ground), on-the-spot turns, a start when spooked, the predators' threat and attacks, a flinch when
	/// hurt, and the birds' flight. Each is the game's own clip, from the archive the game pairs with the animal.
	/// </summary>
	public static class AnimalRoles
	{
		public const string Idle = MotionRoles.Idle, Walk = MotionRoles.Walk, Run = MotionRoles.Run, Fly = MotionRoles.Fly,
			Fidget = "fidget", Fidget2 = "fidget_2", Graze = "graze", GrazeStart = "graze_start", GrazeEnd = "graze_end",
			TurnLeft = "turn_l", TurnBack = "turn_back", Startle = "startle",
			Threat = "threat", ThreatStart = "threat_start", ThreatEnd = "threat_end", Bark = "bark",
			Attack = "attack", Attack2 = "attack_2", Attack3 = "attack_3", Maul = "maul", MaulEnd = "maul_end", Hit = "hit",
			FlyFast = "fly_fast", Hover = "hover", TakeOff = "take_off", Land = "land";

		/// <summary>The ones played once (then back to the loop the animal is in); the rest loop.</summary>
		public static readonly string[] Once =
		{
			Fidget, Fidget2, GrazeStart, GrazeEnd, TurnLeft, TurnBack, Startle, ThreatStart, ThreatEnd, Attack, Attack2, Attack3,
			MaulEnd, Hit, TakeOff, Land,
		};

		public static bool IsOnce( string role ) => Array.IndexOf( Once, role ) >= 0;

		/// <summary>The sets these roles are for (<see cref="AnimalProfiles"/>).</summary>
		public static readonly string[] Sets =
		{
			"tpp_dog", "tpp_ddog", "tpp_puppy", "tpp_horse", "tpp_bear", "tpp_goat", "tpp_zebra", "tpp_rat", "tpp_raven", "tpp_eagle",
			"tpp_stork", "gz_rat", "gz_raven",
		};

		public static bool IsAnimalSet( string set ) => Array.IndexOf( Sets, set ) >= 0;
	}

	public static class WalkerRoles
	{
		public const string Idle = MotionRoles.Idle, Walk = "walk", WalkBack = "walk_b", WalkLeft = "walk_l", WalkRight = "walk_r",
			Run = "run", RunBack = "run_b", RunLeft = "run_l", RunRight = "run_r", Roll = "roll", RollFast = "roll_fast", RollIdle = "roll_idle",
			// The diagonals: ahead or back, to the left or right (the game's l045/r045 and l135/r135)
			WalkFL = "walk_fl", WalkFR = "walk_fr", WalkBL = "walk_bl", WalkBR = "walk_br",
			RunFL = "run_fl", RunFR = "run_fr", RunBL = "run_bl", RunBR = "run_br";
	}

	/// <summary>One clip to bake: which archive, which clip in it, what it is for.</summary>
	public sealed class MotionClipRef
	{
		/// <summary>One of <see cref="MotionRoles"/>.</summary>
		public string Role;

		/// <summary>The .mtar, full game path with extension, e.g. "/Assets/tpp/motion/mtar/soldier2/Soldier_common.mtar".</summary>
		public string Mtar;

		/// <summary>
		/// The clip's .gani path without extension, e.g. "/Assets/tpp/motion/SI_game/fani/bodies/enet/enetasr/enetasr_s_pat_idl_a".
		/// Archives store only its hash: look it up with <see cref="MtarClipList.Find(string)"/>, which hashes it the
		/// archive's way (TPP or GZ). A clip whose name nobody knows (most of Survive's creatures, machines and crew) is
		/// given by its stored hash instead, "0x&lt;16 hex digits&gt;" (<see cref="IsHash"/>).
		/// </summary>
		public string Clip;

		/// <summary>True when <paramref name="clip"/> is a stored clip hash, "0x" and 16 hex digits, rather than a .gani path.</summary>
		public static bool IsHash( string clip )
		{
			if ( clip == null || clip.Length != 18 || clip[0] != '0' || clip[1] != 'x' ) return false;
			for ( int i = 2; i < clip.Length; i++ )
			{
				char c = clip[i];
				if ( !( c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F' ) ) return false;
			}
			return true;
		}

		/// <summary>The stored hash a "0x..." clip reference names (<see cref="IsHash"/>).</summary>
		public static ulong ParseHash( string clip ) => Convert.ToUInt64( clip.Substring( 2 ), 16 );

		/// <summary>
		/// The <see cref="MtarFile.ClipKey"/> this reference matches: the hashed .gani path, or the name bits of a stored
		/// hash (<see cref="IsHash"/>).
		/// </summary>
		public ulong ClipKey( bool groundZeroes ) => IsHash( Clip ) ? MtarFile.ClipKey( ParseHash( Clip ), groundZeroes ) : MtarFile.HashClipPath( Clip, groundZeroes );

		/// <summary>Whether to loop it (every catalogued clip is a cycle or an idle; the game flags them to loop too).</summary>
		public bool Looping = true;

		/// <summary>
		/// Baked where the clip puts the body, even under the floor: a creature's clip is otherwise lifted so its first frame
		/// stands on it (<see cref="CharacterPose.LiftAboveFloor"/>). Set for <see cref="MotionRoles.Underground"/> roles, and
		/// for every clip of a set that flies (<see cref="FlyerProfiles"/>): each clip lifted by its own first frame put the
		/// body at a different height in each (Aerial's pierce 5.5 m above its hover), and the flyer sets the height itself.
		/// </summary>
		public bool AsAuthored;

		/// <summary>
		/// Baked as one still pose, the clip's frame at this index (clamped to its last; <see cref="LastFrame"/> for the
		/// last), looped, instead of the whole clip; -1 (the default) bakes it all. For a character with no loop of its own:
		/// RAY's idle is the settled end of its arrival.
		/// </summary>
		public int HeldFrame = -1;

		/// <summary>For <see cref="HeldFrame"/>: the clip's last frame, whatever its length.</summary>
		public const int LastFrame = int.MaxValue;

		/// <summary>
		/// Baked as only part of the clip: frames <see cref="RangeStart"/> up to (not including) <see cref="RangeEnd"/>,
		/// the frame whose pose the loop comes back to. -1 (the default) bakes it all. For a loop found inside a longer
		/// clip: Shagohod's drive is a stretch of its rampage run (#5, frames 609-705, whose ends meet within 6 cm).
		/// </summary>
		public int RangeStart = -1, RangeEnd = -1;

		/// <summary>
		/// A seated clip's seat in the clip's space (Fox metres) and how far it leans forward (degrees): the clip is baked as
		/// seen from there, so whoever plays it sits right with his origin on the seat. Null: baked as stored.
		/// </summary>
		public System.Numerics.Vector3? SeatAt;
		public float SeatPitch;
		/// <summary>And how far it is turned to the left (degrees): a clip whose body sits turned on its root faces the seat's way.</summary>
		public float SeatYaw;
		/// <summary>
		/// The seat moves him itself (it rides a bone of a machine whose clip already bobs it): his hips are held where they
		/// are on average over the clip, so the machine's bob isn't played twice.
		/// </summary>
		public bool SeatSteady;

		/// <summary>True when only a stretch of the clip is baked (<see cref="RangeStart"/>).</summary>
		public bool IsRange => RangeStart >= 0 && RangeEnd > RangeStart;

		/// <summary>
		/// Turned about the vertical so the root faces the model's front (its mean heading over the baked frames taken
		/// out; <see cref="MotionLibrary.FaceForward"/>). For clips made in a world of their own: every Shagohod clip turns
		/// its root 65 degrees (the idle and the launcher raise) to 125 (the drive) to the right of the model's front, so
		/// it would drive and aim crabwise.
		/// </summary>
		public bool FaceForward;

		/// <summary>
		/// Made for the very character that plays it, whatever its size, so played as stored (<see cref="MotionLibrary.SizeScale"/>
		/// scales every other human clip from the common human's legs to the character's). Measured as the farthest
		/// the feet get from the hips over the clip (POSE_LEGS_REACH=1): the people's own sets reach their own leg
		/// length (Volgin's idle and walk 0.97 and 0.98 m of his 0.98, Eli's walk 0.74 of 0.74, Mantis 0.66 of 0.67),
		/// every shared clip 0.80 to 0.87 m whoever plays it (the Shell's walk, though it is Volgin's, included), and the
		/// Shell's own crystal slam 1.22 m of its 1.23.
		/// </summary>
		public bool OwnSize;

		/// <summary>
		/// One half of a move of close combat (<see cref="CqcMoves"/>): its path over the ground is taken out as it is baked, and
		/// whoever plays it moves himself by it. Whether it is the player's half.
		/// </summary>
		public CqcMove Carry;
		public bool CarryPlayer;

		/// <summary>The clip's own name, e.g. "enetasr_s_pat_idl_a".</summary>
		public string Name => Clip.Substring( Clip.LastIndexOf( '/' ) + 1 );

		/// <summary>For <see cref="AnimationClip.Source"/>: "&lt;mtar&gt;#&lt;clip name&gt;".</summary>
		public string Source => Mtar + "#" + Name;

		public override string ToString() => $"{Role}: {Source}";
	}

	/// <summary>A small set of clips for one kind of character (one rig, sometimes one person).</summary>
	public sealed class MotionSet
	{
		/// <summary>Unique name, e.g. "tpp_soldier", "gz_unarmed", "tpp_ocelot".</summary>
		public string Name;

		/// <summary>The game whose archives the set reads (Survive also uses The Phantom Pain's animal sets, see <see cref="MotionCatalog.SetsFor"/>).</summary>
		public FoxGame Game;

		/// <summary>True for Ground Zeroes' archives.</summary>
		public bool GroundZeroes => Game == FoxGame.Gz;

		/// <summary>The .frig the clips are made for, when the game has one (birds and rats have none).</summary>
		public string Rig;

		/// <summary>A set whose clips fill the roles this one leaves out (a person's own idle over the common human set), or null.</summary>
		public string Base;

		/// <summary>What it is and where the choice comes from, for messages.</summary>
		public string Description;

		/// <summary>
		/// A person's own set (Volgin, Eli, Mantis...): its clips were made for that person (<see cref="MotionClipRef.OwnSize"/>);
		/// those its <see cref="Base"/> fills in were not.
		/// </summary>
		public bool OwnSize;

		public readonly List<MotionClipRef> Clips = new List<MotionClipRef>();

		public override string ToString() => $"{Name} ({Clips.Count} clips{( Base != null ? ", base " + Base : "" )})";
	}

	/// <summary>
	/// Which few motions to bake into each character, out of the 390 .mtar archives The Phantom Pain has (13 in Ground
	/// Zeroes; Survive's own are under /Assets/ssd/motion/mtar/): an idle loop plus walk, run, crouch and aim loops for
	/// people, idle and walk or fly loops for animals and creatures. A small hand-made table of known sets, picked for a
	/// <see cref="CharacterRecipe"/> by its model (a few animals and named people), else by its rig (.frig), else not at
	/// all; Survive first looks up its own sets (<see cref="SurviveByModel"/>, <see cref="SurviveByRig"/>).
	/// <para>
	/// Where the choices come from (checked with tools/verify/MotionCatalogProbe.cs):
	/// <list type="bullet">
	/// <item>Clip names: kapuragu/mgsv-lookup-strings MtarTool/mtar_dictionary.txt (commit c26cd1b) names every TPP clip;
	/// its PathCode64Gz list names every GZ clip. Only the few names below are kept here (no licence: used as names).</item>
	/// <item>Which archive drives which character: the game's own .fox2 entities pair a .parts with an .mtar
	/// (TppAnimalParameter, TppWolfParameter, TppBearParameter, TppBirdParameter2, TppRat2Parameter,
	/// TppBuddyPuppyParameter, TppHostage2Parameter...), e.g. f30150_animal.fox2 pairs san0_main0_def_v00.parts with
	/// TppRat_layers.mtar. Soldiers have no such pairing: Soldier2Common.fpk packs Soldier_common.mtar with
	/// Soldier2_layers.mog and the game loads it itself.</item>
	/// <item>Rigs: an archive's unit and segment counts equal its .frig's (18 / 56 for human_finger).</item>
	/// <item>Name parts (the game's own abbreviations, read from the clip lists): s_ standing, q_ crouched, idl idle,
	/// pat patrol (relaxed), rdy ready (weapon up), wk/wlk walk, run/rn run, dsh dash, lp loop; enet = TPP soldier,
	/// enem = GZ soldier, asr = assault rifle, non = no weapon, snap = the player.</item>
	/// </list>
	/// </para>
	/// </summary>
	public static class MotionCatalog
	{
		const string Mtar = "/Assets/tpp/motion/mtar/";
		const string Bodies = "/Assets/tpp/motion/SI_game/fani/bodies/";
		const string HumanRig = "/Assets/tpp/rig/frig/human_finger.frig";
		/// <summary>Survive's own copy of the human rig (its survivors name it; same 18 units / 56 segments).</summary>
		const string SsdHumanRig = "/Assets/ssd/rig/frig/human_finger.frig";
		const string RigFolder = "/Assets/tpp/rig/frig/";

		static readonly List<MotionSet> sets = new List<MotionSet>();
		static readonly Dictionary<string, MotionSet> byName = new Dictionary<string, MotionSet>( StringComparer.OrdinalIgnoreCase );

		/// <summary>Every known set, TPP, GZ and Survive.</summary>
		public static IReadOnlyList<MotionSet> Sets => sets;

		/// <summary>
		/// The mount's seat on the M276 anti-aircraft gun (4 in under its CNP_ppos_a) in the clip of sitting there, which has
		/// its origin on the ground below the seat.
		/// </summary>
		static System.Numerics.Vector3 GunSeat => new System.Numerics.Vector3( 0f, 0.7267f, 0f );

		static MotionCatalog()
		{
			// People. Soldiers carry rifles in the game, so their set holds one (the hands grip an absent rifle);
			// everyone else gets the player's unarmed set.
			Add( "tpp_soldier", false, HumanRig, null, "soldier2/Soldier_common.mtar",
				"TPP soldier with an assault rifle (enetasr): patrol idle and walk, run, crouched and standing ready idles; notice, ready walk and look-around for stage 3b; cover idle, reload, radio, grenade throws and hand signals for squads; the aim sheet and directional ready walks for aiming and strafing; the crouched walk and the idle routines at a post",
				( MotionRoles.Idle, "enet/enetasr/enetasr_s_pat_idl_a", null ),
				( MotionRoles.Walk, "enet/enetasr/enetasr_s_patwlk_f", null ),
				( MotionRoles.Run, "enet/enetasr/enetasr_s_run_f_a", null ),
				( MotionRoles.CrouchIdle, "enet/enetasr/enetasr_q_rdy_idl", null ),
				( MotionRoles.AimIdle, "enet/enetasr/enetasr_s_rdy_idl", null ),
				( MotionRoles.Notice, "enet/enetasr/enetasr_s_ntc_ner_pat_a", null ),
				( MotionRoles.CautionWalk, "enet/enetasr/enetasr_s_rdywlk_f000", null ),
				( MotionRoles.Check, "enet/enetasr/enetasr_s_ctn_idl_a", null ),
				( MotionRoles.CheckAlt, "enet/enetasr/enetasr_s_ctn_idl_b", null ),
				// Squads: TPP has no looping cover idle; the cover fidget starts and ends on the same pose, so it loops
				( MotionRoles.CoverIdle, "enet/enetasr/enetasr_q_cov_r_idl_act_a", null ),
				( MotionRoles.Reload, "enet/enetasr/enetasr_s_rdy_rld_c", null ),
				( MotionRoles.ReloadSniper, "enet/enetsnr/enetsnr_s_rdy_rld_c", null ),
				( MotionRoles.Radio, "enet/enetasr/enetasr_s_rdo_rdy_st", null ),
				( MotionRoles.GrenadeHigh, "enet/enetasr/enetasr_s_thr_gnd_hi", null ),
				( MotionRoles.GrenadeLow, "enet/enetasr/enetasr_s_thr_gnd_low", null ),
				( MotionRoles.SignalGoF, "enet/enetasr/enetasr_s_hnd_sgn_rdy_go_f", null ),
				( MotionRoles.SignalGoL, "enet/enetasr/enetasr_s_hnd_sgn_rdy_go_l", null ),
				( MotionRoles.SignalGoR, "enet/enetasr/enetasr_s_hnd_sgn_rdy_go_r", null ),
				( MotionRoles.SignalComeF, "enet/enetasr/enetasr_s_hnd_sgn_rdy_com_f", null ),
				( MotionRoles.SignalStop, "enet/enetasr/enetasr_s_hnd_sgn_rdy_stp_st", null ),
				( MotionRoles.SignalStopEnd, "enet/enetasr/enetasr_s_hnd_sgn_rdy_stp_ed", null ),
				( MotionRoles.SignalWithMe, "enet/enetasr/enetasr_s_ntc_go_wth_me_ctn_f", null ),
				( MotionRoles.AimSheet, "enet/enetasr/enetasr_s_rdy_idl_w_aim_all", null ),
				( MotionRoles.CautionWalkB, "enet/enetasr/enetasr_s_rdywlk_b180", null ),
				( MotionRoles.CautionWalkL, "enet/enetasr/enetasr_s_rdywlk_l090_b", null ),
				( MotionRoles.CautionWalkR, "enet/enetasr/enetasr_s_rdywlk_r090_f", null ),
				( MotionRoles.CautionWalkFL, "enet/enetasr/enetasr_s_rdywlk_l045", null ),
				( MotionRoles.CautionWalkFR, "enet/enetasr/enetasr_s_rdywlk_r045", null ),
				( MotionRoles.CautionWalkBL, "enet/enetasr/enetasr_s_rdywlk_l135", null ),
				( MotionRoles.CautionWalkBR, "enet/enetasr/enetasr_s_rdywlk_r135_f", null ),
				( MotionRoles.CrouchWalk, "enet/enetasr/enetasr_q_rdy_wlk_lp", null ),
				// Idle routines, from the relaxed patrol idle and back to it
				( MotionRoles.RoutineSmokeStart, "enet/enetasr/enetasr_s_pat_idl_act_c_st", null ),
				( MotionRoles.RoutineSmoke, "enet/enetasr/enetasr_s_pat_idl_act_c_lp", null ),
				( MotionRoles.RoutineSmokeEnd, "enet/enetasr/enetasr_s_pat_idl_act_c_ed", null ),
				( MotionRoles.RoutineShadeStart, "enet/enetasr/enetasr_s_pat_idl_act_t_st", null ),
				( MotionRoles.RoutineShade, "enet/enetasr/enetasr_s_pat_idl_act_t_lp", null ),
				( MotionRoles.RoutineShadeEnd, "enet/enetasr/enetasr_s_pat_idl_act_t_ed", null ),
				( MotionRoles.RoutineStretch, "enet/enetasr/enetasr_s_pat_idl_act_q", null ),
				( MotionRoles.RoutineNeck, "enet/enetasr/enetasr_s_pat_idl_act_a", null ),
				( MotionRoles.RoutineBrow, "enet/enetasr/enetasr_s_pat_idl_act_s", null ),
				( MotionRoles.RoutineYawn, "enet/enetasr/enetasr_s_pat_idl_act_f", null ),
				( MotionRoles.RoutineWeapon, "enet/enetasr/enetasr_s_pat_idl_act_g", null ),
				( MotionRoles.RoutineWatch, "enet/enetasr/enetasr_s_pat_idl_act_o", null ),
				( MotionRoles.RoutineWinded, "enet/enetasr/enetasr_s_pat_idl_act_sds_st", null ),
				( MotionRoles.RoutineWindedEnd, "enet/enetasr/enetasr_s_pat_idl_act_sds_ed", null ),
				( MotionRoles.TalkLean, "enet/enetasr/enetasr_s_pat_idl_cvn_c", null ),
				( MotionRoles.TalkAnswer, "enet/enetasr/enetasr_s_pat_idl_cvn_ans_c", null ),
				( MotionRoles.TalkShort, "enet/enetasr/enetasr_s_pat_idl_cvn_a", null ),
				( MotionRoles.TalkWipe, "enet/enetasr/enetasr_s_pat_idl_cvn_cfn_b", null ),
				( MotionRoles.TalkHand, "enet/enetasr/enetasr_s_pat_idl_cvn_cfn_h", null ),
				( MotionRoles.TalkPoint, "enet/enetasr/enetasr_s_pat_idl_cvn_cfn_f", null ),
				( MotionRoles.TalkGlance, "enet/enetasr/enetasr_s_pat_idl_cvn_cfn_e", null ),
				( MotionRoles.Wave, "enet/enetasr/enetasr_s_pat_grt_a", null ),
				( MotionRoles.SaluteStart, "enet/enetasr/enetasr_s_slt_in_f", null ),
				( MotionRoles.Salute, "enet/enetasr/enetasr_s_slt_lp", null ),
				( MotionRoles.SaluteEnd, "enet/enetasr/enetasr_s_slt_ed", null ),
				// Hit reactions (stage 3d)
				( MotionRoles.HitFrontL, "enet/enetasr/enetasr_s_dm_rd_f_bd_f_f_l", null ),
				( MotionRoles.HitFrontR, "enet/enetasr/enetasr_s_dm_rd_f_bd_f_f_r", null ),
				( MotionRoles.HitBackL, "enet/enetasr/enetasr_s_dm_rd_f_bd_b_f_l", null ),
				( MotionRoles.HitBackR, "enet/enetasr/enetasr_s_dm_rd_f_bd_b_f_r", null ),
				( MotionRoles.HitArmL, "enet/enetasr/enetasr_s_dm_rd_f_aml_l", null ),
				( MotionRoles.HitArmR, "enet/enetasr/enetasr_s_dm_rd_f_amr_r", null ),
				( MotionRoles.HitLegL, "enet/enetasr/enetasr_s_dm_rd_f_lgl_l", null ),
				( MotionRoles.HitLegR, "enet/enetasr/enetasr_s_dm_rd_f_lgr_r", null ),
				( MotionRoles.HitSmall, "enet/enetasr/enetasr_s_dm_rd_b_bd_l", null ),
				( MotionRoles.CrouchHitFront, "enet/enetasr/enetasr_q_dm_rd_f_bd_f_f_l", null ),
				( MotionRoles.CrouchHitBack, "enet/enetasr/enetasr_q_dm_rd_f_bd_b_f_l", null ),
				( MotionRoles.CrouchHitArmL, "enet/enetasr/enetasr_q_dm_rd_f_aml_l", null ),
				( MotionRoles.CrouchHitArmR, "enet/enetasr/enetasr_q_dm_rd_f_amr_r", null ),
				( MotionRoles.CrouchHitLeg, "enet/enetasr/enetasr_q_dm_rd_f_lgl_l", null ),
				( MotionRoles.KnockdownFront, "enet/enetasr/enetasr_s_blow_rdyidl_f_bd_f", null ),
				( MotionRoles.KnockdownBack, "enet/enetasr/enetasr_s_blow_rdyidl_b_bd_b", null ),
				( MotionRoles.Down, "enet/enetasr/enetasr_s_swn_get_up_a", null ),
				( MotionRoles.DownBack, "enet/enetasr/enetasr_s_swn_get_up_b", null ),
				( MotionRoles.GetUp, "enet/enetasr/enetasr_s_swn_get_up_a", null ),
				( MotionRoles.GetUpBack, "enet/enetasr/enetasr_s_swn_get_up_b", null ),
				// A comrade waking him, and being held up
				( MotionRoles.WakeNudge, "enet/enetasr/enetasr_s_trq_ed_near", null ),
				( MotionRoles.Nudged, "enet/enetnon/enetnon_s_trq_ed_near_hit_f", null ),
				( MotionRoles.NudgedBack, "enet/enetnon/enetnon_s_trq_ed_near_hit_b", null ),
				( MotionRoles.WokenUp, "enet/enetnon/enetnon_s_trq_ed_near_wkup_f", null ),
				( MotionRoles.WokenUpBack, "enet/enetnon/enetnon_s_trq_ed_near_wkup_b", null ),
				( MotionRoles.HelpUp, "enet/enetasr/enetasr_s_hdu_ed_c_agy", null ),
				( MotionRoles.HelpUpLying, "enet/enetasr/enetasr_c_hdu_ed_c_agy", null ),
				( MotionRoles.HoldUp, "enet/enetasr/enetasr_s_hdu_st_snk", null ),
				( MotionRoles.HoldUpRise, "enet/enetasr/enetasr_s_hdu_st_a", null ),
				( MotionRoles.HandsUp, "enet/enetasr/enetasr_s_hdu_idl", null ),
				( MotionRoles.HandsLower, "enet/enetasr/enetasr_s_hdu_idl_hed_up", null ),
				( MotionRoles.HandsRaise, "enet/enetasr/enetasr_s_hdu_idl_hed_dwn", null ),
				( MotionRoles.LieDown, "enet/enetasr/enetasr_c_hdu_st", null ),
				( MotionRoles.LieHeld, "enet/enetasr/enetasr_c_hdu_idl", null ),
				( MotionRoles.LieUp, "enet/enetasr/enetasr_c_hdu_ed_c", null ),
				( MotionRoles.LieUpFast, "enet/enetasr/enetasr_c_hdu_ed_d", null ),
				( MotionRoles.HandsDown, "enet/enetasr/enetasr_s_hdu_ed_c", null ),
				( MotionRoles.HandsDownFast, "enet/enetasr/enetasr_s_hdu_ed_d", null ),
				( MotionRoles.Knife, "enet/enetnon/enetnon_s_atk_knife", null ),
				// Rocket launchers and riot shields
				( MotionRoles.RocketSheet, "enet/enetrpg/enetrpg_s_rdy_idl_el_aim_all", null ),
				( MotionRoles.RocketReady, "enet/enetsmg/enetsmg_s_rdy_2_rpg", null ),
				( MotionRoles.RocketReload, "enet/enetrpg/enetrpg_s_rdy_rld", null ),
				( MotionRoles.RocketStow, "enet/enetrpg/enetrpg_s_rdy_2_smg", null ),
				( MotionRoles.ShieldSheet, "enet/enetshd/enetshd_s_rdy_idl_aim", null ),
				( MotionRoles.ShieldOut, "enet/enetshd/enetshd_s_shd_on_st", null ),
				( MotionRoles.ShieldAway, "enet/enetshd/enetshd_s_shd_off_st", null ),
				( MotionRoles.ShieldBash, "enet/enetshd/enetshd_s_atk_a", null ),
				( MotionRoles.ShieldStagger, "enet/enetshd/enetshd_s_sdm_a", null ),
				( MotionRoles.ShieldRecover, "enet/enetshd/enetshd_s_sdm_2s_srdy", null ),
				( MotionRoles.ShieldHit, "enet/enetshd/enetshd_s_dm_rd_f_bd_b_r", null ),
				( MotionRoles.ShieldHitLegL, "enet/enetshd/enetshd_s_dm_rd_f_lgl_l", null ),
				( MotionRoles.ShieldHitLegR, "enet/enetshd/enetshd_s_dm_rd_f_lgr_r", null ),
				// Vehicle crews (stage 6)
				( MotionRoles.SitDrive, "enet/enetvcl/enetvcl_fl_idl", "soldier2/npc_human_common.mtar" ),
				( MotionRoles.SitRide, "enet/enetvcl/enetvcl_fr_idl", null ),
				( MotionRoles.SitTruck, "enet/enetsmt/enetsmt_fl_idl", "soldier2/npc_human_common.mtar" ),
				( MotionRoles.SitWalker, "enet/enetwkg/enetwkg_s_idl", null ),
				( MotionRoles.SitGun, "enet/enetnad/enetnad_s_sit_idl", null ),
				( MotionRoles.SitRearLeft, "enet/enetvcl/enetvcl_bl_idl", null ),
				( MotionRoles.SitRearRight, "enet/enetvcl/enetvcl_br_idl", null ),
				( MotionRoles.SitTruckRide, "enet/enetsmt/enetsmt_fr_idl", null ),
				( MotionRoles.SitHeli, "snap/snaputh/snaputh_q_seat_idl_lp", "player2/player2_resident.mtar" ),
				// At a mounted machine gun and a mortar
				( MotionRoles.ManGun, "enet/enethew/enethew_s_mgn_idl", null ),
				( MotionRoles.ManGunUp, "enet/enethew/enethew_s_mgn_idl_aim_all", null ),
				( MotionRoles.ManGunDown, "enet/enethew/enethew_s_mgn_idl_aim_all", null ),
				( MotionRoles.ManMortar, "enet/enethew/enethew_s_mtr_fre", null ),
				( MotionRoles.ManMortarFire, "enet/enethew/enethew_s_mtr_fre", null ) );
			// The car clips stand on the game's seat point (CNP_ppos_*), 4 in above the mount's seats; the walker's on the
			// walker's own origin, its seat (CNP_ppos_a, 4 in lower) here in its idle, leaning 10 degrees (VEHICLES=1 prints it)
			foreach ( var clip in byName["tpp_soldier"].Clips )
				if ( clip.Role == MotionRoles.SitGun ) clip.SeatAt = GunSeat;
				// (the sheet's second and last frames: up and down, straight ahead)
				else if ( clip.Role == MotionRoles.ManGunUp ) clip.HeldFrame = 1;
				else if ( clip.Role == MotionRoles.ManGunDown ) clip.HeldFrame = 7;
				else if ( clip.Role == MotionRoles.ManMortar ) clip.HeldFrame = 0;
				else if ( clip.Role is MotionRoles.ManGun or MotionRoles.ManMortarFire ) { }
				else if ( clip.Role == MotionRoles.SitWalker ) { clip.SeatAt = new System.Numerics.Vector3( 0f, 1.4318f, -0.3234f ); clip.SeatPitch = 9.98f; }
				else if ( Array.IndexOf( MotionRoles.Seated, clip.Role ) >= 0 )
				{
					clip.SeatAt = new System.Numerics.Vector3( 0f, -0.1016f, 0f );
					// The rear left seat's body sits turned 111 degrees right on its root (the right one's faces ahead, as
					// Snake's both do): turned back, so he faces the way his seat does
					if ( clip.Role == MotionRoles.SitRearLeft ) clip.SeatYaw = 111f;
				}
			// Clips made turned away from who plays them: a man lying across his comrade's way, a comrade facing him
			Turn( "tpp_soldier", 90f, MotionRoles.Nudged, MotionRoles.WokenUp );
			Turn( "tpp_soldier", -90f, MotionRoles.NudgedBack, MotionRoles.WokenUpBack, MotionRoles.HelpUpLying );
			Turn( "tpp_soldier", 180f, MotionRoles.HelpUp );
			Add( "tpp_unarmed", false, HumanRig, null, "player2/player2_resident.mtar",
				"TPP player, no weapon (snapnon): stand and crouch idles, walk, run",
				( MotionRoles.Idle, "snap/snapnon/snapnon_s_idl_l", null ),
				( MotionRoles.Walk, "snap/snapnon/snapnon_s_wk_lp_vr1_l", null ),
				( MotionRoles.Run, "snap/snapnon/snapnon_s_rn_lp_vr1_l", null ),
				( MotionRoles.CrouchIdle, "snap/snapnon/snapnon_q_idl_l", null ) );
			Add( "gz_soldier", true, HumanRig, null, "soldier/SoldierGz_layers.mtar",
				"GZ soldier with an assault rifle (enemasr): patrol idle and walk, run, crouch idle, ready idle; notice, ready walk and look-around for stage 3b; cover idle, reload, radio, grenade throws, point and hold signals for squads; the aim sheet and directional ready walks for aiming and strafing",
				( MotionRoles.Idle, "enem/enemasr/enemasr_s_pat_idl_a", null ),
				( MotionRoles.Walk, "enem/enemasr/enemasr_s_patwlk_f_a", null ),
				( MotionRoles.Run, "enem/enemasr/enemasr_s_run_f_a", null ),
				( MotionRoles.CrouchIdle, "enem/enemasr/enemasr_q_idl_a", null ),
				( MotionRoles.AimIdle, "enem/enemasr/enemasr_s_rdy_idl", null ),
				( MotionRoles.Notice, "enem/enemasr/enemasr_s_ntc_ner_patidl_f", null ),
				( MotionRoles.CautionWalk, "enem/enemasr/enemasr_s_rdywlk_f000", null ),
				( MotionRoles.Check, "enem/enemasr/enemasr_s_rdy_idl", null ),
				// Squads: GZ has only the forward point and the fist hold of the hand signals
				( MotionRoles.CoverIdle, "enem/enemasr/enemasr_q_cov_r_idl_a", null ),
				( MotionRoles.Reload, "enem/enemasr/enemasr_s_rdy_rld_c", null ),
				( MotionRoles.Radio, "enem/enemasr/enemasr_s_rdo_rdy_st", null ),
				( MotionRoles.GrenadeHigh, "enem/enemasr/enemasr_s_thr_gnd_hi_b", null ),
				( MotionRoles.GrenadeLow, "enem/enemasr/enemasr_s_thr_gnd_low_b", null ),
				( MotionRoles.SignalGoF, "enem/enemasr/enemasr_s_sgn_go_f", null ),
				( MotionRoles.SignalStop, "enem/enemasr/enemasr_s_sgn_stp_f_st", null ),
				( MotionRoles.SignalStopEnd, "enem/enemasr/enemasr_s_sgn_stp_f_ed", null ),
				( MotionRoles.AimSheet, "enem/enemasr/enemasr_s_rdy_idl_w_aim_all", null ),
				( MotionRoles.CautionWalkB, "enem/enemasr/enemasr_s_rdywlk_b180", null ),
				( MotionRoles.CautionWalkL, "enem/enemasr/enemasr_s_rdywlk_l090_b", null ),
				( MotionRoles.CautionWalkR, "enem/enemasr/enemasr_s_rdywlk_r090_f", null ),
				( MotionRoles.CautionWalkFL, "enem/enemasr/enemasr_s_rdywlk_l045", null ),
				( MotionRoles.CautionWalkFR, "enem/enemasr/enemasr_s_rdywlk_r045", null ),
				( MotionRoles.CautionWalkBL, "enem/enemasr/enemasr_s_rdywlk_l135", null ),
				( MotionRoles.CautionWalkBR, "enem/enemasr/enemasr_s_rdywlk_r135_f", null ),
				// Hit reactions (stage 3d)
				( MotionRoles.HitFrontL, "enem/enemasr/enemasr_s_dm_rd_f_bd_f_f_l", null ),
				( MotionRoles.HitFrontR, "enem/enemasr/enemasr_s_dm_rd_f_bd_f_f_r", null ),
				( MotionRoles.HitBackL, "enem/enemasr/enemasr_s_dm_rd_f_bd_b_f_l", null ),
				( MotionRoles.HitBackR, "enem/enemasr/enemasr_s_dm_rd_f_bd_b_f_r", null ),
				( MotionRoles.HitArmL, "enem/enemasr/enemasr_s_dm_rd_f_aml_l", null ),
				( MotionRoles.HitArmR, "enem/enemasr/enemasr_s_dm_rd_f_amr_r", null ),
				( MotionRoles.HitLegL, "enem/enemasr/enemasr_s_dm_rd_f_lgl_l", null ),
				( MotionRoles.HitLegR, "enem/enemasr/enemasr_s_dm_rd_f_lgr_r", null ),
				( MotionRoles.HitSmall, "enem/enemasr/enemasr_s_dm_rd_b_bd_l", null ),
				( MotionRoles.CrouchHitFront, "enem/enemasr/enemasr_q_dm_rd_f_bd_f_f_l", null ),
				( MotionRoles.CrouchHitBack, "enem/enemasr/enemasr_q_dm_rd_f_bd_b_f_l", null ),
				( MotionRoles.CrouchHitArmL, "enem/enemasr/enemasr_q_dm_rd_f_aml_l", null ),
				( MotionRoles.CrouchHitArmR, "enem/enemasr/enemasr_q_dm_rd_f_amr_r", null ),
				( MotionRoles.CrouchHitLeg, "enem/enemasr/enemasr_q_dm_rd_f_lgl_l", null ),
				( MotionRoles.KnockdownFront, "enem/enemasr/enemasr_s_blow_rdyidl_f_bd_f", null ),
				( MotionRoles.KnockdownBack, "enem/enemasr/enemasr_s_blow_rdyidl_b_bd_b", null ),
				( MotionRoles.Down, "enem/enemasr/enemasr_s_swn_get_up_a", null ),
				( MotionRoles.DownBack, "enem/enemasr/enemasr_s_swn_get_up_b", null ),
				( MotionRoles.GetUp, "enem/enemasr/enemasr_s_swn_get_up_a", null ),
				( MotionRoles.GetUpBack, "enem/enemasr/enemasr_s_swn_get_up_b", null ),
				// A comrade waking him, and being held up
				( MotionRoles.WakeNudge, "enem/enemasr/enemasr_s_trq_ed_near", null ),
				( MotionRoles.WokenUp, "enem/enemnon/enemnon_s_trq_ed_near_awake_f", null ),
				( MotionRoles.WokenUpBack, "enem/enemnon/enemnon_s_trq_ed_near_awake_b", null ),
				( MotionRoles.HelpUp, "enem/enemasr/enemasr_s_hdu_ed_c_agy", null ),
				( MotionRoles.HelpUpLying, "enem/enemasr/enemasr_c_hdu_ed_c_agy", null ),
				( MotionRoles.HoldUp, "enem/enemasr/enemasr_s_hdu_st", null ),
				( MotionRoles.HandsUp, "enem/enemasr/enemasr_s_hdu_idl", null ),
				( MotionRoles.HandsLower, "enem/enemasr/enemasr_s_hdu_idl_hed_up", null ),
				( MotionRoles.HandsRaise, "enem/enemasr/enemasr_s_hdu_idl_hed_dwn", null ),
				( MotionRoles.LieDown, "enem/enemasr/enemasr_c_hdu_st", null ),
				( MotionRoles.LieHeld, "enem/enemasr/enemasr_c_hdu_idl", null ),
				( MotionRoles.LieUp, "enem/enemasr/enemasr_c_hdu_ed_c", null ),
				( MotionRoles.LieUpFast, "enem/enemasr/enemasr_c_hdu_ed_d", null ),
				( MotionRoles.HandsDown, "enem/enemasr/enemasr_s_hdu_ed_c", null ),
				( MotionRoles.HandsDownFast, "enem/enemasr/enemasr_s_hdu_ed_d", null ),
				( MotionRoles.SitGun, "enem/enemnad/enemnad_s_sit_idl", null ) );
			foreach ( var clip in byName["gz_soldier"].Clips ) if ( clip.Role == MotionRoles.SitGun ) clip.SeatAt = GunSeat;
			Turn( "gz_soldier", 180f, MotionRoles.HelpUp );
			Turn( "gz_soldier", -90f, MotionRoles.HelpUpLying );
			// Close combat, both halves
			AddMoves( "tpp_soldier", player: false, groundZeroes: false, "soldier2/Soldier_common.mtar" );
			AddMoves( "gz_soldier", player: false, groundZeroes: true, "soldier/SoldierGz_layers.mtar" );
			// Lying where the fall left him: his get-up's first frame, held
			foreach ( var soldier in new[] { "tpp_soldier", "gz_soldier" } )
				foreach ( var clip in byName[soldier].Clips )
					if ( clip.Role is MotionRoles.Down or MotionRoles.DownBack ) clip.HeldFrame = 0;
			Add( "gz_unarmed", true, HumanRig, null, "player/TppGzPlayer_layers.mtar",
				"GZ player, no weapon (snapnon): stand and crouch idles, walk, run",
				( MotionRoles.Idle, "snap/snapnon/snapnon_s_idl_l", null ),
				( MotionRoles.Walk, "snap/snapnon/snapnon_s_wk_lp_vr1_l", null ),
				( MotionRoles.Run, "snap/snapnon/snapnon_s_rn_lp_vr1_l", null ),
				( MotionRoles.CrouchIdle, "snap/snapnon/snapnon_q_idl_l", null ) );

			// The player's moveset (the player graph, player.ag): the same clip names in both games but for a few the other
			// game lacks (Ground Zeroes' prone idle and its moves in and out are the right-foot ones, its ready crawl is
			// snaprdy's, it has no dive from a fall); The Phantom Pain keeps its jumps in an archive of their own
			Add( "tpp_player", false, HumanRig, null, "player2/player2_resident.mtar",
				"TPP player moveset (snapnon, snaprdy, snapasr, snapdiv; jumps from player2_jump; snapbox from player2_cbox, snapcig from player2_timecigarette): the player graph",
				PlayerClips( false ) );
			Add( "gz_player", true, HumanRig, null, "player/TppGzPlayer_layers.mtar",
				"GZ player moveset (snapnon, snaprdy, snapdiv): the player graph",
				PlayerClips( true ) );
			AddMoves( "tpp_player", player: true, groundZeroes: false, "player2/player2_resident.mtar" );
			AddMoves( "gz_player", player: true, groundZeroes: true, "player/TppGzPlayer_layers.mtar" );
			foreach ( var set in new[] { "tpp_player", "gz_player" } )
				foreach ( var clip in byName[set].Clips )
				{
					// (the one clip he has there shakes with the gun)
					if ( clip.Role == PlayerRoles.SeatManGun ) clip.HeldFrame = 0;
					if ( PlayerRoles.SeatAt( clip.Role ) is { } seat ) { clip.SeatAt = seat.At; clip.SeatPitch = seat.Pitch; clip.SeatSteady = seat.Steady; }
				}

			// Named people's own idle and walk, from the archives their .fox2 pairs them with; the rest from the unarmed set
			Add( "tpp_ocelot", false, HumanRig, "tpp_unarmed", "ocelot2/Ocelot2_layers.mtar", "Ocelot's own idle and walk (TppHostage2Parameter)",
				( MotionRoles.Idle, "oce0/oce0/oce0_s_idl_a", null ),
				( MotionRoles.Walk, "oce0/oce0/oce0_s_wlk_a", null ) );
			Add( "tpp_quiet", false, HumanRig, "tpp_unarmed", "buddyquiet2/BuddyQuiet2_layers.mtar", "Quiet's own idle and walk (buddy Quiet)",
				( MotionRoles.Idle, "qui0/qui0non/qui0non_s_idl_l_a", null ),
				( MotionRoles.Walk, "qui0/qui0non/qui0non_s_wlk_fst", null ) );
			Add( "tpp_skullface", false, HumanRig, "tpp_unarmed", "skullface2/SkullFace2_layers.mtar", "Skull Face's own idle",
				( MotionRoles.Idle, "wsp0/wsp0/wsp0_s_idl_a", null ) );
			Add( "tpp_volgin", false, HumanRig, "tpp_unarmed", "volgin2/Volgin2_layers.mtar", "Volgin's own idle and walk (TppVolgin2Parameter)",
				( MotionRoles.Idle, "vol0/vol0non/vol0non_s_idl_lp", null ),
				( MotionRoles.Walk, "vol0/vol0non/vol0non_s_wlk_f_a", null ) );
			Add( "tpp_liquid", false, HumanRig, "tpp_unarmed", "liquid2/Liquid2_layers.mtar", "Eli's own idle and walk (TppLiquid2Parameter)",
				( MotionRoles.Idle, "lqd0/lqd0/lqd0_non_s_idl_l", null ),
				( MotionRoles.Walk, "lqd0/lqd0/lqd0_non_s_nom_wk_lp", null ) );
			Add( "tpp_mantis", false, HumanRig, "tpp_unarmed", "mantis2/Mantis2_layers.mtar", "Psycho Mantis floating idle and move (TppHostage2Parameter)",
				( MotionRoles.Idle, "mnts/mnts/mnts_s_idl_lp", null ),
				( MotionRoles.Walk, "mnts/mnts/mnts_move_lp", null ) );
			Add( "tpp_parasite", false, HumanRig, "tpp_unarmed", "parasite/Parasite2_layers.mtar", "The Skulls' idle, walk and dash (TppParasite2Parameter)",
				( MotionRoles.Idle, "wmu0/wmu0/wmu0_s_idl_a", null ),
				( MotionRoles.Walk, "wmu0/wmu0/wmu0_s_pat_wlk_fst_lp_1", null ),
				( MotionRoles.Run, "wmu0/wmu0/wmu0_s_dsh_a", null ) );

			Add( "tpp_skullsniper", false, HumanRig, "tpp_unarmed", "bossquiet2/BossQuiet2_layers.mtar", "The Skulls' sniper (wmu1, TppBossQuiet2Parameter): own idle and walk",
				( MotionRoles.Idle, "wmu1/wmu1/wmu1_s_idl_l", null ),
				( MotionRoles.Walk, "wmu1/wmu1/wmu1_s_wk_lp", null ) );

			// Animals, each from the archive the game pairs with its .parts; besides the idle and gaits, what they do as NPCs
			// (AnimalRoles, AnimalProfiles)
			Add( "tpp_dog", false, RigFolder + "tpp_dog.frig", null, "wolf/Wolf_layers.mtar",
				"Wolves, jackals, wild dogs (TppWolfParameter: wlf0, cns0); clips named jckl",
				( MotionRoles.Idle, "jckl/jckl/jckl_s_idl_c", null ),
				( MotionRoles.Walk, "jckl/jckl/jckl_s_wlk_fst_lp", null ),
				( MotionRoles.Run, "jckl/jckl/jckl_s_dsh_mid_lp", null ),
				( AnimalRoles.Fidget, "jckl/jckl/jckl_s_idl_act_d", null ),
				( AnimalRoles.GrazeStart, "jckl/jckl/jckl_s_idl_act_d_snf_st", null ),
				( AnimalRoles.Graze, "jckl/jckl/jckl_s_idl_act_d_snf_lp", null ),
				( AnimalRoles.GrazeEnd, "jckl/jckl/jckl_s_idl_act_d_snf_ed", null ),
				( AnimalRoles.TurnLeft, "jckl/jckl/jckl_s_trn_090_l", null ),
				( AnimalRoles.TurnBack, "jckl/jckl/jckl_s_trn_180_r", null ),
				( AnimalRoles.ThreatStart, "jckl/jckl/jckl_s_ttg_st", null ),
				( AnimalRoles.Threat, "jckl/jckl/jckl_s_ttg_lp", null ),
				( AnimalRoles.ThreatEnd, "jckl/jckl/jckl_s_ttg_ed", null ),
				( AnimalRoles.Attack, "jckl/jckl/jckl_s_atk_st_f", null ),
				( AnimalRoles.Maul, "jckl/jckl/jckl_s_atk_lp", null ),
				( AnimalRoles.MaulEnd, "jckl/jckl/jckl_s_atk_fnh", null ),
				( AnimalRoles.Hit, "jckl/jckl/jckl_s_dam_sml_f", null ) );
			Add( "tpp_ddog", false, RigFolder + "tpp_ddog.frig", null, "buddydog2/BuddyDog2_layers.mtar",
				"D-Dog as a buddy (buddy_dog2_common.fpk); clips named wolf",
				( MotionRoles.Idle, "wolf/wolf/wolf_s_idl_c", null ),
				( MotionRoles.Walk, "wolf/wolf/wolf_s_wlk_fst_lp", "buddydog2/BuddyDog2_sub0_layers.mtar" ),
				( MotionRoles.Run, "wolf/wolf/wolf_s_dsh_mid_lp", null ),
				( AnimalRoles.Fidget, "wolf/wolf/wolf_s_idl_act_a", null ),
				( AnimalRoles.Fidget2, "wolf/wolf/wolf_s_hwl", null ),
				( AnimalRoles.GrazeStart, "wolf/wolf/wolf_s_idl_act_d_snf_st", null ),
				( AnimalRoles.Graze, "wolf/wolf/wolf_s_idl_act_d_snf_lp", null ),
				( AnimalRoles.GrazeEnd, "wolf/wolf/wolf_s_idl_act_d_snf_ed", null ),
				( AnimalRoles.TurnLeft, "wolf/wolf/wolf_s_trn_090_l", null ),
				( AnimalRoles.Threat, "wolf/wolf/wolf_s_ttg_lp", null ),
				( AnimalRoles.Bark, "wolf/wolf/wolf_s_bark_a_fix", null ),
				( AnimalRoles.Attack, "wolf/wolf/wolf_s_atk_st_f", null ),
				( AnimalRoles.Maul, "wolf/wolf/wolf_s_atk_std_lp", null ),
				( AnimalRoles.MaulEnd, "wolf/wolf/wolf_s_atk_std_ed", null ),
				( AnimalRoles.Hit, "wolf/wolf/wolf_s_dam_sml_f", null ) );
			Add( "tpp_puppy", false, RigFolder + "tpp_ddog.frig", null, "buddypuppy/BuddyPuppy_layers.mtar",
				"D-Dog as a puppy (TppBuddyPuppyParameter; its pack holds ddg1_main0_low)",
				( MotionRoles.Idle, "wolf/wolfppy/wolfppy_s_idl", null ),
				( MotionRoles.Walk, "wolf/wolfppy/wolfppy_s_wlk_slw", null ),
				( MotionRoles.Run, "wolf/wolfppy/wolfppy_s_run_slw", null ),
				( AnimalRoles.GrazeStart, "wolf/wolfppy/wolfppy_s_idl_act_snf_st", null ),
				( AnimalRoles.Graze, "wolf/wolfppy/wolfppy_s_idl_act_snf_lp", null ),
				( AnimalRoles.GrazeEnd, "wolf/wolfppy/wolfppy_s_idl_act_snf_ed", null ),
				( AnimalRoles.TurnLeft, "wolf/wolfppy/wolfppy_s_trn_090_l", null ),
				( AnimalRoles.TurnBack, "wolf/wolfppy/wolfppy_s_trn_180_r", null ),
				( AnimalRoles.Bark, "wolf/wolfppy/wolfppy_s_bark_a", null ),
				( AnimalRoles.Hit, "wolf/wolfppy/wolfppy_s_dam_sml_f", null ) );
			Add( "tpp_horse", false, RigFolder + "tpp_horse.frig", null, "horse2/TppHorse2_layers.mtar",
				"D-Horse and horses (buddy_horse2_common.fpk); clips named adsn",
				( MotionRoles.Idle, "adsn/adsn/adsn_idl", null ),
				( MotionRoles.Walk, "adsn/adsn/adsn_wlk_0trnlp_l_lp", null ),
				( MotionRoles.Run, "adsn/adsn/adsn_gllp_lp", null ),
				( AnimalRoles.Fidget, "adsn/adsn/adsn_idl_2", null ),
				( AnimalRoles.Fidget2, "adsn/adsn/adsn_idl_3", null ),
				( AnimalRoles.Startle, "adsn/adsn/adsn_whiii", null ) );
			// D-Horse ridden (VehicleCatalog.Horses names it outright): its gaits and turns, rearing, dung, the jump, its fall
			Add( "tpp_dhorse", false, RigFolder + "tpp_horse.frig", null, "horse2/TppHorse2_layers.mtar",
				"D-Horse ridden (stage 6 vehicles)",
				( HorseRoles.Idle, "adsn/adsn/adsn_idl", null ),
				( HorseRoles.Idle2, "adsn/adsn/adsn_idl_2", null ),
				( HorseRoles.Idle3, "adsn/adsn/adsn_idl_3", null ),
				( HorseRoles.Walk, "adsn/adsn/adsn_wlk_0trnlp_l_lp", null ),
				( HorseRoles.WalkBack, "adsn/adsn/adsn_wlk_back_lp", null ),
				( HorseRoles.TurnLeft, "adsn/adsn/adsn_wlk_120trnlp_l_lp", null ),
				( HorseRoles.TurnRight, "adsn/adsn/adsn_wlk_120trnlp_r_lp", null ),
				( HorseRoles.Trot, "adsn/adsn/adsn_trot_lp", null ),
				( HorseRoles.TrotLeft, "adsn/adsn/adsn_trot_trnb_l", null ),
				( HorseRoles.TrotRight, "adsn/adsn/adsn_trot_trnb_r", null ),
				( HorseRoles.Canter, "adsn/adsn/adsn_canter_lp", null ),
				( HorseRoles.CanterLeft, "adsn/adsn/adsn_canter_trnb_l", null ),
				( HorseRoles.CanterRight, "adsn/adsn/adsn_canter_trnb_r", null ),
				( HorseRoles.Gallop, "adsn/adsn/adsn_gllp_lp", null ),
				( HorseRoles.GallopLeft, "adsn/adsn/adsn_gllp_trnb_l", null ),
				( HorseRoles.GallopRight, "adsn/adsn/adsn_gllp_trnb_r", null ),
				( HorseRoles.Rear, "adsn/adsn/adsn_whiii", null ),
				( HorseRoles.Dung, "adsn/adsn/adsn_dung_st", null ),
				( HorseRoles.Jump, "adsn/adsn/adsn_gllp_jmp1m", null ),
				( HorseRoles.Fall, "adsn/adsn/adsn_dam_ded_st", null ),
				( HorseRoles.Down, "adsn/adsn/adsn_dam_ded_lp", null ) );
			Add( "tpp_bear", false, RigFolder + "tpp_bear.frig", null, "bear/Bear_layers.mtar",
				"Bear (TppBearParameter: ber0), on all fours",
				( MotionRoles.Idle, "ber0/ber0/ber0_q_idl", null ),
				( MotionRoles.Walk, "ber0/ber0/ber0_q_wlk_lp", null ),
				( MotionRoles.Run, "ber0/ber0/ber0_q_run_lp", null ),
				( AnimalRoles.Fidget, "ber0/ber0/ber0_q_idl_a", null ),
				( AnimalRoles.TurnLeft, "ber0/ber0/ber0_q_trn_l90", null ),
				( AnimalRoles.TurnBack, "ber0/ber0/ber0_q_trn_b180", null ),
				( AnimalRoles.ThreatStart, "ber0/ber0/ber0_q2s", null ),
				( AnimalRoles.Threat, "ber0/ber0/ber0_s_idl", null ),
				( AnimalRoles.ThreatEnd, "ber0/ber0/ber0_s2q", null ),
				( AnimalRoles.Attack, "ber0/ber0/ber0_q_atk_a", null ),
				( AnimalRoles.Attack2, "ber0/ber0/ber0_q_atk_b", null ),
				( AnimalRoles.Attack3, "ber0/ber0/ber0_q_run_ed_atk", null ),
				( AnimalRoles.Hit, "ber0/ber0/ber0_q_dam", null ) );
			Add( "tpp_goat", false, RigFolder + "tpp_goat.frig", null, "goat/Goat_layers.mtar",
				"Goats and sheep (TppAnimalParameter: got0, got1); clips named bor0",
				( MotionRoles.Idle, "bor0/bor0/bor0_s_idl", null ),
				( MotionRoles.Walk, "bor0/bor0/bor0_s_wlk", null ),
				( MotionRoles.Run, "bor0/bor0/bor0_s_run", null ),
				( AnimalRoles.Fidget, "bor0/bor0/bor0_s_idl_b", null ),
				( AnimalRoles.Fidget2, "bor0/bor0/bor0_s_idl_c", null ),
				( AnimalRoles.GrazeStart, "bor0/bor0/bor0_s_idl_eat_st", null ),
				( AnimalRoles.Graze, "bor0/bor0/bor0_s_idl_eat_lp", null ),
				( AnimalRoles.GrazeEnd, "bor0/bor0/bor0_s_idl_eat_ed", null ),
				( AnimalRoles.TurnLeft, "bor0/bor0/bor0_s_trn_l90", null ),
				( AnimalRoles.TurnBack, "bor0/bor0/bor0_s_trn_b180", null ),
				( AnimalRoles.Startle, "bor0/bor0/bor0_s_dah_st", null ),
				( AnimalRoles.Hit, "bor0/bor0/bor0_s_dam", null ) );
			Add( "tpp_zebra", false, RigFolder + "tpp_zebra.frig", null, "zebra/Zebra_layers.mtar",
				"Zebras, donkeys, okapi, wild horses (TppAnimalParameter: equ0...); clips named dnk0",
				( MotionRoles.Idle, "dnk0/dnk0/dnk0_idl", null ),
				( MotionRoles.Walk, "dnk0/dnk0/dnk0_wlk_lp", null ),
				( MotionRoles.Run, "dnk0/dnk0/dnk0_gllp_lp", null ),
				( AnimalRoles.Fidget, "dnk0/dnk0/dnk0_idl_a", null ),
				( AnimalRoles.Fidget2, "dnk0/dnk0/dnk0_idl_c", null ),
				( AnimalRoles.GrazeStart, "dnk0/dnk0/dnk0_s_idl_eat_st", null ),
				( AnimalRoles.Graze, "dnk0/dnk0/dnk0_s_idl_eat_lp", null ),
				( AnimalRoles.GrazeEnd, "dnk0/dnk0/dnk0_s_idl_eat_ed", null ),
				( AnimalRoles.TurnLeft, "dnk0/dnk0/dnk0_s_trn_l90", null ),
				( AnimalRoles.TurnBack, "dnk0/dnk0/dnk0_s_trn_b180", null ),
				( AnimalRoles.Hit, "dnk0/dnk0/dnk0_dam_f", null ) );
			// No rig: each clip names the bones it drives (SkeletonRig)
			Add( "tpp_rat", false, null, null, "rat/TppRat_layers.mtar",
				"Rats and other small critters (TppRat2Parameter: rat2, san0 on Mother Base's animal platform, apk0, hgh0, hgh1)",
				( MotionRoles.Idle, "rat0/rat0/rat0_idl", null ),
				( MotionRoles.Walk, "rat0/rat0/rat0_wlk_lp", null ),
				( MotionRoles.Run, "rat0/rat0/rat0_run_lp", null ),
				( AnimalRoles.Fidget, "rat0/rat0/rat0_idl_b", null ),
				( AnimalRoles.Hit, "rat0/rat0/rat0_dam", null ) );
			Add( "tpp_raven", false, null, null, "raven/TppRaven_layers.mtar",
				"Ravens and small birds (TppBirdParameter2: rvn0, mbd0, hnb0)",
				( MotionRoles.Idle, "rvn0/rvn0/rvn0_idl", null ),
				( MotionRoles.Fly, "rvn0/rvn0/rvn0_fly_lp", null ),
				( AnimalRoles.Fidget, "rvn0/rvn0/rvn0_idl_a", null ),
				( AnimalRoles.Fidget2, "rvn0/rvn0/rvn0_idl_b", null ),
				( AnimalRoles.FlyFast, "rvn0/rvn0/rvn0_fly_lp_a", null ),
				( AnimalRoles.Hover, "rvn0/rvn0/rvn0_hovering", null ),
				( AnimalRoles.TakeOff, "rvn0/rvn0/rvn0_fly_st", null ),
				( AnimalRoles.Land, "rvn0/rvn0/rvn0_fly_ed", null ) );
			Add( "tpp_eagle", false, null, null, "eagle/Eagle_layers.mtar",
				"Eagles and vultures (TppBirdParameter2: mbd1, mte0, vlt0, vlt1); clips named vlt0",
				( MotionRoles.Idle, "vlt0/vlt0/vlt0_idl", null ),
				( MotionRoles.Fly, "vlt0/vlt0/vlt0_fly_lp", null ),
				( AnimalRoles.Fidget, "vlt0/vlt0/vlt0_idl_a", null ),
				( AnimalRoles.Fidget2, "vlt0/vlt0/vlt0_idl_c", null ),
				( AnimalRoles.FlyFast, "vlt0/vlt0/vlt0_fly_lp_a", null ),
				( AnimalRoles.TakeOff, "vlt0/vlt0/vlt0_fly_st", null ),
				( AnimalRoles.Land, "vlt0/vlt0/vlt0_fly_ed", null ) );
			Add( "tpp_stork", false, null, null, "stork/Stork_layers.mtar",
				"Storks (TppBirdParameter2: stk0)",
				( MotionRoles.Idle, "stk0/stk0/stk0_idl", null ),
				( MotionRoles.Fly, "stk0/stk0/stk0_fly_lp", null ),
				( AnimalRoles.Fidget, "stk0/stk0/stk0_idl_a", null ),
				( AnimalRoles.Fidget2, "stk0/stk0/stk0_idl_b", null ),
				( AnimalRoles.FlyFast, "stk0/stk0/stk0_fly_lp_a", null ),
				( AnimalRoles.TakeOff, "stk0/stk0/stk0_fly_st", null ),
				( AnimalRoles.Land, "stk0/stk0/stk0_fly_ed", null ) );
			Add( "gz_rat", true, null, null, "rat/TppRat_layers.mtar", "Rats (GZ)",
				( MotionRoles.Idle, "rat0/rat0/rat0_idl", null ),
				( MotionRoles.Walk, "rat0/rat0/rat0_wlk_lp", null ),
				( MotionRoles.Run, "rat0/rat0/rat0_run_lp", null ) );
			Add( "gz_raven", true, null, null, "raven/TppRaven_layers.mtar", "Ravens (GZ)",
				( MotionRoles.Idle, "rvn0/rvn0/rvn0_idl", null ),
				( MotionRoles.Walk, "rvn0/rvn0/rvn0_wlk_lp", null ),
				( MotionRoles.Fly, "rvn0/rvn0/rvn0_fly_lp", null ) );

			// The Walker Gear and D-Walker (stage 6): the enemy's TppCommonWalkerGear2 and the buddy's TppWalkerGear2 share it
			Add( "tpp_walkergear", false, RigFolder + "tpp_walkergear.frig", null, "walkergear2/walkergear2_layers.mtar",
				"Walker Gear and D-Walker (mgm1_main0_def; TppWalkerGear2Parameter); clips named wkrg",
				( WalkerRoles.Idle, "wkrg/wkrg/wkrg_s_idl_lp", null ),
				( WalkerRoles.Walk, "wkrg/wkrg/wkrg_s_rdywlk_f000", null ),
				( WalkerRoles.WalkBack, "wkrg/wkrg/wkrg_s_rdywlk_b180", null ),
				( WalkerRoles.WalkLeft, "wkrg/wkrg/wkrg_s_rdywlk_l090", null ),
				( WalkerRoles.WalkRight, "wkrg/wkrg/wkrg_s_rdywlk_r090", null ),
				( WalkerRoles.Run, "wkrg/wkrg/wkrg_s_rdyrun_f000", null ),
				( WalkerRoles.RunBack, "wkrg/wkrg/wkrg_s_rdyrun_b180", null ),
				( WalkerRoles.RunLeft, "wkrg/wkrg/wkrg_s_rdyrun_l090", null ),
				( WalkerRoles.RunRight, "wkrg/wkrg/wkrg_s_rdyrun_r090", null ),
				( WalkerRoles.WalkFL, "wkrg/wkrg/wkrg_s_rdywlk_l045", null ),
				( WalkerRoles.WalkFR, "wkrg/wkrg/wkrg_s_rdywlk_r045", null ),
				( WalkerRoles.WalkBL, "wkrg/wkrg/wkrg_s_rdywlk_l135", null ),
				( WalkerRoles.WalkBR, "wkrg/wkrg/wkrg_s_rdywlk_r135", null ),
				( WalkerRoles.RunFL, "wkrg/wkrg/wkrg_s_rdyrun_l045", null ),
				( WalkerRoles.RunFR, "wkrg/wkrg/wkrg_s_rdyrun_r045", null ),
				( WalkerRoles.RunBL, "wkrg/wkrg/wkrg_s_rdyrun_l135", null ),
				( WalkerRoles.RunBR, "wkrg/wkrg/wkrg_s_rdyrun_r135", null ),
				( WalkerRoles.Roll, "wkrg/wkrg/wkrg_s_rol_mov_lp", null ),
				( WalkerRoles.RollFast, "wkrg/wkrg/wkrg_s_rol_mov_high_lp", null ),
				( WalkerRoles.RollIdle, "wkrg/wkrg/wkrg_s_rol_idl_lp", null ) );

			AddSurvive();
		}

		/// <summary>Shagohod's drive loop: frames of its rampage run (#5) from the start up to the frame the loop comes back from.</summary>
		public static readonly (int Start, int End) ShagohodDrive = (609, 705);

		const string SsdMtar = "/Assets/ssd/motion/mtar/", SsdBodies = "/Assets/ssd/motion/SI_game/fani/bodies/", SsdRigFolder = "/Assets/ssd/rig/frig/";

		/// <summary>
		/// Metal Gear Survive's own sets. Each archive is the one the game pairs with the character (SsdKaijuParameter,
		/// SsdNpcParameter, SsdCrewParameter, the npc_parts_*_normal.fpk packs, NpcHumanCommon.fpk for the wanderers).
		/// Clip names come from the same community dictionary where it has them (the player, the wanderers, the kaiju's
		/// s10035 clips, The Phantom Pain's soldier); Survive's .gani paths sit under both /Assets/ssd/ and /Assets/tpp/, so
		/// each is written in full. The dictionary names almost none of the creature, machine and crew clips: those are
		/// given by stored hash ("0x..."), picked by their loop flag, root travel and how much their bones move, and checked
		/// by posing them (POSE=1). No set ends in "_soldier" (that makes an MGSV soldier) or uses the Notice role.
		/// Metal Gear RAY has no set: none of its 18 clips is flagged to loop and each ends 99 to 138 degrees from its start.
		/// </summary>
		static void AddSurvive()
		{
			const FoxGame ssd = FoxGame.Survive;
			Add( "ssd_unarmed", ssd, SsdHumanRig, null, SsdMtar + "player/SsdPlayer_layers.mtar",
				"Survive player, no weapon (snapnon): stand and crouch idles, walk, run, weapon-ready idle; survivors, player outfits, Miller",
				( MotionRoles.Idle, SsdBodies + "snap/snapnon/snapnon_s_idl_l", null ),
				( MotionRoles.Walk, SsdBodies + "snap/snapnon/snapnon_s_wk_lp_vr1_l", null ),
				( MotionRoles.Run, SsdBodies + "snap/snapnon/snapnon_s_rn_lp_vr1_l", null ),
				( MotionRoles.CrouchIdle, SsdBodies + "snap/snapnon/snapnon_q_idl_l", null ),
				( MotionRoles.AimIdle, Bodies + "snap/snaprdy/snaprdy_s_fre0_idl_0", null ) );
			Add( "ssd_rifle", ssd, HumanRig, null, Mtar + "soldier2/Soldier_layers.mtar",
				"Soldiers with an assault rifle (enetasr) from Survive's copy of The Phantom Pain's Soldier_layers (c20005): patrol idle and walk, run, crouched and standing ready idles",
				( MotionRoles.Idle, "enet/enetasr/enetasr_s_pat_idl_a", null ),
				( MotionRoles.Walk, "enet/enetasr/enetasr_s_patwlk_f", null ),
				( MotionRoles.Run, "enet/enetasr/enetasr_s_run_f_a", null ),
				( MotionRoles.CrouchIdle, "enet/enetasr/enetasr_q_rdy_idl", null ),
				( MotionRoles.AimIdle, "enet/enetasr/enetasr_s_rdy_idl", null ) );
			Add( "ssd_crew", ssd, HumanRig, null, SsdMtar + "crew/Crew_layers.mtar",
				"Base-camp crew and story characters (SsdCrewParameter); unnamed clips: standing idle #38, walk #16 (1.6 m/s), run #159 (3.4 m/s)",
				( MotionRoles.Idle, "0xfc509e37b491d84c", null ),
				( MotionRoles.Walk, "0xfc5051158d3c7824", null ),
				( MotionRoles.Run, "0xfc528b18f866062e", null ) );

			// Wanderers: the game picks the archive by wanderer type (the SsdZombie* track pools); Shell is the one on ZombieShell_layers
			Add( "ssd_wanderer", ssd, HumanRig, null, SsdMtar + "zombie/Zombie_layers.mtar",
				"Wanderers (enetzmb): idle, shuffle (0.5 m/s), run (2.5 m/s), the livelier standing sway (idl_non_b) as the look-around at a spot",
				( MotionRoles.Idle, "enet/enetzmb/enetzmb_s_idl_non_a", null ),
				( MotionRoles.Walk, "enet/enetzmb/enetzmb_s_wlk_non_a", null ),
				( MotionRoles.Run, "enet/enetzmb/enetzmb_s_run_non_a", null ),
				( MotionRoles.Check, "enet/enetzmb/enetzmb_s_idl_non_b", null ),
				// Stage 3c attacks, each from the idle's hunched stance (frames at 60 fps, hit frames from the clips' own
				// motion events and posed renders): the quick overhead swipe (#462, 56 f), the charging blow (atk_blw_b,
				// 2.6 m), the long charging blow (atk_blw_a, 5.1 m: the Dasher's), the grabbing lunge (atk_st_f) and the
				// grab hold loop (atk_lp)
				( MotionRoles.Attack, "0xfc53bd834f02782e", null ),
				( MotionRoles.Attack2, "enet/enetzmb/enetzmb_s_atk_blw_b", null ),
				( MotionRoles.Lunge, "enet/enetzmb/enetzmb_s_atk_blw_a", null ),
				( MotionRoles.Grab, SsdBodies + "enet/enetzmb/enetzmb_s_atk_st_f", null ),
				( MotionRoles.GrabHold, "enet/enetzmb/enetzmb_s_atk_lp", null ),
				// Out of a wormhole: the tumbles in the air (#61, #433) and their landings (#63, #415), found by posing
				( MotionRoles.Tumble, "0xfc507ec1409a2bb2", null ), ( MotionRoles.TumbleLand, "0xfc5082a8bb9c8090", null ),
				( MotionRoles.Tumble2, "0xfc538ad6a1beb2f7", null ), ( MotionRoles.Tumble2Land, "0xfc537543219230c6", null ) );
			Add( "ssd_dasher", ssd, HumanRig, "ssd_wanderer", SsdMtar + "zombie/Zombie_layers.mtar",
				"Dasher: the wanderer's idle, walk and look-around, the Skulls' sprint (wmu0, 8.5 m/s) as its run",
				( MotionRoles.Run, "wmu0/wmu0/wmu0_s_dsh_spr_a", null ) );
			Add( "ssd_shell", ssd, HumanRig, null, SsdMtar + "zombieShell/ZombieShell_layers.mtar",
				"Shell wanderers and the infected Seth (ZombieShell_layers): wanderer idle and run, Volgin's heavy walk (vol0non); the armour's extension bones stay at rest",
				( MotionRoles.Idle, "enet/enetzmb/enetzmb_s_idl_non_a", null ),
				( MotionRoles.Walk, "vol0/vol0non/vol0non_s_wlk_f_a", null ),
				( MotionRoles.Run, "enet/enetzmb/enetzmb_s_run_non_a", null ),
				// Stage 3c: the wanderer's swipe (#444 here), and the Shell's own: the low sideways crystal sweep (#356) and
				// the jump into a two-armed crystal slam (#440)
				( MotionRoles.Attack, "0xfc53bd834f02782e", null ),
				( MotionRoles.Attack2, "0xfc5331d5e6da5c35", null ),
				( MotionRoles.Slam, "0xfc53b8f64144b1e8", null ),
				( MotionRoles.Tumble, "0xfc507ec1409a2bb2", null ), ( MotionRoles.TumbleLand, "0xfc5082a8bb9c8090", null ),
				( MotionRoles.Tumble2, "0xfc538ad6a1beb2f7", null ), ( MotionRoles.Tumble2Land, "0xfc537543219230c6", null ) );
			// The slam alone was made at the Shell's own size (its feet reach 1.22 m from the hips; the rest 0.80 to 0.84)
			byName["ssd_shell"].Clips.Find( c => c.Role == MotionRoles.Slam ).OwnSize = true;
			Add( "ssd_bomber", ssd, HumanRig, "ssd_wanderer", SsdMtar + "zombie/Zombie_layers.mtar",
				"Bomber: the wanderer's clips, and its head-and-sac slam (#341, 420 f) as its own; the sac's extension bones (ZombieBomExtended) stay at rest",
				( MotionRoles.Slam, "0xfc53072c7f41c01b", null ) );

			// Bosses, creatures and machines, each on its own rig
			Add( "ssd_kaiju", ssd, SsdRigFolder + "ssd_kaiju.frig", null, SsdMtar + "kaiju/Kaiju_layers.mtar",
				"Lord of Dust (SsdKaijuParameter: Kaiju_layers plus Kaiju_10035): idle #2, walk #3 (unnamed, 1.9 m/s)",
				// Kaiju_layers' own standing loop, not the s10035 event idle (kij0eve_s_idle1_lp): that one rears the
				// front up 7 m and swings the back 11 m aside, so the segments of the chain (CharacterChains) can't meet
				( MotionRoles.Idle, "0xfc50b971593ce2f8", null ),
				( MotionRoles.Walk, "0xfc513d77d1ea8fad", null ) );
			Add( "ssd_gluttony", ssd, SsdRigFolder + "ssd_gluttony.frig", null, SsdMtar + "gluttony/Gluttony_layers.mtar",
				"Gluttony (npc_parts_gluttony_normal.fpk); unnamed: idle #12, walk #16 (2.3 m/s), run #29 (2.8 m/s)",
				( MotionRoles.Idle, "0xfc50ce6a7f5f49f4", null ),
				( MotionRoles.Walk, "0xfc51250888f80b2b", null ),
				( MotionRoles.Run, "0xfc51c26a63e0b99c", null ),
				// Stage 3c: the lunging bite (#37) and the tail sweep (#6)
				( MotionRoles.Attack, "0xfc5281ddf31965d2", null ),
				( MotionRoles.Attack2, "0xfc50488c3fd12798", null ) );
			Add( "ssd_aerial", ssd, SsdRigFolder + "ssd_aerial.frig", null, SsdMtar + "aerial/Aerial_layers.mtar",
				"Aerial (npc_parts_aerial_normal.fpk); unnamed: calm hover #20 as idle, busier hover #5 as fly (no loop travels); baked as stored (it flies)",
				( MotionRoles.Idle, "0xfc519e14a4fed693", null ),
				( MotionRoles.Fly, "0xfc50929cd70078c6", null ),
				( MotionRoles.Attack, "0xfc5240e27c91c87a", null ) ); // stage 3c: the tentacle pierce (#30)
			Add( "ssd_mimic", ssd, SsdRigFolder + "ssd_mimic.frig", null, SsdMtar + "mimic/Mimic_layers.mtar",
				"Mimic (npc_parts_mimic_normal.fpk); unnamed: standing loop #30 as idle, walk #29 (0.75 m/s); buried lure #3, out #4 + #21, back under #27 + #10, ground grab #16",
				( MotionRoles.Idle, "0xfc5398954c8e758a", null ),
				( MotionRoles.Walk, "0xfc536ff55f16647d", null ),
				// Stage 3c, out of the ground: the tail stab (#8, 69 f: rears, whips the tail over its back at f22-24 and
				// stabs it into the floor 0.5-1.2 m in front at f26-30, pulling it out by f60) and the 6 m leap (#2)
				( MotionRoles.Attack, "0xfc5126e9a72e71b9", null ),
				( MotionRoles.Lunge, "0xfc50190b8ddf3e1b", null ),
				// Buried, baked under the floor as stored (posed offline, 60 fps): the lure loop (#3, 600 f: the body upright
				// under the floor, the leafy top at it and the stalks 0.86 m above; #7 is the same pose), bursting out (#4,
				// 40 f: flips up out of the hole onto its legs, the tail still in it; #21, 34 f: pulls the tail out), and
				// back under (#27, 150 f: from the standing idle head first down until nothing shows; #10, 52 f: the lure
				// pushes up from there into the lure loop's pose)
				( MotionRoles.Lure, "0xfc50556e80a9d837", null ),
				( MotionRoles.Emerge, "0xfc50a89ad7566c08", null ),
				( MotionRoles.EmergeEnd, "0xfc525399711ba8ed", null ),
				( MotionRoles.Bury, "0xfc5326ef358e156f", null ),
				( MotionRoles.LureUp, "0xfc513a8a285666b1", null ),
				// The grab from under the floor (#16, 25 f): from the lure pose a tendril shoots along the floor from the
				// hole, out 0.9 m at f20, 1.9 m at f22 and 2.2 m at f24 (its end, held while it holds on); baked as stored.
				// Lifted out of the ground it would stand the body upright on its tail
				( MotionRoles.GroundGrab, "0xfc51cb3cb851cf7f", null ) );
			Add( "ssd_spider", ssd, SsdRigFolder + "ssd_spider.frig", null, SsdMtar + "spider/Spider_layers.mtar",
				"Spider (SsdNpcParameter); unnamed: idle #24, walk #23 and run #42 (3 m/s)",
				( MotionRoles.Idle, "0xfc51ff9a54311ca5", null ),
				( MotionRoles.Walk, "0xfc51ff8e9d7d82f4", null ),
				( MotionRoles.Run, "0xfc53e6088e28ccf4", null ),
				// Stage 3c: rearing up and slamming both front legs down (#39), the scuttling pounce (#41)
				( MotionRoles.Attack, "0xfc5399b091e41359", null ),
				( MotionRoles.Lunge, "0xfc53bc6d6431808b", null ) );
			Add( "ssd_gekkou", ssd, SsdRigFolder + "ssd_gekkou.frig", null, SsdMtar + "zombie/Gecko_layers.mtar",
				"Gecko (npc_parts_gecko_normal.fpk); unnamed: idle #57, walk #15 (1.9 m/s), run #18 (4.3 m/s)",
				( MotionRoles.Idle, "0xfc524fe38542105d", null ),
				( MotionRoles.Walk, "0xfc50ac6a2c0a482b", null ),
				( MotionRoles.Run, "0xfc50cb30b480b871", null ),
				// Stage 3c: the kick (#0) and its mirror (#68), the crouched charge (#79, 7.3 m)
				( MotionRoles.Attack, "0xfc500ce39a21759e", null ),
				( MotionRoles.Attack2, "0xfc52f2d3d3b72ac1", null ),
				( MotionRoles.Lunge, "0xfc5325e1a2196cb1", null ) );
			Add( "ssd_sirencamera", ssd, SsdRigFolder + "ssd_sirencamera.frig", null, SsdMtar + "sirencamera/SirenCamera_layers.mtar",
				"Siren camera (SsdNpcParameter); unnamed: idle #1, unfold #0, wing-beat hover #12; baked as stored (it flies: the flyer holds it up)",
				( MotionRoles.Idle, "0xfc50c997dc5192c6", null ),
				// Stage 3c: unfolding when it spots someone (#0), then the wing-beat hover (#12) while it watches them
				( MotionRoles.Alarm, "0xfc506b5f172a36aa", null ),
				( MotionRoles.Fly, "0xfc539f0577564656", null ) );
			Add( "ssd_rex", ssd, SsdRigFolder + "ssd_rex.frig", null, SsdMtar + "destroyer/Rex_layers.mtar",
				"Metal Gear REX (npc_parts_rex_normal.fpk); unnamed #5, its only loop (a held stance)",
				( MotionRoles.Idle, "0xfc53ba811cb1e73a", null ),
				// Its attacks (ours: in Survive it is a summon on the player's side), each from and back to the idle stance:
				// the crouched sweep (#1, 240 f) for the laser, the two rear-ups (#3, 240 f; #4, 250 f) for missile volleys
				( MotionRoles.Attack, "0xfc50d1bfd4748628", null ),
				( MotionRoles.Attack2, "0xfc51ed772d02c52e", null ),
				( MotionRoles.Attack3, "0xfc5294b7a93776dc", null ) );
			// RAY: Ray_layers holds three summon moves, six copies of each (18 clips). None loops: arrival #0 (230 f: drops in
			// and settles crouched), the roar #2 (1060 f: from about the arrival's end pose it rears up roaring, then turns
			// its head 50 deg left (f180-240), back (f495-540) and 40 deg right (f780-825), ending with the head right and
			// the arms folded), departure #4 (jumps 55 m up). Its idle is the arrival's last frame, held
			Add( "ssd_ray", ssd, SsdRigFolder + "ssd_ray.frig", null, SsdMtar + "destroyer/Ray_layers.mtar",
				"Metal Gear RAY (npc_parts_ray_normal.fpk); unnamed: the settled last frame of arrival #0 held as idle (it stands, no attacks)",
				( MotionRoles.Idle, "0xfc502698ed993667", null ) );
			byName["ssd_ray"].Clips[0].HeldFrame = MotionClipRef.LastFrame;
			// Shagohod: six summon clips, none a drive cycle. The idle is #3, its only loop (launcher raised, parts spinning);
			// the drive is a stretch of the rampage run #5 (frames 609-705: the screws turning at speed, launcher down,
			// the two ends 6 cm apart), looped; the attack clip is the launcher raise #0 (from down to the idle's raised
			// pose), played as a taunt. Every clip turns the root 65 to 125 degrees right of the model's front: turned back
			Add( "ssd_shagohod", ssd, SsdRigFolder + "ssd_shagohod.frig", null, SsdMtar + "destroyer/Shagohod_layers.mtar",
				"Shagohod (npc_parts_shagohod_normal.fpk); unnamed: idle #3 (its only loop), drive = #5 frames 609-705 looped, launcher raise #0 as a taunt",
				( MotionRoles.Idle, "0xfc51fca90883209c", null ),
				( MotionRoles.Run, "0xfc538a56fb129af4", null ),
				( MotionRoles.Attack, "0xfc500b919a634463", null ) );
			foreach ( var clip in byName["ssd_shagohod"].Clips ) clip.FaceForward = true;
			byName["ssd_shagohod"].Clips[1].RangeStart = ShagohodDrive.Start;
			byName["ssd_shagohod"].Clips[1].RangeEnd = ShagohodDrive.End;
		}

		/// <summary>Sets for one model, by the start of its file name (checked before codes and rigs).</summary>
		static readonly Dictionary<string, string> ByModelPrefix = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			// Each pairing below is the game's own (.fox2 entities pairing the model's .parts with an .mtar)
			["ddg1"] = "puppy", ["san0"] = "rat", ["apk0"] = "rat", ["hgh0"] = "rat", ["hgh1"] = "rat", ["mbd0"] = "raven",
			["hnb0"] = "raven", ["mbd1"] = "eagle", ["mte0"] = "eagle", ["wmu1"] = "skullsniper",
		};

		/// <summary>Sets by character code (the folder under /Assets/tpp/chara/).</summary>
		static readonly Dictionary<string, string> ByCode = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["rat"] = "rat", ["rvn"] = "raven", ["vlt"] = "eagle", ["stk"] = "stork",
			["oce"] = "ocelot", ["qui"] = "quiet", ["wsp"] = "skullface", ["vol"] = "volgin", ["lqd"] = "liquid", ["mnt"] = "mantis",
			["wmu"] = "parasite",
			// People whose .parts name no rig but whose skeleton is human (Huey)
			["hyu"] = "unarmed",
		};

		/// <summary>Sets by rig file name (without folder and extension); "human_finger" is split by group.</summary>
		static readonly Dictionary<string, string> ByRig = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["tpp_dog"] = "dog", ["tpp_ddog"] = "ddog", ["tpp_horse"] = "horse", ["tpp_bear"] = "bear", ["tpp_goat"] = "goat",
			["tpp_zebra"] = "zebra", ["tpp_walkergear"] = "walkergear",
		};

		/// <summary>
		/// Survive's sets by model code (the stem up to its first "_", e.g. "zmb4", "npc18"), checked first; the code with
		/// its digits removed ("zmb", "npc") is the fallback. "zmb1" is matched whole, not as a prefix of zmb10 to zmb12.
		/// </summary>
		static readonly Dictionary<string, string> SurviveByModel = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			// Wanderers by type: Shell (zmb1 and the infected Seth's mbs2 / mbs3), Dasher and Bomber; every other zmb is a plain wanderer
			["zmb1"] = "shell", ["mbs2"] = "shell", ["mbs3"] = "shell", ["zmb5"] = "dasher", ["zmb2"] = "bomber", ["zmb"] = "wanderer",
			// Base-camp crew and the story characters who live there (story Seth is mbs0)
			["npc"] = "crew", ["boy"] = "crew", ["eng"] = "crew", ["mbs"] = "crew", ["mlt"] = "crew", ["nrs"] = "crew", ["plc"] = "crew",
			// The Soviet soldier and the Diamond Dogs staff hold a rifle pose
			["svs"] = "rifle", ["dds"] = "rifle",
		};

		/// <summary>Survive's creature, boss and machine sets by rig file name.</summary>
		static readonly Dictionary<string, string> SurviveByRig = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["ssd_kaiju"] = "kaiju", ["ssd_gluttony"] = "gluttony", ["ssd_aerial"] = "aerial", ["ssd_mimic"] = "mimic",
			["ssd_spider"] = "spider", ["ssd_gekkou"] = "gekkou", ["ssd_sirencamera"] = "sirencamera", ["ssd_rex"] = "rex",
			["ssd_shagohod"] = "shagohod", ["ssd_ray"] = "ray",
		};

		/// <summary>Survive's own set key for a character (<see cref="SurviveByModel"/>, <see cref="SurviveByRig"/>), or null.</summary>
		static string SurviveKey( CharacterRecipe recipe, string model )
		{
			int bar = model.IndexOf( '_' );
			string code = bar > 0 ? model.Substring( 0, bar ) : model;
			if ( SurviveByModel.TryGetValue( code, out var key ) ) return key;
			if ( SurviveByModel.TryGetValue( code.TrimEnd( '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' ), out key ) ) return key;
			return recipe.Rig != null && SurviveByRig.TryGetValue( SoldierTables.Stem( recipe.Rig ), out key ) ? key : null;
		}

		/// <summary>Groups whose people get the armed soldier set; all other people get the unarmed set.</summary>
		static readonly HashSet<string> SoldierGroups = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { "Soldiers", "Mother Base staff" };

		/// <summary>The set called <paramref name="name"/> (e.g. "tpp_dog"), or null.</summary>
		public static MotionSet Find( string name ) => name != null && byName.TryGetValue( name, out var set ) ? set : null;

		/// <summary>
		/// The set for a character, or null when none is known (some birds, the whale, Sahelanthropus' mech...). Picked by
		/// the main model's name (<see cref="ByModelPrefix"/>), then its character code, then the recipe's rig; people on
		/// the human rig get the soldier set when they are in <see cref="SoldierGroups"/>, the unarmed set otherwise. A set
		/// missing in the other game falls back to its game's unarmed set for people and to nothing for animals.
		/// </summary>
		public static MotionSet SetFor( CharacterRecipe recipe, bool groundZeroes ) => SetFor( recipe, groundZeroes ? FoxGame.Gz : FoxGame.Tpp );

		/// <summary>
		/// <see cref="SetFor(CharacterRecipe, bool)"/> for any game. Survive looks for its own "ssd_" set first, by model
		/// code or creature rig (<see cref="SurviveKey"/>) and then by the same tables as the others; failing that it takes
		/// The Phantom Pain's set only when Survive ships its archives (<see cref="SharedWithSurvive"/>: animals), and gives
		/// people its own unarmed set (it ships none of The Phantom Pain's people archives).
		/// </summary>
		public static MotionSet SetFor( CharacterRecipe recipe, FoxGame foxGame )
		{
			if ( recipe == null || recipe.Models.Count == 0 ) return null;
			bool groundZeroes = foxGame == FoxGame.Gz;
			string game = Prefix( foxGame );
			string model = SoldierTables.Stem( recipe.Models[0] ) ?? "";
			string code = SoldierTables.CharaFolder( recipe.Models[0] ) ?? ( model.Length >= 3 ? model.Substring( 0, 3 ) : model );

			if ( foxGame == FoxGame.Survive && SurviveKey( recipe, model ) is string own && Find( game + own ) is MotionSet ownSet ) return ownSet;

			string key = null;
			if ( model.Length >= 4 && ByModelPrefix.TryGetValue( model.Substring( 0, 4 ), out var byModel ) ) key = byModel;
			else if ( ByCode.TryGetValue( code, out var byCode ) ) key = byCode;
			else if ( recipe.Rig != null && ByRig.TryGetValue( SoldierTables.Stem( recipe.Rig ), out var byRig ) ) key = byRig;
			else if ( recipe.Rig != null && ( recipe.Rig.Equals( HumanRig, StringComparison.OrdinalIgnoreCase ) || recipe.Rig.Equals( SsdHumanRig, StringComparison.OrdinalIgnoreCase ) ) )
				key = recipe.Group != null && SoldierGroups.Contains( recipe.Group ) ? "soldier" : "unarmed";
			if ( key == null ) return null;

			var set = Find( game + key );
			if ( set != null ) return set;

			// A person's own set exists only in TPP: fall back to the common human set
			var tpp = Find( "tpp_" + key );
			if ( foxGame == FoxGame.Survive )
			{
				// Survive ships most of The Phantom Pain's animal archives but none of its people's: those animals keep
				// its set, people get Survive's own unarmed set
				if ( tpp == null ) return null;
				return SharedWithSurvive.Contains( tpp.Name ) ? tpp : IsHuman( tpp ) ? Find( game + "unarmed" ) : null;
			}
			return tpp != null && tpp.Rig == HumanRig ? Find( game + "unarmed" ) : null;
		}

		/// <summary>
		/// The clips to bake for a character, idle first (<see cref="MotionRoles.Order"/>), with the roles its set leaves
		/// out taken from the set's <see cref="MotionSet.Base"/>. Empty when no set is known.
		/// </summary>
		public static List<MotionClipRef> ClipsFor( CharacterRecipe recipe, bool groundZeroes ) => Resolve( SetFor( recipe, groundZeroes ) );

		/// <summary><see cref="ClipsFor(CharacterRecipe, bool)"/> for any game.</summary>
		public static List<MotionClipRef> ClipsFor( CharacterRecipe recipe, FoxGame game ) => Resolve( SetFor( recipe, game ) );

		/// <summary>"tpp_", "gz_" or "ssd_": the start of a game's set names.</summary>
		public static string Prefix( FoxGame game ) => game == FoxGame.Gz ? "gz_" : game == FoxGame.Survive ? "ssd_" : "tpp_";

		/// <summary>
		/// The sets a game's characters can get: its own, plus for Survive The Phantom Pain's animal sets (its people sets
		/// read archives Survive doesn't ship).
		/// </summary>
		public static IEnumerable<MotionSet> SetsFor( FoxGame game )
		{
			foreach ( var set in sets )
				if ( set.Game == game || ( game == FoxGame.Survive && SharedWithSurvive.Contains( set.Name ) ) ) yield return set;
		}

		/// <summary>
		/// The Phantom Pain's sets whose rig and archives Survive ships at the same /Assets/tpp/ paths (MOTIONCAT=1
		/// GAME=survive): its animals but D-Dog, the puppy and the horse. Survive's copies of the animals use them.
		/// </summary>
		static readonly HashSet<string> SharedWithSurvive = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
		{
			"tpp_dog", "tpp_bear", "tpp_goat", "tpp_zebra", "tpp_rat", "tpp_raven", "tpp_eagle", "tpp_stork",
		};

		/// <summary>
		/// People's own sets, made for the one person who plays them (<see cref="MotionSet.OwnSize"/>). Not the Skulls'
		/// tpp_parasite: its clips are the normal Skull's (wmu0), which the armoured one (wmu3, 20 % bigger) plays too.
		/// </summary>
		static readonly HashSet<string> OwnSizeSets = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
		{
			"tpp_ocelot", "tpp_quiet", "tpp_skullface", "tpp_volgin", "tpp_liquid", "tpp_mantis", "tpp_skullsniper",
		};

		static bool IsHumanRig( string rig ) => rig != null && ( rig.Equals( HumanRig, StringComparison.OrdinalIgnoreCase ) || rig.Equals( SsdHumanRig, StringComparison.OrdinalIgnoreCase ) );

		/// <summary>A set for people (on a human rig itself or through its base).</summary>
		static bool IsHuman( MotionSet set ) => IsHumanRig( set.Rig ?? Find( set.Base )?.Rig );

		/// <summary>True for a set people play (a human rig's), false for animals, machines and no set at all.</summary>
		public static bool ForPeople( MotionSet set ) => set != null && IsHuman( set );

		/// <summary>A set's clips plus its base set's for the roles it doesn't fill, idle first.</summary>
		public static List<MotionClipRef> Resolve( MotionSet set )
		{
			var clips = new List<MotionClipRef>();
			var roles = new HashSet<string>();
			for ( int depth = 0; set != null && depth < 4; depth++, set = Find( set.Base ) )
				foreach ( var clip in set.Clips )
					if ( roles.Add( clip.Role ) ) clips.Add( clip );
			clips.Sort( ( a, b ) => Rank( a.Role ).CompareTo( Rank( b.Role ) ) );
			return clips;
		}

		static int Rank( string role )
		{
			int i = Array.IndexOf( MotionRoles.Order, role );
			return i < 0 ? MotionRoles.Order.Length : i;
		}

		/// <summary>Every distinct archive the catalogue uses for a game, for preloading or checks.</summary>
		public static IEnumerable<string> Archives( bool groundZeroes ) => Archives( groundZeroes ? FoxGame.Gz : FoxGame.Tpp );

		/// <summary>Every distinct archive the sets a game can use read (<see cref="SetsFor"/>).</summary>
		public static IEnumerable<string> Archives( FoxGame game )
		{
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var set in SetsFor( game ) )
				foreach ( var clip in set.Clips )
					if ( seen.Add( clip.Mtar ) ) yield return clip.Mtar;
		}

		/// <summary>
		/// A .frig's rig unit and segment counts (header: 8-byte name, version 102, unit count, segment count). An .mtar
		/// made for the rig has the same counts. False when the data isn't a .frig.
		/// </summary>
		public static bool ReadRigCounts( ReadOnlySpan<byte> frig, out int units, out int segments )
		{
			units = segments = 0;
			if ( frig.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian( frig.Slice( 8, 4 ) ) != 102 ) return false;
			units = (int)BinaryPrimitives.ReadUInt32LittleEndian( frig.Slice( 12, 4 ) );
			segments = (int)BinaryPrimitives.ReadUInt32LittleEndian( frig.Slice( 16, 4 ) );
			return true;
		}

		/// <summary>Clips of a set baked turned to the left by <paramref name="degrees"/> about the character's origin.</summary>
		static void Turn( string set, float degrees, params string[] roles )
		{
			foreach ( var clip in byName[set].Clips )
				if ( Array.IndexOf( roles, clip.Role ) >= 0 ) { clip.SeatAt = System.Numerics.Vector3.Zero; clip.SeatYaw = degrees; }
		}

		static void Add( string name, bool groundZeroes, string rig, string baseSet, string mtar, string description,
			params (string Role, string Clip, string Mtar)[] clips )
			=> Add( name, groundZeroes ? FoxGame.Gz : FoxGame.Tpp, rig, baseSet, mtar, description, clips );

		/// <summary>
		/// An archive or clip given from "/Assets/" is taken as it is (Survive's live under /Assets/ssd/), and so is a stored
		/// clip hash (<see cref="MotionClipRef.IsHash"/>); else under The Phantom Pain's folders.
		/// </summary>
		static string Under( string folder, string path ) => path.StartsWith( "/Assets/", StringComparison.Ordinal ) || MotionClipRef.IsHash( path ) ? path : folder + path;

		/// <summary>
		/// The player set's clips (<see cref="PlayerRoles"/>) for a game: every name checked against the game's archive
		/// (MOTIONCAT=1 decodes them all; the names are mtar_dictionary.txt's).
		/// </summary>
		static (string Role, string Clip, string Mtar)[] PlayerClips( bool groundZeroes )
		{
			const string Non = "snap/snapnon/snapnon_", Rdy = "snap/snaprdy/snaprdy_", Asr = "snap/snapasr/snapasr_", Div = "snap/snapdiv/snapdiv_", Hg = "snap/snaphg01/snaphg01_";
			string jumps = groundZeroes ? null : "player2/player2_jump.mtar";
			// Ground Zeroes has the prone idle and the moves in and out of it from standing on the right foot only
			string foot = groundZeroes ? "r" : "l";
			string prone = groundZeroes ? "c_fre_pose_25" : "c_fre_pose_35";
			var clips = new List<(string, string, string)>
			{
				( PlayerRoles.Idle, Non + "s_idl_l", null ),
				( PlayerRoles.Walk, Non + "s_wk_lp_vr1_l", null ),
				( PlayerRoles.Run, Non + "s_rn_lp_vr1_l", null ),
				( PlayerRoles.Dash, Non + "s_dh_lp", null ),
				( PlayerRoles.DashStop, Non + "s_dh_ed_l", null ),
				( PlayerRoles.CrouchIdle, Non + "q_idl_l", null ),
				( PlayerRoles.CrouchWalk, Non + "q_wk_lp_l", null ),
				( PlayerRoles.CrouchRun, Non + "q_rn_lp_l", null ),
				( PlayerRoles.ProneIdle, Non + "c_idl_" + foot, null ),
				( PlayerRoles.Crawl, Non + "c_fst_lp_r", null ),
				( PlayerRoles.StandToCrouch, Non + "q_idl_s2q_l", null ),
				( PlayerRoles.CrouchToStand, Non + "q_idl_q2s_l", null ),
				( PlayerRoles.CrouchToProne, Non + "c_idl_q2c_l", null ),
				( PlayerRoles.ProneToCrouch, Non + "c_idl_c2q_l", null ),
				( PlayerRoles.StandToProne, Non + "c_idl_s2c_" + foot, null ),
				( PlayerRoles.ProneToStand, Non + "c_idl_c2s_" + foot, null ),
				( PlayerRoles.Dive, Div + "s_rn_f", null ),
				( PlayerRoles.RollLeft, Rdy + "c_roll_l_lp", null ),
				( PlayerRoles.RollRight, Rdy + "c_roll_r_lp", null ),
				( PlayerRoles.Jump, Non + "s_rn_jmp_st_100_r", null ),
				( PlayerRoles.JumpAir, Non + "s_rn_jmp_100_r", jumps ),
				( PlayerRoles.Fall, Non + "s_fal_lp_l", null ),
				( PlayerRoles.Land, Non + "s_rn_jmp_lnd_100_l", jumps ),
				( PlayerRoles.LandRun, Non + "s_rn_jmp_rn_100_l", jumps ),
				( PlayerRoles.ReadyIdle, Rdy + "s_fre0_idl_0", null ),
				( PlayerRoles.CrouchReadyIdle, Rdy + "q_fre0_idl_0", null ),
				( PlayerRoles.ProneReadyIdle, Rdy + "c_fre0_idl_0", null ),
				( PlayerRoles.AimStand, Asr + "s_fre_pose_25", null ),
				( PlayerRoles.AimCrouch, Asr + "q_fre_pose_25", null ),
				( PlayerRoles.HandgunAimStand, Hg + "s_fre_pose_25", null ),
				( PlayerRoles.HandgunAimCrouch, Hg + "q_fre_pose_25", null ),
				( PlayerRoles.HandgunReadyIdle, Hg + "s_fre0_ed", null ),
				( PlayerRoles.HandgunCrouchReadyIdle, Hg + "q_fre0_wal_idl_0_p", null ),
				// The prone sheets: each game ships one of the two (The Phantom Pain the _35, Ground Zeroes the _25)
				( PlayerRoles.AimProne, Asr + prone, null ),
				( PlayerRoles.HandgunAimProne, Hg + prone, null ),
			};
			if ( !groundZeroes ) clips.Add( ( PlayerRoles.DiveFall, Div + "s_f_fall", null ) );
			// Each kind's hold, the classes' lowered wall poses, the missile's sheets, the throw's poses (PlayerHolds): The
			// Phantom Pain keeps the holds in each receiver's archive, Ground Zeroes all in its player archive (its holds are
			// the one-frame _idl_p poses; it has no machine gun or shield)
			const string Thr = "snap/snapthr/snapthr_", Ms = "snap/snapms02/snapms02_";
			string Rcvr( string family ) => groundZeroes ? null : $"player2/Receiver/pl_rcvr_{family}.mtar";
			clips.AddRange( new (string, string, string)[]
			{
				( PlayerRoles.HoldOf( PlayerHolds.Rifle ), groundZeroes ? "snap/snapar00/snapar00_aw0_s_fre0_idl_0_p" : "snap/snapar00/snapar00_aw1_s_fre", Rcvr( "ar00" ) ),
				( PlayerRoles.HoldOf( PlayerHolds.Smg ), groundZeroes ? "snap/snapsm00/snapsm00_aw0_s_fre0_idl_p" : "snap/snapsm01/snapsm01_s_fre", Rcvr( "sm01" ) ),
				( PlayerRoles.HoldOf( PlayerHolds.Shotgun ), groundZeroes ? "snap/snapsg01/snapsg01_s_fre0_idl_p" : "snap/snapsg01/snapsg01_s_fre1", Rcvr( "sg01" ) ),
				( PlayerRoles.HoldOf( PlayerHolds.Missile ), Ms + ( groundZeroes ? "s_fre0_idl_p" : "s_fre" ), Rcvr( "ms02" ) ),
				( PlayerRoles.HoldOf( PlayerHolds.Handgun ), groundZeroes ? Hg + "s_fre0_idl_0_p" : Hg + "s_fre1", Rcvr( "hg01" ) ),
				( PlayerRoles.HoldOf( PlayerHolds.Throw ), Thr + "s_set_idl", null ),
				( PlayerRoles.WallAsr, Asr + "q_fre0_wal_idl_0_p", null ),
				( PlayerRoles.WallMissile, Ms + "q_fre0_wal_idl_0_p", Rcvr( "ms00" ) ),
				( PlayerRoles.MissileAimStand, Ms + "s_fre_pose_25", Rcvr( "ms02" ) ),
				( PlayerRoles.MissileAimCrouch, Ms + "q_fre_pose_25", Rcvr( "ms00" ) ),
				( PlayerRoles.ThrowAim, Thr + "s_fre_idl", null ),
				( PlayerRoles.ThrowProne, Thr + "c_set_st_0_p", null ),
				( PlayerRoles.ThrowProneAim, Thr + "c_fre_idl", null ),
			} );
			if ( !groundZeroes )
				clips.AddRange( new (string, string, string)[]
				{
					( PlayerRoles.HoldOf( PlayerHolds.Machinegun ), "snap/snapmg01/snapmg01_s_fre", Rcvr( "mg01" ) ),
					// (only its first frame is the guard: over the clip he ducks)
					( PlayerRoles.HoldOf( PlayerHolds.Shield ), "snap/snapsd/snapsd_s_gurd", "player2/OtherEquips/pl_eqp_shield.mtar" ),
				} );
			// Seats: Snake's own in The Phantom Pain's vehicles; the AA gun's in both games
			const string Vehicle = "player2/player2_vehicle.mtar", Horse = "player2/player2_horse.mtar";
			clips.Add( ( PlayerRoles.SeatGun, "snap/snapnad0/snapnad0_s_rde_idl", groundZeroes ? null : "player2/player2_gimmick.mtar" ) );
			if ( !groundZeroes )
				clips.AddRange( new (string, string, string)[]
				{
					( PlayerRoles.SeatManGun, "snap/snaphw01/snaphw01_s_rdy_fre", null ),
					( PlayerRoles.SeatManGunFire, "snap/snaphw01/snaphw01_s_rdy_fre", null ),
					( PlayerRoles.SeatMortar, "snap/snaphw00/snaphw00_s_idl", "player2/player2_gimmick.mtar" ),
					( PlayerRoles.SeatMortarFire, "snap/snaphw00/snaphw00_s_fre", "player2/player2_gimmick.mtar" ),
					( PlayerRoles.SeatDrive, "snap/snapplv/snapplv_s_dve_lp", null ),
					( PlayerRoles.SeatRide, "snap/snapplv/snapplv_s_rde_sid_sit_lp", Vehicle ),
					( PlayerRoles.SeatRearLeft, "snap/snapplv/snapplv_s_rde_rear_sit_lp_l", Vehicle ),
					( PlayerRoles.SeatRearRight, "snap/snapplv/snapplv_s_rde_rear_sit_lp_r", Vehicle ),
					( PlayerRoles.SeatTruck, "snap/snapnmt/snapnmt_s_dve_lp_p", Vehicle ),
					( PlayerRoles.SeatWalker, "enet/enetwkg/enetwkg_s_idl", null ),
					( PlayerRoles.SeatWalkerWalk, "enet/enetwkg/enetwkg_s_walk_lp", Vehicle ),
					( PlayerRoles.SeatWalkerRun, "enet/enetwkg/enetwkg_s_run_lp", Vehicle ),
					( PlayerRoles.SeatWalkerRollIdle, "enet/enetwkg/enetwkg_s_rol_idl_lp", Vehicle ),
					( PlayerRoles.SeatWalkerRoll, "enet/enetwkg/enetwkg_s_rol_mov_lp", Vehicle ),
					( PlayerRoles.SeatWalkerRollFast, "enet/enetwkg/enetwkg_s_rol_mov_high_lp", Vehicle ),
					( PlayerRoles.SeatHeli, "snap/snaputh/snaputh_q_seat_idl_lp", null ),
					( PlayerRoles.SeatHorse, "snak/snakadsn/snakadsn_idl", null ),
					( PlayerRoles.SeatHorseWalk, "snak/snakadsn/snakadsn_wlk_0trnlp_l_lp", Horse ),
					( PlayerRoles.SeatHorseTrot, "snak/snakadsn/snakadsn_trot_lp", Horse ),
					( PlayerRoles.SeatHorseCanter, "snak/snakadsn/snakadsn_canter_lp", Horse ),
					( PlayerRoles.SeatHorseGallop, "snak/snakadsn/snakadsn_gllp_idl", Horse ),
				} );
			// The cardboard box and the Phantom Cigar: The Phantom Pain only (Ground Zeroes' player archive has no snapbox or
			// snapcig clip; MOTION=1 MOTION_NAMES with their names finds none)
			if ( !groundZeroes )
			{
				const string Box = "snap/snapbox/snapbox_", Cig = "snap/snapcig/snapcig_", CardBox = "player2/player2_cbox.mtar", TimeCig = "player2/player2_timecigarette.mtar";
				clips.AddRange( new (string, string, string)[]
				{
					( PlayerRoles.BoxIdle, Box + "s_idl", CardBox ),
					( PlayerRoles.BoxWalk, Box + "s_wk_lp", CardBox ),
					( PlayerRoles.BoxRun, Box + "s_rn_lp", CardBox ),
					( PlayerRoles.BoxCrouchIdle, Box + "q_idl", null ),
					( PlayerRoles.BoxCrouchWalk, Box + "q_wk_lp", CardBox ),
					( PlayerRoles.BoxCrouchRun, Box + "q_rn_lp", CardBox ),
					( PlayerRoles.BoxProneIdle, Box + "c_idl", CardBox ),
					( PlayerRoles.BoxCrawl, Box + "c_lp", CardBox ),
					( PlayerRoles.BoxStandToCrouch, Box + "s_2q", CardBox ),
					( PlayerRoles.BoxCrouchToStand, Box + "q_2s", CardBox ),
					( PlayerRoles.BoxCrouchToProne, Box + "q_2c", CardBox ),
					( PlayerRoles.BoxProneToCrouch, Box + "2c_q", CardBox ),
					( PlayerRoles.BoxIn, Box + "q_st", null ),
					( PlayerRoles.BoxOut, Box + "q_ed", CardBox ),
					( PlayerRoles.BoxDive, Box + "s_div_st", CardBox ),
					( PlayerRoles.BoxDiveSlide, Box + "s_div_lp", CardBox ),
					( PlayerRoles.BoxDiveLand, Box + "s_div_ed", CardBox ),
					( PlayerRoles.BoxCrouchDive, Box + "q_div", CardBox ),
					( PlayerRoles.BoxProneDive, Box + "c_div", CardBox ),
					( PlayerRoles.BoxPopOut, Box + "s_fre_st", CardBox ),
					( PlayerRoles.BoxCrouchPopOut, Box + "q_fre_st", CardBox ),
					( PlayerRoles.BoxSmokeStart, Box + "q_smk_st", CardBox ),
					( PlayerRoles.BoxSmoke, Box + "q_smk_lp", CardBox ),
					( PlayerRoles.BoxSmokeEnd, Box + "q_smk_ed", CardBox ),
					( PlayerRoles.CigarStart, Cig + "s_st", null ),
					( PlayerRoles.CigarCrouchStart, Cig + "q_st", null ),
					( PlayerRoles.CigarIdle, Cig + "s_idl", TimeCig ),
					( PlayerRoles.CigarCrouchIdle, Cig + "q_idl", TimeCig ),
					( PlayerRoles.CigarEnd, Cig + "s_ed", TimeCig ),
					( PlayerRoles.CigarCrouchEnd, Cig + "q_ed", TimeCig ),
				} );
			}
			string crawl = groundZeroes ? Rdy : Asr;
			foreach ( int d in PlayerRoles.Directions )
			{
				string at = d.ToString( System.Globalization.CultureInfo.InvariantCulture );
				clips.Add( ( PlayerRoles.Directed( PlayerRoles.ReadyWalk, d ), Rdy + "s_fre0_wk_lp_" + at, null ) );
				clips.Add( ( PlayerRoles.Directed( PlayerRoles.ReadyRun, d ), Rdy + "s_fre0_rn_lp_" + at, null ) );
				clips.Add( ( PlayerRoles.Directed( PlayerRoles.CrouchReadyWalk, d ), Rdy + "q_fre0_wk_lp_" + at, null ) );
				clips.Add( ( PlayerRoles.Directed( PlayerRoles.CrouchReadyRun, d ), Rdy + "q_fre0_rn_lp_" + at, null ) );
				clips.Add( ( PlayerRoles.Directed( PlayerRoles.ProneReadyCrawl, d ), crawl + "c_fre0_wk_lp_" + at, null ) );
			}
			return clips.ToArray();
		}

		/// <summary>Adds the moves of close combat to a set: the player's halves, or the soldiers'.</summary>
		static void AddMoves( string name, bool player, bool groundZeroes, string mtar )
		{
			foreach ( var (role, clip, other) in CqcMoves.Clips( player, groundZeroes ) )
				byName[name].Clips.Add( new MotionClipRef { Role = role, Mtar = Under( Mtar, other ?? mtar ), Clip = Under( Bodies, clip ), Looping = CqcMoves.Find( role ).Loop, Carry = CqcMoves.Find( role ), CarryPlayer = player } );
		}

		static void Add( string name, FoxGame game, string rig, string baseSet, string mtar, string description,
			params (string Role, string Clip, string Mtar)[] clips )
		{
			var set = new MotionSet { Name = name, Game = game, Rig = rig, Base = baseSet, Description = description };
			set.OwnSize = OwnSizeSets.Contains( name );
			foreach ( var (role, clip, otherMtar) in clips )
				set.Clips.Add( new MotionClipRef { Role = role, Mtar = Under( Mtar, otherMtar ?? mtar ), Clip = Under( Bodies, clip ),
					Looping = !MotionRoles.IsOneShot( role ) && !MotionRoles.IsSheet( role ) && !( name == "tpp_dhorse" && HorseRoles.IsOnce( role ) )
						&& !( PlayerRoles.IsPlayerSet( name ) && ( PlayerRoles.IsOnce( role ) || PlayerRoles.IsPose( role ) ) )
						&& !( AnimalRoles.IsAnimalSet( name ) && AnimalRoles.IsOnce( role ) ),
					AsAuthored = MotionRoles.IsUnderground( role ) || FlyerProfiles.Find( name ) != null, OwnSize = set.OwnSize } );
			sets.Add( set );
			byName[name] = set;
		}
	}
}
