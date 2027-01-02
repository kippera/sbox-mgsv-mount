using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// A small group of soldiers of one side (up to <see cref="SoldierSettings.SquadSize"/>, the game's four group aim
/// sectors) formed on evasion or alert, and its leader's thinking, a few times a second (<see cref="SquadSystem"/>).
/// <para>
/// Alert: who sees the enemy fires from cover, two at a time (<see cref="SquadFire"/>); the rest hold cover, or bound
/// closer in pairs (one moves while his partner covers) while beyond 25 m; once the enemy has stayed in one place long
/// enough (the game's behind-around) one goes round the side; now and then a grenade. Losing sight, one keeps firing at
/// the last known position for a few seconds while the others bound toward it; later the old hunt takes over. Orders
/// are spoken.
/// </para>
/// <para>
/// Evasion: they search in pairs, the follower 3 m behind covering his sector (the game's group aim angles), and the
/// leader sends the other pair with the game's hand signals; when one of them hears something he signals hold, then
/// points his pair at it and sends the other round the side.
/// </para>
/// </summary>
internal sealed class SoldierSquad
{
	public readonly int Id;
	public readonly string Faction;
	readonly SquadSystem system;

	public readonly List<MgsvSoldier> Members = new();
	public MgsvSoldier Leader { get; private set; }

	/// <summary>The enemy, where he was last known, and how long ago anyone in the squad saw him.</summary>
	public GameObject Target { get; private set; }
	public Vector3? LastKnown { get; private set; }
	public TimeSince SinceSeen { get; private set; } = 1e6f;

	/// <summary>Where the enemy has stayed (within 7 m), and for how long: the trigger for flanking and grenades.</summary>
	Vector3 anchor;
	public TimeSince SinceAnchor { get; private set; }

	public readonly Dictionary<string, TimeSince> CalloutTimes = new();
	public TimeSince SinceCallout { get; set; } = 1e6f;

	TimeSince sinceGrenade;
	TimeUntil nextGrenadeCheck;
	MgsvSoldier flanker;
	Vector3 flankFrom;
	TimeSince sinceFlankEnded = 1e6f;
	bool wasVisible;
	Vector3? heard;
	TimeSince sinceHeardOrder = 1e6f;

	public SoldierSquad( SquadSystem system, int id, string faction )
	{
		this.system = system;
		Id = id;
		Faction = faction;
		sinceGrenade = 0;
	}

	bool Visible => SinceSeen < 1f && Target.IsValid();

	public void Add( MgsvSoldier soldier )
	{
		if ( Members.Contains( soldier ) ) return;
		Members.Add( soldier );
		soldier.Squad = this;
		LastKnown ??= soldier.LastKnown;
		if ( Leader is null || soldier.SquadLeader && !Leader.SquadLeader ) PickLeader();
		// The squad has formed in a fight: the leader's first order is to hold
		if ( Members.Count == 2 && Leader.Phase == SoldierPhase.Alert ) SquadCallouts.Say( Leader, Callouts.OrderHold );
	}

	/// <summary>Takes <paramref name="soldier"/> out; if he went down, the nearest says so, and a lost leader is replaced.</summary>
	public void Remove( MgsvSoldier soldier, bool down = false )
	{
		if ( !Members.Remove( soldier ) ) return;
		if ( flanker == soldier ) flanker = null;
		if ( Members.Count == 0 ) return;
		var position = soldier.IsValid() ? soldier.WorldPosition : Leader?.WorldPosition ?? Vector3.Zero;
		if ( down )
		{
			var nearest = Members.Where( m => m.IsValid() ).OrderBy( m => m.WorldPosition.Distance( position ) ).FirstOrDefault();
			if ( nearest is not null && nearest.WorldPosition.Distance( position ) < 20f * SoldierSettings.Metre )
			{
				SquadCallouts.Say( nearest, Callouts.ManDown );
				SoldierRadio.Report( nearest, FoxEngine.Formats.RadioLines.ManDown );
			}
		}
		if ( Leader == soldier )
		{
			PickLeader();
			if ( Leader is null ) return;
			// The new leader takes over: hold (spoken in a fight, signalled when searching quietly), then new orders all round
			if ( Leader.Phase == SoldierPhase.Alert ) SquadCallouts.Say( Leader, Callouts.OrderHold );
			else if ( Members.Count > 1 ) QueueGesture( MotionRoles.SignalStop, LastKnown ?? Leader.WorldPosition + Leader.WorldRotation.Forward * 100f );
			foreach ( var member in Members ) member.SetRole( SquadRole.None );
		}
	}

