using FoxEngine.Effects;
using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// A thrown or placed MGSV support weapon in the world (host-driven, synced): the game's own model, doing what its kind
/// does (<see cref="SupportKind"/>) with the game's numbers (<see cref="SupportWeaponStats"/>) and its own effects (the
/// .parts' Active effect where it goes off, its ActiveLamp blinking while it is armed, a thrown one's TailSmoke).
/// <list type="bullet">
/// <item>A grenade, smoke, flare, stun or sleep-gas grenade goes off after its fuse; a petrol bomb, an empty magazine and
/// a bait bottle where they land.</item>
/// <item>C-4 and the dark matter generators stick where they're put and go off when their placer sets them off.</item>
/// <item>The D-mine and the LLG mine arm after their time and go off when anyone but their placer comes near; the
/// anti-tank and net mines only for something heavy (a vehicle's body).</item>
/// <item>The decoys draw the eyes of soldiers who can see them for their time.</item>
/// </list>
/// </summary>
[Title( "MGSV Support Item" ), Category( "Metal Gear Solid V" ), Icon( "brightness_high" )]
public sealed class MgsvSupportItem : Component, Component.IDamageable
{
	[Property] public SupportKind Kind { get; set; }

	/// <summary>Seconds: a thrown one's fuse, a mine's arming time.</summary>
	[Property] public float Fuse { get; set; } = 3f;

	/// <summary>Seconds its cloud or a decoy lasts.</summary>
	[Property] public float Lasting { get; set; }

	/// <summary>Its blast (engine units, damage on the soldiers' scale); knocks out rather than kills when <see cref="NonLethal"/>.</summary>
	[Property] public float BlastRadius { get; set; }
	[Property] public float BlastDamage { get; set; }
	[Property] public bool NonLethal { get; set; }

	/// <summary>Its effects (.vfx names): where it goes off, and blinking at <see cref="LampPoint"/> while armed.</summary>
	[Property, Sync] public string ActiveEffect { get; set; }
	[Property, Sync] public string LampEffect { get; set; }
	[Property, Sync] public Vector3 LampPoint { get; set; }

	/// <summary>Its .parts' BreakGimmick effect (a decoy popping), where it is destroyed.</summary>
	[Property] public string BreakEffect { get; set; }

	/// <summary>A placed decoy's life left (game life, as soldiers take it): it stands till that is shot away. 0: no life of its own.</summary>
	[Property] public float Durability { get; set; }

	/// <summary>Who threw or placed it.</summary>
	[Property, Sync] public GameObject Owner { get; set; }

	/// <summary>The support weapon it came from (the kill feed shows its icon), or null.</summary>
	[Property, Sync] public GameObject Weapon { get; set; }

	/// <summary>An incendiary's pool of fire: radius (engine units), seconds, sandbox damage a second inside it.</summary>
	[Property] public float FireRadius { get; set; } = 2.5f * SoldierSettings.Metre;
	[Property] public float FireTime { get; set; } = 20f;
	[Property] public float FireDamage { get; set; } = 33f;

	/// <summary>Placed and fixed (not a thrown body).</summary>
	[Property] public bool Placed { get; set; }

	/// <summary>How near (engine units) someone sets off a mine.</summary>
	const float MineReach = 1.5f * SoldierSettings.Metre, VehicleMineReach = 2.5f * SoldierSettings.Metre;

	/// <summary>How far soldiers hear a noise maker land, and see a decoy.</summary>
	const float NoiseReach = 18f * SoldierSettings.Metre, DecoyReach = 40f * SoldierSettings.Metre;

	/// <summary>Stamina a stun or sleep burst takes (soldiers' melee scale: enough to drop one standing in it).</summary>
	const float KnockOut = 12f;

	static readonly List<MgsvSupportItem> live = new();

	TimeSince since;
	TimeUntil nextLook;
	bool done;
	FoxEffect lamp;

	/// <summary>Remote charges of <paramref name="owner"/> still waiting (C-4, the generators).</summary>
	public static IEnumerable<MgsvSupportItem> RemoteOf( GameObject owner )
	{
		lock ( live ) return live.Where( i => i.IsValid() && i.Kind == SupportKind.Remote && i.Owner == owner ).ToList();
	}

