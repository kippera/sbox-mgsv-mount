using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// A thrown or placed MGSV support weapon in the world (host-driven, synced): the game's own model, doing what its kind
/// does (<see cref="SupportKind"/>) with the game's numbers (<see cref="SupportWeaponStats"/>) and its own effects (the
/// .parts' Active effect where it goes off, its ActiveLamp blinking while it is armed, a thrown one's TailSmoke).
/// <list type="bullet">
/// <item>A grenade, smoke, flare, stun or sleep-gas grenade goes off after its fuse; a petrol bomb, an empty magazine and
/// a bait bottle where they land.</item>
/// <item>C-4 and the dark matter generators stick where they're put and go off when their placer sets them off.</item>
/// <item>The D-mine and the LLG mine arm after their time and go off when anyone comes near (their placer too, once he
/// has stepped clear); the anti-tank and net mines only for a vehicle driven over them.</item>
/// <item>A placed decoy lies folded until its placer inflates it (<see cref="Inflate"/>): then the balloon stands, knocking
/// over whoever is beside it, and draws the eyes of soldiers who can see it till it is shot down; the active decoy's speaker
/// plays Snake's lines, the E-Stun decoy shocks those near when it pops. The FOM decoy draws eyes for its time.</item>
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

	/// <summary>A placed decoy's balloon (a mount:// model) and its puff; null while it is no decoy that inflates.</summary>
	[Property, Sync] public string InflatedModel { get; set; }
	[Property, Sync] public string InflateEffect { get; set; }

	/// <summary>The balloon is up (else the pack lies folded, drawing no one).</summary>
	[Property, Sync] public bool Inflated { get; set; }

	/// <summary>The active decoy: its speaker plays Snake's lines while it stands, and the nearest soldiers come to listen.</summary>
	[Property] public bool Talks { get; set; }

	/// <summary>The E-Stun decoy: whoever is within <see cref="SurgeRadius"/> (engine units) is knocked out when it pops.</summary>
	[Property] public bool Shocks { get; set; }
	[Property] public float SurgeRadius { get; set; }

	/// <summary>A decoy pack put down and not yet inflated.</summary>
	public bool Folded => Kind == SupportKind.Decoy && Placed && !string.IsNullOrEmpty( InflatedModel ) && !Inflated;

	/// <summary>Who threw or placed it.</summary>
	[Property, Sync] public GameObject Owner { get; set; }

	/// <summary>The support weapon it came from (the kill feed shows its icon), or null.</summary>
	[Property, Sync] public GameObject Weapon { get; set; }

	/// <summary>An incendiary's pool of fire: radius (engine units), seconds, sandbox damage a second inside it.</summary>
	[Property] public float FireRadius { get; set; } = 2.5f * SoldierSettings.Metre;
	[Property] public float FireTime { get; set; } = 20f;
	[Property] public float FireDamage { get; set; } = 33f;

	/// <summary>The model it was made from (which kind of charge: C-4, or a DM generator).</summary>
	[Property] public string Model { get; set; }

	/// <summary>Placed and fixed (not a thrown body).</summary>
	[Property] public bool Placed { get; set; }

	/// <summary>How near (engine units) someone sets off a mine.</summary>
	const float MineReach = 1.5f * SoldierSettings.Metre, VehicleMineReach = 2.5f * SoldierSettings.Metre;

	/// <summary>How far soldiers see a decoy.</summary>
	const float DecoyReach = 40f * SoldierSettings.Metre;

	/// <summary>
	/// How far soldiers hear a noise of the game's class (Soldier2ParameterTables' hearing ranges, by the weather: rain and
	/// sandstorm cut the quiet classes), engine units. The class per item (the game assigns them in its executable): the
	/// spec's best supported reading. Explosions are "ll" (160 m: a guide's "explosions and gunshots 160 m"), the stun
	/// bang "hll" (60 m), the empty magazine "l" (30 m, its R&amp;D panel's effective range), a smoke, sleep or flare pop
	/// "m" (15 m, ours). The petrol bomb and the bait bottle make none (both silent in the game).
	/// </summary>
	static float Hearing( string noiseClass ) => SoldierSettings.Senses.HearingRange( noiseClass, SoldierSettings.HearingWeather ) * SoldierSettings.Metre;

	/// <summary>Stamina a stun or sleep burst takes (soldiers' melee scale: enough to drop one standing in it).</summary>
	const float KnockOut = 12f;

	static readonly List<MgsvSupportItem> live = new();

	TimeSince since;
	TimeUntil nextLook;
	bool done;
	FoxEffect lamp;

	/// <summary>The decoy packs <paramref name="owner"/> put down with <paramref name="weapon"/> still folded, oldest first.</summary>
	public static IEnumerable<MgsvSupportItem> FoldedOf( GameObject owner, GameObject weapon )
	{
		lock ( live ) return live.Where( i => i.IsValid() && !i.done && i.Folded && i.Owner == owner && i.Weapon == weapon ).ToList();
	}

	/// <summary>Remote charges of <paramref name="owner"/> still waiting (C-4, the generators).</summary>
	public static IEnumerable<MgsvSupportItem> RemoteOf( GameObject owner )
	{
		lock ( live ) return live.Where( i => i.IsValid() && !i.done && i.Kind == SupportKind.Remote && i.Owner == owner ).ToList();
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
		if ( Kind == SupportKind.Decoy && !string.IsNullOrEmpty( InflatedModel ) && !Application.IsDedicatedServer )
		{
			// Its sounds decoded ahead (and the active decoy's lines read), so the first is heard
			MgsvVehicleSounds.Prepare( DecoySounds );
			if ( Talks ) VoiceLoader.DecoyLines( VoiceLoader.MountFor( "mgsvtpp" ) );
			// Up already when this machine joined
			if ( Inflated ) ShowBalloon( grown: true );
		}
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
				// A folded pack lies inert till it is inflated
				if ( Folded ) break;
				DrawEyes();
				if ( Talks && Inflated ) Talk();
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
		if ( Kind != SupportKind.Decoy || Durability <= 0f || Folded ) return;
		// Its durability is game life: the sandbox's damage over the soldiers' scale, as they take it
		Durability -= damage.Damage * SoldierSettings.DamageTaken;
		var at = WorldPosition + Vector3.Up * 20f;
		if ( Durability > 0f )
		{
			if ( Inflated && sinceHurt > 0.3f ) { sinceHurt = 0; MgsvVehicleSounds.PlayEverywhere( Game.Random.Int( 0, 1 ) == 0 ? "sfx_m_decoy_dmg_01" : "sfx_m_decoy_dmg_02", at, 1f, 40f ); }
			return;
		}
		done = true;
		// The game gives its pop no noise soldiers hear (the shot that popped it carries); its pop sound plays
		if ( !string.IsNullOrEmpty( BreakEffect ) ) Play( BreakEffect, at );
		if ( Inflated ) MgsvVehicleSounds.PlayEverywhere( "sfx_m_decoy_break_01", at, 1f, 60f );
		// The E-Stun decoy's surge knocks out those near
		if ( Shocks && Inflated )
		{
			Burst( at, KnockOut, SurgeRadius, stamina: true );
			MgsvVehicleSounds.PlayEverywhere( "sfx_m_decoy_elec_spark", at, 1f, 50f );
		}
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
			Heard( at, Hearing( "l" ), urgent: false );
		}
		else if ( Kind == SupportKind.Bait && !baitDown && since > 0.1f )
		{
			// Broken open where it lands: a puff of ochre smoke, and its smell draws wild animals for its time (60 s, more
			// for the better grades). Soldiers pay it no mind
			done = true;
			baitDown = true;
			baitEnds = MathF.Max( Lasting, 30f );
			MgsvSignalSmoke.Spawn( at, new Color( 0.8f, 0.62f, 0.25f ), 1.5f, 0.6f * SoldierSettings.Metre, alarms: false, source: null );
			Breaks( at );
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

	/// <summary>
	/// Someone near, once it is armed: anyone at all, its placer too (the game's mines spare no one), or for the anti-tank
	/// mine a vehicle being driven over it (the game: people and animals don't set it off; nor does a parked vehicle).
	/// </summary>
	bool SomeoneNear( float reach, bool heavyOnly )
	{
		var at = WorldPosition;
		if ( heavyOnly )
			return Scene.GetAllComponents<MgsvVehicle>().Any( v => v.GameObject != GameObject && v.Components.Get<MgsvHeliFlight>() is null
				&& v.Components.Get<MgsvHorse>() is null && v.Components.Get<Rigidbody>() is { } body
				&& body.Velocity.Length > 0.5f * SoldierSettings.Metre && body.WorldPosition.Distance( at ) < reach + v.GameObject.GetBounds().Size.Length * 0.3f );
		var owner = Owner?.Root;
		// Its placer is spared until he has once stepped clear of it (it is put down at his feet), then it spares no one
		if ( !placerClear )
		{
			var placer = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.GameObject.Root == owner );
			if ( placer is null || placer.WorldPosition.Distance( at ) >= reach ) placerClear = true;
		}
		return Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Any( n => n.Health > 0 && n.WorldPosition.Distance( at ) < reach )
			|| Scene.GetAllComponents<PlayerController>().Any( p => ( placerClear || p.GameObject.Root != owner ) && p.WorldPosition.Distance( at ) < reach );
	}

	bool placerClear;

	const string GlassBreak = "sounds/impacts/melee/impact-melee-glass.sound";

	/// <summary>The bottle breaking, heard on every machine (s&amp;box's glass: the game's own isn't named in its tables).</summary>
	[Rpc.Broadcast( NetFlags.Unreliable )]
	void Breaks( Vector3 at )
	{
		if ( Application.IsDedicatedServer ) return;
		Sound.Play( GlassBreak, at );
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

	/// <summary>The decoy's own sounds (TPP's common bank): inflating, hits, the pop, the E-Stun decoy's buzz and spark.</summary>
	static readonly string[] DecoySounds = { "sfx_m_decoy_on_01", "sfx_m_decoy_dmg_01", "sfx_m_decoy_dmg_02", "sfx_m_decoy_break_01", "sfx_m_decoy_elec_set", "sfx_m_decoy_elec_spark" };

	/// <summary>Whoever is this near a balloon as it pops up is knocked over (the game's ATK_DecoyRaise; its reach is in no file: ours).</summary>
	const float RaiseReach = 1.2f * SoldierSettings.Metre;

	/// <summary>How far the active decoy's speaker draws soldiers, and how many of the nearest come (the game: within 40 m, the nearest pair).</summary>
	const float SpeakerReach = 40f * SoldierSettings.Metre;
	const int SpeakerDraws = 2;

	/// <summary>How long the balloon takes to stand (the game's inflation clip is 70 frames; drawn here as a quick grow).</summary>
	const float GrowSeconds = 0.6f;

	TimeSince sinceHurt, sinceGrown;
	TimeUntil nextLine;
	int lineIndex;
	GameObject balloon;

	/// <summary>
	/// Host: a folded decoy pack inflates, the balloon facing along <paramref name="facing"/>: the game's puff and inflating
	/// sound, whoever stands beside it knocked over, and from now on it draws soldiers' eyes till it is shot down.
	/// </summary>
	public void Inflate( Vector3 facing )
	{
		if ( IsProxy || done || !Folded ) return;
		Inflated = true;
		var flat = facing.WithZ( 0 );
		if ( flat.Length > 0.01f ) WorldRotation = Rotation.LookAt( flat.Normal, Vector3.Up );
		nextLook = 0f;
		nextLine = 1.5f;
		var at = WorldPosition + Vector3.Up * 4f;
		if ( !string.IsNullOrEmpty( InflateEffect ) ) Play( InflateEffect, at );
		MgsvVehicleSounds.PlayEverywhere( "sfx_m_decoy_on_01", at, 1f, 40f );
		if ( Shocks ) MgsvVehicleSounds.PlayEverywhere( "sfx_m_decoy_elec_set", at, 0.8f, 30f );
		Inflating();
		Burst( WorldPosition + Vector3.Up * 30f, KnockOut, RaiseReach, stamina: true );
	}

	/// <summary>On every machine: the balloon in place of the pack.</summary>
	[Rpc.Broadcast]
	void Inflating() => ShowBalloon( grown: false );

	void ShowBalloon( bool grown )
	{
		if ( balloon.IsValid() || Sandbox.Model.Load( InflatedModel ) is not { IsError: false } model ) return;
		if ( GetComponent<ModelRenderer>() is { } pack ) pack.Enabled = false;
		balloon = new GameObject( GameObject, true, "balloon" );
		balloon.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		balloon.AddComponent<ModelRenderer>().Model = model;
		sinceGrown = grown ? GrowSeconds : 0f;
		// Shot and walked into as the balloon (the pack's own collider goes)
		foreach ( var collider in Components.GetAll<Collider>().ToList() ) collider.Destroy();
		if ( model.Physics?.Parts?.Count > 0 ) AddComponent<ModelCollider>().Model = model;
		else
		{
			var box = AddComponent<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = Vector3.Max( model.Bounds.Size, 1f );
		}
	}

	/// <summary>Host: the active decoy's speaker says one of Snake's lines every 5 to 8 s (ours), and the nearest soldiers in reach come to it.</summary>
	void Talk()
	{
		if ( nextLine > 0f ) return;
		nextLine = Game.Random.Float( 5f, 8f );
		Speak( lineIndex++ );
		var at = WorldPosition;
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>()
			.Where( s => s.Health > 0 && s.Phase < SoldierPhase.Evasion && s.WorldPosition.Distance( at ) < SpeakerReach )
			.OrderBy( s => s.WorldPosition.DistanceSquared( at ) ).Take( SpeakerDraws ).ToList() )
			soldier.Suspect( at, urgent: false, startle: false, FoxEngine.Formats.RadioLines.Heard );
	}

	/// <summary>On every machine: line <paramref name="index"/> of the speaker (the lines in turn), from the balloon.</summary>
	[Rpc.Broadcast( NetFlags.Unreliable )]
	void Speak( int index )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( VoiceLoader.DecoyLines( VoiceLoader.MountFor( "mgsvtpp" ) ) is not { Count: > 0 } lines ) return;
		if ( VoiceLoader.Sound( "mgsvtpp", lines[index % lines.Count] ) is not { } file ) return;
		var handle = Sound.PlayFile( file, 1f, 1f );
		if ( handle is null || !handle.IsValid() ) return;
		var mouth = WorldPosition + Vector3.Up * 55f;
		handle.Position = mouth;
		handle.Parent = GameObject;
		handle.FollowParent = true;
		handle.LocalTransform = new Transform( WorldTransform.PointToLocal( mouth ) );
		handle.Distance = SpeakerReach * 1.5f;
		handle.MinDistance = 6f * SoldierSettings.Metre;
		handle.Volume *= SoldierSettings.VoiceVolume;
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
				Heard( at, Hearing( "m" ), urgent: false );
				GameObject.Destroy();
				return;
			case SupportKind.SleepGas or SupportKind.SleepMine:
				UavCloud.Spawn( at, UavCloudKind.Sleep, Owner, BlastRadius, MathF.Max( Lasting, 10f ) );
				Play( ActiveEffect ?? MgsvEffects.SleepGas, at );
				Heard( at, Hearing( "m" ), urgent: false );
				GameObject.Destroy();
				return;
			case SupportKind.Flare:
				// The game's signal: its burst, then yellow-green smoke for its time (30 s) that soldiers who see it grow
				// cautious at; the can goes with the smoke (the helicopter and the supply drop it calls aren't here yet)
				Play( ActiveEffect ?? MgsvEffects.SmokePop, at );
				MgsvSignalSmoke.Spawn( at, new Color( 0.85f, 0.9f, 0.18f ), MathF.Max( Lasting, 5f ), MathF.Max( BlastRadius, SoldierSettings.Metre ), alarms: true, source: GameObject );
				Heard( at, Hearing( "m" ), urgent: false );
				return;
			case SupportKind.Stun:
				Blast( at, KnockOut, stamina: true );
				Play( ActiveEffect ?? MgsvEffects.StunBlast, at );
				Heard( at, Hearing( "hll" ), urgent: true );
				GameObject.Destroy();
				return;
			case SupportKind.Fire:
				Blast( at, BlastDamage, stamina: NonLethal, fire: true );
				Play( ActiveEffect ?? MgsvEffects.MolotovFire, at );
				// The fuel burns on where it splashed. The game's bottle is silent: no one comes to a noise
				if ( FireTime > 0 && FireDamage > 0 ) MgsvFirePool.Spawn( Scene, at, Owner, Weapon, FireRadius, FireTime, FireDamage );
				GameObject.Destroy();
				return;
			default:
				Blast( at, NonLethal ? KnockOut : BlastDamage, stamina: NonLethal );
				Play( ActiveEffect ?? MgsvEffects.GrenadeBlast, at );
				Exploded( at );
				GameObject.Destroy();
				return;
		}
	}

	void Blast( Vector3 at, float damage, bool stamina, bool fire = false ) => Burst( at, damage, BlastRadius, stamina, fire );

	void Burst( Vector3 at, float damage, float reach, bool stamina, bool fire = false )
	{
		if ( damage <= 0f || reach <= 0f ) return;
		var blast = new GameObject( true, "mgsv_support_blast" );
		blast.WorldPosition = at;
		// Added disabled: enabled, it would blast at once with its defaults (13 m, 100 damage) before these are set
		var radius = blast.AddComponent<RadiusDamage>( false );
		radius.DamageOnEnabled = false;
		radius.Radius = reach;
		radius.DamageAmount = damage;
		radius.Occlusion = true;
		radius.DamageTags?.Add( stamina ? "melee" : "explosion" );
		if ( fire ) radius.DamageTags?.Add( "fire" );
		radius.Attacker = Owner;
		if ( Weapon.IsValid() ) radius.Weapon = Weapon;
		radius.Ignore = GameObject;
		radius.Apply();
		blast.Destroy();
	}

	void Play( string effect, Vector3 at ) => MgsvEffects.Broadcast( effect, at, Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) );

	/// <summary>
	/// An explosion: soldiers near enough to be sure where it was (the stun bang's 60 m) run to it; those further off who
	/// still hear it (the game's 160 m for explosions) grow cautious, looking that way, rather than all coming.
	/// </summary>
	void Exploded( Vector3 at )
	{
		float near = Hearing( "hll" ), far = Hearing( "ll" );
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( soldier.Health <= 0 || soldier.Phase >= SoldierPhase.Evasion ) continue;
			float distance = soldier.WorldPosition.Distance( at );
			if ( distance < near ) soldier.Suspect( at, urgent: true, startle: soldier.Awareness == SoldierAwareness.Relaxed, FoxEngine.Formats.RadioLines.Explosion );
			else if ( distance < far ) soldier.RaisePhase( SoldierPhase.Caution, at, radio: false );
		}
	}

	/// <summary>Soldiers within <paramref name="reach"/> come to see (running when <paramref name="urgent"/>).</summary>
	void Heard( Vector3 at, float reach, bool urgent )
	{
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
			if ( soldier.Health > 0 && soldier.Phase < SoldierPhase.Evasion && soldier.WorldPosition.Distance( at ) < reach )
				soldier.Suspect( at, urgent, startle: urgent && soldier.Awareness == SoldierAwareness.Relaxed, FoxEngine.Formats.RadioLines.Heard );
	}

	protected override void OnUpdate()
	{
		// The balloon standing up: from flat to full height with a little overshoot
		if ( balloon.IsValid() && sinceGrown < GrowSeconds + 0.2f )
		{
			float t = Math.Clamp( sinceGrown / GrowSeconds, 0f, 1f );
			float height = t < 1f ? 0.05f + 0.95f * ( 1f - MathF.Pow( 1f - t, 3f ) ) * 1.06f : 1f;
			float width = MathX.Lerp( 0.7f, 1f, t );
			balloon.LocalScale = new Vector3( width, width, Math.Min( height, 1.06f ) );
		}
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