	/// <summary>The flagged leader, else the member furthest from the enemy (he commands from the back).</summary>
	void PickLeader()
	{
		var alive = Members.Where( m => m.IsValid() && m.Health > 0 ).ToList();
		Leader = alive.FirstOrDefault( m => m.SquadLeader )
			?? ( LastKnown is { } known ? alive.OrderByDescending( m => m.WorldPosition.Distance( known ) ).FirstOrDefault() : alive.FirstOrDefault() );
	}

	public void Know( Vector3 where ) => LastKnown = where;

	public void Sighted( MgsvSoldier member, GameObject target )
	{
		Target = target;
		LastKnown = target.WorldPosition;
		SinceSeen = 0;
	}

	public void Heard( MgsvSoldier member, Vector3 point )
	{
		if ( sinceHeardOrder > 8f ) heard = point;
	}

	// The leader's thinking -----------------------------------------------------------------------------------------

	public void Think()
	{
		foreach ( var gone in Members.Where( m => !m.IsValid() || m.Health <= 0 ).ToList() ) { if ( gone.IsValid() ) gone.LeaveSquad( down: true ); else Remove( gone, down: true ); }
		if ( Members.Count == 0 ) return;
		if ( !Leader.IsValid() ) PickLeader();
		if ( Leader is null ) return;
		if ( !SoldierSettings.Squads )
		{
			foreach ( var member in Members.ToList() ) member.LeaveSquad();
			return;
		}

		if ( LastKnown is { } known && known.Distance( anchor ) > 7f * SoldierSettings.Metre )
		{
			anchor = known;
			SinceAnchor = 0;
		}
		if ( flanker is not null && ( !flanker.IsValid() || flanker.Role != SquadRole.Flank ) )
		{
			flanker = null;
			sinceFlankEnded = 0;
		}

		var phase = Members.Max( m => m.Phase );
		if ( phase == SoldierPhase.Alert ) ThinkAlert();
		else if ( phase == SoldierPhase.Evasion ) ThinkEvasion();
	}

	bool Busy( MgsvSoldier member ) => member.Role == SquadRole.Grenade || member.Role == SquadRole.Flank || member.Gestures.Count > 0;

