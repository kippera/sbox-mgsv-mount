using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace FoxEngine.Npc;

/// <summary>What a wanderer is about: wandering, going to look at something it noticed, or going for someone it has seen.</summary>
public enum WandererMood { Calm, Curious, Hunting }

/// <summary>
/// One of Metal Gear Survive's wanderers, or a creature that walks (stage 3b). It shambles about near where it was put,
/// sees by the game's own wanderer cones (Survive's "zombie" sight set: 7, 14 and 31.5 m, no far cone) with a notice
/// meter, and hears footsteps and gunshots by the game's hearing ranges. Something half-seen or heard turns it and
/// sends it shambling over to stand and sway at the spot, until it loses interest and wanders again. Someone seen
/// properly it goes for at its run (the Dasher sprints) and attacks, each kind in its own way (stage 3c, see the Combat
/// part); losing them, it goes to where they were. A sentinel (the Siren camera) flies (<see cref="SurviveFlyer"/>): it
/// patrols about where it was put, follows whoever it has seen at a distance, watching them, and raises the alarm. The Mimic waits buried as a lure, grabs from under the floor whoever steps close, and
/// comes out (the Burrow part). One sent out of a wormhole falls from it first (the Fall part).
/// It has the game's life and weak points and dies when its life runs out (the Damage part); a buried Mimic comes out
/// for a hit instead, and a Bomber blows up when hurt.
/// How fast it walks, runs and turns, what kind it is and how it attacks come from its <see cref="WandererProfile"/>.
/// </summary>
[Title( "Survive Wanderer" ), Category( "Metal Gear Survive" ), Icon( "visibility" )]
public sealed partial class SurviveWanderer : BaseNpc
{
	/// <summary>The motion set whose <see cref="WandererProfile"/> it acts by ("ssd_wanderer", "ssd_dasher" ...).</summary>
	[Property] public string ProfileSet { get; set; } = "ssd_wanderer";

	/// <summary>Wandering and going to look, inches per second.</summary>
	[Property, Group( "Movement" )] public float WalkSpeed { get; set; } = 21f;

	/// <summary>Going for someone it has seen, and hurrying to where it lost them.</summary>
	[Property, Group( "Movement" )] public float RunSpeed { get; set; } = 99f;

	/// <summary>How fast it turns on the spot, degrees per second.</summary>
	[Property, Group( "Movement" )] public float TurnRate { get; set; } = 120f;

	/// <summary>How far from where it was put it wanders, inches; 0 stays put.</summary>
	[Property, Group( "Movement" )] public float WanderRadius { get; set; } = 236f;

	/// <summary>How close it comes to whoever it goes for with attacks off (mgsv_ai_attack 0): it stands facing them.</summary>
	[Property, Group( "Movement" )] public float StopDistance { get; set; } = 59f;

	SurviveFlyer flyer;

	/// <summary>True for one that flies (the Siren camera, <see cref="SurviveFlyer"/>): it moves and turns by its flyer, never on the navigation mesh.</summary>
	internal bool Flies => ( flyer ??= GetComponent<SurviveFlyer>() ).IsValid() && flyer.Steers;

	/// <summary>The jointed version of its model, left in its place when it dies.</summary>
	[Property] public CharacterRagdollSwitch Ragdoll { get; set; }

	/// <summary>Which of a level's creatures it is (<see cref="MgsvMapCreatures"/>); -1 for any other.</summary>
	[Sync( SyncFlags.FromHost )] public int MapPlace { get; set; } = -1;

	/// <summary>What it is about. Synced: every client picks its animation from it.</summary>
	[Sync( SyncFlags.FromHost )] public WandererMood Mood { get; set; }

	/// <summary>Standing and swaying where it came to look. Synced for the animation.</summary>
	[Sync( SyncFlags.FromHost )] public bool Checking { get; set; }

	WandererProfile profile;

