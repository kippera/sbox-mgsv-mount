using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace FoxEngine.Npc;

/// <summary>How aware a soldier is, as the game shows it: calm, suspicious ("?", checking something), or he has seen you.</summary>
public enum SoldierAwareness { Relaxed, Suspicious, Spotted }

/// <summary>
/// An MGSV enemy soldier (stage 3b). He stands his post playing the game's patrol idle, sees by the game's four sight
/// cones (<see cref="SoldierSenses"/>) with a notice meter, and hears footsteps, gunshots and things landing by the
/// game's hearing ranges. Something half-seen or heard makes him start ("?"), walk over with his rifle up, look
/// around, and go back to his post. Seeing you properly, he turns to you with his rifle raised and follows you with it;
/// losing you, he goes to where you were. He doesn't shoot or raise an alarm yet (stage 3c), and the first hit still
/// drops him as a ragdoll (stage 3d brings reactions).
/// </summary>
[Title( "MGSV Soldier" ), Category( "Metal Gear Solid V" ), Icon( "visibility" )]
public sealed partial class MgsvSoldier : BaseNpc
{
	/// <summary>Walking pace on patrol and back to his post, inches per second.</summary>
	[Property, Group( "Movement" )] public float WalkSpeed { get; set; } = 55f;

	/// <summary>The rifle-raised walk he checks things with.</summary>
	[Property, Group( "Movement" )] public float CautionSpeed { get; set; } = 48f;

	/// <summary>Running, to a gunshot or to where he last saw you.</summary>
	[Property, Group( "Movement" )] public float RunSpeed { get; set; } = 180f;

	/// <summary>The crouched walk (short moves between cover, back from a peek).</summary>
	[Property, Group( "Movement" )] public float CrouchSpeed { get; set; } = 40f;

	/// <summary>How fast he turns on the spot, degrees per second.</summary>
	[Property, Group( "Movement" )] public float TurnRate { get; set; } = 220f;

	/// <summary>Stands guard at his post, patrols, or (Auto) one or the other at random when he spawns (<see cref="SoldierSettings.PatrolChance"/>).</summary>
	[Property, Group( "Patrol" )] public SoldierDuty Duty { get; set; } = SoldierDuty.Auto;

	/// <summary>Points he walks in order, round and round, pausing at each. Empty: he wanders round his post.</summary>
	[Property, Group( "Patrol" )] public List<GameObject> PatrolRoute { get; set; } = new();

	/// <summary>Where he is heading on a check, hunt or search, so others pick other spots (<see cref="SoldierSpread"/>); cleared with each new schedule.</summary>
	internal Vector3? Goal { get; set; }

	/// <summary>True when he patrols rather than stands guard (host, decided once).</summary>
	internal bool Patrols { get; private set; }

	/// <summary>The route point he walks to next.</summary>
	internal int RouteIndex { get; set; }

	/// <summary>The jointed version of his model, dropped in his place when he is hit.</summary>
	[Property] public CharacterRagdollSwitch Ragdoll { get; set; }

	/// <summary>How aware he is. Synced: every client picks his animation from it.</summary>
	[Sync( SyncFlags.FromHost )] public SoldierAwareness Awareness { get; set; }

	/// <summary>Standing and looking around where he went to check. Synced for the animation.</summary>
	[Sync( SyncFlags.FromHost )] public bool Checking { get; set; }

	/// <summary>While checking: turning right (the look-around's other clip) rather than left. Synced for the animation.</summary>
	[Sync( SyncFlags.FromHost )] public bool CheckingRight { get; set; }

	/// <summary>The one-shot he is playing (a start at a noise), and a count that changes each time one starts.</summary>
	[Sync( SyncFlags.FromHost )] public string Action { get; set; }
	[Sync( SyncFlags.FromHost )] public int ActionSerial { get; set; }

	/// <summary>How long the current action plays, seconds, when the soldier chose it (a routine's loop); 0 for its clip's length.</summary>
	[Sync( SyncFlags.FromHost )] public float ActionDuration { get; set; }

	/// <summary>Where he was put, and which way he faced: he goes back there when he's done checking.</summary>
	public Vector3 Post { get; private set; }
	public Rotation PostRotation { get; private set; }

