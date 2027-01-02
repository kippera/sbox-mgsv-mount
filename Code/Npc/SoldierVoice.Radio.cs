using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// The sound of the soldiers' radio (<see cref="SoldierRadio"/> decides who says what). Near the soldier you hear him, and the
/// post from the set he carries; further off, as far as <see cref="RadioHearing"/>, you listen in: both halves come over your own
/// radio. The lines are The Phantom Pain's, for Ground Zeroes' and Survive's soldiers too (their banks hold none).
/// </summary>
public static partial class SoldierVoice
{
	[ConVar( "mgsv_ai_radio_voice", Help = "MGSV soldiers talk to their command post over the radio, and it answers (1), or not (0)" )]
	public static bool RadioTalk { get; set; } = true;

	[ConVar( "mgsv_ai_radio_hear", Help = "Metres from which you listen in on an MGSV soldier's radio (default 150; 0: only what you hear beside him)" )]
	public static float RadioHearing { get; set; } = 150f;

	[ConVar( "mgsv_ai_radio_volume", Help = "Volume of the radio talk you listen in on (default 0.7)" )]
	public static float RadioVolume { get; set; } = 0.7f;

	/// <summary>Metres from the soldier within which you hear him and his set themselves.</summary>
	const float Beside = 20f;

	static readonly List<(SoundHandle Handle, MgsvSoldier Speaker)> onAir = new();
	static readonly List<(System.Threading.Tasks.Task<VoiceClip> Task, VoiceClip Clip, MgsvSoldier Speaker, float Until)> tuning = new();
	static readonly Dictionary<VoiceClip, VoiceClip> tuned = new();

	internal static FoxEngine.Mounts.FoxMount RadioMount => VoiceLoader.MountFor( "mgsvtpp" );

	/// <summary>The bank language and voice (0 to 3) a soldier speaks with.</summary>
	static (VoiceLanguage Language, int Voice) VoiceOf( MgsvSoldier soldier, out string ident )
	{
		string path = soldier.Renderer?.Model?.ResourcePath ?? soldier.Renderer?.Model?.Name ?? "";
		ident = path.Contains( "mgsvgz" ) ? "mgsvgz" : "mgsvtpp";
		return (VoiceLines.ForCharacter( path, soldier.DisplayName, ident == "mgsvgz", soldier.Faction == Factions.Ally ), (int)( (uint)soldier.GameObject.Id.GetHashCode() % 4 ));
	}

	/// <summary>The radio's side of that: his voice's language, and his post's.</summary>
	internal static (VoiceLanguage His, VoiceLanguage Post, int Voice) RadioVoice( MgsvSoldier soldier )
	{
		var (language, voice) = VoiceOf( soldier, out _ );
		return (RadioLines.SoldierLanguage( language ), RadioLines.PostLanguage( language ), voice);
	}

	/// <summary>Reads the voices a soldier will need, on every machine, so that his first words aren't missed.</summary>
	internal static void Prepare( MgsvSoldier soldier )
	{
		if ( !Enabled || Application.IsDedicatedServer && !Networking.IsHost ) return;
		var (language, _) = VoiceOf( soldier, out var ident );
		VoiceLoader.Bank( VoiceLoader.MountFor( ident ), language );
		if ( !RadioTalk ) return;
		VoiceLoader.Bank( RadioMount, RadioLines.SoldierLanguage( language ) );
		VoiceLoader.Bank( RadioMount, RadioLines.PostLanguage( language ) );
	}

	/// <summary>The line, or null while its bank is being read or when there is none.</summary>
	internal static VoiceClip RadioClip( VoiceLanguage language, int voice, uint label, int seed ) => VoiceLoader.Bank( RadioMount, language )?.Radio( voice, label, seed );

	/// <summary>Host: when he stops talking (a time in the past when he is silent).</summary>
	internal static float SpeaksUntil( MgsvSoldier soldier ) => talkers.TryGetValue( soldier.GameObject.Id, out var talker ) ? talker.Until - SoldierGap : 0f;

	/// <summary>Host: he talks on the radio for <paramref name="seconds"/>: no callouts of his meanwhile.</summary>
	internal static void Occupy( MgsvSoldier soldier, float seconds )
	{
		var id = soldier.GameObject.Id;
		if ( !talkers.TryGetValue( id, out var talker ) ) talkers[id] = talker = new Talker();
		talker.Until = Time.Now + seconds + SoldierGap;
	}

