using FoxEngine.Effects;
using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// The UAV's own effects from its .parts (<see cref="MgsvEffects"/>): a flash from the matching muzzle at each shot and a
/// ricochet where a round hits metal (broadcast by the host), and from state every machine has: the camera's Lamp and
/// Light glowing while it flies, following the camera, and BrokenSmoke trailing from it as it falls. The explosion
/// where it lands is broadcast from <see cref="Explode"/>.
/// </summary>
public sealed partial class MgsvUav
{
	/// <summary>Where the Lamp sits on CNP_EYE (the .parts' offset, Fox metres).</summary>
	static readonly System.Numerics.Vector3 LampOffset = new( -0.0485f, 0.04f, 0.085f );

	FoxEffect lamp, light, brokenSmoke;

	/// <summary>Keeps the looping effects on (or off) and in place; every machine, as it draws.</summary>
	void UpdateEffects( Chain chain )
	{
		bool downed = State == UavState.Downed;
		bool glow = !downed && MgsvEffects.Enabled && FoxEffectSettings.Enabled;
		if ( glow )
		{
			var eye = PointOf( UavModel.Eye, chain ) + chain.Camera.Rotation * ( FmdlCoordinates.Position( LampOffset ) );
			lamp = Keep( lamp, MgsvEffects.UavLamp, eye, chain.Camera.Rotation );
			light = Keep( light, MgsvEffects.UavLight, PointOf( UavModel.Light, chain ), chain.Camera.Rotation );
		}
		else
		{
			lamp = Drop( lamp );
			light = Drop( light );
		}

		if ( downed && MgsvEffects.Enabled )
		{
			// Parented, so it comes along; its particles stay where they were made, a trail behind the fall
			if ( !brokenSmoke.IsValid() ) brokenSmoke = MgsvEffects.Play( MgsvEffects.UavBrokenSmoke, WorldPosition, Rotation.FromYaw( WorldRotation.Yaw() ), looping: true, parent: GameObject );
		}
		else brokenSmoke = Drop( brokenSmoke );
	}

	/// <summary>A looping effect following a point: started when missing, moved when there.</summary>
	FoxEffect Keep( FoxEffect effect, string name, Vector3 position, Rotation rotation )
	{
		if ( !effect.IsValid() )
		{
			effect = MgsvEffects.Play( name, position, rotation, looping: true, parent: GameObject );
			if ( !effect.IsValid() ) return null;
			effect.FollowOrigin = true;
		}
		effect.MoveTo( position, rotation );
		return effect;
	}

	static FoxEffect Drop( FoxEffect effect )
	{
		if ( effect.IsValid() ) effect.Stop();
		return null;
	}
}
