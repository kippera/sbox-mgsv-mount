using Sandbox.Navigation;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>A place to take cover from a threat: low (he pops up over it) or high (he steps out to <see cref="Peek"/>).</summary>
public struct CoverSpot
{
	public Vector3 Position;
	public bool Low;
	public Vector3? Peek;
	public float Score;

	/// <summary>He can fire from it: over low cover, or round high cover from the peek point.</summary>
	public readonly bool CanFire => Low || Peek is not null;
}

/// <summary>How to look for cover: near himself, on the way to the enemy, or near a point (the end of a flank).</summary>
public enum CoverMode { Hold, Advance, Flank }

/// <summary>
/// Finds cover on the navigation mesh: points on rings around a centre, kept when the threat's eye can't see a crouched
/// soldier there (head and chest both blocked by something close in front of him), scored for being able to fire from
/// it, for lying toward the enemy, and against how far he has to run; the best few must be reachable by a short path.
/// </summary>
internal static class CoverFinder
{
	static readonly float[] Rings = { 3f, 6f, 9f, 12f, 16f, 20f };
	const int Yaws = 8;
	const float CrouchHead = 36f, Chest = 24f, StandingHead = 64f;

	static SceneTrace Sight( Scene scene, Vector3 from, Vector3 to, GameObject threat )
	{
		var trace = scene.Trace.Ray( from, to ).WithoutTags( "npc", "player", "playercontroller", "ragdoll", "trigger", "debris" );
		if ( threat.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( threat.Root );
		return trace;
	}

	/// <summary>True when <paramref name="point"/> (on the ground) hides a crouched soldier from <paramref name="threatEye"/>.</summary>
	internal static bool Hides( Scene scene, Vector3 point, Vector3 threatEye, GameObject threat )
	{
		foreach ( float height in new[] { CrouchHead, Chest } )
		{
			var target = point + Vector3.Up * height;
			var hit = Sight( scene, threatEye, target, threat ).Run();
			if ( !hit.Hit || hit.HitPosition.Distance( target ) > 2.5f * SoldierSettings.Metre ) return false;
		}
		return true;
	}

	static bool Sees( Scene scene, Vector3 point, Vector3 threatEye, GameObject threat ) =>
		!Sight( scene, threatEye, point + Vector3.Up * StandingHead, threat ).Run().Hit;

	internal static CoverSpot? Find( MgsvSoldier soldier, Vector3 threatPosition, GameObject threat, CoverMode mode, Vector3? near = null )
	{
		var scene = soldier.Scene;
		if ( soldier.Movement is not { } movement ) return null;
		float metre = SoldierSettings.Metre;
		var threatEye = threat.IsValid() ? BaseNpc.CalculateEyePosition( threat ) : threatPosition + Vector3.Up * 64f;
		var origin = soldier.WorldPosition;
		var toEnemy = ( threatPosition - origin ).WithZ( 0 );
		float enemyDistance = toEnemy.Length;
		var toEnemyDir = enemyDistance > 1f ? toEnemy / enemyDistance : soldier.WorldRotation.Forward;

		var centre = mode switch
		{
			CoverMode.Advance => origin + toEnemyDir * MathF.Min( Game.Random.Float( 4f, 12f ) * metre, enemyDistance * 0.5f ),
			CoverMode.Flank when near is { } point => point,
			_ => origin,
		};

		float maxMove = SoldierSettings.CoverMaxMove * metre;
		float minEnemy = SoldierSettings.CoverMinEnemy * metre;
		float maxRing = SoldierSettings.CoverRadius * metre;
		var candidates = new List<CoverSpot>();
		float spin = Game.Random.Float( 0f, 360f / Yaws );
		foreach ( float ring in Rings )
		{
			if ( ring * metre > maxRing ) break;
			for ( int y = 0; y < Yaws; y++ )
			{
				var offset = Rotation.FromYaw( spin + y * 360f / Yaws ).Forward * ring * metre;
				if ( movement.ProjectPoint( centre + offset ) is not { } point ) continue;
				if ( point.Distance( threatPosition ) < minEnemy || point.Distance( origin ) > maxMove ) continue;
				if ( SquadSystem.Claimed( soldier, point ) ) continue;
				candidates.Add( new CoverSpot { Position = point } );
				if ( candidates.Count >= 24 ) break;
			}
			if ( candidates.Count >= 24 ) break;
		}

		var scored = new List<CoverSpot>();
		foreach ( var candidate in candidates )
		{
			var spot = candidate;
			if ( !Hides( scene, spot.Position, threatEye, threat ) ) continue;
			spot.Low = Sees( scene, spot.Position, threatEye, threat );
			if ( !spot.Low )
			{
				var side = Vector3.Cross( ( threatPosition - spot.Position ).WithZ( 0 ).Normal, Vector3.Up );
				foreach ( float sign in new[] { 1f, -1f } )
				{
					var peek = spot.Position + side * sign * 1.2f * metre;
					if ( movement.ProjectPoint( peek ) is { } snapped && Sees( scene, snapped, threatEye, threat ) ) { spot.Peek = snapped; break; }
				}
			}
			float travel = spot.Position.Distance( origin ) / metre;
			var toSpot = ( spot.Position - origin ).WithZ( 0 );
			float score = ( spot.CanFire ? 3f : 0f ) - 0.15f * travel;
			if ( toSpot.Length > 1f && Vector3.Dot( toSpot.Normal, toEnemyDir ) > 0 ) score += 2f;
			if ( mode == CoverMode.Advance ) score += 0.3f * ( enemyDistance - spot.Position.Distance( threatPosition ) ) / metre;
			spot.Score = score;
			scored.Add( spot );
		}

		foreach ( var spot in scored.OrderByDescending( s => s.Score ).Take( 3 ) )
			if ( Reachable( scene, origin, spot.Position ) ) return spot;
		return null;
	}

	/// <summary>A complete path, not much longer than the straight line.</summary>
	internal static bool Reachable( Scene scene, Vector3 from, Vector3 to, float stretch = 1.6f )
	{
		if ( scene.NavMesh is null ) return true;
		var path = scene.NavMesh.CalculatePath( new CalculatePathRequest { Start = from, Target = to } );
		if ( path.Status != NavMeshPathStatus.Complete ) return false;
		float length = 0;
		var last = from;
		foreach ( var point in path.Points )
		{
			length += last.Distance( point.Position );
			last = point.Position;
		}
		return length <= MathF.Max( 2f * SoldierSettings.Metre, from.Distance( to ) * stretch );
	}
}
