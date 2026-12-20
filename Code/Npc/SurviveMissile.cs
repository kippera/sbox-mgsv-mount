using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// A missile a Survive creature or boss fired (stage 3c, <see cref="AttackKind.Missile"/>): it flies at its attack's
/// speed, turning toward its target by the attack's homing rate, and bursts on the first solid thing its path crosses,
/// within a metre of its target, or when its flight time runs out; the burst hurts everyone on the player's side within
/// the attack's radius, less toward the edge, as the Bomber's blast (<see cref="SurviveDamage.Blast"/>). A small dark
/// ball (networked, as the soldier's grenade) with a debug trail; only the host, which made it, moves it.
/// </summary>
[Title( "Survive Missile" ), Category( "Metal Gear Survive" ), Icon( "rocket_launch" )]
public sealed class SurviveMissile : Component
{
	GameObject shooter, target;
	BaseNpc npc;
	SurviveAttack attack;
	Vector3 velocity;
	TimeSince age;
	bool burst;
	/// <summary>The effect it bursts with (null: none, the Aerial's icicles; its debug trail and sphere show instead).</summary>
	string burstEffect;
	readonly List<GameObject> victims = new();

	/// <summary>Sets it flying (<see cref="SurviveGuns.Missile"/>).</summary>
	internal void Setup( GameObject from, BaseNpc firer, SurviveAttack fired, Vector3 way, GameObject at )
	{
		shooter = from;
		npc = firer;
		attack = fired;
		target = at;
		velocity = way.Normal * fired.Speed * SoldierSettings.Metre;
		age = 0;
		string set = from.IsValid() ? from.GetComponent<SurviveWanderer>()?.ProfileSet ?? from.GetComponent<SurviveBoss>()?.ProfileSet : null;
		burstEffect = Effects.SurviveEffects.MissileBurst( set );
	}

	/// <summary>The debug trail and burst sphere show: with mgsv_ai_debug, with effects off, or when it has no burst effect.</summary>
	bool ShowDebug => SoldierSettings.Debug || !Effects.FoxEffectSettings.Enabled || burstEffect is null;

	protected override void OnUpdate()
	{
		if ( IsProxy || burst ) return;
		// One never set flying (or whose owner changed hands without it) goes away rather than hang in the air
		if ( attack is null ) { GameObject.Destroy(); return; }
		float dt = Time.Delta;
		if ( dt <= 0 ) return;
		float metre = SoldierSettings.Metre;
		var position = WorldPosition;

		// Turns toward the target while it is still someone to hit
		bool tracking = target.IsValid() && BaseNpc.IsLiveTarget( target );
		if ( tracking && attack.Homing > 0 )
		{
			var want = SurviveDamage.Middle( target ) - position;
			if ( want.LengthSquared > 1f )
			{
				var from = Rotation.LookAt( velocity.Normal );
				var to = Rotation.LookAt( want.Normal );
				float angle = from.Distance( to );
				if ( angle > 0.01f )
					velocity = Rotation.Slerp( from, to, MathF.Min( 1f, attack.Homing * dt / angle ) ).Forward * velocity.Length;
			}
		}

		var next = position + velocity * dt;
		var ignore = shooter.IsValid() ? shooter.Root : GameObject;
		var trace = Scene.Trace.Ray( position, next ).IgnoreGameObjectHierarchy( ignore ).WithoutTags( "trigger", "debris" ).Run();
		if ( ShowDebug ) DebugOverlay.Line( position, trace.Hit ? trace.HitPosition : next, new Color( 1f, 0.75f, 0.4f, 0.8f ), 0.6f, default, false );

		if ( trace.Hit ) { Burst( trace.HitPosition - velocity.Normal * 4f ); return; }
		WorldPosition = next;
		// A proximity fuse on its target, and its fuel
		if ( tracking && next.Distance( SurviveDamage.Middle( target ) ) < 1f * metre ) { Burst( next ); return; }
		if ( age > attack.Flight ) Burst( next );
	}

	void Burst( Vector3 centre )
	{
		burst = true;
		var attacker = shooter.IsValid() ? shooter : GameObject;
		float radius = attack.Radius * SoldierSettings.Metre;
		if ( ShowDebug ) DebugOverlay.Sphere( new Sphere( centre, radius ), new Color( 1f, 0.55f, 0.15f, 0.6f ), 0.6f, default, false );
		// The burst: REX's own or the Gecko's, upright, turned the way it flew (none for the Aerial's icicles)
		if ( burstEffect is not null ) Effects.SurviveEffects.Broadcast( burstEffect, centre, Rotation.FromYaw( Rotation.LookAt( velocity.Normal ).Yaw() ) );
		SurviveDamage.Blast( Scene, attacker, npc.IsValid() ? npc : null, centre, radius, attack.Damage, victims );
		GameObject.Destroy();
	}
}
