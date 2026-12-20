using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// What Metal Gear Survive's creatures sound like and where the sound data is: which sound packages the
	/// <see cref="SoundLibrary"/> indexes, the switch values each creature sets (the game sets them per character type),
	/// and the Wwise event a clip's sound event posts. Engine-neutral, shared by the mount and the verify tool.
	/// </summary>
	public static class SurviveSounds
	{
		/// <summary>The executable holding the Vorbis codebook library (read in place), relative to the install folder.</summary>
		public const string Executable = "mgv.exe";

		public const string AssetFolder = "/Assets/ssd/sound/asset/";

		/// <summary>
		/// The packages to index: every .sbp in /Assets/ssd/sound/asset/ itself (not the per-language voice folders below
		/// it), plus the unnamed ones (the dictionary doesn't name about 100 of the game's packages, and the soldiers' and
		/// wanderers' footsteps live in one of them). Spoken voice banks (vox_*) and music (ssd_bgm_*) are left out.
		/// </summary>
		public static bool IsCreatureBank( ArchiveEntry entry )
		{
			if ( entry.Extension != "sbp" ) return false;
			var name = entry.Name;
			if ( name == null ) return true;
			if ( !name.StartsWith( AssetFolder, StringComparison.OrdinalIgnoreCase ) ) return false;
			var file = name.Substring( AssetFolder.Length );
			if ( file.IndexOf( '/' ) >= 0 ) return false;
			return !file.StartsWith( "vox_", StringComparison.OrdinalIgnoreCase ) && !file.StartsWith( "ssd_bgm", StringComparison.OrdinalIgnoreCase );
		}

		/// <summary>The packages <see cref="IsCreatureBank"/> picks from a game's files, named ones first, as library sources.</summary>
		public static List<SoundPackageSource> Sources( FileIndex files )
		{
			var named = new List<SoundPackageSource>();
			var unnamed = new List<SoundPackageSource>();
			foreach ( var file in files.InPriorityOrder )
			{
				if ( !IsCreatureBank( file.Entry ) ) continue;
				var location = file;
				var source = new SoundPackageSource
				{
					Name = file.Entry.Name ?? file.Entry.Hash.ToString( "X16" ),
					ReadRange = ( offset, count ) => FileIndex.ReadRange( location, offset, count ),
				};
				( file.Entry.Name != null ? named : unnamed ).Add( source );
			}
			named.Sort( ( a, b ) => string.CompareOrdinal( a.Name, b.Name ) );
			named.AddRange( unnamed );
			return named;
		}

		/// <summary>
		/// The model code of a character ("zmb4" from ".../zmb4_main0_def_v00"), lower case; null when there is none.
		/// </summary>
		public static string ModelCode( string id )
		{
			if ( string.IsNullOrEmpty( id ) ) return null;
			int slash = id.LastIndexOf( '/' );
			var stem = slash >= 0 ? id.Substring( slash + 1 ) : id;
			int bar = stem.IndexOf( '_' );
			if ( bar > 0 ) stem = stem.Substring( 0, bar );
			return stem.Length > 0 ? stem.ToLowerInvariant() : null;
		}

		/// <summary>The wanderer types the game's switches know by name (zmb_movement and soldier_type_switch values).</summary>
		static readonly HashSet<string> WandererTypes = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
			{ "zmb1", "zmb2", "zmb4", "zmb5", "zmb6", "zmb7", "zmb10", "zmbseth" };

		/// <summary>The sets whose creatures are the game's soldiers underneath (wanderers): their anim events sound as a soldier's.</summary>
		public static bool IsSoldierLike( string set ) => set == "ssd_wanderer" || set == "ssd_shell" || set == "ssd_dasher" || set == "ssd_bomber";

		/// <summary>Clip roles a creature moves fast in (its footsteps and rattle take the run variants; the rest walk).</summary>
		public static bool IsFast( string role ) =>
			role == MotionRoles.Run || role == MotionRoles.Lunge || role == MotionRoles.Attack || role == MotionRoles.Attack2 || role == MotionRoles.Attack3
			|| role == MotionRoles.Slam || role == MotionRoles.Grab || role == MotionRoles.GrabHold;

		/// <summary>
		/// The switch values a creature sets. A wanderer sets its type on <c>zmb_movement</c> (its voice) and
		/// <c>soldier_type_switch</c> (its footsteps and rattle; SoundTppSoldier.lua lists zom, zmb1, zmb2, zmb4, zmb5, zmb6,
		/// zmbseth, zmb10), from its model code, or from its set when the code isn't one of them (plain wanderers zmb4,
		/// the Shell zmb1, the Dasher zmb5, the Bomber zmb2). Footsteps take the default surface (<see cref="Surface"/>)
		/// with the walking or running step (<paramref name="fast"/>), the soldiers' suit rattle the same gait. Other
		/// creatures set no type and get each switch's default.
		/// </summary>
		public static WwiseSwitches SwitchesFor( string set, string modelCode, bool fast )
		{
			var switches = new WwiseSwitches();
			string type = null;
			if ( modelCode != null && WandererTypes.Contains( modelCode ) ) type = modelCode;
			else if ( set == "ssd_wanderer" ) type = "zmb4";
			else if ( set == "ssd_shell" ) type = "zmb1";
			else if ( set == "ssd_dasher" ) type = "zmb5";
			else if ( set == "ssd_bomber" ) type = "zmb2";
			if ( type != null )
			{
				switches.Set( "zmb_movement", type );
				switches.Set( "soldier_type_switch", type );
			}
			string gait = fast ? "rn" : "wk";
			// Values as the banks name them: surface symbol, then the step ("SOILA_wk"); the rattle by step alone
			switches.Set( "foot_step_switch", Surface + "_" + gait );
			switches.Set( "soldier_foot_switch", Surface + "_" + gait );
			switches.Set( "soldier_suit_switch", gait );
			switches.Set( "rattle_suit_switch", gait );
			return switches;
		}

		/// <summary>
		/// The surface footsteps assume (the mount doesn't read the ground's material yet): soil, the game's commonest
		/// outdoor ground (symbol SOILA in SoundTppSoldier.lua's surface table).
		/// </summary>
		public const string Surface = "SOILA";

		/// <summary>
		/// The Wwise event a clip's sound event posts: its own id, or for an anim event the event it is registered to: a
		/// soldier-like creature's through SoundTppSoldier.lua (<paramref name="soldier"/>: FOOT_GROUND_L to sfx_E_Fs_Grd_L,
		/// by soldier type), else (or when that event isn't in any bank) through setup.lua's registration (<paramref name="setup"/>:
		/// FOOT_GROUND_L to Ref_P_Fs_Ground_L), else the anim event's own name (common_bank_01 has FOOT_GROUND_L,
		/// ARM_GROUND_L, RATTLE_SUIT as events). 0 when none exists.
		/// </summary>
		public static uint EventFor( ClipSoundEvent sound, AnimEventMap setup, AnimEventMap soldier, Func<uint, bool> exists )
		{
			if ( sound.AnimEvent == null ) return sound.WwiseEvent;
			foreach ( var map in new[] { soldier, setup } )
			{
				var target = map?.Target( sound.AnimEvent );
				if ( target == null ) continue;
				uint id = WwiseBank.Fnv1Lower( target );
				if ( exists( id ) ) return id;
			}
			uint own = WwiseBank.Fnv1Lower( sound.AnimEvent );
			return exists( own ) ? own : 0;
		}

		/// <summary>How far creatures of a set are heard, metres: the giants (bosses, Metal Gears) much farther.</summary>
		public static float HearingMetres( string set )
		{
			switch ( set )
			{
				case "ssd_kaiju": case "ssd_rex": case "ssd_ray": case "ssd_shagohod": return 250f;
				case "ssd_gluttony": case "ssd_aerial": return 150f;
				case "ssd_gekkou": return 100f;
				default: return 45f;
			}
		}

		/// <summary>Within this many metres a creature's sound plays at full volume (then it halves per doubling).</summary>
		public static float FullVolumeMetres( string set )
		{
			switch ( set )
			{
				case "ssd_kaiju": case "ssd_rex": case "ssd_ray": case "ssd_shagohod": return 25f;
				case "ssd_gluttony": case "ssd_aerial": return 15f;
				case "ssd_gekkou": return 8f;
				default: return 2.5f;
			}
		}
	}
}
