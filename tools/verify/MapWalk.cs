using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// How far one gets on foot from where a level begins, doors open: everything solid is put into voxels and flooded.
/// MAP_WALK=z,x,metres (Fox) says round where and how far; FMDL_OUT also gets a picture of it (walk_&lt;id&gt;.ppm), one shade a height.
/// </summary>
static class MapWalk
{
	const float Cell = 0.2f, Step = 0.1f, Climb = 0.5f, Tall = 1.7f;

	public static void Run( string id, Vector3 start, IEnumerable<Vector3[]> solids, float middleX, float middleY, float reach, string folder )
	{
		int across = (int)(reach * 2 / Cell);
		float left = middleX - reach, low = middleY - reach;
		var filled = new HashSet<long>();
		var floors = new HashSet<long>();
		long Key( int x, int y, int z ) => ((long)(z + 20000) << 32) | (uint)(y * across + x);
		int count = 0;
		foreach ( var solid in solids )
			for ( int t = 0; t + 2 < solid.Length; t += 3 )
			{
				Vector3 a = solid[t] / FmdlCoordinates.Scale, b = solid[t + 1] / FmdlCoordinates.Scale, c = solid[t + 2] / FmdlCoordinates.Scale;
				if ( MathF.Max( a.X, MathF.Max( b.X, c.X ) ) < left || MathF.Min( a.X, MathF.Min( b.X, c.X ) ) > left + reach * 2 || MathF.Max( a.Y, MathF.Max( b.Y, c.Y ) ) < low || MathF.Min( a.Y, MathF.Min( b.Y, c.Y ) ) > low + reach * 2 ) continue;
				count++;
				var n = Vector3.Cross( b - a, c - a );
				bool floor = MathF.Abs( n.Z ) > 0.65f * n.Length();
				int along = Math.Max( 1, (int)MathF.Ceiling( MathF.Max( (b - a).Length(), (c - a).Length() ) / 0.09f ) );
				for ( int i = 0; i <= along; i++ )
					for ( int j = 0; j <= along - i; j++ )
					{
						var p = a + (b - a) * ((float)i / along) + (c - a) * ((float)j / along);
						int x = (int)((p.X - left) / Cell), y = (int)((p.Y - low) / Cell);
						if ( p.X < left || p.Y < low || x >= across || y >= across ) continue;
						long key = Key( x, y, (int)MathF.Floor( p.Z / Step ) );
						filled.Add( key );
						if ( floor ) floors.Add( key );
					}
			}

		bool Stands( int x, int y, int z )
		{
			if ( !floors.Contains( Key( x, y, z ) ) ) return false;
			for ( int up = (int)(Climb / Step) + 1; up <= Tall / Step; up++ )
				for ( int dx = -1; dx <= 1; dx++ )
					for ( int dy = -1; dy <= 1; dy++ )
						if ( filled.Contains( Key( x + dx, y + dy, z + up ) ) ) return false;
			return true;
		}

		var seen = new HashSet<long>();
		var queue = new Queue<(int X, int Y, int Z)>();
		var best = new float[across * across];
		Array.Fill( best, float.MinValue );
		int sx = (int)((start.X / FmdlCoordinates.Scale - left) / Cell), sy = (int)((start.Y / FmdlCoordinates.Scale - low) / Cell), sz = (int)MathF.Floor( start.Z / FmdlCoordinates.Scale / Step );
		for ( int z = sz + 3; z > sz - 20 && queue.Count == 0; z-- ) if ( Stands( sx, sy, z ) ) queue.Enqueue( (sx, sy, z) );
		bool stood = queue.Count > 0;
		foreach ( var q in queue ) seen.Add( Key( q.X, q.Y, q.Z ) );
		while ( queue.Count > 0 )
		{
			var (x, y, z) = queue.Dequeue();
			best[y * across + x] = MathF.Max( best[y * across + x], z * Step );
			foreach ( var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) } )
			{
				int nx = x + dx, ny = y + dy;
				if ( nx < 1 || ny < 1 || nx >= across - 1 || ny >= across - 1 ) continue;
				// Falling down to three metres is all right
				for ( int nz = z + (int)(Climb / Step); nz >= z - 30; nz-- )
				{
					if ( !filled.Contains( Key( nx, ny, nz ) ) ) continue;
					if ( Stands( nx, ny, nz ) && seen.Add( Key( nx, ny, nz ) ) ) queue.Enqueue( (nx, ny, nz) );
					if ( nz <= z ) break;
				}
			}
		}
		var reached = Enumerable.Range( 0, best.Length ).Where( i => best[i] > float.MinValue ).ToList();
		Console.WriteLine( $"     walk {id}: {count} triangles, {(stood ? "" : "no floor at the start, ")}{reached.Count * Cell * Cell:0} m2 reached"
			+ (reached.Count > 0 ? $", Fox z {left + reached.Min( i => i / 1 % across ) * Cell:0} to {left + reached.Max( i => i % across ) * Cell:0}, x {low + reached.Min( i => i / across ) * Cell:0} to {low + reached.Max( i => i / across ) * Cell:0}, heights {reached.Min( i => best[i] ):0.0} to {reached.Max( i => best[i] ):0.0}" : "") );
		if ( folder == null || reached.Count == 0 ) return;
		float bottom = reached.Min( i => best[i] ), top = MathF.Max( bottom + 1, reached.Max( i => best[i] ) );
		using var stream = File.Create( Path.Combine( folder, $"walk_{id}.ppm" ) );
		stream.Write( System.Text.Encoding.ASCII.GetBytes( $"P6\n{across} {across}\n255\n" ) );
		var row = new byte[across * 3];
		for ( int x = 0; x < across; x++ )
		{
			for ( int y = 0; y < across; y++ )
			{
				float z = best[y * across + x], share = (z - bottom) / (top - bottom);
				bool here = Math.Abs( x - sx ) < 3 && Math.Abs( y - sy ) < 3;
				row[y * 3] = here ? (byte)255 : z == float.MinValue ? (byte)0 : (byte)(60 + 195 * share);
				row[y * 3 + 1] = here ? (byte)0 : z == float.MinValue ? (byte)0 : (byte)(200 - 100 * share);
				row[y * 3 + 2] = here ? (byte)0 : z == float.MinValue ? (byte)0 : (byte)(255 - 215 * share);
			}
			stream.Write( row );
		}
	}
}
