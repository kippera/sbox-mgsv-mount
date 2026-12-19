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
	Vector3 lastSeenPosition;

	protected override void Think()
	{
		if ( nextScan <= 0 )
		{
			float dt = ScanInterval - nextScan;
			nextScan = ScanInterval;
			Look( MathF.Min( dt, 0.5f ) );
			Listen();
		}
		base.Think();
	}

	/// <summary>One look around: fills or drains the notice meter, and acts on it.</summary>
	void Look( float dt )
	{
		var senses = SoldierSettings.Senses;
		var set = senses.SightFor( Awareness == SoldierAwareness.Spotted ? "combat" : SoldierSettings.Night ? "night" : "base" );
		var (distanceRate, angleRate) = senses.WeatherRates( SoldierSettings.SightWeather );

		GameObject best = null;
		SightBand bestBand = SightBand.Far;
		Vector3 bestPoint = default;
		float bestVisibility = 0;

		if ( !NpcConVars.NoTarget )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				var target = player.GameObject;
				if ( !target.IsValid() || !IsLiveTarget( target ) || GetDisposition( target ) != Disposition.Hostile ) continue;
				if ( !InSight( set, distanceRate, angleRate, target, out var band, out var point ) ) continue;
				if ( best is not null && band >= bestBand ) continue;
				best = target;
				bestBand = band;
				bestPoint = point;
				bestVisibility = Visibility( player );
			}

		if ( best is null )
		{
			LastBand = "-";
			NoticeMeter = MathF.Max( 0, NoticeMeter - 0.12f * dt );
			if ( Awareness == SoldierAwareness.Spotted && sinceSeenSpotted > LoseSightAfter ) LoseSight( lastSeenPosition );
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
			return;
		}

		float rate = BandRates[(int)bestBand] * bestVisibility;
		if ( Awareness == SoldierAwareness.Suspicious ) rate *= 1.5f; // looking for something, he sees it sooner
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
	/// Whether <paramref name="target"/> is inside one of the set's cones and in the open: the innermost cone it is in,
	/// and the point of it he can see (eyes or chest). Contact range (2 m, the game's contact sight form) counts as
	/// discovery even off to the side.
	/// </summary>
	bool InSight( SightSet set, float distanceRate, float angleRate, GameObject target, out SightBand band, out Vector3 point )
	{
		band = SightBand.Far;
		point = default;
		var eye = EyePosition;
		var head = CalculateEyePosition( target );
		var chest = CalculateAimPoint( target );

		var to = chest - eye;
		float metres = to.Length / SoldierSettings.Metre;
		var local = WorldRotation.Inverse * to;
		float horizontal = MathF.Abs( MathF.Atan2( local.y, local.x ) ) * 180f / MathF.PI;
		float vertical = MathF.Abs( MathF.Atan2( local.z, new Vector2( local.x, local.y ).Length ) ) * 180f / MathF.PI;

		bool found = false;
		if ( metres <= 2f && horizontal <= 65f ) { band = SightBand.Discovery; found = true; }
		else
			for ( int i = 0; i < 4 && !found; i++ )
			{
				var cone = set.Cones[i];
				if ( cone.IsEmpty ) continue;
				if ( metres <= cone.Distance * distanceRate && horizontal <= cone.HorizontalAngle * angleRate * 0.5f && vertical <= cone.VerticalAngle * angleRate * 0.5f )
				{
					band = (SightBand)i;
					found = true;
				}
			}
		if ( !found ) return false;

		if ( CanSee( eye, head, target ) ) { point = head; return true; }
		if ( CanSee( eye, chest, target ) ) { point = chest; return true; }
		return false;
	}

	bool CanSee( Vector3 from, Vector3 to, GameObject target )
	{
		var trace = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).Run();
		return !trace.Hit || ( trace.GameObject.IsValid() && trace.GameObject.Root == target.Root );
	}

	/// <summary>
	/// How easy someone is to see, 0.3 to 1.3: crouching and keeping still hide you; running gives you away. The
	/// game's camouflage index (suit, ground, light) has no s&amp;box equivalent, so stance and movement stand in for it.
	/// </summary>
	static float Visibility( PlayerController player )
	{
		float visibility = player.IsDucking ? 0.55f : 1f;
		float speed = player.Velocity.WithZ( 0 ).Length;
		if ( speed < 10f ) visibility *= 0.75f;
		else if ( speed > 250f ) visibility *= 1.25f;
		return Math.Clamp( visibility, 0.3f, 1.3f );
	}

	// Hearing ------------------------------------------------------------------------------------------------------

	Stimulus heardStimulus;
	readonly Dictionary<Rigidbody, float> propSpeeds = new();

	/// <summary>Footsteps, gunshots and things landing nearby, each heard as far as the game's range for its class.</summary>
	void Listen()
	{
		if ( Awareness == SoldierAwareness.Spotted ) return;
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
					Suspect( target.WorldPosition, urgent: false, startle: Awareness == SoldierAwareness.Relaxed );
			}

		// Gunshots and the like, from the engine's stimulus bus (sandbox weapons put their shots on it)
		if ( Senses?.Disturbance is { } stimulus && stimulus != heardStimulus )
		{
			heardStimulus = stimulus;
			string noise = stimulus.Kind == StimulusKinds.Gunshot ? "ll" : "l";
			float range = senses.HearingRange( noise, weather ) * SoldierSettings.Metre;
			if ( range > 0 && stimulus.Position.Distance( WorldPosition ) <= range )
				Suspect( stimulus.Position, urgent: stimulus.Kind == StimulusKinds.Gunshot, startle: Awareness == SoldierAwareness.Relaxed );
		}

		ListenForProps( senses.HearingRange( "s", weather ) * SoldierSettings.Metre );
	}

	/// <summary>
	/// The game's classes for a player's footsteps: crouch-walking "ss" (4.5 m), walking "hs" (5.5 m), running "s"
	/// (9 m), sprinting "m" (15 m); standing still makes none. Which action is which class is the game's C++, so this
	/// is our reading of how it plays.
	/// </summary>
	static string FootstepNoise( PlayerController player )
	{
		if ( !player.IsOnGround ) return null;
		float speed = player.Velocity.WithZ( 0 ).Length;
		if ( speed < 30f ) return null;
		if ( player.IsDucking ) return "ss";
		if ( speed < 150f ) return "hs";
		if ( speed < 260f ) return "s";
		return "m";
	}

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
				Suspect( go.WorldPosition, urgent: false, startle: Awareness == SoldierAwareness.Relaxed );
			propSpeeds[body] = speed;
		}
		foreach ( var gone in propSpeeds.Keys.Where( b => !seen.Contains( b ) ).ToList() ) propSpeeds.Remove( gone );
	}
}
