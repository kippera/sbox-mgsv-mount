using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Close combat (CQC), as the game has it (<see cref="CqcMoves"/>): a player takes him from behind and holds him, walks off
/// with him, chokes him out, asks him things at knifepoint, kills him or throws him down; or throws him from standing,
/// wherever he stands about them. The host runs it as a chain of reactions (<see cref="Start"/>); every machine puts him where
/// the move has him (<see cref="PlaceCqc"/>, late in the frame: on the player while they hold him). The player's own machine
/// reads their keys and moves them (<see cref="SoldierCqc"/>, <see cref="MgsvCloseCombat"/>).
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>Whose hands he is in, which move they are at, and a count that changes as each starts. Synced.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject CqcPlayer { get; set; }
	[Sync( SyncFlags.FromHost )] public string CqcRole { get; set; }
	[Sync( SyncFlags.FromHost )] public int CqcSerial { get; set; }

	/// <summary>Where the move's origin is and which way it faces; while he is held, which way the player does. Synced.</summary>
	[Sync( SyncFlags.FromHost )] public Vector3 CqcAnchor { get; set; }
	[Sync( SyncFlags.FromHost )] public float CqcYaw { get; set; }

	/// <summary>How near a player has to be, metres; and how much further the host lets them be, for the delay.</summary>
	const float CqcReach = 1.9f, CqcLeeway = 1.4f;

	/// <summary>How long he is choked before he goes limp, seconds, after the arm is round his neck.</summary>
	const float ChokeSeconds = 2.5f;

	/// <summary>A child soldier: nobody is grabbed, thrown or cut who is one.</summary>
	bool IsChild => VoiceLines.ForCharacter( Renderer?.Model?.ResourcePath, null, false, false ) == VoiceLanguage.Child;

	/// <summary>In somebody's hands: he sees, hears and does nothing of his own.</summary>
	internal bool Grabbed => CqcRole is not null;

	// Every machine: the move being shown, since when, and how far from its start he was, which goes over its first moments
	int cqcSeen;
	TimeSince sinceCqc;
	Vector3 cqcSlip;
	float cqcSlipYaw, cqcSlipTime, cqcShownYaw;
	bool hullOff;

	// Host
	bool cqcKill, cqcMeshOff;
	TimeUntil nextPlea;

	/// <summary>Whether <paramref name="player"/> could lay hands on him now (any machine).</summary>
	internal bool CqcWithin( PlayerController player, float leeway = 1f )
	{
		if ( !player.IsValid() || !SoldierSettings.Cqc || Grabbed || Health <= 0 || KnockedOut || Lying || IsSeated || Faction == Factions.Ally ) return false;
		if ( player.GetComponentInParent<BaseChair>().IsValid() || !HasSequenceSafe( CqcMoves.Grab ) || IsChild ) return false;
		var to = WorldPosition - player.WorldPosition;
		return to.WithZ( 0 ).Length < CqcReach * leeway * SoldierSettings.Metre && MathF.Abs( to.z ) < 0.9f * SoldierSettings.Metre;
	}

	/// <summary>Whether <paramref name="player"/> is at his back: they get hold of him, rather than throw him.</summary>
	internal bool CqcFromBehind( PlayerController player )
		=> Vector3.Dot( WorldRotation.Forward.WithZ( 0 ).Normal, ( WorldPosition - player.WorldPosition ).WithZ( 0 ).Normal ) > 0.35f;

	bool CallerIs( GameObject player )
		=> player.IsValid() && player.GetComponent<PlayerController>() is { } controller && ( Rpc.Caller is null || controller.Network.Owner is null || controller.Network.Owner == Rpc.Caller );

	/// <summary>A player lays hands on him, their body facing <paramref name="facing"/>.</summary>
	[Rpc.Host]
	internal void CqcBegin( GameObject player, float facing )
	{
		if ( !CallerIs( player ) ) return;
		var controller = player.GetComponent<PlayerController>();
		if ( !CqcWithin( controller, CqcLeeway ) || !IsLiveTarget( player ) || GetDisposition( player ) != Disposition.Hostile ) return;
		if ( Scene.GetAllComponents<MgsvSoldier>().Any( s => s.Grabbed && s.CqcPlayer == player ) ) return;
		var wall = Scene.Trace.Ray( player.WorldPosition + Vector3.Up * 40f, WorldPosition + Vector3.Up * 40f ).IgnoreGameObjectHierarchy( player.Root ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip", "debris", "ragdoll" ).Run();
		if ( wall.Hit ) return;

		var to = ( WorldPosition - player.WorldPosition ).WithZ( 0 );
		float yaw = to.Length > 1f ? Rotation.LookAt( to.Normal ).Yaw() : facing;
		bool behind = CqcFromBehind( controller );
		// Not past his shield: he shoves them off with it
		if ( !behind && ShieldInHand && !Reacting )
		{
			Bash( player );
			return;
		}
		if ( Casualty is not null ) LetGo();
		captor = player;
		captorSeen = player.WorldPosition;
		if ( behind )
		{
			// From where he stands: the player closes in
			var grab = CqcMoves.Find( CqcMoves.Grab );
			CqcYaw = yaw;
			CqcAnchor = WorldPosition - Ahead( grab.SoldierFrom, yaw );
			CqcPlayer = player;
			LeaveSquad();
			SpottedTarget = null;
			Awareness = SoldierAwareness.Relaxed;
			CheckPoint = null;
			CheckUrgent = CheckStartle = Checking = CheckReported = false;
			NoticeMeter = 0;
			Crouched = HeldUp = HeldLying = false;
			if ( laidEquip is null && Gun is { Length: > 0 } gun && gun != SoldierArms.None )
			{
				laidEquip = gun;
				laidGun = DropGun( gently: true );
			}
			// What he has on his back would be between them
			DropHeavy( gently: true );
			MeshOff();
			Start( (CqcMoves.Grab, 0f), (CqcMoves.Hold, Forever) );
			EndCurrentSchedule();
			return;
		}

		// Thrown by where he stands about them, each of the two giving half of what they are off by
		float round = global::Angles.NormalizeAngle( yaw - facing );
		var (role, turn) = MathF.Abs( round ) <= 50f ? (CqcMoves.ThrowFront, 0f) : MathF.Abs( round ) >= 130f ? (CqcMoves.ThrowBack, 180f)
			: round > 0 ? (CqcMoves.ThrowLeft, 90f) : (CqcMoves.ThrowRight, -90f);
		CqcYaw = global::Angles.NormalizeAngle( yaw - turn );
		CqcAnchor = Vector3.Lerp( player.WorldPosition, WorldPosition - Ahead( CqcMoves.Find( role ).SoldierFrom, CqcYaw ), 0.5f );
		CqcPlayer = player;
		ThrownBy( role );
	}

	static Vector3 Ahead( CqcPlace place, float yaw ) => Rotation.FromYaw( yaw ) * new Vector3( place.Ahead, place.Left, 0f );

	/// <summary>Put out by a move that leaves him lying.</summary>
	void ThrownBy( string role )
	{
		MeshOff();
		HeldUp = HeldLying = false;
		KnockOut( true, by: role );
	}

	/// <summary>What the player who holds him does next (a move's role; the hold: whatever they were at, no more).</summary>
	[Rpc.Host]
	internal void CqcAsk( string role, float yaw )
	{
		if ( !Grabbed || !CallerIs( CqcPlayer ) ) return;
		bool free = CqcRole is CqcMoves.Hold or CqcMoves.Drag;
		switch ( role )
		{
			case CqcMoves.Choke when free:
				SoldierVoice.Say( this, Callouts.Choked );
				Start( (CqcMoves.ChokeStart, 0f), (CqcMoves.Choke, Forever) );
				break;
			case CqcMoves.Knife when free:
				Start( (CqcMoves.KnifeStart, 0f), (CqcMoves.Knife, Forever) );
				break;
			case CqcMoves.Hold when CqcRole is CqcMoves.Choke or CqcMoves.ChokeStart:
				Start( (CqcMoves.ChokeStop, 0f), (CqcMoves.Hold, Forever) );
				break;
			case CqcMoves.Hold when CqcRole is CqcMoves.Knife:
				Start( (CqcMoves.KnifeStop, 0f), (CqcMoves.Hold, Forever) );
				break;
			case CqcMoves.KnifeKill when CqcRole is CqcMoves.Knife:
				AnchorOnPlayer( role, yaw );
				Start( (role, Forever) );
				break;
			case CqcMoves.SlamFront or CqcMoves.SlamBack when free:
				AnchorOnPlayer( role, yaw );
				ThrownBy( role );
				break;
			case CqcMoves.LetGo when free:
				AnchorOnPlayer( role, yaw );
				Start( (role, 0f) );
				break;
		}
	}

	/// <summary>Out of the hold into a move that goes its own way: from where the player stands, facing so.</summary>
	void AnchorOnPlayer( string role, float yaw )
	{
		CqcYaw = yaw;
		CqcAnchor = CqcPlayer.WorldPosition - Ahead( CqcMoves.Find( role ).PlayerFrom, yaw );
	}

	/// <summary>Which way the player who holds him faces, and whether they walk, many times a second.</summary>
	[Rpc.Host( NetFlags.Unreliable )]
	internal void CqcSteer( float yaw, bool walking )
	{
		if ( !Grabbed || CqcMoves.Find( CqcRole ) is not { Held: true } || !CallerIs( CqcPlayer ) ) return;
		CqcYaw = yaw;
		if ( walking && CqcRole == CqcMoves.Hold ) Start( (CqcMoves.Drag, Forever) );
		else if ( !walking && CqcRole == CqcMoves.Drag ) Start( (CqcMoves.Hold, Forever) );
	}

	/// <summary>Host, as a reaction's part starts: a move of close combat is told to everyone with it.</summary>
	void CqcPart( string role )
	{
		if ( CqcPlayer is null && CqcRole is null || !CqcMoves.Is( role ) ) return;
		CqcRole = role;
		CqcSerial++;
		if ( role != CqcMoves.Knife ) return;
		SoldierVoice.Say( this, Callouts.Talks );
		GiveAway();
	}

	/// <summary>Host: he tells where his comrades are; who asked sees them marked from then on.</summary>
	void GiveAway()
	{
		float reach = SoldierSettings.MarkReach * SoldierSettings.Metre;
		if ( reach <= 0f || !CqcPlayer.IsValid() ) return;
		foreach ( var comrade in Scene.GetAllComponents<MgsvSoldier>().Where( s => s != this && s.Faction == Faction && s.Health > 0 && s.WorldPosition.Distance( WorldPosition ) < reach )
			.OrderBy( s => s.WorldPosition.Distance( WorldPosition ) ).Take( 24 ) )
			Mark( CqcPlayer, comrade );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Mark( GameObject player, MgsvSoldier comrade )
	{
		if ( !player.IsValid() || player.IsProxy || !comrade.IsValid() ) return;
		SoldierCqc.Of( Scene )?.Mark( comrade );
	}

	/// <summary>Host, each thought: how the move ends.</summary>
	void UpdateCqc()
	{
		if ( !Grabbed || cqcSeen != CqcSerial || CqcMoves.Find( CqcRole ) is not { } move ) return;
		bool holding = move.Held || move.Role == CqcMoves.Grab;
		if ( holding )
		{
			// They died, left, sat down or were carried off
			bool there = CqcPlayer.IsValid() && IsLiveTarget( CqcPlayer ) && !CqcPlayer.GetComponentInParent<BaseChair>().IsValid()
				&& CqcPlayer.WorldPosition.Distance( WorldPosition ) < 3f * SoldierSettings.Metre;
			if ( !there )
			{
				CqcAnchor = WorldPosition - Ahead( CqcMoves.Find( CqcMoves.LetGo ).SoldierFrom, CqcYaw = WorldRotation.Yaw() );
				Start( (CqcMoves.LetGo, 0f) );
				return;
			}
			captorSeen = CqcPlayer.WorldPosition;
			if ( move.Role == CqcMoves.Choke && sinceCqc > ChokeSeconds )
			{
				AnchorOnPlayer( CqcMoves.ChokeOut, CqcYaw );
				ThrownBy( CqcMoves.ChokeOut );
				return;
			}
			if ( nextPlea <= 0 ) Plead();
			return;
		}
		if ( move.Role == CqcMoves.KnifeKill )
		{
			if ( sinceCqc > CqcMoves.KnifeDown ) CutDown();
			return;
		}
		if ( sinceCqc > MathF.Max( move.Frames( true, !TppClips ), move.Frames( false, !TppClips ) ) / 60f ) ReleaseCqc();
	}

	/// <summary>A comrade who has the player in sight tells them to let him go.</summary>
	void Plead()
	{
		nextPlea = 1f;
		var near = Scene.GetAllComponents<MgsvSoldier>().Where( s => s != this && s.Faction == Faction && s.Awareness == SoldierAwareness.Spotted && s.SpottedTarget == CqcPlayer
			&& s.WorldPosition.Distance( WorldPosition ) < 25f * SoldierSettings.Metre ).MinBy( s => s.WorldPosition.Distance( WorldPosition ) );
		if ( near is null ) return;
		nextPlea = 12f;
		SoldierVoice.Say( near, Callouts.LetHimGo );
	}

	/// <summary>Killed with the knife (host).</summary>
	void CutDown()
	{
		if ( cqcKill ) return;
		cqcKill = true;
		var by = CqcPlayer.IsValid() ? CqcPlayer : null;
		lastHitPosition = WorldPosition + Vector3.Up * 20f;
		lastHitImpulse = Vector3.Zero;
		var info = new DamageInfo( MathF.Max( Health, 1f ) * 2f, by, null ) { Position = lastHitPosition, Origin = by.IsValid() ? by.WorldPosition : WorldPosition };
		( (IDamageable)this ).OnDamage( info );
		cqcKill = false;
		// (Something kept him alive: he is let go of where he is)
		if ( this.IsValid() && Health > 0 ) { ReleaseCqc(); Start(); }
	}

	/// <summary>Host: out of their hands, where he is.</summary>
	void ReleaseCqc()
	{
		CqcRole = null;
		CqcPlayer = null;
		MeshOn();
	}

	/// <summary>His mover lets go of him while he is moved by hand, and takes him up again where he was left.</summary>
	void MeshOff()
	{
		if ( GetComponent<NavMeshAgent>( true ) is not { Enabled: true } agent ) return;
		agent.Enabled = false;
		cqcMeshOff = true;
	}

	void MeshOn()
	{
		if ( !cqcMeshOff ) return;
		cqcMeshOff = false;
		if ( GetComponent<NavMeshAgent>( true ) is { Enabled: false } agent ) agent.Enabled = true;
	}

	/// <summary>Every machine, late in the frame (the player has moved): puts him where the move has him.</summary>
	internal void PlaceCqc( MgsvCloseCombat own )
	{
		var move = Grabbed ? CqcMoves.Find( CqcRole ) : null;
		// Nothing of his is in the player's way, nor shoves them
		if ( hull.IsValid() && hullOff != ( move is not null ) )
		{
			hullOff = move is not null;
			hull.Enabled = !hullOff;
		}
		if ( move is null ) { cqcSeen = CqcSerial; return; }
		bool begun = cqcSeen != CqcSerial;
		if ( begun ) { cqcSeen = CqcSerial; sinceCqc = 0; }

		var anchor = CqcAnchor;
		float yaw = CqcYaw;
		bool mine = own.IsValid() && own.Soldier == this;
		if ( move.Held )
		{
			if ( !CqcPlayer.IsValid() ) return;
			anchor = CqcPlayer.WorldPosition;
			// (elsewhere it comes a few times a second)
			if ( mine ) yaw = own.Yaw;
			else if ( !begun ) yaw = cqcShownYaw + global::Angles.NormalizeAngle( yaw - cqcShownYaw ) * MathF.Min( 1f, Time.Delta * 20f );
			cqcShownYaw = yaw;
		}
		var place = move.Of( false, sinceCqc * 60f / move.Frames( false, !TppClips ) );
		var at = anchor + Ahead( place, yaw );
		float turn = yaw + place.Yaw;
		if ( begun )
		{
			cqcSlip = ( WorldPosition - at ).WithZ( 0 );
			if ( cqcSlip.Length > 3f * SoldierSettings.Metre ) cqcSlip = Vector3.Zero;
			cqcSlipYaw = global::Angles.NormalizeAngle( WorldRotation.Yaw() - turn );
			cqcSlipTime = SlipTime( cqcSlip.Length );
		}
		float left = SlipLeft( sinceCqc, cqcSlipTime );
		at += cqcSlip * left;
		turn += cqcSlipYaw * left;
		if ( !move.Held ) at = OnGround( anchor, at );
		WorldPosition = at;
		WorldRotation = Rotation.FromYaw( turn );
	}

	/// <summary>How long a move takes to make up for where somebody was as it started, and what is left of that after so long.</summary>
	internal static float SlipTime( float inches ) => Math.Clamp( inches / 160f, 0.2f, 0.45f );
	internal static float SlipLeft( float seconds, float over )
	{
		float share = over > 0 ? Math.Clamp( seconds / over, 0f, 1f ) : 1f;
		return 1f - share * share * ( 3f - 2f * share );
	}

	/// <summary>Not through a wall, and on the ground that is there.</summary>
	Vector3 OnGround( Vector3 from, Vector3 to )
	{
		var start = from + Vector3.Up * 24f;
		var side = Scene.Trace.Sphere( 8f, start, to.WithZ( start.z ) ).WithoutTags( "trigger", "playerclip", "player", "npc", "debris", "ragdoll" ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( side.Hit && !side.StartedSolid ) to = side.EndPosition.WithZ( to.z );
		var down = Scene.Trace.Ray( to.WithZ( start.z + 12f ), to.WithZ( from.z - 80f ) ).WithoutTags( "trigger", "playerclip", "player", "npc", "debris", "ragdoll" ).IgnoreGameObjectHierarchy( GameObject ).Run();
		return down.Hit && !down.StartedSolid ? to.WithZ( down.EndPosition.z ) : to.WithZ( from.z );
	}
}
