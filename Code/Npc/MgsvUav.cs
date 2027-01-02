using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace FoxEngine.Npc;

/// <summary>What a UAV carries: the game's develop levels (TppEneFova.GetUavSetting) as weapons.</summary>
public enum UavVariant
{
	/// <summary>Whatever <see cref="UavSettings.Variant"/> says when it spawns.</summary>
	Auto,
	/// <summary>The machine gun: hitscan bursts.</summary>
	MachineGun,
	/// <summary>The grenade launcher with smoke shells: smoke hides you from the soldiers, and them from you.</summary>
	Smoke,
	/// <summary>The grenade launcher with sleep-gas shells: soldiers caught in it are knocked out; on a player it only shows.</summary>
	Sleep,
	/// <summary>No weapon: it only watches and calls the soldiers.</summary>
	Unarmed,
}

/// <summary>What a UAV is doing.</summary>
public enum UavState { Patrol, Suspicious, Tracking, Searching, Downed }

/// <summary>
/// The Phantom Pain's enemy UAV (stage 3e): a drone that hovers over the area it was put in, sweeping the ground with
/// its camera. Someone in the camera's cone for long enough (a notice meter, as the soldiers have, faster close up) is
/// spotted: it calls every MGSV soldier in radio range to alert at where they are, keeps them in its camera, follows at
/// a distance, and fires with what it carries (<see cref="UavVariant"/>). Losing them, it searches where they were,
/// then goes back to its patrol.
/// <list type="bullet">
/// <item>It flies on the engine's <see cref="Sandbox.Npcs.Layers.FlyingLayer"/>, which holds it
/// <see cref="UavSettings.Height"/> above the point it is sent to; there's no pathfinding, it flies straight and slides
/// along what it bumps.</item>
/// <item>The head turns (SKL_001_HEAD, yaw), and on it the camera and the gun pitch (SKL_004_CAMERA, SKL_002_GUNBASE),
/// set in code over the idle on every machine from the synced angles (<see cref="LookYaw"/> and the rest).</item>
/// <item>Its weapon follows <see cref="Variant"/> through the model's "weapon" body group, and picking a choice in the
/// inspector sets the variant back.</item>
/// <item>Battery drain (<see cref="BatteryDrain"/>) is shown only (the debug overlay's ring): s&amp;box players carry no
/// batteries to drain.</item>
/// <item>It is metal: hits on the camera count <see cref="UavSettings.WeakPoint"/> times. Shot down, it spins down and
/// explodes where it lands, leaving its wreck.</item>
/// </list>
/// The camera's reach and cone, the meter's rates, its speed and its rate of fire aren't in the game's data (its UAV is
/// C++), so they are our tuning (<see cref="UavSettings"/>). Host only, apart from the bones and the body group.
/// </summary>
[Title( "MGSV UAV" ), Category( "Metal Gear Solid V" ), Icon( "flight" )]
public sealed partial class MgsvUav : BaseNpc
{
	/// <summary>What it carries; the model's weapon follows it.</summary>
	[Property, Sync( SyncFlags.FromHost )] public UavVariant Variant { get; set; } = UavVariant.Auto;

	/// <summary>Battery-drain level, 0 to 3 (50, 75, 100 m): shown only, see the class notes.</summary>
	[Property, Sync( SyncFlags.FromHost ), Range( 0, 3 )] public int BatteryDrain { get; set; } = -1;

	[Sync( SyncFlags.FromHost )] public UavState State { get; set; }

	/// <summary>0 to 1: at 1 it has seen you.</summary>
	[Sync( SyncFlags.FromHost )] public float NoticeMeter { get; set; }

	/// <summary>Who it has spotted (while <see cref="State"/> is Tracking).</summary>
	public GameObject Target { get; private set; }

	const float Metre = SoldierSettings.Metre;

	/// <summary>The meter level at which it turns its camera on what it half-saw and drifts over.</summary>
	const float SuspectLevel = 0.3f;

	/// <summary>Within this it sees all round (it hears you under it, as it were).</summary>
	const float CloseRange = 5f * Metre;

	const float ScanInterval = 0.1f;

	Vector3 home;
	Vector3? patrolPoint, suspectPoint;
	TimeUntil nextScan, nextPatrolPick, nextMove, searchEnds;
	TimeSince sinceSeen = 100f, sinceAlert = 100f, sinceSpotted;
	Vector3 lastSeen;
	float circleAngle;

	protected override void SetupRelationships()
	{
		// The soldiers' side: hostile to the player and Diamond Dogs
		SetRelationship( Factions.Player, Disposition.Hostile );
		SetRelationship( Factions.Ally, Disposition.Hostile );
		SetRelationship( Factions.Enemy, Disposition.Friendly );
	}

