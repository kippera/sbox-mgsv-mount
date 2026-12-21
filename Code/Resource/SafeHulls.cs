namespace FoxEngine.Resource;

/// <summary>
/// Collision hulls the engine keeps. s&amp;box's native hull builder silently drops some point sets: the Burkov's 49-point
/// hull (7.6 x 1.2 x 6 in) came out of <c>ModelBuilder.AddCollisionHull</c> as a physics part with no hull, only the
/// trace mesh, so the pistol fell through the floor. Each hull is tried on a throwaway model first; one the engine drops
/// is replaced by a simpler one: its points welded to a 1/8 in grid, then only the extremes in 26 directions, then the
/// box round it.
/// </summary>
internal static class SafeHulls
{
	const float Grid = 0.125f, MinThickness = 0.5f;

	/// <summary>
	/// A hull of <paramref name="points"/> (model space, inches) that the engine keeps, and how it was made ("as built",
	/// "welded", "26 extremes", "box"); null when not even the box is kept.
	/// </summary>
	public static List<Vector3> Accepted( List<Vector3> points, out string how )
	{
		foreach ( var (candidate, name) in Candidates( points ) )
		{
			if ( candidate.Count < 4 || !Kept( candidate ) ) continue;
			how = name;
			return candidate;
		}
		how = null;
		return null;
	}

	static IEnumerable<(List<Vector3>, string)> Candidates( List<Vector3> points )
	{
		yield return (points, "as built");
		yield return (Welded( points ), "welded");
		yield return (Extremes( points ), "26 extremes");
		yield return (Box( points ), "box");
	}

	/// <summary>True when a model made of just this hull has a hull.</summary>
	static bool Kept( List<Vector3> points )
	{
		try
		{
			var model = Model.Builder.AddCollisionHull( points ).Create();
			return model?.Physics?.Parts is { } parts && parts.Sum( p => p.Hulls.Count() ) > 0;
		}
		catch ( Exception e )
		{
			Log.Warning( $"hull check failed: {e.Message}" );
			return false;
		}
	}

	static List<Vector3> Welded( List<Vector3> points ) => points
		.Select( p => new Vector3( MathF.Round( p.x / Grid ) * Grid, MathF.Round( p.y / Grid ) * Grid, MathF.Round( p.z / Grid ) * Grid ) )
		.Distinct().ToList();

	/// <summary>The farthest point in each of the 26 directions to a cube's faces, edges and corners.</summary>
	static List<Vector3> Extremes( List<Vector3> points )
	{
		var picked = new HashSet<Vector3>();
		for ( int x = -1; x <= 1; x++ )
			for ( int y = -1; y <= 1; y++ )
				for ( int z = -1; z <= 1; z++ )
				{
					if ( x == 0 && y == 0 && z == 0 ) continue;
					var direction = new Vector3( x, y, z );
					picked.Add( points.MaxBy( p => Vector3.Dot( p, direction ) ) );
				}
		return picked.ToList();
	}

	/// <summary>The corners of the points' bounds, each side at least <see cref="MinThickness"/>.</summary>
	static List<Vector3> Box( List<Vector3> points )
	{
		var bounds = BBox.FromPoints( points );
		var centre = bounds.Center;
		var half = Vector3.Max( bounds.Size, new Vector3( MinThickness ) ) * 0.5f;
		var corners = new List<Vector3>();
		for ( int i = 0; i < 8; i++ )
			corners.Add( centre + new Vector3( ( i & 1 ) == 0 ? -half.x : half.x, ( i & 2 ) == 0 ? -half.y : half.y, ( i & 4 ) == 0 ? -half.z : half.z ) );
		return corners;
	}
}
