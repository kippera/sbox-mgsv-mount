using FoxEngine.Resource;
using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine;

/// <summary>
/// What has happened to an MGSV level since it started: which of its fixtures are broken, which switches are thrown and
/// which doors are open.
/// The level itself doesn't go over the network, as every player builds it from their own game, so the host spawns this
/// one small object beside it and everyone, however late they join, brings their copy of the level up to date from it.
/// </summary>
[Title( "MGSV Map State" ), Category( "Metal Gear Solid V" ), Icon( "electrical_services" )]
public sealed class MgsvMapState : Component
{
	/// <summary>The level it is about ("camp_omega").</summary>
	[Property, Sync( SyncFlags.FromHost )] public string Map { get; set; }

	/// <summary>The fixtures broken, in the order they went (<see cref="MgsvMapFixture.Index"/>).</summary>
	[Sync( SyncFlags.FromHost )] public NetList<int> Broken { get; set; } = new();

	/// <summary>The switches turned from how they were at the start.</summary>
	[Sync( SyncFlags.FromHost )] public NetList<int> Thrown { get; set; } = new();

	/// <summary>The doors that are open: their number (<see cref="MgsvMapDoor.Index"/>) plus one, negative when they turned the other way.</summary>
	[Sync( SyncFlags.FromHost )] public NetList<int> Open { get; set; } = new();

	/// <summary>The doors whose locks were picked.</summary>
	[Sync( SyncFlags.FromHost )] public NetList<int> Unlocked { get; set; } = new();

	/// <summary>The level's soldiers are out (<see cref="MgsvMapSoldiers"/>), so a new host doesn't send them again.</summary>
	[Sync( SyncFlags.FromHost )] public bool SoldiersOut { get; set; }

	/// <summary>The same of its vehicles and guns (<see cref="MgsvMapVehicles"/>).</summary>
	[Sync( SyncFlags.FromHost )] public bool VehiclesOut { get; set; }

	/// <summary>The same of its cones and signs (<see cref="MgsvMapProps"/>).</summary>
	[Sync( SyncFlags.FromHost )] public bool PropsOut { get; set; }

	/// <summary>The fixtures that aren't there because a real one stands in their place: the anti-aircraft guns.</summary>
	[Sync( SyncFlags.FromHost )] public NetList<int> Replaced { get; set; } = new();

	/// <summary>The searchlights at work, by <see cref="MgsvMapFixture.Index"/>: the point each is turned to and how fast it turns, degrees a second.</summary>
	[Sync( SyncFlags.FromHost )] public NetDictionary<int, Vector4> Beams { get; set; } = new();

	readonly HashSet<int> hidden = new();

	readonly Dictionary<int, MgsvMapDoor> doors = new();

	/// <summary>Host: doors a soldier opened, and since when nobody has been in them.</summary>
	readonly Dictionary<int, TimeSince> passing = new();
	TimeUntil nextDoorCheck;

	/// <summary>The sound events to get ready, until they are being decoded.</summary>
	List<string> sounds;

	/// <summary>A soldier's door falls shut this long after he is through, seconds.</summary>
	const float ShutAfter = 1.2f;

	readonly Dictionary<int, MgsvMapFixture> fixtures = new();
	readonly HashSet<int> shown = new();
	int done;

	public static MgsvMapState Of( Scene scene ) => scene.GetAllComponents<MgsvMapState>().FirstOrDefault();

	/// <summary>Host: makes the one for a level.</summary>
	internal static MgsvMapState Create( string map )
	{
		var go = new GameObject( false, "MGSV Map State" );
		go.Flags |= GameObjectFlags.NotSaved;
		var state = go.AddComponent<MgsvMapState>();
		state.Map = map;
		go.Enabled = true;
		// Nobody's own: it stays when the host leaves
		go.Network.SetOrphanedMode( NetworkOrphaned.ClearOwner );
		go.NetworkSpawn( null );
		return state;
	}

