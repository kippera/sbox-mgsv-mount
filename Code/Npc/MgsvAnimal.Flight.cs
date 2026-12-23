using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// A bird (ravens, eagles, vultures, storks), flown by hand: no navigation mesh. Perched, it rests and fidgets (and a
/// bird with a walk clip, Ground Zeroes' raven, hops about). Someone coming close, a shot or a hit puts it up: its
/// take-off clip plays while it climbs away as far and as high as the clip's root goes (a raven 10 m on, a stork 13 m
/// on and 2 m up). It circles its zone (the game's TppAnimalLocatorParameter: 50 m across, 10 m up; we circle
/// a quarter to a half of that out from home, at 80 to 130 % of the height), banking into the turn, beating hard
/// (fly_fast) while it is still scared. Once nothing has scared it for its <see cref="AnimalProfile.FleeTime"/> and no
/// one is near home, it glides down toward where it was put and lands, its landing clip carrying it the last stretch.
/// </summary>
public sealed partial class MgsvAnimal
{
	enum FlightPhase { Perched, Hopping, TakingOff, Circling, Approaching, Landing }

	FlightPhase flight;
	float flightSpeed;
	Vector3 heading = Vector3.Forward;
	Vector3 zoneCentre;
	float zoneRadius, cruiseHeight;
	TimeSince sinceDisturbed = 100f;
	TimeSince sincePhase;
	float phaseLength;
	Vector3 phaseFrom, phaseTo;
	float bank;

	/// <summary>True for a bird: it flies by hand, never on the navigation mesh.</summary>
	internal bool Flies => Profile.Kind == AnimalKind.Bird;

	/// <summary>Off the ground (synced: the animation picks its flight loops from it).</summary>
	[Sync( SyncFlags.FromHost )] public bool Airborne { get; set; }

	/// <summary>Host: something scared a bird: up it goes, or (in the air) it stays up longer.</summary>
	internal void Disturb( Vector3 from )
	{
		sinceDisturbed = 0;
		if ( flight is FlightPhase.Perched or FlightPhase.Hopping ) TakeOff( from );
		else if ( flight is FlightPhase.Approaching or FlightPhase.Landing ) Climb();
	}

	void Fly()
	{
		switch ( flight )
		{
			case FlightPhase.Perched when Aloft: Soar(); return;
			case FlightPhase.Perched:
				State = AnimalState.Calm;
				Airborne = false;
				flightSpeed = 0;
				if ( Wary() ) return;
				if ( RunStep() ) return;
				if ( HasClip( MotionRoles.Walk ) && Game.Random.Float( 0f, 1f ) < 0.35f ) { StartHop(); return; }
				PickRoutine( 0f );
				return;
			case FlightPhase.Hopping: Hop(); return;
			case FlightPhase.TakingOff: TakingOff(); return;
			case FlightPhase.Circling: Circle(); return;
			case FlightPhase.Approaching: Approach(); return;
			case FlightPhase.Landing: Landing(); return;
		}
	}

	// On the ground: a few hops to a spot near by (only with a walk clip)

	void StartHop()
	{
		var to = Home + Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * Game.Random.Float( 0.3f, 2.5f ) * Metre;
		phaseTo = Ground( to ) ?? WorldPosition;
		flight = FlightPhase.Hopping;
		Hold( MotionRoles.Walk );
		sincePhase = 0;
	}

	void Hop()
	{
		var flat = ( phaseTo - WorldPosition ).WithZ( 0 );
		if ( flat.Length < 4f || sincePhase > 6f ) { flight = FlightPhase.Perched; flightSpeed = 0; Hold( MotionRoles.Idle ); return; }
		TurnToward( phaseTo, 4f );
		flightSpeed = WalkSpeed;
		var next = WorldPosition + flat.Normal * MathF.Min( flat.Length, WalkSpeed * Time.Delta );
		WorldPosition = Ground( next ) ?? next;
	}

	/// <summary>In the air from the start, somewhere on its circle.</summary>
	void Soar()
	{
		PickZone();
		heading = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward;
		WorldPosition = ( zoneCentre + heading * zoneRadius ).WithZ( cruiseHeight );
		heading = new Vector3( -heading.y, heading.x, 0 );
		WorldRotation = Rotation.LookAt( heading, Vector3.Up );
		State = AnimalState.Flying;
		Airborne = true;
		flight = FlightPhase.Circling;
		sincePhase = 0;
	}

	// Up: the take-off clip, climbing away along it

