using System.Threading.Tasks;
using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// What a level sounds like all round (<see cref="MapAmbience"/>): the wind and the rain, the ground one stands on, the room
/// one is in, and whatever hums, drips or flaps nearby, with the volumes, pitches and distances of the game's banks. On this
/// machine only, for its camera; nothing goes over the network. s&amp;box's sounds have no filter to turn while they play, so
/// what grows duller indoors fades over to a duller copy of itself.
/// </summary>
[Title( "MGSV Map Ambience" ), Category( "Metal Gear Solid V" ), Icon( "graphic_eq" )]
public sealed class MgsvMapAmbience : Component
{
	[ConVar( "mgsv_map_ambience", ConVarFlags.Saved, Help = "Background sound of MGSV maps (wind, rain, rooms, machines): 1 as in the game, 0 none" )]
	public static float Loudness { get; set; } = 1;

	/// <summary>It rains, and blows harder.</summary>
	[Property] public bool Rainy { get; set; }

	const float Metre = FmdlCoordinates.Scale;

	/// <summary>Seconds from one place's sound to another's: the areas' own fades.</summary>
	const float Fade = 2;

	/// <summary>How much duller the dull copy of a sound is (0-100), and how much of a sound in another room is heard.</summary>
	const float Duller = 45, ThroughWalls = 0.4f;

	const int MostVoices = 8;

	sealed class Voice
	{
		public AmbientShot Shot;
		public SoundHandle Clear, Dull;
	}

	/// <summary>A part of an event as it plays.</summary>
	sealed class Playing
	{
		public AmbientPart Part;
		public List<(uint Wem, float LowPass)> Recordings;
		public readonly List<Voice> Voices = new();
		public readonly List<(float At, AmbientShot Shot)> Due = new();
		public float Next;
		public bool Started;
	}

	/// <summary>An event that is or may be heard: everywhere, or at its source.</summary>
	sealed class Emitter
	{
		public MapSoundSource Source;
		public MapSoundArea[] SourceAreas;

		/// <summary>The area whose own sound this is; null for any other.</summary>
		public MapSoundArea Room;
		public List<Playing> Parts;
		public float Share, Wanted;
	}

	/// <summary>All of it, read on a worker.</summary>
	sealed class Loaded
	{
		public MapAmbience Map;
		public WwiseNodes Nodes;
		public readonly Dictionary<string, AmbientEvent> Events = new();
		public List<Emitter> Placed = new();
	}

	FoxMount mount;
	CreatureSoundLoader.Bank bank;
	Task<Loaded> loading;
	Loaded loaded;
	Emitter situation;
	readonly Dictionary<string, Emitter> ground = new();
	readonly Dictionary<MapSoundArea, Emitter> rooms = new();
	readonly AmbientValues values = new();
	readonly Random random = new();
	float inOut = MapAmbience.Outdoors, wind;
	bool failed;
	RealTimeUntil next;
	RealTimeSince sinceHeard;

	protected override void OnUpdate()
	{
		if ( failed || Application.IsDedicatedServer || !next ) return;
		next = 0.04f;
		if ( Loudness <= 0 )
		{
			Silence();
			return;
		}
		if ( loaded is null && !Load() ) return;
		if ( mount.Files != bank.Files )
		{
			Silence();
			loaded = null;
			return;
		}
		if ( Scene.Camera is { } camera ) Hear( camera.WorldPosition );
	}

	protected override void OnDisabled() => Silence();

	bool Load()
	{
		if ( loading is null )
		{
			var environment = GetComponent<MgsvMapEnvironment>();
			mount = Sandbox.Mounting.Directory.Get( environment?.Mount ) as FoxMount;
			var map = MapCatalog.Find( environment?.Map );
			if ( mount is null || map is null ) { failed = true; return false; }
			if ( MgsvMapSounds.BankFor( mount ) is not { } banks ) return false;
			bank = banks;
			loading = GameTask.RunInThreadAsync( () => Read( mount, banks, map ) );
			return false;
		}
		if ( !loading.IsCompleted ) return false;
		var task = loading;
		loading = null;
		if ( task.IsFaulted || task.Result is null )
		{
			failed = true;
			Log.Warning( $"No background sound: {task.Exception?.InnerException?.Message ?? "the level has none"}" );
			return false;
		}
		loaded = task.Result;
		thunders.Clear();
		situation = For( loaded.Map.Situation );
		ground.Clear();
		rooms.Clear();
		return true;
	}

