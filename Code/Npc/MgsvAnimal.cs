using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace FoxEngine.Npc;

/// <summary>What an animal is doing, broadly (synced, for the debug overlay and the sounds' gait).</summary>
public enum AnimalState { Calm, Fleeing, Hunting, Following, Flying }

/// <summary>
/// One of The Phantom Pain's animals as an NPC, acting by its kind (<see cref="AnimalProfile"/>, by motion set):
/// <list type="bullet">
/// <item>Grazers (goats, sheep, zebras, donkeys, horses) rest, fidget, graze and wander about where they were put (the
/// game's locator radius), watch whoever comes near, and bolt (startled first, when they have the clip) from gunfire,
/// from players and soldiers who come too close or are seen for long, and from a hit.</item>
/// <item>Critters (rats) scurry about a few metres and bolt from anything close.</item>
/// <item>Predators (wolves, jackals, wild dogs, bears) roam and sniff about, notice a player (or the player's side),
/// threaten (the bear rears up), then chase and attack with their own attack clips: a wolf's lunge that lands holds on
/// and mauls, the bear swipes and charges. A gunshot draws them to look; a hit turns them on whoever did it; badly
/// hurt, a wolf runs.</item>
/// <item>Birds (ravens, eagles, vultures, storks) perch and fidget, take off when someone comes close or a shot goes
/// off, circle their zone (the game's flying zone: 50 m across, 10 m up) and come back down where they were (the
/// Flight part).</item>
/// <item>D-Dog and the puppy follow the nearest player, sniff about when they stop, bark at enemy soldiers in sight,
/// and D-Dog goes for a soldier that hurts it.</item>
/// </list>
/// Every one walks and runs at its clips' own pace (<see cref="AnimalPaces"/>), plays its own fidgets, grazing, hits and
/// attacks (the Motion part), sounds its feet and rattle as SoundTppAnimal.lua sets them up and its clips' own sounds,
/// takes the soldiers' damage scale against its life and dies into its ragdoll (the Damage part).
/// </summary>
[Title( "MGSV Animal" ), Category( "MGSV" ), Icon( "pets" )]
public sealed partial class MgsvAnimal : BaseNpc
{
	/// <summary>The motion set whose <see cref="AnimalProfile"/> it acts by ("tpp_goat", "tpp_dog" ...).</summary>
	[Property] public string ProfileSet { get; set; } = "tpp_goat";

	/// <summary>The jointed version of its model, left in its place when it dies.</summary>
	[Property] public CharacterRagdollSwitch Ragdoll { get; set; }

	/// <summary>What it is doing. Synced: the debug overlay and the feet's gait read it.</summary>
	[Sync( SyncFlags.FromHost )] public AnimalState State { get; set; }

	/// <summary>Which of a level's animals it is (<see cref="MgsvMapAnimals"/>); -1 for any other.</summary>
	[Sync( SyncFlags.FromHost )] public int MapPlace { get; set; } = -1;

	/// <summary>Host: metres it roams from where it was put, when a level says so; else its profile's.</summary>
	public float RoamRadius { get => roamRadius ?? Profile.RoamRadius; set => roamRadius = value; }
	float? roamRadius;

	/// <summary>Host: the middle of where a level has a bird fly, and metres up and down from it; null: over where it was put.</summary>
	public Vector3? Zone { get; set; }
	public float ZoneHeight { get; set; }

	/// <summary>Host: a bird that never comes down, high over the land.</summary>
	public bool Aloft { get; set; }

	AnimalProfile profile;

	/// <summary>Its profile (a goat's when the set has none).</summary>
	public AnimalProfile Profile => profile ??= AnimalProfiles.Find( ProfileSet ) ?? AnimalProfiles.Find( "tpp_goat" );

	/// <summary>Where it was put: it roams about there, and a bird comes back down there.</summary>
	public Vector3 Home { get; private set; }

	static float Metre => SoldierSettings.Metre;

	/// <summary>Walking and running speeds, inches a second: its clips' own pace, else its profile's.</summary>
	public float WalkSpeed { get; private set; }
	public float RunSpeed { get; private set; }

	protected override void SetupRelationships()
	{
		if ( Profile.Kind == AnimalKind.Companion )
		{
			SetRelationship( Factions.Player, Disposition.Friendly );
			SetRelationship( Factions.Ally, Disposition.Friendly );
			SetRelationship( Factions.Enemy, Disposition.Hostile );
		}
		else if ( Profile.Kind == AnimalKind.Predator )
		{
			SetRelationship( Factions.Player, Disposition.Hostile );
			SetRelationship( Factions.Ally, Disposition.Hostile );
		}
	}