	void ThinkAlert()
	{
		bool visible = Visible;
		bool changed = visible != wasVisible;
		wasVisible = visible;
		if ( LastKnown is not { } known ) return;
		float metre = SoldierSettings.Metre;

		// The flanker gives up if the enemy moves off
		if ( flanker is not null && known.Distance( flankFrom ) > 10f * metre ) flanker.SetRole( SquadRole.Hold );

		// Grenade, now and then
		if ( nextGrenadeCheck <= 0 )
		{
			nextGrenadeCheck = 1f;
			TryGrenade( known );
		}

		// Flank: the enemy has stayed put long enough
		if ( ( visible || SinceSeen < SoldierSettings.SuppressTime ) && flanker is null && Members.Count >= 2
			&& SinceAnchor > SoldierSettings.FlankAfter && sinceFlankEnded > SoldierSettings.FlankAfter )
			TryFlank( known );

		bool fresh = SinceSeen < SoldierSettings.SuppressTime;
		int moving = Members.Count( m => m.Role is SquadRole.Advance or SquadRole.Flank );
		int maxMoving = Math.Max( 1, Members.Count / 2 );
		bool suppressorChosen = Members.Any( m => m.Role == SquadRole.Suppress && !Busy( m ) );
		bool orderedAdvance = false;

		foreach ( var member in Members.OrderBy( m => m == Leader ? 1 : 0 ) )
		{
			if ( Busy( member ) ) continue;
			if ( member.SinceRole < 3f && !changed && member.Role != SquadRole.None ) continue;
			float distance = member.WorldPosition.Distance( known );
			var partner = Members.FirstOrDefault( m => m != member && m.Role is SquadRole.Suppress or SquadRole.Hold );

			// Pushing up: after holding a while, a soldier further off than the stop distance bounds to cover nearer the
			// enemy while the others keep him covered (the leader too when he is on his own)
			bool mayPush = moving < maxMoving && ( member != Leader || Members.Count == 1 ) && member.Role != SquadRole.Advance
				&& member.SinceRole > SoldierSettings.BoundAfter && distance > SoldierSettings.BoundStop * metre * 1.3f;
			SquadRole role;
			if ( visible )
			{
				bool sees = member.Awareness == SoldierAwareness.Spotted;
				// One who sees keeps them pinned; the others take turns closing in
				if ( sees && !suppressorChosen && Members.Count > 1 ) { role = SquadRole.Suppress; suppressorChosen = true; }
				else if ( mayPush ) role = SquadRole.Advance;
				else if ( sees ) role = SquadRole.Suppress;
				else role = SquadRole.Hold;
			}
			else if ( fresh )
			{
				if ( !suppressorChosen ) { role = SquadRole.Suppress; suppressorChosen = true; }
				else if ( moving < maxMoving && member != Leader && distance > 6f * metre ) role = SquadRole.Advance;
				else role = SquadRole.Hold;
			}
			else role = SquadRole.None; // stale: the old hunt runs to the last known position

			if ( role == SquadRole.Advance )
			{
				moving++;
				orderedAdvance = true;
			}
			if ( role != member.Role ) member.SetRole( role, null, partner );
		}
		if ( orderedAdvance ) SquadCallouts.Say( Leader, Callouts.OrderAdvance );
	}

	void TryFlank( Vector3 known )
	{
		float metre = SoldierSettings.Metre;
		var candidates = Members.Where( m => m != Leader && !Busy( m ) && !SquadFire.Holds( m )
			&& m.WorldPosition.Distance( known ) < SoldierSettings.FlankMax * metre ).ToList();
		if ( candidates.Count == 0 ) return;
		if ( FlankPoint( known, out var point ) is not { } side ) return;
		var chosen = candidates.OrderBy( m => m.WorldPosition.Distance( point ) ).First();
		flanker = chosen;
		flankFrom = known;
		chosen.SetRole( SquadRole.Flank, point );
		SquadCallouts.Say( Leader, Callouts.OrderAdvance );
	}

	/// <summary>
	/// A point on a circle of <see cref="SoldierSettings.FlankRadius"/> round the enemy, 90° ± 10° off the line from him to
	/// the squad, on the side he isn't facing and with fewer of the squad, reachable; null if neither side works.
	/// </summary>
	float? FlankPoint( Vector3 known, out Vector3 point )
	{
		point = default;
		var centroid = Members.Aggregate( Vector3.Zero, ( sum, m ) => sum + m.WorldPosition ) / Members.Count;
		var axis = ( centroid - known ).WithZ( 0 );
		if ( axis.Length < 1f ) return null;
		axis = axis.Normal;
		var view = Target.IsValid() ? Target.WorldRotation.Forward.WithZ( 0 ).Normal : -axis;
		float best = float.MaxValue;
		float? side = null;
		foreach ( float sign in new[] { 1f, -1f } )
		{
			float yaw = sign * ( 90f + Game.Random.Float( -10f, 10f ) );
			var offset = ( Rotation.FromYaw( yaw ) * axis ) * SoldierSettings.FlankRadius * SoldierSettings.Metre;
			if ( Leader.Movement?.ProjectPoint( known + offset ) is not { } snapped ) continue;
			if ( !CoverFinder.Reachable( Leader.Scene, Leader.WorldPosition, snapped, 3f ) ) continue;
			float cost = Vector3.Dot( view, offset.Normal ) > 0.3f ? 2f : 0f;
			cost += Members.Count( m => Vector3.Dot( ( m.WorldPosition - known ).WithZ( 0 ).Normal, offset.Normal ) > 0.5f );
			if ( cost < best ) { best = cost; point = snapped; side = sign; }
		}
		return side;
	}

