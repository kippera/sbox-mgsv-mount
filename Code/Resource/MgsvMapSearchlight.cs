using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Npc;
using FoxEngine.Resource;

namespace FoxEngine;

/// <summary>
/// A searchlight of an MGSV level. A soldier works it (<see cref="SoldierSearchlightTask"/>): the host says what it is turned
/// to (<see cref="MgsvMapState.Beams"/>) and every machine turns its own copy there, with the game's beam, a real light and
/// its hum. Whoever is in the beam is seen by the soldier behind it, and by the others as by day. It goes out when nobody
/// works it, when the power is cut and when it is broken.
/// </summary>
[Title( "MGSV Map Searchlight" ), Category( "Metal Gear Solid V" ), Icon( "flashlight_on" )]
public sealed class MgsvMapSearchlight : Component
{
	/// <summary>The game's beam.</summary>
	internal const string Beam = "fx_tpp_srclgt01_m5MG";

	[Property] public MgsvMapFixture Fixture { get; set; }

	/// <summary>What turns left and right, what tilts in it, and the light in that.</summary>
	[Property] public GameObject Fork { get; set; }
	[Property] public GameObject Head { get; set; }
	[Property] public GameObject Lamp { get; set; }

	/// <summary>How far it turns either way, up and down, degrees.</summary>
	[Property] public float Yaw { get; set; } = 60f;
	[Property] public float Up { get; set; } = 45f;
	[Property] public float Down { get; set; } = 45f;

	/// <summary>Whoever is this near (metres from the lamp) and within this angle (degrees off its middle) is seen at once; further, dimly.</summary>
	[Property] public float SureMetres { get; set; }
	[Property] public float SureAngle { get; set; }
	[Property] public float DimMetres { get; set; }
	[Property] public float DimAngle { get; set; }

	/// <summary>The angles are measured from this far behind the lamp, metres.</summary>
	[Property] public float BehindMetres { get; set; }

	/// <summary>It burns now, on this machine.</summary>
	public bool On { get; private set; }

	/// <summary>Host: who works it.</summary>
	public MgsvSoldier Operator { get; private set; }

	const float Metre = SoldierSettings.Metre;

	float yaw, pitch;
	MgsvMapState state;
	FoxEffect beam;
	MgsvMapSounds.Held hum;
	TimeSince sinceWorked = 100f, sinceSent = 100f;
	Vector4 sent;

	/// <summary>Host: can be worked by this soldier.</summary>
	internal bool IsFree( MgsvSoldier soldier ) => Fixture.IsValid() && !Fixture.Broken && Fixture.Powered
		&& ( !Operator.IsValid() || Operator == soldier || sinceWorked > 1.5f );

	/// <summary>Whether it can be turned to a point.</summary>
	internal bool CanReach( Vector3 point )
	{
		var (wantYaw, wantPitch) = Toward( point );
		return MathF.Abs( wantYaw ) <= Yaw + 4f && wantPitch <= Up + 4f && wantPitch >= -Down - 4f && point.Distance( Head.WorldPosition ) < 70f * Metre;
	}

	/// <summary>Host, every frame somebody works it: turns it to a point, that many degrees a second. True once it is there.</summary>
	internal bool Work( MgsvSoldier soldier, Vector3 point, float speed )
	{
		if ( !IsFree( soldier ) ) return false;
		Operator = soldier;
		sinceWorked = 0;
		var want = new Vector4( point.x, point.y, point.z, speed );
		if ( State is { } s && ( !s.Beams.ContainsKey( Fixture.Index ) || sinceSent > 0.12f && ( want - sent ).Length > 6f ) )
		{
			s.Beams[Fixture.Index] = sent = want;
			sinceSent = 0;
		}
		var (wantYaw, wantPitch) = Toward( point );
		return MathF.Abs( Clamp( wantYaw, -Yaw, Yaw ) - yaw ) < 1f && MathF.Abs( Clamp( wantPitch, -Down, Up ) - pitch ) < 1f;
	}

	MgsvMapState State => state.IsValid() ? state : state = MgsvMapState.Of( Scene );

	static float Clamp( float value, float low, float high ) => Math.Clamp( value, low, high );

