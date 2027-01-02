using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A place over the ground: inches ahead and to the left of a move's own origin, and degrees turned to the left.</summary>
	public readonly struct CqcPlace
	{
		public readonly float Ahead, Left, Yaw;
		public CqcPlace( float ahead, float left, float yaw ) { Ahead = ahead; Left = left; Yaw = yaw; }
	}

	/// <summary>
	/// One move of close combat: a clip of the player's (snapcqc_*) and one of a soldier's (enemasr_*) made for each other, in
	/// one space. Where each of the two stands in it as it starts and as it ends is taken out of his clip as it is baked
	/// (<see cref="MotionClipRef.Carry"/>), so each plays in place, and whoever plays it moves himself by the same path
	/// (<see cref="Of"/>): together they are as the game has them.
	/// </summary>
	public sealed class CqcMove
	{
		public string Role;

		/// <summary>The clips' names after snapcqc_ and enemasr_ (the same), and where The Phantom Pain keeps the player's.</summary>
		public string Clip, Archive;

		/// <summary>Frames (60 a second): the player's and the soldier's, and where Ground Zeroes' differ.</summary>
		public int Player, Soldier, PlayerGz, SoldierGz;

		public bool Loop;

		/// <summary>The soldier's pose at the end is exactly this one of his (lying as a fall leaves him), or null.</summary>
		public string Then;

		public CqcPlace PlayerFrom, PlayerTo, SoldierFrom, SoldierTo;

		/// <summary>Both stay where the move starts: on the player, who can turn (and in the hold, walk).</summary>
		public bool Held;

		/// <summary>Where the player (or the soldier) stands at <paramref name="share"/> of his clip (0 to 1).</summary>
		public CqcPlace Of( bool player, float share )
		{
			var from = player ? PlayerFrom : SoldierFrom;
			var to = player ? PlayerTo : SoldierTo;
			share = Math.Max( 0f, Math.Min( 1f, share ) );
			share = share * share * ( 3f - 2f * share );
			return new CqcPlace( from.Ahead + ( to.Ahead - from.Ahead ) * share, from.Left + ( to.Left - from.Left ) * share, from.Yaw + ( to.Yaw - from.Yaw ) * share );
		}

		public int Frames( bool player, bool groundZeroes )
			=> player ? ( groundZeroes && PlayerGz > 0 ? PlayerGz : Player ) : groundZeroes && SoldierGz > 0 ? SoldierGz : Soldier;

		/// <summary>Takes the path of <paramref name="player"/>'s (or the soldier's) half out of his clip's roots.</summary>
		public void TakeOut( AnimationClip clip, IReadOnlyList<CharacterBone> bones, bool player, float scale )
		{
			const float Inch = 0.0254f;
			foreach ( var bone in bones )
			{
				if ( bone.Parent >= 0 || !clip.Tracks.TryGetValue( bone.NameHash, out var track ) ) continue;
				int count = Math.Max( track.Positions?.Length ?? 0, track.Rotations?.Length ?? 0 );
				for ( int f = 0; f < count; f++ )
				{
					var place = Of( player, clip.FrameCount > 0 ? f / (float)clip.FrameCount : 0f );
					// (Fox: X left, Y up, Z ahead; a turn about Y takes ahead toward the left)
					var back = Quaternion.CreateFromAxisAngle( Vector3.UnitY, -place.Yaw * (float)Math.PI / 180f );
					if ( track.Positions != null && f < track.Positions.Length )
						track.Positions[f] = Vector3.Transform( track.Positions[f] - new Vector3( place.Left, 0f, place.Ahead ) * ( Inch * scale ), back );
					if ( track.Rotations != null && f < track.Rotations.Length ) track.Rotations[f] = Quaternion.Normalize( back * track.Rotations[f] );
				}
			}
		}
	}

	/// <summary>
	/// The moves of close combat (CQC) both games have, as roles of the player's graph and the soldiers' alike: taken from
	/// behind into a hold; choked there, or asked at knifepoint; thrown down out of it; and thrown from standing, wherever the
	/// soldier stands about the player. Measured with POSE_PAIR: the throws start exactly on the player's standing pose with
	/// the soldier 1.6 m off, the grab exactly on the relaxed soldier's; every one ends on the player's standing pose, and on
	/// the soldier's lying one. The two games' clips stand in the same places, to a tenth of an inch.
	/// </summary>
	public static class CqcMoves
	{
		public const string Grab = "cqc_grab", Hold = "cqc_hold", Drag = "cqc_drag",
			ChokeStart = "cqc_choke_start", Choke = "cqc_choke", ChokeStop = "cqc_choke_stop", ChokeOut = "cqc_choke_out",
			KnifeStart = "cqc_knife_start", Knife = "cqc_knife", KnifeStop = "cqc_knife_stop", KnifeKill = "cqc_knife_kill",
			LetGo = "cqc_let_go", SlamFront = "cqc_slam_front", SlamBack = "cqc_slam_back",
			ThrowFront = "cqc_throw_front", ThrowBack = "cqc_throw_back", ThrowLeft = "cqc_throw_left", ThrowRight = "cqc_throw_right";

		/// <summary>How fast the hold's walk goes, inches a second, by the clip's own travel: backwards, dragging him.</summary>
		public const float DragSpeed = 33f;

		/// <summary>Seconds into the killing cut at which the knife goes across, and at which he is down (by posing it).</summary>
		public const float KnifeCut = 0.9f, KnifeDown = 1.5f;

		const string Cqc = "player2/player2_cqc.mtar", Vram = "player2/player2_vram_resident.mtar";

		/// <summary>The hold's place in the clips it is got into and out of by.</summary>
		static readonly CqcPlace Held = new CqcPlace( 21.4f, -2.3f, 0f );

		public static readonly CqcMove[] All =
		{
			new CqcMove { Role = Grab, Clip = "s_cke_st_b", Archive = Vram, Player = 67, Soldier = 67, PlayerFrom = new CqcPlace( 24.8f, -7f, 0f ), PlayerTo = Held, SoldierFrom = new CqcPlace( 50.2f, -6.3f, 0f ), SoldierTo = Held },
			new CqcMove { Role = Hold, Clip = "s_chk_idl_ver1", Archive = Cqc, Player = 314, Soldier = 314, Loop = true, Held = true },
			new CqcMove { Role = Drag, Clip = "s_chk_wk_ver1", Archive = Cqc, Player = 50, Soldier = 50, Loop = true, Held = true },
			new CqcMove { Role = ChokeStart, Clip = "s_chk_stg_ver1_st", Archive = Cqc, Player = 44, Soldier = 44, PlayerGz = 50, SoldierGz = 50, Held = true },
			new CqcMove { Role = Choke, Clip = "s_chk_stg_ver1_idl", Archive = Cqc, Player = 80, Soldier = 80, PlayerGz = 150, SoldierGz = 150, Loop = true, Held = true },
			new CqcMove { Role = ChokeStop, Clip = "s_chk_stg_ver1_ed", Archive = Cqc, Player = 40, Soldier = 40, Held = true },
			new CqcMove { Role = ChokeOut, Clip = "s_chk_idl_stg_ed", Archive = Cqc, Player = 141, Soldier = 166, PlayerGz = 100, SoldierGz = 140, PlayerTo = new CqcPlace( -7.9f, 0f, 0f ), SoldierTo = new CqcPlace( 25.8f, 8.6f, -90f ), Then = MotionRoles.Down },
			new CqcMove { Role = KnifeStart, Clip = "s_chk_qes_knf_st", Archive = Cqc, Player = 55, Soldier = 55, Held = true },
			new CqcMove { Role = Knife, Clip = "s_chk_qes_knf_lp", Archive = Cqc, Player = 100, Soldier = 100, Loop = true, Held = true },
			new CqcMove { Role = KnifeStop, Clip = "s_chk_qes_knf_ed", Archive = Cqc, Player = 67, Soldier = 67, Held = true },
			new CqcMove { Role = KnifeKill, Clip = "s_chk_qes_knf_kil", Archive = Cqc, Player = 132, Soldier = 229, PlayerTo = new CqcPlace( -17.6f, 0f, 0f ) },
			new CqcMove { Role = LetGo, Clip = "s_chk_idl_ed", Archive = Cqc, Player = 60, Soldier = 73, PlayerFrom = Held, PlayerTo = new CqcPlace( 21.8f, -5.1f, 0f ), SoldierFrom = Held, SoldierTo = new CqcPlace( 76f, -6.5f, 0f ) },
			new CqcMove { Role = SlamFront, Clip = "s_cke_nea_thw_f", Archive = Cqc, Player = 120, Soldier = 120, PlayerTo = new CqcPlace( 1.6f, 0.4f, 0f ), SoldierTo = new CqcPlace( 31.1f, -8.1f, -90f ), Then = MotionRoles.DownBack },
			new CqcMove { Role = SlamBack, Clip = "s_cke_nea_thw_b", Archive = Cqc, Player = 115, Soldier = 115, PlayerTo = new CqcPlace( 27.3f, -26.6f, 180f ), SoldierTo = new CqcPlace( 5.7f, 0.5f, 0f ), Then = MotionRoles.Down },
			new CqcMove { Role = ThrowFront, Clip = "s_thw_com_f", Archive = Vram, Player = 143, Soldier = 130, PlayerTo = new CqcPlace( 38.9f, -3.1f, 180f ), SoldierFrom = new CqcPlace( 63f, 0f, 180f ), SoldierTo = new CqcPlace( -18.1f, 3.2f, 170f ), Then = MotionRoles.Down },
			new CqcMove { Role = ThrowBack, Clip = "s_thw_com_b", Archive = Vram, Player = 150, Soldier = 165, PlayerTo = new CqcPlace( -10.2f, -47.9f, 90f ), SoldierFrom = new CqcPlace( -63f, 0f, 0f ), SoldierTo = new CqcPlace( 3.4f, 4.9f, 80f ), Then = MotionRoles.Down },
			new CqcMove { Role = ThrowLeft, Clip = "s_thw_com_l", Archive = Vram, Player = 150, Soldier = 154, PlayerTo = new CqcPlace( 2.3f, 33.6f, 180f ), SoldierFrom = new CqcPlace( 0f, 63f, -90f ), SoldierTo = new CqcPlace( -34.1f, 48f, -165f ), Then = MotionRoles.Down },
			new CqcMove { Role = ThrowRight, Clip = "s_thw_com_r", Archive = Vram, Player = 150, Soldier = 164, PlayerTo = new CqcPlace( 0.2f, -38.2f, -120f ), SoldierFrom = new CqcPlace( 0f, -63f, 90f ), SoldierTo = new CqcPlace( -3.3f, -84.5f, -45f ), Then = MotionRoles.Down },
		};

		/// <summary>Every move's role; those that loop, and those that don't.</summary>
		public static readonly string[] Roles = Array.ConvertAll( All, m => m.Role );
		public static readonly string[] Loops = Array.ConvertAll( Array.FindAll( All, m => m.Loop ), m => m.Role );
		public static readonly string[] Once = Array.ConvertAll( Array.FindAll( All, m => !m.Loop ), m => m.Role );

		public static CqcMove Find( string role ) => role != null && role.StartsWith( "cqc_", StringComparison.Ordinal ) ? Array.Find( All, m => m.Role == role ) : null;
		public static bool Is( string role ) => Find( role ) != null;

		/// <summary>The player's clips, or a soldier's, for a set: role, clip and archive (null: the set's own).</summary>
		public static (string Role, string Clip, string Mtar)[] Clips( bool player, bool groundZeroes )
			=> Array.ConvertAll( All, m => ( m.Role, player ? "snap/snapcqc/snapcqc_" + m.Clip : "enem/enemasr/enemasr_" + m.Clip, player && !groundZeroes ? m.Archive : null ) );
	}
}
