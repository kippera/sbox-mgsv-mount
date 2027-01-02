using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace FoxEngine.Npc;

/// <summary>
/// How a walker sets off. The engine's mover has an NPC at full speed in a tenth of a second and going its way before it has
/// turned there, so it slid until its legs had caught up. This lets its top speed grow from a slow step instead, and keeps
/// it low until it faces where it goes. Host, each fixed step: the crowd is steered right after the components' own step,
/// by the top speed the agent has then (the mover sets the full one back each frame). Slowing down is left as it is.
/// </summary>
internal struct NpcStride
{
	/// <summary>The speed it sets off at (inches a second): over the 20 from which the mover counts it as moving, and turns it.</summary>
	const float SetOff = 26f;

	/// <summary>How fast it may go while its back is to its way, of its full speed.</summary>
	const float Backward = 0.15f;

	float most, now;
	TimeSince sinceSetOff;

	/// <summary>
	/// How fast its legs should go: the speed the mover tells everyone (<paramref name="told"/>) is smoothed and lags behind as
	/// it sets off, so on the host its body's own is taken meanwhile.
	/// </summary>
	public readonly float Pace( float told ) => most > 0f && sinceSetOff < 1.5f ? MathF.Max( told, now ) : told;

	/// <summary><paramref name="gain"/>: inches a second, each second; <paramref name="turns"/>: it goes the way it faces (not strafing or stepping back).</summary>
	public void Step( BaseNpc npc, float gain, bool turns )
	{
		if ( npc.Movement is not NavigationLayer mover || npc.GetComponent<NavMeshAgent>() is not { Enabled: true } agent ) return;
		if ( mover.MoveTarget is null || agent.IsTraversingLink )
		{
			most = SetOff;
			now = 0f;
			sinceSetOff = 0;
			return;
		}
		float full = agent.MaxSpeed;
		// No faster than it gets along: held up by something, it sets off anew. (The mover pushes its body along, or else the agent does)
		now = ( !agent.UpdatePosition && npc.GetComponent<Rigidbody>() is { } body ? body.Velocity : agent.Velocity ).WithZ( 0 ).Length;
		most = MathF.Max( MathF.Min( most, now + gain * 0.2f ) + gain * Time.Delta, SetOff );
		float limit = most;
		if ( turns && agent.WishVelocity.WithZ( 0 ) is { Length: > 1f } way )
		{
			float facing = npc.WorldRotation.Forward.WithZ( 0 ).Normal.Dot( way.Normal );
			// Full from 45 degrees off
			limit = MathF.Min( limit, full * MathX.Lerp( Backward, 1f, Math.Clamp( ( facing + 0.2f ) / 0.9f, 0f, 1f ) ) );
		}
		limit = MathF.Max( limit, SetOff );
		if ( limit < full ) agent.MaxSpeed = limit;
	}
}
