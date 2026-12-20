using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// The voice pipeline behind <see cref="SoldierVoice.Say"/>: the game's own line for a callout, in the soldier's language
/// (Russian in Afghanistan, Afrikaans in Africa, English for Diamond Dogs and Ground Zeroes, the female bank for women),
/// from one of the four voices (ene_a..d) picked from his object id, so he keeps it all his life. The host picks the
/// line and broadcasts it; every machine decodes the same line and plays it from his head.
/// <para>
/// Rationing: a soldier waits <see cref="SoldierGap"/> seconds after his own line ends and doesn't repeat a callout
/// within <see cref="RepeatGap"/>; while a soldier of the same side within <see cref="SquadRadius"/> metres is talking, no
/// one else near him starts a line. A line that can't play (bank still loading, no such line) returns false and costs
/// nothing.
/// </para>
/// </summary>
public static partial class SoldierVoice
{
	/// <summary>Soldiers speak the game's own callouts.</summary>
	[ConVar( "mgsv_ai_voice", Help = "MGSV soldiers speak their callouts in their own language (1) or stay silent (0)" )]
	public static bool Enabled { get; set; } = true;

	const float SoldierGap = 1.5f, RepeatGap = 6f, SquadRadius = 30f, Hearing = 4000f, RadioVolume = 0.9f;

	sealed class Talker
	{
		public float Until;
		public readonly Dictionary<string, float> Said = new();
	}

	static readonly Dictionary<Guid, Talker> talkers = new();
	static readonly List<(GameObject Soldier, string Faction, float Until)> talking = new();

	static partial void Play( MgsvSoldier soldier, string callout, ref bool played )
	{
		if ( !Enabled || !VoiceLines.Table.ContainsKey( callout ) || soldier.IsProxy ) return;
		float now = Time.Now;
		var go = soldier.GameObject;

		if ( !talkers.TryGetValue( go.Id, out var talker ) ) talkers[go.Id] = talker = new Talker();
		if ( now < talker.Until ) return;
		if ( talker.Said.TryGetValue( callout, out var last ) && now - last < RepeatGap ) return;

		// One voice at a time per squad: anyone of his side close by still talking keeps him quiet
		talking.RemoveAll( t => !t.Soldier.IsValid() || t.Until <= now );
		float radius = SquadRadius * SoldierSettings.Metre;
		foreach ( var t in talking )
			if ( t.Faction == soldier.Faction && t.Soldier != go && t.Soldier.WorldPosition.Distance( go.WorldPosition ) < radius ) return;

		int seed = Game.Random.Int( 0, int.MaxValue - 1 );
		var clip = Resolve( soldier, callout, seed, out _ );
		if ( clip is null ) return;

		float until = now + clip.Seconds;
		talker.Until = until + SoldierGap;
		talker.Said[callout] = now;
		talking.Add( (go, soldier.Faction, until) );
		if ( talkers.Count > 256 ) talkers.Clear();
		PlayLine( go, callout, seed );
		played = true;
	}

	/// <summary>On every machine: decode (once) and play the line the host picked, from the soldier's head.</summary>
	[Rpc.Broadcast( NetFlags.Unreliable )]
	static void PlayLine( GameObject go, string callout, int seed )
	{
		if ( !Enabled || !go.IsValid() || go.Components.Get<MgsvSoldier>() is not { } soldier ) return;
		var clip = Resolve( soldier, callout, seed, out var ident );
		var file = VoiceLoader.Sound( ident, clip );
		if ( file is null ) return;
		var radio = VoiceLines.Table[callout].Length > 0 && VoiceLines.Table[callout][0].Radio;
		var handle = Sound.PlayFile( file, radio ? RadioVolume : 1f, 1f );
		if ( handle is null || !handle.IsValid() ) return;
		handle.Position = soldier.EyePosition;
		handle.Parent = go;
		handle.FollowParent = true;
		// The follower sets the handle to the parent's transform times this every tick: keep the head's offset
		handle.LocalTransform = new Transform( go.WorldTransform.PointToLocal( soldier.EyePosition ) );
		handle.Distance = Hearing;
		// Shouted: full volume within mgsv_ai_voice_reach metres, then halving with each doubling, so a callout carries
		// across a base (~100 m before it is cut) rather than fading out at a few metres
		handle.MinDistance = SoldierSettings.VoiceReach * SoldierSettings.Metre;
		handle.Volume *= SoldierSettings.VoiceVolume;
	}

	/// <summary>The line a seed picks for this soldier: his language's bank, else English (the child soldiers' bank has no squad lines).</summary>
	static VoiceClip Resolve( MgsvSoldier soldier, string callout, int seed, out string ident )
	{
		string path = soldier.Renderer?.Model?.ResourcePath ?? soldier.Renderer?.Model?.Name ?? "";
		ident = path.Contains( "mgsvgz" ) ? "mgsvgz" : "mgsvtpp";
		var mount = VoiceLoader.MountFor( ident );
		var language = VoiceLines.ForCharacter( path, soldier.DisplayName, ident == "mgsvgz", soldier.Faction == Factions.Ally );
		int voice = (int)( (uint)soldier.GameObject.Id.GetHashCode() % 4 );
		var clip = VoiceLoader.Bank( mount, language )?.Pick( voice, callout, seed );
		if ( clip is null && language != VoiceLanguage.English && language != VoiceLanguage.GroundZeroes )
			clip = VoiceLoader.Bank( mount, VoiceLanguage.English )?.Pick( voice, callout, seed );
		return clip;
	}
}
