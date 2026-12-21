namespace FoxEngine.Npc;

/// <summary>
/// Something thrown off an NPC (host): a knocked-off helmet, a shot-down UAV's wreck. It starts inside the NPC's
/// movement box, which would shove it out of the top, so until it has cleared the box (at most a second, or sooner if
/// it hits something) it flies on its own, its collider a trigger and no rigidbody; then the collider turns solid and
/// a rigidbody takes over at the same velocity and spin, an ordinary physics prop from there.
/// <para>
/// The rigidbody is added only once the collider is solid and built: a rigidbody enabled while its object has no solid
/// collider (a ModelCollider given its model after it was enabled, or one switched off) isn't simulated, and kept the
/// thrown velocity with no gravity: helmets and wrecks floated off, spinning for ever.
/// </para>
/// </summary>
public sealed class LooseDebris : Component
{
	/// <summary>The NPC's movement box.</summary>
	public BoxCollider Wearer { get; set; }

	/// <summary>The thrown object's own collider: a trigger while it flies, solid after.</summary>
	public Collider Shell { get; set; }

	public Vector3 Velocity { get; set; }
	public Vector3 Spin { get; set; }
	public float Mass { get; set; }
	public bool Ccd { get; set; }

	const float MaxFlight = 1f;

	/// <summary>
	/// Throws <paramref name="go"/> off <paramref name="from"/>. Call it on a disabled object whose collider already has
	/// its model; it enables the object (and network-spawns it when <paramref name="network"/>).
	/// </summary>
	public static void Throw( GameObject go, Collider shell, GameObject from, Vector3 velocity, Vector3 spin, float mass, bool ccd = false, bool network = true )
	{
		shell.IsTrigger = true;
		var loose = go.AddComponent<LooseDebris>();
		loose.Shell = shell;
		loose.Wearer = from.IsValid() ? from.GetComponentInChildren<BoxCollider>() : null;
		loose.Velocity = velocity;
		loose.Spin = spin;
		loose.Mass = mass;
		loose.Ccd = ccd;
		go.Enabled = true;
		if ( network ) go.NetworkSpawn();
	}

	TimeSince started;

	protected override void OnStart() => started = 0;

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		float dt = Time.Delta;
		var from = WorldPosition;
		var to = from + Velocity * dt;
		bool hit = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( Wearer?.GameObject?.Root )
			.WithoutTags( "trigger", "debris" ).Run().Hit;
		if ( !hit && started < MaxFlight && Inside() )
		{
			// On its own: falling and tumbling
			Velocity += Scene.PhysicsWorld.Gravity * dt;
			WorldPosition = to;
			if ( Spin.LengthSquared > 1e-6f )
				WorldRotation = Rotation.FromAxis( Spin.Normal, ( Spin.Length * dt ).RadianToDegree() ) * WorldRotation;
			return;
		}
		Land();
	}

	/// <summary>Solid, and a rigidbody carries on at its velocity and spin.</summary>
	void Land()
	{
		if ( Shell.IsValid() ) Shell.IsTrigger = false;
		var body = GetOrAddComponent<Rigidbody>();
		if ( Mass > 0 ) body.MassOverride = Mass;
		body.EnhancedCcd = Ccd;
		body.Velocity = Velocity;
		body.AngularVelocity = Spin;
		Destroy();
	}

	bool Inside()
	{
		if ( !Wearer.IsValid() ) return false;
		var local = Wearer.WorldTransform.PointToLocal( WorldPosition ) - Wearer.Center;
		var half = Wearer.Scale * 0.5f + 8f; // and a margin for its own size
		return MathF.Abs( local.x ) < half.x && MathF.Abs( local.y ) < half.y && MathF.Abs( local.z ) < half.z;
	}
}
