using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// The soldiers' radio talk with their command post (<see cref="RadioLines"/>). A soldier calls with his call sign, the post
/// answers, he reports, it gives its orders and signs off. One talk at a time a side, a more urgent one cutting in after the
/// line being said; each kind waits before it is made again. If he goes down in the middle of it, the post calls for him,
/// then warns everyone. The host runs it and every machine plays the lines (<see cref="SoldierVoice.PlayRadio"/>).
/// It changes nothing of what the soldiers know: that is <see cref="MgsvSoldier.RaisePhase"/>'s.
/// </summary>
internal sealed class SoldierRadio : GameObjectSystem<SoldierRadio>
{
	sealed class Talk
	{
		public RadioCall Call;
		public MgsvSoldier Soldier;
		public Vector3 At;
		public VoiceLanguage His, Post;
		public int Voice;
		public RadioSign Sign;
		public readonly Queue<(bool Post, uint[] Labels, float Pause)> Lines = new();
		/// <summary>When the line being said ends and the next may start; and when it is given up if it can't.</summary>
		public float Next, GiveUp;
		public bool Started, CutOff;
		/// <summary>The line being said is the soldier's; and his hand has gone to the radio.</summary>
		public bool HeSpeaks, Reached;
	}

	readonly Dictionary<string, Talk> talks = new();
	readonly Dictionary<(string Side, string Call), float> ready = new();
	TimeUntil nextPrepare;

