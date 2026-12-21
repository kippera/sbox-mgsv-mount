using System;
using System.Buffers.Binary;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Decodes the largest level of a DDS file to 8-bit RGBA on the CPU (BC1-BC5, BGRA8, A8, L8): for pictures composed
	/// in code, such as the HUD layouts (<see cref="UifRaster"/>). BC4 and L8 come out grey; BC5 red and green; A8 white
	/// with its alpha.
	/// </summary>
	public static class DdsDecoder
	{
		/// <summary>RGBA rows from the top, or null for a format it doesn't read (DX10 headers, cube maps).</summary>
		public static byte[] Decode( byte[] dds, out int width, out int height )
		{
			width = height = 0;
			if ( dds == null || dds.Length < Dds.HeaderSize ) return null;
			var span = dds.AsSpan();
			if ( BinaryPrimitives.ReadUInt32LittleEndian( span ) != 0x20534444 ) return null;
			height = (int)BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 12 ) );
			width = (int)BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 16 ) );
			uint flags = BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 80 ) );
			uint fourCc = BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 84 ) );
			uint bits = BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 88 ) );
			var data = span.Slice( Dds.HeaderSize );
			if ( width <= 0 || height <= 0 || width > 8192 || height > 8192 ) return null;
			var rgba = new byte[width * height * 4];
			if ( ( flags & 0x4 ) != 0 )
			{
				int unit = fourCc is 0x31545844 or 0x31495441 ? 8 : 16;
				int bw = ( width + 3 ) / 4, bh = ( height + 3 ) / 4;
				if ( data.Length < bw * bh * unit ) return null;
				Span<byte> block = stackalloc byte[64];
				for ( int by = 0; by < bh; by++ )
					for ( int bx = 0; bx < bw; bx++ )
					{
						var src = data.Slice( ( by * bw + bx ) * unit, unit );
						switch ( fourCc )
						{
							case 0x31545844: Colour( src, block, true ); break; // DXT1
							case 0x33545844: Colour( src.Slice( 8 ), block, false ); ExplicitAlpha( src, block ); break; // DXT3
							case 0x35545844: Colour( src.Slice( 8 ), block, false ); Channel( src, block, 3 ); break; // DXT5
							case 0x31495441: Channel( src, block, 0 ); Grey( block ); break; // ATI1
							case 0x32495441: Channel( src, block, 0 ); Channel( src.Slice( 8 ), block, 1 ); Opaque( block ); break; // ATI2
							default: return null;
						}
						for ( int y = 0; y < 4; y++ )
						{
							int py = by * 4 + y;
							if ( py >= height ) break;
							for ( int x = 0; x < 4; x++ )
							{
								int px = bx * 4 + x;
								if ( px >= width ) break;
								block.Slice( ( y * 4 + x ) * 4, 4 ).CopyTo( rgba.AsSpan( ( py * width + px ) * 4 ) );
							}
						}
					}
				return rgba;
			}
			int count = width * height;
			if ( bits == 32 && ( flags & 0x40 ) != 0 && data.Length >= count * 4 )
			{
				for ( int i = 0; i < count; i++ )
				{
					rgba[i * 4] = data[i * 4 + 2];
					rgba[i * 4 + 1] = data[i * 4 + 1];
					rgba[i * 4 + 2] = data[i * 4];
					rgba[i * 4 + 3] = data[i * 4 + 3];
				}
				return rgba;
			}
			if ( bits == 8 && data.Length >= count )
			{
				bool alpha = ( flags & 0x2 ) != 0;
				for ( int i = 0; i < count; i++ )
				{
					byte v = data[i];
					rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = alpha ? (byte)255 : v;
					rgba[i * 4 + 3] = alpha ? v : (byte)255;
				}
				return rgba;
			}
			return null;
		}

		/// <summary>A BC1 colour block into 16 RGBA pixels (with BC1's one-bit alpha when <paramref name="punchThrough"/>).</summary>
		static void Colour( ReadOnlySpan<byte> src, Span<byte> block, bool punchThrough )
		{
			ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian( src ), c1 = BinaryPrimitives.ReadUInt16LittleEndian( src.Slice( 2 ) );
			Span<int> r = stackalloc int[4], g = stackalloc int[4], b = stackalloc int[4], a = stackalloc int[4];
			Unpack( c0, out r[0], out g[0], out b[0] );
			Unpack( c1, out r[1], out g[1], out b[1] );
			a[0] = a[1] = a[2] = a[3] = 255;
			if ( c0 > c1 || !punchThrough )
			{
				r[2] = ( 2 * r[0] + r[1] ) / 3; g[2] = ( 2 * g[0] + g[1] ) / 3; b[2] = ( 2 * b[0] + b[1] ) / 3;
				r[3] = ( r[0] + 2 * r[1] ) / 3; g[3] = ( g[0] + 2 * g[1] ) / 3; b[3] = ( b[0] + 2 * b[1] ) / 3;
			}
			else
			{
				r[2] = ( r[0] + r[1] ) / 2; g[2] = ( g[0] + g[1] ) / 2; b[2] = ( b[0] + b[1] ) / 2;
				r[3] = g[3] = b[3] = 0; a[3] = 0;
			}
			uint indices = BinaryPrimitives.ReadUInt32LittleEndian( src.Slice( 4 ) );
			for ( int i = 0; i < 16; i++ )
			{
				int k = (int)( indices >> ( 2 * i ) ) & 3;
				block[i * 4] = (byte)r[k];
				block[i * 4 + 1] = (byte)g[k];
				block[i * 4 + 2] = (byte)b[k];
				block[i * 4 + 3] = (byte)a[k];
			}
		}

		static void Unpack( ushort c, out int r, out int g, out int b )
		{
			r = ( c >> 11 & 31 ) * 255 / 31;
			g = ( c >> 5 & 63 ) * 255 / 63;
			b = ( c & 31 ) * 255 / 31;
		}

		/// <summary>BC2's explicit 4-bit alphas.</summary>
		static void ExplicitAlpha( ReadOnlySpan<byte> src, Span<byte> block )
		{
			for ( int i = 0; i < 16; i++ )
			{
				int nibble = src[i / 2] >> ( ( i & 1 ) * 4 ) & 15;
				block[i * 4 + 3] = (byte)( nibble * 17 );
			}
		}

		/// <summary>A BC3 alpha / BC4 channel block into channel <paramref name="channel"/> of the 16 pixels.</summary>
		static void Channel( ReadOnlySpan<byte> src, Span<byte> block, int channel )
		{
			int e0 = src[0], e1 = src[1];
			Span<int> v = stackalloc int[8];
			v[0] = e0; v[1] = e1;
			if ( e0 > e1 )
				for ( int i = 1; i < 7; i++ ) v[i + 1] = ( ( 7 - i ) * e0 + i * e1 ) / 7;
			else
			{
				for ( int i = 1; i < 5; i++ ) v[i + 1] = ( ( 5 - i ) * e0 + i * e1 ) / 5;
				v[6] = 0; v[7] = 255;
			}
			ulong indices = 0;
			for ( int i = 0; i < 6; i++ ) indices |= (ulong)src[2 + i] << ( 8 * i );
			for ( int i = 0; i < 16; i++ ) block[i * 4 + channel] = (byte)v[(int)( indices >> ( 3 * i ) ) & 7];
		}

		static void Grey( Span<byte> block )
		{
			for ( int i = 0; i < 16; i++ ) { block[i * 4 + 1] = block[i * 4 + 2] = block[i * 4]; block[i * 4 + 3] = 255; }
		}

		static void Opaque( Span<byte> block )
		{
			for ( int i = 0; i < 16; i++ ) { block[i * 4 + 2] = 0; block[i * 4 + 3] = 255; }
		}
	}
}
