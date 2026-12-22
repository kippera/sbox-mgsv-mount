using System;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// How high the first solid thing under the sky is, over a level seen from above: what is lower stays dry. s&amp;box axes and
	/// inches in, metres out. Rows go along +X, one after another along +Y.
	/// </summary>
	public sealed class MapRoofs
	{
		/// <summary>Where there is nothing at all.</summary>
		public const float Nothing = -1000;

		public readonly int Width, Height;
		public readonly float X, Y, Cell;
		public readonly float[] Metres;

		public MapRoofs( float x, float y, float sizeX, float sizeY, float cell )
		{
			(X, Y, Cell) = (x, y, cell);
			(Width, Height) = (Math.Clamp( (int)MathF.Ceiling( sizeX / cell ), 1, 4096 ), Math.Clamp( (int)MathF.Ceiling( sizeY / cell ), 1, 4096 ));
			Metres = new float[Width * Height];
			Array.Fill( Metres, Nothing );
		}

		/// <summary>Adds a triangle: it counts for the cells whose middle it covers.</summary>
		public void Add( Vector3 a, Vector3 b, Vector3 c )
		{
			(a.X, b.X, c.X) = ((a.X - X) / Cell - 0.5f, (b.X - X) / Cell - 0.5f, (c.X - X) / Cell - 0.5f);
			(a.Y, b.Y, c.Y) = ((a.Y - Y) / Cell - 0.5f, (b.Y - Y) / Cell - 0.5f, (c.Y - Y) / Cell - 0.5f);
			float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
			if ( !(MathF.Abs( area ) > 1e-6f) ) return; // Upright, or no triangle
			int left = Math.Max( (int)MathF.Ceiling( MathF.Min( a.X, MathF.Min( b.X, c.X ) ) ), 0 ), right = Math.Min( (int)MathF.Floor( MathF.Max( a.X, MathF.Max( b.X, c.X ) ) ), Width - 1 );
			int top = Math.Max( (int)MathF.Ceiling( MathF.Min( a.Y, MathF.Min( b.Y, c.Y ) ) ), 0 ), bottom = Math.Min( (int)MathF.Floor( MathF.Max( a.Y, MathF.Max( b.Y, c.Y ) ) ), Height - 1 );
			for ( int y = top; y <= bottom; y++ )
				for ( int x = left; x <= right; x++ )
				{
					float v = ((x - a.X) * (c.Y - a.Y) - (c.X - a.X) * (y - a.Y)) / area, w = ((b.X - a.X) * (y - a.Y) - (x - a.X) * (b.Y - a.Y)) / area;
					if ( v < -1e-4f || w < -1e-4f || v + w > 1.0001f ) continue;
					ref float known = ref Metres[y * Width + x];
					known = MathF.Max( known, (a.Z + (b.Z - a.Z) * v + (c.Z - a.Z) * w) / FmdlCoordinates.Scale );
				}
		}

		/// <summary>The height at a place, metres.</summary>
		public float At( Vector3 place )
			=> Metres[Math.Clamp( (int)MathF.Floor( (place.Y - Y) / Cell ), 0, Height - 1 ) * Width + Math.Clamp( (int)MathF.Floor( (place.X - X) / Cell ), 0, Width - 1 )];

		/// <summary>As half floats, for a texture.</summary>
		public byte[] Halves()
		{
			var data = new byte[Metres.Length * 2];
			for ( int i = 0; i < Metres.Length; i++ )
			{
				ushort bits = BitConverter.HalfToUInt16Bits( (Half)Metres[i] );
				(data[i * 2], data[i * 2 + 1]) = ((byte)bits, (byte)(bits >> 8));
			}
			return data;
		}
	}
}
