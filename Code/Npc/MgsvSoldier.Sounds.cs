using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// A soldier's own sounds from his animations: the sound events stored in the game's clips (footsteps and the suit's
/// rattle as he walks, runs and turns; a radio's click, a reload's clatter, a body hitting the ground on a knockdown),
/// played from TPP's banks (<see cref="TppSoundLoader"/>; GZ soldiers too when TPP is mounted).
/// <para>
/// Under his animation graph the events are baked into the graph's clips (<see cref="SoldierSoundCue"/>) and the renderer
/// fires them as the graph samples them, so blends, cross-fades and one-shots post what they play. A blend samples
/// several clips at once (the eight-way ready walk), so the same anim event within <see cref="Echo"/> seconds plays
/// once. Playing clips by name instead (mgsv_ai_animgraph 0), the renderer's sequence playhead is followed.
/// </para>
/// <para>
/// Footsteps take the step from his gait (walk, crouched walk, run) and the surface from the ground under him (an s&amp;box
/// surface name to SoundTppSoldier.lua's symbols: soil, rock, grass, gravel, wood, iron, tin, cloth). Nothing is
/// networked: each machine plays what its own renderer samples. Beyond <see cref="HearingMetres"/> from the listener
/// nothing plays; at most <see cref="MaxVoices"/> soldier sounds at once, <see cref="PerSoldier"/> each.
/// </para>
/// </summary>
public sealed partial class MgsvSoldier : Component.IAnimationEvent
{
	[ConVar( "mgsv_soldier_sounds", Help = "MGSV soldiers play the sounds in their animations: footsteps, gear, foley (1) or stay quiet (0)" )]
	public static bool AnimationSounds { get; set; } = true;

	[ConVar( "mgsv_soldier_sounds_volume", Help = "Volume of MGSV soldiers' footsteps and foley (0-1)" )]
	public static float AnimationSoundVolume { get; set; } = 1f;

	[ConVar( "mgsv_soldier_sounds_debug", Help = "Log the animation sound events MGSV soldiers near you post" )]
	public static bool AnimationSoundDebug { get; set; }

	const float HearingMetres = 40f, FullVolumeMetres = 2f, Echo = 0.2f, DebugMetres = 25f;
	const int MaxVoices = 24, PerSoldier = 3;

	static readonly List<(SoundHandle Handle, MgsvSoldier Owner)> soundsPlaying = new();
	readonly Dictionary<string, float> lastCue = new();
	string groundSymbol;
	TimeSince sinceGround = 10f;
	bool soundsPrepared;

	// Following the renderer's sequence (clips by name)
	string sequenceName;
	float sequenceTime = -1f;

	void Component.IAnimationEvent.OnAnimationEvent( Sandbox.Animation.AnimationEvent data )
	{
		if ( data is SoldierSoundCue cue ) Cue( cue.Wwise, cue.Anim, cue.Bone, cue.Role, cue.Frame );
	}

	/// <summary>Clips by name (no graph): the events the renderer's sequence passed since the last frame.</summary>
	void FollowSequence()
	{
		if ( !Renderer.IsValid() || Renderer.UseAnimGraph ) { sequenceName = null; return; }
		string name = Renderer.Sequence.Name;
		float time = Renderer.Sequence.Time;
		string lastName = sequenceName;
		float lastTime = sequenceTime;
		sequenceName = name;
		sequenceTime = time;
		if ( string.IsNullOrEmpty( name ) || !Audible() ) return;
		var tracks = CreatureSoundLoader.TracksOf( Renderer.Model );
		if ( tracks is null || !tracks.TryGetValue( name, out var track ) || track.Events.Length == 0 || track.Duration <= 0f ) return;
		float duration = track.Duration;
		float Wrap( float t ) => Renderer.Sequence.Looping ? t % duration : Math.Min( t, duration );
		float from, to = Wrap( time );
		if ( name != lastName || lastTime < 0f ) { if ( time > 0.25f ) return; from = -1f; }
		else from = Wrap( lastTime );
		foreach ( var sound in track.Events )
		{
			float at = sound.Frame / track.FrameRate;
			// Forward, or across a loop's wrap (the end of one pass, then the start of the next)
			bool passed = to >= from ? at > from && at <= to : at > from || at <= to;
			if ( passed ) Cue( sound.WwiseEvent, sound.AnimEvent, sound.Bone, name, sound.Frame );
		}
	}

	bool Audible() => AnimationSounds && AnimationSoundVolume > 0f && !Application.IsDedicatedServer && Scene.Camera.IsValid()
		&& WorldPosition.Distance( Scene.Camera.WorldPosition ) < HearingMetres * SoldierSettings.Metre;

