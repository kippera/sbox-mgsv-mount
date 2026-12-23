using FoxEngine.Formats;

namespace FoxEngine;

/// <summary>
/// The Dust of Metal Gear Survive (<see cref="MapDust"/>): the haze closes in round the camera as it leaves the places the game
/// keeps clear, whose edges stand in drifting mist. Each machine for its own camera; it hurts nobody.
/// </summary>
[Title( "MGSV Map Dust" ), Category( "Metal Gear Solid V" ), Icon( "foggy" )]
public sealed class MgsvMapDust : Component
{
	[ConVar( "mgsv_map_dust", ConVarFlags.Saved, Help = "The Dust on Metal Gear Survive's maps: 1 as made, more is thicker and less thinner, 0 none" )]
	public static float Thickness { get; set; } = 1;

	[Property] public Fog Haze { get; set; }
	[Property] public DirectionalLight Sun { get; set; }

	/// <summary>Metres that take 63% of the light from what is seen through them, outside the Dust and in it.</summary>
	[Property] public float Clear { get; set; } = 1800;
	[Property] public float Thick { get; set; } = 45;

	/// <summary>The same from within a clearing, a guess.</summary>
	const float Round = 450;

	MapDust dust;
	GameObject mist;
	Color sun;
	float blur;
	bool known;
	float now = -1;

	internal void Set( MapDust where, GameObject walls ) => (dust, mist) = (where, walls);

	/// <summary>How deep in the Dust the camera is, 0 to 1.</summary>
	public float Amount => MathF.Max( now, 0 );

	protected override void OnUpdate()
	{
		if ( dust is null || Application.IsDedicatedServer || !Haze.IsValid() || Scene.Camera is not { } camera ) return;
		float thickness = Math.Clamp( Thickness, 0, 10 );
		if ( mist.IsValid() && mist.Enabled != thickness > 0 ) mist.Enabled = thickness > 0;
		var at = camera.WorldPosition / FmdlCoordinates.Scale;
		float wanted = thickness > 0 ? dust.At( at.y, at.x ) : 0;
		// Walking it follows at once; put down somewhere else it takes a moment
		now = now < 0 ? wanted : now.Approach( wanted, Time.Delta * 1.5f );
		if ( !known ) (sun, blur, known) = (Sun.IsValid() ? Sun.LightColor : Color.White, Haze.SkyBlur, true);
		// From a clearing one doesn't see the land beyond the mist either
		Haze.AttenuationDistance = FmdlCoordinates.Scale / MathX.Lerp( MathF.Max( thickness / Round, 1 / Clear ), MathF.Max( thickness / Thick, 1 / Clear ), now );
		// The sky goes with everything else, and what is left of it has no shapes
		Haze.SkyAffect = now;
		Haze.SkyBlur = MathX.Lerp( blur, 1, now );
		if ( Sun.IsValid() ) Sun.LightColor = sun * MathX.Lerp( 1, 0.45f, now );
	}
}