	/// <summary>The spot he means to check, why, and whether to hurry (a gunshot, or where he last saw you).</summary>
	internal Vector3? CheckPoint { get; private set; }
	internal bool CheckUrgent { get; private set; }
	internal bool CheckStartle { get; private set; }

	/// <summary>Who he has seen (while <see cref="Awareness"/> is Spotted).</summary>
	internal GameObject SpottedTarget { get; private set; }

	protected override void SetupRelationships()
	{
		// Diamond Dogs side with the player (they never notice them: perception only looks for hostiles)
		bool diamondDogs = Faction == Factions.Ally;
		SetRelationship( Factions.Player, diamondDogs ? Disposition.Friendly : Disposition.Hostile );
		SetRelationship( Factions.Ally, diamondDogs ? Disposition.Friendly : Disposition.Hostile );
		SetRelationship( Factions.Enemy, diamondDogs ? Disposition.Hostile : Disposition.Friendly );
		if ( diamondDogs ) SetRelationship( Factions.Monster, Disposition.Hostile );
	}

	protected override void OnStart()
	{
		FoxPerception.EnsureNavMesh( Scene );
		Effects.MgsvEffects.Preload( Effects.MgsvEffects.Soldier );

		Post = WorldPosition;
		PostRotation = WorldRotation;
		if ( !IsProxy )
			Patrols = Duty == SoldierDuty.Patrol || PatrolRoute is { Count: > 0 } && Duty != SoldierDuty.Sentry
				|| Duty == SoldierDuty.Auto && Game.Random.Float() < SoldierSettings.PatrolChance;
		base.OnStart();
	}

	protected override BaseSchedule SelectSchedule()
	{
		Goal = null;
		// Hit, or down: nothing else till he is back on his feet
		if ( Reacting ) return GetSchedule<SoldierReactSchedule>();
		// With somebody: what they do comes before all else
		if ( SelectFollowing() is { } along ) return along;
		// At a searchlight he keeps it on them
		if ( KeepsSearchlight() )
		{
			var keep = GetSchedule<SoldierSearchlightSchedule>();
			keep.Startle = CheckStartle ? CheckPoint : null;
			CheckStartle = false;
			return keep;
		}
		// An anti-aircraft gun nobody is at
		if ( GunToMan() is { } empty )
		{
			var man = GetSchedule<SoldierManGunSchedule>();
			man.Gun = empty;
			return man;
		}
		// A comrade down that he is seeing to
		if ( SelectCasualty() is { } tend ) return tend;
		// A rocket, when he can; behind a shield, on towards them
		if ( SelectRocket() is { } rocket ) return rocket;
		if ( SelectShield() is { } shield ) return shield;
		// A sniper keeps his distance and fights on his own
		if ( SelectSniping() is { } snipe ) return snipe;
		// In a squad, the squad's orders come first; with none, he fights, hunts and searches on his own as before
		if ( Squad is not null && SquadSchedules.Select( this ) is { } squad ) return squad;
		if ( Awareness == SoldierAwareness.Spotted && SpottedTarget.IsValid() )
		{
			var fight = GetSchedule<SoldierFightSchedule>();
			fight.Target = SpottedTarget;
			return fight;
		}
		if ( Phase == SoldierPhase.Alert && LastKnown is not null ) return GetSchedule<SoldierHuntSchedule>();
		if ( Phase == SoldierPhase.Evasion && LastKnown is not null ) return GetSchedule<SoldierSearchSchedule>();

		if ( CheckPoint is { } point )
		{
			var check = GetSchedule<SoldierCheckSchedule>();
			check.Point = point;
			check.Urgent = CheckUrgent;
			check.Startle = CheckStartle;
			CheckStartle = false;
			return check;
		}

		// A word with a comrade, a relief, a salute
		if ( SelectMeeting() is { } meeting ) return meeting;
		// On a mounted level: the game's own route
		if ( Route is { Count: > 0 } ) return GetSchedule<SoldierRouteSchedule>();
		return Patrols ? GetSchedule<SoldierPatrolSchedule>() : GetSchedule<SoldierPostSchedule>();
	}