	void TakeOff( Vector3 from )
	{
		ClearRoutine();
		// Where a level has it fly in a cage or a dome: inwards
		var away = ( Zone is { } inwards ? inwards - WorldPosition : WorldPosition - from ).WithZ( 0 );
		heading = away.LengthSquared > 1f ? away.Normal : WorldRotation.Forward.WithZ( 0 ).Normal;
		// Mostly away, a little off to one side, so a flock scatters
		heading = Rotation.FromYaw( Game.Random.Float( -35f, 35f ) ) * heading;
		WorldRotation = Rotation.LookAt( heading, Vector3.Up );
		float length = HasClip( AnimalRoles.TakeOff ) ? PlayOnce( AnimalRoles.TakeOff ) : 0.8f;
		float travel = MathF.Max( Travel( AnimalRoles.TakeOff ), 3f * Metre );
		float rise = MathF.Max( Rise( AnimalRoles.TakeOff ), 2f * Metre );
		phaseFrom = WorldPosition;
		phaseTo = WorldPosition + heading * travel + Vector3.Up * rise;
		phaseLength = MathF.Max( length, 0.3f );
		sincePhase = 0;
		flight = FlightPhase.TakingOff;
		State = AnimalState.Flying;
		Airborne = true;
		Hold( AnimalRoles.FlyFast );
		PickZone();
	}

	void TakingOff()
	{
		float t = Math.Clamp( sincePhase / phaseLength, 0f, 1f );
		var flat = Vector3.Lerp( phaseFrom.WithZ( 0 ), phaseTo.WithZ( 0 ), t );
		// It leaves the ground slowly, then climbs
		float z = phaseFrom.z + ( phaseTo.z - phaseFrom.z ) * t * t;
		Move( flat.WithZ( z ) );
		if ( t < 1f ) return;
		flight = FlightPhase.Circling;
		sincePhase = 0;
	}

	/// <summary>Where it circles: about home, its zone's radius a quarter to a half of the game's, its height about the game's.</summary>
	void PickZone()
	{
		float radius = RoamRadius * Metre;
		zoneCentre = ( Zone ?? Home ) + Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * Game.Random.Float( 0f, 0.15f ) * radius;
		zoneRadius = Math.Clamp( Game.Random.Float( 0.25f, 0.5f ) * radius, 6f * Metre, ( Aloft ? 50f : 25f ) * Metre );
		cruiseHeight = ( Ground( Home ) ?? Home ).z + Profile.FlyHeight * Metre * Game.Random.Float( 0.8f, 1.3f );
		if ( Zone is { } middle ) cruiseHeight = middle.z + ZoneHeight * Metre * Game.Random.Float( -0.4f, 0.4f );
	}

