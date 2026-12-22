namespace FoxEngine;

/// <summary>
/// What has happened to an MGSV level since it started: which of its fixtures are broken and which switches are thrown.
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
		if ( !fixtures.TryGetValue( index, out var fixture ) || !fixture.IsValid() || fixture.Switches.Count == 0 || fixture.Broken ) return;
		if ( Thrown.Contains( index ) ) Thrown.Remove( index );
		else Thrown.Add( index );
	}

	protected override void OnUpdate()
	{
		bool first = false;
		if ( fixtures.Count == 0 )
		{
			// The level may come after this does
			foreach ( var fixture in Scene.GetAllComponents<MgsvMapFixture>() ) fixtures[fixture.Index] = fixture;
			if ( fixtures.Count == 0 ) return;
			first = true;
			Effects.MgsvEffects.Preload( fixtures.Values.SelectMany( f => new[] { f.Effect, f.Smoke } ).Where( e => e is not null ).Distinct().ToList() );
		}

		foreach ( int index in Thrown ) if ( shown.Add( index ) ) SetPower( index, false );
		if ( shown.Count > Thrown.Count )
			foreach ( int index in shown.Where( i => !Thrown.Contains( i ) ).ToArray() )
			{
				shown.Remove( index );
				SetPower( index, true );
			}

		// One thing's blast may break the next, which then waits for the next frame
		for ( int count = Broken.Count; done < count; done++ )
			if ( fixtures.TryGetValue( Broken[done], out var fixture ) && fixture.IsValid() ) fixture.Break( first );
	}

	void SetPower( int index, bool on )
	{
		if ( fixtures.TryGetValue( index, out var fixture ) && fixture.IsValid() ) fixture.SetPower( on );
	}
}