	void Cue( uint wwise, string anim, string bone, string role, int frame )
	{
		if ( !Audible() ) return;
		// A blend samples the same step from several clips: once
		string key = anim ?? wwise.ToString();
		float now = Time.Now;
		if ( lastCue.TryGetValue( key, out float last ) && now - last < Echo && now >= last ) return;
		lastCue[key] = now;

		var mount = Effects.MgsvEffects.Mount;
		if ( TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		if ( !soundsPrepared ) { soundsPrepared = true; PrepareSounds( mount, bank ); }
		uint id = SurviveSounds.EventFor( new ClipSoundEvent { WwiseEvent = wwise, AnimEvent = anim }, bank.Setup, bank.Soldier, bank.Library.HasEvent );
		if ( id == 0 ) return;
		List<WwisePlay> plays;
		try { plays = bank.Player.Resolve( id, TppSounds.SoldierSwitches( Ground(), Step() ), new Random( Game.Random.Int( 0, int.MaxValue - 1 ) ) ); }
		catch ( Exception ) { return; }

		var root = Renderer.IsValid() ? Renderer.GameObject : GameObject;
		var where = root.WorldPosition;
		var local = global::Transform.Zero;
		if ( !string.IsNullOrEmpty( bone ) && Renderer.IsValid() && Renderer.TryGetBoneTransform( bone, out var at ) )
		{
			where = at.Position;
			local = root.WorldTransform.ToLocal( at );
		}
		soundsPlaying.RemoveAll( p => p.Handle is null || !p.Handle.IsValid() || !p.Handle.IsPlaying );
		int mine = soundsPlaying.Count( p => p.Owner == this ), played = 0;
		foreach ( var play in plays )
		{
			if ( soundsPlaying.Count >= MaxVoices || mine >= PerSoldier ) break;
			var file = CreatureSoundLoader.Sound( mount.Ident, CreatureSoundLoader.Clip( mount, bank, play.Wem ) );
			if ( file is null ) continue;
			var handle = Sound.PlayFile( file, Math.Clamp( AnimationSoundVolume, 0f, 1f ), 1f );
			if ( handle is null || !handle.IsValid() ) continue;
			handle.Position = where;
			handle.Parent = root;
			handle.FollowParent = true;
			handle.LocalTransform = local;
			handle.Distance = HearingMetres * SoldierSettings.Metre;
			handle.MinDistance = FullVolumeMetres * SoldierSettings.Metre;
			soundsPlaying.Add( (handle, this) );
			mine++;
			played++;
		}
		if ( AnimationSoundDebug && where.Distance( Scene.Camera.WorldPosition ) < DebugMetres * SoldierSettings.Metre )
			Log.Info( $"mgsv soldier sound: {DisplayName} {role} f{frame}: {bank.Names.Show( id )}{( anim is null ? "" : $" ({anim})" )} "
				+ $"at {bone ?? "root"}, {Ground()}_{Step()}: {played} of {plays.Count} played" );
	}

	/// <summary>
	/// Starts decoding his one-shots' sounds (reload, radio, a knockdown's body fall), so the first isn't missed. Footsteps
	/// aren't: their switches reach hundreds of sounds, and a missed first step goes unnoticed.
	/// </summary>
	void PrepareSounds( FoxMount mount, CreatureSoundLoader.Bank bank )
	{
		var tracks = Renderer.IsValid() ? CreatureSoundLoader.TracksOf( Renderer.Model ) : null;
		if ( tracks is null ) return;
		var events = new HashSet<uint>();
		foreach ( var track in tracks.Values )
			foreach ( var sound in track.Events )
				if ( sound.AnimEvent is null && sound.WwiseEvent != 0 ) events.Add( sound.WwiseEvent );
		CreatureSoundLoader.Prepare( mount, bank, events );
	}

	/// <summary>The step his footsteps and rattle take: run, crouched walk or walk.</summary>
	string Step()
	{
		if ( smoothedSpeed > ( WalkSpeed + RunSpeed ) * 0.5f ) return Crouched ? "RnC" : "Rn";
		return Crouched ? "WkC" : "Wk";
	}

	/// <summary>The ground's surface symbol under him (traced at most twice a second).</summary>
	string Ground()
	{
		if ( groundSymbol is not null && sinceGround < 0.5f ) return groundSymbol;
		sinceGround = 0f;
		var trace = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16f, WorldPosition + Vector3.Down * 32f ).IgnoreGameObjectHierarchy( GameObject ).Run();
		groundSymbol = TppSounds.SurfaceFor( trace.Hit ? trace.Surface?.ResourceName : null );
		return groundSymbol;
	}
}
