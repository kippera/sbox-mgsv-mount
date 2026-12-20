using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// A Metal Gear Survive creature's own sounds: the sound events stored in its animations (footsteps, the wanderers'
/// rattle and groans, the creatures' breaths, roars and stamps), played from the game's banks
/// (<see cref="CreatureSoundLoader"/>) at their frame while the clip plays, from the bone or locator they name.
/// <para>
/// Networking: nothing is sent. A Survive creature's animation already runs on every machine from its synced state (the
/// host decides what it does; each client's renderer plays the same clip), so each machine fires the events its own
/// renderers pass, as the game does from its animation. Variant picks are seeded (deterministically) by the creature,
/// clip, frame and pass of the clip, so machines that watched the same passes agree on which footstep or groan plays;
/// the dedicated server plays nothing.
/// </para>
/// <para>
/// It follows its renderers' playheads frame to frame: a playhead that moves on fires the events it passed (a loop's
/// wrap fires the end of one pass and the start of the next, every pass; a clip's rate scales how fast it moves), a new
/// clip fires from its start, a jump back on a one-shot is a restart. Creatures beyond their size's hearing distance
/// (<see cref="SurviveSounds.HearingMetres"/>) post nothing; at most <see cref="MaxVoices"/> creature sounds play at once
/// (<see cref="PerCreature"/> each), so a horde can't take every voice.
/// </para>
/// </summary>
public sealed class CreatureSounds : Component
{
	/// <summary>Creature sounds on (1) or off (0).</summary>
	[ConVar( "survive_sounds", Help = "MG Survive creatures play their own sounds from their animations (1) or stay silent (0)" )]
	public static bool Audible { get; set; } = true;

	/// <summary>Logs every event a creature near the player posts: its clip, frame, event (named when a local name list was built in), bone and what played.</summary>
	[ConVar( "survive_sounds_debug", Help = "Log the sound events MG Survive creatures near you post (clip, frame, event, bone, sounds played)" )]
	public static bool Debug { get; set; }

	/// <summary>Creature sound volume (0-1).</summary>
	[ConVar( "survive_sounds_volume", Help = "Volume of MG Survive creatures' own sounds (0-1)" )]
	public static float Volume { get; set; } = 1f;

	/// <summary>Creature sounds playing at once, all creatures together (of the engine's 64 voices).</summary>
	public const int MaxVoices = 24;

	/// <summary>Sounds one creature plays at once (a footstep's heel and toe, a groan over a step).</summary>
	public const int PerCreature = 4;

	/// <summary>Metres from the listener within which <see cref="Debug"/> logs a creature's events.</summary>
	const float DebugMetres = 30f;

	/// <summary>The renderers whose clips post the sounds (one, or a statue's segments).</summary>
	[Property] public List<SkinnedModelRenderer> Parts { get; set; } = new();

	/// <summary>The creature's motion set (ssd_wanderer, ssd_kaiju ...): its hearing distance and switches.</summary>
	[Property] public string ProfileSet { get; set; }

	/// <summary>Its model code (zmb4 ...), when the model is a wanderer type the banks know.</summary>
	[Property] public string ModelCode { get; set; }

	static readonly List<(SoundHandle Handle, CreatureSounds Owner)> playing = new();

	sealed class Playhead
	{
		public string Name;
		public float Time = -1f;
		public bool Prepared;
		/// <summary>Passes of the current clip seen so far (wraps and restarts), part of the variant seed.</summary>
		public int Pass;
	}

	readonly List<Playhead> heads = new();
	readonly HashSet<(Model, string)> handled = new();
	WwiseSwitches walking, running;
	FoxMount mount;
	bool soldierLike;
	int seed;

	protected override void OnStart()
	{
		seed = GameObject.Id.GetHashCode();
		soldierLike = SurviveSounds.IsSoldierLike( ProfileSet );
		walking = SurviveSounds.SwitchesFor( ProfileSet, ModelCode, false );
		running = SurviveSounds.SwitchesFor( ProfileSet, ModelCode, true );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Parts is not { Count: > 0 } ) return;
		while ( heads.Count < Parts.Count ) heads.Add( new Playhead() );
		bool on = Audible && Volume > 0f;
		var listener = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
		float hearing = SurviveSounds.HearingMetres( ProfileSet ) * SoldierSettings.Metre;
		bool inRange = Scene.Camera.IsValid() && WorldPosition.Distance( listener ) < hearing;
		CreatureSoundLoader.Bank bank = null;
		// A chain's segments share one model and play the same clip together: one plays it, not each
		handled.Clear();

