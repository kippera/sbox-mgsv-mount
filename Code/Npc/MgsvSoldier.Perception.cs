using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// What a soldier sees and hears. Sight is the game's: four nested cones per sight set (discovery, indistinct, dim,
/// far; day, night, or combat once he has seen you), shortened and narrowed by the weather. The cone you stand in sets
/// how fast his notice meter fills; crouching and keeping still slow it. How fast each cone fills the meter is the
/// game's own C++ and isn't in its data, so those rates are ours, tuned to play like it: the discovery cone is all but
/// instant, the far cone only ever makes him suspicious. Hearing uses the game's ranges per noise class and weather.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>0 to 1: at <see cref="NoticeThreshold"/> he is suspicious and comes to check; at 1 he has seen you.</summary>
	public float NoticeMeter { get; private set; }

	/// <summary>The meter level that makes him start and come to check.</summary>
	public const float NoticeThreshold = 0.3f;

	/// <summary>The cone the target he is watching is in, for the debug overlay.</summary>
	internal string LastBand { get; private set; } = "-";

	/// <summary>How fast each cone fills the meter, per second, for someone standing and walking in plain view.</summary>
	static readonly float[] BandRates = { 4f, 1.4f, 0.55f, 0.22f };

	/// <summary>Losing sight of who he spotted for this long sends him to where they were.</summary>
	const float LoseSightAfter = 2.5f;

	const float ScanInterval = 0.15f;

	TimeUntil nextScan;
	TimeSince sinceSeenSpotted;
	TimeSince sinceRadio;
	Vector3 lastSeenPosition;

	/// <summary>Whether his last look saw who he spotted (not just remembers them).</summary>
	internal bool SeesTarget { get; private set; }

	/// <summary>
	/// Where he aims and turns while fighting: the target while he sees them; else where a squadmate just saw them, or
	/// where he last did. Never where they are now behind cover.
	/// </summary>
	internal Vector3 TargetPoint =>
		SeesTarget && SpottedTarget.IsValid() ? CalculateAimPoint( SpottedTarget )
		: Squad is { } squad && squad.SinceSeen < 0.5f && squad.LastKnown is { } shared ? shared + Vector3.Up * 40f
		: lastSeenPosition + Vector3.Up * 40f;

	protected override void Think()
	{
		UpdateReaction();
		UpdateHoldUp();
		UpdateCqc();
		UpdateBash();
		if ( KnockedOut || HeldUp || Grabbed ) nextScan = ScanInterval; // out cold, held up or held: sees and hears nothing
		if ( nextScan <= 0 )
		{
			float dt = ScanInterval - nextScan;
			nextScan = ScanInterval;
			Look( MathF.Min( dt, 0.5f ) );
			Listen();
			UpdatePhase();
			MindLeader();
			MindCasualties();
			MindRocket();
			MindHaste();
		}
		base.Think();
	}

	/// <summary>One look around: fills or drains the notice meter, and acts on it.</summary>
	void Look( float dt )
	{
		var senses = SoldierSettings.Senses;
		bool fighting = Awareness == SoldierAwareness.Spotted || Phase >= SoldierPhase.Evasion;
		var set = senses.SightFor( fighting ? "combat" : SoldierSettings.Night && !SeesByNight ? "night" : "base" );
		gaze = null;
		if ( IsSeated && GetComponentInParent<MgsvVehicle>() is { } vehicle )
		{
			// Crewing one of the game's vehicles: its own sight set (none for the night: as much less as his own is), his gun's way
			if ( !string.IsNullOrEmpty( vehicle.CrewSight ) )
			{
				set = senses.SightFor( vehicle.CrewSight );
				if ( SoldierSettings.Night && !fighting ) set = set.ScaledLike( senses.SightFor( "base" ), senses.SightFor( "night" ) );
			}
			gaze = vehicle.Gaze( this );
		}
		// Shooting from his seat, he's turned to them
		if ( SeatFiring && SpottedTarget.IsValid() ) gaze = Rotation.LookAt( TargetPoint - EyePosition );
		var (distanceRate, angleRate) = senses.WeatherRates( SoldierSettings.SightWeather );

		GameObject best = null;
		SightBand bestBand = SightBand.Far;
		// By night, who stands in a searchlight's beam is seen as by day, and best by the one behind it
		bool night = SoldierSettings.Night && !fighting && !IsSeated && !SeesByNight;
		var searchlight = SoldierSettings.Night ? Searchlight : null;
		// A sniper sees through his scope besides, where it points
		var scope = Scoping ? ScopeSight( senses ) : null;
		var through = scope is null ? default : Rotation.LookAt( GazePoint - EyePosition );
		float scopeRate = distanceRate * ( SoldierSettings.Night && !fighting ? 0.7f : 1f );
		Vector3 bestPoint = default;
		float bestVisibility = 0, bestScore = float.MaxValue;

		foreach ( var (target, visibility, onUs) in Hostiles() )
		{
			var chest = CalculateAimPoint( target );
			bool seen = InSight( night && ( MgsvMapSearchlight.IsLit( Scene, chest, target ) || LitByGun( Scene, chest, target ) ) ? senses.SightFor( "base" ) : set, distanceRate, angleRate, target, out var band, out var point );
			if ( scope is not null && ( !seen || band > SightBand.Indistinct )
				&& FoxPerception.InSight( this, scope, scopeRate, angleRate, target, chest, out var inScope, out var scoped, through ) && ( !seen || inScope < band ) )
			{
				seen = true;
				band = inScope;
				point = scoped;
			}
			if ( searchlight.IsValid() && searchlight.Shows( chest, target ) is { } lit && ( !seen || lit < band ) )
			{
				seen = true;
				band = lit;
				point = chest;
			}
			// On him or on whom he follows: he knows it whichever way he looks
			if ( !seen && onUs && FoxPerception.CanSee( this, EyePosition, chest, target ) )
			{
				seen = true;
				band = SightBand.Discovery;
				point = chest;
			}
			if ( !seen ) continue;
			// The plainest in sight, then the nearest; the one he's on already unless another is much plainer
			float score = (int)band * 10f + target.WorldPosition.Distance( WorldPosition ) / ( 30f * SoldierSettings.Metre ) - ( target == SpottedTarget ? 15f : 0f );
			if ( score >= bestScore ) continue;
			best = target;
			bestBand = band;
			bestPoint = point;
			bestVisibility = visibility;
			bestScore = score;
		}

		SeesTarget = best is not null && ( Awareness != SoldierAwareness.Spotted || best == SpottedTarget || !SpottedTarget.IsValid() );
		if ( SoldierSettings.Debug && Awareness == SoldierAwareness.Spotted )
			DebugOverlay.Line( EyePosition, best is not null ? bestPoint : lastSeenPosition + Vector3.Up * 40f, best is not null ? Color.Green : Color.Red, ScanInterval, default, false );

		if ( best is null )
		{
			LastBand = "-";
			NoticeMeter = MathF.Max( 0, NoticeMeter - 0.12f * dt );
			// Down behind cover he can't see, but while a squadmate still does he doesn't count it as lost
			bool squadSees = InCover && Squad is { } squad && squad.SinceSeen < LoseSightAfter;
			if ( Awareness == SoldierAwareness.Spotted && sinceSeenSpotted > LoseSightAfter && !squadSees ) LoseSight( lastSeenPosition );
			return;
		}

		LastBand = bestBand.ToString().ToLowerInvariant();
		if ( Awareness == SoldierAwareness.Spotted )
		{
			// Already seen: he keeps track of where they are, and of the next target if this one is gone
			if ( SpottedTarget != best ) Spot( best );
			sinceSeenSpotted = 0;
			lastSeenPosition = best.WorldPosition;
			NoticeMeter = 1;
			Squad?.Sighted( this, best );
			// Keeps the others' picture current while he can see you
			if ( sinceRadio > 2f ) { sinceRadio = 0; RaisePhase( SoldierPhase.Alert, lastSeenPosition, radio: true ); }
			return;
		}

		float rate = BandRates[(int)bestBand] * bestVisibility;
		if ( Awareness == SoldierAwareness.Suspicious || Phase == SoldierPhase.Caution ) rate *= 1.5f; // looking for something, he sees it sooner
		if ( Phase >= SoldierPhase.Evasion ) rate *= 3f; // hunting you: a glimpse is enough
		// The far cone only ever makes him suspicious
		float cap = bestBand == SightBand.Far ? NoticeThreshold + 0.05f : 1f;
		if ( NoticeMeter < cap ) NoticeMeter = MathF.Min( cap, NoticeMeter + rate * dt );

		if ( NoticeMeter >= 1f )
		{
			sinceSeenSpotted = 0;
			lastSeenPosition = best.WorldPosition;
			Spot( best );
		}
		else if ( NoticeMeter >= NoticeThreshold )
		{
			// "?": he starts, and comes to check where he saw something (not quite where it is now)
			Suspect( best.WorldPosition, urgent: false, startle: Awareness == SoldierAwareness.Relaxed );
		}
	}

	/// <summary>
	/// Everyone he would shoot at, seen or not: players, and other sides' NPCs (a friendly soldier's enemies, and his
	/// for them); how easy each is to see, and whether it is on him or on whom he follows. Beasts only count for a
	/// friendly soldier, and only while they attack.
	/// </summary>
	IEnumerable<(GameObject Target, float Visibility, bool OnUs)> Hostiles()
	{
		if ( !NpcConVars.NoTarget )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				var target = player.GameObject;
				if ( target.IsValid() && IsLiveTarget( target ) && GetDisposition( target ) == Disposition.Hostile ) yield return (target, Visibility( player ), false);
			}
		if ( Scene.GetSystem<NpcSystem>()?.Npcs is not { } npcs ) yield break;
		foreach ( var npc in npcs )
		{
			if ( !npc.IsValid() || npc == this || npc.Faction == Faction || npc.Health <= 0 ) continue;
			if ( npc.WorldPosition.Distance( WorldPosition ) > NpcSight * SoldierSettings.Metre ) continue;
			var target = npc.GameObject;
			if ( GetDisposition( target ) != Disposition.Hostile || !IsLiveTarget( target ) ) continue;
			if ( npc is MgsvAnimal { State: not AnimalState.Hunting } || npc is MgsvAnimal && Faction != Factions.Ally ) continue;
			var soldier = npc as MgsvSoldier;
			if ( soldier is { KnockedOut: true } or { HeldUp: true } or { Grabbed: true } ) continue;
			yield return (target, soldier is { Crouched: true } ? 0.6f : 0.9f, Following && soldier is { Awareness: SoldierAwareness.Spotted } && ( soldier.SpottedTarget == Leader || soldier.SpottedTarget == GameObject ));
		}
	}

	/// <summary>Further off than this he isn't looking out for other NPCs, metres.</summary>
	const float NpcSight = 150f;

	/// <summary>Which way he looks when it isn't the way he faces (in a vehicle).</summary>
	Rotation? gaze;

	/// <summary>Whether <paramref name="target"/> is in one of the set's cones and in the open (<see cref="FoxPerception.InSight"/>).</summary>
	bool InSight( SightSet set, float distanceRate, float angleRate, GameObject target, out SightBand band, out Vector3 point ) =>
		FoxPerception.InSight( this, set, distanceRate, angleRate, target, CalculateAimPoint( target ), out band, out point, gaze );

	static float Visibility( PlayerController player ) => FoxPerception.Visibility( player );

	// Hearing ------------------------------------------------------------------------------------------------------

	Stimulus heardStimulus;
	readonly Dictionary<Rigidbody, float> propSpeeds = new();

	/// <summary>Footsteps, gunshots and things landing nearby, each heard as far as the game's range for its class.</summary>
	void Listen()
	{
		if ( Awareness == SoldierAwareness.Spotted || Following ) return;
		var senses = SoldierSettings.Senses;
		string weather = SoldierSettings.HearingWeather;

		// Footsteps: the noise class by how the player moves
		if ( !NpcConVars.NoTarget )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				var target = player.GameObject;
				if ( !target.IsValid() || !IsLiveTarget( target ) || GetDisposition( target ) != Disposition.Hostile ) continue;
				string noise = FootstepNoise( player );
				if ( noise is null ) continue;
				float range = senses.HearingRange( noise, weather ) * SoldierSettings.Metre;
				if ( range > 0 && target.WorldPosition.Distance( WorldPosition ) <= range )
					Suspect( target.WorldPosition, urgent: false, startle: Awareness == SoldierAwareness.Relaxed, RadioLines.Heard );
			}

		// Gunshots and the like, from the engine's stimulus bus (sandbox weapons put their shots on it)
		if ( Senses?.Disturbance is { } stimulus && stimulus != heardStimulus )
		{
			heardStimulus = stimulus;
			string noise = FoxPerception.StimulusNoise( stimulus );
			float range = senses.HearingRange( noise, weather ) * SoldierSettings.Metre;
			// Friendly soldiers don't run after the shots of their own
			if ( Faction == Factions.Ally && stimulus.Source.IsValid() && GetDisposition( stimulus.Source ) == Disposition.Friendly ) range = 0;
			if ( range > 0 && stimulus.Position.Distance( WorldPosition ) <= range )
				Suspect( stimulus.Position, urgent: stimulus.Kind == StimulusKinds.Gunshot, startle: Awareness == SoldierAwareness.Relaxed,
					stimulus.Kind == StimulusKinds.Gunshot ? RadioLines.Gunfire : RadioLines.Heard );
		}

		ListenForProps( senses.HearingRange( "s", weather ) * SoldierSettings.Metre );
	}

	static string FootstepNoise( PlayerController player ) => FoxPerception.FootstepNoise( player );

	/// <summary>
	/// A thrown or knocked object landing within the game's "s" range (9 m): a fast-moving prop that suddenly slows. This
	/// is the s&amp;box stand-in for the game's thrown magazine.
	/// </summary>
	void ListenForProps( float range )
	{
		if ( range <= 0 ) return;
		var seen = new HashSet<Rigidbody>();
		foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, range ) ) )
		{
			var body = go.GetComponent<Rigidbody>();
			if ( !body.IsValid() || !body.MotionEnabled || go.Root == GameObject.Root ) continue;
			if ( go.Root.GetComponent<PlayerController>().IsValid() || go.Root.GetComponent<BaseNpc>().IsValid() ) continue;
			seen.Add( body );
			float speed = body.Velocity.Length;
			if ( propSpeeds.TryGetValue( body, out float before ) && before > 150f && speed < before * 0.4f )
				Suspect( go.WorldPosition, urgent: false, startle: Awareness == SoldierAwareness.Relaxed, RadioLines.Heard );
			propSpeeds[body] = speed;
		}
		foreach ( var gone in propSpeeds.Keys.Where( b => !seen.Contains( b ) ).ToList() ) propSpeeds.Remove( gone );
	}
}
