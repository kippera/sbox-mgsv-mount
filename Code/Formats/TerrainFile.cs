// Layout worked out from the game files (docs/STAGE4_MAPS_RESEARCH.md); no public reader of these files was used.
using System;
using System.Buffers.Binary;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// Terrain samples on a square grid: a height in metres, four weights and, per 32 x 32 sample cluster, the four ground
	/// materials those weights belong to. Columns run along Fox +X, rows along Fox +Z.
	/// </summary>
	public sealed class TerrainGrid
	{
		/// <summary>Samples along the side of a cluster (which has its own materials) and of a stored block.</summary>
		public const int Cluster = 32;

		/// <summary>Samples per row and rows.</summary>
		public int Width, Height;

		/// <summary>Metres between two samples.</summary>
		public float Step;

		/// <summary>Fox X and Z of sample (0, 0).</summary>
		public Vector2 Origin;

		/// <summary>Heights, row by row.</summary>
		public float[] Heights;

		/// <summary>Four weights per sample, row by row.</summary>
		public byte[] Weights;

		/// <summary>Four material indices per cluster, row by row.</summary>
		public byte[] Materials;

		/// <summary>Samples per cluster on this grid (the coarse map keeps one sample in 16, so 2).</summary>
		public int ClusterSamples = Cluster;

		public float HeightAt( int column, int row ) => Heights[row * Width + column];

		/// <summary>The material a sample's weight <paramref name="channel"/> belongs to.</summary>
		public byte MaterialAt( int column, int row, int channel ) =>
			Materials[(row / ClusterSamples * (Width / ClusterSamples) + column / ClusterSamples) * 4 + channel];

		public byte WeightAt( int column, int row, int channel ) => Weights[(row * Width + column) * 4 + channel];

		/// <summary>The height at a Fox X, Z between samples; null outside the grid.</summary>
		public float? Sample( float x, float z )
		{
			float u = (x - Origin.X) / Step, v = (z - Origin.Y) / Step;
			int c = (int)MathF.Floor( u ), r = (int)MathF.Floor( v );
			if ( c == Width - 1 && u == c ) c--;
			if ( r == Height - 1 && v == r ) r--;
			if ( c < 0 || r < 0 || c + 1 >= Width || r + 1 >= Height ) return null;
			u -= c;
			v -= r;
			float top = HeightAt( c, r ) * (1 - u) + HeightAt( c + 1, r ) * u, bottom = HeightAt( c, r + 1 ) * (1 - u) + HeightAt( c + 1, r + 1 ) * u;
			return top * (1 - v) + bottom * v;
		}

		internal static float[] Floats( ReadOnlySpan<byte> data, int at, int width, int height )
		{
			var result = new float[width * height];
			for ( int row = 0, source = at; row < height; row += Cluster )
				for ( int column = 0; column < width; column += Cluster )
					for ( int r = 0; r < Cluster; r++ )
						for ( int c = 0; c < Cluster; c++, source += 4 )
							result[(row + r) * width + column + c] = BinaryPrimitives.ReadSingleLittleEndian( data.Slice( source ) );
			return result;
		}

		internal static byte[] Bytes4( ReadOnlySpan<byte> data, int at, int width, int height )
		{
			var result = new byte[width * height * 4];
			for ( int row = 0, source = at; row < height; row += Cluster )
				for ( int column = 0; column < width; column += Cluster )
					for ( int r = 0; r < Cluster; r++, source += Cluster * 4 )
						data.Slice( source, Cluster * 4 ).CopyTo( result.AsSpan( ((row + r) * width + column) * 4 ) );
			return result;
		}
	}

	/// <summary>
	/// Terrain files. A location has one .tre2 with the whole ground at one sample every 32 m, and an .htre per 128 m tile
	/// with 64 x 64 samples 2 m apart (the coarse map is every 16th of them). Both keep samples in 32 x 32 blocks.
	/// Heights are world metres. A tile doesn't repeat its neighbour's first row and column.
	/// Versions 3 (Ground Zeroes, part of The Phantom Pain) and 4 (The Phantom Pain) differ in names and offsets only.
	/// </summary>
	public static class TerrainFile
	{
		/// <summary>Samples along a tile's side, metres between them, and the tile's side in metres.</summary>
		public const int TileSamples = 64;
		public const float TileStep = 2, TileSize = TileSamples * TileStep;

		/// <summary>Reads an .htre whose first corner (lowest X and Z) is at <paramref name="origin"/>.</summary>
		public static TerrainGrid ReadTile( ReadOnlySpan<byte> data, Vector2 origin )
		{
			var nodes = FoxNodeFile.Read( data );
			// Version 3 names the weights "heightMap" too; only the heights carry a "pitch"
			var heights = nodes.Nodes.Find( n => n.Name == "heightMap" && n.Parameters.ContainsKey( "pitch" ) ) ?? nodes.Find( "heightMap" );
			var weights = nodes.Find( "comboTexture" ) ?? nodes.Nodes.Find( n => n.Name == "heightMap" && n != heights );
			var materials = nodes.Find( "materialIds" );
			return Read( data, heights, weights, materials, TileSamples, TileSamples, TileSamples / TerrainGrid.Cluster, TileSamples / TerrainGrid.Cluster, TileStep, TerrainGrid.Cluster, origin );
		}

		/// <summary>Reads a .tre2. The location is centred on the Fox origin.</summary>
		public static TerrainGrid ReadWorld( ReadOnlySpan<byte> data )
		{
			var nodes = FoxNodeFile.Read( data );
			var parameters = nodes.Find( "param" )?.Parameters;
			double Value( string name ) => parameters != null && parameters.TryGetValue( name, out double value ) ? value : throw new InvalidDataException( $"tre2 has no {name}" );
			int width = (int)Value( "width" ) & ~31, height = (int)Value( "height" ) & ~31, per = (int)Value( "highPerLow" );
			float step = (float)Value( "gridDistance" );
			if ( width <= 0 || height <= 0 || width > 65536 || height > 65536 || per <= 0 || per > TerrainGrid.Cluster || !(step > 0) ) throw new InvalidDataException( $"tre2 of {width} x {height}, 1 in {per}, {step} m" );
			return Read( data, nodes.Find( "heightMap" ), nodes.Find( "comboTexture" ), nodes.Find( "materialIds" ), width / per, height / per,
				width / TerrainGrid.Cluster, height / TerrainGrid.Cluster, step * per, TerrainGrid.Cluster / per, new Vector2( -width * step / 2, -height * step / 2 ) );
		}

		static TerrainGrid Read( ReadOnlySpan<byte> data, FoxNode heights, FoxNode weights, FoxNode materials, int width, int height, int clustersWide, int clustersHigh, float step, int clusterSamples, Vector2 origin )
		{
			if ( heights == null || weights == null || materials == null || heights.DataOffset == 0 || weights.DataOffset == 0 || materials.DataOffset == 0 )
				throw new InvalidDataException( "terrain file lacks its heights, weights or materials" );
			if ( width % TerrainGrid.Cluster != 0 || height % TerrainGrid.Cluster != 0 ) throw new InvalidDataException( $"terrain of {width} x {height} samples isn't made of 32 x 32 blocks" );
			FoxNodeFile.Check( data, heights.DataOffset, (long)width * height * 4 );
			FoxNodeFile.Check( data, weights.DataOffset, (long)width * height * 4 );
			FoxNodeFile.Check( data, materials.DataOffset, clustersWide * clustersHigh * 4 );
			var grid = new TerrainGrid
			{
				Width = width, Height = height, Step = step, Origin = origin, ClusterSamples = clusterSamples,
				Heights = TerrainGrid.Floats( data, heights.DataOffset, width, height ),
				Weights = TerrainGrid.Bytes4( data, weights.DataOffset, width, height ),
				Materials = data.Slice( materials.DataOffset, clustersWide * clustersHigh * 4 ).ToArray(),
			};
			foreach ( float h in grid.Heights )
				if ( !float.IsFinite( h ) ) throw new InvalidDataException( "terrain holds a height that isn't a number" );
			return grid;
		}
	}
}