	public SoldierRadio( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 1, Tick, "MGSV soldiers' radio" );
	}

	/// <summary>Host: <paramref name="soldier"/> gets on the radio (a <see cref="RadioLines"/> name); false when his side is busy or has just said so.</summary>
	internal static bool Report( MgsvSoldier soldier, string name )
	{
		if ( !Networking.IsHost || !CanTalk( soldier ) || soldier.Following || !RadioLines.Calls.TryGetValue( name, out var call ) ) return false;
		return soldier.Scene?.GetSystem<SoldierRadio>()?.Begin( soldier, call ) ?? false;
	}

	static bool CanTalk( MgsvSoldier soldier ) => soldier.IsValid() && soldier.Health > 0 && !soldier.KnockedOut && !soldier.HeldUp && !soldier.Grabbed && !soldier.Lying;

	bool Begin( MgsvSoldier soldier, RadioCall call )
	{
		string side = soldier.Faction ?? "";
		float now = Time.Now;
		if ( ready.TryGetValue( (side, call.Name), out float at ) && now < at ) return false;
		float next = now;
		if ( talks.TryGetValue( side, out var going ) )
		{
			if ( call.Tone <= going.Call.Tone ) return false;
			next = MathF.Max( now, going.Next );
		}
		ready[(side, call.Name)] = now + call.Cooldown;

		var (his, post, voice) = SoldierVoice.RadioVoice( soldier );
		var talk = new Talk
		{
			Call = call, Soldier = soldier, At = soldier.EyePosition, His = his, Post = post, Voice = voice, Next = next, GiveUp = next + 6f,
			Sign = RadioLines.Signs[(int)( (uint)( soldier.GameObject.Id.GetHashCode() / 4 ) % (uint)RadioLines.Signs.Length )],
		};
		if ( call.FromPost )
		{
			talk.Lines.Enqueue( (true, new[] { RadioLines.Everyone[call.Tone] }, 0.15f) );
			talk.Lines.Enqueue( (true, call.Replies, 0.4f) );
			if ( call.Reports.Length > 0 ) talk.Lines.Enqueue( (false, call.Reports, 0f) );
		}
		else
		{
			if ( !call.FollowUp )
			{
				talk.Lines.Enqueue( (false, new[] { talk.Sign.Calls[call.Tone] }, 0.35f) );
				talk.Lines.Enqueue( (true, new[] { talk.Sign.Answers[call.Tone] }, 0.3f) );
			}
			talk.Lines.Enqueue( (false, call.Reports, 0.45f) );
			talk.Lines.Enqueue( (true, call.Replies, 0.15f) );
			talk.Lines.Enqueue( (true, new[] { RadioLines.Out[call.Tone] }, 0f) );
		}
		talks[side] = talk;
		soldier.LastCallout = $"radio: {call.Name}";
		soldier.SinceCallout = 0;
		return true;
	}

	void Tick()
	{
		if ( Scene.IsEditor ) return;
		SoldierVoice.UpdateRadio();
		if ( nextPrepare <= 0 )
		{
			nextPrepare = 2f;
			foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() ) SoldierVoice.Prepare( soldier );
		}
		if ( !Networking.IsHost || talks.Count == 0 ) return;
		foreach ( var (side, talk) in talks.ToArray() )
			if ( !Run( talk ) ) talks.Remove( side );
	}

	/// <summary>Takes a talk on; false once it is over.</summary>
	static bool Run( Talk talk )
	{
		float now = Time.Now;
		bool there = CanTalk( talk.Soldier );
		if ( there ) talk.At = talk.Soldier.EyePosition;
		else if ( !talk.CutOff )
		{
			// Down before he said a word: nobody knows he was going to
			if ( !talk.Started || talk.Call.FromPost ) return false;
			talk.CutOff = true;
			// Cut off in the middle, or silent when it was his turn; once he has said it all, the post notices nothing
			if ( talk.HeSpeaks && now < talk.Next || talk.Lines.Any( l => !l.Post ) )
			{
				talk.Lines.Clear();
				talk.Lines.Enqueue( (true, new[] { talk.Sign.Missing }, 2.5f) );
				talk.Lines.Enqueue( (true, new[] { RadioLines.Alarm }, 0.15f) );
				talk.Lines.Enqueue( (true, new[] { RadioLines.Out[2] }, 0f) );
				talk.Next = MathF.Max( talk.HeSpeaks ? now : talk.Next, now ) + 1.5f;
			}
		}
		if ( now < talk.Next ) return true;
		if ( talk.Lines.Count == 0 ) return false;

		var (post, labels, pause) = talk.Lines.Peek();
		// He finishes what he was shouting first
		if ( !post && !talk.Started && SoldierVoice.SpeaksUntil( talk.Soldier ) > now && now < talk.GiveUp ) return true;
		int seed = Game.Random.Int( 0, int.MaxValue - 1 ), voice = post ? RadioLines.Post : talk.Voice;
		uint label = labels[Game.Random.Int( 0, labels.Length - 1 )];
		var language = post ? talk.Post : talk.His;
		bool on = SoldierVoice.Enabled && SoldierVoice.RadioTalk && SoldierVoice.RadioMount is not null;
		var clip = on ? SoldierVoice.RadioClip( language, voice, label, seed ) : null;
		// Its voices are still being read
		if ( clip is null && on && !talk.Started && now < talk.GiveUp ) return true;

		if ( !post && !talk.Reached ) Reach( talk );
		talk.Started = true;
		talk.HeSpeaks = !post;
		talk.Lines.Dequeue();
		if ( clip is null ) return on && talk.Lines.Count > 0;
		if ( !post ) SoldierVoice.Occupy( talk.Soldier, clip.Seconds );
		SoldierVoice.PlayRadio( talk.Soldier.IsValid() ? talk.Soldier.GameObject : null, talk.At, (int)language, voice, label, seed );
		talk.Next = now + clip.Seconds + pause;
		return true;
	}

	/// <summary>His hand goes to the radio, unless it has something better to do.</summary>
	static void Reach( Talk talk )
	{
		var soldier = talk.Soldier;
		if ( !talk.Call.FromPost && !soldier.IsSeated && !SquadFire.Holds( soldier ) && !soldier.ActionPlaying )
		{
			talk.Reached = true;
			soldier.PlayAction( MotionRoles.Radio );
		}
	}
}
