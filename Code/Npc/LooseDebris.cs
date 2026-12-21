namespace FoxEngine.Npc;

/// <summary>
/// Something thrown off an NPC (host): a knocked-off helmet, a shot-down UAV's wreck, as an ordinary physics prop that
/// lands on whatever is solid. While it is still inside the NPC's own movement box (at most a second) it is tagged
/// "nocollide_props" (the sandbox's no-collide tag: only things tagged "world", and bullets), so the box doesn't shove
/// it out of the top; then the tag goes, since a floor not tagged "world" (a spawned or construct floor) would let it
/// fall through. Built as the sandbox's spawner builds props: everything added to a disabled object, then enabled,
/// then thrown.
/// </summary>
public sealed class LooseDebris : Component
{
	/// <summary>
	/// Throws <paramref name="go"/>, a disabled object with its renderer, at <paramref name="velocity"/>: adds its model's
	/// collider and a rigidbody, enables it and network-spawns it when <paramref name="network"/>. <paramref name="from"/>
	/// is the NPC it comes off, whose movement box it ignores until it is out of it.
	/// </summary>
	public static Rigidbody Throw( GameObject go, Model model, Vector3 velocity, Vector3 spin, float mass, bool ccd = false, bool network = true, GameObject from = null )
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
		var loose = go.AddComponent<LooseDebris>();
		loose.start = go.WorldPosition;
		loose.wearer = from.IsValid() ? from.GetComponentInChildren<BoxCollider>() : null;
		go.Enabled = true;
		if ( network ) go.NetworkSpawn();
		body.Velocity = velocity;
		body.AngularVelocity = spin;
		return body;
	}

	Vector3 start;
	BoxCollider wearer;
	TimeSince since;

	protected override void OnStart() => since = 0;

	/// <summary>
	/// Out of the NPC's box (or after a second): an ordinary prop that collides with everything solid. Then a check that
	/// it falls: one log line if it is still climbing after two seconds, then this goes.
	/// </summary>
	protected override void OnFixedUpdate()
	{
		if ( !IsProxy && GameObject.Tags.Has( "nocollide_props" ) && ( since > 1f || !Inside() ) ) GameObject.Tags.Remove( "nocollide_props" );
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

	/// <summary>Still inside the NPC's movement box (with a margin for its own size).</summary>
	bool Inside()
	{
		if ( !wearer.IsValid() || !wearer.Enabled ) return false;
		var local = wearer.WorldTransform.PointToLocal( WorldPosition ) - wearer.Center;
		var half = wearer.Scale * 0.5f + 8f;
		return MathF.Abs( local.x ) < half.x && MathF.Abs( local.y ) < half.y && MathF.Abs( local.z ) < half.z;
	}
}
