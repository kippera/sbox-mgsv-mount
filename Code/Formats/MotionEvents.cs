using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FoxEngine.Formats
{
	/// <summary>One timed unit of a clip's motion events (the game's .sd.evf/.fx.evf ... compiled into the .mtar).</summary>
	public sealed class MotionEventUnit
	{
		/// <summary>StrCode32 of the category: "sd" sound, "fx" effect, "vo" voice, "ag"/"cc"/"Normal" motion graph.</summary>
		public uint Category;

		/// <summary>StrCode32 of the unit's label (not needed to play it).</summary>
		public uint Name;

		/// <summary>(start frame, end frame) per section; an end of -1 is a one-shot at its start.</summary>
		public readonly List<(int Start, int End)> Sections = new List<(int, int)>();

		public uint[] Ints = Array.Empty<uint>();
		public float[] Floats = Array.Empty<float>();

		/// <summary>StrCode64 (48-bit) strings: bones, locators, anim event names, effect keys.</summary>
		public ulong[] Strings = Array.Empty<ulong>();
	}

	/// <summary>A sound a clip posts at one of its frames.</summary>
	public sealed class ClipSoundEvent
	{
		/// <summary>Frame of the clip (60 per second) it fires at.</summary>
		public int Frame;

		/// <summary>The Wwise event it posts; 0 for an anim event (<see cref="AnimEvent"/>), which the emitter maps.</summary>
		public uint WwiseEvent;

		/// <summary>SoundDaemon anim event ("FOOT_GROUND_L", "RATTLE_SUIT" ...), or null for a direct Wwise event.</summary>
		public string AnimEvent;

		/// <summary>StrCode64 of the bone or locator it sounds at, 0 for none.</summary>
		public ulong Locator;

		/// <summary>The character bone it sounds at (resolved for the character), or null for its root.</summary>
		public string Bone;

		public ClipSoundEvent Copy() => new ClipSoundEvent { Frame = Frame, WwiseEvent = WwiseEvent, AnimEvent = AnimEvent, Locator = Locator, Bone = Bone };

		public override string ToString() => $"{Frame}: {( AnimEvent ?? WwiseEvent.ToString() )} @{Bone ?? Locator.ToString( "x12" )}";
	}

	/// <summary>
	/// The motion events of a compact (GANI2) .mtar clip, at the clip table entry's events offset. Layout after
	/// kapuragu/FoxEngineTemplates common/anim_common.bt (EvpHeader, EvpData) and mtar.bt:
	/// <code>
	/// EvpHeader { u32 version; i16 count; u16 pad; u32 dataOffsets[count] (from the header) }
	/// EvpData   { u32 category; u16 unitCount; u16 cacheOffset; u32 unitOffsets[unitCount] (from the EvpData) }
	/// EventUnit { u32 name; u8 sectionCount:6 | format:2; u8 nInt; u8 nFloat; u8 nString;
	///             sections (format 0: s32 pairs, 1: s16 pairs, 2: s8 pairs, 3: none); align 4;
	///             u32 ints[nInt]; f32 floats[nFloat]; u64 strings[nString] }
	/// </code>
	/// Sound units ("sd") are one-shots, (frame, -1). Their ints are [2 or 6, Wwise event id] with the locator as the first
	/// string (a Wwise event played there), or one int ([2], [6], [131074]) with [locator, anim event name] (a SoundDaemon
	/// anim event, which setup.lua registers to a Wwise event: <see cref="AnimEventMap"/>).
	/// </summary>
	public static class MotionEvents
	{
		public static readonly uint Sound = StrCode32( "sd" ), Effect = StrCode32( "fx" ), Voice = StrCode32( "vo" );

		/// <summary>StrCode32: the low 32 bits of the 48-bit StrCode64.</summary>
		public static uint StrCode32( string text ) => (uint)( FmdlNames.Hash( text ) & 0xFFFFFFFF );

		/// <summary>StrCode64 (48 bits), as bone names and the events' strings hash.</summary>
		public static ulong StrCode64( string text ) => FmdlNames.Hash( text ) & 0xFFFFFFFFFFFF;

		/// <summary>Every unit of the events block at <paramref name="offset"/>; empty for 0 or a block that doesn't parse.</summary>
		public static List<MotionEventUnit> Read( byte[] mtar, int offset )
		{
			var units = new List<MotionEventUnit>();
			if ( mtar == null || offset <= 0 || offset + 8 > mtar.Length ) return units;
			try
			{
				int count = BitConverter.ToInt16( mtar, offset + 4 );
				for ( int k = 0; k < count && k < 64; k++ )
				{
					int data = offset + (int)BitConverter.ToUInt32( mtar, offset + 8 + 4 * k );
					if ( data + 8 > mtar.Length ) break;
					uint category = BitConverter.ToUInt32( mtar, data );
					int unitCount = BitConverter.ToUInt16( mtar, data + 4 );
					for ( int u = 0; u < unitCount; u++ )
					{
						int p = data + (int)BitConverter.ToUInt32( mtar, data + 8 + 4 * u );
						var unit = ReadUnit( mtar, p );
						if ( unit == null ) continue;
						unit.Category = category;
						units.Add( unit );
					}
				}
			}
			catch ( ArgumentException ) { }
			catch ( IndexOutOfRangeException ) { }
			return units;
		}

		static MotionEventUnit ReadUnit( byte[] d, int p )
		{
			if ( p + 8 > d.Length ) return null;
			var unit = new MotionEventUnit { Name = BitConverter.ToUInt32( d, p ) };
			int sections = d[p + 4] & 0x3F, format = d[p + 4] >> 6, nInt = d[p + 5], nFloat = d[p + 6], nString = d[p + 7];
			int q = p + 8;
			for ( int s = 0; s < sections; s++ )
			{
				int start, end;
				switch ( format )
				{
					case 0:
						start = BitConverter.ToInt32( d, q ); end = BitConverter.ToInt32( d, q + 4 ); q += 8;
						// Bit 30 is a flag on stored frames
						if ( start >= 0 ) start &= unchecked( (int)0xBFFFFFFF );
						if ( end >= 0 ) end &= unchecked( (int)0xBFFFFFFF );
						break;
					case 1: start = BitConverter.ToInt16( d, q ); end = BitConverter.ToInt16( d, q + 2 ); q += 4; break;
					case 2: start = (sbyte)d[q]; end = (sbyte)d[q + 1]; q += 2; break;
					default: start = end = -1; break;
				}
				unit.Sections.Add( (start, end) );
			}
			q = ( q + 3 ) & ~3;
			if ( q + 4 * nInt + 4 * nFloat + 8 * nString > d.Length ) return null;
			unit.Ints = new uint[nInt];
			for ( int i = 0; i < nInt; i++, q += 4 ) unit.Ints[i] = BitConverter.ToUInt32( d, q );
			unit.Floats = new float[nFloat];
			for ( int i = 0; i < nFloat; i++, q += 4 ) unit.Floats[i] = BitConverter.ToSingle( d, q );
			unit.Strings = new ulong[nString];
			for ( int i = 0; i < nString; i++, q += 8 ) unit.Strings[i] = BitConverter.ToUInt64( d, q ) & 0xFFFFFFFFFFFF;
			return unit;
		}

		/// <summary>
		/// The sound events of a clip's units, sorted by frame: each "sd" unit's one-shot sections, as a Wwise event at a
		/// locator, or as an anim event when its second string is one <paramref name="animEvents"/> knows. Units of other
		/// categories and sound units of any other shape are left out.
		/// </summary>
		public static List<ClipSoundEvent> Sounds( List<MotionEventUnit> units, AnimEventMap animEvents )
		{
			var result = new List<ClipSoundEvent>();
			foreach ( var unit in units )
			{
				if ( unit.Category != Sound || unit.Sections.Count == 0 ) continue;
				uint wwise = 0;
				string anim = null;
				ulong locator = unit.Strings.Length > 0 ? unit.Strings[0] : 0;
				if ( unit.Strings.Length >= 2 && animEvents != null && animEvents.TryGetName( unit.Strings[1], out var name ) ) anim = name;
				else if ( unit.Ints.Length >= 2 && unit.Ints[1] != 0 ) wwise = unit.Ints[1];
				else continue;
				foreach ( var (start, _) in unit.Sections )
					if ( start >= 0 ) result.Add( new ClipSoundEvent { Frame = start, WwiseEvent = wwise, AnimEvent = anim, Locator = locator } );
			}
			result.Sort( ( a, b ) => a.Frame.CompareTo( b.Frame ) );
			return result;
		}

		/// <summary>
		/// Fits a clip's events to what the mount bakes of it: a range (<see cref="MotionClipRef.RangeStart"/>) keeps the
		/// events inside it, moved to start at 0; a held pose keeps none; events past the last frame are dropped.
		/// </summary>
		public static List<ClipSoundEvent> Fit( List<ClipSoundEvent> events, int frameCount, int rangeStart, int rangeEnd, bool held )
		{
			var result = new List<ClipSoundEvent>();
			if ( events == null || held ) return result;
			foreach ( var e in events )
			{
				int frame = e.Frame;
				if ( rangeStart >= 0 && rangeEnd > rangeStart )
				{
					if ( frame < rangeStart || frame >= rangeEnd ) continue;
					frame -= rangeStart;
				}
				if ( frame < 0 || frame >= frameCount ) continue;
				var copy = e.Copy();
				copy.Frame = frame;
				result.Add( copy );
			}
			return result;
		}

		/// <summary>
		/// The character bone a locator names: a bone with that StrCode64, else for a connection point (CNP_*) or one of the
		/// human foot locators the anim events use, the nearest matching body bone by name; null (the root) when none fits.
		/// </summary>
		public static string BoneFor( ulong locator, string animEvent, CharacterGeometry geometry )
		{
			if ( geometry == null ) return null;
			if ( locator != 0 )
				foreach ( var bone in geometry.Bones )
					if ( ( bone.NameHash & 0xFFFFFFFFFFFF ) == locator ) return bone.Name;
			string[] hints = null;
			if ( locator != 0 && Locators.TryGetValue( locator, out var named ) ) hints = Hints( named );
			if ( hints == null && animEvent != null ) hints = Hints( animEvent );
			if ( hints == null ) return null;
			foreach ( var hint in hints )
				foreach ( var bone in geometry.Bones )
					if ( bone.Name != null && bone.Name.EndsWith( hint, StringComparison.OrdinalIgnoreCase ) ) return bone.Name;
			return null;
		}

		/// <summary>Bone name endings to try for a locator or anim event, best first.</summary>
		static string[] Hints( string name )
		{
			name = name.ToUpperInvariant();
			bool left = name.EndsWith( "_L" ) || name.Contains( "LEFT" ) || name.Contains( "LHAND" ), right = name.EndsWith( "_R" ) || name.Contains( "RIGHT" ) || name.Contains( "RHAND" );
			if ( name.Contains( "MOUTH" ) || name.Contains( "HEAD" ) || name.Contains( "EYE" ) ) return new[] { "_HEAD", "_NECK" };
			if ( name.Contains( "CHEST" ) || name.Contains( "RATTLE" ) ) return new[] { "_CHEST", "_SPINE" };
			if ( name.Contains( "HAND" ) || name.StartsWith( "ARM_" ) ) return left ? new[] { "_LHAND", "_LFOREARM" } : right ? new[] { "_RHAND", "_RFOREARM" } : null;
			if ( name.Contains( "FOOT" ) ) return left ? new[] { "_LFOOT", "_LTOE" } : right ? new[] { "_RFOOT", "_RTOE" } : null;
			return null;
		}

		/// <summary>Locator names the events use that aren't bones (StrCode64 to name).</summary>
		static readonly Dictionary<ulong, string> Locators = Build(
			"CNP_MOUTH", "CNP_CHEST", "CNP_HEAD", "CNP_EYE", "CNP_LEFT_HAND", "CNP_RIGHT_HAND", "CNP_LHAND", "CNP_RHAND" );

		static Dictionary<ulong, string> Build( params string[] names )
		{
			var map = new Dictionary<ulong, string>();
			foreach ( var n in names ) map[StrCode64( n )] = n;
			// The human foot locators of the anim events (names unknown; the events say which foot)
			map[0x476fe62c6956] = "FOOT_GROUND_L";
			map[0x6225e788d7da] = "FOOT_GROUND_R";
			map[0x8bdeb962fa98] = "FOOT_LEAVE_L";
			map[0x29343c58ef09] = "FOOT_LEAVE_R";
			return map;
		}
	}

	/// <summary>
	/// SoundDaemon's anim events: the names the motion data posts (FOOT_GROUND_L ...) and the Wwise event each is
	/// registered to. The game registers them in /Assets/ssd/sound/scripts/motion/setup.lua
	/// (<c>SoundDaemon.RegisterAnimEvent("FOOT_GROUND_L","Ref_P_Fs_Ground_L")</c> ...); <see cref="Parse"/> reads that
	/// file, and <see cref="Default"/> holds the same 11 registrations for when it can't be read.
	/// </summary>
	public sealed class AnimEventMap
	{
		public const string SetupPath = "/Assets/ssd/sound/scripts/motion/setup.lua";

		readonly Dictionary<ulong, string> names = new Dictionary<ulong, string>();
		readonly Dictionary<string, string> targets = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		public int Count => targets.Count;

		/// <summary>True when the read file registered its events (false: the built-in list).</summary>
		public bool FromGame { get; private set; }

		public void Register( string animEvent, string wwiseEvent )
		{
			targets[animEvent] = wwiseEvent;
			names[MotionEvents.StrCode64( animEvent )] = animEvent;
		}

		/// <summary>The anim event a hashed string names.</summary>
		public bool TryGetName( ulong hash, out string name ) => names.TryGetValue( hash & 0xFFFFFFFFFFFF, out name );

		/// <summary>The Wwise event an anim event posts (by name), or null.</summary>
		public string Target( string animEvent ) => animEvent != null && targets.TryGetValue( animEvent, out var t ) ? t : null;

		/// <summary>The registrations in setup.lua's text; the built-in ones when it has none.</summary>
		public static AnimEventMap Parse( string lua )
		{
			var map = new AnimEventMap();
			if ( lua != null )
				foreach ( Match m in Regex.Matches( lua, "RegisterAnimEvent\\s*\\(\\s*\"([^\"]+)\"\\s*,\\s*\"([^\"]+)\"\\s*\\)" ) )
					map.Register( m.Groups[1].Value, m.Groups[2].Value );
			if ( map.Count > 0 ) { map.FromGame = true; return map; }
			return Default();
		}

		/// <summary>Where SoundTppSoldier.lua is: the soldiers' (and Survive's wanderers') own anim event sounds.</summary>
		public const string SoldierPath = "/Assets/ssd/sound/scripts/chara/SoundTppSoldier.lua";

		/// <summary>
		/// The soldiers' anim event sounds from SoundTppSoldier.lua's text: its <c>reference={...}</c> anim events with the
		/// <c>event="..."</c> or <c>events={...}</c> they post (FOOT_GROUND_L to sfx_E_Fs_Grd_L, RATTLE_SUIT to
		/// sfx_E_Rtl_Suit ...), picked by the <c>soldier_type_switch</c> (Survive lists its wanderer types there). The
		/// built-in list when the file has none.
		/// </summary>
		public static AnimEventMap ParseSoldier( string lua )
		{
			var map = new AnimEventMap();
			if ( lua != null )
				foreach ( Match m in Regex.Matches( lua, @"reference\s*=\s*\{([^}]*)\}\s*,\s*(events?)\s*=\s*(\{[^}]*\}|""[^""]*"")" ) )
				{
					var references = Strings( m.Groups[1].Value );
					var events = Strings( m.Groups[3].Value );
					for ( int i = 0; i < references.Count; i++ )
						if ( events.Count > 0 ) map.Register( references[i], events[Math.Min( i, events.Count - 1 )] );
				}
			if ( map.Count > 0 ) { map.FromGame = true; return map; }
			map.Register( "FOOT_GROUND_L", "sfx_E_Fs_Grd_L" );
			map.Register( "FOOT_GROUND_R", "sfx_E_Fs_Grd_R" );
			map.Register( "FOOT_LEAVE_L", "sfx_E_Fs_Lev_L" );
			map.Register( "FOOT_LEAVE_R", "sfx_E_Fs_Lev_R" );
			map.Register( "RATTLE_SUIT", "sfx_E_Rtl_Suit" );
			map.Register( "CHEST_GROUND", "sfx_E_Chest_Grd" );
			return map;
		}

		static List<string> Strings( string text )
		{
			var result = new List<string>();
			foreach ( Match m in Regex.Matches( text, "\"([^\"]*)\"" ) ) result.Add( m.Groups[1].Value );
			return result;
		}

		/// <summary>Survive's setup.lua registrations, as shipped.</summary>
		public static AnimEventMap Default()
		{
			var map = new AnimEventMap();
			map.Register( "FOOT_GROUND_L", "Ref_P_Fs_Ground_L" );
			map.Register( "FOOT_GROUND_R", "Ref_P_Fs_Ground_R" );
			map.Register( "FOOT_LEAVE_L", "Ref_P_Fs_Leave_L" );
			map.Register( "FOOT_LEAVE_R", "Ref_P_Fs_Leave_R" );
			map.Register( "ARM_GROUND_L", "ARM_GROUND_L" );
			map.Register( "ARM_GROUND_R", "ARM_GROUND_R" );
			map.Register( "ARM_LEAVE_L", "ARM_LEAVE_L" );
			map.Register( "ARM_LEAVE_R", "ARM_LEAVE_R" );
			map.Register( "CHEST_GROUND", "Ref_P_Chest_Ground" );
			map.Register( "RATTLE_WEAPON", "RATTLE_WEAPON" );
			map.Register( "RATTLE_SUIT", "RATTLE_SUIT" );
			return map;
		}
	}
}