	protected override void OnStart()
	{
		Home = WorldPosition;
		var paces = Renderer.IsValid() ? AnimalPaces.Of( Renderer.Model ) : null;
		WalkSpeed = Pace( paces, MotionRoles.Walk, Profile.Walk );
		RunSpeed = Pace( paces, MotionRoles.Run, Profile.Run );
		if ( Profile.Kind == AnimalKind.Companion ) RunSpeed = MathF.Max( RunSpeed, Profile.Run * Metre );
		if ( !Flies ) FoxPerception.EnsureNavMesh( Scene );
		nextScan = Game.Random.Float( 0f, ScanInterval );
		MgsvEffects.AllowBroadcast( HitEffects );
		MgsvEffects.Preload( new[] { HitEffectName } );
		base.OnStart();
		if ( !IsProxy ) Health = MaxHealth = Profile.Life;
	}

	/// <summary>A clip's ground speed (inches a second) when it travels, else the profile's (metres a second).</summary>
	static float Pace( Dictionary<string, AnimalPaces.Pace> paces, string role, float fallback )
	{
		if ( paces is not null && paces.TryGetValue( role, out var pace ) && pace.Speed > 0.15f * Metre ) return pace.Speed;
		return fallback * Metre;
	}

	/// <summary>Its one schedule: everything it does is <see cref="Behave"/>, run every frame on the host.</summary>
	protected override BaseSchedule SelectSchedule() => GetSchedule<AnimalSchedule>();

	protected override void OnUpdate()
	{
		base.OnUpdate();
		Animate();
		Sounds();
		if ( SoldierSettings.Debug ) DrawDebug();
	}

	/// <summary>Host, every frame (from its schedule): what it does now.</summary>
	internal void Behave()
	{
		if ( Health <= 0 ) return;
		switch ( Profile.Kind )
		{
			case AnimalKind.Bird: Fly(); return;
			case AnimalKind.Companion when State is not AnimalState.Hunting: Follow(); break;
			default:
				switch ( State )
				{
					case AnimalState.Fleeing: Fleeing(); break;
					case AnimalState.Hunting: Hunting(); break;
					default: Calm(); break;
				}
				break;
		}
		FaceMovement();
	}

	// Calm: a short routine of rests, fidgets, grazing and walks about home, picked one after another

	/// <summary>One step of a routine: a clip held (a loop, for a while) or played once (for its length), or a walk (at <paramref name="Pace"/> of its walk).</summary>
	readonly record struct Step( string Role, bool Loop, float Seconds, Vector3? WalkTo = null, float Pace = 1f );

	readonly Queue<Step> routine = new();
	Step? step;
	TimeUntil stepEnds;
	TimeSince sinceStep;

	/// <summary>Something it noticed and goes to look at (a predator, at a gunshot), and where it last saw who it went for.</summary>
	Vector3? interest;

	void Calm()
	{
		if ( State != AnimalState.Calm && State != AnimalState.Following ) State = AnimalState.Calm;
		if ( Feeding() ) return;
		if ( Wary() ) return;
		if ( RunStep() ) return;
		if ( interest is { } point )
		{
			interest = null;
			routine.Enqueue( new Step( null, false, 30f, point ) );
			routine.Enqueue( new Step( MotionRoles.Idle, true, Game.Random.Float( 3f, 6f ) ) );
			return;
		}
		PickRoutine( Profile.Kind == AnimalKind.Companion ? 0f : RoamRadius );
	}

	/// <summary>Queues what it does next: rest, fidget, graze (sniff, for a dog) or walk somewhere within <paramref name="roam"/> metres of home.</summary>
	void PickRoutine( float roam )
	{
		float roll = Game.Random.Float( 0f, 1f );
		bool grazer = Profile.Kind == AnimalKind.Grazer;
		float graze = grazer ? 0.4f : Profile.Kind == AnimalKind.Critter ? 0f : 0.2f;
		float wander = roam > 0 ? ( Profile.Kind == AnimalKind.Predator || Profile.Kind == AnimalKind.Critter ? 0.45f : 0.25f ) : 0f;
		if ( roll < wander && PickWanderPoint( roam ) is { } point )
		{
			routine.Enqueue( new Step( null, false, 40f, point ) );
			return;
		}
		roll = Game.Random.Float( 0f, 1f );
		if ( roll < graze && HasClip( AnimalRoles.Graze ) )
		{
			if ( HasClip( AnimalRoles.GrazeStart ) ) routine.Enqueue( new Step( AnimalRoles.GrazeStart, false, 0f ) );
			routine.Enqueue( new Step( AnimalRoles.Graze, true, Game.Random.Float( 6f, 14f ) ) );
			if ( HasClip( AnimalRoles.GrazeEnd ) ) routine.Enqueue( new Step( AnimalRoles.GrazeEnd, false, 0f ) );
			return;
		}
		if ( roll < graze + 0.3f && PickFidget() is { } fidget )
		{
			routine.Enqueue( new Step( fidget, false, 0f ) );
			return;
		}
		routine.Enqueue( new Step( MotionRoles.Idle, true, Game.Random.Float( 3f, 8f ) ) );
	}

