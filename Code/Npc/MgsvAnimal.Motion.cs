using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// An animal's clips and sounds. The host picks what it plays: a loop it holds (idle, graze, threat, maul, a bird's
/// flight) and one-shots (fidgets, startle, attacks, a hit, take-off and landing), both synced; on the ground every
/// machine plays its walk or run instead while it moves, at the rate that keeps its feet on the ground (its speed over
/// the clip's own pace). Every machine sounds the clip it plays as its playhead passes the clip's motion events, as
/// SoundTppAnimal.lua does: a foot down (FOOT_GROUND_L/R, the hind; ARM_GROUND_L/R, the fore) posts
/// sfx_m_Anml_Foot_Grd_* or sfx_m_Anml_Arm_Grd_* and RATTLE_SUIT sfx_m_Anml_Rtl_Suit, through anml_type_switch (its
/// class: dog, ber, bor, loc, ppy, hrs_vol), anml_foot_switch (the ground's symbol and the gait: SOILA_Tr, GRASA_Gp ...)
/// and anml_suit_switch (the gait); the clips' own sound events (cries, growls, wing beats) post as they are.
/// </summary>
public sealed partial class MgsvAnimal
{
	/// <summary>The loop it holds when not moving on the ground (synced).</summary>
	[Sync( SyncFlags.FromHost )] public string Loop { get; set; } = MotionRoles.Idle;

	/// <summary>The one-shot it plays over the rest, and a count that moves on each new one (synced).</summary>
	[Sync( SyncFlags.FromHost )] public string Action { get; set; }
	[Sync( SyncFlags.FromHost )] public int ActionSerial { get; set; }

	Dictionary<string, AnimalPaces.Pace> paces;
	bool pacesRead;

	Dictionary<string, AnimalPaces.Pace> Paces
	{
		get
		{
			if ( !pacesRead && Renderer.IsValid() ) { pacesRead = true; paces = AnimalPaces.Of( Renderer.Model ); }
			return paces;
		}
	}

	/// <summary>A clip's length in seconds (1 when unknown).</summary>
	float Length( string role ) => Paces is { } p && p.TryGetValue( role, out var pace ) && pace.Duration > 0 ? pace.Duration : 1f;

	/// <summary>How far ahead and up a clip's root goes over it (inches).</summary>
	float Travel( string role ) => Paces is { } p && p.TryGetValue( role, out var pace ) ? pace.Travel : 0f;
	float Rise( string role ) => Paces is { } p && p.TryGetValue( role, out var pace ) ? pace.Rise : 0f;

	/// <summary>Host: holds a loop (the idle when it hasn't that clip).</summary>
	void Hold( string role )
	{
		if ( !HasClip( role ) ) role = MotionRoles.Idle;
		if ( Loop != role ) Loop = role;
	}

	/// <summary>Host: plays a clip once over the rest; its length in seconds (0 when it hasn't the clip).</summary>
	float PlayOnce( string role )
	{
		if ( !HasClip( role ) ) return 0f;
		Action = role;
		ActionSerial++;
		return Length( role );
	}

	HashSet<string> clips;

	internal bool HasClip( string name )
	{
		if ( name is null ) return false;
		if ( clips is null )
		{
			clips = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			if ( Renderer.IsValid() && Renderer.Model is { } model )
				for ( int i = 0; i < model.AnimationCount; i++ ) clips.Add( model.GetAnimationName( i ) );
		}
		return clips.Contains( name );
	}

	float smoothedSpeed;

