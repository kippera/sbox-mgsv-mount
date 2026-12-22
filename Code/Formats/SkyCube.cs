using System;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// A game sky (a cube map .ftex) turned to s&amp;box's axes. Both sample a cube with the world direction as it is, but Fox
	/// has Y up and s&amp;box Z, so every face is another one, turned. Turns are quarter turns, so no texel is blended.
	/// </summary>
	public static class SkyCube
	{
		/// <summary>The faces +X, -X, +Y, -Y, +Z, -Z after one another as RGBA8 rows from the top.</summary>
		public static byte[] ToEngine( FtexFile texture, Func<int, byte[]> sides, out int size )
		{
			if ( texture.FaceCount != 6 ) throw new InvalidDataException( "not a cube map" );
			var levels = texture.ReadLevels( sides, 0, out int skipped );
			size = texture.LevelWidth( skipped );
			if ( texture.LevelHeight( skipped ) != size ) throw new InvalidDataException( "a cube map's faces must be square" );
			var header = Dds.Header( texture.DdsFormat, size, size, 1, 1, false );
			var faces = new byte[6][];
			for ( int i = 0; i < 6; i++ )
			{
				var dds = new byte[header.Length + levels[i][0].Length];
				header.CopyTo( dds, 0 );
				levels[i][0].CopyTo( dds, header.Length );
				faces[i] = DdsDecoder.Decode( dds, out _, out _ ) ?? throw new InvalidDataException( $"sky in {texture.PixelFormat} isn't read" );
			}

			var result = new byte[6 * size * size * 4];
			for ( int face = 0, to = 0; face < 6; face++ )
				for ( int row = 0; row < size; row++ )
					for ( int column = 0; column < size; column++, to += 4 )
					{
						var s = Direction( face, (column + 0.5f) / size * 2 - 1, (row + 0.5f) / size * 2 - 1 );
						// s&box (x, y, z) is Fox (z, x, y)
						var (source, u, v) = Texel( new Vector3( s.Y, s.Z, s.X ) );
						int c = Math.Clamp( (int)((u + 1) / 2 * size), 0, size - 1 ), r = Math.Clamp( (int)((v + 1) / 2 * size), 0, size - 1 );
						Buffer.BlockCopy( faces[source], (r * size + c) * 4, result, to, 4 );
					}
			return result;
		}

		/// <summary>The direction of a point on a face (u right, v down, -1 to 1), as graphics hardware has it.</summary>
		public static Vector3 Direction( int face, float u, float v ) => face switch
		{
			0 => new Vector3( 1, -v, -u ),
			1 => new Vector3( -1, -v, u ),
			2 => new Vector3( u, 1, v ),
			3 => new Vector3( u, -1, -v ),
			4 => new Vector3( u, -v, 1 ),
			_ => new Vector3( -u, -v, -1 ),
		};

		/// <summary>The face and point a direction falls on: the reverse of <see cref="Direction"/>.</summary>
		public static (int Face, float U, float V) Texel( Vector3 d )
		{
			var a = Vector3.Abs( d );
			if ( a.X >= a.Y && a.X >= a.Z ) return d.X > 0 ? (0, -d.Z / a.X, -d.Y / a.X) : (1, d.Z / a.X, -d.Y / a.X);
			if ( a.Y >= a.Z ) return d.Y > 0 ? (2, d.X / a.Y, d.Z / a.Y) : (3, d.X / a.Y, -d.Z / a.Y);
			return d.Z > 0 ? (4, d.X / a.Z, -d.Y / a.Z) : (5, -d.X / a.Z, -d.Y / a.Z);
		}
	}
}
