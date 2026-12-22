using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// A Phantom Pain vehicle's own sounds (stage 6), from the game's vehicle bank (vehicle_000_resident.sbp), which names
/// them per body (Play_sfx_c_&lt;body&gt;_engine ...):
/// <list type="bullet">
/// <item>The engine: its event plays a start (a one-shot) and three or four loops the game blends by engine speed. Which
/// is which isn't in the bank's layout as read here, so it's read off the sounds: a loop ends as loud as it starts, the
/// start dies away; the loops blend from the dullest to the brightest as <see cref="MgsvVehicleDrive.Rev"/> rises, and
/// rise in pitch. The engine starts when someone takes the wheel and dies (_engine_kill) when they leave or it's
/// wrecked.</item>
/// <item>The horn (light vehicles _horn_lv, trucks _horn_mt, armour _horn_av), held; the tyres' skid (_lv_skid_l) as
/// they slide (wheeled only); a knock (Play_sfx_c_impact) when it hits something hard.</item>
/// </list>
/// The guns' own (Play_sfx_c_cannon_fire and _reload, _30mm_mg_fire, the turret's turning) are the guns'
/// (<see cref="MgsvVehicleGun"/>). Every machine but a dedicated server plays them from the synced state; nothing here is
/// networked but the knock.
/// </summary>
public sealed class MgsvVehicleSounds : Component, Component.ICollisionListener
{
	[ConVar( "mgsv_vehicle_volume", Help = "Volume of the MGSV vehicles' engines, horns, skids and guns (0-1)" )]
	public static float Volume { get; set; } = 1f;

	[Property] public string EngineEvent { get; set; }
	[Property] public string EngineStopEvent { get; set; }
	/// <summary>How far the engine carries, metres (a helicopter's rotor much further than a jeep).</summary>
	[Property] public float EngineDistance { get; set; } = 80f;
	/// <summary>A rotor's sound: it fades in and rises in pitch as the rotor runs up (<see cref="MgsvVehicleDrive.Rev"/>), and fades out as it runs down.</summary>
	[Property] public bool Rotor { get; set; }
	[Property] public string HornEvent { get; set; }
	[Property] public string SkidEvent { get; set; }
	[Property] public string ImpactEvent { get; set; } = "Play_sfx_c_impact";

	const float Metre = SoldierSettings.Metre;

	MgsvVehicleDrive drive;
	WwiseLoop engine, horn, skid;
	bool running, prepared;
	TimeSince sinceImpact;

	protected override void OnStart()
	{
		drive = GetComponent<MgsvVehicleDrive>();
		engine = EngineEvent is null ? null : new WwiseLoop( EngineEvent ) { Blend = true, Distance = EngineDistance * Metre, MinDistance = ( Rotor ? 10f : 4f ) * Metre };
		horn = HornEvent is null ? null : new WwiseLoop( HornEvent ) { Distance = 120f * Metre, MinDistance = 6f * Metre };
		skid = SkidEvent is null ? null : new WwiseLoop( SkidEvent ) { Distance = 50f * Metre, MinDistance = 3f * Metre };
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !drive.IsValid() ) return;
		if ( !prepared ) prepared = Prepare( new[] { EngineEvent, EngineStopEvent, HornEvent, SkidEvent, ImpactEvent } );
		var at = WorldPosition + Vector3.Up * 40f;

		// The engine: starts with a driver, dies without one
		bool want = drive.Running;
		if ( want && !running && engine is not null )
		{
			if ( engine.Start( at, oneShots: true ) ) running = true;
		}
		else if ( !want && running )
		{
			running = false;
			engine?.Stop();
			Play( EngineStopEvent, at, 1f, 60f );
		}
		if ( running && Rotor ) engine.Set( at, 0.9f * MathF.Sqrt( Math.Clamp( drive.Rev, 0f, 1f ) ), 0.55f + 0.5f * drive.Rev, drive.Rev );
		else if ( running ) engine.Set( at, 0.8f, 0.85f + 0.45f * drive.Rev, drive.Rev );

