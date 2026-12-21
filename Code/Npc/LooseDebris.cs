namespace FoxEngine.Npc;

/// <summary>
/// Something thrown off an NPC (host): a knocked-off helmet, a shot-down UAV's wreck. It starts inside the NPC's
/// movement box, which would shove it out of the top and keep it bouncing, so its collider waits until it has cleared
/// the box (at most a second), and then it is an ordinary physics prop.
/// </summary>
public sealed class LooseDebris : Component
{
	/// <summary>The NPC's movement box.</summary>
	public BoxCollider Wearer { get; set; }

	/// <summary>The thrown object's own collider, off until it is clear.</summary>
	public Collider Shell { get; set; }

	/// <summary>Off <paramref name="from"/>: its collider waits till it is out of their box.</summary>
	public static void Release( GameObject go, Collider shell, GameObject from )
	{
		shell.Enabled = false;
		var loose = go.AddComponent<LooseDebris>();
		loose.Shell = shell;
		loose.Wearer = from.IsValid() ? from.GetComponentInChildren<BoxCollider>() : null;
	}

	TimeSince started;

	protected override void OnStart() => started = 0;

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( started < 1f && Inside() ) return;
		if ( Shell.IsValid() ) Shell.Enabled = true;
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