	string PickFidget()
	{
		bool one = HasClip( AnimalRoles.Fidget ), two = HasClip( AnimalRoles.Fidget2 );
		if ( one && two ) return Game.Random.Float( 0f, 1f ) < 0.5f ? AnimalRoles.Fidget : AnimalRoles.Fidget2;
		return one ? AnimalRoles.Fidget : two ? AnimalRoles.Fidget2 : null;
	}

	/// <summary>Runs the routine's current step; false when there is none left.</summary>
	bool RunStep()
	{
		if ( step is { } current )
		{
			if ( current.WalkTo is { } to )
			{
				bool there = WorldPosition.WithZ( 0 ).Distance( to.WithZ( 0 ) ) < 24f;
				bool failed = sinceStep > 0.5f && Movement?.Status == Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Failed;
				if ( !there && !failed && stepEnds > 0 ) return true;
				Movement?.Stop();
			}
			else if ( stepEnds > 0 ) return true;
			step = null;
		}
		if ( !routine.TryDequeue( out var next ) ) { Hold( MotionRoles.Idle ); return false; }
		step = next;
		sinceStep = 0;
		if ( next.WalkTo is { } point )
		{
			Hold( MotionRoles.Idle );
			Movement?.MoveTo( point, 16f, WalkSpeed * next.Pace );
			stepEnds = next.Seconds;
		}
		else if ( next.Loop ) { Hold( next.Role ); stepEnds = next.Seconds; }
		else stepEnds = PlayOnce( next.Role );
		return true;
	}

	/// <summary>Drops the routine (something came up).</summary>
	void ClearRoutine()
	{
		routine.Clear();
		step = null;
	}