	static Loaded Read( FoxMount mount, CreatureSoundLoader.Bank bank, MapEntry map )
	{
		var names = new FoxDataNames();
		names.AddKnownPaths( mount.Files, mount.Packages );
		if ( MapAmbience.Read( map, mount.Packages, names ) is not { } ambience ) return null;
		foreach ( var problem in ambience.Problems.Take( 5 ) ) Log.Warning( $"{mount.LogName}: {map.Title}: {problem}" );
		var result = new Loaded { Map = ambience, Nodes = new WwiseNodes( bank.Library ) };
		foreach ( var name in ambience.Events() )
			if ( AmbientEvent.Read( bank.Library, result.Nodes, name ) is { } ev ) result.Events[name] = ev;
		foreach ( var source in ambience.Sources )
			if ( result.Events.ContainsKey( source.Event ) )
				result.Placed.Add( new Emitter { Source = source, SourceAreas = source.Shapes.Select( s => ambience.AreaAt( s.Centre ) ).ToArray() } );
		return result;
	}

	Emitter For( string name, MapSoundArea room = null )
		=> name is not null && loaded.Events.ContainsKey( name ) ? new Emitter { Room = room, Parts = Parts( name ) } : null;

	List<Playing> Parts( string name )
		=> loaded.Events[name].Parts.Select( p => new Playing { Part = p, Recordings = p.Recordings( loaded.Nodes ) } ).ToList();

	void Hear( Vector3 ear )
	{
		var place = new System.Numerics.Vector3( ear.y, ear.z, ear.x ) / Metre;
		var map = loaded.Map;
		var area = map.AreaAt( place );
		var (first, second, share) = map.GroundAt( place );

		float step = Math.Min( sinceHeard, 0.2f );
		sinceHeard = 0;
		float outside = area?.ObjectInOut ?? map.GroundInOut[first] * (1 - share) + map.GroundInOut[second] * share;
		inOut = inOut.Approach( outside, step * MapAmbience.Outdoors / Fade );
		// The night's wind is a storm's; how the game has it change isn't known
		wind = Math.Clamp( (Rainy ? 10 : map.Breeze) + 6 * (Sandbox.Utility.Noise.Perlin( RealTime.Now * 12, 7 ) - 0.5f) * 2, 0, 100 );
		values.Set( MapAmbience.Rain, Rainy ? 100 : 0 );
		values.Set( MapAmbience.Wind, wind );
		values.Set( MapAmbience.WindDirection, 55 );
		values.Set( MapAmbience.Height, place.Y );
		values.Set( MapAmbience.Clock, map.Quarter );

		// Which are wanted: two kinds of ground share one loudness, a room's own sound comes on top
		foreach ( var emitter in ground.Values ) emitter.Wanted = 0;
		foreach ( var emitter in rooms.Values ) emitter.Wanted = 0;
		Want( map.Ground[first], 1 - share );
		Want( map.Ground[second], share );
		if ( area?.Event is { } own )
		{
			if ( !rooms.TryGetValue( area, out var room ) && For( own, area ) is { } made ) rooms[area] = room = made;
			if ( room is not null ) room.Wanted = 1;
		}

		if ( situation is not null )
		{
			situation.Wanted = 1;
			Play( situation, step, inOut, -1, default );
		}
		values.Set( MapAmbience.Loudness, map.GroundLoudness );
		foreach ( var emitter in ground.Values ) Play( emitter, step, inOut, -1, default );
		values.Set( MapAmbience.Loudness, 1 );
		foreach ( var (_, emitter) in rooms ) Play( emitter, step, emitter.Room.AmbientInOut, -1, default );
		Rumble();
		foreach ( var emitter in loaded.Placed )
		{
			float metres = float.MaxValue;
			System.Numerics.Vector3 at = default;
			int which = 0;
			for ( int i = 0; i < emitter.Source.Shapes.Count; i++ )
			{
				var nearest = emitter.Source.Shapes[i].Nearest( place );
				float distance = System.Numerics.Vector3.Distance( nearest, place );
				if ( distance >= metres ) continue;
				(metres, at, which) = (distance, nearest, i);
			}
			emitter.Wanted = metres > emitter.Source.Range ? 0 : emitter.SourceAreas[which] is { } inside && inside != area ? ThroughWalls : 1;
			if ( emitter.Wanted <= 0 && emitter.Parts is null ) continue;
			emitter.Parts ??= Parts( emitter.Source.Event );
			Play( emitter, step, inOut, metres, new Vector3( at.Z, at.X, at.Y ) * Metre );
		}
	}