	/// <summary>Host: something is broken for good.</summary>
	public void Break( int index )
	{
		if ( Networking.IsHost && !Broken.Contains( index ) ) Broken.Add( index );
	}

	/// <summary>Anyone: throws a switch.</summary>
	[Rpc.Host]
	public void Press( int index )
	{
		if ( !fixtures.TryGetValue( index, out var fixture ) || !fixture.IsValid() || fixture.Broken ) return;
		if ( fixture.Opens.IsValid() ) SetDoor( fixture.Opens, fixture.Opens.Side == 0 ? 1 : 0 );
		if ( fixture.Switches.Count == 0 ) return;
		if ( Thrown.Contains( index ) ) Thrown.Remove( index );
		else Thrown.Add( index );
	}

	/// <summary>Anyone, standing at <paramref name="from"/>: opens a door that isn't locked, or shuts it.</summary>
	[Rpc.Host]
	public void UseDoor( int index, Vector3 from )
	{
		if ( !doors.TryGetValue( index, out var door ) || !door.IsValid() || door.Remote || door.Locked && !Unlocked.Contains( index ) ) return;
		passing.Remove( index );
		SetDoor( door, door.Side == 0 ? door.SideFor( from ) : 0 );
	}

	/// <summary>Anyone: has picked a door's lock, and opens it.</summary>
	[Rpc.Host]
	public void PickLock( int index, Vector3 from )
	{
		if ( !doors.TryGetValue( index, out var door ) || !door.IsValid() || !door.Pickable ) return;
		if ( !Unlocked.Contains( index ) ) Unlocked.Add( index );
		passing.Remove( index );
		if ( door.Side == 0 ) SetDoor( door, door.SideFor( from ) );
	}

	/// <summary>Host.</summary>
	void SetDoor( MgsvMapDoor door, int side )
	{
		int number = door.Index + 1;
		Open.Remove( number );
		Open.Remove( -number );
		if ( side != 0 ) Open.Add( number * side );
	}

