using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine;

/// <summary>
/// The parts of a level's surroundings that can't be saved in its scene, made when it starts: the sky, from the game's own
/// sky picture, and cameras that see as far as the level goes. Also dims or brightens a night's lamps (mgsv_map_lamps).
/// </summary>
[Title( "MGSV Map Environment" ), Category( "Metal Gear Solid V" ), Icon( "wb_cloudy" )]
public sealed class MgsvMapEnvironment : Component
{
	/// <summary>The mount the level is from ("mgsvgz").</summary>
	[Property] public string Mount { get; set; }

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

	readonly List<(Light Light, float Intensity)> lights = new();
	float brightness = 1;
	TimeUntil nextCameraCheck;
	Texture cube;

	protected override void OnStart()
	{
		RaiseFarClip();
		if ( Lamps.IsValid() )
			foreach ( var light in Lamps.GetComponentsInChildren<Light>( true ) ) lights.Add( (light, light.Intensity) );
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( Sky ) ) return;
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FoxMount { Files: { } files } ) return;
		try
		{
			if ( !files.TryGet( Sky, out var location ) ) throw new FileNotFoundException( $"{Sky} isn't in the archives" );
			cube = CreateCube( SkyCube.ToEngine( FtexFile.Read( location.Read() ), FtexLookup.SideFiles( files, location ), out int size ), size );
			AddSky();
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't make the sky from {Sky}" );
		}
	}

	void AddSky()
	{
		// A material made in code can't use the sky shader's features, so the engine's own day sky is copied
		var template = Material.Load( "materials/skybox/skybox_day_01.vmat" );
		if ( template is not { IsValid: true } || template.IsError ) return;
		var material = template.CreateCopy( $"foxengine/sky/{Sky}" );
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

	protected override void OnUpdate()
	{
		if ( brightness != LampBrightness )
		{
			brightness = LampBrightness;
			foreach ( var (light, intensity) in lights )
				if ( light.IsValid() ) light.Intensity = intensity * brightness;
		}
		if ( !nextCameraCheck ) return;
		nextCameraCheck = 0.5f;
		RaiseFarClip();
	}

	/// <summary>Cameras come and go (players join), so every one is checked now and then.</summary>
	void RaiseFarClip()
	{
		foreach ( var camera in Scene.GetAllComponents<CameraComponent>() )
			if ( camera.ZFar < FarClip ) camera.ZFar = FarClip;
	}

	protected override void OnDestroy()
	{
		cube?.Dispose();
		cube = null;
	}
}