	protected override void OnStart()
	{
		home = WorldPosition;
		if ( !IsProxy )
		{
			if ( Variant == UavVariant.Auto ) Variant = VariantFrom( UavSettings.Variant );
			if ( BatteryDrain < 0 ) BatteryDrain = Math.Clamp( UavSettings.BatteryDrain, 0, 3 );
			Health = MaxHealth = MathF.Max( 1f, UavSettings.Health );
			LookYaw = WorldRotation.Yaw();
		}
		rig = UavLoader.RigOf( Renderer?.Model );
		Effects.MgsvEffects.Preload( Effects.MgsvEffects.Uav );
		SoldierArms.Prepare( GunSound );
		if ( rig is not null ) EyeHeight = rig.Bones.GetValueOrDefault( UavModel.Camera ).z;
		if ( Movement is Sandbox.Npcs.Layers.FlyingLayer flying ) flying.HoverHeight = UavSettings.Height * Metre;
		base.OnStart();
	}

	static UavVariant VariantFrom( string text ) => ( text ?? "" ).Trim().ToLowerInvariant() switch
	{
		"smoke" => UavVariant.Smoke,
		"sleep" or "gas" or "sleep gas" => UavVariant.Sleep,
		"unarmed" or "none" => UavVariant.Unarmed,
		_ => UavVariant.MachineGun,
	};

	protected override BaseSchedule SelectSchedule() => null;

	protected override void Think()
	{
		if ( State == UavState.Downed ) return;
		if ( nextScan <= 0 )
		{
			float dt = ScanInterval - nextScan;
			nextScan = ScanInterval;
			Look( MathF.Min( dt, 0.5f ) );
		}
		switch ( State )
		{
			case UavState.Patrol: Patrol(); break;
			case UavState.Suspicious: Investigate(); break;
			case UavState.Tracking: Follow(); break;
			case UavState.Searching: Search(); break;
		}
		UpdateAim();
		UpdateWeapons();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateWeaponChoice();
		if ( SoldierSettings.Debug ) DrawDebug();
	}

	// Looking ------------------------------------------------------------------------------------------------------

	/// <summary>One look through the camera: fills or drains the notice meter, and acts on it.</summary>
	void Look( float dt )
	{
		var camera = LogicChain().Camera;
		var eye = camera.Position;
		var forward = camera.Rotation.Forward;
		float range = UavSettings.Sight * Metre * ( SoldierSettings.Night ? 0.7f : 1f );
		float halfCone = Math.Clamp( UavSettings.FieldOfView, 5f, 170f ) * 0.5f;

		GameObject best = null;
		float bestDistance = float.MaxValue, bestVisibility = 0f;
		if ( !NpcConVars.NoTarget )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				var target = player.GameObject;
				if ( !target.IsValid() || !IsLiveTarget( target ) || GetDisposition( target ) != Disposition.Hostile ) continue;
				var chest = CalculateAimPoint( target );
				var to = chest - eye;
				float distance = to.Length;
				if ( distance > range || distance >= bestDistance ) continue;
				if ( distance > CloseRange && Vector3.GetAngle( forward, to ) > halfCone ) continue;
				var head = CalculateEyePosition( target );
				if ( !FoxPerception.CanSee( this, eye, head, target ) && !FoxPerception.CanSee( this, eye, chest, target ) ) continue;
				best = target;
				bestDistance = distance;
				bestVisibility = FoxPerception.Visibility( player );
			}

		if ( best is null )
		{
			NoticeMeter = MathF.Max( 0f, NoticeMeter - ( State switch { UavState.Tracking => 0f, UavState.Suspicious => 0.06f, _ => 0.15f } ) * dt );
			if ( State == UavState.Tracking && sinceSeen > 3f ) StartSearch();
			else if ( State == UavState.Suspicious && NoticeMeter < 0.05f ) BackToPatrol();
			return;
		}