	/// <summary>On every machine: a line of the talk, by <paramref name="caller"/> or (<paramref name="voice"/> -1) by the post to him.</summary>
	[Rpc.Broadcast]
	internal static void PlayRadio( GameObject caller, Vector3 at, int language, int voice, uint label, int seed )
	{
		if ( !Enabled || !RadioTalk || Application.IsDedicatedServer || Game.ActiveScene?.Camera is not { } camera || !camera.IsValid() ) return;
		var soldier = caller.IsValid() ? caller.Components.Get<MgsvSoldier>() : null;
		if ( soldier.IsValid() ) at = soldier.EyePosition;
		bool post = voice == RadioLines.Post;
		float metres = at.Distance( camera.WorldPosition ) / SoldierSettings.Metre;
		if ( metres > MathF.Max( Beside, RadioHearing ) ) return;
		if ( RadioClip( (VoiceLanguage)language, voice, label, seed ) is not { } clip ) return;
		var speaker = post ? null : soldier;
		if ( metres <= Beside )
		{
			if ( Start( clip, speaker, 1f ) is not { } handle ) return;
			handle.Position = at;
			if ( soldier.IsValid() )
			{
				handle.Parent = caller;
				handle.FollowParent = true;
				handle.LocalTransform = new global::Transform( caller.WorldTransform.PointToLocal( at ) );
			}
			handle.Distance = Hearing;
			handle.MinDistance = ( post ? MathF.Min( 5f, SoldierSettings.VoiceReach ) : SoldierSettings.VoiceReach ) * SoldierSettings.Metre;
			handle.Volume *= SoldierSettings.VoiceVolume * ( post ? 0.8f : 1f );
		}
		// The post's are recorded over the radio; his are made to sound so, which takes a moment
		else if ( post ) ListenIn( clip, null );
		else if ( tuned.TryGetValue( clip, out var known ) ) ListenIn( known, speaker );
		else tuning.Add( (GameTask.RunInThreadAsync( () => RadioLines.OverRadio( clip ) ), clip, speaker, Time.Now + 1f) );
	}

	static SoundHandle Start( VoiceClip clip, MgsvSoldier speaker, float volume )
	{
		if ( clip is null || VoiceLoader.Sound( "mgsvtpp", clip ) is not { } file ) return null;
		var handle = Sound.PlayFile( file, volume, 1f );
		if ( handle is null || !handle.IsValid() ) return null;
		onAir.Add( (handle, speaker) );
		return handle;
	}

	static void ListenIn( VoiceClip clip, MgsvSoldier speaker )
	{
		if ( Start( clip, speaker, Math.Clamp( RadioVolume, 0f, 2f ) ) is not { } handle ) return;
		handle.ListenLocal = true;
		handle.SpacialBlend = 0f;
		handle.DistanceAttenuation = false;
		handle.OcclusionEnabled = false;
		handle.AirAbsorption = false;
		handle.ReverbEnabled = false;
		handle.DopplerScale = 0f;
	}

	/// <summary>Every machine, every frame: plays what has been tuned, and cuts a soldier off when he goes down.</summary>
	internal static void UpdateRadio()
	{
		for ( int i = tuning.Count - 1; i >= 0; i-- )
		{
			var (task, clip, speaker, until) = tuning[i];
			if ( !task.IsCompleted && Time.Now < until ) continue;
			tuning.RemoveAt( i );
			if ( !task.IsCompleted || task.IsFaulted || task.Result is null ) continue;
			tuned[clip] = task.Result;
			if ( speaker.IsValid() && speaker.Health > 0 && !speaker.KnockedOut ) ListenIn( task.Result, speaker );
		}
		for ( int i = onAir.Count - 1; i >= 0; i-- )
		{
			var (handle, speaker) = onAir[i];
			if ( handle is not null && handle.IsValid() && !handle.IsStopped )
			{
				if ( speaker is null || speaker.IsValid() && speaker.Health > 0 && !speaker.KnockedOut ) continue;
				handle.Stop( 0.05f );
			}
			onAir.RemoveAt( i );
		}
	}
}