	/// <summary>Something to check at <paramref name="point"/>: walk (or run) over, look around, go back to his post.</summary>
	TimeSince sinceReplan;

	/// <summary>What he tells the command post before he goes to look (a <see cref="RadioLines"/> name), and whether he did.</summary>
	internal string CheckCall { get; private set; }
	internal bool CheckReported { get; set; }

	/// <summary><paramref name="call"/>: what it was, for the radio.</summary>
	internal void Suspect( Vector3 point, bool urgent, bool startle, string call = RadioLines.Glimpsed )
	{
		// Following somebody he doesn't wander off to look at things
		if ( KnockedOut || HeldUp || Grabbed || Following ) return;
		if ( Phase >= SoldierPhase.Evasion )
		{
			if ( Phase == SoldierPhase.Evasion ) Squad?.Heard( this, point );
			RaisePhase( Phase, point, radio: false );
			return;
		}
		bool moved = CheckPoint is not { } old || old.Distance( point ) > 3f * SoldierSettings.Metre;
		// A blast is heard as a shot too
		if ( CheckPoint is null || CheckCall != RadioLines.Explosion ) CheckCall = call;
		CheckPoint = point;
		CheckUrgent |= urgent;
		if ( Awareness == SoldierAwareness.Relaxed )
		{
			Awareness = SoldierAwareness.Suspicious;
			CheckStartle = startle;
		}
		// Re-plan when the spot moves, but not on every glimpse: re-routing every scan left him standing still
		if ( Awareness == SoldierAwareness.Suspicious && Casualty is null && ( ActiveSchedule is not (SoldierCheckSchedule or SoldierSearchlightSchedule) || moved && sinceReplan > 2f ) )
		{
			sinceReplan = 0;
			EndCurrentSchedule();
		}
	}

	/// <summary>He sees <paramref name="target"/>: rifle up, turned to it.</summary>
	internal void Spot( GameObject target )
	{
		if ( KnockedOut || HeldUp || Grabbed ) return;
		bool changed = Awareness != SoldierAwareness.Spotted || SpottedTarget != target;
		if ( changed && SoldierSettings.Night && Phase < SoldierPhase.Alert && Faction != Factions.Ally && target.GetComponentInParent<PlayerController>().IsValid() ) SoldierRevenge.SeenByNight();
		if ( changed ) SquadCallouts.Say( this, Callouts.Contact );
		Awareness = SoldierAwareness.Spotted;
		SpottedTarget = target;
		CheckPoint = null;
		Checking = CheckReported = false;
		RaisePhase( SoldierPhase.Alert, target.WorldPosition, radio: true );
		Squad?.Sighted( this, target );
		// A squad member fighting from cover keeps his rhythm: popping up and seeing you is what it is for
		if ( changed && ActiveSchedule is not SquadCoverFireSchedule ) EndCurrentSchedule();
	}

	/// <summary>He lost sight of who he spotted: he goes to where they were, in a hurry.</summary>
	internal void LoseSight( Vector3 lastSeen )
	{
		SpottedTarget = null;
		Awareness = Following ? SoldierAwareness.Relaxed : SoldierAwareness.Suspicious;
		CheckStartle = false;
		SquadFire.Release( this );
		SquadCallouts.Say( this, Callouts.LostSight );
		// The others hear where he lost you; everyone hunts there until the alert runs out
		RaisePhase( SoldierPhase.Alert, lastSeen, radio: true );
		if ( ActiveSchedule is not SquadCoverFireSchedule ) EndCurrentSchedule();
	}

	/// <summary>Checking is over: calm again, back to the post.</summary>
	internal void StandDownFromCheck()
	{
		CheckPoint = null;
		CheckUrgent = false;
		Checking = false;
		if ( CheckReported ) SoldierRadio.Report( this, RadioLines.Nothing );
		CheckReported = false;
		if ( Awareness == SoldierAwareness.Suspicious ) Awareness = SoldierAwareness.Relaxed;
		NoticeMeter = MathF.Min( NoticeMeter, NoticeThreshold * 0.5f );
	}

