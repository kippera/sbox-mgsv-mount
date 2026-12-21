namespace FoxEngine.Npc;

/// <summary>
/// A knocked-off helmet leaving its wearer's head (host): it starts inside his movement box, which would shove it out
/// of the top and keep it bouncing on him, so its collider waits until it has cleared the box (at most a second), and
/// then it is an ordinary physics prop.
/// </summary>
public sealed class LooseHelmet : Component
{
	/// <summary>His movement box.</summary>
	public BoxCollider Wearer { get; set; }

	/// <summary>The helmet's own collider, off until it is clear.</summary>
	public Collider Shell { get; set; }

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
		var half = Wearer.Scale * 0.5f + 8f; // and a margin for the helmet's own size
		return MathF.Abs( local.x ) < half.x && MathF.Abs( local.y ) < half.y && MathF.Abs( local.z ) < half.z;
	}
}
