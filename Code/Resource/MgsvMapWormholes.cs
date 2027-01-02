using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Npc;

namespace FoxEngine;

/// <summary>
/// The wormholes of a land of Metal Gear Survive's (<see cref="OpenWorld.Wormholes"/>): when a player comes near one's place it
/// may open in the air and drop scrap, or, when asked for, wanderers. The host decides; what falls out are ordinary props of
/// the mount, gone again once everyone is far off. A place opens again some minutes later, for whoever comes back to it.
/// On any other map there is none until the command calls for one (<see cref="OpenOne"/>), which makes this.
/// </summary>
[Title( "MGSV Map Wormholes" ), Category( "Metal Gear Survive" ), Icon( "cyclone" )]
public sealed class MgsvMapWormholes : Component
{
	[ConVar( "mgsv_map_wormholes", ConVarFlags.Saved, Help = "Wormholes on Metal Gear Survive's maps: 1 those that drop scrap, 2 also those that wanderers come out of (in the game only while you bring someone home), 0 none (removes what they dropped)" )]
	public static int Wanted { get; set; } = 1;

	/// <summary>The mount the level is from, whose scrap it is.</summary>
	[Property] public string Mount { get; set; }

	const float Metre = FmdlCoordinates.Scale;

	/// <summary>What marks a piece of scrap.</summary>
	const string Mark = "mgsv_wormhole_scrap";

	/// <summary>Our own, as no file says: seconds until a place may open again, before the first piece falls and between two.</summary>
	const float Again = 600, First = 1, Between = 0.6f;

	/// <summary>Metres from the players at which what came out goes again, and the most pieces about at once.</summary>
	const float Gone = 180;
	const int Most = 60;

	/// <summary>One that is open.</summary>
	sealed class Hole
	{
		public Vector3 Position;

		/// <summary>How high over the ground.</summary>
		public float Height;
		public float Spread;
		public readonly Queue<(string Model, string Body)> Coming = new();
		public TimeUntil Next;
	}

	MgsvMapStream stream;
	List<MapWormhole> all;

	/// <summary>When each may open again, and which wait for everyone to leave first.</summary>
	readonly Dictionary<int, TimeUntil> spent = new();
	readonly List<Hole> open = new();
	readonly List<GameObject> scrap = new(), wanderers = new();
	readonly Dictionary<string, List<string>> bodies = new();
	bool started;

	/// <summary>Made by the command, on a map that has no wormholes of its own.</summary>
	bool called;
	TimeUntil next, nextLook;

	protected override void OnStart()
	{
		started = true;
		SurviveEffects.Preload( SurviveEffects.WormholeSet );
	}

	protected override void OnDestroy()
	{
		// Not when the scene was only being made
		if ( started && Networking.IsHost ) Remove();
	}

	void Remove()
	{
		foreach ( var one in scrap.Concat( wanderers ) ) if ( one.IsValid() ) one.Destroy();
		scrap.Clear();
		wanderers.Clear();
		open.Clear();
		spent.Clear();
	}

