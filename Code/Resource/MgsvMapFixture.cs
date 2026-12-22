using FoxEngine.Resource;
using FoxEngine.Formats;
using FoxEngine.Effects;
using FoxEngine.Npc;

namespace FoxEngine;

/// <summary>
/// A thing in an MGSV level that breaks, burns or is switched: a lamp, a crate, an oil drum, a guard tower, the power
/// switch. The host counts the damage and says when it breaks (<see cref="MgsvMapState"/>); every machine then breaks its
/// own copy: another look, another collision, its lights out, the game's effect, the pieces it falls into.
/// </summary>
[Title( "MGSV Map Fixture" ), Category( "Metal Gear Solid V" ), Icon( "lightbulb" )]
public sealed class MgsvMapFixture : Component, Component.IDamageable, Component.ICollisionListener, Component.IPressable
{
	/// <summary>Its place in the level's list, the same on every machine.</summary>
	[Property] public int Index { get; set; }

	// Drawn with a shadow, and what lies over it without one (glass, glow). Null where a look has nothing.

	[Property, Group( "Look" )] public ModelRenderer Body { get; set; }
	[Property, Group( "Look" )] public ModelRenderer Glass { get; set; }
	[Property, Group( "Look" )] public Model Off { get; set; }
	[Property, Group( "Look" )] public Model OffGlass { get; set; }
	[Property, Group( "Look" )] public Model On { get; set; }
	[Property, Group( "Look" )] public Model OnGlass { get; set; }
	[Property, Group( "Look" )] public Model Wreck { get; set; }
	[Property, Group( "Look" )] public Model WreckGlass { get; set; }

	/// <summary>For what turns: its parts, drawn instead of <see cref="Body"/> and <see cref="Glass"/>.</summary>
	[Property, Group( "Look" )] public List<MgsvMapPart> Parts { get; set; } = new();

	/// <summary>Solid while whole.</summary>
	[Property, Group( "Collision" )] public Collider Solid { get; set; }

	/// <summary>Solid once broken; null when nothing is, or <see cref="Solid"/> stays (<see cref="KeepsSolid"/>).</summary>
	[Property, Group( "Collision" )] public Collider WreckSolid { get; set; }
	[Property, Group( "Collision" )] public bool KeepsSolid { get; set; }

	/// <summary>The game's life points; 0 when it can't be broken.</summary>
	[Property, Group( "Damage" )] public float Life { get; set; }
	[Property, Group( "Damage" )] public bool ExplosionsOnly { get; set; }

	/// <summary>Driving into it counts.</summary>
	[Property, Group( "Damage" )] public bool Vehicles { get; set; }

	/// <summary>The blast it goes up in: the game's damage, 0 for none, and metres.</summary>
	[Property, Group( "Damage" )] public float BlastDamage { get; set; }
	[Property, Group( "Damage" )] public float BlastMetres { get; set; }

	/// <summary>The box round it while whole, in its own space.</summary>
	[Property, Group( "Damage" )] public BBox Bounds { get; set; }

	/// <summary>The game's effect of breaking, where it plays (own space), and the smoke afterwards.</summary>
	[Property, Group( "Effects" )] public string Effect { get; set; }
	[Property, Group( "Effects" )] public List<Vector3> EffectPoints { get; set; } = new();
	[Property, Group( "Effects" )] public string Smoke { get; set; }

	/// <summary>The pieces it falls into and where each is while it stands (own space).</summary>
	[Property, Group( "Effects" )] public List<Model> Pieces { get; set; } = new();
	[Property, Group( "Effects" )] public List<global::Transform> PiecePlaces { get; set; } = new();

	/// <summary>What stands on it and falls with it.</summary>
	[Property] public List<MgsvMapFixture> Carries { get; set; } = new();

	/// <summary>Burning, or switched on, when the level starts.</summary>
	[Property, Group( "Power" )] public bool Lit { get; set; }

	/// <summary>The level's lights it makes, and how much of each is its own.</summary>
	[Property, Group( "Power" )] public List<GameObject> Lights { get; set; } = new();
	[Property, Group( "Power" )] public List<float> LightShares { get; set; } = new();

	/// <summary>For a power switch: the lamps it works.</summary>
	[Property, Group( "Power" )] public List<MgsvMapFixture> Switches { get; set; } = new();

	/// <summary>For a gate's switch: the gate.</summary>
	[Property, Group( "Power" )] public MgsvMapDoor Opens { get; set; }

	bool IsSwitch => Switches.Count > 0 || Opens.IsValid();

	public bool Broken { get; private set; }

	/// <summary>Has power; for a switch, is as it was at the start.</summary>
	public bool Powered { get; private set; } = true;

