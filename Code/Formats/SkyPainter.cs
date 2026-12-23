namespace FoxEngine.Formats
{
	using System;
	using System.IO;
	using System.Numerics;

	/// <summary>
	/// A sky for The Phantom Pain, which works its own out from the air and the hour instead of keeping pictures of it: colours
	/// from the horizon up, the game's cloud map drawn over them, its moon, and its distant mountains. All linear light.
	/// </summary>
	public sealed class MapSky
	{
		public Vector3 Zenith, Horizon;

		/// <summary>Added round the sun or moon, and strongest where it meets the horizon.</summary>
		public Vector3 Glow;

		/// <summary>The clouds' colour towards the light and away from it, and how much of the sky they cover (0 to 1).</summary>
		public Vector3 CloudLit, CloudDark;
		public float Cover;

		/// <summary>The disc itself is a moon (the game's picture of it) this bright; otherwise a sun.</summary>
		public bool Moon;
		public float Disc;

		/// <summary>How bright the stars are; 0 for none.</summary>
		public float Stars;

		/// <summary>The mountains on the horizon (.ftex, a strip all the way round), or null, and what they are multiplied by.</summary>
		public string FarView;
		public Vector3 FarTint;
	}

	public static class SkyPainter
	{
		public const string Clouds = "/Assets/tpp/effect/vfx_pic/cloud/fx_cldafg01_st_alp_nmp.ftex", MoonPicture = "/Assets/tpp/effect/gr_pic/gr_mon01_iy_alp_clp.ftex";

		/// <summary>An RGBA8 picture; sampled between its pixels, going on past its edges.</summary>
		sealed class Picture
		{
			public byte[] Data;
			public int Width, Height;

			public Vector4 At( float u, float v, bool wrapDown = true )
			{
				u = (u - MathF.Floor( u )) * Width - 0.5f;
				v = (wrapDown ? v - MathF.Floor( v ) : Math.Clamp( v, 0, 1 )) * Height - 0.5f;
				int x = (int)MathF.Floor( u ), y = (int)MathF.Floor( v );
				float fx = u - x, fy = v - y;
				return Vector4.Lerp( Vector4.Lerp( Pixel( x, y, wrapDown ), Pixel( x + 1, y, wrapDown ), fx ), Vector4.Lerp( Pixel( x, y + 1, wrapDown ), Pixel( x + 1, y + 1, wrapDown ), fx ), fy );
			}

			Vector4 Pixel( int x, int y, bool wrapDown )
			{
				x = (x % Width + Width) % Width;
				y = wrapDown ? (y % Height + Height) % Height : Math.Clamp( y, 0, Height - 1 );
				int at = (y * Width + x) * 4;
				return new Vector4( Data[at], Data[at + 1], Data[at + 2], Data[at + 3] ) / 255;
			}
		}

		static Picture Read( FileIndex files, string path, int largest )
		{
			if ( path == null || !files.TryGet( path, out var location ) ) return null;
			var dds = FtexFile.Read( location.Read() ).ToDds( FtexLookup.SideFiles( files, location ), largest, out _ );
			return dds != null && DdsDecoder.Decode( dds, out int width, out int height ) is { } data ? new Picture { Data = data, Width = width, Height = height } : null;
		}

		/// <summary>The faces +X, -X, +Y, -Y, +Z, -Z after one another as linear RGB, <paramref name="light"/> towards the sun or moon.</summary>
		public static float[] Paint( MapSky sky, Vector3 light, FileIndex files, int size )
		{
			light = Vector3.Normalize( light );
			var clouds = sky.Cover > 0 ? Read( files, Clouds, 1024 ) : null;
			var moon = sky.Moon ? Read( files, MoonPicture, 128 ) : null;
			var far = Read( files, sky.FarView, 2048 );
			var side = Vector3.Normalize( Vector3.Cross( light, MathF.Abs( light.Z ) > 0.99f ? Vector3.UnitX : Vector3.UnitZ ) );
			var above = Vector3.Cross( side, light );
			// Larger than the real ones' quarter of a degree, as the game's is
			float disc = MathF.Tan( (sky.Moon ? 1.3f : 0.5f) * MathF.PI / 180 );

			var result = new float[6 * size * size * 3];
			for ( int face = 0, to = 0; face < 6; face++ )
				for ( int row = 0; row < size; row++ )
					for ( int column = 0; column < size; column++, to += 3 )
					{
						var d = Vector3.Normalize( SkyCube.Direction( face, (column + 0.5f) / size * 2 - 1, (row + 0.5f) / size * 2 - 1 ) );
						float up = MathF.Max( d.Z, 0 ), towards = Vector3.Dot( d, light );
						// The air gets thinner fast at first; below the horizon it is haze
						float low = MathF.Exp( -up * 5 );
						var colour = Vector3.Lerp( sky.Zenith, sky.Horizon, low );
						float near = MathF.Max( towards, 0 );
						colour += sky.Glow * (MathF.Pow( near, 8 ) * 0.35f * (0.4f + 0.6f * low) + MathF.Pow( near, 90 ) * 0.65f);

						float cover = 0;
						if ( clouds != null && d.Z > 0.015f )
						{
							// A flat sheet of them overhead: the one picture at two sizes, so its repeats don't show
							float reach = 0.22f / (d.Z + 0.12f);
							float a = clouds.At( d.X * reach + 0.13f, d.Y * reach + 0.37f ).W, b = clouds.At( d.X * reach * 2.7f + 0.61f, d.Y * reach * 2.7f + 0.17f ).W;
							float thick = a * 0.72f + b * 0.28f, from = 0.74f - sky.Cover * 0.62f;
							cover = Smooth( from, from + 0.3f, thick ) * Smooth( 0.015f, 0.12f, d.Z );
							float lit = Math.Clamp( 0.45f + 0.55f * near - (thick - from) * 0.7f, 0, 1 );
							colour = Vector3.Lerp( colour, Vector3.Lerp( sky.CloudDark, sky.CloudLit, lit ) + sky.Glow * MathF.Pow( near, 12 ) * 0.4f * (1 - cover * 0.6f), cover * 0.92f );
						}

						if ( sky.Stars > 0 && d.Z > 0 ) colour += new Vector3( Star( d ) * sky.Stars * (1 - cover) * Smooth( 0.02f, 0.25f, d.Z ) );
						if ( towards > 0.9f && sky.Disc > 0 )
						{
							float x = Vector3.Dot( d, side ) / towards / disc, y = Vector3.Dot( d, above ) / towards / disc, clear = 1 - cover * 0.85f;
							if ( moon != null && MathF.Abs( x ) < 1 && MathF.Abs( y ) < 1 )
							{
								var pixel = moon.At( x / 2 + 0.5f, 0.5f - y / 2, false );
								colour = Vector3.Lerp( colour, colour * 0.3f + new Vector3( pixel.X * pixel.X, pixel.Y * pixel.Y, pixel.Z * pixel.Z ) * sky.Disc, pixel.W * clear );
							}
							else if ( moon == null ) colour += new Vector3( 1, 0.95f, 0.85f ) * sky.Disc * clear * Smooth( 1.15f, 0.85f, MathF.Sqrt( x * x + y * y ) );
						}

						if ( far != null )
						{
							// A strip 45 degrees wide for each eighth of its width: twice round, from 1.5 degrees under the horizon
							float high = MathF.Atan2( d.Z, MathF.Sqrt( d.X * d.X + d.Y * d.Y ) ) * 180 / MathF.PI;
							float tall = 360f / 2 * far.Height / far.Width * 0.45f, v = 1 - (high + 1.5f) / tall;
							if ( v is > 0 and < 1 )
							{
								var pixel = far.At( MathF.Atan2( d.Y, d.X ) / MathF.PI, v, false );
								var mountain = new Vector3( pixel.X * pixel.X, pixel.Y * pixel.Y, pixel.Z * pixel.Z ) * sky.FarTint;
								colour = Vector3.Lerp( colour, Vector3.Lerp( mountain, sky.Horizon, 0.45f ), pixel.W );
							}
						}
						result[to] = colour.X;
						result[to + 1] = colour.Y;
						result[to + 2] = colour.Z;
					}
			return result;
		}

		static float Smooth( float from, float to, float value )
		{
			float t = Math.Clamp( (value - from) / (to - from), 0, 1 );
			return t * t * (3 - 2 * t);
		}

		/// <summary>One star here and there in cells on the sphere, most of them faint.</summary>
		static float Star( Vector3 d )
		{
			const float cells = 90;
			int x = (int)MathF.Floor( d.X * cells ), y = (int)MathF.Floor( d.Y * cells ), z = (int)MathF.Floor( d.Z * cells );
			uint h = unchecked( (uint)(x * 73856093 ^ y * 19349663 ^ z * 83492791) );
			h = unchecked( (h ^ h >> 13) * 1274126177 );
			h ^= h >> 16;
			if ( h % 100 >= 4 ) return 0;
			var at = Vector3.Normalize( new Vector3( x + 0.2f + (h >> 8 & 63) / 105f, y + 0.2f + (h >> 14 & 63) / 105f, z + 0.2f + (h >> 20 & 63) / 105f ) );
			float strength = (h >> 24 & 255) / 255f;
			// About a pixel of a face 512 wide
			float away = Vector3.Distance( at, d ) / 0.0028f;
			return MathF.Max( 0, 1 - away ) * (0.06f + strength * strength * strength * strength);
		}
	}
}
