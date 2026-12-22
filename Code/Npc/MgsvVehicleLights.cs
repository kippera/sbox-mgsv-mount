using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// A Phantom Pain vehicle's lamps and exhaust (stage 6), at its connection points, with the effects its .parts names:
/// <list type="bullet">
/// <item>Headlights (CNP_light_l0/r0): a spot light each, shadowed, and the game's glow (HeadLightL/R,
/// fx_tpp_lgthedamb01) where it names one. The driver switches them with the flashlight key.</item>
/// <item>Tail lamps (CNP_light_l1/r1, TailLamp fx_tpp_lgttil00): a dim red glow with the lights, bright while braking.</item>
/// <item>The exhaust (ExhaustSmoke at CNP_smo_def) while the engine runs.</item>
/// <item>Wrecked: the headlights break (BreakHeadLightL/R) and go out.</item>
/// </list>
/// The light's throw isn't in the files (the game's engine makes it): a car's lamps, about 40 m. Every machine shows its
/// own from the synced state; no effect is networked.
/// </summary>
public sealed class MgsvVehicleLights : Component
{
	[Property] public List<GameObject> Heads { get; set; } = new();
	[Property] public List<GameObject> Tails { get; set; } = new();
	[Property] public string HeadEffect { get; set; }
	[Property] public string TailEffect { get; set; }
	[Property] public string BreakEffect { get; set; }
	[Property] public string ExhaustEffect { get; set; }
	[Property] public Vector3 ExhaustPoint { get; set; }

	MgsvVehicleDrive drive;
	MgsvVehicle life;
	readonly List<FoxEffect> headGlows = new(), tailGlows = new();
	FoxEffect exhaust;
	bool broken, wasOn;

	protected override void OnStart()
	{
		drive = GetComponent<MgsvVehicleDrive>();
		life = GetComponent<MgsvVehicle>();
		MgsvEffects.Preload( new[] { HeadEffect, TailEffect, BreakEffect, ExhaustEffect }.Where( n => !string.IsNullOrEmpty( n ) ) );
	}

	protected override void OnUpdate()
	{
		if ( !drive.IsValid() ) return;
		bool wrecked = life.IsValid() && life.Wrecked;
		if ( wrecked && !broken )
		{
			broken = true;
			if ( !string.IsNullOrEmpty( BreakEffect ) )
				foreach ( var head in Heads ) if ( head.IsValid() ) MgsvEffects.Play( BreakEffect, head.WorldPosition, head.WorldRotation );
		}
		bool on = drive.LightsOn && !wrecked;

		foreach ( var head in Heads )
			if ( head.IsValid() && head.GetComponent<SpotLight>() is { } spot ) spot.Enabled = on;
		foreach ( var tail in Tails )
			if ( tail.IsValid() && tail.GetComponent<PointLight>() is { } glow )
			{
				glow.Enabled = ( on || drive.BrakeLights && drive.Running ) && !wrecked;
				glow.LightColor = new Color( 1f, 0.05f, 0.02f ) * ( drive.BrakeLights ? 2.5f : 0.8f );
			}

		if ( on != wasOn )
		{
			wasOn = on;
			Glows( headGlows, Heads, HeadEffect, on );
			Glows( tailGlows, Tails, TailEffect, on );
		}

		bool smoking = drive.Running && !wrecked && !string.IsNullOrEmpty( ExhaustEffect );
		if ( smoking && !exhaust.IsValid() ) exhaust = MgsvEffects.Play( ExhaustEffect, WorldTransform.PointToWorld( ExhaustPoint ), WorldRotation, looping: true, parent: GameObject );
		else if ( !smoking && exhaust.IsValid() ) { exhaust.GameObject.Destroy(); exhaust = null; }
	}

	static void Glows( List<FoxEffect> glows, List<GameObject> at, string effect, bool on )
	{
		foreach ( var glow in glows ) if ( glow.IsValid() ) glow.GameObject.Destroy();
		glows.Clear();
		if ( !on || string.IsNullOrEmpty( effect ) ) return;
		foreach ( var place in at )
			if ( place.IsValid() && MgsvEffects.Play( effect, place.WorldPosition, place.WorldRotation, looping: true, parent: place ) is { } glow )
			{
				// One particle that burns as long as the lamp: it goes where the lamp goes
				glow.FollowOrigin = true;
				glows.Add( glow );
			}
	}
}
