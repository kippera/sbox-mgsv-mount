using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A piece of ground ready to draw, in s&amp;box space (inches, Z up, counter-clockwise).</summary>
	public sealed class TerrainPatch
	{
		/// <summary>The most ground materials one patch blends (what the ground shader takes).</summary>
		public const int MostMaterials = 8;

		public Vector3[] Positions, Normals;


		/// <summary>Ground texture coordinates: one repeat every <see cref="MapPlacements.GroundRepeat"/> metres.</summary>
		public Vector2[] Uvs;

		/// <summary>How much of each of <see cref="Materials"/> shows at a corner (1 in all): the first four, then the rest.</summary>
		public Vector4[] Weights0, Weights1;

		public int[] Indices;

		/// <summary>How many of <see cref="Indices"/>, from the first, are ground rather than what hangs down at its edges.</summary>
		public int GroundIndices;

		/// <summary>The ground materials this patch blends, as indices into the location's list.</summary>
		public readonly List<byte> Materials = new List<byte>();

		/// <summary>Per triangle, the position in <see cref="Materials"/> of the one that shows most.</summary>
		public byte[] TriangleMaterials;
	}

	/// <summary>
	/// The detailed ground of a location: its tiles joined into one grid, cut into 64 m patches that share their edges, so
	/// there are no cracks. Where a tile has no neighbour the coarse ground gives the last row. The coarse ground around
	/// the tiles is a mesh of its own.
	/// </summary>
	public sealed class TerrainMesh
	{
		const int Tile = TerrainFile.TileSamples, Cluster = TerrainGrid.Cluster;

		/// <summary>How far the outer edge hangs down, to close the gap to the coarse ground (up to 11.7 m on Camp Omega).</summary>
		const float SkirtDepth = 14;

		readonly TerrainGrid[,] tiles;

		/// <summary>Reads a tile when it is first asked for; null where all are given.</summary>
		readonly Func<int, int, TerrainGrid> read;
		readonly TerrainGrid world;
		readonly Vector2 origin;
		readonly float repeat;

		/// <summary>Tiles along Fox X and Z.</summary>
		public readonly int Columns, Rows;

		public TerrainMesh( IReadOnlyList<TerrainGrid> grids, TerrainGrid world, float repeat )
		{
			if ( grids.Count == 0 ) throw new ArgumentException( "no terrain tiles" );
			this.world = world;
			this.repeat = repeat;
			var min = new Vector2( float.MaxValue );
			var max = new Vector2( float.MinValue );
			foreach ( var grid in grids )
			{
				min = Vector2.Min( min, grid.Origin );
				max = Vector2.Max( max, grid.Origin );
			}
			origin = min;
			Columns = Place( max.X - min.X ) + 1;
			Rows = Place( max.Y - min.Y ) + 1;
			tiles = new TerrainGrid[Columns, Rows];
			foreach ( var grid in grids ) tiles[Place( grid.Origin.X - min.X ), Place( grid.Origin.Y - min.Y )] = grid;
		}

		/// <summary>A ground whose tiles are read as they are needed, by any thread; it lies whole from <paramref name="origin"/> on.</summary>
		public TerrainMesh( int columns, int rows, Vector2 origin, Func<int, int, TerrainGrid> read, TerrainGrid world, float repeat )
		{
			this.world = world;
			this.repeat = repeat;
			this.origin = origin;
			this.read = read;
			Columns = columns;
			Rows = rows;
			tiles = new TerrainGrid[columns, rows];
			missing = new bool[columns, rows];
		}

		readonly bool[,] missing;

		/// <summary>Lets go of the tiles that aren't wanted, to be read again when they are.</summary>
		public void Forget( Func<int, int, bool> wanted )
		{
			for ( int row = 0; row < Rows; row++ )
				for ( int column = 0; column < Columns; column++ )
					if ( tiles[column, row] != null && !wanted( column, row ) ) tiles[column, row] = null;
		}

		TerrainGrid At( int column, int row )
		{
			var tile = tiles[column, row];
			if ( tile != null || read == null || missing[column, row] ) return tile;
			// Two threads may both read it: the same twice
			tile = read( column, row );
			if ( tile == null ) missing[column, row] = true;
			else tiles[column, row] = tile;
			return tile;
		}

		/// <summary>A tile, read if it has to be; null where there is none.</summary>
		public TerrainGrid TileAt( int column, int row ) => column >= 0 && row >= 0 && column < Columns && row < Rows ? At( column, row ) : null;

		static int Place( float metres ) => (int)MathF.Round( metres / TerrainFile.TileSize );

		public bool HasTile( int column, int row ) => column >= 0 && row >= 0 && column < Columns && row < Rows && At( column, row ) != null;

		/// <summary>The ground's height in metres at a Fox X, Z, from the tiles; null where there is none.</summary>
		public float? HeightAt( float x, float z )
		{
			float u = (x - origin.X) / TerrainFile.TileStep, v = (z - origin.Y) / TerrainFile.TileStep;
			int c = (int)MathF.Floor( u ), r = (int)MathF.Floor( v );
			if ( c < 0 || r < 0 || !HasTile( c / Tile, r / Tile ) ) return null;
			u -= c;
			v -= r;
			// The same two triangles the mesh is made of
			float a = Height( c, r ), b = Height( c, r + 1 ), d = Height( c + 1, r ), e = Height( c + 1, r + 1 );
			return u + v <= 1 ? a + (d - a) * u + (b - a) * v : e + (b - e) * (1 - u) + (d - e) * (1 - v);
		}

		/// <summary>The height at a sample of the joined grid; one past a tile's edge is the neighbour's, or the coarse ground's.</summary>
		float Height( int column, int row )
		{
			if ( column >= 0 && row >= 0 && column < Columns * Tile && row < Rows * Tile && At( column / Tile, row / Tile ) is { } tile ) return tile.HeightAt( column % Tile, row % Tile );
			if ( world?.Sample( origin.X + column * TerrainFile.TileStep, origin.Y + row * TerrainFile.TileStep ) is { } coarse ) return coarse;
			Nearest( ref column, ref row );
			return At( column / Tile, row / Tile ).HeightAt( column % Tile, row % Tile );
		}

		/// <summary>Moves a sample onto the closest one a tile holds (at most a step away for the mesh).</summary>
		void Nearest( ref int column, ref int row )
		{
			column = Math.Clamp( column, 0, Columns * Tile - 1 );
			row = Math.Clamp( row, 0, Rows * Tile - 1 );
			if ( HasTile( column / Tile, row / Tile ) ) return;
			foreach ( var (c, r) in new[] { (column - 1, row), (column, row - 1), (column - 1, row - 1), (column + 1, row), (column, row + 1) } )
			{
				if ( c < 0 || r < 0 || !HasTile( c / Tile, r / Tile ) ) continue;
				column = c;
				row = r;
				return;
			}
			throw new InvalidOperationException( $"no terrain tile near sample {column}, {row}" );
		}

		Vector3 Normal( int column, int row )
		{
			float x = Height( column + 1, row ) - Height( column - 1, row ), z = Height( column, row + 1 ) - Height( column, row - 1 );
			return Vector3.Normalize( new Vector3( -z, -x, 4 * TerrainFile.TileStep / 2 ) );
		}

		/// <summary>The four 64 m patches of a tile, each in world space.</summary>
		public IEnumerable<TerrainPatch> Patches( int column, int row )
		{
			if ( !HasTile( column, row ) ) yield break;
			for ( int r = 0; r < Tile; r += Cluster )
				for ( int c = 0; c < Tile; c += Cluster )
					yield return Patch( column * Tile + c, row * Tile + r );
		}

		TerrainPatch Patch( int firstColumn, int firstRow )
		{
			const int side = Cluster + 1;
			var patch = new TerrainPatch();
			var positions = new List<Vector3>();
			var normals = new List<Vector3>();
			var uvs = new List<Vector2>();
			// Four materials a corner and how much of each
			var ids = new List<byte>();
			var shares = new List<float>();
			var totals = new float[256];

			void Corner( int column, int row, float drop )
			{
				float x = origin.X + column * TerrainFile.TileStep, z = origin.Y + row * TerrainFile.TileStep;
				positions.Add( FmdlCoordinates.Position( new Vector3( x, Height( column, row ) - drop, z ) ) );
				normals.Add( Normal( column, row ) );
				// From the patch's own corner, which lies on a whole repeat: small numbers keep the texture sharp
				uvs.Add( new Vector2( column - firstColumn, row - firstRow ) * TerrainFile.TileStep / repeat );
				Nearest( ref column, ref row );
				var tile = At( column / Tile, row / Tile );
				int c = column % Tile, r = row % Tile;
				float sum = 0;
				for ( int k = 0; k < 4; k++ ) sum += tile.WeightAt( c, r, k );
				for ( int k = 0; k < 4; k++ )
				{
					// An unpainted sample shows its first material
					float weight = sum > 0 ? tile.WeightAt( c, r, k ) / sum : k == 0 ? 1 : 0;
					ids.Add( tile.MaterialAt( c, r, k ) );
					shares.Add( weight );
					totals[tile.MaterialAt( c, r, k )] += weight;
				}
			}

			for ( int r = 0; r < side; r++ )
				for ( int c = 0; c < side; c++ )
					Corner( firstColumn + c, firstRow + r, 0 );

			var indices = new List<int>();
			for ( int r = 0; r < Cluster; r++ )
				for ( int c = 0; c < Cluster; c++ )
				{
					int a = r * side + c, b = a + side, d = a + 1, e = b + 1;
					indices.AddRange( new[] { a, b, d, d, b, e } );
				}

			patch.GroundIndices = indices.Count;

			// Skirts where no tile follows, or one that may not be there yet
			void Skirt( bool wanted, Func<int, (int Column, int Row, int Index)> at, bool flip )
			{
				if ( !wanted ) return;
				int first = positions.Count;
				for ( int i = 0; i < side; i++ ) Corner( firstColumn + at( i ).Column, firstRow + at( i ).Row, SkirtDepth );
				for ( int i = 0; i < Cluster; i++ )
				{
					int a = at( i ).Index, b = at( i + 1 ).Index, c = first + i, d = c + 1;
					indices.AddRange( flip ? new[] { a, c, b, b, c, d } : new[] { a, b, c, b, d, c } );
				}
			}
			int column = firstColumn / Tile, row = firstRow / Tile;
			bool low = firstColumn % Tile == 0, high = firstColumn % Tile != 0, near = firstRow % Tile == 0, far = firstRow % Tile != 0;
			Skirt( low && (read != null || !HasTile( column - 1, row )), i => (0, i, i * side), true );
			Skirt( high && (read != null || !HasTile( column + 1, row )), i => (Cluster, i, i * side + Cluster), false );
			Skirt( near && (read != null || !HasTile( column, row - 1 )), i => (i, 0, i), false );
			Skirt( far && (read != null || !HasTile( column, row + 1 )), i => (i, Cluster, Cluster * side + i), true );

			// The materials that show, most first; the shader blends eight at most
			for ( int id = 0; id < 256; id++ )
				if ( totals[id] > 0 ) patch.Materials.Add( (byte)id );
			patch.Materials.Sort( ( x, y ) => totals[y] != totals[x] ? totals[y].CompareTo( totals[x] ) : x.CompareTo( y ) );
			if ( patch.Materials.Count > TerrainPatch.MostMaterials ) patch.Materials.RemoveRange( TerrainPatch.MostMaterials, patch.Materials.Count - TerrainPatch.MostMaterials );

			int count = positions.Count;
			float ShareOf( int corner, byte material )
			{
				float share = 0;
				for ( int k = corner * 4; k < corner * 4 + 4; k++ ) if ( ids[k] == material ) share += shares[k];
				return share;
			}
			patch.Positions = positions.ToArray();
			patch.Normals = normals.ToArray();
			patch.Uvs = uvs.ToArray();
			patch.Indices = indices.ToArray();
			patch.Weights0 = new Vector4[count];
			patch.Weights1 = new Vector4[count];
			for ( int i = 0; i < count; i++ )
			{
				float Share( int slot ) => slot < patch.Materials.Count ? ShareOf( i, patch.Materials[slot] ) : 0;
				float sum = 0;
				for ( int slot = 0; slot < patch.Materials.Count; slot++ ) sum += Share( slot );
				float scale = sum > 0 ? 1 / sum : 0;
				patch.Weights0[i] = new Vector4( sum > 0 ? Share( 0 ) * scale : 1, Share( 1 ) * scale, Share( 2 ) * scale, Share( 3 ) * scale );
				patch.Weights1[i] = new Vector4( Share( 4 ), Share( 5 ), Share( 6 ), Share( 7 ) ) * scale;
			}
			patch.TriangleMaterials = new byte[patch.Indices.Length / 3];
			for ( int t = 0; t < patch.TriangleMaterials.Length; t++ )
			{
				float best = -1;
				for ( int slot = 0; slot < patch.Materials.Count; slot++ )
				{
					float share = 0;
					for ( int k = 0; k < 3; k++ ) share += ShareOf( patch.Indices[t * 3 + k], patch.Materials[slot] );
					if ( share <= best ) continue;
					best = share;
					patch.TriangleMaterials[t] = (byte)slot;
				}
			}
			return patch;
		}

		/// <summary>
		/// A square of <paramref name="across"/> tiles for looking at from afar: one sample in <paramref name="step"/>, no weights,
		/// and texture coordinates over a picture that covers <paramref name="picture"/> tiles from a multiple of as many on.
		/// </summary>
		public TerrainPatch Far( int column, int row, int across, int step, int picture )
		{
			int side = across * Tile / step + 1;
			var patch = new TerrainPatch { Positions = new Vector3[side * side], Normals = new Vector3[side * side], Uvs = new Vector2[side * side], Indices = new int[(side - 1) * (side - 1) * 6] };
			for ( int r = 0; r < side; r++ )
				for ( int c = 0; c < side; c++ )
				{
					int x = column * Tile + c * step, z = row * Tile + r * step, i = r * side + c;
					patch.Positions[i] = FmdlCoordinates.Position( new Vector3( origin.X + x * TerrainFile.TileStep, Height( x, z ), origin.Y + z * TerrainFile.TileStep ) );
					patch.Normals[i] = Vector3.Normalize( new Vector3( Height( x, z - step ) - Height( x, z + step ), Height( x - step, z ) - Height( x + step, z ), 2 * step * TerrainFile.TileStep ) );
					patch.Uvs[i] = new Vector2( column % picture + (float)(c * step) / Tile, row % picture + (float)(r * step) / Tile ) / picture;
				}
			for ( int r = 0, i = 0; r + 1 < side; r++ )
				for ( int c = 0; c + 1 < side; c++ )
				{
					int a = r * side + c, b = a + side;
					foreach ( int corner in new[] { a, b, a + 1, a + 1, b, b + 1 } ) patch.Indices[i++] = corner;
				}
			return patch;
		}

		/// <summary>
		/// The coarse ground around the tiles, with texture coordinates over the location's picture from above; null when
		/// the tiles cover it all. It has no weights.
		/// </summary>
		public TerrainPatch Surroundings()
		{
			if ( world == null ) return null;
			var positions = new List<Vector3>();
			var normals = new List<Vector3>();
			var uvs = new List<Vector2>();
			for ( int r = 0; r < world.Height; r++ )
				for ( int c = 0; c < world.Width; c++ )
				{
					float H( int column, int row ) => world.HeightAt( Math.Clamp( column, 0, world.Width - 1 ), Math.Clamp( row, 0, world.Height - 1 ) );
					positions.Add( FmdlCoordinates.Position( new Vector3( world.Origin.X + c * world.Step, H( c, r ), world.Origin.Y + r * world.Step ) ) );
					normals.Add( Vector3.Normalize( new Vector3( H( c, r - 1 ) - H( c, r + 1 ), H( c - 1, r ) - H( c + 1, r ), 2 * world.Step ) ) );
					uvs.Add( new Vector2( (float)c / world.Width, (float)r / world.Height ) );
				}
			var indices = new List<int>();
			for ( int r = 0; r + 1 < world.Height; r++ )
				for ( int c = 0; c + 1 < world.Width; c++ )
				{
					float x = world.Origin.X + (c + 0.5f) * world.Step - origin.X, z = world.Origin.Y + (r + 0.5f) * world.Step - origin.Y;
					if ( x >= 0 && z >= 0 && HasTile( (int)(x / TerrainFile.TileSize), (int)(z / TerrainFile.TileSize) ) ) continue;
					int a = r * world.Width + c, b = a + world.Width, d = a + 1, e = b + 1;
					indices.AddRange( new[] { a, b, d, d, b, e } );
				}
			if ( indices.Count == 0 ) return null;
			var patch = new TerrainPatch { Positions = positions.ToArray(), Normals = normals.ToArray(), Uvs = uvs.ToArray(), Indices = indices.ToArray() };
			return patch;
		}
	}
}