	// ---- Thunder

	readonly List<(float At, float Power, AmbientEvent Event)> claps = new();
	readonly List<(Playing Playing, float Power)> thunder = new();
	readonly Dictionary<string, AmbientEvent> thunders = new();

	/// <summary>
	/// A thunder <paramref name="seconds"/> from now, louder and higher the more <paramref name="power"/> (0-1) it has. The first of
	/// the events that plays anything is it.
	/// </summary>
	internal void Thunder( IEnumerable<string> events, float power, float seconds )
	{
		if ( loaded is null || Loudness <= 0 ) return;
		foreach ( var name in events )
		{
			if ( !thunders.TryGetValue( name, out var ev ) ) thunders[name] = ev = AmbientEvent.Read( bank.Library, loaded.Nodes, name );
			if ( ev is null ) continue;
			claps.Add( (RealTime.Now + seconds, power, ev) );
			return;
		}
	}

	/// <summary>One clap each: the game's event would go on for ever.</summary>
	void Rumble()
	{
		float now = RealTime.Now;
		for ( int i = claps.Count - 1; i >= 0; i-- )
		{
			var (when, power, ev) = claps[i];
			if ( now < when || thunder.Count >= 6 ) continue;
			var playing = new Playing { Part = ev.Parts[0], Recordings = ev.Parts[0].Recordings( loaded.Nodes ) };
			Choose( playing, now, false );
			if ( !playing.Started ) continue;
			claps.RemoveAt( i );
			foreach ( var (_, shot) in playing.Due )
			{
				// The nearer, the less it is drawn out and the clearer
				shot.Pitch *= 1 - power * 0.8f;
				playing.Voices.Add( new Voice { Shot = shot } );
			}
			thunder.Add( (playing, power) );
		}
		// Indoors it comes through the walls
		float outdoors = Math.Clamp( inOut / MapAmbience.Outdoors, 0, 1 );
		values.Set( MapAmbience.InOut, inOut );
		for ( int i = thunder.Count - 1; i >= 0; i-- )
		{
			var (playing, power) = thunder[i];
			var (gain, pitch, dull) = values.Of( playing.Part.Chain );
			gain *= Loudness * (0.35f + 1.15f * power) * (0.3f + 0.7f * outdoors);
			for ( int v = playing.Voices.Count - 1; v >= 0; v-- )
				if ( !Sound( playing.Voices[v], gain, pitch, dull + (1 - outdoors) * Duller, false, -1, default ) ) playing.Voices.RemoveAt( v );
			if ( playing.Voices.Count == 0 ) thunder.RemoveAt( i );
		}
	}

	void Want( string name, float share )
	{
		if ( name is null || share <= 0 ) return;
		if ( !ground.TryGetValue( name, out var emitter ) )
		{
			if ( For( name ) is not { } made ) return;
			ground[name] = emitter = made;
		}
		emitter.Wanted = MathF.Min( 1, MathF.Sqrt( emitter.Wanted * emitter.Wanted + share ) );
	}