	/// <summary>A cached schedule, for the squad code.</summary>
	internal T Schedule<T>() where T : BaseSchedule, new() => GetSchedule<T>();

	/// <summary>
	/// Starts a one-shot on every client (host only); <paramref name="seconds"/> plays it that long instead of its clip's
	/// length (a routine's loop).
	/// </summary>
	internal void PlayAction( string role, float seconds = 0f )
	{
		Action = role;
		ActionDuration = seconds;
		ActionSerial++;
	}

	/// <summary>Cuts the current one-shot short (host only): an idle routine he is pulled out of.</summary>
	internal void StopAction()
	{
		if ( Action is null ) return;
		Action = null;
		ActionDuration = 0;
		ActionSerial++;
	}

	/// <summary>Turns the body toward <paramref name="point"/> at <see cref="TurnRate"/>; true once facing it.</summary>
	internal bool TurnToward( Vector3 point, float within = 8f )
	{
		var flat = ( point - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared < 1f ) return true;
		var want = Rotation.LookAt( flat.Normal, Vector3.Up );
		float angle = WorldRotation.Distance( want );
		// Aiming at this point: the arms lead and the body follows. He stays put while the target is within the aim's
		// reach, then turns until he squarely faces it again; facing counts as done once the rifle can point there
		float lead = SoldierSettings.Aim ? Math.Clamp( SoldierSettings.AimLead, 0f, 55f ) : 0f;
		// Crouched (the aim layer is off there) or in a one-shot he faces it squarely as before
		if ( lead > within && Gaze == SoldierGaze.Aim && !Crouched && !ActionPlaying && ( GazePoint - point ).WithZ( 0 ).Length < 2f * SoldierSettings.Metre )
		{
			if ( angle > lead ) bodyCatchingUp = true;
			else if ( angle <= 8f ) bodyCatchingUp = false;
			if ( !bodyCatchingUp ) return true;
			WorldRotation = Rotation.Slerp( WorldRotation, want, MathF.Min( 1f, TurnRate * Time.Delta / angle ) );
			return angle <= lead;
		}
		if ( angle <= within ) return true;
		WorldRotation = Rotation.Slerp( WorldRotation, want, MathF.Min( 1f, TurnRate * Time.Delta / angle ) );
		return false;
	}

	bool bodyCatchingUp;

	ModelHitboxes hitboxes;
	TimeUntil nextHitboxCheck;

	/// <summary>
	/// Uses the hitbox set his body groups call for (every machine, now and then): taking off his helmet or body armour
	/// in the inspector makes those parts flesh again (<see cref="SoldierHitboxes"/>).
	/// </summary>
	void UpdateHitboxes()
	{
		if ( nextHitboxCheck > 0 ) return;
		nextHitboxCheck = 0.5f;
		ApplyHelmetLost();
		hitboxes ??= GetComponent<ModelHitboxes>();
		if ( !hitboxes.IsValid() || !Renderer.IsValid() ) return;
		string want = SoldierHitboxes.SetFor( Renderer );
		if ( ( hitboxes.HitboxSetName ?? "" ) != want ) hitboxes.HitboxSetName = want;
	}

	TimeUntil nextRoutine;
	bool routineTimed;

	/// <summary>
	/// True when it is time for an idle routine at his post (host): relaxed on sneak, not in a squad, routines on, and
	/// a random wait since the last (<see cref="SoldierSettings.RoutineGap"/> on average) is over.
	/// </summary>
	internal bool RoutineDue()
	{
		float gap = MathF.Max( SoldierSettings.RoutineGap, 5f );
		if ( !routineTimed )
		{
			routineTimed = true;
			nextRoutine = Game.Random.Float( 0.25f, 1f ) * gap; // the first one, staggered between soldiers
		}
		if ( !SoldierSettings.Routines || nextRoutine > 0 || Awareness != SoldierAwareness.Relaxed || Phase != SoldierPhase.Sneak || Squad is not null ) return false;
		nextRoutine = Game.Random.Float( 0.5f, 1.5f ) * gap;
		return true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateSeatedAim();
		UpdateCrouch();
		UpdateOutfit();
		UpdateHeavy();
		UpdateGun();
		UpdateLight();
		UpdateGlint();
		UpdateSeatedLook();
		if ( unseen is null ) UpdateHitboxes();
		if ( !IsProxy )
		{
			UpdateScope();
			UpdateGaze();
			if ( !Reacting && !IsSeated ) UpdateFacing();
		}
		if ( unseen is null ) Animate();
		FollowSequence();
		UpdateCigar();
		if ( SoldierSettings.Debug ) DrawDebug();
		if ( SoldierSettings.DebugSquad ) DrawSquadDebug();
	}

