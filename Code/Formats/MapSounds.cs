using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// What a level's doors and switches sound like: the game's sound events (Ground Zeroes' banks have the same version and
	/// layout as The Phantom Pain's, which has the doors too).
	/// </summary>
	public static class MapSounds
	{
		public const string Picking = "sfx_m_key_picking", Unlock = "sfx_m_key_unlock", Switch = "sfx_m_light_switch",
			PowerOn = "sfx_m_gntn_power_on", PowerOff = "sfx_m_gntn_power_off",
			SearchlightOn = "sfx_s_searchlight_noise_on", SearchlightHum = "sfx_s_searchlight_noise_lp", SearchlightOff = "sfx_s_searchlight_noise_off";

		/// <summary>
		/// What a door's events start with, by the kind of door its level says it is ("JailDoor"): they go on with "open_start",
		/// "open_end", "close_start" and "close_end". The heavy sliding gate has only "start" and "end".
		/// </summary>
		public static string Door( string kind )
		{
			switch ( kind )
			{
				case "WoodenDoor": return "sfx_m_wood_door_";
				case "FenceDoor": return "sfx_m_fence_door_";
				case "JailDoor": return "sfx_m_jail_door_";
				case "MetallicHeavySlideDoor": return "sfx_m_gntn_gate_";
				default: return "sfx_m_met_door_";
			}
		}

		/// <summary>The event for a door that begins or ends (<paramref name="done"/>) opening or shutting.</summary>
		public static string Moving( string door, bool opens, bool done )
			=> door + ( door == "sfx_m_gntn_gate_" ? "" : opens ? "open_" : "close_" ) + ( done ? "end" : "start" );

		/// <summary>Every event a door posts.</summary>
		public static IEnumerable<string> Of( string door )
		{
			foreach ( bool opens in new[] { true, false } )
				foreach ( bool done in new[] { false, true } ) yield return Moving( door, opens, done );
		}

		const byte Break = 0x1C, LoopProperty = 0x07;

		/// <summary>
		/// The sounds of an event (their object ids) that go on until told to end: those made to repeat for ever, and those
		/// the event itself first tells to finish (Break), as it does with one of its own left from before.
		/// </summary>
		public static HashSet<uint> Endless( SoundLibrary library, uint eventId, IEnumerable<WwisePlay> plays )
		{
			var result = new HashSet<uint>();
			var broken = new HashSet<uint>();
			if ( library.TryGetObject( eventId, out var bank, out var ev ) )
				foreach ( var id in bank.EventActions( ev ) )
					if ( library.TryGetObject( id, out var ab, out var action ) && ab.TryGetAction( action, out ushort type, out uint target ) && type >> 8 == Break ) broken.Add( target );
			foreach ( var play in plays )
			{
				if ( broken.Contains( play.Sound ) || Repeats( library, play.Sound ) ) result.Add( play.Sound );
				else
					foreach ( var target in broken )
						if ( library.TryGetObject( target, out var tb, out var node ) && tb.Children( node ).Contains( play.Sound ) ) result.Add( play.Sound );
			}
			return result;
		}

		/// <summary>
		/// Whether a sound's own properties have it loop without end. Version 88: 25 bytes of source, the effects (u8
		/// override, u8 count, then u8 and 7 bytes each when there are any), bus and parent (u32 each), two bytes of
		/// priority, then u8 count, the property ids (u8) and their values (u32; a loop count of 0 is for ever).
		/// </summary>
		public static bool Repeats( SoundLibrary library, uint soundId )
		{
			if ( !library.TryGetObject( soundId, out var bank, out var sound ) || sound.Type != WwiseBank.SoundType || bank.Version >= WwiseBank.ShortStreamTypeVersion ) return false;
			var d = bank.Data;
			int p = sound.Body + 26, end = sound.Body + sound.Size;
			if ( p >= end ) return false;
			int effects = d[p++];
			if ( effects > 0 ) p += 1 + 7 * effects;
			p += 10;
			if ( p >= end ) return false;
			int count = d[p++];
			if ( p + 5 * count > end ) return false;
			for ( int i = 0; i < count; i++ )
				if ( d[p + i] == LoopProperty ) return BitConverter.ToInt32( d, p + count + 4 * i ) == 0;
			return false;
		}

		/// <summary>
		/// How an event shapes one of its sounds over time, or null. An event that first stops its own sound, left from the
		/// last time, reads as stopping it as it starts: that stop is left out.
		/// </summary>
		public static WwiseEnvelope Envelope( SoundLibrary library, uint eventId, uint soundId )
		{
			if ( !WwiseActions.Of( library, eventId ).TryGetValue( soundId, out var envelope ) ) return null;
			if ( envelope.StopAt < 0f || envelope.StopAt > envelope.Delay ) return envelope;
			var result = new WwiseEnvelope { Delay = envelope.Delay, FadeIn = envelope.FadeIn };
			result.Volume.AddRange( envelope.Volume );
			result.Pitch.AddRange( envelope.Pitch );
			return result;
		}
	}
}
