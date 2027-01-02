using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>The voices of soldiers at ease (<see cref="SoldierChatter"/>): spoken, not shouted, and broken off the moment something is up.</summary>
public static partial class SoldierVoice
{
	static readonly List<(SoundHandle Handle, MgsvSoldier Speaker)> atEase = new();

	/// <summary>The bank language and voice (0 to 3) he speaks with.</summary>
	internal static (VoiceLanguage Language, int Voice) Of( MgsvSoldier soldier ) => VoiceOf( soldier, out _ );

	/// <summary>Host: he says a line of a talk in one of the four voices; how long it takes, or 0 when it can't be said.</summary>
	internal static float Talk( MgsvSoldier soldier, int voice, uint line )
	{
		if ( !Enabled || !soldier.IsValid() ) return 0f;
		var (language, _) = VoiceOf( soldier, out var ident );
		if ( VoiceLoader.Bank( VoiceLoader.MountFor( ident ), language )?.Talk( voice, line ) is not { } clip ) return 0f;
		Occupy( soldier, clip.Seconds );
		PlayTalk( soldier.GameObject, voice, line );
		return clip.Seconds;
	}

	/// <summary>Host: a word to the Boss.</summary>
	internal static bool Greet( MgsvSoldier soldier )
	{
		var (language, voice) = Of( soldier );
		return SoldierTalk.Greets( language ) && Talk( soldier, voice, SoldierTalk.Greetings[Game.Random.Int( 0, SoldierTalk.Greetings.Length - 1 )] ) > 0f;
	}

	/// <summary>Host: he was broken off, and may call out at once.</summary>
	internal static void Hush( MgsvSoldier soldier )
	{
		if ( talkers.TryGetValue( soldier.GameObject.Id, out var talker ) ) talker.Until = 0f;
	}

	[Rpc.Broadcast]
	static void PlayTalk( GameObject go, int voice, uint line )
	{
		if ( !Enabled || Application.IsDedicatedServer || !go.IsValid() || go.Components.Get<MgsvSoldier>() is not { } soldier ) return;
		var (language, _) = VoiceOf( soldier, out var ident );
		if ( VoiceLoader.Sound( ident, VoiceLoader.Bank( VoiceLoader.MountFor( ident ), language )?.Talk( voice, line ) ) is not { } file ) return;
		var handle = Sound.PlayFile( file, 1f, 1f );
		if ( handle is null || !handle.IsValid() ) return;
		handle.Position = soldier.EyePosition;
		handle.Parent = go;
		handle.FollowParent = true;
		handle.LocalTransform = new global::Transform( go.WorldTransform.PointToLocal( soldier.EyePosition ) );
		handle.Distance = Hearing;
		handle.MinDistance = MathF.Min( 3f, SoldierSettings.VoiceReach ) * SoldierSettings.Metre;
		handle.Volume *= SoldierSettings.VoiceVolume;
		atEase.Add( (handle, soldier) );
	}

	/// <summary>Every machine, every frame: whoever has something else on his mind stops in the middle of it.</summary>
	internal static void UpdateTalk()
	{
		for ( int i = atEase.Count - 1; i >= 0; i-- )
		{
			var (handle, speaker) = atEase[i];
			if ( handle is not null && handle.IsValid() && !handle.IsStopped )
			{
				if ( speaker.IsValid() && speaker.Health > 0 && !speaker.KnockedOut && !speaker.Grabbed && speaker.Awareness == SoldierAwareness.Relaxed && speaker.Phase == SoldierPhase.Sneak ) continue;
				handle.Stop( 0.05f );
			}
			atEase.RemoveAt( i );
		}
	}
}