	/// <summary>A point on the navigation mesh 3 m or more away, within <paramref name="radius"/> metres of home; null when none.</summary>
	Vector3? PickWanderPoint( float radius )
	{
		float inches = radius * Metre;
		if ( inches <= 0 ) return null;
		float near = MathF.Min( 3f * Metre, inches * 0.5f );
		for ( int i = 0; i < 4; i++ )
		{
			if ( Scene.NavMesh.GetRandomPoint( Home, inches ) is not Vector3 point ) continue;
			if ( point.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) >= near ) return point;
		}
		return null;
	}

	// Fleeing: away from what scared it, at its run, for a while

	Vector3 fleeFrom;
	TimeUntil fleeEnds;
	TimeSince sinceFleePath;

	/// <summary>Host: it bolts from <paramref name="from"/> (startled first when it was standing and has the clip).</summary>
	internal void Flee( Vector3 from )
	{
		if ( Profile.Kind is AnimalKind.Bird ) { Disturb( from ); return; }
		lure = null;
		// Spooked off a bait, it keeps away a little before it comes back
		if ( nextBaitCheck < 6f ) nextBaitCheck = 6f;
		bool fresh = State != AnimalState.Fleeing;
		fleeFrom = from;
		fleeEnds = Profile.FleeTime;
		State = AnimalState.Fleeing;
		ClearRoutine();
		if ( fresh && Speed < 20f && HasClip( AnimalRoles.Startle ) ) startleEnds = PlayOnce( AnimalRoles.Startle ) * 0.5f;
		else startleEnds = 0;
		PickFleePath();
	}

	TimeUntil startleEnds;

	void PickFleePath()
	{
		sinceFleePath = 0;
		var away = ( WorldPosition - fleeFrom ).WithZ( 0 );
		away = away.LengthSquared > 1f ? away.Normal : Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward;
		for ( int i = 0; i < 7; i++ )
		{
			float angle = ( i + 1 ) / 2 * 30f * ( i % 2 == 0 ? 1f : -1f ) + Game.Random.Float( -10f, 10f );
			var point = WorldPosition + Rotation.FromYaw( angle ) * away * Profile.FleeDistance * Metre;
			if ( Movement?.ProjectPoint( point ) is not { } snapped ) continue;
			Movement?.MoveTo( snapped, 30f, RunSpeed );
			return;
		}
	}

	void Fleeing()
	{
		if ( startleEnds > 0 ) { Movement?.Stop(); return; }
		bool stuck = sinceFleePath > 0.5f && ( Movement?.Status == Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Failed || Speed < 5f );
		if ( stuck && fleeEnds > 0 ) PickFleePath();
		if ( fleeEnds > 0 ) return;
		// Still close to what it ran from: on, again (not with a bait to go to, unless it was hurt)
		bool baited = Lurable && MgsvSupportItem.BaitNear( Scene, WorldPosition, except: failedLure ) is not null;
		if ( !baited && Nearest( out var near ) is { } who && near < Profile.Alarm * 2f * Metre ) { Flee( who.WorldPosition ); return; }
		Movement?.Stop();
		State = AnimalState.Calm;
		ClearRoutine();
		routine.Enqueue( new Step( MotionRoles.Idle, true, Game.Random.Float( 2f, 5f ) ) );
	}

	// Seeing and hearing: who is near, how long it has been watching them, gunshots

	const float ScanInterval = 0.25f;
	TimeUntil nextScan;
	Stimulus heardStimulus;

	/// <summary>How sure it is someone is there, 0 to 1: at 1 a grazer bolts, a predator goes for them, a bird takes off.</summary>
	float notice;
	GameObject watched;

	protected override void Think()
	{
		if ( nextScan <= 0 && Health > 0 )
		{
			float dt = ScanInterval - nextScan;
			nextScan = ScanInterval;
			Look( MathF.Min( dt, 0.6f ) );
			Listen();
			SeekBait();
		}
		base.Think();
	}

	/// <summary>The people it reacts to: players and other NPCs (soldiers, wanderers; not other animals), alive.</summary>
	readonly List<GameObject> people = new();

	void Gather()
	{
		people.Clear();
		if ( NpcConVars.NoTarget ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( player.GameObject.IsValid() && IsLiveTarget( player.GameObject ) ) people.Add( player.GameObject );
		if ( Profile.Kind == AnimalKind.Predator ) return; // it goes only for its prey (players and their side)
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc != this && npc is not MgsvAnimal && npc.Health > 0 && npc.GameObject.IsValid() ) people.Add( npc.GameObject );
	}

	/// <summary>The nearest person it reacts to and how far (inches); null when none.</summary>
	GameObject Nearest( out float distance )
	{
		Gather();
		GameObject best = null;
		distance = float.MaxValue;
		foreach ( var who in people )
		{
			float d = who.WorldPosition.Distance( WorldPosition );
			if ( d < distance ) { distance = d; best = who; }
		}
		return best;
	}

	void Look( float dt )
	{
		if ( Profile.Kind == AnimalKind.Companion ) { LookForEnemies(); return; }
		// Feeding at a bait: nobody coming near or seen moves it
		if ( Fixated && State != AnimalState.Hunting ) { notice = 0; watched = null; return; }
		Gather();
		if ( Profile.Kind == AnimalKind.Predator )
		{
			people.RemoveAll( who => GetDisposition( who ) != Disposition.Hostile );
			if ( Health < MaxHealth * 0.25f && Profile.Run > 7.5f && State != AnimalState.Fleeing && people.Count > 0 && Profile.Life < 2000 )
			{
				// Badly hurt, a dog runs (the bear fights on)
				Flee( people[0].WorldPosition );
				return;
			}
			// Running hurt, it doesn't turn back on whoever it sees
			if ( State == AnimalState.Fleeing ) return;
		}
		if ( State == AnimalState.Hunting ) { KeepTrack(); return; }

		GameObject best = null;
		float bestRate = 0;
		foreach ( var who in people )
		{
			var to = who.WorldPosition - WorldPosition;
			float distance = to.Length;
			float visibility = who.GetComponent<PlayerController>() is { } player ? FoxPerception.Visibility( player ) : 1f;
			// Close enough it knows at once, seen or heard, whichever way it faces
			if ( distance < Profile.Alarm * Metre * MathF.Max( visibility, 0.6f ) ) { React( who, at: true ); return; }
			float sight = Profile.Sight * Metre * visibility;
			if ( distance > sight ) continue;
			float off = SurviveDamage.AngleTo( WorldPosition, WorldRotation.Forward, who.WorldPosition );
			if ( off > 110f ) continue;
			if ( !FoxPerception.CanSee( this, EyePosition, BaseNpc.CalculateEyePosition( who ), who ) ) continue;
			float rate = 0.35f + 1.6f * ( 1f - distance / sight );
			if ( rate > bestRate ) { bestRate = rate; best = who; }
		}

		if ( best is null )
		{
			notice = MathF.Max( 0f, notice - 0.2f * dt );
			if ( notice <= 0 ) watched = null;
			return;
		}
		watched = best;
		notice = MathF.Min( 1f, notice + bestRate * dt * ( Profile.Kind == AnimalKind.Predator ? 1.5f : 1f ) );
		if ( notice >= 1f ) React( best, at: false );
	}

	/// <summary>Someone it has made out (or who came too close): a predator goes for them, anything else runs (a bird takes off).</summary>
	void React( GameObject who, bool at )
	{
		notice = 1f;
		watched = who;
		if ( Profile.Kind == AnimalKind.Predator ) Hunt( who, threaten: !at );
		else if ( State != AnimalState.Fleeing || at ) Flee( who.WorldPosition );
	}

	/// <summary>
	/// Calm and half-aware of someone: a grazer stops what it is doing and watches them; true while it does (the routine
	/// waits).
	/// </summary>
	bool Wary()
	{
		if ( notice < 0.3f || !watched.IsValid() || Profile.Kind is AnimalKind.Companion ) return false;
		if ( step is { WalkTo: not null } ) Movement?.Stop();
		ClearRoutine();
		Hold( MotionRoles.Idle );
		TurnToward( watched.WorldPosition );
		return true;
	}

	/// <summary>Gunshots and the like (the engine's stimulus bus; sandbox weapons put their shots on it).</summary>
	void Listen()
	{
		if ( Senses?.Disturbance is not { } stimulus || stimulus == heardStimulus ) return;
		heardStimulus = stimulus;
		bool gunshot = stimulus.Kind == StimulusKinds.Gunshot;
		// Feeding, it hears nothing but a gunshot (and a predator not even that: it eats on)
		if ( Fixated && ( !gunshot || Profile.Kind == AnimalKind.Predator ) ) return;
		float range = ( gunshot ? Profile.Gunshot : Profile.Alarm * 2f ) * Metre;
		if ( range <= 0 || stimulus.Position.Distance( WorldPosition ) > range ) return;
		switch ( Profile.Kind )
		{
			case AnimalKind.Predator:
				if ( State == AnimalState.Calm ) { ClearRoutine(); Movement?.Stop(); interest = stimulus.Position; }
				break;
			case AnimalKind.Companion:
				break;
			default:
				Flee( stimulus.Position );
				break;
		}
	}

	/// <summary>How fast it is moving over the ground (inches a second).</summary>
	float Speed => Flies ? flightSpeed : Animation.IsValid() ? Animation.MoveVelocity.WithZ( 0 ).Length : 0f;

	/// <summary>Turns the body toward <paramref name="point"/> at its turn rate; true once facing it.</summary>
	internal bool TurnToward( Vector3 point, float within = 8f )
	{
		var flat = ( point - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared < 1f ) return true;
		var want = Rotation.LookAt( flat.Normal, Vector3.Up );
		float angle = WorldRotation.Distance( want );
		if ( angle <= within ) return true;
		WorldRotation = Rotation.Slerp( WorldRotation, want, MathF.Min( 1f, Profile.TurnRate * Time.Delta / angle ) );
		return false;
	}

	/// <summary>The engine turns the body into its path only above 20 in/s: a rat or a slow walker turns itself.</summary>
	void FaceMovement()
	{
		if ( Flies || !Animation.IsValid() ) return;
		var velocity = Animation.MoveVelocity.WithZ( 0 );
		if ( velocity.Length > 3f ) TurnToward( WorldPosition + velocity, 2f );
	}

	void DrawDebug()
	{
		var text = $"{State}{( step is { } s ? $" {s.Role ?? "walk"}" : "" )}{( attackName is not null ? $" {attackName}" : "" )}\nnotice {notice:0.00}  {Health:0}/{MaxHealth:0}";
		DebugOverlay.Text( WorldPosition + Vector3.Up * MathF.Max( EyeHeight + 16f, 24f ), text, 14f, TextFlag.Center, Color.White, 0f, false );
	}
}