	/// <summary>How it would have to be turned to shine on a point: left positive, up positive.</summary>
	(float Yaw, float Pitch) Toward( Vector3 point )
	{
		var way = WorldRotation.Inverse * ( point - Head.WorldPosition );
		return (MathF.Atan2( way.y, way.x ).RadianToDegree(), MathF.Atan2( way.z, MathF.Max( new Vector2( way.x, way.y ).Length, 1f ) ).RadianToDegree());
	}

	protected override void OnUpdate()
	{
		if ( State is not { } s || !Fixture.IsValid() || !Head.IsValid() ) return;
		if ( Networking.IsHost && s.Beams.ContainsKey( Fixture.Index ) && ( sinceWorked > 1.5f || Fixture.Broken || !Fixture.Powered ) )
		{
			s.Beams.Remove( Fixture.Index );
			Operator = null;
		}

		bool worked = s.Beams.TryGetValue( Fixture.Index, out var aim );
		if ( worked )
		{
			var (wantYaw, wantPitch) = Toward( new Vector3( aim.x, aim.y, aim.z ) );
			float step = MathF.Max( aim.w, 1f ) * Time.Delta;
			yaw = yaw.Approach( Clamp( wantYaw, -Yaw, Yaw ), step );
			pitch = pitch.Approach( Clamp( wantPitch, -Down, Up ), step );
			Fork.LocalRotation = Rotation.FromYaw( yaw );
			Head.LocalRotation = Rotation.FromPitch( -pitch );
		}
		Light( worked && Fixture.Powered && !Fixture.Broken );
	}

	void Light( bool on )
	{
		if ( on == On ) return;
		On = on;
		Fixture.SetLit( on );
		Lamp.Enabled = on;
		var game = MgsvMapSounds.GameOf( Scene );
		if ( !Fixture.Broken ) MgsvMapSounds.Play( game, on ? MapSounds.SearchlightOn : MapSounds.SearchlightOff, Lamp.WorldPosition, 25f );
		hum?.Stop();
		hum = on ? MgsvMapSounds.Play( game, MapSounds.SearchlightHum, Lamp.WorldPosition, 15f ) : null;
		if ( on )
		{
			beam = MgsvEffects.Play( Beam, Lamp.WorldPosition, Lamp.WorldRotation, looping: true, parent: Lamp );
			// It turns with the lamp
			if ( beam.IsValid() ) beam.FollowOrigin = true;
		}
		else if ( beam.IsValid() ) beam.GameObject.Destroy();
	}

	protected override void OnDisabled() => hum?.Stop();

	/// <summary>How well somebody at a point is lit: surely, dimly, or not at all (null). Nothing may stand between the lamp and them.</summary>
	internal SightBand? Shows( Vector3 point, GameObject target )
	{
		if ( !On ) return null;
		var lamp = Lamp.WorldPosition;
		var ahead = Lamp.WorldRotation.Forward;
		float metres = point.Distance( lamp ) / Metre;
		if ( metres > MathF.Max( SureMetres, DimMetres ) || ( point - lamp ).Dot( ahead ) < 0f ) return null;
		float angle = Vector3.GetAngle( ahead, point - ( lamp - ahead * BehindMetres * Metre ) );
		SightBand? band = metres <= SureMetres && angle <= SureAngle ? SightBand.Discovery : metres <= DimMetres && angle <= DimAngle ? SightBand.Dim : null;
		if ( band is null || UavCloud.Blocks( Scene, lamp, point ) || MgsvStealthProfile.Hides( this, lamp, point, target ) ) return null;
		var hit = Scene.Trace.Ray( lamp + ahead * 4f, point ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "playerclip" ).Run();
		return !hit.Hit || hit.GameObject.IsValid() && hit.GameObject.Root == target.Root ? band : null;
	}

	/// <summary>Whether any searchlight shines on somebody.</summary>
	internal static bool IsLit( Scene scene, Vector3 point, GameObject target )
	{
		foreach ( var light in scene.GetAllComponents<MgsvMapSearchlight>() ) if ( light.Shows( point, target ) is not null ) return true;
		return false;
	}
}