	static Vector3 At( MapWormhole hole ) => new( hole.Position.X, hole.Position.Y, hole.Position.Z );

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !next ) return;
		next = 0.1f;
		stream ??= MgsvMapStream.Of( Scene );
		if ( !called && stream is not { IsReady: true, World: not null } ) return;
		if ( called ) all ??= new();
		if ( all is null )
		{
			all = stream.World.Wormholes;
			// What the host before this one let fall
			scrap.AddRange( Scene.GetAllComponents<Prop>().Where( p => p.Tags.Has( Mark ) ).Select( p => p.GameObject ) );
		}
		if ( !called && Wanted <= 0 && scrap.Count + wanderers.Count + open.Count + spent.Count > 0 ) Remove();
		foreach ( var hole in open.ToArray() ) if ( hole.Next ) Drop( hole );
		if ( !nextLook ) return;
		nextLook = 0.5f;
		var players = Scene.GetAllComponents<PlayerController>().Select( p => p.WorldPosition ).ToList();
		if ( players.Count == 0 ) return;
		PutAway( players );
		if ( !called && Wanted > 0 ) Look( players );
	}

	/// <summary>Opens those a player has come near to, by their chance; one that stayed shut counts as open as well.</summary>
	void Look( List<Vector3> players )
	{
		for ( int i = 0; i < all.Count; i++ )
		{
			var hole = all[i];
			bool ambush = hole.Companies.Count > 0;
			if ( ambush && Wanted < 2 ) continue;
			float away = MgsvMapGarrison.Away( At( hole ), players );
			if ( spent.TryGetValue( i, out var until ) )
			{
				if ( until && away > hole.Radius * 2 ) spent.Remove( i );
				continue;
			}
			if ( away > hole.Radius || !stream.IsThere( At( hole ), 10 ) ) continue;
			// Wanderers need paths to come along
			if ( ambush && Under( At( hole ) ) is null ) continue;
			spent[i] = Again;
			if ( Game.Random.Float( 0f, 1f ) < hole.Chance ) Open( hole, At( hole ), At( hole ).z - Ground( At( hole ) ) );
		}
	}

	/// <summary>The height of the ground of the land at a place.</summary>
	float Ground( Vector3 at ) => ( stream?.World?.Ground.HeightAt( at.y / Metre, at.x / Metre ) ?? 0 ) * Metre;

	void Open( MapWormhole hole, Vector3 at, float height )
	{
		var one = new Hole { Position = at, Height = height, Spread = hole.Spread, Next = First };
		if ( hole.Companies.Count > 0 )
			foreach ( var (body, count) in Game.Random.FromList( hole.Companies ) )
				for ( int i = 0; i < count; i++ ) one.Coming.Enqueue( (null, body) );
		else
			for ( int i = 0; i < hole.Count && hole.Scrap.Count > 0; i++ ) one.Coming.Enqueue( (Game.Random.FromList( hole.Scrap ), null) );
		if ( one.Coming.Count == 0 ) return;
		open.Add( one );
		// Open until the last is out
		SurviveEffects.Broadcast( SurviveEffects.Wormhole, at, Rotation.Identity, First + one.Coming.Count * Between );
	}

	void Drop( Hole hole )
	{
		hole.Next = Between;
		if ( hole.Coming.Count == 0 )
		{
			open.Remove( hole );
			return;
		}
		var (model, body) = hole.Coming.Dequeue();
		if ( body is null ) DropScrap( hole, model );
		else SendWanderer( hole, body );
	}

	void DropScrap( Hole hole, string path )
	{
		path = $"mount://{Mount}/{PropCatalog.ResourcePath( path )}.vmdl";
		if ( Model.Load( path ) is not { IsValid: true, IsError: false } model )
		{
			Log.Warning( $"MGSV map: {path} didn't load" );
			return;
		}
		var go = new GameObject( false, System.IO.Path.GetFileNameWithoutExtension( path ) );
		go.Flags |= GameObjectFlags.NotSaved;
		go.Tags.Add( Mark );
		go.WorldTransform = new global::Transform( hole.Position, Rotation.Random );
		go.AddComponent<Prop>().Model = model;
		go.Enabled = true;
		if ( go.GetComponent<Rigidbody>() is { } thing )
		{
			// So fast to the side that it lands within the spread
			float falls = MathF.Sqrt( 2 * MathF.Max( hole.Height, Metre ) / MathF.Max( Scene.PhysicsWorld.Gravity.Length, 1 ) );
			thing.Velocity = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * Game.Random.Float( 0f, hole.Spread ) * Metre / falls;
			thing.AngularVelocity = Vector3.Random * 3;
		}
		// Nobody's own: it stays when the host leaves
		go.Network.SetOrphanedMode( NetworkOrphaned.ClearOwner );
		go.NetworkSpawn( null );
		scrap.Add( go );
	}

	/// <summary>Where one lands that comes out of a hole: on what is under it, where there are paths.</summary>
	Vector3? Under( Vector3 at )
	{
		if ( Scene.NavMesh is not { IsEnabled: true, IsGenerating: false } mesh ) return null;
		if ( called ) return Floor( Scene, at ) is { } floor ? mesh.GetClosestPoint( floor, 100f ) : null;
		var hit = Scene.Trace.Ray( at, at - Vector3.Up * 40 * Metre ).WithTag( "world" ).WithoutTags( "noclip" ).Run();
		return hit.Hit && !hit.StartedSolid ? mesh.GetClosestPoint( hit.HitPosition, 100f ) : null;
	}

	/// <summary>What the traces of a called one pass through: other maps needn't mark their ground as the lands here do.</summary>
	static SceneTraceResult Trace( Scene scene, Vector3 from, Vector3 to ) =>
		scene.Trace.Ray( from, to ).WithoutTags( "trigger", "player", "npc", "ragdoll", "debris", "playerclip", "noclip" ).Run();

	/// <summary>What is under a place, on any map.</summary>
	static Vector3? Floor( Scene scene, Vector3 at ) => Trace( scene, at, at - Vector3.Up * 40 * Metre ) is { Hit: true, StartedSolid: false } hit ? hit.HitPosition : null;

	/// <summary>Each falls out of the hole to a place under it with paths to walk (<see cref="SurviveWanderer.DropFrom"/>); a kind that doesn't fall is there at once.</summary>
	void SendWanderer( Hole hole, string body )
	{
		var aside = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) );
		var at = hole.Position + aside.Forward * Game.Random.Float( 1f, 4f ) * Metre;
		// On a map without paths (yet) it lands all the same, as one from the spawn menu stands there
		if ( ( Under( at ) ?? Under( hole.Position ) ?? ( called ? Floor( Scene, at ) ?? Floor( Scene, hole.Position ) : null ) ) is not { } place ) return;
		if ( !bodies.TryGetValue( body, out var choices ) ) bodies[body] = choices = MgsvMapCreatures.Wearing( Mount, body );
		if ( choices.Count == 0 || PrefabFile.Load( Game.Random.FromList( choices ) ) is not { } prefab ) return;
		GameObject go = null;
		try { go = GameObject.Clone( prefab, new global::Transform( place, aside ), null, false, null ); }
		catch ( Exception e ) { Log.Warning( $"MGSV map: {body} didn't spawn: {e.Message}" ); }
		if ( go is null ) return;
		// From inside the glow, its body hiding in it
		go.GetComponent<SurviveWanderer>( true )?.DropFrom( place.WithZ( hole.Position.z - Metre ), place );
		go.Enabled = true;
		go.Flags |= GameObjectFlags.NotSaved;
		go.NetworkSpawn();
		wanderers.Add( go );
	}

	void PutAway( List<Vector3> players )
	{
		foreach ( var one in wanderers ) if ( one.IsValid() && ( !called && Wanted < 2 || MgsvMapGarrison.Away( one.WorldPosition, players ) > Gone ) ) one.Destroy();
		wanderers.RemoveAll( o => !o.IsValid() );
		for ( int i = 0; i < scrap.Count; i++ )
			if ( scrap[i].IsValid() && ( i < scrap.Count - Most || MgsvMapGarrison.Away( scrap[i].WorldPosition, players ) > Gone ) ) scrap[i].Destroy();
		scrap.RemoveAll( o => !o.IsValid() );
	}

	[ConCmd( "mgsv_map_wormhole", Help = "Opens a wormhole of Metal Gear Survive's 10 m before you, on any map, that drops scrap (host only; Survive must be mounted); 'mgsv_map_wormhole 2': with wanderers. On Survive's Dite maps it is as the nearest place's, and says how far that is" )]
	public static void OpenOne( int kind = 1 )
	{
		if ( !Networking.IsHost || Game.ActiveScene is not { } scene )
		{
			Log.Info( "Only the host can open a wormhole" );
			return;
		}
		if ( scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy ) is not { } player ) return;
		var map = scene.GetAllComponents<MgsvMapWormholes>().FirstOrDefault();
		if ( map is null )
		{
			if ( SurviveEffects.Mount is not { IsMounted: true } survive )
			{
				Log.Info( "No wormhole: Metal Gear Survive isn't mounted" );
				return;
			}
			var go = new GameObject( true, "MGSV Wormholes" ) { NetworkMode = NetworkMode.Never };
			go.Flags |= GameObjectFlags.NotSaved;
			map = go.AddComponent<MgsvMapWormholes>();
			map.Mount = survive.Ident;
			map.called = true;
		}
		if ( map.called )
		{
			map.OpenBefore( player, kind >= 2 );
			return;
		}
		if ( map is not { all: not null, stream.World: not null } )
		{
			Log.Info( "No wormhole yet: the map is still being built" );
			return;
		}
		if ( Wanted < kind ) Wanted = Math.Clamp( kind, 1, 2 );
		var here = new List<Vector3> { player.WorldPosition };
		var near = map.all.Where( h => h.Companies.Count > 0 == kind >= 2 ).MinBy( h => MgsvMapGarrison.Away( At( h ), here ) );
		var hole = near ?? MapWormholes.Anywhere( kind >= 2 );
		// As high over the ground as the nearest one is
		float up = Math.Clamp( near is null ? 8 : ( At( near ).z - map.Ground( At( near ) ) ) / Metre, 4, 25 ) * Metre;
		var at = player.WorldPosition + Rotation.FromYaw( player.EyeAngles.yaw ).Forward * 10 * Metre;
		map.Open( hole, at.WithZ( map.Ground( at ) + up ), up );
		if ( near is null )
		{
			Log.Info( "This map has none of that kind of its own" );
			return;
		}
		var way = At( near ) - player.WorldPosition;
		Log.Info( $"The nearest place of that kind is {MgsvMapGarrison.Away( At( near ), here ):0} m away, {( MathF.Atan2( way.y, way.x ) * 180 / MathF.PI - player.EyeAngles.yaw ).NormalizeDegrees():0} degrees to the left of where you look" );
	}

	/// <summary>Opens one 10 m before a player and 8 m up, nearer and lower where walls and a ceiling are in the way.</summary>
	void OpenBefore( PlayerController player, bool wanderers )
	{
		// So that they have paths to walk once they are down
		if ( wanderers ) FoxPerception.EnsureNavMesh( Scene );
		var eye = player.WorldPosition + Vector3.Up * 1.6f * Metre;
		var ahead = Rotation.FromYaw( player.EyeAngles.yaw ).Forward;
		float far = 10 * Metre;
		if ( Trace( Scene, eye, eye + ahead * far ) is { Hit: true } wall ) far = MathF.Max( wall.Distance - Metre, 0 );
		var over = eye + ahead * far;
		float ground = ( Floor( Scene, over ) ?? player.WorldPosition ).z, top = ground + 8 * Metre;
		if ( Trace( Scene, over, over.WithZ( MathF.Max( top, over.z ) + Metre ) ) is { Hit: true } ceiling ) top = MathF.Min( top, ceiling.HitPosition.z - 0.3f * Metre );
		top = MathF.Max( top, ground + 2 * Metre );
		Open( MapWormholes.Anywhere( wanderers ), over.WithZ( top ), top - ground );
	}
}