		for ( int i = 0; i < Parts.Count; i++ )
		{
			var part = Parts[i];
			var head = heads[i];
			if ( !part.IsValid() || !part.Enabled || !part.GameObject.Active || part.Model is null ) { head.Name = null; continue; }
			string name = part.Sequence.Name;
			float time = part.Sequence.Time;
			string lastName = head.Name;
			float lastTime = head.Time;
			head.Name = name;
			head.Time = time;
			if ( name != lastName ) head.Pass = 0;
			if ( !on || !inRange || string.IsNullOrEmpty( name ) ) continue;
			var tracks = CreatureSoundLoader.TracksOf( part.Model );
			if ( tracks is null || !tracks.TryGetValue( name, out var track ) || track.Events.Length == 0 ) continue;

			// The banks load (and the creature's sounds decode) the first time it is heard
			mount ??= CreatureSoundLoader.MountOf( part.Model );
			bank ??= CreatureSoundLoader.BankFor( mount );
			if ( bank is null ) continue;
			if ( !head.Prepared ) { head.Prepared = true; Prepare( bank, tracks ); }

			float duration = track.Duration;
			if ( duration <= 0f ) continue;
			bool looping = part.Sequence.Looping;
			if ( !handled.Add( (part.Model, name) ) ) continue;
			if ( name != lastName || lastTime < 0f )
			{
				// A new clip: from its start, when it began since the last frame (not one met mid-way, e.g. on coming into range)
				if ( time <= 0.25f ) Fire( bank, part, track, name, -1f, Position( time, duration, looping ), head.Pass + Cycle( time, duration, looping ) );
				continue;
			}
			if ( time >= lastTime )
			{
				// Moving on, maybe across a loop's end (a time that keeps counting past the clip's length)
				int fromCycle = Cycle( lastTime, duration, looping ), toCycle = Cycle( time, duration, looping );
				float from = Position( lastTime, duration, looping ), to = Position( time, duration, looping );
				if ( toCycle == fromCycle ) Fire( bank, part, track, name, from, to, head.Pass + toCycle );
				else if ( looping && toCycle - fromCycle <= 2 )
				{
					Fire( bank, part, track, name, from, duration, head.Pass + fromCycle );
					Fire( bank, part, track, name, -1f, to, head.Pass + toCycle );
				}
				continue;
			}
			// Back: a loop's wrap (the time kept within the clip), or a one-shot started again: the next pass
			float now = Position( time, duration, looping ), before = Position( lastTime, duration, looping );
			int pass = head.Pass + Cycle( lastTime, duration, looping );
			if ( looping ) Fire( bank, part, track, name, before, duration, pass );
			head.Pass = pass + 1 - Cycle( time, duration, looping );
			Fire( bank, part, track, name, -1f, now, pass + 1 );
		}
	}

	static float Position( float time, float duration, bool looping )
		=> looping ? time % duration : Math.Min( time, duration );

	static int Cycle( float time, float duration, bool looping )
		=> looping && time > 0f ? (int)( time / duration ) : 0;

	/// <summary>Starts decoding everything this creature's clips can play, so its first sounds aren't missed.</summary>
	void Prepare( CreatureSoundLoader.Bank bank, Dictionary<string, CreatureSoundLoader.ClipTrack> tracks )
	{
		var events = new HashSet<uint>();
		foreach ( var track in tracks.Values )
			foreach ( var sound in track.Events )
			{
				uint id = EventOf( bank, sound );
				if ( id != 0 ) events.Add( id );
			}
		CreatureSoundLoader.Prepare( mount, bank, events );
	}

	uint EventOf( CreatureSoundLoader.Bank bank, ClipSoundEvent sound )
		=> SurviveSounds.EventFor( sound, bank.Setup, soldierLike ? bank.Soldier : null, bank.Library.HasEvent );

	/// <summary>Posts the events in (<paramref name="from"/>, <paramref name="to"/>] seconds of the clip.</summary>
	void Fire( CreatureSoundLoader.Bank bank, SkinnedModelRenderer part, CreatureSoundLoader.ClipTrack track, string clip, float from, float to, int pass )
	{
		foreach ( var sound in track.Events )
		{
			float at = sound.Frame / track.FrameRate;
			if ( at <= from || at > to ) continue;
			Post( bank, part, clip, sound, pass );
		}
	}

	void Post( CreatureSoundLoader.Bank bank, SkinnedModelRenderer part, string clip, ClipSoundEvent sound, int pass )
	{
		uint id = EventOf( bank, sound );
		if ( id == 0 ) return;
		var switches = SurviveSounds.IsFast( clip ) ? running : walking;
		var random = new Random( Seed( seed, clip, sound.Frame, pass ) );
		List<WwisePlay> plays;
		try { plays = bank.Player.Resolve( id, switches, random ); }
		catch ( Exception ) { return; }

		// Where it plays, relative to the part it then follows (the handle's follower places it at the part's transform
		// times this every tick, so a world position set once would be lost): the bone's offset as posted, else the root
		var root = part.GameObject.WorldTransform;
		var where = part.WorldPosition;
		var local = global::Transform.Zero;
		if ( !string.IsNullOrEmpty( sound.Bone ) && part.TryGetBoneTransform( sound.Bone, out var bone ) )
		{
			where = bone.Position;
			local = root.ToLocal( bone );
		}
		int played = 0;
		Prune();
		int mine = 0;
		foreach ( var p in playing ) if ( p.Owner == this ) mine++;
		foreach ( var play in plays )
		{
			if ( playing.Count >= MaxVoices || mine >= PerCreature ) break;
			var decoded = CreatureSoundLoader.Clip( mount, bank, play.Wem );
			var file = CreatureSoundLoader.Sound( mount.Ident, decoded );
			if ( file is null ) continue;
			var handle = Sound.PlayFile( file, Math.Clamp( Volume, 0f, 1f ), 1f );
			if ( handle is null || !handle.IsValid() ) continue;
			handle.Position = where;
			handle.Parent = part.GameObject;
			handle.FollowParent = true;
			handle.LocalTransform = local;
			handle.Distance = SurviveSounds.HearingMetres( ProfileSet ) * SoldierSettings.Metre;
			handle.MinDistance = SurviveSounds.FullVolumeMetres( ProfileSet ) * SoldierSettings.Metre;
			playing.Add( (handle, this) );
			mine++;
			played++;
		}

		if ( Debug && Scene.Camera.IsValid() && where.Distance( Scene.Camera.WorldPosition ) < DebugMetres * SoldierSettings.Metre )
			Log.Info( $"survive sound: {GameObject.Name} {clip} f{sound.Frame}: {bank.Names.Show( id )}"
				+ $"{( sound.AnimEvent is null ? "" : $" ({sound.AnimEvent})" )} at {sound.Bone ?? "root"}: {played} of {plays.Count} played" );
	}

	/// <summary>
	/// The variant seed of one posting: FNV-1a over the creature, clip, frame and pass, the same on every machine and run
	/// (HashCode.Combine and string hashes are randomised per process). GameObject.Id's Guid hash is deterministic.
	/// </summary>
	static int Seed( int creature, string clip, int frame, int pass )
	{
		uint h = 2166136261;
		void Mix( uint value )
		{
			for ( int i = 0; i < 4; i++ ) { h ^= ( value >> ( 8 * i ) ) & 0xFF; h *= 16777619; }
		}
		Mix( (uint)creature );
		foreach ( char c in clip ?? "" ) Mix( c );
		Mix( (uint)frame );
		Mix( (uint)pass );
		return (int)h;
	}

	static void Prune()
	{
		for ( int i = playing.Count - 1; i >= 0; i-- )
		{
			var h = playing[i].Handle;
			if ( h is null || !h.IsValid() || !h.IsPlaying ) playing.RemoveAt( i );
		}
	}
}
