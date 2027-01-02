using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// What a wanderer sees and hears. Sight is the game's: the cones of its profile's sight set (Survive's "zombie" set
/// for wanderers, which has no far cone), shortened and narrowed by the weather, and at night by the ratio of Survive's
/// night set to its base set. The cone you stand in sets how fast its notice meter fills; crouching and keeping still
/// slow it. The rates are ours (the game's are C++): slower than a soldier's, so wanderers notice late. Hearing uses
/// the game's ranges per noise class and weather, through the same footstep classes as the soldiers and the engine's
/// stimulus bus for gunshots. There is no thrown-prop listening (the soldier's per-NPC physics poll is too dear for a
/// crowd), and each wanderer looks four times a second, at its own moment.
/// </summary>
public sealed partial class SurviveWanderer
{
	/// <summary>0 to 1: at <see cref="NoticeThreshold"/> it comes to look; at 1 it has seen you and goes for you.</summary>
	public float NoticeMeter { get; private set; }

	/// <summary>The meter level that makes it come to look.</summary>
	public const float NoticeThreshold = 0.3f;

	/// <summary>The cone the nearest target is in, for the debug overlay.</summary>
	internal string LastBand { get; private set; } = "-";

	/// <summary>How fast each cone fills the meter, per second, for someone standing and walking in plain view (no far cone).</summary>
	static readonly float[] BandRates = { 4f, 1f, 0.35f, 0f };

	/// <summary>How fast the meter drains with nobody in sight, per second.</summary>
	const float DrainRate = 0.15f;

	/// <summary>Not seeing or hearing who it goes for for this long (half at night) sends it to where they were.</summary>
	const float LoseQuarryAfter = 4f;

	const float ScanInterval = 0.25f;

	TimeUntil nextScan;
	TimeSince sinceQuarrySensed;
	Vector3 lastKnownPosition;
	Stimulus heardStimulus;
	readonly List<PlayerController> players = new();

	protected override void Think()
	{
		// Coming out of a wormhole, it is busy with that
		if ( nextScan <= 0 && Fall == WandererFall.None )
		{
			float dt = ScanInterval - nextScan;
			nextScan = ScanInterval;
			players.Clear();
			if ( !NpcConVars.NoTarget )
				foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				{
					var target = player.GameObject;
					if ( target.IsValid() && IsLiveTarget( target ) && GetDisposition( target ) == Disposition.Hostile ) players.Add( player );
				}
			UpdateBurrow();
			Look( MathF.Min( dt, 0.6f ) );
			Listen();
		}
		base.Think();
		FaceShamble();
	}

	/// <summary>
	/// The engine's navigation only turns the body into its path above 20 in/s, and a wanderer shambles at 21 (0.53 m/s):
	/// starting off, at corners and in a crowd it would walk sideways. Below that it turns itself, at its turn rate.
	/// </summary>
	void FaceShamble()
	{
		if ( !Animation.IsValid() ) return;
		var velocity = Animation.MoveVelocity.WithZ( 0 );
		float speed = velocity.Length;
		if ( speed > 3f && speed <= 20f ) TurnToward( WorldPosition + velocity, 2f );
	}

