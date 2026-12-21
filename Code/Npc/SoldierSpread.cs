namespace FoxEngine.Npc;

/// <summary>
/// Keeps soldiers from bunching: where several head for one spot, each takes his own point round it, at least
/// <see cref="SoldierSettings.SpreadGap"/> from every other soldier and from where they are heading (<see cref="MgsvSoldier.Goal"/>),
/// on his own side of it where he can, and reachable on the navigation mesh.
/// </summary>
internal static class SoldierSpread
{
	/// <summary>A point for <paramref name="soldier"/> near <paramref name="target"/>: the spot itself if it is free, else round it from <paramref name="ringMetres"/> out.</summary>
	public static Vector3 Near( MgsvSoldier soldier, Vector3 target, float ringMetres )
	{
		float metre = SoldierSettings.Metre;
		float gap = MathF.Max( 0f, SoldierSettings.SpreadGap ) * metre;
		var taken = new List<Vector3>();
		foreach ( var other in soldier.Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( other == soldier || other.Health <= 0 ) continue;
			taken.Add( other.WorldPosition );
			if ( other.Goal is { } goal ) taken.Add( goal );
		}
		bool Free( Vector3 p ) => taken.TrueForAll( t => t.WithZ( 0 ).Distance( p.WithZ( 0 ) ) >= gap );

		var result = target;
		if ( gap > 0 && !Free( target ) )
		{
			var away = ( soldier.WorldPosition - target ).WithZ( 0 );
			float baseYaw = away.Length > 1f ? MathF.Atan2( away.y, away.x ) * 180f / MathF.PI : Game.Random.Float( 0f, 360f );
			bool found = false;
			foreach ( float ring in new[] { ringMetres, ringMetres * 1.6f, ringMetres * 2.3f } )
			{
				// His own side first, then further round either way
				for ( int k = 0; k < 12 && !found; k++ )
				{
					float yaw = baseYaw + ( k % 2 == 0 ? 1 : -1 ) * ( ( k + 1 ) / 2 ) * 30f;
					var point = target + Rotation.FromYaw( yaw ).Forward * ring * metre;
					if ( soldier.Scene.NavMesh.GetClosestPoint( point ) is not Vector3 snapped ) continue;
					if ( snapped.WithZ( 0 ).Distance( point.WithZ( 0 ) ) > 1.5f * metre || !Free( snapped ) ) continue;
					result = snapped;
					found = true;
				}
				if ( found ) break;
			}
		}
		soldier.Goal = result;
		return result;
	}

	/// <summary>
	/// Another soldier of his side, nearer <paramref name="point"/> than he is, already going to check about the same
	/// spot: then he covers rather than walks up too.
	/// </summary>
	public static bool SomeoneElseChecks( MgsvSoldier soldier, Vector3 point )
	{
		float near = 6f * SoldierSettings.Metre;
		float mine = soldier.WorldPosition.Distance( point );
		foreach ( var other in soldier.Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( other == soldier || other.Health <= 0 || other.KnockedOut || other.Faction != soldier.Faction ) continue;
			if ( other.CheckPoint is not { } theirs || theirs.Distance( point ) > near ) continue;
			if ( other.WorldPosition.Distance( point ) < mine ) return true;
		}
		return false;
	}
}