	/// <summary>Keeps an event going: heard alike everywhere when <paramref name="metres"/> is below 0.</summary>
	void Play( Emitter emitter, float step, float inside, float metres, Vector3 at )
	{
		emitter.Share = emitter.Share.Approach( emitter.Wanted, step / Fade );
		if ( emitter.Share <= 0 )
		{
			End( emitter );
			return;
		}
		values.Set( MapAmbience.InOut, inside );
		bool placed = metres >= 0;
		float now = RealTime.Now;
		foreach ( var playing in emitter.Parts )
		{
			var part = playing.Part;
			var (gain, pitch, dull) = values.Of( part.Chain );
			gain *= emitter.Share * Loudness;
			if ( placed && part.Fading is { } fading )
			{
				if ( metres > part.Reach ) gain = 0;
				else gain *= Math.Clamp( 1 + fading.At( metres ), 0, 1 );
			}
			if ( placed && gain <= 0.001f && playing.Voices.Count > 0 && !part.Repeats )
			{
				// Too far off to hear: it starts over when near again
				Stop( playing );
				continue;
			}
			if ( gain > 0.001f && !playing.Started || playing.Started && part.Repeats && now >= playing.Next ) Choose( playing, now, placed );
			for ( int i = playing.Due.Count - 1; i >= 0; i-- )
			{
				var (when, shot) = playing.Due[i];
				if ( now < when ) continue;
				playing.Due.RemoveAt( i );
				if ( gain > 0.001f && playing.Voices.Count < MostVoices || shot.Endless ) playing.Voices.Add( new Voice { Shot = shot } );
			}
			for ( int i = playing.Voices.Count - 1; i >= 0; i-- )
				if ( !Sound( playing.Voices[i], gain, pitch, dull, placed, metres, at ) ) playing.Voices.RemoveAt( i );
		}
	}

	void Choose( Playing playing, float now, bool placed )
	{
		// How long each lasts must be known first
		bool ready = true;
		foreach ( var (wem, low) in playing.Recordings ) ready &= Clip( wem, low, placed, out _ );
		if ( !ready ) return;
		float LengthOf( uint wem )
		{
			foreach ( var (known, low) in playing.Recordings )
				if ( known == wem ) return Clip( wem, low, placed, out var clip ) && clip is not null ? clip.Seconds : 0;
			return 0;
		}
		var shots = playing.Part.Choose( loaded.Nodes, random, LengthOf, out float length );
		foreach ( var shot in shots ) playing.Due.Add( (now + shot.Delay, shot) );
		// A turn missed (the game stood still) isn't made up for
		playing.Next = Math.Max( playing.Started ? playing.Next : now, now - 0.1f ) + playing.Part.Next( length, random );
		playing.Started = true;
	}

	/// <summary>Sets a voice as it should be now, starting it when it hasn't; false when it is over.</summary>
	bool Sound( Voice voice, float gain, float pitch, float dull, bool placed, float metres, Vector3 at )
	{
		var shot = voice.Shot;
		var own = values.Of( shot.Chain );
		gain *= own.Gain * MathF.Pow( 10, shot.Volume / 20 );
		float muffled = Math.Clamp( (dull + own.LowPass) / Duller, 0, 1 );
		if ( !shot.Endless )
		{
			// Short ones are one or the other
			if ( voice.Clear is null && voice.Dull is null )
			{
				if ( !(muffled > 0.5f ? Start( ref voice.Dull, shot, true, placed ) : Start( ref voice.Clear, shot, false, placed )) ) return true;
			}
			muffled = voice.Dull is null ? 0 : 1;
		}
		else
		{
			if ( voice.Clear is null && muffled < 1 && !Start( ref voice.Clear, shot, false, placed ) ) return true;
			if ( voice.Dull is null && muffled > 0.05f ) Start( ref voice.Dull, shot, true, placed );
			if ( voice.Dull is null ) muffled = 0;
		}
		float speed = MathF.Pow( 2, (pitch + own.Pitch + shot.Pitch) / 1200 );
		bool goes = Set( voice.Clear, gain * (1 - muffled), speed, placed, metres, at );
		return Set( voice.Dull, gain * muffled, speed, placed, metres, at ) || goes;
	}

	static bool Set( SoundHandle handle, float volume, float speed, bool placed, float metres, Vector3 at )
	{
		if ( handle is null || !handle.IsValid() || handle.IsStopped ) return false;
		handle.Volume = Math.Clamp( volume, 0, 2 );
		handle.Pitch = Math.Clamp( speed, 0.1f, 4 );
		if ( !placed ) return true;
		handle.Position = at;
		// Inside what makes it, it is all round
		handle.SpacialBlend = Math.Clamp( metres / 3, 0, 1 );
		return true;
	}