	/// <summary>Its profile (the wanderer's when the set has none).</summary>
	public WandererProfile Profile => profile ??= WandererProfiles.Find( ProfileSet ) ?? WandererProfiles.All[0];

	/// <summary>Where it was put, and which way it faced: it wanders around there.</summary>
	public Vector3 Home { get; private set; }
	public Rotation HomeRotation { get; private set; }

	/// <summary>The spot it means to look at, and whether to hurry (a gunshot, or where it lost whoever it went for).</summary>
	internal Vector3? InterestPoint { get; private set; }
	internal bool InterestUrgent { get; private set; }

	/// <summary>Who it goes for (while <see cref="Mood"/> is Hunting).</summary>
	internal GameObject Quarry { get; private set; }

	protected override void SetupRelationships()
	{
		SetRelationship( Factions.Player, Disposition.Hostile );
		SetRelationship( Factions.Ally, Disposition.Hostile );
	}

	protected override void OnStart()
	{
		FoxPerception.EnsureNavMesh( Scene );
		Home = Fall != WandererFall.None ? fallTo : WorldPosition;
		HomeRotation = WorldRotation;
		// A crowd of them spawned together shouldn't all look on the same frame
		nextScan = Game.Random.Float( 0f, ScanInterval );
		StartBuried();
		SurviveEffects.Preload( ProfileSet );
		ApplyVitals();
		base.OnStart();
	}

	protected override BaseSchedule SelectSchedule()
	{
		// Buried, or on the way in or out (or down from a wormhole): it stays where it is
		if ( Burrow != BurrowState.Out || Fall != WandererFall.None ) return GetSchedule<WandererBurrowSchedule>();

		if ( Mood == WandererMood.Hunting && Quarry.IsValid() )
		{
			if ( Profile.Kind == WandererKind.Sentinel )
			{
				var watch = GetSchedule<WandererWatchSchedule>();
				watch.Target = Quarry;
				return watch;
			}
			var pursue = GetSchedule<WandererPursueSchedule>();
			pursue.Target = Quarry;
			return pursue;
		}

		if ( InterestPoint is { } point )
		{
			var investigate = GetSchedule<WandererInvestigateSchedule>();
			investigate.Point = point;
			investigate.Urgent = InterestUrgent;
			return investigate;
		}

		return GetSchedule<WandererIdleSchedule>();
	}

	/// <summary>Something at <paramref name="point"/>: turn to it, shamble (or hurry) over, stand there a while.</summary>
	internal void Investigate( Vector3 point, bool urgent )
	{
		if ( Mood == WandererMood.Hunting ) return;
		Emerge( point );
		bool moved = InterestPoint is not { } old || old.Distance( point ) > 3f * SoldierSettings.Metre;
		InterestPoint = point;
		InterestUrgent |= urgent;
		Mood = WandererMood.Curious;
		if ( moved || ActiveSchedule is not WandererInvestigateSchedule ) EndCurrentSchedule();
	}

	/// <summary>It has seen <paramref name="target"/>: it goes for them.</summary>
	internal void Hunt( GameObject target )
	{
		Emerge( target.WorldPosition );
		bool changed = Mood != WandererMood.Hunting || Quarry != target;
		Mood = WandererMood.Hunting;
		Quarry = target;
		InterestPoint = null;
		Checking = false;
		if ( changed ) EndCurrentSchedule();
	}

	/// <summary>It lost whoever it went for: it hurries to where they were.</summary>
	internal void LoseQuarry( Vector3 lastKnown )
	{
		Quarry = null;
		Mood = WandererMood.Curious;
		InterestPoint = lastKnown;
		InterestUrgent = true;
		EndCurrentSchedule();
	}

	/// <summary>Nothing more there: calm again, back to wandering.</summary>
	internal void LoseInterest()
	{
		InterestPoint = null;
		InterestUrgent = false;
		Checking = false;
		if ( Mood == WandererMood.Curious ) Mood = WandererMood.Calm;
		NoticeMeter = MathF.Min( NoticeMeter, NoticeThreshold * 0.5f );
	}

