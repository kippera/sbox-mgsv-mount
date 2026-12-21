using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// Plays a Wwise event's sounds as its actions shape them (<see cref="WwiseEnvelope"/>): a sound with a delay starts
/// late, and its volume and pitch follow the event's Set Volume and Set Pitch ramps, its fade-in and its Stop. This
/// machine only, every frame.
/// </summary>
internal sealed class MgsvSoundEnvelopes : GameObjectSystem<MgsvSoundEnvelopes>
{
	sealed class Voice
	{
		public Func<SoundHandle> Start;
		public Action<SoundHandle> Started;
		public SoundHandle Handle;
		public WwiseEnvelope Envelope;
		public float Volume;
		public TimeSince Since;
	}

	readonly List<Voice> voices = new();

	public MgsvSoundEnvelopes( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 0, Tick, "MGSV sound envelopes" );
	}

	/// <summary>
	/// Starts a sound (<paramref name="start"/> plays it at full volume) shaped by <paramref name="envelope"/> at
	/// <paramref name="volume"/>; <paramref name="started"/> gets its handle once it plays. No envelope: it starts now as it is.
	/// </summary>
	public static void Post( Func<SoundHandle> start, WwiseEnvelope envelope, float volume, Action<SoundHandle> started )
	{
		var system = envelope is null ? null : Game.ActiveScene?.GetSystem<MgsvSoundEnvelopes>();
		if ( system is null )
		{
			var handle = start();
			if ( handle is not null && handle.IsValid() )
			{
				handle.Volume = volume;
				started?.Invoke( handle );
			}
			return;
		}
		var voice = new Voice { Start = start, Started = started, Envelope = envelope, Volume = volume, Since = 0 };
		system.voices.Add( voice );
		if ( envelope.Delay <= 0f ) system.Begin( voice );
		if ( voice.Handle is not null ) Shape( voice );
	}

	void Begin( Voice voice )
	{
		var start = voice.Start;
		voice.Start = null;
		SoundHandle handle = null;
		try { handle = start?.Invoke(); }
		catch ( Exception ) { }
		if ( handle is null || !handle.IsValid() ) { voice.Envelope = null; return; }
		voice.Handle = handle;
		voice.Started?.Invoke( handle );
	}

	void Tick()
	{
		for ( int i = voices.Count - 1; i >= 0; i-- )
		{
			var voice = voices[i];
			if ( voice.Envelope is null ) { voices.RemoveAt( i ); continue; }
			float t = voice.Since;
			if ( voice.Handle is null )
			{
				if ( t < voice.Envelope.Delay ) continue;
				Begin( voice );
				if ( voice.Handle is null ) { voices.RemoveAt( i ); continue; }
			}
			if ( !voice.Handle.IsValid() || !voice.Handle.IsPlaying || voice.Envelope.Ended( t ) )
			{
				if ( voice.Handle.IsValid() && voice.Envelope.Ended( t ) ) voice.Handle.Stop( 0f );
				voices.RemoveAt( i );
				continue;
			}
			Shape( voice );
		}
	}

	static void Shape( Voice voice )
	{
		float t = voice.Since;
		var envelope = voice.Envelope;
		float gain = MathF.Pow( 10f, envelope.VolumeAt( t ) / 20f ) * envelope.FadeAt( t );
		voice.Handle.Volume = Math.Clamp( voice.Volume * gain, 0f, 1f );
		voice.Handle.Pitch = MathF.Pow( 2f, envelope.PitchAt( t ) / 1200f );
	}
}