	/// <summary>False while its recording is still being made ready.</summary>
	bool Start( ref SoundHandle handle, AmbientShot shot, bool dull, bool placed )
	{
		if ( !Clip( shot.Wem, shot.LowPass + (dull ? Duller : 0), placed, out var clip ) ) return false;
		var file = clip is null ? null : shot.Endless ? Npc.WwiseLoop.Looped( mount.Ident, clip ) : CreatureSoundLoader.Sound( mount.Ident, clip );
		handle = file is null ? null : Sandbox.Sound.PlayFile( file, 0, 1 );
		if ( handle is null || !handle.IsValid() )
		{
			handle = null;
			return true;
		}
		// How loud it is here is worked out from the banks; the engine only gives it a direction
		handle.DistanceAttenuation = false;
		handle.Distance = 400 * Metre;
		handle.OcclusionEnabled = false;
		handle.AirAbsorption = false;
		handle.DopplerScale = 0;
		handle.ReverbEnabled = placed;
		if ( placed ) return true;
		handle.ListenLocal = true;
		handle.SpacialBlend = 0;
		return true;
	}

	static void Stop( Playing playing )
	{
		foreach ( var voice in playing.Voices )
		{
			if ( voice.Clear is { } clear && clear.IsValid() ) clear.Stop( 0.2f );
			if ( voice.Dull is { } dull && dull.IsValid() ) dull.Stop( 0.2f );
		}
		playing.Voices.Clear();
		playing.Due.Clear();
		playing.Started = false;
	}

	static void End( Emitter emitter )
	{
		emitter.Share = 0;
		if ( emitter.Parts is null ) return;
		foreach ( var playing in emitter.Parts )
			if ( playing.Started || playing.Voices.Count > 0 ) Stop( playing );
	}

	void Silence()
	{
		foreach ( var (playing, _) in thunder ) Stop( playing );
		thunder.Clear();
		claps.Clear();
		if ( situation is not null ) End( situation );
		foreach ( var emitter in ground.Values ) End( emitter );
		foreach ( var emitter in rooms.Values ) End( emitter );
		if ( loaded is null ) return;
		foreach ( var emitter in loaded.Placed ) End( emitter );
	}

	/// <summary>Recordings made ready, kept for the next time the level is played: with two channels all round, one when placed.</summary>
	static readonly Dictionary<(uint Wem, int Dull, bool Placed), Task<VoiceClip>> clips = new();
	static FileIndex clipFiles;

	/// <summary>False while it is being made ready on a worker; <paramref name="clip"/> is null when it can't be.</summary>
	bool Clip( uint wem, float lowPass, bool placed, out VoiceClip clip )
	{
		clip = null;
		if ( clipFiles != bank.Files )
		{
			clips.Clear();
			clipFiles = bank.Files;
		}
		int dull = (int)MathF.Round( Math.Clamp( lowPass, 0, 100 ) / 5 ) * 5;
		var key = (wem, dull, placed);
		if ( !clips.TryGetValue( key, out var task ) )
		{
			var (library, books) = (bank.Library, bank.Books);
			clips[key] = GameTask.RunInThreadAsync( () => Decode( library, books, wem, dull, placed ) );
			return false;
		}
		if ( !task.IsCompleted ) return false;
		clip = task.IsFaulted ? null : task.Result;
		return true;
	}

	static VoiceClip Decode( SoundLibrary library, WwiseCodebooks books, uint wem, int dull, bool placed )
	{
		if ( library.ReadWem( wem ) is not { } data ) return null;
		var clip = WwiseAudio.Decode( data, $"amb_{wem}_{dull}{(placed ? "_1" : "")}", books, placed ? 1 : 2, out _ );
		if ( dull > 0 && clip is { Pcm: true, Bits: 16 } ) clip.Data = AmbientFilter.LowPass( clip.Data, clip.Channels, clip.Rate, dull );
		return clip;
	}
}
