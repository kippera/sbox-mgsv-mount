using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine;

/// <summary>
/// A door of an MGSV level. Use opens it away from whoever does, or shuts it; a locked one has its lock picked first, by
/// holding use. Soldiers open what is in their way, locked or not, and shut it behind them. The big gate slides, and only its
/// switch works it. The host says which are open (<see cref="MgsvMapState"/>); every machine moves its own copy.
/// </summary>
[Title( "MGSV Map Door" ), Category( "Metal Gear Solid V" ), Icon( "door_front" )]
public sealed class MgsvMapDoor : Component, Component.IPressable
{
	/// <summary>Its place in the level's list of fixtures, the same on every machine.</summary>
	[Property] public int Index { get; set; }

	/// <summary>Slides along its own length rather than swinging.</summary>
	[Property] public bool Slides { get; set; }

	/// <summary>Seconds it takes to open.</summary>
	[Property] public float Seconds { get; set; } = 0.5f;

	/// <summary>Locked when the level starts, and whether the lock can be picked.</summary>
	[Property] public bool Locked { get; set; }
	[Property] public bool Pickable { get; set; }

	/// <summary>Worked by a switch, not by hand.</summary>
	[Property] public bool Remote { get; set; }

	/// <summary>The leaf, in its own space: the hinge at the origin, the leaf along +Y (a sliding one, and some that swing, along -Y).</summary>
	[Property] public BBox Leaf { get; set; }
	[Property] public BoxCollider Solid { get; set; }

	/// <summary>What its sound events start with (<see cref="MapSounds.Door"/>).</summary>
	[Property] public string Sound { get; set; }

	/// <summary>The rumble of a gate on its way.</summary>
	MgsvMapSounds.Held rumble;

	/// <summary>How long a lock takes to pick, seconds.</summary>
	const float PickSeconds = 3f;

	/// <summary>0 shut, 1 or -1 open: turned by +90 or -90 degrees.</summary>
	public int Side { get; private set; }

	bool started;
	global::Transform rest;
	int swing = 1;
	float open;
	TimeSince picking;
	TimeUntil nextPick;

	/// <summary>Where it is when shut, in the world.</summary>
	global::Transform Shut
	{
		get
		{
			Begin();
			return GameObject.Parent.WorldTransform.ToWorld( rest );
		}
	}

	void Begin()
	{
		if ( started ) return;
		started = true;
		rest = LocalTransform;
	}

	protected override void OnStart() => Begin();

	/// <summary>Every machine: opens or shuts it. <paramref name="quiet"/> for how things were before this player came: at once, no sound.</summary>
	internal void Move( int side, bool quiet )
	{
		Begin();
		if ( side == Side ) return;
		Side = side;
		if ( side != 0 ) swing = side;
		if ( quiet )
		{
			open = side != 0 ? 1 : 0;
			Place();
		}
		else Say( done: false );
	}

	protected override void OnFixedUpdate()
	{
		float goal = Side != 0 ? 1f : 0f;
		if ( open == goal ) return;
		open = open.Approach( goal, Time.Delta / MathF.Max( Seconds, 0.05f ) );
		Place();
		if ( open == goal ) Say( done: true );
		// Paths go round the gate while it is shut, and through once it is open
		if ( open == goal && Remote && Networking.IsHost && Scene.NavMesh.IsEnabled ) Scene.NavMesh.RequestTilesGeneration( Leaf.Transform( Shut ).AddBBox( Leaf.Transform( WorldTransform ) ).Grow( 40f ) );
	}

	void Place()
	{
		float eased = open * open * ( 3f - 2f * open );
		if ( Slides ) LocalPosition = rest.Position + rest.Rotation * new Vector3( 0f, MathF.Sign( Leaf.Center.y ) * Leaf.Size.y * eased, 0f );
		else LocalRotation = rest.Rotation * Rotation.FromYaw( 90f * swing * eased );
	}

	Vector3 Middle => WorldTransform.PointToWorld( Leaf.Center );

	/// <summary>
	/// The game's sound for a door that sets off or arrives. From the doorway, not the leaf: the open gate's is behind walls
	/// on every side, which s&amp;box muffles to nothing. The gate is also heard from its gatehouse, by the switch.
	/// </summary>
	void Say( bool done )
	{
		rumble?.Stop();
		rumble = MgsvMapSounds.Play( MgsvMapSounds.GameOf( Scene ), MapSounds.Moving( Sound, Side != 0, done ), Shut.PointToWorld( Leaf.Center ), Slides ? 90f : 30f, muffled: !Slides );
	}