	protected override void OnEnabled()
	{
		lock ( live ) live.Add( this );
	}

	protected override void OnDisabled()
	{
		lock ( live ) live.Remove( this );
		if ( lamp.IsValid() ) lamp.GameObject.Destroy();
	}

	protected override void OnStart()
	{
		since = 0;
		if ( !Application.IsDedicatedServer && !string.IsNullOrEmpty( LampEffect ) && Kind is SupportKind.Remote or SupportKind.Mine or SupportKind.VehicleMine or SupportKind.SleepMine )
			lamp = MgsvEffects.Play( LampEffect, WorldTransform.PointToWorld( LampPoint ), WorldRotation, looping: true, parent: GameObject );
	}

	protected override void OnFixedUpdate()
	{
		// A bait used up goes; one whose landing was missed (it touched down too soon) breaks open once it lies still
		if ( !IsProxy && Kind == SupportKind.Bait )
		{
			if ( baitDown && baitEnds <= 0 ) { GameObject.Destroy(); return; }
			if ( !baitDown && since > 1f && ( GetComponent<Rigidbody>() is not { } rest || rest.Velocity.Length < 8f ) ) Landed( WorldPosition );
		}
		// Anything still lying about after a long while goes (a magazine, a cage), landed or not
		if ( !IsProxy && !Placed && since > MathF.Max( 120f, Lasting + 10f ) ) { GameObject.Destroy(); return; }
		if ( IsProxy || done ) return;
		switch ( Kind )
		{
			case SupportKind.Grenade or SupportKind.Smoke or SupportKind.Flare or SupportKind.Stun or SupportKind.SleepGas:
				if ( since >= Fuse ) GoOff();
				break;
			case SupportKind.Mine or SupportKind.SleepMine:
				if ( since >= Fuse && SomeoneNear( MineReach, heavyOnly: false ) ) GoOff();
				break;
			case SupportKind.VehicleMine:
				if ( since >= Fuse && SomeoneNear( VehicleMineReach, heavyOnly: true ) ) GoOff();
				break;
			case SupportKind.Decoy:
				DrawEyes();
				// A placed decoy stands till it is shot down; a timed one (the FOM decoy) goes at its time
				if ( Durability <= 0f && since >= MathF.Max( Lasting, 5f ) ) GameObject.Destroy();
				break;
		}

	}

	/// <summary>Host: every placed petrol bomb within <paramref name="reach"/> of <paramref name="at"/> goes up (caught in a fire).</summary>
	internal static void SetOffPlacedFire( Scene scene, Vector3 at, float reach, GameObject by )
	{
		List<MgsvSupportItem> near;
		lock ( live ) near = live.Where( i => i.IsValid() && i.Scene == scene && i.Placed && !i.done && i.Kind == SupportKind.Fire && i.WorldPosition.Distance( at ) < reach ).ToList();
		foreach ( var item in near ) { if ( by.IsValid() ) item.Owner = by; item.GoOff(); }
	}

