using FoxEngine.Formats;
using Sandbox.Navigation;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Reinforcements, as the game's command posts send for them (TppReinforceBlock): a fight that goes on or goes badly, and a
/// soldier radios for more. A vehicle of their army comes from somewhere out of sight: a jeep or a truck with up to four
/// men, and once they have learnt to fight you (<see cref="SoldierRevenge"/>) an APC, a tank or a gunship. It drives at
/// the fight; near it, or stuck, or shot up, the men get out and join in. Where no vehicle can stand they come on foot. The host runs it.
/// </summary>
internal sealed class SoldierReinforcements : GameObjectSystem<SoldierReinforcements>
{
	/// <summary>How a side's fight stands.</summary>
	sealed class Fight
	{
		public TimeSince Began = 0f, Seen = 0f;
		public int Most, Calls;
		public bool On;
		public TimeSince LastCall = 1000f;

		/// <summary>On their way: when they get here, where to, and who asked (for the army they belong to).</summary>
		public bool Coming;
		public TimeUntil Arrive, GiveUp;
		public Vector3 Where;
		public string Army;
	}

	/// <summary>A vehicle that has come.</summary>
	sealed class Ride
	{
		public GameObject Object;
		public MgsvVehicle Vehicle;
		public MgsvVehicleDrive Drive;
		public string Side;
		public bool Lands, Landing;
		public TimeSince Came = 0f, Moved = 0f, Told = 10f, Left = 0f, Out = 0f;
		public Vector3 Last;
	}

	readonly Dictionary<string, Fight> fights = new();
	readonly List<Ride> rides = new();
	TimeUntil nextTick;

	/// <summary>Of a side: this many in a fight before they call for more; two lost, or a fight this long (seconds), and they do.</summary>
	const int Enough = 4, Lost = 2;
	const float Drags = 45f, Settles = 15f, BetweenCalls = 150f, Carried = 4;

	static float Metre => SoldierSettings.Metre;

