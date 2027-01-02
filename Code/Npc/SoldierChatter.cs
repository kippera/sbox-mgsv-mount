using FoxEngine.Formats;
using Sandbox.Navigation;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>Two soldiers at ease with each other: a talk, or one come to relieve the other.</summary>
internal sealed class SoldierMeeting
{
	/// <summary><see cref="Comer"/> walks up; <see cref="Host"/> stands.</summary>
	public MgsvSoldier Comer, Host;
	public bool Relief;
	public SoldierChat Talk;

	/// <summary>What is still to be said: by whom, in which voice.</summary>
	public readonly Queue<(MgsvSoldier Who, int Voice, uint Line)> Lines = new();
	public float Next;
	public bool Met, Spoke, Saluting;
	public TimeSince Began = 0f, SinceMet = 0f, SinceSalute = 0f;

	public MgsvSoldier Other( MgsvSoldier soldier ) => soldier == Comer ? Host : Comer;
}

/// <summary>
/// What soldiers do with each other while nothing is up, as in the games: two who stand together get talking, in the
/// game's own recorded talks; now and then, and as night falls and day breaks, one walks over to relieve another, they have
/// a word, salute and take each other's posts; and Diamond Dogs salute the Boss as he comes by. The first thing that
/// stirs ends it. The host runs it.
/// </summary>
internal sealed class SoldierChatter : GameObjectSystem<SoldierChatter>
{
	readonly List<SoldierMeeting> meetings = new();
	readonly Dictionary<string, TimeUntil> reliefs = new();
	TimeUntil nextTick, nextLook;
	TimeSince sinceGreeting = 100f;
	bool? night;

	/// <summary>Metres: how near two are to get talking, how near a player must be for it, and how far one walks to relieve another.</summary>
	const float Together = 6f, Earshot = 60f, Walk = 80f, Greets = 4.5f;

	static float Metre => SoldierSettings.Metre;