	/// <summary>Host: soldiers open the doors in their way and shut them once through.</summary>
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || doors.Count == 0 || !nextDoorCheck ) return;
		nextDoorCheck = 0.1f;
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			var velocity = npc.Animation.IsValid() ? npc.Animation.MoveVelocity.WithZ( 0 ) : Vector3.Zero;
			if ( velocity.Length < 10f ) continue;
			foreach ( var door in doors.Values )
			{
				if ( !door.IsValid() || door.Side != 0 || !door.IsInWay( npc.WorldPosition, velocity ) ) continue;
				SetDoor( door, door.SideFor( npc.WorldPosition ) );
				passing[door.Index] = 0;
			}
		}
		if ( passing.Count == 0 ) return;
		foreach ( int index in passing.Keys.ToArray() )
		{
			var door = doors[index];
			if ( !door.IsValid() ) passing.Remove( index );
			else if ( Scene.GetAllComponents<BaseNpc>().Any( n => door.IsNear( n.WorldPosition, 60f ) ) || Scene.GetAllComponents<PlayerController>().Any( p => door.IsNear( p.WorldPosition, 60f ) ) ) passing[index] = 0;
			else if ( passing[index] > ShutAfter )
			{
				passing.Remove( index );
				SetDoor( door, 0 );
			}
		}
	}

	int version = -1;

	/// <summary>In an open world: takes in the blocks that came, as they must look by now, and forgets those that went.</summary>
	void Follow( MgsvMapStream stream )
	{
		if ( stream.Version == version ) return;
		version = stream.Version;
		var (oldFixtures, oldDoors) = (fixtures.Values.ToHashSet(), doors.Values.ToHashSet());
		fixtures.Clear();
		doors.Clear();
		foreach ( var fixture in stream.Fixtures ) if ( fixture.IsValid() ) fixtures[fixture.Index] = fixture;
		foreach ( var door in stream.Doors ) if ( door.IsValid() ) doors[door.Index] = door;
		foreach ( var (index, door) in doors ) if ( !oldDoors.Contains( door ) ) door.Move( SideOf( index ), true );
		var arrived = fixtures.Values.Where( f => !oldFixtures.Contains( f ) ).ToList();
		foreach ( var fixture in arrived )
		{
			if ( shown.Contains( fixture.Index ) ) fixture.SetPower( false, true );
			if ( hidden.Contains( fixture.Index ) ) fixture.GameObject.Enabled = false;
		}
		// Only those whose turn has been: the rest are to be seen breaking
		for ( int i = 0; i < done; i++ ) if ( fixtures.TryGetValue( Broken[i], out var fixture ) && !oldFixtures.Contains( fixture ) ) fixture.Break( true );
		foreach ( int index in passing.Keys.Where( i => !doors.ContainsKey( i ) ).ToArray() ) passing.Remove( index );
		GetReady( arrived, doors.Values.Where( d => !oldDoors.Contains( d ) ) );
	}

	int SideOf( int index ) => Open.Contains( index + 1 ) ? 1 : Open.Contains( -index - 1 ) ? -1 : 0;

	void GetReady( IEnumerable<MgsvMapFixture> newFixtures, IEnumerable<MgsvMapDoor> newDoors )
	{
		sounds = ( sounds ?? new() ).Concat( newDoors.Select( d => d.Sound ).Distinct().SelectMany( MapSounds.Of ) )
			.Concat( new[] { MapSounds.Picking, MapSounds.Unlock, MapSounds.Switch, MapSounds.PowerOn, MapSounds.PowerOff, MapSounds.SearchlightOn, MapSounds.SearchlightHum, MapSounds.SearchlightOff } ).Distinct().ToList();
		var effects = newFixtures.SelectMany( f => new[] { f.Effect, f.Smoke, f.Parts.Count > 0 ? MgsvMapSearchlight.Beam : null } ).Where( e => e is not null ).Distinct().ToList();
		if ( effects.Count > 0 ) Effects.MgsvEffects.Preload( effects );
	}

	protected override void OnUpdate()
	{
		bool first = false;
		if ( MgsvMapStream.Of( Scene ) is { } stream ) Follow( stream );
		else if ( fixtures.Count == 0 )
		{
			// The level may come after this does
			foreach ( var fixture in Scene.GetAllComponents<MgsvMapFixture>() ) fixtures[fixture.Index] = fixture;
			if ( fixtures.Count == 0 ) return;
			foreach ( var door in Scene.GetAllComponents<MgsvMapDoor>() ) doors[door.Index] = door;
			first = true;
			GetReady( fixtures.Values, doors.Values );
		}

		if ( sounds is not null && MgsvMapSounds.Prepare( MgsvMapSounds.GameOf( Scene ), sounds ) ) sounds = null;

		foreach ( var (index, door) in doors )
			if ( door.IsValid() ) door.Move( SideOf( index ), first );

		foreach ( int index in Thrown ) if ( shown.Add( index ) ) SetPower( index, false, first );
		if ( shown.Count > Thrown.Count )
			foreach ( int index in shown.Where( i => !Thrown.Contains( i ) ).ToArray() )
			{
				shown.Remove( index );
				SetPower( index, true, first );
			}

		if ( hidden.Count != Replaced.Count )
			foreach ( var (index, fixture) in fixtures )
			{
				bool hide = Replaced.Contains( index );
				if ( hide == hidden.Contains( index ) || !fixture.IsValid() ) continue;
				if ( hide ) hidden.Add( index );
				else hidden.Remove( index );
				fixture.GameObject.Enabled = !hide;
			}

		// One thing's blast may break the next, which then waits for the next frame
		for ( int count = Broken.Count; done < count; done++ )
			if ( fixtures.TryGetValue( Broken[done], out var fixture ) && fixture.IsValid() ) fixture.Break( first );
	}

	void SetPower( int index, bool on, bool quiet )
	{
		if ( fixtures.TryGetValue( index, out var fixture ) && fixture.IsValid() ) fixture.SetPower( on, quiet );
	}
}
