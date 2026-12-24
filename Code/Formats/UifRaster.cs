using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	/// <summary>A decoded texture for <see cref="UifRaster"/>: RGBA rows from the top.</summary>
	public sealed class RasterTexture
	{
		public int Width, Height;
		public byte[] Rgba;

		/// <summary>Sampled clamped to its edges, not wrapped, when a sprite's material shifts it (the game's "_clp" textures).</summary>
		public bool Clamp;

		public static readonly RasterTexture White = new RasterTexture { Width = 1, Height = 1, Rgba = new byte[] { 255, 255, 255, 255 } };
	}

	/// <summary>
	/// Draws a .uif layout's sprites (<see cref="UifFile.Drawable"/>) into a picture on the CPU, the way the game shades
	/// them: colour times the base texture, alpha times the mask's red, alpha-blended or added (the glow layers), four
	/// samples a pixel. The picture is straight (not premultiplied) RGBA over transparency, for drawing over the view.
	/// </summary>
	public static class UifRaster
	{
		/// <summary>
		/// The <paramref name="drawables"/> drawn into a <paramref name="width"/> x <paramref name="height"/> picture whose
		/// centre is layout point (<paramref name="centreX"/>, <paramref name="centreY"/>) and where a layout unit is
		/// <paramref name="pixelsPerUnit"/> pixels. <paramref name="texture"/> gives a texture by hash (null: skipped).
		/// </summary>
		public static byte[] Draw( IEnumerable<UifFile.Drawable> drawables, int width, int height, float centreX, float centreY, float pixelsPerUnit, Func<ulong, RasterTexture> texture )
		{
			int count = width * height;
			var rgb = new float[count * 3];
			var alpha = new float[count];
			var layerRgb = new float[count * 3];
			var layerA = new float[count];
			float cx = width / 2f, cy = height / 2f;
			// Sample offsets off the quarter grid, so no sample sits on an edge two triangles share
			ReadOnlySpan<float> ox = stackalloc float[] { 0.2137f, 0.7311f, 0.2661f, 0.7789f };
			ReadOnlySpan<float> oy = stackalloc float[] { 0.2913f, 0.2259f, 0.7417f, 0.7093f };

			foreach ( var d in drawables )
			{
				var baseTexture = d.BaseTexture == UifFile.WhiteTexture || d.BaseTexture == 0 ? RasterTexture.White : texture( d.BaseTexture );
				var mask = d.MaskTexture == 0 ? null : d.MaskTexture == UifFile.WhiteTexture ? RasterTexture.White : texture( d.MaskTexture );
				if ( baseTexture == null || d.MaskTexture != 0 && mask == null ) continue;
				int n = d.X.Length;
				var px = new float[n];
				var py = new float[n];
				for ( int k = 0; k < n; k++ )
				{
					px[k] = cx + ( d.X[k] - centreX ) * pixelsPerUnit;
					py[k] = cy - ( d.Y[k] - centreY ) * pixelsPerUnit;
				}
				int minX = width, minY = height, maxX = -1, maxY = -1;
				for ( int t = 0; t + 2 < d.Triangles.Length; t += 3 )
				{
					int i0 = d.Triangles[t], i1 = d.Triangles[t + 1], i2 = d.Triangles[t + 2];
					if ( i0 >= n || i1 >= n || i2 >= n ) continue;
					float x0 = px[i0], y0 = py[i0], x1 = px[i1], y1 = py[i1], x2 = px[i2], y2 = py[i2];
					float den = ( y1 - y2 ) * ( x0 - x2 ) + ( x2 - x1 ) * ( y0 - y2 );
					if ( MathF.Abs( den ) < 1e-9f ) continue;
					int xa = Math.Max( (int)MathF.Floor( MathF.Min( x0, MathF.Min( x1, x2 ) ) ), 0 ), xb = Math.Min( (int)MathF.Ceiling( MathF.Max( x0, MathF.Max( x1, x2 ) ) ), width - 1 );
					int ya = Math.Max( (int)MathF.Floor( MathF.Min( y0, MathF.Min( y1, y2 ) ) ), 0 ), yb = Math.Min( (int)MathF.Ceiling( MathF.Max( y0, MathF.Max( y1, y2 ) ) ), height - 1 );
					if ( xa > xb || ya > yb ) continue;
					minX = Math.Min( minX, xa ); maxX = Math.Max( maxX, xb ); minY = Math.Min( minY, ya ); maxY = Math.Max( maxY, yb );
					for ( int y = ya; y <= yb; y++ )
						for ( int x = xa; x <= xb; x++ )
							for ( int s = 0; s < 4; s++ )
							{
								float sx = x + ox[s], sy = y + oy[s];
								float w0 = ( ( y1 - y2 ) * ( sx - x2 ) + ( x2 - x1 ) * ( sy - y2 ) ) / den;
								float w1 = ( ( y2 - y0 ) * ( sx - x2 ) + ( x0 - x2 ) * ( sy - y2 ) ) / den;
								float w2 = 1f - w0 - w1;
								bool inside = w0 >= 0 && w1 >= 0 && w2 > 0 || w0 > 0 && w1 > 0 && w2 >= 0;
								if ( !inside ) continue;
								float u = w0 * d.U[i0] + w1 * d.U[i1] + w2 * d.U[i2];
								float v = w0 * d.V[i0] + w1 * d.V[i1] + w2 * d.V[i2];
								Sample( baseTexture, u, v, d.MaterialUv && baseTexture.Clamp, out float r, out float g, out float b, out float a );
								a *= d.A;
								if ( mask != null )
								{
									float mu = u, mv = v;
									if ( d.MU != null && d.MV != null )
									{
										mu = w0 * d.MU[i0] + w1 * d.MU[i1] + w2 * d.MU[i2];
										mv = w0 * d.MV[i0] + w1 * d.MV[i1] + w2 * d.MV[i2];
									}
									Sample( mask, mu, mv, d.MaterialUv && mask.Clamp, out float mr, out _, out _, out _ );
									a *= mr;
								}
								a *= 0.25f;
								int i = y * width + x;
								layerRgb[i * 3] += r * d.R * a;
								layerRgb[i * 3 + 1] += g * d.G * a;
								layerRgb[i * 3 + 2] += b * d.B * a;
								layerA[i] += a;
							}
				}
				if ( maxX < 0 ) continue;
				// The sprite's own layer, blended once
				for ( int y = minY; y <= maxY; y++ )
					for ( int x = minX; x <= maxX; x++ )
					{
						int i = y * width + x;
						float la = Math.Clamp( layerA[i], 0f, 1f );
						if ( la <= 0f ) continue;
						if ( d.Additive )
						{
							// Light added over the view: as much cover as it is bright
							float bright = MathF.Max( layerRgb[i * 3], MathF.Max( layerRgb[i * 3 + 1], layerRgb[i * 3 + 2] ) );
							for ( int c = 0; c < 3; c++ ) rgb[i * 3 + c] += layerRgb[i * 3 + c];
							alpha[i] += Math.Clamp( bright, 0f, 1f ) * ( 1f - alpha[i] );
						}
						else
						{
							for ( int c = 0; c < 3; c++ ) rgb[i * 3 + c] = rgb[i * 3 + c] * ( 1f - la ) + layerRgb[i * 3 + c];
							alpha[i] = alpha[i] * ( 1f - la ) + la;
						}
						layerRgb[i * 3] = layerRgb[i * 3 + 1] = layerRgb[i * 3 + 2] = 0f;
						layerA[i] = 0f;
					}
			}

			// Premultiplied to straight
			var output = new byte[count * 4];
			for ( int i = 0; i < count; i++ )
			{
				float a = Math.Clamp( alpha[i], 0f, 1f );
				if ( a <= 0f ) continue;
				for ( int c = 0; c < 3; c++ ) output[i * 4 + c] = (byte)Math.Clamp( rgb[i * 3 + c] / a * 255f + 0.5f, 0f, 255f );
				output[i * 4 + 3] = (byte)( a * 255f + 0.5f );
			}
			return output;
		}

		/// <summary>Bilinear, wrapping (or <paramref name="clamp"/>ed to the edges); v = 0 is the top row.</summary>
		static void Sample( RasterTexture t, float u, float v, bool clamp, out float r, out float g, out float b, out float a )
		{
			float x = u * t.Width - 0.5f, y = v * t.Height - 0.5f;
			if ( !float.IsFinite( x ) || !float.IsFinite( y ) ) { r = g = b = a = 0f; return; }
			int x0 = (int)MathF.Floor( x ), y0 = (int)MathF.Floor( y );
			float fx = x - x0, fy = y - y0;
			int Edge( int i, int n ) => clamp ? Math.Clamp( i, 0, n - 1 ) : Wrap( i, n );
			int xa = Edge( x0, t.Width ), xb = Edge( x0 + 1, t.Width ), ya = Edge( y0, t.Height ), yb = Edge( y0 + 1, t.Height );
			float Get( int px, int py, int c ) => t.Rgba[( py * t.Width + px ) * 4 + c] / 255f;
			float Mix( int c ) => ( Get( xa, ya, c ) * ( 1 - fx ) + Get( xb, ya, c ) * fx ) * ( 1 - fy ) + ( Get( xa, yb, c ) * ( 1 - fx ) + Get( xb, yb, c ) * fx ) * fy;
			r = Mix( 0 ); g = Mix( 1 ); b = Mix( 2 ); a = Mix( 3 );
		}

		static int Wrap( int i, int n ) => ( ( i % n ) + n ) % n;

		/// <summary>The layout-space box of some sprites: (left, bottom, right, top), or null when there are none.</summary>
		/// <summary>
		/// A lens frame: the layout's black masked sprite over the whole view (UI_bino's), drawn into a side x side square
		/// it is stretched to fill; null when it has none. <paramref name="holeX"/> and <paramref name="holeY"/>: how much of
		/// the square's width and height its clear middle spans, through the centre.
		/// </summary>
		public static byte[] Frame( IReadOnlyList<UifFile.Drawable> drawables, int side, Func<ulong, RasterTexture> texture, out float holeX, out float holeY )
		{
			holeX = holeY = 0f;
			var lens = drawables.Where( d => !d.Additive && d.R < 0.05f && d.G < 0.05f && d.B < 0.05f && d.MaskTexture != 0 )
				.OrderByDescending( d => d.X.Max() - d.X.Min() ).FirstOrDefault();
			if ( lens is null ) return null;
			float left = lens.X.Min(), right = lens.X.Max(), bottom = lens.Y.Min(), top = lens.Y.Max();
			var square = new UifFile.Drawable
			{
				Node = lens.Node, Branch = -1, Triangles = lens.Triangles, U = lens.U, V = lens.V, MU = lens.MU, MV = lens.MV, MaterialUv = lens.MaterialUv,
				R = lens.R, G = lens.G, B = lens.B, A = lens.A, BaseTexture = lens.BaseTexture, MaskTexture = lens.MaskTexture,
				X = lens.X.Select( x => ( x - ( left + right ) / 2f ) / MathF.Max( right - left, 1e-3f ) * side ).ToArray(),
				Y = lens.Y.Select( y => ( y - ( top + bottom ) / 2f ) / MathF.Max( top - bottom, 1e-3f ) * side ).ToArray(),
			};
			var rgba = Draw( new[] { square }, side, side, 0f, 0f, 1f, texture );
			int clearX = 0, clearY = 0;
			for ( int i = 0; i < side; i++ )
			{
				if ( rgba[( side / 2 * side + i ) * 4 + 3] < 128 ) clearX++;
				if ( rgba[( i * side + side / 2 ) * 4 + 3] < 128 ) clearY++;
			}
			holeX = clearX / (float)side;
			holeY = clearY / (float)side;
			return rgba;
		}

		public static (float L, float B, float R, float T)? Bounds( IEnumerable<UifFile.Drawable> drawables )
		{
			float l = float.MaxValue, b = float.MaxValue, r = float.MinValue, t = float.MinValue;
			foreach ( var d in drawables )
				for ( int k = 0; k < d.X.Length; k++ )
				{
					l = MathF.Min( l, d.X[k] ); r = MathF.Max( r, d.X[k] );
					b = MathF.Min( b, d.Y[k] ); t = MathF.Max( t, d.Y[k] );
				}
			return l <= r ? (l, b, r, t) : null;
		}
	}
}