	public SoldierReinforcements( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 3, Tick, "MGSV reinforcements" );
	}

	void Tick()
	{
		if ( Scene.IsEditor || !Networking.IsHost || nextTick > 0 ) return;
		nextTick = 0.5f;
		for ( int i = rides.Count - 1; i >= 0; i-- )
			if ( !Follow( rides[i] ) ) rides.RemoveAt( i );
		if ( !SoldierSettings.Reinforce ) return;
		foreach ( var side in Scene.GetAllComponents<MgsvSoldier>().Where( s => s.Faction is not null && s.Faction != Factions.Ally && !s.Following ).GroupBy( s => s.Faction ).ToList() )
			Weigh( side.Key, side.ToList() );
	}

	void Weigh( string side, List<MgsvSoldier> soldiers )
	{
		if ( !fights.TryGetValue( side, out var fight ) ) fights[side] = fight = new();
		if ( fight.Coming )
		{
			if ( fight.Arrive <= 0 ) Arrive( side, fight );
			return;
		}
		// (those in vehicles are not counted: a patrol car's crew alone calls nobody)
		var fit = soldiers.Where( s => s.Health > 0 && !s.KnockedOut && !s.HeldUp && !s.Grabbed && !s.IsSeated && s.Phase == SoldierPhase.Alert ).ToList();
		var sees = fit.FirstOrDefault( s => s.Awareness == SoldierAwareness.Spotted && s.SpottedTarget.IsValid() );
		if ( fit.Count == 0 )
		{
			// The alarm is over (or nobody is left to raise it): the next one starts afresh
			fight.On = false;
			return;
		}
		if ( !fight.On )
		{
			fight.On = true;
			fight.Began = fight.Seen = 0;
			fight.Most = fight.Calls = 0;
		}
		fight.Most = Math.Max( fight.Most, fit.Count );
		if ( sees is not null ) fight.Seen = 0;
		if ( fight.Most < Enough || fight.Began < Settles || fight.Seen > 20f || fight.LastCall < BetweenCalls || fight.Calls >= SoldierRevenge.Reinforcements || rides.Count( r => r.Side == side ) >= 2 ) return;
		if ( fight.Most - fit.Count < Lost && fight.Began < Drags ) return;
		// Whoever has his hands free gets on the radio; the post may be busy with another: then in a moment
		var caller = fit.OrderBy( s => s == sees ? 1 : 0 ).FirstOrDefault( s => !s.Reacting && !s.ActionPlaying );
		if ( caller is null || !SoldierRadio.Report( caller, RadioLines.Reinforce ) ) return;
		fight.Calls++;
		fight.LastCall = 0;
		fight.Coming = true;
		fight.Arrive = MathF.Max( SoldierSettings.ReinforceDelay, 1f ) * Game.Random.Float( 0.8f, 1.3f );
		fight.GiveUp = fight.Arrive + 20f;
		fight.Where = caller.LastKnown ?? caller.WorldPosition;
		fight.Army = SoldierArms.IsWestern( caller.Renderer?.Model?.ResourcePath ) ? "west" : "east";
		Log.Info( $"MGSV soldiers call for reinforcements ({fight.Army}), here in about {(float)fight.Arrive:0} s" );
	}

	// Arriving ---------------------------------------------------------------------------------------------------------

	void Arrive( string side, Fight fight )
	{
		// The fight may have moved on
		if ( Scene.GetAllComponents<MgsvSoldier>().FirstOrDefault( s => s.Faction == side && s.Health > 0 && s.Phase == SoldierPhase.Alert && s.LastKnown is not null ) is { } one ) fight.Where = one.LastKnown.Value;
		string kind = Choose( fight.Army );
		bool flies = kind == "enemy_heli";
		// A few places a tick; on foot when there is none for a vehicle
		for ( int i = 0; i < 8; i++ )
		{
			bool last = fight.GiveUp < 8f;
			if ( ( flies ? InTheAir( fight.Where ) : OnTheGround( fight.Where, last ) ) is not { } at ) continue;
			fight.Coming = false;
			if ( last && !flies ) OnFoot( side, fight, at.Position );
			else if ( !Drive( side, fight, kind, at ) ) OnFoot( side, fight, at.Position );
			return;
		}
		if ( fight.GiveUp > 0 ) { fight.Arrive = 0.4f; return; }
		fight.Coming = false;
		Log.Info( "MGSV reinforcements: nowhere out of sight for them to come from" );
	}

	/// <summary>What they come in, by how far they have learnt to fight back (the game's super and black reinforcements).</summary>
	static string Choose( string army )
	{
		int level = SoldierRevenge.Level( SoldierRevenge.Kind.Combat );
		bool west = army == "west";
		float roll = Game.Random.Float();
		if ( level >= 5 && roll < 0.3f ) return "enemy_heli";
		if ( level >= 4 && roll < 0.55f ) return west ? "west_tnk" : "east_tnk";
		if ( level >= 4 && roll < 0.75f ) return west ? "west_wav_cannon" : "east_wav_rocket";
		if ( level >= 3 ) return west ? "west_wav_machinegun" : "east_wav";
		return army + ( roll < 0.5f ? "_trc" : "_lv" );
	}

	/// <summary>A place to drive from: on the navmesh with a way to the fight, room for a truck, far enough off, and nobody looking.</summary>
	global::Transform? OnTheGround( Vector3 where, bool near )
	{
		if ( Scene.NavMesh is not { IsEnabled: true } navmesh ) return null;
		float least = ( near ? 35f : 70f ) * Metre, most = ( near ? 90f : 170f ) * Metre;
		if ( navmesh.GetRandomPoint( where, most ) is not Vector3 point || point.Distance( where ) < least || Seen( point + Vector3.Up * 1.5f * Metre ) ) return null;
		var path = navmesh.CalculatePath( new CalculatePathRequest { Start = point, Target = navmesh.GetClosestPoint( where ) ?? where } );
		if ( !path.IsValid || path.Status != NavMeshPathStatus.Complete || path.Points.Count < 2 ) return null;
		var ahead = where - point;
		foreach ( var step in path.Points )
			if ( step.Position.Distance( point ) > 5f * Metre ) { ahead = step.Position - point; break; }
		var facing = Rotation.LookAt( ahead.WithZ( 0f ).Normal );
		if ( near ) return new global::Transform( point, facing );
		var room = Scene.Trace.Box( new Vector3( 8f, 3.2f, 2.4f ) * Metre, point + Vector3.Up * 2f * Metre, point + Vector3.Up * 2.1f * Metre ).Rotated( facing ).WithoutTags( "trigger", "playerclip" ).Run();
		return room.Hit || room.StartedSolid ? null : new global::Transform( point + Vector3.Up * 0.3f * Metre, facing );
	}

	global::Transform? InTheAir( Vector3 where )
	{
		var away = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward;
		var at = where + away * 190f * Metre + Vector3.Up * 60f * Metre;
		var facing = Rotation.LookAt( -away );
		return Scene.Trace.Ray( where + Vector3.Up * 60f * Metre, at ).Radius( 6f * Metre ).WithoutTags( "trigger", "player", "npc" ).Run().Hit ? null : new global::Transform( at, facing );
	}

	/// <summary>Some player could see it there.</summary>
	bool Seen( Vector3 point )
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var eye = player.EyePosition;
			if ( eye.Distance( point ) < 30f * Metre ) return true;
			if ( !Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "npc", "ragdoll", "debris" ).Run().Hit ) return true;
		}
		return false;
	}

	bool Drive( string side, Fight fight, string kind, global::Transform at )
	{
		if ( Effects.MgsvEffects.Mount is not { } mount ) return false;
		string path;
		lock ( mount.CrewedVehicles ) path = mount.CrewedVehicles.Where( v => v.Id == kind ).Select( v => v.Prefab ).FirstOrDefault();
		GameObject go = null;
		try { go = path is not null && PrefabFile.Load( path ) is { } prefab ? GameObject.Clone( prefab, at, null, true, null ) : null; }
		catch ( Exception e ) { Log.Warning( $"MGSV reinforcements: {kind} didn't spawn: {e.Message}" ); }
		if ( !go.IsValid() || go.GetComponent<MgsvVehicle>() is not { } vehicle || go.GetComponent<MgsvVehicleDrive>() is not { } drive )
		{
			if ( go.IsValid() ) go.Destroy();
			return false;
		}
		// (a tank and the gun-carrying APCs bring nobody, as in the game)
		bool lands = kind is not ("enemy_heli" or "west_tnk" or "east_tnk" or "west_wav_cannon" or "east_wav_rocket");
		vehicle.Carries = lands ? (int)Carried : 0;
		vehicle.CrewSide = side;
		go.Tags.Add( "removable" );
		go.NetworkSpawn();
		go.GetComponent<MgsvHeliFlight>()?.InFlight();
		rides.Add( new Ride { Object = go, Vehicle = vehicle, Drive = drive, Side = side, Lands = lands, Last = at.Position } );
		Log.Info( $"MGSV reinforcements: {vehicle.DisplayName}, {at.Position.Distance( fight.Where ) / Metre:0} m off" );
		return true;
	}

	void OnFoot( string side, Fight fight, Vector3 at )
	{
		for ( int i = 0; i < (int)Carried; i++ )
		{
			var place = Scene.NavMesh.GetRandomPoint( at, 4f * Metre ) ?? at;
			if ( MgsvVehicle.SpawnSoldier( fight.Army == "west" ? "pfs0" : "svs0", new global::Transform( place, Rotation.LookAt( ( fight.Where - place ).WithZ( 0f ).Normal ) ) ) is not { } soldier ) return;
			soldier.Faction = side;
			soldier.Hastens = fight.Where;
		}
		Log.Info( $"MGSV reinforcements: {(int)Carried} on foot, {at.Distance( fight.Where ) / Metre:0} m off" );
	}

	// On the way, and after ----------------------------------------------------------------------------------------------

	/// <summary>One that has come, each tick; false once it is no longer theirs to mind.</summary>
	bool Follow( Ride ride )
	{
		if ( !ride.Object.IsValid() || ride.Vehicle.Wrecked ) return false;
		var aboard = ride.Object.GetComponentsInChildren<BaseChair>( true ).Select( c => c.GetOccupant<MgsvSoldier>() ).Where( s => s.IsValid() ).ToList();
		var mates = Scene.GetAllComponents<MgsvSoldier>().Where( s => s.Faction == ride.Side && s.Health > 0 && s.Phase == SoldierPhase.Alert && s.LastKnown is not null ).ToList();
		// Where the fight is: whoever sees them first, else whoever heard last
		Vector3? goal = ( mates.Find( s => s.Awareness == SoldierAwareness.Spotted ) ?? mates.Find( s => !s.IsSeated ) ?? mates.FirstOrDefault() )?.LastKnown;
		if ( goal is { } where && ride.Told > 3f )
		{
			ride.Told = 0;
			foreach ( var soldier in aboard ) soldier.RaisePhase( SoldierPhase.Alert, where, radio: false );
		}
		if ( ride.Came < 4f ) return true; // (they are still getting in)
		if ( aboard.Count > 0 ) ride.Left = 0;
		// Left standing: taken away once it is long forgotten
		if ( aboard.Count == 0 )
		{
			if ( ride.Left < 180f || goal is not null ) return true;
			var chairs = ride.Object.GetComponentsInChildren<BaseChair>( true );
			if ( chairs.Any( c => c.IsOccupied ) ) return false; // somebody else has taken it
			if ( Scene.GetAllComponents<PlayerController>().Any( p => p.WorldPosition.Distance( ride.Object.WorldPosition ) < 60f * Metre ) || Seen( ride.Object.WorldPosition + Vector3.Up * Metre ) ) return true;
			ride.Object.Destroy();
			return false;
		}
		if ( !ride.Lands ) return true;
		if ( ride.Object.WorldPosition.Distance( ride.Last ) > 1.5f * Metre ) { ride.Last = ride.Object.WorldPosition; ride.Moved = 0; }
		if ( !ride.Landing )
		{
			bool there = goal is { } fight && ride.Object.WorldPosition.Distance( fight ) < 32f * Metre;
			bool sees = aboard.Any( s => s.Awareness == SoldierAwareness.Spotted && s.SpottedTarget.IsValid() && s.SpottedTarget.WorldPosition.Distance( s.WorldPosition ) < 55f * Metre );
			bool hurt = ride.Vehicle.MaxHealth > 0f && ride.Vehicle.Health < ride.Vehicle.MaxHealth * 0.5f;
			if ( !there && !sees && !hurt && ride.Moved < 12f && ride.Came < 100f && ride.Drive.Mobility > 0f ) return true;
			ride.Landing = ride.Drive.Halts = true;
			ride.Out = 0;
		}
		// Once it stands, out they get, one after another; whoever mans its gun stays, and so does his driver
		if ( ride.Object.GetComponent<Rigidbody>() is { } body && body.Velocity.Length > 1.5f * Metre && ride.Out < 6f ) return true;
		var crew = new[] { ride.Drive.Armed ? ride.Drive.Seat?.GetOccupant<MgsvSoldier>() : null, ride.Drive.Armed ? ride.Drive.GunnerSeat?.GetOccupant<MgsvSoldier>() : null };
		if ( aboard.Find( s => !crew.Contains( s ) ) is { } next )
		{
			next.ExitSeat( null );
			if ( goal is { } to ) next.Hastens = to;
			return true;
		}
		ride.Lands = ride.Drive.Halts = false;
		return true;
	}
}
