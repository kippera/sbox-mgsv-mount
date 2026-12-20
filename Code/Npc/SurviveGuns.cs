using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// What a Survive creature or boss fires (stage 3c), shared by <see cref="SurviveWanderer"/> and <see cref="SurviveBoss"/>:
/// where a round or a missile leaves from (a <see cref="MuzzlePoint"/> on one of the model's bones, carried by its
/// animation), a hitscan round with a tracer, and a missile (<see cref="SurviveMissile"/>). Only the player's side is hurt
/// (<see cref="SurviveDamage.IsFoe"/>). Host only; the tracers are debug lines, as the soldier's.
/// </summary>
internal static class SurviveGuns
{
	/// <summary>
	/// Where <paramref name="point"/> is on <paramref name="renderer"/>'s posed model now, and the way it fires; false when
	/// the model has no such bone (the caller falls back to its own front).
	/// </summary>
	public static bool Muzzle( SkinnedModelRenderer renderer, MuzzlePoint point, out Vector3 position, out Vector3 forward )
	{
		position = default;
		forward = default;
		if ( !renderer.IsValid() || point is null ) return false;
		if ( !renderer.TryGetBoneTransform( point.Bone, out var bone ) && !renderer.TryGetBoneTransform( point.HashedBone, out bone ) ) return false;
		var offset = point.EngineOffset;
		var way = point.EngineForward;
		position = bone.PointToWorld( new Vector3( offset.X, offset.Y, offset.Z ) );
		forward = ( bone.Rotation * new Vector3( way.X, way.Y, way.Z ) ).Normal;
		return true;
	}

	/// <summary>The way a Fox-axis direction in <paramref name="point"/>'s bone frame points now (false with no such bone).</summary>
	public static bool Axis( SkinnedModelRenderer renderer, MuzzlePoint point, System.Numerics.Vector3 foxAxis, out Vector3 way )
	{
		way = default;
		if ( !renderer.IsValid() || point is null ) return false;
		if ( !renderer.TryGetBoneTransform( point.Bone, out var bone ) && !renderer.TryGetBoneTransform( point.HashedBone, out bone ) ) return false;
		var axis = FmdlCoordinates.Direction( foxAxis );
		way = ( bone.Rotation * new Vector3( axis.X, axis.Y, axis.Z ) ).Normal;
		return true;
	}

	/// <summary>The attack's muzzle for round <paramref name="round"/> (they take turns), or false with none or no bone.</summary>
	public static bool Muzzle( SkinnedModelRenderer renderer, SurviveAttack attack, int round, out Vector3 position, out Vector3 forward )
	{
		position = default;
		forward = default;
		if ( attack.Muzzles.Length == 0 ) return false;
		return Muzzle( renderer, attack.Muzzles[( round % attack.Muzzles.Length + attack.Muzzles.Length ) % attack.Muzzles.Length], out position, out forward );
	}

	/// <summary>
	/// One hitscan round from <paramref name="muzzle"/> at <paramref name="aim"/>, strayed up to <paramref name="spread"/>
	/// degrees, reaching <paramref name="range"/> inches, with a tracer. Hurts only one of the player's side it hits
	/// (<paramref name="npc"/>'s foes; a boss, with none, the Monster faction's).
	/// </summary>
	public static void Round( Component shooter, BaseNpc npc, Vector3 muzzle, Vector3 aim, float spread, float range, float damage, Color colour )
	{
		var direction = ( Rotation.LookAt( ( aim - muzzle ).Normal ) * Rotation.From( Game.Random.Float( -spread, spread ), Game.Random.Float( -spread, spread ), 0 ) ).Forward;
		var end = muzzle + direction * range;
		var trace = shooter.Scene.Trace.Ray( muzzle, end ).IgnoreGameObjectHierarchy( shooter.GameObject.Root ).UseHitboxes().Run();
		if ( trace.Hit ) end = trace.HitPosition;
		// The tracer is a debug line (the muzzle flash is the game's effect, see the callers)
		if ( SoldierSettings.Debug || !Effects.FoxEffectSettings.Enabled ) shooter.DebugOverlay.Line( muzzle, end, colour, 0.05f, default, false );

		if ( !trace.Hit || !trace.GameObject.IsValid() ) return;
		var root = trace.GameObject.GetComponentInParent<BaseNpc>()?.GameObject ?? trace.GameObject.GetComponentInParent<PlayerController>()?.GameObject;
		if ( !SurviveDamage.IsFoe( npc, root ) ) return;
		var damageable = trace.GameObject.GetComponentInParent<Component.IDamageable>();
		if ( damageable is null ) return;
		float amount = damage * WandererSettings.DamageScale;
		if ( amount <= 0 ) return;
		damageable.OnDamage( new DamageInfo( amount, shooter.GameObject, null ) { Origin = muzzle, Position = trace.HitPosition, Normal = trace.Normal, Shape = trace.Shape } );
	}

	/// <summary>
	/// Launches one of <paramref name="attack"/>'s missiles from <paramref name="muzzle"/> along <paramref name="forward"/>,
	/// lofted by the attack's <see cref="SurviveAttack.Loft"/> and turned toward <paramref name="target"/> flat.
	/// </summary>
	public static SurviveMissile Missile( Component shooter, BaseNpc npc, SurviveAttack attack, Vector3 muzzle, Vector3 forward, GameObject target )
	{
		// The tube's way, swung flat toward the target (a launcher on a statue may not face it all the way), then lofted
		var flat = forward.WithZ( 0 );
		if ( target.IsValid() )
		{
			var toward = ( SurviveDamage.Middle( target ) - muzzle ).WithZ( 0 );
			if ( toward.LengthSquared > 1f ) flat = toward;
		}
		if ( flat.LengthSquared < 0.0001f ) flat = shooter.WorldRotation.Forward.WithZ( 0 );
		var way = Rotation.LookAt( flat.Normal ) * Rotation.FromPitch( -attack.Loft );

		// A small dark ball every client sees, as the soldier's grenade; only the host moves it
		var go = new GameObject( true, "survive_missile" );
		go.WorldPosition = muzzle;
		go.Tags.Add( "debris" );
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = Model.Sphere;
		renderer.Tint = new Color( 0.3f, 0.3f, 0.28f );
		go.WorldScale = 0.12f;
		var missile = go.AddComponent<SurviveMissile>();
		missile.Setup( shooter.GameObject, npc, attack, way.Forward, target );
		go.NetworkSpawn();
		return missile;
	}
}