	/// <summary>A placed petrol bomb bursts when it is shot, caught in a blast or in fire (host).</summary>
	/// <summary>A placed decoy loses its life to it, and pops at none (host).</summary>
	void Component.IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || done || !Placed || damage.Damage <= 0f ) return;
		if ( Kind == SupportKind.Fire )
		{
			if ( damage.Attacker.IsValid() ) Owner = damage.Attacker;
			GoOff();
			return;
		}
		if ( Kind != SupportKind.Decoy || Durability <= 0f ) return;
		// Its durability is game life: the sandbox's damage over the soldiers' scale, as they take it
		Durability -= damage.Damage * SoldierSettings.DamageTaken;
		if ( Durability > 0f ) return;
		done = true;
		var at = WorldPosition + Vector3.Up * 20f;
		if ( !string.IsNullOrEmpty( BreakEffect ) ) Play( BreakEffect, at );
		// The soldiers nearby come to see what that was
		Heard( at, NoiseReach, urgent: false );
		GameObject.Destroy();
	}

	/// <summary>A thrown body lands: a petrol bomb bursts, a noise maker is heard.</summary>
	internal void Landed( Vector3 at )
	{
		if ( IsProxy || done ) return;
		if ( Kind == SupportKind.Fire ) GoOff();
		else if ( Kind == SupportKind.Noise && since > 0.1f )
		{
			done = true;
			Heard( at, NoiseReach, urgent: false );
		}
		else if ( Kind == SupportKind.Bait && !baitDown && since > 0.1f )
		{
			// Broken open where it lands: its smell draws wild animals for its time (60 s, more for the better grades)
			done = true;
			baitDown = true;
			baitEnds = MathF.Max( Lasting, 30f );
		}
	}

	/// <summary>How far animals smell a bait bottle (ours; the game gives no reach).</summary>
	public const float BaitReach = 30f * SoldierSettings.Metre;

	bool baitDown;
	TimeUntil baitEnds;

	/// <summary>A bait bottle broken open and still drawing animals.</summary>
	public bool BaitActive => Kind == SupportKind.Bait && baitDown && baitEnds > 0;

	/// <summary>The nearest bait still drawing within <paramref name="reach"/> of <paramref name="at"/> (not in a fire), or null.</summary>
	public static MgsvSupportItem BaitNear( Scene scene, Vector3 at, float reach = BaitReach, MgsvSupportItem except = null )
	{
		lock ( live )
			return live.Where( i => i.IsValid() && i != except && i.Scene == scene && i.BaitActive && i.WorldPosition.Distance( at ) < reach && !FireNear( scene, i.WorldPosition ) )
				.OrderBy( i => i.WorldPosition.DistanceSquared( at ) ).FirstOrDefault();
	}

	/// <summary>Whether a fire burns near enough <paramref name="at"/> that animals keep off it.</summary>
	static bool FireNear( Scene scene, Vector3 at ) => MgsvFirePool.BurnsAt( scene, at, MgsvFirePool.FleeMargin + 40f );

	/// <summary>Someone near: anyone but the placer (a soldier, a player, the UAV), or for a vehicle mine something heavy.</summary>
	bool SomeoneNear( float reach, bool heavyOnly )
	{
		var at = WorldPosition;
		if ( heavyOnly )
			return Scene.GetAllComponents<Rigidbody>().Any( b => b.Mass >= 400f && b.GameObject != GameObject && b.WorldPosition.Distance( at ) < reach + b.GameObject.GetBounds().Size.Length * 0.3f )
				|| Scene.GetAllComponents<MgsvUav>().Any( u => u.WorldPosition.Distance( at ) < reach * 2f );
		var owner = Owner?.Root;
		return Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Any( n => n.Health > 0 && n.WorldPosition.Distance( at ) < reach )
			|| Scene.GetAllComponents<PlayerController>().Any( p => p.GameObject.Root != owner && p.WorldPosition.Distance( at ) < reach );
	}

	/// <summary>Soldiers who can see it come to look (the decoy's pull), now and then.</summary>
	void DrawEyes()
	{
		if ( nextLook > 0f ) return;
		nextLook = 2f;
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( soldier.Health <= 0 || soldier.Phase >= SoldierPhase.Evasion || soldier.WorldPosition.Distance( WorldPosition ) > DecoyReach ) continue;
			var eye = soldier.WorldPosition + Vector3.Up * soldier.EyeHeight;
			var sight = Scene.Trace.Ray( eye, WorldPosition + Vector3.Up * 20f ).IgnoreGameObjectHierarchy( soldier.GameObject ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "debris" ).Run();
			if ( sight.Hit ) continue;
			soldier.Suspect( WorldPosition, urgent: false, startle: false );
		}
	}

	/// <summary>Host: sets it off (a remote charge's placer, a fuse, a mine's trigger, a landing).</summary>
	public void GoOff()
	{
		if ( done ) return;
		done = true;
		var at = WorldPosition + Vector3.Up * 4f;
		switch ( Kind )
		{
			case SupportKind.Smoke:
				UavCloud.Spawn( at, UavCloudKind.Smoke, Owner, BlastRadius, Lasting );
				Play( ActiveEffect ?? MgsvEffects.SmokePop, at );
				Heard( at, NoiseReach, urgent: false );
				GameObject.Destroy();
				return;
			case SupportKind.SleepGas or SupportKind.SleepMine:
				UavCloud.Spawn( at, UavCloudKind.Sleep, Owner, BlastRadius, MathF.Max( Lasting, 10f ) );
				Play( ActiveEffect ?? MgsvEffects.SleepGas, at );
				GameObject.Destroy();
				return;
			case SupportKind.Flare:
				// The game's signal: red smoke for its time (the heli and the supply drop it calls aren't here)
				Play( ActiveEffect ?? MgsvEffects.SmokePop, at );
				return;
			case SupportKind.Stun:
				Blast( at, KnockOut, stamina: true );
				Play( ActiveEffect ?? MgsvEffects.StunBlast, at );
				Heard( at, 60f * SoldierSettings.Metre, urgent: true );
				GameObject.Destroy();
				return;
			case SupportKind.Fire:
				Blast( at, BlastDamage, stamina: NonLethal );
				Play( ActiveEffect ?? MgsvEffects.MolotovFire, at );
				// The fuel burns on where it splashed
				if ( FireTime > 0 && FireDamage > 0 ) MgsvFirePool.Spawn( Scene, at, Owner, Weapon, FireRadius, FireTime, FireDamage );
				Heard( at, NoiseReach, urgent: true );
				GameObject.Destroy();
				return;
			default:
				Blast( at, NonLethal ? KnockOut : BlastDamage, stamina: NonLethal );
				Play( ActiveEffect ?? MgsvEffects.GrenadeBlast, at );
				Heard( at, 60f * SoldierSettings.Metre, urgent: true );
				GameObject.Destroy();
				return;
		}
	}

	void Blast( Vector3 at, float damage, bool stamina )
	{
		if ( damage <= 0f || BlastRadius <= 0f ) return;
		var blast = new GameObject( true, "mgsv_support_blast" );
		blast.WorldPosition = at;
		// Added disabled: enabled, it would blast at once with its defaults (13 m, 100 damage) before these are set
		var radius = blast.AddComponent<RadiusDamage>( false );
		radius.DamageOnEnabled = false;
		radius.Radius = BlastRadius;
		radius.DamageAmount = damage;
		radius.Occlusion = true;
		radius.DamageTags?.Add( stamina ? "melee" : "explosion" );
		radius.Attacker = Owner;
		if ( Weapon.IsValid() ) radius.Weapon = Weapon;
		radius.Ignore = GameObject;
		radius.Apply();
		blast.Destroy();
	}

	void Play( string effect, Vector3 at ) => MgsvEffects.Broadcast( effect, at, Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) );

	/// <summary>Soldiers within <paramref name="reach"/> come to see (running when <paramref name="urgent"/>).</summary>
	void Heard( Vector3 at, float reach, bool urgent )
	{
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
			if ( soldier.Health > 0 && soldier.Phase < SoldierPhase.Evasion && soldier.WorldPosition.Distance( at ) < reach )
				soldier.Suspect( at, urgent, startle: urgent && soldier.Awareness == SoldierAwareness.Relaxed );
	}

	protected override void OnUpdate()
	{
		// A thrown body's landing: the first touch after it leaves the hand
		if ( IsProxy || done || Placed || Kind is not (SupportKind.Fire or SupportKind.Noise or SupportKind.Bait) ) return;
		if ( Components.Get<Rigidbody>() is { } body && since > 0.08f )
		{
			var velocity = body.Velocity;
			var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + velocity * Time.Delta * 1.5f + velocity.Normal * 3f )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "debris" );
			if ( Owner.IsValid() && since < 0.5f ) trace = trace.IgnoreGameObjectHierarchy( Owner.Root );
			var hit = trace.Run();
			if ( hit.Hit ) Landed( hit.EndPosition );
		}
	}
}