	void Circle()
	{
		bool scared = sinceDisturbed < 5f;
		Hold( scared && HasClip( AnimalRoles.FlyFast ) ? AnimalRoles.FlyFast : MotionRoles.Fly );
		// A point a little ahead round the circle (anticlockwise), at its height
		var off = ( WorldPosition - zoneCentre ).WithZ( 0 );
		float angle = MathF.Atan2( off.y, off.x ) + 0.6f;
		var aim = zoneCentre + new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0 ) * zoneRadius;
		Steer( aim.WithZ( cruiseHeight ), RunSpeed * ( scared ? 1.15f : 1f ) );
		if ( Aloft || sinceDisturbed < Profile.FleeTime || sincePhase < 8f ) return;
		// Nobody near home: down it comes
		if ( Nearest( out _ ) is { } who && who.WorldPosition.Distance( Home ) < Profile.Alarm * 2f * Metre ) { sincePhase = 0; return; }
		flight = FlightPhase.Approaching;
		phaseTo = Ground( Home ) ?? Home;
		sincePhase = 0;
	}

	/// <summary>Gliding in toward home, lower the closer it gets, until its landing clip can carry it the rest of the way.</summary>
	void Approach()
	{
		var spot = phaseTo;
		float landTravel = MathF.Max( Travel( AnimalRoles.Land ), 1.5f * Metre );
		float landDrop = MathF.Max( -Rise( AnimalRoles.Land ), 0.4f * Metre );
		float flat = ( spot - WorldPosition ).WithZ( 0 ).Length;
		Hold( HasClip( AnimalRoles.Hover ) && flat < landTravel * 2f ? AnimalRoles.Hover : MotionRoles.Fly );
		float height = spot.z + landDrop + MathF.Max( flat - landTravel, 0f ) * 0.35f;
		Steer( spot.WithZ( MathF.Min( height, cruiseHeight ) ), MathF.Max( RunSpeed * 0.7f, landTravel / MathF.Max( Length( AnimalRoles.Land ), 0.5f ) ) );
		if ( flat <= landTravel + 0.5f * Metre ) StartLanding( spot );
		else if ( sincePhase > 30f ) { flight = FlightPhase.Circling; sincePhase = 0; } // can't get in: round again
	}

	void StartLanding( Vector3 spot )
	{
		float length = HasClip( AnimalRoles.Land ) ? PlayOnce( AnimalRoles.Land ) : 0.6f;
		phaseFrom = WorldPosition;
		phaseTo = spot;
		phaseLength = MathF.Max( length, 0.3f );
		sincePhase = 0;
		flight = FlightPhase.Landing;
		var flat = ( spot - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared > 1f ) heading = flat.Normal;
	}

	void Landing()
	{
		float t = Math.Clamp( sincePhase / phaseLength, 0f, 1f );
		var flat = Vector3.Lerp( phaseFrom.WithZ( 0 ), phaseTo.WithZ( 0 ), 1f - ( 1f - t ) * ( 1f - t ) );
		float z = phaseFrom.z + ( phaseTo.z - phaseFrom.z ) * MathF.Sqrt( t );
		Move( flat.WithZ( z ) );
		if ( t < 1f ) return;
		WorldPosition = phaseTo;
		WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
		flight = FlightPhase.Perched;
		Airborne = false;
		flightSpeed = 0;
		State = AnimalState.Calm;
		ClearRoutine();
		Hold( MotionRoles.Idle );
	}

	/// <summary>Scared on the way down: back up to circling height.</summary>
	void Climb()
	{
		flight = FlightPhase.Circling;
		sincePhase = 0;
		Hold( HasClip( AnimalRoles.FlyFast ) ? AnimalRoles.FlyFast : MotionRoles.Fly );
	}

	/// <summary>Turns its heading toward <paramref name="aim"/> at its turn rate and flies on at <paramref name="speed"/>, climbing or sinking at most 3 m/s.</summary>
	void Steer( Vector3 aim, float speed )
	{
		var want = ( aim - WorldPosition ).WithZ( 0 );
		float turn = 0;
		if ( want.LengthSquared > 1f )
		{
			float from = MathF.Atan2( heading.y, heading.x ) * 180f / MathF.PI;
			float to = MathF.Atan2( want.y, want.x ) * 180f / MathF.PI;
			float delta = ( to - from + 540f ) % 360f - 180f;
			turn = Math.Clamp( delta, -Profile.TurnRate * Time.Delta, Profile.TurnRate * Time.Delta );
			heading = Rotation.FromYaw( turn ) * heading;
		}
		// Something ahead: up over it
		var ahead = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8f, WorldPosition + Vector3.Up * 8f + heading * 4f * Metre ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "player", "ragdoll", "debris", "trigger" ).Run();
		float climb = Math.Clamp( aim.z - WorldPosition.z, -3f * Metre * Time.Delta, 3f * Metre * Time.Delta );
		if ( ahead.Hit ) climb = 4f * Metre * Time.Delta;
		var next = WorldPosition + heading * speed * Time.Delta + Vector3.Up * climb;
		// Never into the ground
		if ( Ground( next ) is { } floor && next.z < floor.z + 1f * Metre && flight == FlightPhase.Circling ) next.z = floor.z + 1f * Metre;
		flightSpeed = speed;
		float rate = Time.Delta > 0 ? turn / Time.Delta : 0f;
		bank = bank.LerpTo( Math.Clamp( -rate * 0.35f, -30f, 30f ), MathF.Min( 1f, Time.Delta * 3f ) );
		WorldPosition = next;
		WorldRotation = Rotation.From( 0f, MathF.Atan2( heading.y, heading.x ) * 180f / MathF.PI, bank );
	}

	/// <summary>Moves to <paramref name="next"/>, facing its heading, level (take-off and landing).</summary>
	void Move( Vector3 next )
	{
		flightSpeed = Time.Delta > 0 ? ( next - WorldPosition ).WithZ( 0 ).Length / Time.Delta : 0f;
		WorldPosition = next;
		bank = bank.LerpTo( 0f, MathF.Min( 1f, Time.Delta * 4f ) );
		WorldRotation = Rotation.From( 0f, MathF.Atan2( heading.y, heading.x ) * 180f / MathF.PI, bank );
	}

	/// <summary>The ground under <paramref name="point"/> (world, people and props aside), or null.</summary>
	Vector3? Ground( Vector3 point )
	{
		var trace = Scene.Trace.Ray( point + Vector3.Up * 2f * Metre, point + Vector3.Down * 60f * Metre ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "player", "playercontroller", "ragdoll", "debris", "trigger" ).Run();
		return trace.Hit ? trace.HitPosition : null;
	}
}
