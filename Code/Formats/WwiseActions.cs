using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// What an event's other actions do to the sounds its Play actions start, over time: a Play's delay and fade-in, a
	/// Stop's time and fade-out, Set Volume and Set Pitch ramps. The Phantom Pain's gunshots are built this way (the
	/// grenade launchers' launch hiss starts 100 ms in, fades in over half a second and is ramped down 40 dB from 120 ms;
	/// a crack is stopped 120 ms in). Times in seconds, volumes in dB, pitch in cents.
	/// </summary>
	public sealed class WwiseEnvelope
	{
		public float Delay, FadeIn;
		/// <summary>When a Stop action ends it (seconds from the posting; negative: never) and over how long it fades out.</summary>
		public float StopAt = -1f, StopFade;
		public readonly List<Ramp> Volume = new List<Ramp>(), Pitch = new List<Ramp>();

		/// <summary>A Set action: from <see cref="At"/> it moves over <see cref="Over"/> to <see cref="Value"/> (or by it).</summary>
		public struct Ramp
		{
			public float At, Over, Value;
			public bool Offset;
		}

		/// <summary>The gain (dB) <paramref name="t"/> seconds after the posting.</summary>
		public float VolumeAt( float t ) => Evaluate( Volume, t );

		/// <summary>The pitch (cents) <paramref name="t"/> seconds after the posting.</summary>
		public float PitchAt( float t ) => Evaluate( Pitch, t );

		/// <summary>The fade (0-1) of its fade-in and its stop at <paramref name="t"/>.</summary>
		public float FadeAt( float t )
		{
			float fade = 1f;
			if ( FadeIn > 0f ) fade = Math.Clamp( ( t - Delay ) / FadeIn, 0f, 1f );
			if ( StopAt >= 0f && t >= StopAt ) fade *= StopFade > 0f ? Math.Clamp( 1f - ( t - StopAt ) / StopFade, 0f, 1f ) : 0f;
			return fade;
		}

		/// <summary>True once it has stopped for good.</summary>
		public bool Ended( float t ) => StopAt >= 0f && t >= StopAt + StopFade;

		public bool ChangesOverTime => FadeIn > 0f || StopAt >= 0f || Volume.Count > 0 || Pitch.Count > 0;

		static float Evaluate( List<Ramp> ramps, float t )
		{
			float value = 0f;
			foreach ( var ramp in ramps )
			{
				if ( t < ramp.At ) break;
				float target = ramp.Offset ? value + ramp.Value : ramp.Value;
				float share = ramp.Over > 0f ? Math.Clamp( ( t - ramp.At ) / ramp.Over, 0f, 1f ) : 1f;
				value += ( target - value ) * share;
			}
			return value;
		}
	}

	/// <summary>
	/// Reads an event's actions into a <see cref="WwiseEnvelope"/> per sound its Play actions can start (by the sound
	/// object's id: the Play's target and every sound below it). Version 88 action bodies (The Phantom Pain): u16 type, u32
	/// target, u8 bus flag, u8 property count, the ids (u8), their values (u32: 0x0E delay ms, 0x0F transition ms), u8
	/// ranged count and (u8 id, f32 min, f32 max) each, then the type's own: Play u8 fade curve, u32 bank; Stop u8 fade
	/// curve and its flags; Set Volume / Set Pitch u8 fade curve, u8 meaning (0 default, 1 absolute, 2 offset), f32 value,
	/// f32 min and max. Checked on TPP's gunshots. Other versions give no envelopes.
	/// </summary>
	public static class WwiseActions
	{
		public const byte Stop = 0x01, Play = 0x04, SetPitch = 0x08, SetVolume = 0x0A;
		const byte DelayProp = 0x0E, TransitionProp = 0x0F;

		static readonly Dictionary<uint, Dictionary<uint, WwiseEnvelope>> cache = new Dictionary<uint, Dictionary<uint, WwiseEnvelope>>();

		/// <summary>The envelopes of an event's sounds (cached), only those that change over time; empty when none.</summary>
		public static Dictionary<uint, WwiseEnvelope> Of( SoundLibrary library, uint eventId )
		{
			lock ( cache )
				if ( cache.TryGetValue( eventId, out var known ) ) return known;
			Dictionary<uint, WwiseEnvelope> result;
			try { result = Read( library, eventId ); }
			catch ( Exception e ) when ( e is ArgumentException || e is IndexOutOfRangeException || e is InvalidOperationException ) { result = new Dictionary<uint, WwiseEnvelope>(); }
			lock ( cache ) cache[eventId] = result;
			return result;
		}

		static Dictionary<uint, WwiseEnvelope> Read( SoundLibrary library, uint eventId )
		{
			var byTarget = new Dictionary<uint, WwiseEnvelope>();
			if ( !library.TryGetObject( eventId, out var bank, out var ev ) || ev.Type != WwiseBank.EventType || bank.Version >= WwiseBank.ShortStreamTypeVersion ) return byTarget;
			WwiseEnvelope For( uint target ) => byTarget.TryGetValue( target, out var e ) ? e : byTarget[target] = new WwiseEnvelope();
			foreach ( var actionId in bank.EventActions( ev ) )
			{
				if ( !library.TryGetObject( actionId, out var ab, out var action ) || action.Type != WwiseBank.ActionType || action.Size < 9 ) continue;
				var d = ab.Data;
				int p = action.Body, end = action.Body + action.Size;
				byte kind = d[p + 1];
				uint target = BitConverter.ToUInt32( d, p + 2 );
				p += 7;
				int count = d[p++];
				if ( p + count * 5 > end ) continue;
				float delay = 0f, transition = 0f;
				for ( int i = 0; i < count; i++ )
				{
					int value = BitConverter.ToInt32( d, p + count + 4 * i );
					if ( d[p + i] == DelayProp ) delay = value / 1000f;
					else if ( d[p + i] == TransitionProp ) transition = value / 1000f;
				}
				p += count * 5;
				if ( p >= end ) continue;
				p += 1 + d[p] * 9;
				switch ( kind )
				{
					case Play:
						if ( delay > 0f || transition > 0f ) { var e = For( target ); e.Delay = delay; e.FadeIn = transition; }
						break;
					case Stop:
						{ var e = For( target ); e.StopAt = delay; e.StopFade = transition; }
						break;
					case SetVolume:
					case SetPitch:
					{
						if ( p + 6 > end ) break;
						byte meaning = d[p + 1];
						float value = BitConverter.ToSingle( d, p + 2 );
						if ( float.IsNaN( value ) || Math.Abs( value ) > 4800f ) break;
						var ramp = new WwiseEnvelope.Ramp { At = delay, Over = transition, Value = meaning == 0 ? 0f : value, Offset = meaning == 2 };
						( kind == SetVolume ? For( target ).Volume : For( target ).Pitch ).Add( ramp );
						break;
					}
				}
			}
			// Per sound: each target's envelope reaches every sound below it
			var result = new Dictionary<uint, WwiseEnvelope>();
			foreach ( var pair in byTarget )
			{
				pair.Value.Volume.Sort( ( a, b ) => a.At.CompareTo( b.At ) );
				pair.Value.Pitch.Sort( ( a, b ) => a.At.CompareTo( b.At ) );
				if ( !pair.Value.ChangesOverTime && pair.Value.Delay <= 0f ) continue;
				foreach ( var sound in Sounds( library, pair.Key, 0 ) ) result[sound] = pair.Value;
			}
			return result;
		}

		static IEnumerable<uint> Sounds( SoundLibrary library, uint id, int depth )
		{
			if ( depth > 12 || !library.TryGetObject( id, out var bank, out var obj ) ) yield break;
			if ( obj.Type == WwiseBank.SoundType ) { yield return id; yield break; }
			if ( obj.Type != WwiseBank.LayerType && obj.Type != WwiseBank.RandomSequenceType && obj.Type != WwiseBank.SwitchType ) yield break;
			foreach ( var child in bank.Children( obj ) )
				foreach ( var sound in Sounds( library, child, depth + 1 ) ) yield return sound;
		}
	}
}