	protected override void OnDestroy()
	{
		if ( !IsProxy ) LeaveSquad( down: true );
		DestroyGun();
		DestroyHeavy();
		base.OnDestroy();
	}

	// Animation. With the soldier graph (soldier.ag, SoldierGraphLoader) each client sets its parameters from what it
	// knows: the synced state and the mover's synced velocity. Without it (mgsv_ai_animgraph 0, or the graph didn't
	// load) the baked clips are played by name, as in stage 3a. A one-shot plays for ActionSeconds either way.
	int playedSerial;
	string oneShot;
	float oneShotLength;
	bool oneShotStarted;
	TimeSince sinceAction;
	float smoothedSpeed, gaitSpeed;
	bool moving;

	/// <summary>How far a one-shot is left to his upper body, his legs walking on.</summary>
	float legs;

	/// <summary>Host: setting off; and until when he steps back from somebody, his eyes on them.</summary>
	NpcStride stride;
	internal TimeUntil SteppingBack;

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		// Strafing, the mover doesn't turn him (UpdateFacing)
		if ( Networking.IsHost ) stride.Step( this, 260f, turns: moverTurnSpeed < 0 && SteppingBack <= 0 );
	}

	/// <summary>How long the notice one-shot plays. Ground Zeroes' notice clip runs on for 11 s of looking; the start is over well before.</summary>
	internal const float ActionSeconds = 2.5f;

	/// <summary>Frame counts of the squad one-shots (TPP, GZ), at the 60 fps the clips decode at.</summary>
	static readonly Dictionary<string, (int Tpp, int Gz)> oneShotFrames = new()
	{
		[MotionRoles.Reload] = (185, 185),
		[MotionRoles.ReloadSniper] = (271, 0),
		[MotionRoles.Radio] = (100, 100),
		[MotionRoles.GrenadeHigh] = (90, 230),
		[MotionRoles.GrenadeLow] = (114, 235),
		[MotionRoles.SignalGoF] = (70, 110),
		[MotionRoles.SignalGoL] = (90, 90),
		[MotionRoles.SignalGoR] = (90, 90),
		[MotionRoles.SignalComeF] = (73, 73),
		[MotionRoles.SignalStop] = (89, 30),
		[MotionRoles.SignalStopEnd] = (55, 30),
		[MotionRoles.SignalWithMe] = (130, 130),
		// Idle routines (TPP only)
		[MotionRoles.RoutineSmokeStart] = (635, 0),
		[MotionRoles.RoutineSmokeEnd] = (520, 0),
		[MotionRoles.RoutineShadeStart] = (36, 0),
		[MotionRoles.RoutineShadeEnd] = (70, 0),
		[MotionRoles.RoutineStretch] = (453, 0),
		[MotionRoles.RoutineNeck] = (344, 0),
		[MotionRoles.RoutineBrow] = (156, 0),
		[MotionRoles.RoutineYawn] = (545, 0),
		[MotionRoles.RoutineWeapon] = (270, 0),
		[MotionRoles.RoutineWatch] = (220, 0),
		[MotionRoles.RoutineWinded] = (195, 0),
		[MotionRoles.RoutineWindedEnd] = (180, 0),
		[MotionRoles.TalkLean] = (214, 0),
		[MotionRoles.TalkAnswer] = (209, 0),
		[MotionRoles.TalkShort] = (128, 0),
		[MotionRoles.TalkWipe] = (185, 0),
		[MotionRoles.TalkHand] = (140, 0),
		[MotionRoles.TalkPoint] = (180, 0),
		[MotionRoles.TalkGlance] = (238, 0),
		[MotionRoles.Wave] = (140, 0),
		[MotionRoles.SaluteStart] = (65, 0),
		[MotionRoles.SaluteEnd] = (138, 0),
		// Hit reactions (stage 3d); the get-up after being knocked out is the game's long, groggy one
		[MotionRoles.HitFrontL] = (80, 124),
		[MotionRoles.HitFrontR] = (140, 154),
		[MotionRoles.HitBackL] = (100, 138),
		[MotionRoles.HitBackR] = (115, 159),
		[MotionRoles.HitArmL] = (125, 169),
		[MotionRoles.HitArmR] = (115, 145),
		[MotionRoles.HitLegL] = (125, 149),
		[MotionRoles.HitLegR] = (125, 169),
		[MotionRoles.HitSmall] = (45, 58),
		[MotionRoles.CrouchHitFront] = (150, 161),
		[MotionRoles.CrouchHitBack] = (130, 144),
		[MotionRoles.CrouchHitArmL] = (140, 159),
		[MotionRoles.CrouchHitArmR] = (135, 155),
		[MotionRoles.CrouchHitLeg] = (70, 151),
		[MotionRoles.KnockdownFront] = (85, 117),
		[MotionRoles.KnockdownBack] = (80, 104),
		[MotionRoles.GetUp] = (432, 432),
		[MotionRoles.GetUpBack] = (500, 500),
		// Woken by a comrade, and held up
		[MotionRoles.WakeNudge] = (309, 593),
		[MotionRoles.Nudged] = (100, 0),
		[MotionRoles.NudgedBack] = (110, 0),
		[MotionRoles.WokenUp] = (454, 554),
		[MotionRoles.WokenUpBack] = (412, 512),
		[MotionRoles.HelpUp] = (184, 200),
		[MotionRoles.HelpUpLying] = (192, 192),
		[MotionRoles.HoldUp] = (190, 321),
		[MotionRoles.HoldUpRise] = (129, 0),
		[MotionRoles.HandsLower] = (180, 180),
		[MotionRoles.HandsRaise] = (28, 28),
		[MotionRoles.LieDown] = (199, 179),
		[MotionRoles.LieUp] = (550, 600),
		[MotionRoles.LieUpFast] = (250, 250),
		[MotionRoles.HandsDown] = (458, 458),
		[MotionRoles.HandsDownFast] = (150, 150),
		[MotionRoles.Knife] = (105, 0),
		// Rocket launchers and riot shields
		[MotionRoles.RocketReady] = (95, 0),
		[MotionRoles.RocketReload] = (625, 0),
		[MotionRoles.RocketStow] = (95, 0),
		[MotionRoles.ShieldOut] = (60, 0),
		[MotionRoles.ShieldAway] = (60, 0),
		[MotionRoles.ShieldBash] = (117, 0),
		[MotionRoles.ShieldStagger] = (270, 0),
		[MotionRoles.ShieldRecover] = (117, 0),
		[MotionRoles.ShieldHit] = (120, 0),
		[MotionRoles.ShieldHitLegL] = (125, 0),
		[MotionRoles.ShieldHitLegR] = (125, 0),
	};

	/// <summary>True when his model carries The Phantom Pain's clip set (GZ's has no left/right signals).</summary>
	bool TppClips => HasSequenceSafe( MotionRoles.SignalGoL );

	/// <summary>How long <paramref name="role"/> plays, seconds.</summary>
	internal float ActionLength( string role )
	{
		if ( CqcMoves.Find( role ) is { } move ) return move.Frames( false, !TppClips ) / 60f;
		if ( role is null || !oneShotFrames.TryGetValue( role, out var frames ) ) return ActionSeconds;
		return ( TppClips ? frames.Tpp : frames.Gz ) / 60f;
	}

	/// <summary>True when his model has the crouched walk (TPP's soldiers; Ground Zeroes' stand to move).</summary>
	internal bool CanCrouchWalk => HasSequenceSafe( MotionRoles.CrouchWalk );

	/// <summary>Whether his model has <paramref name="role"/> (false before the model is loaded).</summary>
	internal bool HasSequenceSafe( string role ) => Renderer.IsValid() && Renderer.Model is not null && HasSequence( role );

	/// <summary>True while a one-shot plays (host and clients).</summary>
	internal bool ActionPlaying => oneShot is not null && sinceAction < oneShotLength;

	/// <summary>True while an idle routine plays (host and clients): he is busy with something other than watching.</summary>
	internal bool RoutinePlaying => ActionPlaying && Array.IndexOf( MotionRoles.Routines, oneShot ) >= 0;

	/// <summary>Standing on caution or evasion with nobody in sight: the game's caution idle, rifle at low ready.</summary>
	bool OnCaution => Awareness != SoldierAwareness.Spotted && Phase is SoldierPhase.Caution or SoldierPhase.Evasion;

	void Animate()
	{
		if ( !Renderer.IsValid() ) return;

		bool rearm = false;
		if ( ActionSerial != playedSerial )
		{
			// The same role again replays: drop "acting" for a frame (another role is moved to directly)
			rearm = oneShot is not null && oneShot == Action;
			playedSerial = ActionSerial;
			oneShot = Action;
			oneShotLength = ActionDuration > 0 ? ActionDuration : ActionLength( Action );
			sinceAction = 0;
			oneShotStarted = false;
		}
		// A part another follows is held a moment past its end, for the next to take over from it
		if ( oneShot is not null && sinceAction >= oneShotLength + ( MotionRoles.Continues( oneShot ) ? 0.2f : 0f ) ) oneShot = null;
		// Sitting: his seat's loop, with nothing played over it (they're all standing or crouched)
		var sitting = SeatedMotion();
		if ( sitting is not null ) oneShot = null;
		bool still = smoothedSpeed < 12f;
		// Crouched and moving: the crouched walk where his set has it, else he stands to move
		bool crouchedPose = Crouched && ( still || HasSequenceSafe( MotionRoles.CrouchWalk ) );

		float speed = Animation.IsValid() ? Animation.MoveVelocity.WithZ( 0 ).Length : 0f;
		speed = stride.Pace( speed );
		smoothedSpeed = smoothedSpeed.LerpTo( speed, MathF.Min( 1f, Time.Delta * 8f ) );

		if ( UseGraph() )
		{
			var parameters = Renderer.Animation.Parameters;
			bool start = !moving && speed > 10f;
			moving = start || moving && speed > 5f;
			// While he stops the walk fades out as it was
			if ( start ) gaitSpeed = speed;
			else if ( moving ) gaitSpeed = gaitSpeed.LerpTo( speed, MathF.Min( 1f, Time.Delta * 25f ) );
			parameters.Set( "moving", moving );
			parameters.Set( "speed", gaitSpeed );
			// Dropped just before its end (the graph is fading it out by then), so that it isn't started over
			bool acting = oneShot is not null && ( MotionRoles.IsActionLoop( oneShot ) || MotionRoles.Continues( oneShot ) || sinceAction < oneShotLength - 0.1f );
			AnimateGaze( parameters, crouchedPose || sitting is not null, acting, start );
			parameters.Set( "stance", sitting is not null ? ( sitting == MotionRoles.CrouchIdle ? "crouch" : sitting ) : crouchedPose ? ( InCover ? "cover" : "crouch" )
				: Checking ? ( CheckingRight ? "check_alt" : "check" ) : OnCaution && !Scoping ? "check"
				: !Scoping && Awareness == SoldierAwareness.Relaxed && Phase == SoldierPhase.Sneak ? "relaxed" : "alert" );
			// On the move, what his arms do leaves his legs walking
			if ( oneShot is not null ) legs = legs.LerpTo( moving && MotionRoles.OverLegs( oneShot ) ? 1f : 0f, sinceAction < 0.05f ? 1f : MathF.Min( 1f, Time.Delta * 8f ) );
			parameters.Set( "legs", legs );
			parameters.Set( "whole", 1f - legs );
			parameters.Set( "action", oneShot ?? "none" );
			parameters.Set( "acting", acting && !rearm );
			return;
		}

		if ( oneShot is not null )
		{
			bool loop = MotionRoles.IsActionLoop( oneShot );
			if ( !oneShotStarted ) { oneShotStarted = true; Play( oneShot, looping: loop, restart: true ); }
			if ( Renderer.Sequence.Name == oneShot && ( loop || !Renderer.Sequence.IsFinished ) ) return;
			oneShot = null;
		}

		string motion;
		if ( sitting is not null ) motion = sitting;
		else if ( speed > ( WalkSpeed + RunSpeed ) * 0.5f ) motion = MotionRoles.Run;
		else if ( speed > 5f && crouchedPose ) motion = MotionRoles.CrouchWalk;
		else if ( speed > 5f ) motion = Awareness == SoldierAwareness.Relaxed && Phase == SoldierPhase.Sneak ? MotionRoles.Walk : MotionRoles.CautionWalk;
		else if ( Crouched ) motion = InCover && HasSequence( MotionRoles.CoverIdle ) ? MotionRoles.CoverIdle : MotionRoles.CrouchIdle;
		else if ( Checking ) motion = CheckingRight && HasSequence( MotionRoles.CheckAlt ) ? MotionRoles.CheckAlt : MotionRoles.Check;
		else if ( OnCaution && !Scoping ) motion = MotionRoles.Check;
		else if ( Scoping || Awareness == SoldierAwareness.Spotted || Phase != SoldierPhase.Sneak ) motion = MotionRoles.AimIdle;
		else motion = MotionRoles.Idle;
		Play( motion, looping: true, restart: false );
	}

	Sandbox.Animation.Graph graph;
	bool graphTried;

	/// <summary>Puts the soldier graph on the renderer (again, if a network refresh dropped it); false to play clips by name.</summary>
	bool UseGraph()
	{
		if ( !SoldierSettings.AnimGraph )
		{
			if ( Renderer.UseAnimGraph ) Renderer.UseAnimGraph = false;
			return false;
		}
		if ( !graphTried )
		{
			graphTried = true;
			if ( Renderer.Model?.ResourcePath is { Length: > 0 } model )
				graph = Sandbox.Animation.Graph.Load( $"{model}/{Resource.SoldierGraphLoader.ChildName}" );
			if ( graph is null ) Log.Warning( $"MGSV soldier {DisplayName}: no animation graph; playing clips by name" );
		}
		if ( graph is null ) return false;
		if ( !Renderer.UseAnimGraph || Renderer.Animation.Graph != graph )
		{
			Renderer.Animation.Graph = graph;
			Renderer.UseAnimGraph = true;
		}
		return true;
	}

	void Play( string motion, bool looping, bool restart )
	{
		if ( Renderer.UseAnimGraph ) Renderer.UseAnimGraph = false;
		if ( string.IsNullOrEmpty( motion ) || !HasSequence( motion ) ) motion = MotionRoles.Idle;
		if ( !restart && Renderer.Sequence.Name == motion ) return;
		Renderer.Sequence.Name = motion;
		Renderer.Sequence.Looping = looping;
		if ( restart ) Renderer.Sequence.Time = 0;
	}

	HashSet<string> sequences;

	bool HasSequence( string name )
	{
		if ( sequences is null )
		{
			sequences = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			if ( Renderer.Model is { } model )
				for ( int i = 0; i < model.AnimationCount; i++ ) sequences.Add( model.GetAnimationName( i ) );
		}
		return sequences.Contains( name );
	}

	void DrawDebug()
	{
		var text = $"{Phase}{( Phase != SoldierPhase.Sneak ? $" {PhaseLeft:0}s" : "" )}\n{Awareness}{( Checking ? " (checking)" : "" )}{( HeldUp ? " (held up)" : "" )}{( Grabbed ? $" ({CqcRole})" : "" )}{( Casualty is not null ? " (seeing to a comrade)" : "" )}\nnotice {NoticeMeter:0.00}  {LastBand}\n{GazeDebug}";
		DebugOverlay.Text( WorldPosition + Vector3.Up * 84f, text, 14f, TextFlag.Center, Color.White, 0f, false );
		if ( CheckPoint is { } point ) DebugOverlay.Sphere( new Sphere( point, 12f ), CheckUrgent ? Color.Red : Color.Yellow, 0f, default, false );
	}
}