		if ( State == UavState.Tracking )
		{
			Seen( best );
			return;
		}
		// Fast close up, slow at the edge of its sight; quicker when it is already looking for someone
		float rate = MathX.Lerp( 3f, 0.45f, Math.Clamp( bestDistance / range, 0f, 1f ) ) * bestVisibility;
		if ( State is UavState.Searching or UavState.Suspicious ) rate *= 1.8f;
		NoticeMeter = MathF.Min( 1f, NoticeMeter + rate * dt );
		if ( NoticeMeter >= 1f ) Spot( best );
		else if ( NoticeMeter >= SuspectLevel && State != UavState.Searching )
		{
			State = UavState.Suspicious;
			suspectPoint = best.WorldPosition;
		}
	}

	/// <summary>It has seen <paramref name="target"/>: tracking, and the soldiers are called in.</summary>
	void Spot( GameObject target )
	{
		bool fresh = State != UavState.Tracking;
		State = UavState.Tracking;
		NoticeMeter = 1f;
		if ( fresh ) sinceSpotted = 0;
		Seen( target );
	}

	void Seen( GameObject target )
	{
		Target = target;
		sinceSeen = 0;
		lastSeen = target.WorldPosition;
		// Keeps the soldiers' picture current while it can see you
		if ( sinceAlert > 2.5f ) AlertSoldiers( lastSeen );
	}

	/// <summary>
	/// Every MGSV soldier of its side in radio range goes to alert, with the enemy at <paramref name="where"/>: the
	/// command post sends the nearest, over the radio, and he passes it on; the rest hear it from the UAV directly.
	/// </summary>
	void AlertSoldiers( Vector3 where )
	{
		sinceAlert = 0;
		float range = SoldierSettings.RadioRange * Metre;
		MgsvSoldier nearest = null;
		float nearestDistance = float.MaxValue;
		var inRange = new List<MgsvSoldier>();
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( !soldier.IsValid() || soldier.Health <= 0 || soldier.KnockedOut || soldier.Faction != Faction ) continue;
			float distance = soldier.WorldPosition.Distance( WorldPosition );
			if ( distance > range ) continue;
			inRange.Add( soldier );
			if ( distance < nearestDistance ) { nearest = soldier; nearestDistance = distance; }
		}
		nearest?.RaisePhase( SoldierPhase.Alert, where, radio: true, FoxEngine.Formats.RadioLines.Uav );
		foreach ( var soldier in inRange )
			if ( soldier != nearest ) soldier.RaisePhase( SoldierPhase.Alert, where, radio: false );
	}

	void StartSearch()
	{
		State = UavState.Searching;
		Target = null;
		NoticeMeter = 0.5f;
		searchEnds = 15f;
		nextMove = 0;
	}

	void BackToPatrol()
	{
		State = UavState.Patrol;
		Target = null;
		suspectPoint = null;
		patrolPoint = null;
		nextPatrolPick = 0;
	}

	// Moving -------------------------------------------------------------------------------------------------------

	/// <summary>From point to point round where it was put, a short hover at each.</summary>
	void Patrol()
	{
		var movement = Movement;
		if ( movement is null ) return;
		bool there = patrolPoint is null || movement.Status is Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Arrived
			or Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Failed or Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Idle;
		if ( !there ) { nextPatrolPick = Game.Random.Float( 2f, 4f ); return; }
		if ( nextPatrolPick > 0 && patrolPoint is not null ) return;
		float radius = MathF.Max( 2f, UavSettings.Radius ) * Metre;
		var offset = Vector3.Random.WithZ( 0 ).Normal * Game.Random.Float( 0.25f, 1f ) * radius;
		patrolPoint = Ground( home + offset );
		FlyTo( patrolPoint.Value, UavSettings.Speed );
		nextPatrolPick = Game.Random.Float( 2f, 4f );
	}

	/// <summary>Drifts over to what it half-saw, camera on it.</summary>
	void Investigate()
	{
		if ( suspectPoint is not { } point || nextMove > 0 ) return;
		nextMove = 1f;
		var away = ( WorldPosition - point ).WithZ( 0 );
		var stand = point + ( away.Length > 1f ? away.Normal : Vector3.Forward ) * 6f * Metre;
		FlyTo( Ground( Leash( stand ) ), UavSettings.Speed );
	}

	/// <summary>Keeps its target in sight from a distance, slowly circling them.</summary>
	void Follow()
	{
		if ( nextMove > 0 ) return;
		nextMove = 0.5f;
		var centre = Target.IsValid() && sinceSeen < 0.5f ? Target.WorldPosition : lastSeen;
		var away = ( WorldPosition - centre ).WithZ( 0 );
		float angle = away.Length > 1f ? MathF.Atan2( away.y, away.x ) : circleAngle;
		circleAngle = angle + 12f.DegreeToRadian() * 0.5f;
		float standoff = MathF.Min( 14f, UavSettings.FireRange * 0.5f ) * Metre;
		var stand = centre + new Vector3( MathF.Cos( circleAngle ), MathF.Sin( circleAngle ), 0f ) * standoff;
		FlyTo( Ground( Leash( stand ) ), UavSettings.Speed * 2f );
	}

	/// <summary>To where it last saw them, looking all round, then back to its patrol.</summary>
	void Search()
	{
		if ( searchEnds <= 0 )
		{
			NoticeMeter = 0f;
			BackToPatrol();
			return;
		}
		if ( nextMove > 0 ) return;
		nextMove = 2f;
		FlyTo( Ground( Leash( lastSeen ) ), UavSettings.Speed * 1.5f );
	}

	/// <summary>It stays within its patrol area and 40 m more.</summary>
	Vector3 Leash( Vector3 point )
	{
		float reach = ( MathF.Max( 2f, UavSettings.Radius ) + 40f ) * Metre;
		var flat = ( point - home ).WithZ( 0 );
		return flat.Length <= reach ? point : home + flat.Normal * reach + Vector3.Up * ( point.z - home.z );
	}

	void FlyTo( Vector3 ground, float metresPerSecond )
	{
		if ( Movement is not { } movement ) return;
		if ( movement is Sandbox.Npcs.Layers.FlyingLayer flying ) flying.HoverHeight = MathF.Max( 2f, UavSettings.Height ) * Metre;
		movement.MoveTo( ground, 1.5f * Metre, metresPerSecond * Metre );
	}

	/// <summary>The ground under a point (or the point at its own height when there is none within 80 m).</summary>
	Vector3 Ground( Vector3 point )
	{
		var top = point.WithZ( MathF.Max( point.z, home.z ) + ( UavSettings.Height + 10f ) * Metre );
		var trace = Scene.Trace.Ray( top, top + Vector3.Down * 80f * Metre ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "playercontroller", "npc", "trigger", "debris", "ragdoll" ).Run();
		return trace.Hit ? trace.HitPosition : point.WithZ( home.z );
	}

	// Debug --------------------------------------------------------------------------------------------------------

	void DrawDebug()
	{
		var chain = LogicChain();
		string weapon = Variant.ToString().ToLowerInvariant();
		var text = $"UAV {State.ToString().ToLowerInvariant()} [{weapon}]\nhp {Health:0}/{MaxHealth:0}  meter {NoticeMeter:0.00}";
		if ( BatteryDrain > 0 ) text += $"\nbattery drain {BatteryDrain} ({UavSettings.DrainRange( BatteryDrain ) / Metre:0} m, no effect on players)";
		DebugOverlay.Text( WorldPosition + Vector3.Up * 70f, text, 14f, TextFlag.Center, Color.White, 0f, false );

		// The camera's cone, as four edges, and where it is looking
		var eye = chain.Camera.Position;
		float range = UavSettings.Sight * Metre * ( SoldierSettings.Night ? 0.7f : 1f );
		float half = Math.Clamp( UavSettings.FieldOfView, 5f, 170f ) * 0.5f;
		var colour = State switch { UavState.Tracking => Color.Red, UavState.Suspicious or UavState.Searching => Color.Yellow, _ => new Color( 0.4f, 0.8f, 1f ) };
		foreach ( var (p, y) in new[] { (half, 0f), (-half, 0f), (0f, half), (0f, -half) } )
			DebugOverlay.Line( eye, eye + ( chain.Camera.Rotation * Rotation.From( p, y, 0 ) ).Forward * range, colour.WithAlpha( 0.35f ), 0f, default, false );
		DebugOverlay.Line( eye, eye + chain.Camera.Rotation.Forward * range, colour, 0f, default, false );
		Ring( home + Vector3.Up * 4f, MathF.Max( 2f, UavSettings.Radius ) * Metre, new Color( 0.4f, 0.8f, 1f, 0.15f ) );
		if ( patrolPoint is { } point && State == UavState.Patrol ) DebugOverlay.Sphere( new Sphere( point, 10f ), new Color( 0.4f, 0.8f, 1f ), 0f, default, false );
		if ( State is UavState.Tracking or UavState.Searching ) DebugOverlay.Sphere( new Sphere( lastSeen, 12f ), Color.Red, 0f, default, false );
		if ( BatteryDrain > 0 )
			Ring( WorldPosition, UavSettings.DrainRange( BatteryDrain ), new Color( 0.3f, 0.6f, 1f, 0.25f ) );
	}

	/// <summary>A flat ring of lines round <paramref name="centre"/>.</summary>
	void Ring( Vector3 centre, float radius, Color colour )
	{
		const int Segments = 48;
		var last = centre + Vector3.Forward * radius;
		for ( int i = 1; i <= Segments; i++ )
		{
			float a = i * MathF.PI * 2f / Segments;
			var next = centre + new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0f ) * radius;
			DebugOverlay.Line( last, next, colour, 0f, default, false );
			last = next;
		}
	}
}