	bool shining = true, fallen;

	// Host

	float hurt;
	bool doomed;
	TimeUntil breaks;
	GameObject attacker;

	/// <summary>The strength of the game's grenades and rockets; the metres over which it fades here.</summary>
	const float ExplosionDamage = 16000f, ExplosionMetres = 5f;

	/// <summary>Slower than this (inches a second, about 10 km/h) a vehicle only nudges things.</summary>
	const float RamSpeed = 110f;

	const float PieceSeconds = 12f, SmokeSeconds = 60f;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Life <= 0f || Broken ) return;
		bool explosion = damage.Tags.Has( "explosion" );
		if ( ExplosionsOnly && !explosion ) return;
		float game = damage.Damage * MathF.Max( SoldierSettings.DamageTaken, 1f );
		if ( explosion )
		{
			// The engine measures to where a thing stands: too far for a tower hit near its top. This is to its side.
			var from = WorldTransform.PointToLocal( damage.Origin );
			float metres = from.Distance( Bounds.ClosestPoint( from ) ) / SoldierSettings.Metre;
			game = MathF.Max( game, ExplosionDamage * ( 1f - metres / ExplosionMetres ) );
		}
		// What blows up in turn does so a moment later
		Hurt( game, damage.Attacker, explosion && BlastDamage > 0f ? Game.Random.Float( 0.1f, 0.35f ) : 0f );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !Vehicles || Life <= 0f || Broken || !collision.Other.GameObject.IsValid() ) return;
		if ( collision.Other.GameObject.GetComponentInParent<MgsvVehicle>() is not { } vehicle ) return;
		float speed = MathF.Abs( collision.Contact.NormalSpeed );
		if ( speed > RamSpeed ) Hurt( speed * 5f, vehicle.GameObject, 0f );
	}

	/// <summary>Host: takes the game's life points off.</summary>
	void Hurt( float game, GameObject by, float delay )
	{
		if ( doomed || game <= 0f ) return;
		hurt += game;
		if ( hurt < Life ) return;
		doomed = true;
		breaks = delay;
		attacker = by;
	}

	protected override void OnUpdate()
	{
		if ( doomed && !Broken && breaks ) MgsvMapState.Of( Scene )?.Break( Index );
	}

	/// <summary>Every machine: breaks it. <paramref name="quiet"/> for what broke before this player came: no effects, no pieces.</summary>
	public void Break( bool quiet )
	{
		if ( Broken ) return;
		Broken = true;
		Show();
		if ( Solid.IsValid() && !KeepsSolid ) Solid.Enabled = false;
		if ( WreckSolid.IsValid() ) WreckSolid.Enabled = true;
		foreach ( var other in Carries ) if ( other.IsValid() ) other.Fall( quiet );
		if ( quiet ) return;

		foreach ( var point in EffectPoints ) MgsvEffects.Play( Effect, WorldTransform.PointToWorld( point ), WorldRotation );
		if ( Smoke is not null && MgsvEffects.Play( Smoke, WorldTransform.PointToWorld( EffectPoints.FirstOrDefault() ), WorldRotation, looping: true, parent: GameObject ) is { } smoke && smoke.IsValid() )
		{
			var end = smoke.GameObject.AddComponent<TemporaryEffect>();
			end.DestroyAfterSeconds = SmokeSeconds;
			end.WaitForChildEffects = false;
		}
		ThrowPieces();
		if ( Networking.IsHost && BlastDamage > 0f ) Blast();
	}

	/// <summary>Goes down with what it stands on.</summary>
	void Fall( bool quiet )
	{
		if ( fallen ) return;
		var model = Broken ? Wreck ?? Off : Off;
		Broken = fallen = true;
		Show();
		if ( Solid.IsValid() ) Solid.Enabled = false;
		if ( WreckSolid.IsValid() ) WreckSolid.Enabled = false;
		if ( !quiet && model is not null ) Throw( model, WorldTransform, new Random( Index ), Vector3.Zero, 40f );
	}

	void ThrowPieces()
	{
		if ( Application.IsDedicatedServer || Pieces.Count == 0 ) return;
		// The same on every machine
		var random = new Random( Index );
		var middle = Bounds.Center.WithZ( Bounds.Mins.z + Bounds.Size.z * 0.3f );
		for ( int i = 0; i < Pieces.Count && i < PiecePlaces.Count; i++ )
			Throw( Pieces[i], WorldTransform.ToWorld( PiecePlaces[i] ), random, WorldRotation * ( PiecePlaces[i].Position - middle ).Normal, 0f );
	}

	/// <summary>A loose piece, here only: it falls on the level and is gone after a while.</summary>
	void Throw( Model model, global::Transform place, Random random, Vector3 away, float mass )
	{
		if ( Application.IsDedicatedServer || model is null ) return;
		var go = new GameObject( false, "Piece" ) { NetworkMode = NetworkMode.Never, WorldTransform = place };
		go.Flags |= GameObjectFlags.NotSaved;
		// Lands on the level, but neither jams against the other pieces nor shoves people about
		go.Tags.Add( "debris", "nocollide_props" );
		go.AddComponent<ModelRenderer>().Model = model;
		if ( model.Physics?.Parts?.Any( p => p.Hulls.Any() ) == true ) go.AddComponent<ModelCollider>().Model = model;
		else
		{
			var box = go.AddComponent<BoxCollider>();
			box.Scale = Vector3.Max( model.Bounds.Size, 4f );
			box.Center = model.Bounds.Center;
		}
		var body = go.AddComponent<Rigidbody>();
		if ( mass > 0f ) body.MassOverride = mass;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = PieceSeconds + random.Float( 0f, 3f );
		go.Enabled = true;
		Vector3 Any() => new( random.Float( -1f, 1f ), random.Float( -1f, 1f ), random.Float( -1f, 1f ) );
		body.Velocity = away * random.Float( 60f, 220f ) + Vector3.Up * random.Float( 20f, 160f ) + Any() * 40f;
		body.AngularVelocity = Any() * 3f;
	}

	/// <summary>Host: hurts what is near.</summary>
	void Blast()
	{
		var damage = new DamageInfo( GameDamage.Sandbox( BlastDamage, GameDamageScale.Soldier ), attacker, GameObject );
		damage.Tags.Add( "explosion" );
		RadiusDamage.ApplyDamage( new Sphere( WorldTransform.PointToWorld( Bounds.Center ), BlastMetres * SoldierSettings.Metre ), damage, ignore: GameObject );
	}

	// ---- Power ----

	/// <summary>Every machine: power on or off. A switch also does it to its lamps. <paramref name="quiet"/> for how it was before this player came.</summary>
	public void SetPower( bool on, bool quiet = false )
	{
		Powered = on;
		Show();
		if ( Switches.Count > 0 && !quiet ) MgsvMapSounds.Play( MgsvMapSounds.GameOf( Scene ), on ? MapSounds.PowerOn : MapSounds.PowerOff, WorldTransform.PointToWorld( Bounds.Center ), 50f );
		foreach ( var lamp in Switches ) if ( lamp.IsValid() ) lamp.SetPower( on );
	}

	/// <summary>Every machine: lit or not, for what is lit by whoever works it.</summary>
	internal void SetLit( bool lit )
	{
		if ( Lit == lit ) return;
		Lit = lit;
		Show();
	}

	/// <summary>Draws the state it is in, and lights or puts out its share of the lights.</summary>
	void Show()
	{
		bool on = Lit && Powered && ( On is not null || OnGlass is not null );
		foreach ( var part in Parts ) if ( part.IsValid() ) part.Show( fallen ? null : Broken ? MapLook.Broken : on ? MapLook.On : MapLook.Off );
		Set( Body, fallen ? null : Broken ? Wreck : on ? On : Off );
		Set( Glass, fallen ? null : Broken ? WreckGlass : on ? OnGlass : OffGlass );

		bool shine = Powered && !Broken;
		if ( shine == shining ) return;
		shining = shine;
		if ( Lights.Count == 0 || Scene.GetAllComponents<MgsvMapEnvironment>().FirstOrDefault() is not { } environment ) return;
		for ( int i = 0; i < Lights.Count; i++ ) environment.Share( Lights[i], ( shine ? 1f : -1f ) * ( i < LightShares.Count ? LightShares[i] : 1f ) );
	}

	static void Set( ModelRenderer renderer, Model model )
	{
		if ( !renderer.IsValid() ) return;
		if ( model is not null ) renderer.Model = model;
		renderer.Enabled = model is not null;
	}

	bool IPressable.CanPress( IPressable.Event e ) => IsSwitch && !Broken;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !IsSwitch || Broken || MgsvMapState.Of( Scene ) is not { } state ) return false;
		MgsvMapSounds.Play( MgsvMapSounds.GameOf( Scene ), MapSounds.Switch, WorldTransform.PointToWorld( Bounds.Center ), 15f );
		state.Press( Index );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> !IsSwitch || Broken ? null
			: Opens.IsValid() ? new IPressable.Tooltip( Opens.Side != 0 ? "Close the gate" : "Open the gate", "power_settings_new", "Gate switch" )
			: new IPressable.Tooltip( Powered ? "Switch the lamps off" : "Switch the lamps on", "power_settings_new", "Power switch" );
}