	void TryGrenade( Vector3 known )
	{
		if ( !SoldierSettings.Grenades || Members.Any( m => m.Role == SquadRole.Grenade ) ) return;
		float waitMin = SoldierSettings.GrenadeWaitMin, waitMax = MathF.Max( waitMin + 1f, SoldierSettings.GrenadeWaitMax );
		if ( sinceGrenade < waitMin ) return;
		bool still = SinceAnchor >= 4f && SinceSeen < SoldierSettings.SuppressTime;
		bool hidden = SinceSeen >= 2f && SinceSeen < SoldierSettings.SuppressTime;
		if ( !still && !hidden ) return;
		float odds = MathX.Lerp( 0.3f, 1f, Math.Clamp( ( sinceGrenade - waitMin ) / ( waitMax - waitMin ), 0f, 1f ) ) * SoldierSettings.GrenadeChance;
		if ( Game.Random.Float() > odds )
		{
			sinceGrenade = waitMin - 3f; // roll again a little later, not every second
			return;
		}

		float metre = SoldierSettings.Metre;
		float keepClear = ( SoldierSettings.GrenadeRadius + 2f ) * metre;
		if ( Leader.Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Any( n => n.IsValid() && n.Health > 0
			&& Leader.GetDisposition( n.GameObject ) == Sandbox.Npcs.Disposition.Friendly && n.WorldPosition.Distance( known ) < keepClear ) ) return;
		if ( Faction == Sandbox.Npcs.Factions.Ally && Leader.Scene.GetAllComponents<PlayerController>().Any( p => p.IsValid() && p.WorldPosition.Distance( known ) < keepClear ) ) return;

		foreach ( var member in Members.Where( m => !Busy( m ) && m.Role != SquadRole.Advance && !m.ActionPlaying ) )
		{
			float distance = member.WorldPosition.Distance( known ) / metre;
			if ( distance < 8f || distance > SoldierSettings.GrenadeRange ) continue;
			if ( GrenadePlan.Solve( member, known ) is not { } plan ) continue;
			member.Grenade = plan;
			member.SetRole( SquadRole.Grenade );
			sinceGrenade = 0;
			return;
		}
	}

	// Evasion: searching in pairs, with hand signals ------------------------------------------------------------------