	protected override void OnDestroy() => rumble?.Stop();

	/// <summary>Host: the way to open for someone at <paramref name="from"/>: away from them, unless something is in the way there only.</summary>
	internal int SideFor( Vector3 from )
	{
		if ( Slides ) return 1;
		var shut = Shut;
		// Turned by +90 degrees a leaf along +Y is on the -X side
		int away = shut.PointToLocal( from ).x > 0f == Leaf.Center.y > 0f ? 1 : -1;
		return !HasRoom( shut, away ) && HasRoom( shut, -away ) ? -away : away;
	}

	bool HasRoom( global::Transform shut, int side )
	{
		float end = Leaf.Center.y > 0f ? Leaf.Maxs.y : -Leaf.Mins.y;
		var along = Leaf.Center.y > 0f ? Vector3.Left : Vector3.Right;
		foreach ( float degrees in new[] { 45f, 90f } )
			foreach ( float up in new[] { 0.3f, 0.85f } )
			{
				var way = Rotation.FromYaw( degrees * side ) * along;
				var height = Vector3.Up * ( Leaf.Mins.z + Leaf.Size.z * up );
				var hit = Scene.Trace.Ray( shut.PointToWorld( height + way * end * 0.3f ), shut.PointToWorld( height + way * end * 0.95f ) )
					.IgnoreGameObjectHierarchy( GameObject ).WithTag( "world" ).WithoutTags( "noclip" ).Run();
				if ( hit.Hit ) return false;
			}
		return true;
	}

	/// <summary>Someone at <paramref name="at"/> is in the doorway, or within <paramref name="reach"/> inches of it.</summary>
	internal bool IsNear( Vector3 at, float reach )
	{
		var local = Shut.PointToLocal( at );
		return MathF.Abs( local.x ) < reach && local.y > Leaf.Mins.y - 20f && local.y < Leaf.Maxs.y + 20f && local.z > Leaf.Mins.z - 40f && local.z < Leaf.Maxs.z - 20f;
	}

	/// <summary>Someone there is about to walk through it.</summary>
	internal bool IsInWay( Vector3 at, Vector3 velocity )
	{
		if ( Remote || !IsNear( at, 45f + velocity.Length * 0.5f ) ) return false;
		var shut = Shut;
		float away = shut.PointToLocal( at ).x, speed = ( shut.Rotation.Inverse * velocity ).x;
		return away * speed < 0f && MathF.Abs( speed ) > velocity.Length * 0.5f;
	}

	bool IsLocked => Locked && MgsvMapState.Of( Scene )?.Unlocked.Contains( Index ) != true;

	bool IPressable.CanPress( IPressable.Event e ) => !Remote && ( !IsLocked || Pickable );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Remote || MgsvMapState.Of( Scene ) is not { } state ) return false;
		picking = 0;
		nextPick = 0;
		if ( IsLocked ) return Pickable;
		state.UseDoor( Index, e.Source.WorldPosition );
		return true;
	}

	/// <summary>Held down: works on the lock.</summary>
	bool IPressable.Pressing( IPressable.Event e )
	{
		if ( !IsLocked || !Pickable ) return false;
		if ( picking < PickSeconds )
		{
			if ( nextPick )
			{
				nextPick = Game.Random.Float( 0.5f, 0.8f );
				MgsvMapSounds.Play( MgsvMapSounds.GameOf( Scene ), MapSounds.Picking, Middle, 12f );
			}
			return true;
		}
		MgsvMapSounds.Play( MgsvMapSounds.GameOf( Scene ), MapSounds.Unlock, Middle, 15f );
		MgsvMapState.Of( Scene )?.PickLock( Index, e.Source.WorldPosition );
		return false;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( Remote ) return null;
		if ( !IsLocked ) return new IPressable.Tooltip( Side != 0 ? "Close" : "Open", "door_front", "Door" );
		if ( !Pickable ) return new IPressable.Tooltip( "Locked", "lock", "Door" );
		bool busy = e.Source is PlayerController { Pressed: { } pressed } && pressed == this;
		return new IPressable.Tooltip( busy ? $"Picking the lock: {MathF.Min( picking / PickSeconds, 1f ) * 100f:0}%" : "Hold to pick the lock", "lock", "Locked door" );
	}
}
