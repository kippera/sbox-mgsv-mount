using FoxEngine.Formats;

namespace FoxEngine.Resource;

/// <summary>
/// The storm of a level's rainy night (<see cref="MapThunder"/>): now and then the moon's light, the light from all round and
/// the sky flare up from another side, flickering, and a thunder follows (<see cref="MgsvMapAmbience.Thunder"/>). How often the
/// game looks whether there is one, how bright it is and where it stands aren't in its files: these are ours. Every machine
/// has its own.
/// </summary>
[Title( "MGSV Map Lightning" ), Category( "Metal Gear Solid V" ), Icon( "bolt" )]
public sealed class MgsvMapLightning : Component
{
	[ConVar( "mgsv_map_lightning", ConVarFlags.Saved, Help = "How bright the lightning of MGSV maps' stormy nights flashes: 1 as made, 0 none (and no thunder)" )]
	public static float Brightness { get; set; } = 1;

	/// <summary>Seconds between two looks whether there is a flash; the game gives how likely each is.</summary>
	const float Shortest = 5, Longest = 16;

	/// <summary>A full flash: what it adds to the moon's light, to the light from all round, and to the sky's brightness.</summary>
	static readonly Color Bolt = new( 1.5f, 1.65f, 1.9f ), Round = new( 0.14f, 0.16f, 0.2f ), Sky = new( 1.6f, 1.75f, 2f );

	RealTimeUntil next = 8;
	DirectionalLight moon;
	AmbientLight round;
	SkyBox2D sky;
	Color moonColour, roundColour, skyTint;
	Rotation moonTurn;
	bool flashing;
	float started, lasts, power;
	readonly List<(float At, float Strength)> strokes = new();

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( flashing )
		{
			Flash();
			return;
		}
		if ( !next ) return;
		next = Game.Random.Float( Shortest, Longest );
		if ( Brightness <= 0 || GetComponent<MgsvMapEffects>()?.Thunder is not { } thunder || Game.Random.Float() > thunder.Storm.Probability ) return;
		Strike( thunder.Storm, thunder.Sounds );
	}

	protected override void OnDisabled() => Restore();

	/// <summary>Begins a flash.</summary>
	void Strike( MapThunder storm, string[] sounds )
	{
		moon = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault();
		round = Scene.GetAllComponents<AmbientLight>().FirstOrDefault();
		sky = Scene.GetAllComponents<SkyBox2D>().FirstOrDefault();
		if ( !moon.IsValid() ) return;

		// Most are far off
		power = MathF.Pow( Game.Random.Float(), 1.6f ) * 1.15f;
		lasts = Game.Random.Float( storm.Shortest, storm.Longest );
		strokes.Clear();
		int count = power > storm.Normal ? Game.Random.Int( 2, 4 ) : Game.Random.Int( 1, 2 );
		for ( int i = 0; i < count; i++ ) strokes.Add( (i == 0 ? 0 : Game.Random.Float( 0.08f, 0.8f ) * lasts, i == 0 ? 1 : Game.Random.Float( 0.4f, 1f )) );

		(moonColour, moonTurn) = (moon.LightColor, moon.WorldRotation);
		if ( round.IsValid() ) roundColour = round.Color;
		if ( sky.IsValid() ) skyTint = sky.Tint;
		flashing = true;
		started = RealTime.Now;
		// Only a flash with a shadow worth seeing has them thrown its own way
		if ( power > storm.Weak ) moon.WorldRotation = Rotation.From( Game.Random.Float( 35, 65 ), Game.Random.Float( 0, 360 ), 0 );
		if ( power < storm.Weak ) return;
		float near = Math.Clamp( power, 0, 1 );
		GetComponent<MgsvMapAmbience>()?.Thunder( sounds, near, power >= storm.Strong ? Game.Random.Float( 0.2f, 0.8f ) : MathX.Lerp( 5f, 1f, near ) * Game.Random.Float( 0.8f, 1.2f ) );
	}

	void Flash()
	{
		float now = RealTime.Now - started, bright = 0;
		foreach ( var (at, strength) in strokes )
			if ( now >= at ) bright = MathF.Max( bright, strength * MathF.Exp( (at - now) * 9 ) );
		// Out by the end of it
		bright *= power * Brightness * Math.Clamp( (lasts + 0.25f - now) / 0.25f, 0, 1 );
		if ( now > lasts + 0.25f || !moon.IsValid() )
		{
			Restore();
			return;
		}
		moon.LightColor = moonColour + Bolt * bright;
		if ( round.IsValid() ) round.Color = (roundColour + Round * bright).WithAlpha( roundColour.a );
		if ( sky.IsValid() ) sky.Tint = (skyTint + Sky * bright).WithAlpha( skyTint.a );
	}

	void Restore()
	{
		if ( !flashing ) return;
		flashing = false;
		if ( moon.IsValid() )
		{
			moon.LightColor = moonColour;
			moon.WorldRotation = moonTurn;
		}
		if ( round.IsValid() ) round.Color = roundColour;
		if ( sky.IsValid() ) sky.Tint = skyTint;
	}
}