	public SoldierChatter( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 4, Tick, "MGSV soldiers' talk" );
	}

	void Tick()
	{
		if ( Scene.IsEditor ) return;
		SoldierVoice.UpdateTalk();
		if ( !Networking.IsHost || nextTick > 0 ) return;
		nextTick = 0.1f;
		for ( int i = meetings.Count - 1; i >= 0; i-- )
			if ( !Run( meetings[i] ) )
			{
				End( meetings[i] );
				meetings.RemoveAt( i );
			}
		if ( nextLook > 0 ) return;
		nextLook = 0.7f;
		var idle = Scene.GetAllComponents<MgsvSoldier>().Where( s => s.AtEase && s.Meeting is null && s.Greeting is null ).ToList();
		if ( idle.Count == 0 ) return;
		var players = Scene.GetAllComponents<PlayerController>().Where( p => p.Active ).ToList();
		Greet( idle, players );
		Chat( idle, players );
		Relieve( idle );
	}

	// Diamond Dogs and the Boss ------------------------------------------------------------------------------------------

	void Greet( List<MgsvSoldier> idle, List<PlayerController> players )
	{
		if ( !SoldierSettings.Salutes ) return;
		foreach ( var soldier in idle )
		{
			if ( soldier.Faction != Factions.Ally || soldier.NextGreeting > 0 || !soldier.HasSequenceSafe( MotionRoles.Salute ) ) continue;
			foreach ( var player in players )
			{
				var way = player.WorldPosition - soldier.WorldPosition;
				if ( way.Length > Greets * Metre || Vector3.Dot( soldier.WorldRotation.Forward, way.WithZ( 0 ).Normal ) < 0.2f || !Clear( soldier, player.EyePosition, player.GameObject ) ) continue;
				soldier.NextGreeting = Game.Random.Float( 90f, 180f );
				soldier.Greeting = player.GameObject;
				soldier.Interrupt();
				if ( sinceGreeting > 2.5f && SoldierVoice.Greet( soldier ) ) sinceGreeting = 0;
				break;
			}
		}
	}

	bool Clear( MgsvSoldier soldier, Vector3 eye, GameObject other ) =>
		!Scene.Trace.Ray( soldier.EyePosition, eye ).IgnoreGameObjectHierarchy( soldier.GameObject ).IgnoreGameObjectHierarchy( other ).WithoutTags( "trigger", "playerclip", "ragdoll", "debris" ).Run().Hit;

	// Talks --------------------------------------------------------------------------------------------------------------

	void Chat( List<MgsvSoldier> idle, List<PlayerController> players )
	{
		if ( SoldierSettings.ChatGap <= 0 || meetings.Count >= 4 ) return;
		for ( int i = 0; i < idle.Count; i++ )
		{
			var one = idle[i];
			if ( one.NextChat > 0 || one.Meeting is not null || !players.Any( p => p.WorldPosition.Distance( one.WorldPosition ) < Earshot * Metre ) ) continue;
			for ( int j = 0; j < idle.Count; j++ )
			{
				var two = idle[j];
				if ( i == j || two.NextChat > 0 || two.Meeting is not null || two.Faction != one.Faction ) continue;
				var way = two.WorldPosition - one.WorldPosition;
				if ( way.Length > Together * Metre || MathF.Abs( way.z ) > 1.2f * Metre || one.Walks && two.Walks ) continue;
				var (language, voice) = SoldierVoice.Of( one );
				var (theirs, other) = SoldierVoice.Of( two );
				if ( language != theirs || SoldierTalk.Chats( language ) is not { Length: > 0 } chats || !Clear( one, two.EyePosition, two.GameObject ) ) continue;
				// Whoever is walking, or has no post to keep, goes over to the other
				bool first = one.Walks || two.KeepsStill && !one.KeepsStill;
				var meeting = new SoldierMeeting { Comer = first ? one : two, Host = first ? two : one };
				Words( meeting, Pick( chats, voice, other, false ) );
				meetings.Add( meeting );
				Set( one, meeting );
				Set( two, meeting );
				break;
			}
		}
	}

	static char Letter( int voice ) => (char)( 'a' + voice );

	/// <summary>A talk of their two voices when there is one, else any.</summary>
	static SoldierChat Pick( SoldierChat[] chats, int one, int two, bool bye )
	{
		var fitting = chats.Where( c => c.Is( Letter( one ), Letter( two ) ) && ( !bye || c.Bye.Length > 0 ) ).ToList();
		if ( fitting.Count == 0 && bye ) return null;
		return fitting.Count > 0 ? Game.Random.FromList( fitting ) : chats[Game.Random.Int( 0, chats.Length - 1 )];
	}

	static void Words( SoldierMeeting meeting, SoldierChat chat )
	{
		meeting.Talk = chat;
		// The one whose voice it is says it; with neither's, the one who came begins
		bool comer = SoldierVoice.Of( meeting.Comer ).Voice == chat.First - 'a' || SoldierVoice.Of( meeting.Host ).Voice != chat.First - 'a' && SoldierVoice.Of( meeting.Host ).Voice != chat.Second - 'a';
		for ( int i = 0; i < chat.Lines.Length; i++ )
			meeting.Lines.Enqueue( (( chat.Voices[i] == chat.First ) == comer ? meeting.Comer : meeting.Host, chat.Voices[i] - 'a', chat.Lines[i]) );
	}

	static void Set( MgsvSoldier soldier, SoldierMeeting meeting )
	{
		soldier.Meeting = meeting;
		soldier.Interrupt();
	}

	// Reliefs ------------------------------------------------------------------------------------------------------------

	void Relieve( List<MgsvSoldier> idle )
	{
		if ( SoldierSettings.ReliefGap <= 0 ) return;
		bool turned = night is { } was && was != SoldierSettings.Night;
		night = SoldierSettings.Night;
		foreach ( var side in idle.GroupBy( s => s.Faction ?? "" ) )
		{
			if ( !reliefs.TryGetValue( side.Key, out var due ) ) reliefs[side.Key] = due = Game.Random.Float( 0.5f, 1f ) * SoldierSettings.ReliefGap * 60f;
			if ( turned ) reliefs[side.Key] = due = Game.Random.Float( 1f, 5f );
			if ( due > 0 || meetings.Any( m => m.Relief && m.Host.IsValid() && m.Host.Faction == side.Key ) ) continue;
			reliefs[side.Key] = 15f; // (nobody to send: again in a moment)
			var men = side.Where( s => s.Meeting is null && !s.IsSniper && s.HasSequenceSafe( MotionRoles.Salute ) ).ToList();
			if ( men.Count < 2 ) continue;
			var host = men.Where( s => s.KeepsStill ).OrderBy( _ => Game.Random.Float() ).FirstOrDefault();
			if ( host is null ) continue;
			foreach ( var comer in men.Where( s => s != host && s.WorldPosition.Distance( host.WorldPosition ) < Walk * Metre && SoldierVoice.Of( s ).Language == SoldierVoice.Of( host ).Language )
				.OrderBy( s => s.WorldPosition.Distance( host.WorldPosition ) ).Take( 3 ) )
			{
				var path = Scene.NavMesh.CalculatePath( new CalculatePathRequest { Start = comer.WorldPosition, Target = host.WorldPosition } );
				if ( !path.IsValid || path.Status != NavMeshPathStatus.Complete ) continue;
				var meeting = new SoldierMeeting { Comer = comer, Host = host, Relief = true };
				Words( meeting );
				meetings.Add( meeting );
				Set( comer, meeting );
				reliefs[side.Key] = Game.Random.Float( 0.7f, 1.3f ) * SoldierSettings.ReliefGap * 60f;
				SoldierRadio.Report( comer, RadioLines.ShiftChange );
				break;
			}
		}
	}

	/// <summary>What they say at a relief.</summary>
	static void Words( SoldierMeeting meeting )
	{
		var (language, comer) = SoldierVoice.Of( meeting.Comer );
		int host = SoldierVoice.Of( meeting.Host ).Voice;
		if ( !SoldierTalk.HasRelief( language ) ) return;
		void Say( MgsvSoldier who, int voice, uint[] line ) => meeting.Lines.Enqueue( (who, voice, SoldierTalk.Line( language, line, voice )) );
		bool late = Game.Random.Float() < 0.5f, unusual = Game.Random.Float() < 0.5f;
		Say( meeting.Comer, comer, late ? SoldierTalk.Late : SoldierTalk.Waited );
		Say( meeting.Host, host, late ? SoldierTalk.AtLast : SoldierTalk.NoMatter );
		Say( meeting.Comer, comer, unusual ? SoldierTalk.Unusual : SoldierTalk.Action );
		Say( meeting.Host, host, unusual ? SoldierTalk.Quiet : SoldierTalk.Nothing );
		// "You're on watch now": where the recordings have the two voices that way round
		if ( Pick( SoldierTalk.Chats( language ), comer, host, true ) is not { } chat || chat.ByeVoices[0] != Letter( host ) ) return;
		for ( int i = 0; i < chat.Bye.Length; i++ )
			meeting.Lines.Enqueue( (chat.ByeVoices[i] == Letter( host ) ? meeting.Host : meeting.Comer, chat.ByeVoices[i] - 'a', chat.Bye[i]) );
	}

	// As it goes ---------------------------------------------------------------------------------------------------------

	/// <summary>Takes a meeting on; false once it is over or one of them has something else on his mind.</summary>
	bool Run( SoldierMeeting meeting )
	{
		var (comer, host) = (meeting.Comer, meeting.Host);
		if ( !comer.IsValid() || !host.IsValid() || !comer.AtEase || !host.AtEase || comer.Faction != host.Faction ) return false;
		float gap = comer.WorldPosition.Distance( host.WorldPosition ) / Metre;
		if ( !meeting.Met )
		{
			if ( meeting.Began > ( meeting.Relief ? 120f : 15f ) ) return false;
			// He sees his relief coming and waits for him
			if ( host.Meeting is null && gap < 7f ) Set( host, meeting );
			else if ( host.Meeting is not null && host.Meeting != meeting ) return true;
			if ( gap > MgsvSoldier.TalkingDistance + 0.5f || host.Meeting != meeting ) { meeting.SinceMet = 0; return true; }
			if ( meeting.SinceMet < 0.8f ) return true;
			meeting.Met = true;
			meeting.Next = Time.Now;
		}
		if ( gap > 5f ) return false;
		if ( meeting.Saluting ) return meeting.SinceSalute < MgsvSoldier.SaluteLength;
		if ( Time.Now < meeting.Next ) return true;
		if ( meeting.Lines.Count > 0 )
		{
			var (who, voice, line) = meeting.Lines.Peek();
			float seconds = SoldierVoice.Talk( who, voice, line );
			// Their voices are still being read
			if ( seconds <= 0 && !meeting.Spoke && meeting.SinceMet < 6f ) return true;
			meeting.Lines.Dequeue();
			meeting.Spoke |= seconds > 0;
			if ( seconds <= 0 ) return true;
			meeting.Next = Time.Now + seconds + Game.Random.Float( 0.2f, 0.6f );
			who.Gesture( seconds );
			return true;
		}
		if ( !meeting.Relief ) return false;
		meeting.Saluting = true;
		meeting.SinceSalute = 0;
		return true;
	}

	static void End( SoldierMeeting meeting )
	{
		var (comer, host) = (meeting.Comer, meeting.Host);
		// The relief is done: each has the other's post now
		if ( meeting.Relief && meeting.Saluting && comer.IsValid() && host.IsValid() && comer.AtEase && host.AtEase ) comer.TradePosts( host );
		foreach ( var soldier in new[] { comer, host } )
		{
			if ( !soldier.IsValid() || soldier.Meeting != meeting ) continue;
			soldier.Meeting = null;
			soldier.NextChat = MathF.Max( SoldierSettings.ChatGap, 1f ) * Game.Random.Float( 0.7f, 1.6f );
			if ( soldier.AtEase ) soldier.Interrupt();
			else SoldierVoice.Hush( soldier );
		}
	}
}
