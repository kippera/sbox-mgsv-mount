namespace FoxEngine.Npc;

/// <summary>
/// Something thrown off an NPC (host): a knocked-off helmet, a shot-down UAV's wreck, as an ordinary physics prop that
/// doesn't collide with NPCs or players. It is tagged "nocollide_props" (the sandbox's no-collide tag: world and bullets
/// only), so starting inside the NPC's own movement box doesn't shove it out of the top. Built as the sandbox's spawner
/// builds props: everything added to a disabled object, then enabled, then thrown.
/// </summary>
public sealed class LooseDebris : Component
{
	/// <summary>
	/// Throws <paramref name="go"/>, a disabled object with its renderer, at <paramref name="velocity"/>: adds its model's
	/// collider and a rigidbody, enables it and network-spawns it when <paramref name="network"/>.
	/// </summary>
	public static Rigidbody Throw( GameObject go, Model model, Vector3 velocity, Vector3 spin, float mass, bool ccd = false, bool network = true )
	{
		go.Tags.Add( "debris", "nocollide_props" );
		// The model's hull, or its box when it has none (a shapeless body has no mass and gravity doesn't move it)
		if ( model.Physics?.Parts?.Sum( p => p.Hulls.Count() ) > 0 ) go.AddComponent<ModelCollider>().Model = model;
		else
		{
			var box = go.AddComponent<BoxCollider>();
			box.Scale = Vector3.Max( model.Bounds.Size, 4f );
			box.Center = model.Bounds.Center;
		}
		var body = go.AddComponent<Rigidbody>();
		if ( mass > 0 ) body.MassOverride = mass;
		body.EnhancedCcd = ccd;
		go.AddComponent<LooseDebris>().start = go.WorldPosition;
		go.Enabled = true;
		if ( network ) go.NetworkSpawn();
		body.Velocity = velocity;
		body.AngularVelocity = spin;
		return body;
	}

	Vector3 start;
	TimeSince since;

	protected override void OnStart() => since = 0;

	/// <summary>A check that it falls: one log line if it is still climbing after two seconds, then it goes.</summary>
	protected override void OnFixedUpdate()
	{
		if ( since < 2f ) return;
		var body = GetComponent<Rigidbody>();
		if ( !IsProxy && body.IsValid() && WorldPosition.z > start.z + 30f && body.Velocity.z > -1f )
		{
			var pb = body.PhysicsBody;
			Log.Warning( $"{GameObject.Name}: thrown debris isn't falling (risen {WorldPosition.z - start.z:0} in 2 s): "
				+ $"physics body {( pb is null ? "none" : $"{pb.BodyType}, motion {pb.MotionEnabled}, gravity {pb.GravityEnabled} x{pb.GravityScale}, mass {pb.Mass:0.0}, shapes {pb.ShapeCount}, model hulls {GetComponent<ModelCollider>()?.Model?.Physics?.Parts?.Sum( p => p.Hulls.Count() ) ?? -1}, velocity {pb.Velocity:0}" )}; "
				+ $"world gravity {Scene.PhysicsWorld.Gravity}" );
		}
		Destroy();
	}
}
