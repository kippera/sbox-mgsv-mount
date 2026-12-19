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
/// properly it goes for at its run (the Dasher sprints) and stands facing a step away; losing them, it goes to where
/// they were. It doesn't attack yet (stage 3c), and the first hit drops it as a ragdoll (3d brings reactions).
/// How fast it walks, runs and turns, and what kind it is, come from its <see cref="WandererProfile"/>.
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

	/// <summary>How close it comes to whoever it goes for (no attack yet: it stands facing them).</summary>
	[Property, Group( "Movement" )] public float StopDistance { get; set; } = 59f;

	/// <summary>The jointed version of its model, dropped in its place when it is hit.</summary>
	[Property] public CharacterRagdollSwitch Ragdoll { get; set; }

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
		Home = WorldPosition;
		HomeRotation = WorldRotation;
		// A crowd of them spawned together shouldn't all look on the same frame
		nextScan = Game.Random.Float( 0f, ScanInterval );
		base.OnStart();
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( Mood == WandererMood.Hunting && Quarry.IsValid() )
		{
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
		bool moved = InterestPoint is not { } old || old.Distance( point ) > 3f * SoldierSettings.Metre;
		InterestPoint = point;
		InterestUrgent |= urgent;
		Mood = WandererMood.Curious;
		if ( moved || ActiveSchedule is not WandererInvestigateSchedule ) EndCurrentSchedule();
	}

	/// <summary>It has seen <paramref name="target"/>: it goes for them.</summary>
	internal void Hunt( GameObject target )
	{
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
		var flat = ( point - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared < 1f ) return true;
		var want = Rotation.LookAt( flat.Normal, Vector3.Up );
		float angle = WorldRotation.Distance( want );
		if ( angle <= within ) return true;
		WorldRotation = Rotation.Slerp( WorldRotation, want, MathF.Min( 1f, TurnRate * Time.Delta / angle ) );
		return false;
	}

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		// Stage 3b: the first hit drops it, as in 3a; reactions come in 3d
		if ( Ragdoll.IsValid() )
		{
			var info = damage.DamageInfo;
			Ragdoll.ToRagdoll( info.Position, info.Impulse ?? Vector3.Zero );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		Animate();
		if ( SoldierSettings.Debug ) DrawDebug();
	}

	// Animation: the baked clips by name (the game has no notice clip for wanderers: they just turn)
	float smoothedSpeed;

	void Animate()
	{
		if ( !Renderer.IsValid() ) return;
		float speed = Animation.IsValid() ? Animation.MoveVelocity.WithZ( 0 ).Length : 0f;
		smoothedSpeed = smoothedSpeed.LerpTo( speed, MathF.Min( 1f, Time.Delta * 8f ) );

		string motion;
		if ( RunSpeed > WalkSpeed * 1.2f && smoothedSpeed > ( WalkSpeed + RunSpeed ) * 0.5f ) motion = MotionRoles.Run;
		else if ( smoothedSpeed > MathF.Min( 5f, WalkSpeed * 0.3f ) ) motion = MotionRoles.Walk;
		else if ( Checking ) motion = MotionRoles.Check;
		else motion = MotionRoles.Idle;
		Play( motion );
	}

	void Play( string motion )
	{
		if ( Renderer.UseAnimGraph ) Renderer.UseAnimGraph = false;
		if ( !HasSequence( motion ) ) motion = MotionRoles.Idle;
		if ( Renderer.Sequence.Name == motion ) return;
		Renderer.Sequence.Name = motion;
		Renderer.Sequence.Looping = true;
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
		var text = $"{Mood}{( Checking ? " (looking)" : "" )}\nnotice {NoticeMeter:0.00}  {LastBand}";
		DebugOverlay.Text( WorldPosition + Vector3.Up * 84f, text, 14f, TextFlag.Center, Color.White, 0f, false );
		if ( InterestPoint is { } point ) DebugOverlay.Sphere( new Sphere( point, 12f ), InterestUrgent ? Color.Red : Color.Yellow, 0f, default, false );
	}
}
