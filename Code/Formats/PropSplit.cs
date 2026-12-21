using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// Cuts a <see cref="PropGeometry"/> into parts by its loose pieces: every set of triangles that share corners (welded by
	/// position, so texture seams don't split a piece) goes whole to the part a classifier picks from the piece's box. For a
	/// model the game builds as one static mesh that ought to move in pieces (the Battle Gear: hull, turret, railgun).
	/// Engine-neutral.
	/// </summary>
	public static class PropSplit
	{
		/// <summary>A loose piece's box (s&amp;box space): its corners and how many triangles it has.</summary>
		public readonly struct Piece
		{
			public readonly Vector3 Min, Max;
			public readonly int Triangles;
			public Vector3 Centre => ( Min + Max ) * 0.5f;
			public Piece( Vector3 min, Vector3 max, int triangles ) { Min = min; Max = max; Triangles = triangles; }
		}

		/// <summary>
		/// Splits <paramref name="geometry"/> into <paramref name="parts"/> geometries; <paramref name="classify"/> gives each
		/// loose piece's part (out of range drops it). Each part keeps its batches' surfaces, its own solid surface and box,
		/// and is moved by minus <paramref name="origins"/>[part] (so a part can turn about its own origin), when given.
		/// </summary>
		public static PropGeometry[] Split( PropGeometry geometry, int parts, Func<Piece, int> classify, Vector3[] origins = null )
		{
			// Weld corners by position across every batch
			var keys = new Dictionary<(int, int, int), int>();
			var firsts = new List<int>();
			int total = 0;
			foreach ( var batch in geometry.Batches )
			{
				firsts.Add( total );
				total += batch.Positions.Count;
			}
			var welded = new int[total];
			var parent = new List<int>();
			for ( int b = 0; b < geometry.Batches.Count; b++ )
			{
				var batch = geometry.Batches[b];
				for ( int i = 0; i < batch.Positions.Count; i++ )
				{
					var p = batch.Positions[i];
					var key = ((int)MathF.Round( p.X * 50f ), (int)MathF.Round( p.Y * 50f ), (int)MathF.Round( p.Z * 50f ));
					if ( !keys.TryGetValue( key, out int id ) )
					{
						id = parent.Count;
						keys[key] = id;
						parent.Add( id );
					}
					welded[firsts[b] + i] = id;
				}
			}
			int Find( int a )
			{
				while ( parent[a] != a )
				{
					parent[a] = parent[parent[a]];
					a = parent[a];
				}
				return a;
			}
			void Union( int a, int b )
			{
				a = Find( a );
				b = Find( b );
				if ( a != b ) parent[a] = b;
			}
			for ( int b = 0; b < geometry.Batches.Count; b++ )
			{
				var indices = geometry.Batches[b].Indices;
				int first = firsts[b];
				for ( int t = 0; t + 2 < indices.Count; t += 3 )
				{
					Union( welded[first + indices[t]], welded[first + indices[t + 1]] );
					Union( welded[first + indices[t]], welded[first + indices[t + 2]] );
				}
			}

			// Each piece's box, then its part
			var boxes = new Dictionary<int, (Vector3 Min, Vector3 Max, int Count)>();
			for ( int b = 0; b < geometry.Batches.Count; b++ )
			{
				var batch = geometry.Batches[b];
				for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
				{
					int root = Find( welded[firsts[b] + batch.Indices[t]] );
					var box = boxes.TryGetValue( root, out var known ) ? known : (new Vector3( float.MaxValue ), new Vector3( float.MinValue ), 0);
					for ( int k = 0; k < 3; k++ )
					{
						var p = batch.Positions[batch.Indices[t + k]];
						box.Item1 = Vector3.Min( box.Item1, p );
						box.Item2 = Vector3.Max( box.Item2, p );
					}
					box.Item3++;
					boxes[root] = box;
				}
			}
			var partOf = new Dictionary<int, int>();
			foreach ( var (root, box) in boxes ) partOf[root] = classify( new Piece( box.Min, box.Max, box.Count ) );

			// The parts: each batch's triangles of that part, its vertices renumbered
			var result = new PropGeometry[parts];
			for ( int part = 0; part < parts; part++ )
			{
				var shift = origins is not null && part < origins.Length ? origins[part] : Vector3.Zero;
				var outGeometry = new PropGeometry();
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				for ( int b = 0; b < geometry.Batches.Count; b++ )
				{
					var batch = geometry.Batches[b];
					PropBatch piece = null;
					var renumber = new Dictionary<int, int>();
					for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
					{
						if ( partOf[Find( welded[firsts[b] + batch.Indices[t]] )] != part ) continue;
						piece ??= new PropBatch { Surface = batch.Surface };
						for ( int k = 0; k < 3; k++ )
						{
							int from = batch.Indices[t + k];
							if ( !renumber.TryGetValue( from, out int to ) )
							{
								to = piece.Positions.Count;
								renumber[from] = to;
								var p = batch.Positions[from] - shift;
								piece.Positions.Add( p );
								piece.Normals.Add( batch.Normals[from] );
								piece.Tangents.Add( batch.Tangents[from] );
								piece.Uvs.Add( batch.Uvs[from] );
								if ( from < batch.Uvs2.Count ) piece.Uvs2.Add( batch.Uvs2[from] );
								min = Vector3.Min( min, p );
								max = Vector3.Max( max, p );
							}
							piece.Indices.Add( to );
						}
						if ( batch.Surface.Solid )
						{
							int start = outGeometry.SolidPoints.Count;
							for ( int k = 0; k < 3; k++ )
							{
								outGeometry.SolidPoints.Add( batch.Positions[batch.Indices[t + k]] - shift );
								outGeometry.SolidIndices.Add( start + k );
							}
						}
					}
					if ( piece is not null ) outGeometry.Batches.Add( piece );
				}
				if ( outGeometry.Batches.Count > 0 )
				{
					outGeometry.Min = min;
					outGeometry.Max = max;
				}
				outGeometry.DrawnMeshes = outGeometry.Batches.Count;
				result[part] = outGeometry;
			}
			return result;
		}

		/// <summary>How many loose pieces <paramref name="geometry"/> has (welded by position).</summary>
		public static int CountPieces( PropGeometry geometry )
		{
			int count = 0;
			Split( geometry, 1, _ => { count++; return 0; } );
			return count;
		}
	}
}