	/// <summary>One look around: fills or drains the notice meter, and acts on it.</summary>
	void Look( float dt )
	{
		// Buried, it sees nothing: only who comes close brings it out (or is grabbed). Grabbing, it is busy
		if ( Burrow == BurrowState.Grabbing ) return;
		if ( Underground ) { SenseBuried( dt ); return; }

		var set = WandererSettings.SightFor( Profile );
		var (distanceRate, angleRate) = WandererSettings.TableFor( Profile ).WeatherRates( SoldierSettings.SightWeather );

		GameObject best = null;
		SightBand bestBand = SightBand.Far;
		float bestVisibility = 0;
		foreach ( var player in players )
		{
			var target = player.GameObject;
			if ( !FoxPerception.InSight( this, set, distanceRate, angleRate, target, CalculateAimPoint( target ), out var band, out _ ) ) continue;
			if ( best is not null && band >= bestBand ) continue;
			best = target;
			bestBand = band;
			bestVisibility = FoxPerception.Visibility( player );
		}

		// An ambusher at rest only stirs for what comes close
		if ( best is not null && Profile.Kind == WandererKind.Ambusher && Mood == WandererMood.Calm && bestBand > SightBand.Indistinct ) best = null;

		if ( best is null )
		{
			LastBand = "-";
			NoticeMeter = MathF.Max( 0, NoticeMeter - DrainRate * dt );
			float loseAfter = SoldierSettings.Night ? LoseQuarryAfter * 0.5f : LoseQuarryAfter;
			if ( Mood == WandererMood.Hunting && sinceQuarrySensed > loseAfter ) LoseQuarry( lastKnownPosition );
			return;
		}

		LastBand = bestBand.ToString().ToLowerInvariant();
		if ( Mood == WandererMood.Hunting )
		{
			if ( Quarry != best ) Hunt( best );
			sinceQuarrySensed = 0;
			lastKnownPosition = best.WorldPosition;
			NoticeMeter = 1;
			return;
		}

		float rate = BandRates[(int)bestBand] * bestVisibility;
		if ( Mood == WandererMood.Curious ) rate *= 1.5f; // already looking, it makes you out sooner
		NoticeMeter = MathF.Min( 1f, NoticeMeter + rate * dt );

		if ( NoticeMeter >= 1f )
		{
			sinceQuarrySensed = 0;
			lastKnownPosition = best.WorldPosition;
			Hunt( best );
		}
		else if ( NoticeMeter >= NoticeThreshold )
			Investigate( best.WorldPosition, urgent: false );
	}

	/// <summary>A Siren camera's alarm: it goes for <paramref name="target"/> as if it had seen them (and keeps on while the alarm sounds).</summary>
	internal void HearAlarm( GameObject target )
	{
		if ( !target.IsValid() || !IsLiveTarget( target ) || Profile.Kind == WandererKind.Sentinel ) return;
		sinceQuarrySensed = 0;
		lastKnownPosition = target.WorldPosition;
		NoticeMeter = 1;
		Hunt( target );
	}

	/// <summary>Footsteps and gunshots, each heard as far as the game's range for its class in this weather.</summary>
	void Listen()
	{
		var table = WandererSettings.SoldierTable;
		string weather = SoldierSettings.HearingWeather;
		// Buried, only a noise close by brings it out; footsteps not at all while it can grab (the lure waits for them)
		float cap = Underground ? Profile.WakeNoise * SoldierSettings.Metre : float.MaxValue;
		bool footsteps = !CanGroundGrab;

		foreach ( var player in players )
		{
			if ( !footsteps ) break;
			string noise = FoxPerception.FootstepNoise( player );
			if ( noise is null ) continue;
			var target = player.GameObject;
			float range = MathF.Min( table.HearingRange( noise, weather ) * SoldierSettings.Metre, cap );
			if ( range <= 0 || target.WorldPosition.Distance( WorldPosition ) > range ) continue;
			if ( Mood == WandererMood.Hunting )
			{
				// Hearing who it goes for keeps it on them: only a quiet target gets away
				if ( target == Quarry ) { sinceQuarrySensed = 0; lastKnownPosition = target.WorldPosition; }
			}
			else Investigate( target.WorldPosition, urgent: false );
		}

		// Gunshots and the like, from the engine's stimulus bus (sandbox weapons put their shots on it)
		if ( Senses?.Disturbance is { } stimulus && stimulus != heardStimulus )
		{
			heardStimulus = stimulus;
			float range = MathF.Min( table.HearingRange( FoxPerception.StimulusNoise( stimulus ), weather ) * SoldierSettings.Metre, cap );
			if ( range > 0 && stimulus.Position.Distance( WorldPosition ) <= range )
				Investigate( stimulus.Position, urgent: stimulus.Kind == StimulusKinds.Gunshot );
		}
	}
}