	/// <summary>Host: setting off.</summary>
	NpcStride stride;

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		// A lunge goes at its clip's own pace
		if ( Networking.IsHost && !Flies && !Lunging ) stride.Step( this, MathF.Max( RunSpeed * 2f, 80f ), turns: true );
	}
	int playedSerial;
	string oneShot;
	bool oneShotStarted;

	void Animate()
	{
		if ( !Renderer.IsValid() ) return;
		if ( Renderer.UseAnimGraph ) Renderer.UseAnimGraph = false;
		float speed = Flies ? 0f : Animation.IsValid() ? Animation.MoveVelocity.WithZ( 0 ).Length : 0f;
		smoothedSpeed = smoothedSpeed.LerpTo( stride.Pace( speed ), MathF.Min( 1f, Time.Delta * 20f ) );

		if ( ActionSerial != playedSerial )
		{
			playedSerial = ActionSerial;
			oneShot = Action;
			oneShotStarted = false;
		}
		if ( oneShot is not null && Health > 0 )
		{
			if ( !oneShotStarted ) { oneShotStarted = true; Play( oneShot, looping: false, restart: true, rate: 1f ); }
			if ( Renderer.Sequence.Name == oneShot && !Renderer.Sequence.IsFinished ) return;
			oneShot = null;
		}

		string motion = Loop ?? MotionRoles.Idle;
		float rate = 1f;
		if ( !Flies && smoothedSpeed > MathF.Min( 6f, WalkSpeed * 0.3f ) && HasClip( MotionRoles.Walk ) )
		{
			bool run = HasClip( MotionRoles.Run ) && smoothedSpeed > ( WalkSpeed + RunSpeed ) * 0.5f;
			motion = run ? MotionRoles.Run : MotionRoles.Walk;
			float pace = Paces is { } p && p.TryGetValue( motion, out var clip ) ? clip.Speed : 0f;
			if ( pace > 1f ) rate = Math.Clamp( smoothedSpeed / pace, 0.5f, 2.5f );
		}
		Play( motion, looping: true, restart: false, rate );
	}

	void Play( string motion, bool looping, bool restart, float rate )
	{
		if ( !HasClip( motion ) ) motion = MotionRoles.Idle;
		Renderer.Sequence.PlaybackRate = rate;
		if ( !restart && Renderer.Sequence.Name == motion ) return;
		Renderer.Sequence.Name = motion;
		Renderer.Sequence.Looping = looping;
		if ( restart ) Renderer.Sequence.Time = 0;
	}

	// Sounds: the playing clip's motion events, as its playhead passes them (every machine but a dedicated server)

	static readonly Dictionary<string, string> FootEvents = new()
	{
		["FOOT_GROUND_L"] = "sfx_m_Anml_Foot_Grd_L", ["FOOT_GROUND_R"] = "sfx_m_Anml_Foot_Grd_R",
		["ARM_GROUND_L"] = "sfx_m_Anml_Arm_Grd_L", ["ARM_GROUND_R"] = "sfx_m_Anml_Arm_Grd_R",
		["RATTLE_SUIT"] = "sfx_m_Anml_Rtl_Suit",
	};

	Dictionary<string, CreatureSoundLoader.ClipTrack> soundTracks;
	bool soundTracksRead;
	string soundClip;
	float soundTime = -1f;

	void Sounds()
	{
		if ( Application.IsDedicatedServer || !Renderer.IsValid() || Health <= 0 ) return;
		if ( !soundTracksRead ) { soundTracksRead = true; soundTracks = CreatureSoundLoader.TracksOf( Renderer.Model ); }
		string name = Renderer.Sequence.Name;
		if ( soundTracks is null || name is null || !soundTracks.TryGetValue( name, out var track ) || track.Duration <= 0 ) { soundClip = name; return; }
		float raw = Renderer.Sequence.Time;
		float now = Renderer.Sequence.Looping ? raw % track.Duration : MathF.Min( raw, track.Duration );
		float before = soundClip == name ? soundTime : -0.001f;
		// A one-shot started again (the same clip)
		if ( !Renderer.Sequence.Looping && now < before ) before = -0.001f;
		soundClip = name;
		soundTime = now;
		bool wrapped = now < before;
		string pace = name == MotionRoles.Run ? "Gp" : "Tr";
		foreach ( var e in track.Events )
		{
			float at = e.Frame / track.FrameRate;
			bool passed = wrapped ? at > before || at <= now : at > before && at <= now;
			if ( !passed ) continue;
			if ( e.AnimEvent is { } animEvent )
			{
				if ( Profile.SoundClass is null || !FootEvents.TryGetValue( animEvent, out var eventName ) ) continue;
				var at3 = animEvent.StartsWith( "ARM", StringComparison.Ordinal ) ? Fore( animEvent.EndsWith( 'L' ) )
					: animEvent.StartsWith( "FOOT", StringComparison.Ordinal ) ? Hind( animEvent.EndsWith( 'L' ) ) : WorldPosition + Vector3.Up * EyeHeight * 0.7f;
				Foot( eventName, at3, pace, animEvent == "RATTLE_SUIT" ? 0.6f : 0.8f );
			}
			else if ( e.WwiseEvent != 0 )
				MgsvVehicleSounds.Play( e.WwiseEvent, null, Head(), 1f, Profile.Life < 200 ? 25f : 70f );
		}
	}

	/// <summary>Half its body's length, for where its fore and hind feet and its head are.</summary>
	float Half => MathF.Max( EyeHeight * 0.45f, 3f );

	Vector3 Fore( bool left ) => WorldPosition + WorldRotation.Forward * Half + WorldRotation.Left * ( left ? 5f : -5f );
	Vector3 Hind( bool left ) => WorldPosition - WorldRotation.Forward * Half + WorldRotation.Left * ( left ? 5f : -5f );
	Vector3 Head() => WorldPosition + WorldRotation.Forward * Half + Vector3.Up * EyeHeight;

	void Foot( string eventName, Vector3 at, string pace, float volume )
	{
		var switches = new WwiseSwitches();
		switches.Set( "anml_type_switch", Profile.SoundClass );
		switches.Set( "anml_foot_switch", GroundSymbol() + "_" + pace );
		switches.Set( "anml_suit_switch", pace );
		MgsvVehicleSounds.Play( WwiseBank.Fnv1Lower( eventName ), switches, at, volume, Profile.Life > 3000 ? 50f : 35f );
	}

	string groundSymbol;
	TimeSince sinceGroundSymbol = 10f;

	/// <summary>The animals' grounds (SoundTppAnimal.lua: soil, rock, grass, gravel, wood, iron); the soldiers' others go to the nearest.</summary>
	string GroundSymbol()
	{
		if ( groundSymbol is not null && sinceGroundSymbol < 0.5f ) return groundSymbol;
		sinceGroundSymbol = 0f;
		var trace = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16f, WorldPosition + Vector3.Down * 40f ).IgnoreGameObjectHierarchy( GameObject ).Run();
		groundSymbol = TppSounds.SurfaceFor( trace.Hit ? trace.Surface?.ResourceName : null ) switch
		{
			TppSounds.Tin => TppSounds.Iron,
			TppSounds.Cloth => TppSounds.Soil,
			var symbol => symbol,
		};
		return groundSymbol;
	}
}
