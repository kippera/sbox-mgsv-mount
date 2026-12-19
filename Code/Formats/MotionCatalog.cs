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

		/// <summary>The clip for a .gani path such as "/Assets/tpp/motion/SI_game/fani/bodies/enet/enetasr/enetasr_s_pat_idl_a", or null.</summary>
		public MtarClipInfo Find( string ganiPath ) => Find( HashClip( ganiPath ) );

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

		/// <summary>The order clips are listed in: the idle first (the loop a spawned character plays), then the others.</summary>
		public static readonly string[] Order = { Idle, Walk, Run, CrouchIdle, AimIdle, Fly, Notice, CautionWalk, Check };

		/// <summary>Roles played once rather than looped.</summary>
		public static bool IsOneShot( string role ) => role == Notice;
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
		/// archive's way (TPP or GZ).
		/// </summary>
		public string Clip;

		/// <summary>Whether to loop it (every catalogued clip is a cycle or an idle; the game flags them to loop too).</summary>
		public bool Looping = true;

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

		/// <summary>True for Ground Zeroes' archives.</summary>
		public bool GroundZeroes;

		/// <summary>The .frig the clips are made for, when the game has one (birds and rats have none).</summary>
		public string Rig;

		/// <summary>A set whose clips fill the roles this one leaves out (a person's own idle over the common human set), or null.</summary>
		public string Base;

		/// <summary>What it is and where the choice comes from, for messages.</summary>
		public string Description;

		public readonly List<MotionClipRef> Clips = new List<MotionClipRef>();

		public override string ToString() => $"{Name} ({Clips.Count} clips{( Base != null ? ", base " + Base : "" )})";
	}

	/// <summary>
	/// Which few motions to bake into each character, out of the 390 .mtar archives The Phantom Pain has (and 13 in
	/// Ground Zeroes): an idle loop plus walk, run, crouch and aim loops for people, idle and walk or fly loops for
	/// animals. A small hand-made table of known sets, picked for a <see cref="CharacterRecipe"/> by its model (a few
	/// animals and named people), else by its rig (.frig), else not at all.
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
		const string RigFolder = "/Assets/tpp/rig/frig/";

		static readonly List<MotionSet> sets = new List<MotionSet>();
		static readonly Dictionary<string, MotionSet> byName = new Dictionary<string, MotionSet>( StringComparer.OrdinalIgnoreCase );

		/// <summary>Every known set, TPP and GZ.</summary>
		public static IReadOnlyList<MotionSet> Sets => sets;

		static MotionCatalog()
		{
			// People. Soldiers carry rifles in the game, so their set holds one (the hands grip an absent rifle);
			// everyone else gets the player's unarmed set.
			Add( "tpp_soldier", false, HumanRig, null, "soldier2/Soldier_common.mtar",
				"TPP soldier with an assault rifle (enetasr): patrol idle and walk, run, crouched and standing ready idles; notice, ready walk and look-around for stage 3b",
				( MotionRoles.Idle, "enet/enetasr/enetasr_s_pat_idl_a", null ),
				( MotionRoles.Walk, "enet/enetasr/enetasr_s_patwlk_f", null ),
				( MotionRoles.Run, "enet/enetasr/enetasr_s_run_f_a", null ),
				( MotionRoles.CrouchIdle, "enet/enetasr/enetasr_q_rdy_idl", null ),
				( MotionRoles.AimIdle, "enet/enetasr/enetasr_s_rdy_idl", null ),
				( MotionRoles.Notice, "enet/enetasr/enetasr_s_ntc_ner_pat_a", null ),
				( MotionRoles.CautionWalk, "enet/enetasr/enetasr_s_rdywlk_f000", null ),
				( MotionRoles.Check, "enem/enemasr/enemasr_s_chk_fre_lp", null ) );
			Add( "tpp_unarmed", false, HumanRig, null, "player2/player2_resident.mtar",
				"TPP player, no weapon (snapnon): stand and crouch idles, walk, run",
				( MotionRoles.Idle, "snap/snapnon/snapnon_s_idl_l", null ),
				( MotionRoles.Walk, "snap/snapnon/snapnon_s_wk_lp_vr1_l", null ),
				( MotionRoles.Run, "snap/snapnon/snapnon_s_rn_lp_vr1_l", null ),
				( MotionRoles.CrouchIdle, "snap/snapnon/snapnon_q_idl_l", null ) );
			Add( "gz_soldier", true, HumanRig, null, "soldier/SoldierGz_layers.mtar",
				"GZ soldier with an assault rifle (enemasr): patrol idle and walk, run, crouch idle, ready idle; notice, ready walk and look-around for stage 3b",
				( MotionRoles.Idle, "enem/enemasr/enemasr_s_pat_idl_a", null ),
				( MotionRoles.Walk, "enem/enemasr/enemasr_s_patwlk_f_a", null ),
				( MotionRoles.Run, "enem/enemasr/enemasr_s_run_f_a", null ),
				( MotionRoles.CrouchIdle, "enem/enemasr/enemasr_q_idl_a", null ),
				( MotionRoles.AimIdle, "enem/enemasr/enemasr_s_rdy_idl", null ),
				( MotionRoles.Notice, "enem/enemasr/enemasr_s_ntc_ner_patidl_f", null ),
				( MotionRoles.CautionWalk, "enem/enemasr/enemasr_s_rdywlk_f000", null ),
				( MotionRoles.Check, "enem/enemasr/enemasr_s_chk_fre_lp", null ) );
			Add( "gz_unarmed", true, HumanRig, null, "player/TppGzPlayer_layers.mtar",
				"GZ player, no weapon (snapnon): stand and crouch idles, walk, run",
				( MotionRoles.Idle, "snap/snapnon/snapnon_s_idl_l", null ),
				( MotionRoles.Walk, "snap/snapnon/snapnon_s_wk_lp_vr1_l", null ),
				( MotionRoles.Run, "snap/snapnon/snapnon_s_rn_lp_vr1_l", null ),
				( MotionRoles.CrouchIdle, "snap/snapnon/snapnon_q_idl_l", null ) );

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

			// Animals, each from the archive the game pairs with its .parts
			Add( "tpp_dog", false, RigFolder + "tpp_dog.frig", null, "wolf/Wolf_layers.mtar",
				"Wolves, jackals, wild dogs (TppWolfParameter: wlf0, cns0); clips named jckl",
				( MotionRoles.Idle, "jckl/jckl/jckl_s_idl_c", null ),
				( MotionRoles.Walk, "jckl/jckl/jckl_s_wlk_fst_lp", null ),
				( MotionRoles.Run, "jckl/jckl/jckl_s_dsh_mid_lp", null ) );
			Add( "tpp_ddog", false, RigFolder + "tpp_ddog.frig", null, "buddydog2/BuddyDog2_layers.mtar",
				"D-Dog as a buddy (buddy_dog2_common.fpk); clips named wolf",
				( MotionRoles.Idle, "wolf/wolf/wolf_s_idl_c", null ),
				( MotionRoles.Walk, "wolf/wolf/wolf_s_wlk_fst_lp", "buddydog2/BuddyDog2_sub0_layers.mtar" ),
				( MotionRoles.Run, "wolf/wolf/wolf_s_dsh_mid_lp", null ) );
			Add( "tpp_puppy", false, RigFolder + "tpp_ddog.frig", null, "buddypuppy/BuddyPuppy_layers.mtar",
				"D-Dog as a puppy (TppBuddyPuppyParameter; its pack holds ddg1_main0_low)",
				( MotionRoles.Idle, "wolf/wolfppy/wolfppy_s_idl", null ),
				( MotionRoles.Walk, "wolf/wolfppy/wolfppy_s_wlk_slw", null ),
				( MotionRoles.Run, "wolf/wolfppy/wolfppy_s_run_slw", null ) );
			Add( "tpp_horse", false, RigFolder + "tpp_horse.frig", null, "horse2/TppHorse2_layers.mtar",
				"D-Horse and horses (buddy_horse2_common.fpk); clips named adsn",
				( MotionRoles.Idle, "adsn/adsn/adsn_idl", null ),
				( MotionRoles.Walk, "adsn/adsn/adsn_wlk_0trnlp_l_lp", null ),
				( MotionRoles.Run, "adsn/adsn/adsn_gllp_lp", null ) );
			Add( "tpp_bear", false, RigFolder + "tpp_bear.frig", null, "bear/Bear_layers.mtar",
				"Bear (TppBearParameter: ber0), on all fours",
				( MotionRoles.Idle, "ber0/ber0/ber0_q_idl", null ),
				( MotionRoles.Walk, "ber0/ber0/ber0_q_wlk_lp", null ),
				( MotionRoles.Run, "ber0/ber0/ber0_q_run_lp", null ) );
			Add( "tpp_goat", false, RigFolder + "tpp_goat.frig", null, "goat/Goat_layers.mtar",
				"Goats and sheep (TppAnimalParameter: got0, got1); clips named bor0",
				( MotionRoles.Idle, "bor0/bor0/bor0_s_idl", null ),
				( MotionRoles.Walk, "bor0/bor0/bor0_s_wlk", null ),
				( MotionRoles.Run, "bor0/bor0/bor0_s_run", null ) );
			Add( "tpp_zebra", false, RigFolder + "tpp_zebra.frig", null, "zebra/Zebra_layers.mtar",
				"Zebras, donkeys, okapi, wild horses (TppAnimalParameter: equ0...); clips named dnk0",
				( MotionRoles.Idle, "dnk0/dnk0/dnk0_idl", null ),
				( MotionRoles.Walk, "dnk0/dnk0/dnk0_wlk_lp", null ),
				( MotionRoles.Run, "dnk0/dnk0/dnk0_gllp_lp", null ) );
			Add( "tpp_rat", false, null, null, "rat/TppRat_layers.mtar",
				"Rats and other small critters (TppRat2Parameter: rat2, san0 on Mother Base's animal platform, apk0, hgh0, hgh1)",
				( MotionRoles.Idle, "rat0/rat0/rat0_idl", null ),
				( MotionRoles.Walk, "rat0/rat0/rat0_wlk_lp", null ),
				( MotionRoles.Run, "rat0/rat0/rat0_run_lp", null ) );
			Add( "tpp_raven", false, null, null, "raven/TppRaven_layers.mtar",
				"Ravens and small birds (TppBirdParameter2: rvn0, mbd0, hnb0)",
				( MotionRoles.Idle, "rvn0/rvn0/rvn0_idl", null ),
				( MotionRoles.Fly, "rvn0/rvn0/rvn0_fly_lp", null ) );
			Add( "tpp_eagle", false, null, null, "eagle/Eagle_layers.mtar",
				"Eagles and vultures (TppBirdParameter2: mbd1, mte0, vlt0, vlt1); clips named vlt0",
				( MotionRoles.Idle, "vlt0/vlt0/vlt0_idl", null ),
				( MotionRoles.Fly, "vlt0/vlt0/vlt0_fly_lp", null ) );
			Add( "tpp_stork", false, null, null, "stork/Stork_layers.mtar",
				"Storks (TppBirdParameter2: stk0)",
				( MotionRoles.Idle, "stk0/stk0/stk0_idl", null ),
				( MotionRoles.Fly, "stk0/stk0/stk0_fly_lp", null ) );
			Add( "gz_rat", true, null, null, "rat/TppRat_layers.mtar", "Rats (GZ)",
				( MotionRoles.Idle, "rat0/rat0/rat0_idl", null ),
				( MotionRoles.Walk, "rat0/rat0/rat0_wlk_lp", null ),
				( MotionRoles.Run, "rat0/rat0/rat0_run_lp", null ) );
			Add( "gz_raven", true, null, null, "raven/TppRaven_layers.mtar", "Ravens (GZ)",
				( MotionRoles.Idle, "rvn0/rvn0/rvn0_idl", null ),
				( MotionRoles.Walk, "rvn0/rvn0/rvn0_wlk_lp", null ),
				( MotionRoles.Fly, "rvn0/rvn0/rvn0_fly_lp", null ) );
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
			["tpp_zebra"] = "zebra",
		};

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
		public static MotionSet SetFor( CharacterRecipe recipe, bool groundZeroes )
		{
			if ( recipe == null || recipe.Models.Count == 0 ) return null;
			string game = groundZeroes ? "gz_" : "tpp_";
			string model = SoldierTables.Stem( recipe.Models[0] ) ?? "";
			string code = SoldierTables.CharaFolder( recipe.Models[0] ) ?? ( model.Length >= 3 ? model.Substring( 0, 3 ) : model );

			string key = null;
			if ( model.Length >= 4 && ByModelPrefix.TryGetValue( model.Substring( 0, 4 ), out var byModel ) ) key = byModel;
			else if ( ByCode.TryGetValue( code, out var byCode ) ) key = byCode;
			else if ( recipe.Rig != null && ByRig.TryGetValue( SoldierTables.Stem( recipe.Rig ), out var byRig ) ) key = byRig;
			else if ( recipe.Rig != null && recipe.Rig.Equals( HumanRig, StringComparison.OrdinalIgnoreCase ) )
				key = recipe.Group != null && SoldierGroups.Contains( recipe.Group ) ? "soldier" : "unarmed";
			if ( key == null ) return null;

			var set = Find( game + key );
			if ( set != null ) return set;

			// A person's own set exists only in TPP: fall back to the common human set
			var tpp = Find( "tpp_" + key );
			return tpp != null && tpp.Rig == HumanRig ? Find( game + "unarmed" ) : null;
		}

		/// <summary>
		/// The clips to bake for a character, idle first (<see cref="MotionRoles.Order"/>), with the roles its set leaves
		/// out taken from the set's <see cref="MotionSet.Base"/>. Empty when no set is known.
		/// </summary>
		public static List<MotionClipRef> ClipsFor( CharacterRecipe recipe, bool groundZeroes ) => Resolve( SetFor( recipe, groundZeroes ) );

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
		public static IEnumerable<string> Archives( bool groundZeroes )
		{
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var set in sets )
				if ( set.GroundZeroes == groundZeroes )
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

		static void Add( string name, bool groundZeroes, string rig, string baseSet, string mtar, string description,
			params (string Role, string Clip, string Mtar)[] clips )
		{
			var set = new MotionSet { Name = name, GroundZeroes = groundZeroes, Rig = rig, Base = baseSet, Description = description };
			foreach ( var (role, clip, otherMtar) in clips )
				set.Clips.Add( new MotionClipRef { Role = role, Mtar = Mtar + ( otherMtar ?? mtar ), Clip = Bodies + clip, Looping = !MotionRoles.IsOneShot( role ) } );
			sets.Add( set );
			byName[name] = set;
		}
	}
}
