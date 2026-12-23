using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine;

/// <summary>
/// The parts of a level's surroundings that can't be saved in its scene, made when it starts: the sky, from the game's own
/// sky picture, and cameras that see as far as the level goes. Also dims or brightens a night's lamps (mgsv_map_lamps),
/// puts out the lights of broken or switched-off ones, and has the host keep track of what is broken (<see cref="MgsvMapState"/>).
/// </summary>
[Title( "MGSV Map Environment" ), Category( "Metal Gear Solid V" ), Icon( "wb_cloudy" )]
public sealed class MgsvMapEnvironment : Component
{
	/// <summary>The mount the level is from ("mgsvgz").</summary>
	[Property] public string Mount { get; set; }

	/// <summary>The level's id ("camp_omega").</summary>
	[Property] public string Map { get; set; }

	/// <summary>The sky's cube map in the game's files (.ftex).</summary>
	[Property] public string Sky { get; set; }

	/// <summary>What the sky picture is multiplied by.</summary>
	[Property] public Color SkyTint { get; set; } = Color.White;

	/// <summary>How far every camera sees, in inches: the furthest rocks of Camp Omega's horizon are 2.6 km out.</summary>
	[Property] public float FarClip { get; set; } = 150000;

	/// <summary>The object the level's lights are under; null by day.</summary>
	[Property] public GameObject Lamps { get; set; }

	[ConVar( "mgsv_map_lamps", Help = "How bright the lamps of MGSV maps are at night: 1 as worked out from the game's files, 0 dark" )]
	public static float LampBrightness { get; set; } = 1;

	/// <summary>A light: its full strength, and how much of it still burns (1 all, 0 none).</summary>
	sealed class Lamp
	{
		public Light Light;
		public float Intensity, Share = 1;

		/// <summary>Metres its light reaches, and whether the camera is near enough to see it.</summary>
		public float Reach;
		public bool Near = true;
	}

	/// <summary>From how many lamps on the far ones go out, and how far that is, inches (150 m).</summary>
	const int ManyLamps = 400;
	const float LampSight = 5900;

	Dictionary<GameObject, Lamp> lights;
	MgsvMapState state;
	float brightness = 1;
	TimeUntil nextCameraCheck;
	Texture cube;