	void ThinkEvasion()
	{
		if ( LastKnown is not { } known ) return;
		var others = Members.Where( m => m != Leader ).ToList();
		var follower1 = others.ElementAtOrDefault( 0 );
		var lead2 = others.ElementAtOrDefault( 1 );
		var follower2 = others.ElementAtOrDefault( 2 );
		float metre = SoldierSettings.Metre;
		if ( Leader.Gestures.Count > 0 ) return;

		if ( heard is { } noise )
		{
			// Something heard: hold (fist up), then his pair goes at it and the other pair round its side
			heard = null;
			sinceHeardOrder = 0;
			QueueGesture( MotionRoles.SignalStop, noise );
			QueueGesture( MotionRoles.SignalStopEnd, noise );
			QueueGesture( MotionRoles.SignalGoF, noise );
			Vector3? flank = null;
			if ( lead2 is not null )
			{
				var across = Vector3.Cross( ( noise - Leader.WorldPosition ).WithZ( 0 ).Normal, Vector3.Up );
				float sign = Vector3.Dot( lead2.WorldPosition - Leader.WorldPosition, across ) >= 0 ? 1f : -1f;
				flank = Leader.Movement?.ProjectPoint( noise + across * sign * 8f * metre ) ?? noise;
				QueueGesture( Directional( Leader, flank.Value, MotionRoles.SignalGoL, MotionRoles.SignalGoR ), flank.Value );
			}
			AssignPairs( noise, flank, follower1, lead2, follower2, sayIt: false );
			return;
		}

		// (or long past due: an unreachable point is never cleared)
		bool leaderDone = Leader.Role != SquadRole.Search || Leader.OrderPoint is null && Leader.SinceRole > 6f || Leader.SinceRole > 40f;
		if ( !leaderDone )
		{
			// Regroup: the other pair has drifted off
			if ( lead2 is not null && lead2.WorldPosition.Distance( Leader.WorldPosition ) > 30f * metre && lead2.ReleaseAt < Time.Now )
			{
				QueueGesture( MotionRoles.SignalComeF, lead2.WorldPosition );
				var near = SoldierSearchSchedule.Around( Leader, Leader.WorldPosition, 5f );
				lead2.ReleaseAt = Time.Now + GestureSeconds();
				lead2.SetRole( SquadRole.Search, near );
			}
			return;
		}

		var point0 = SoldierSearchSchedule.Around( Leader, known, 15f );
		Vector3? point1 = lead2 is not null ? SoldierSearchSchedule.Around( Leader, known, 15f ) : null;
		if ( point1 is { } p1 ) QueueGesture( Directional( Leader, p1, MotionRoles.SignalGoL, MotionRoles.SignalGoR ), p1 );
		AssignPairs( point0, point1, follower1, lead2, follower2, sayIt: true );
	}

	void AssignPairs( Vector3 point0, Vector3? point1, MgsvSoldier follower1, MgsvSoldier lead2, MgsvSoldier follower2, bool sayIt )
	{
		float release = Time.Now + GestureSeconds();
		Leader.SetRole( SquadRole.Search, point0 );
		if ( sayIt ) SquadCallouts.Say( Leader, Callouts.Searching );
		if ( follower1 is not null )
		{
			follower1.AimYaw = Members.Count > 2 ? -30f : 30f;
			follower1.ReleaseAt = release;
			follower1.SetRole( SquadRole.Follow, null, Leader );
		}
		if ( lead2 is not null && point1 is { } p1 )
		{
			lead2.ReleaseAt = release;
			lead2.SetRole( SquadRole.Search, p1 );
		}
		if ( follower2 is not null && lead2 is not null )
		{
			follower2.AimYaw = Game.Random.Float() < 0.5f ? -100f : 100f;
			follower2.ReleaseAt = release;
			follower2.SetRole( SquadRole.Follow, null, lead2 );
		}
	}

	/// <summary>Seconds the leader's queued gestures take, with time to turn.</summary>
	float GestureSeconds() => Leader.Gestures.Sum( g => Leader.ActionLength( g.Role ) + 0.6f ) + 0.3f;

	/// <summary>Queues a hand signal for the leader (silent phases only; nothing with gestures off).</summary>
	void QueueGesture( string role, Vector3 at )
	{
		if ( !SoldierSettings.Gestures || Leader is null ) return;
		Leader.Gestures.Enqueue( (role, at) );
		Leader.Replan();
	}

	/// <summary>
	/// The point / send signal toward <paramref name="at"/> as the leader stands: forward within 45° of his facing, else
	/// the left or right one (he turns to face it for a forward point when his model has no side signals).
	/// </summary>
	static string Directional( MgsvSoldier leader, Vector3 at, string left, string right )
	{
		var local = leader.WorldRotation.Inverse * ( at - leader.WorldPosition ).WithZ( 0 );
		float yaw = MathF.Atan2( local.y, local.x ).RadianToDegree();
		if ( MathF.Abs( yaw ) <= 45f || MathF.Abs( yaw ) > 135f ) return MotionRoles.SignalGoF;
		string side = yaw > 0 ? left : right;
		return leader.HasSequenceSafe( side ) ? side : MotionRoles.SignalGoF;
	}
}