	/// <summary>A point on the navigation mesh to wander to: 3 m or more away, within <see cref="WanderRadius"/> of home; null when none is found.</summary>
	internal Vector3? PickWanderPoint()
	{
		if ( WanderRadius <= 0 ) return null;
		float near = MathF.Min( 3f * SoldierSettings.Metre, WanderRadius * 0.5f );
		for ( int i = 0; i < 4; i++ )
		{
			if ( Scene.NavMesh.GetRandomPoint( Home, WanderRadius ) is not Vector3 point ) continue;
			if ( point.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) >= near ) return point;
		}
		return null;
	}

	/// <summary>Turns the body toward <paramref name="point"/> at <see cref="TurnRate"/>; true once facing it.</summary>
	internal bool TurnToward( Vector3 point, float within = 8f )
	{
		// A flyer (the Siren camera) turns as it flies: it is asked to face the point
		if ( Flies ) return flyer.Face( point, within );
		var flat = ( point - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared < 1f ) return true;
		var want = Rotation.LookAt( flat.Normal, Vector3.Up );
		float angle = WorldRotation.Distance( want );
		if ( angle <= within ) return true;
		WorldRotation = Rotation.Slerp( WorldRotation, want, MathF.Min( 1f, TurnRate * Time.Delta / angle ) );
		return false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateFall();
		UpdateHull();
		ApplySac();
		Animate();
		UpdateSightLine();
		UpdateStruggle();
		if ( SoldierSettings.Debug ) DrawDebug();
	}

	FoxEffect sightLine;

	/// <summary>
	/// The Siren camera's red sight line while it watches someone (every machine, from the synced <see cref="Watching"/>
	/// and <see cref="WatchTarget"/>): the game's laser-sight effect from its eye to the target's aim point, its length
	/// (the effect's "Range" input, metres) the distance between them.
	/// </summary>
	void UpdateSightLine()
	{
		var target = WatchTarget;
		bool want = Watching && target.IsValid() && Profile.Kind == WandererKind.Sentinel && Health > 0 && FoxEffectSettings.Enabled;
		if ( !want )
		{
			if ( sightLine.IsValid() ) sightLine.Stop();
			sightLine = null;
			return;
		}
		var eye = EyePosition;
		var toward = CalculateAimPoint( target ) - eye;
		if ( toward.LengthSquared < 1f ) return;
		var aim = Rotation.LookAt( toward.Normal );
		if ( !sightLine.IsValid() )
		{
			sightLine = SurviveEffects.Play( SurviveEffects.SightLine, eye, aim, looping: true, parent: GameObject );
			if ( !sightLine.IsValid() ) return;
			sightLine.FollowOrigin = true;
		}
		// Both of the effect's "Range" inputs (the line's length, its Y; the end flare's distance, its Z) take this
		sightLine.Inputs["Range"] = new System.Numerics.Vector4( toward.Length / SoldierSettings.Metre );
		sightLine.MoveTo( eye, aim );
	}

	// Animation: the baked clips by name (the game has no notice clip for wanderers: they just turn). An attack's
	// one-shot plays over the rest until it ends; a grab's hold loops while it holds on
	float smoothedSpeed;

	/// <summary>Host: setting off.</summary>
	NpcStride stride;

	/// <summary>Every machine: how long the blow being played lasts as an attack; its clip may run on, into the next step.</summary>
	float blowSeconds;
	TimeSince sinceBlow;
	int playedSerial;
	string oneShot;
	bool oneShotStarted;

	void Animate()
	{
		if ( !Renderer.IsValid() ) return;
		float speed = Animation.IsValid() ? Animation.MoveVelocity.WithZ( 0 ).Length : 0f;
		smoothedSpeed = smoothedSpeed.LerpTo( stride.Pace( speed ), MathF.Min( 1f, Time.Delta * 20f ) );
		Renderer.Sequence.PlaybackRate = 1f;
		if ( AnimateBurrow() || AnimateFall() ) return;

		if ( ActionSerial != playedSerial )
		{
			playedSerial = ActionSerial;
			oneShot = Action;
			oneShotStarted = false;
			blowSeconds = Profile.Attacks.Find( a => a.Role == Action )?.Seconds ?? float.MaxValue;
			sinceBlow = 0;
		}
		if ( Holding && HasSequence( MotionRoles.GrabHold ) )
		{
			oneShot = null;
			Play( MotionRoles.GrabHold, looping: true, restart: false );
			return;
		}
		if ( oneShot is not null )
		{
			if ( !oneShotStarted ) { oneShotStarted = true; Play( oneShot, looping: false, restart: true ); }
			// Over and on its way again: it walks, rather than slide through the rest of the clip
			bool walking = sinceBlow > blowSeconds && smoothedSpeed > 15f;
			if ( Renderer.Sequence.Name == oneShot && !Renderer.Sequence.IsFinished && !walking ) return;
			oneShot = null;
		}

		string motion;
		if ( RunSpeed > WalkSpeed * 1.2f && smoothedSpeed > ( WalkSpeed + RunSpeed ) * 0.5f ) motion = MotionRoles.Run;
		else if ( smoothedSpeed > MathF.Min( 5f, WalkSpeed * 0.3f ) && WalkSpeed > 0 ) motion = MotionRoles.Walk;
		else if ( ( Watching || Flies ) && HasSequence( MotionRoles.Fly ) ) motion = MotionRoles.Fly;
		else if ( Checking ) motion = MotionRoles.Check;
		else motion = MotionRoles.Idle;
		Play( motion, looping: true, restart: false );
		// Its steps as quick as it goes
		float pace = motion == MotionRoles.Run ? RunSpeed : motion == MotionRoles.Walk ? WalkSpeed : 0f;
		if ( pace > 1f ) Renderer.Sequence.PlaybackRate = Math.Clamp( smoothedSpeed / pace, 0.5f, 1.6f );
	}

	void Play( string motion, bool looping, bool restart )
	{
		if ( Renderer.UseAnimGraph ) Renderer.UseAnimGraph = false;
		if ( !HasSequence( motion ) ) motion = MotionRoles.Idle;
		if ( !restart && Renderer.Sequence.Name == motion ) return;
		Renderer.Sequence.Name = motion;
		Renderer.Sequence.Looping = looping;
		if ( restart ) Renderer.Sequence.Time = 0;
	}

	HashSet<string> sequences;

	bool HasSequence( string name )
	{
		if ( sequences is null )
		{
			sequences = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			if ( Renderer.Model is { } model )
				for ( int i = 0; i < model.AnimationCount; i++ ) sequences.Add( model.GetAnimationName( i ) );
		}
		return sequences.Contains( name );
	}

	void DrawDebug()
	{
		string fight = attack is not null ? $"\n{attack.Name}{( Holding ? " (holding)" : "" )} {(float)sinceAttack:0.0}s"
			: lastAttack is not null && WandererSettings.Attack ? $"\nlast {lastAttack}" : "";
		var burrow = Burrow != BurrowState.Out ? $" ({Burrow.ToString().ToLowerInvariant()})" : Fall != WandererFall.None ? $" ({Fall.ToString().ToLowerInvariant()})" : "";
		var text = $"{Mood}{burrow}{( Checking ? " (looking)" : "" )}{( Watching ? " (watching)" : "" )}\nnotice {NoticeMeter:0.00}  {LastBand}{fight}";
		DebugOverlay.Text( WorldPosition + Vector3.Up * 84f, text, 14f, TextFlag.Center, Color.White, 0f, false );
		if ( InterestPoint is { } point ) DebugOverlay.Sphere( new Sphere( point, 12f ), InterestUrgent ? Color.Red : Color.Yellow, 0f, default, false );
	}
}