	protected override void OnStart()
	{
		RaiseFarClip();
		FindLights();
		var painted = string.IsNullOrEmpty( Sky ) ? MapCatalog.Find( Map )?.Lighting : null;
		if ( Application.IsDedicatedServer ) return;
		LightSea();
		if ( string.IsNullOrEmpty( Sky ) && painted?.Painted is null ) return;
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FoxMount { Files: { } files } ) return;
		try
		{
			if ( painted is not null )
			{
				cube = CreateCube( SkyPainter.Paint( painted.Painted, painted.ToSun, files, 512 ), 512 );
				AddSky();
				return;
			}
			if ( !files.TryGet( Sky, out var location ) ) throw new FileNotFoundException( $"{Sky} isn't in the archives" );
			cube = CreateCube( SkyCube.ToEngine( FtexFile.Read( location.Read() ), FtexLookup.SideFiles( files, location ), out int size ), size );
			AddSky();
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't make the sky of {Map} {Sky}" );
		}
	}

	/// <summary>Once, before any is changed.</summary>
	void FindLights()
	{
		if ( lights is not null ) return;
		lights = new();
		if ( !Lamps.IsValid() ) return;
		foreach ( var light in Lamps.GetComponentsInChildren<Light>( true ) ) lights[light.GameObject] = new Lamp { Light = light, Intensity = light.Intensity, Reach = light is SpotLight spot ? spot.Radius : light is PointLight point ? point.Radius : 0 };
	}

	/// <summary>Gives a light back, or takes away, one lamp's part of it.</summary>
	internal void Share( GameObject light, float change )
	{
		FindLights();
		if ( light is null || !lights.TryGetValue( light, out var lamp ) ) return;
		lamp.Share += change;
		Set( lamp );
	}

	void Set( Lamp lamp )
	{
		if ( !lamp.Light.IsValid() ) return;
		lamp.Light.Enabled = lamp.Near && lamp.Share > 0.01f;
		lamp.Light.Intensity = lamp.Intensity * brightness * Math.Clamp( lamp.Share, 0, 1 );
	}

	/// <summary>The light from all round and above under which the engine's water has its own colour.</summary>
	const float SeaDaylight = 2.5f;

	/// <summary>
	/// The colour of the sea's depths is one the engine draws as it is, whatever light there is: by night it would glow. It
	/// is given the share of the level's light here (a material made in code can't be saved in the scene).
	/// </summary>
	void LightSea()
	{
		if ( MapCatalog.Find( Map )?.Lighting is not { } lighting ) return;
		var light = lighting.Ambient + lighting.Sun * MathF.Max( lighting.ToSun.Z, 0 );
		foreach ( var water in Scene.GetAllComponents<WaterBody>().Where( w => w.GameObject.Parent == GameObject.Parent ).ToArray() )
		{
			if ( water.Material is not { IsValid: true } material ) continue;
			var depths = material.GetColor( "WaterFogColor" );
			var own = material.CreateCopy( $"foxengine/sea/{Map}" );
			own.Set( "WaterFogColor", new Color( Lit( depths.r, light.X ), Lit( depths.g, light.Y ), Lit( depths.b, light.Z ) ) );
			water.Material = own;
		}

		static float Lit( float color, float light ) => color * Math.Clamp( light / SeaDaylight, 0, 1 );
	}

	void AddSky()
	{
		// A material made in code can't use the sky shader's features, so the engine's own day sky is copied
		var template = Material.Load( "materials/skybox/skybox_day_01.vmat" );
		if ( template is not { IsValid: true } || template.IsError ) return;
		var material = template.CreateCopy( $"foxengine/sky/{(string.IsNullOrEmpty( Sky ) ? Map : Sky)}" );
		material.Set( "g_tSkyTexture", cube );

		var go = new GameObject( GameObject, false, "Sky" ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotSaved;
		var sky = go.AddComponent<SkyBox2D>();
		sky.SkyMaterial = material;
		sky.Tint = SkyTint;
		// For reflections; the light from all round is the level's own ambient light
		sky.SkyIndirectLighting = true;
		go.Enabled = true;
	}

	/// <summary>The sky material reads linear light in half floats; the game's picture is 8-bit sRGB.</summary>
	static Texture CreateCube( byte[] rgba, int size )
	{
		var linear = new ushort[256];
		for ( int i = 0; i < 256; i++ )
		{
			float c = i / 255f;
			linear[i] = BitConverter.HalfToUInt16Bits( (Half)(c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f )) );
		}
		ushort one = BitConverter.HalfToUInt16Bits( (Half)1f );
		var data = new byte[rgba.Length * 2];
		for ( int i = 0; i < rgba.Length; i++ )
		{
			ushort bits = i % 4 == 3 ? one : linear[rgba[i]];
			data[i * 2] = (byte)bits;
			data[i * 2 + 1] = (byte)(bits >> 8);
		}
		return Texture.CreateCube( size, size, ImageFormat.RGBA16161616F ).WithData( data ).Finish();
	}

	static Texture CreateCube( float[] linear, int size )
	{
		ushort one = BitConverter.HalfToUInt16Bits( (Half)1f );
		var data = new byte[linear.Length / 3 * 8];
		for ( int i = 0, to = 0; i < linear.Length; i += 3, to += 8 )
		{
			for ( int c = 0; c < 4; c++ )
			{
				ushort bits = c == 3 ? one : BitConverter.HalfToUInt16Bits( (Half)linear[i + c] );
				data[to + c * 2] = (byte)bits;
				data[to + c * 2 + 1] = (byte)(bits >> 8);
			}
		}
		return Texture.CreateCube( size, size, ImageFormat.RGBA16161616F ).WithData( data ).Finish();
	}

	protected override void OnUpdate()
	{
		if ( brightness != LampBrightness )
		{
			brightness = LampBrightness;
			FindLights();
			foreach ( var lamp in lights.Values ) Set( lamp );
		}
		if ( !nextCameraCheck ) return;
		nextCameraCheck = 0.5f;
		RaiseFarClip();
		LeaveOutFarLamps();
		// Here rather than at the start: a new host makes sure of it too
		if ( Networking.IsHost && !state.IsValid() ) state = Scene.GetAllComponents<MgsvMapState>().FirstOrDefault( s => s.Map == Map ) ?? MgsvMapState.Create( Map );
	}

	/// <summary>Mother Base has 800 lamps over half a kilometre: those that far off are left to their own glow.</summary>
	void LeaveOutFarLamps()
	{
		if ( Scene.Camera is not { } camera ) return;
		FindLights();
		if ( lights.Count < ManyLamps ) return;
		var eye = camera.WorldPosition;
		foreach ( var lamp in lights.Values )
		{
			if ( !lamp.Light.IsValid() ) continue;
			// A little further to go out than to come on, so none flickers at the edge
			float far = lamp.Reach + LampSight * (lamp.Near ? 1.1f : 1);
			bool near = lamp.Light.WorldPosition.DistanceSquared( eye ) < far * far;
			if ( near == lamp.Near ) continue;
			lamp.Near = near;
			Set( lamp );
		}
	}

	/// <summary>Cameras come and go (players join), so every one is checked now and then.</summary>
	void RaiseFarClip()
	{
		foreach ( var camera in Scene.GetAllComponents<CameraComponent>() )
			if ( camera.ZFar < FarClip ) camera.ZFar = FarClip;
	}

	protected override void OnDestroy()
	{
		if ( Networking.IsHost && state.IsValid() ) state.GameObject.Destroy();
		cube?.Dispose();
		cube = null;
	}
}
