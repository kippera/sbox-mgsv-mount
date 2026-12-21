using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// Turning the head, camera and gun: the angles are worked out on the host and synced, and every machine sets the four
/// bones over the idle from them before it draws (bind rotations are the identity, so a bone's angles are its world
/// angles; the head follows the root's hover bob).
/// </summary>
public sealed partial class MgsvUav
{
	/// <summary>Which way the head faces, world yaw in degrees.</summary>
	[Sync( SyncFlags.FromHost )] public float LookYaw { get; set; }

	/// <summary>The gun's and the camera's pitch, degrees, down positive.</summary>
	[Sync( SyncFlags.FromHost )] public float GunPitch { get; set; }
	[Sync( SyncFlags.FromHost )] public float CameraPitch { get; set; } = 25f;

	const float YawRate = 150f, PitchRate = 110f;
	const float MinPitch = -35f, MaxPitch = 85f;

	UavLoader.Rig rig;
	float sweepTime;

	/// <summary>The head's chain in the world: head, gun base, gun end, camera.</summary>
	internal readonly struct Chain
	{
		public readonly Transform Head, GunBase, GunEnd, Camera;
		public Chain( Transform head, Transform gunBase, Transform gunEnd, Transform camera )
		{
			Head = head; GunBase = gunBase; GunEnd = gunEnd; Camera = camera;
		}
	}

	/// <summary>The chain from a root bone's world transform and the current angles.</summary>
	Chain ChainFrom( Transform root )
	{
		rig ??= UavLoader.RigOf( Renderer?.Model );
		if ( rig is null )
		{
			var eye = new Transform( WorldPosition + Vector3.Up * EyeHeight, Rotation.From( CameraPitch, LookYaw, 0 ) );
			return new Chain( eye, eye, eye.WithRotation( Rotation.From( GunPitch, LookYaw, 0 ) ), eye );
		}
		var head = new Transform( root.PointToWorld( rig.Offset( UavModel.Head, UavModel.Root ) ), Rotation.FromYaw( LookYaw ) );
		var gunBase = new Transform( head.PointToWorld( rig.Offset( UavModel.GunBase, UavModel.Head ) ), Rotation.From( GunPitch, LookYaw, 0 ) );
		var gunEnd = new Transform( gunBase.PointToWorld( rig.Offset( UavModel.GunEnd, UavModel.GunBase ) ), gunBase.Rotation );
		var camera = new Transform( head.PointToWorld( rig.Offset( UavModel.Camera, UavModel.Head ) ), Rotation.From( CameraPitch, LookYaw, 0 ) );
		return new Chain( head, gunBase, gunEnd, camera );
	}

	/// <summary>The chain as the host reckons it: from the root's bind place, without the hover bob.</summary>
	Chain LogicChain()
	{
		rig ??= UavLoader.RigOf( Renderer?.Model );
		var root = rig is not null && rig.Bones.TryGetValue( UavModel.Root, out var bind ) ? WorldTransform.ToWorld( new Transform( bind ) ) : WorldTransform;
		return ChainFrom( root.WithScale( 1f ) );
	}

	/// <summary>A connection point (<see cref="UavModel.LmgMuzzle"/>, ...) in the world, from the host's chain.</summary>
	Vector3 PointOf( string name, Chain chain )
	{
		if ( rig is null || !rig.Points.TryGetValue( name, out var point ) ) return chain.GunEnd.Position;
		var bone = point.Bone switch
		{
			UavModel.Camera => chain.Camera,
			UavModel.Head => chain.Head,
			UavModel.GunBase => chain.GunBase,
			_ => chain.GunEnd,
		};
		return bone.PointToWorld( point.Offset );
	}

	/// <summary>Where the head, the camera and the gun turn to this tick (host).</summary>
	void UpdateAim()
	{
		float dt = Time.Delta;
		var chain = LogicChain();
		Vector3? look = State switch
		{
			UavState.Tracking => Target.IsValid() && sinceSeen < 0.5f ? CalculateAimPoint( Target ) : lastSeen + Vector3.Up * 40f,
			UavState.Suspicious => suspectPoint,
			_ => null,
		};

		float yaw, cameraPitch, gunPitch;
		if ( look is { } point )
		{
			var fromHead = point - chain.Head.Position;
			yaw = MathF.Atan2( fromHead.y, fromHead.x ).RadianToDegree();
			cameraPitch = PitchTo( point - chain.Camera.Position );
			gunPitch = LauncherPitch( chain, point ) ?? PitchTo( point - chain.GunBase.Position );
		}
		else
		{
			// Sweeping the ground ahead: wider and quicker when searching
			bool searching = State == UavState.Searching;
			sweepTime += dt * ( searching ? 1.6f : 1f );
			float bodyYaw = WorldRotation.Yaw();
			yaw = bodyYaw + MathF.Sin( sweepTime * MathF.PI * 2f / 8f ) * ( searching ? 100f : 60f );
			float height = MathF.Max( 2f, UavSettings.Height );
			cameraPitch = MathF.Atan2( height, 14f ).RadianToDegree();
			gunPitch = 8f;
		}

		LookYaw = Approach( LookYaw, yaw, YawRate * dt );
		CameraPitch = MathX.Approach( CameraPitch, Math.Clamp( cameraPitch, MinPitch, MaxPitch ), PitchRate * dt );
		GunPitch = MathX.Approach( GunPitch, Math.Clamp( gunPitch, MinPitch, MaxPitch ), PitchRate * dt );
	}

	/// <summary>Pitch (down positive) of a direction.</summary>
	static float PitchTo( Vector3 direction ) => -MathF.Atan2( direction.z, direction.WithZ( 0 ).Length ).RadianToDegree();

	/// <summary>Turns <paramref name="from"/> toward <paramref name="to"/> (degrees) the short way, by at most <paramref name="step"/>.</summary>
	static float Approach( float from, float to, float step )
	{
		float delta = Angles.NormalizeAngle( to - from );
		return Angles.NormalizeAngle( from + Math.Clamp( delta, -step, step ) );
	}

	/// <summary>Draws the head's chain where the angles say, over the idle (every machine, before drawing).</summary>
	protected override void OnPreRender()
	{
		base.OnPreRender();
		var renderer = Renderer;
		// Falling too: an override stays where it was last put, so the head must keep up with the body
		if ( !renderer.IsValid() ) return;
		rig ??= UavLoader.RigOf( renderer.Model );
		if ( rig is null ) return;
		// The root as animated (its hover bob), so the head stays on the body: read relative to the model, placed with
		// the renderer
		if ( !renderer.TryGetBoneTransformLocal( UavModel.Root, out var local ) ) return;
		var place = renderer.WorldTransform.WithScale( 1f );
		var chain = ChainFrom( place.ToWorld( local ).WithScale( 1f ) );
		// The overrides land relative to the model, whatever the docs say: given world transforms the head was drawn at
		// twice the UAV's position (and turned by its yaw twice)
		renderer.SetBoneTransform( UavModel.Head, place.ToLocal( chain.Head ) );
		renderer.SetBoneTransform( UavModel.GunBase, place.ToLocal( chain.GunBase ) );
		renderer.SetBoneTransform( UavModel.GunEnd, place.ToLocal( chain.GunEnd ) );
		renderer.SetBoneTransform( UavModel.Camera, place.ToLocal( chain.Camera ) );
		UpdateEffects( chain );
	}
}