		Hold( horn, drive.Horn, at, 1f, 1f );
		float slip = Math.Clamp( drive.Slip, 0f, 1f );
		Hold( skid, slip > 0.05f, WorldPosition, slip, 0.9f + 0.2f * slip );
	}

	protected override void OnDestroy()
	{
		engine?.Stop();
		horn?.Stop();
		skid?.Stop();
	}

	static void Hold( WwiseLoop loop, bool on, Vector3 at, float volume, float pitch )
	{
		if ( loop is null ) return;
		if ( on && loop.Start( at, oneShots: false ) ) loop.Set( at, volume, pitch );
		else if ( !on ) loop.Stop();
	}

	// The knock: the host feels it, every machine hears it

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || sinceImpact < 0.3f ) return;
		float speed = MathF.Abs( collision.Contact.NormalSpeed );
		if ( speed < 3f * Metre ) return;
		sinceImpact = 0;
		Knock( collision.Contact.Point, Math.Clamp( speed / ( 15f * Metre ), 0.2f, 1f ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Knock( Vector3 point, float strength ) => Play( ImpactEvent, point, strength, 60f );

	// The game's events, from TPP's banks

	/// <summary>The TPP banks, or false while they load (or TPP isn't mounted).</summary>
	internal static bool Bank( out FoxMount mount, out CreatureSoundLoader.Bank bank )
	{
		bank = null;
		mount = MgsvEffects.Mount;
		if ( mount is null || Application.IsDedicatedServer ) return false;
		bank = TppSoundLoader.BankFor( mount );
		return bank is not null;
	}

	/// <summary>Starts decoding these events' sounds; false while the banks aren't ready.</summary>
	internal static bool Prepare( IEnumerable<string> events )
	{
		if ( !Bank( out var mount, out var bank ) ) return false;
		var ids = events.Where( e => !string.IsNullOrEmpty( e ) ).Select( EventId ).Where( bank.Library.HasEvent ).ToArray();
		if ( ids.Length > 0 ) CreatureSoundLoader.Prepare( mount, bank, ids );
		return true;
	}

	/// <summary>Host: <see cref="Play(string, Vector3, float, float)"/> on every machine (a round's blast, heard where it lands).</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	public static void PlayEverywhere( string eventName, Vector3 position, float volume, float metres ) => Play( eventName, position, volume, metres );

	const int MaxShots = 24;
	static readonly List<SoundHandle> shots = new();

	/// <summary>
	/// Plays one posting of a Wwise event at a point (this machine only), heard out to <paramref name="metres"/>; a sound
	/// not decoded yet is missed (and starts decoding).
	/// </summary>
	public static void Play( string eventName, Vector3 position, float volume, float metres )
	{
		if ( !string.IsNullOrEmpty( eventName ) ) Play( EventId( eventName ), null, position, volume, metres );
	}

	/// <summary>An event's id: its name hashed, or the number itself for an event no name is known for ("3776890950").</summary>
	internal static uint EventId( string eventName ) =>
		eventName.Length > 0 && char.IsDigit( eventName[0] ) && uint.TryParse( eventName, out var id ) ? id : WwiseBank.Fnv1Lower( eventName );

	/// <summary><see cref="Play(string, Vector3, float, float)"/> by the event's id, through these switches (a hoof's ground and gait).</summary>
	public static void Play( uint id, WwiseSwitches switches, Vector3 position, float volume, float metres )
	{
		volume *= Volume;
		if ( id == 0 || volume <= 0f || !Bank( out var mount, out var bank ) ) return;
		List<WwisePlay> plays;
		try { plays = bank.Player.Resolve( id, switches, new Random( Game.Random.Int( 0, int.MaxValue - 1 ) ) ); }
		catch ( Exception ) { return; }
		// Past the cap the oldest fade out, so a gun's every shot is heard whole and not only the first one's tail
		shots.RemoveAll( h => h is null || !h.IsValid() || !h.IsPlaying );
		while ( shots.Count > 0 && shots.Count + Math.Min( plays.Count, MaxShots ) > MaxShots )
		{
			shots[0].Stop( 0.1f );
			shots.RemoveAt( 0 );
		}
		var envelopes = WwiseActions.Of( bank.Library, id );
		foreach ( var play in plays )
		{
			if ( shots.Count >= MaxShots ) return;
			var file = CreatureSoundLoader.Sound( mount.Ident, CreatureSoundLoader.Clip( mount, bank, play.Wem ) );
			if ( file is null ) continue;
			MgsvSoundEnvelopes.Post( () =>
			{
				var handle = Sound.PlayFile( file, Math.Clamp( volume, 0f, 1f ), 1f );
				if ( handle is null || !handle.IsValid() ) return null;
				handle.Position = position;
				handle.Distance = metres * Metre;
				handle.MinDistance = MathF.Max( metres * 0.06f, 2f ) * Metre;
				return handle;
			}, envelopes.TryGetValue( play.Sound, out var envelope ) ? envelope : null, Math.Clamp( volume, 0f, 1f ), shots.Add );
		}
	}
}

/// <summary>
/// One Wwise event held as a loop (an engine, a horn, a skid, a turret turning): every sound one posting plays, the
/// steady ones looped, the ones that die away (a start, a stop) played once. With <see cref="Blend"/> the loops are
/// layers blended by a 0-1 value, dullest first (how bright each is: how often it crosses zero).
/// </summary>
internal sealed class WwiseLoop( string eventName )
{
	public bool Blend { get; init; }
	public float Distance { get; init; } = 2000f;
	public float MinDistance { get; init; } = 100f;

	List<SoundHandle> layers;
	int tries;

	public bool Playing => layers is not null;

	/// <summary>Starts it; false while its sounds decode (call again), true once playing (or when it plays nothing).</summary>
	public bool Start( Vector3 at, bool oneShots )
	{
		if ( layers is not null ) return true;
		if ( !MgsvVehicleSounds.Bank( out var mount, out var bank ) ) return false;
		uint id = WwiseBank.Fnv1Lower( eventName );
		if ( !bank.Library.HasEvent( id ) ) { layers = new(); return true; }
		List<WwisePlay> plays;
		try { plays = bank.Player.Resolve( id, null, new Random( 1 ) ); }
		catch ( Exception ) { layers = new(); return true; }
		var clips = plays.Select( p => CreatureSoundLoader.Clip( mount, bank, p.Wem ) ).ToList();
		// Wait for them to decode (a failed one stays missing: give up on it after a while)
		if ( clips.Any( c => c is null ) && ++tries < 300 ) return false;

		var found = new List<(VoiceClip Clip, float Brightness)>();
		// A held loop (no one-shots wanted) whose every sound fades out, as the minigun's short bursts the game repeats till
		// its stop event, loops them all rather than playing nothing
		bool allOnce = !oneShots && clips.Where( c => c is not null ).All( c => Shape( c ).Once );
		foreach ( var clip in clips.Where( c => c is not null ) )
		{
			var (once, brightness) = Shape( clip );
			if ( once && !allOnce )
			{
				if ( oneShots && CreatureSoundLoader.Sound( mount.Ident, clip ) is { } file && Sound.PlayFile( file, MgsvVehicleSounds.Volume, 1f ) is { } shot && shot.IsValid() )
				{
					shot.Position = at;
					shot.Distance = Distance;
					shot.MinDistance = MinDistance;
				}
				continue;
			}
			found.Add( (clip, brightness) );
		}
		layers = new();
		foreach ( var (clip, _) in found.OrderBy( f => f.Brightness ) )
		{
			if ( Looped( mount.Ident, clip ) is not { } file ) continue;
			var handle = Sound.PlayFile( file, 0f, 1f );
			if ( handle is null || !handle.IsValid() ) continue;
			handle.Position = at;
			handle.Distance = Distance;
			handle.MinDistance = MinDistance;
			layers.Add( handle );
		}
		return true;
	}

	/// <summary>Moves it and sets its volume and pitch; <paramref name="blend"/> (0-1) picks among blended layers.</summary>
	public void Set( Vector3 at, float volume, float pitch, float blend = 0f )
	{
		if ( layers is null ) return;
		int n = layers.Count;
		for ( int i = 0; i < n; i++ )
		{
			var handle = layers[i];
			if ( handle is null || !handle.IsValid() ) continue;
			float share = 1f;
			if ( Blend && n > 1 )
			{
				// Each layer peaks at its own share of the range and fades into its neighbours (the first holds below, the last above)
				float position = Math.Clamp( blend, 0f, 1f ) * ( n - 1 );
				share = Math.Clamp( 1f - MathF.Abs( position - i ), 0f, 1f );
			}
			handle.Position = at;
			handle.Volume = Math.Clamp( volume * share * MgsvVehicleSounds.Volume, 0f, 1f );
			handle.Pitch = pitch;
		}
	}

	public void Stop()
	{
		if ( layers is null ) return;
		foreach ( var handle in layers ) if ( handle is not null && handle.IsValid() ) handle.Stop( 0.15f );
		layers = null;
		tries = 0;
	}

	// What a sound is like, and its looping version, per decoded sound

	static readonly Dictionary<VoiceClip, (bool Once, float Brightness)> shapes = new();
	static readonly Dictionary<VoiceClip, SoundFile> loops = new();

	/// <summary>
	/// Whether it dies away (its last tenth of a second under 70% as loud as its first: a start, a stop), and how bright
	/// it is (zero crossings a second). Only 16-bit PCM can be read; anything else counts as a dull loop.
	/// </summary>
	static (bool Once, float Brightness) Shape( VoiceClip clip )
	{
		lock ( shapes )
		{
			if ( shapes.TryGetValue( clip, out var known ) ) return known;
			var shape = (false, 0f);
			if ( clip.Pcm && clip.Bits == 16 && clip.Data is { Length: > 64 } data && clip.Rate > 0 )
			{
				int channels = Math.Max( clip.Channels, 1 );
				int frames = data.Length / 2 / channels;
				int window = Math.Min( clip.Rate / 10, frames / 3 );
				short Sample( int frame ) => BitConverter.ToInt16( data, frame * channels * 2 );
				double Loudness( int from )
				{
					double sum = 0;
					for ( int i = 0; i < window; i++ ) { double s = Sample( from + i ); sum += s * s; }
					return Math.Sqrt( sum / Math.Max( window, 1 ) );
				}
				double start = Loudness( 0 ), end = Loudness( frames - window );
				int crossings = 0;
				for ( int i = 1; i < frames; i++ ) if ( ( Sample( i - 1 ) < 0 ) != ( Sample( i ) < 0 ) ) crossings++;
				shape = (start > 1 && end < start * 0.7, crossings / ( frames / (float)clip.Rate ));
			}
			shapes[clip] = shape;
			return shape;
		}
	}

	/// <summary>The looping playable sound of a decoded sound (made once on the main thread).</summary>
	internal static SoundFile Looped( string ident, VoiceClip clip )
	{
		lock ( loops )
		{
			if ( loops.TryGetValue( clip, out var known ) ) return known;
			SoundFile file = null;
			try
			{
				string name = $"mgsv/sfx/{ident}/{clip.Name}_loop";
				file = clip.Pcm
					? SoundFile.FromPcm( name + ".wav", clip.Data, new SoundFile.PcmOptions { Channels = clip.Channels, Rate = (uint)clip.Rate, Bits = clip.Bits, Loop = true } )
					: SoundFile.FromOgg( name + ".ogg", clip.Data, new SoundFile.LoadOptions { Loop = true } );
			}
			catch ( Exception e )
			{
				Log.Warning( $"MGSV vehicle sound {clip.Name}: couldn't loop it: {e.Message}" );
			}
			loops[clip] = file;
			return file;
		}
	}
}

/// <summary>
/// One sound file of an event looped by itself (a railgun's charging whine, its full-charge hum), its volume and pitch
/// set as it plays: the mount plays an event's sounds as they are, not the game's ramps on one of them.
/// </summary>
internal sealed class WemLoop( uint wem )
{
	public float Distance { get; init; } = 2000f;
	public float MinDistance { get; init; } = 100f;

	SoundHandle handle;
	int tries;

	public bool Playing => handle is not null && handle.IsValid();

	/// <summary>Starts decoding it (call ahead, so it's ready when wanted).</summary>
	public void Prepare()
	{
		if ( MgsvVehicleSounds.Bank( out var mount, out var bank ) ) CreatureSoundLoader.Clip( mount, bank, wem );
	}

	/// <summary>Plays it, or sets it as it plays; nothing while it decodes (it starts once decoded).</summary>
	public void Set( Vector3 at, float volume, float pitch )
	{
		if ( handle is null )
		{
			if ( tries > 600 || !MgsvVehicleSounds.Bank( out var mount, out var bank ) ) return;
			var clip = CreatureSoundLoader.Clip( mount, bank, wem );
			if ( clip is null ) { tries++; return; }
			if ( WwiseLoop.Looped( mount.Ident, clip ) is not { } file ) { tries = int.MaxValue; return; }
			handle = Sound.PlayFile( file, 0f, pitch );
			if ( handle is null || !handle.IsValid() ) { handle = null; return; }
			handle.Distance = Distance;
			handle.MinDistance = MinDistance;
		}
		if ( !handle.IsValid() ) return;
		handle.Position = at;
		handle.Volume = Math.Clamp( volume * MgsvVehicleSounds.Volume, 0f, 1f );
		handle.Pitch = pitch;
	}

	/// <summary>Lets it go, still playing (to fade it out by hand); null when it wasn't playing.</summary>
	public SoundHandle Release()
	{
		var released = handle is not null && handle.IsValid() ? handle : null;
		handle = null;
		tries = 0;
		return released;
	}

	public void Stop( float fade )
	{
		Release()?.Stop( fade );
	}
}
