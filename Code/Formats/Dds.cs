// DDS header layout as written by Atvaark/FtexTool (MIT): FtexTool/Dds/DdsFileHeader.cs, DdsPixelFormat.cs,
// DdsFileHeaderDx10.cs and the Dds/Enum flags. Rewritten for in-memory use.
using System;
using System.Buffers.Binary;

namespace FoxEngine.Formats
{
	/// <summary>The DDS pixel formats the ftex converter writes.</summary>
	public enum DdsFormat
	{
		/// <summary>32-bit BGRA (masks R 0xff0000, G 0xff00, B 0xff, A 0xff000000).</summary>
		Bgra8,

		/// <summary>8-bit alpha only.</summary>
		A8,

		/// <summary>8-bit luminance (one channel, shown as grey).</summary>
		L8,

		/// <summary>BC1 / "DXT1".</summary>
		Bc1,

		/// <summary>BC2 / "DXT3".</summary>
		Bc2,

		/// <summary>BC3 / "DXT5".</summary>
		Bc3,

		/// <summary>BC4 / "ATI1": one channel.</summary>
		Bc4,

		/// <summary>BC5 / "ATI2": two channels (red and green).</summary>
		Bc5,

		/// <summary>One 32-bit float channel (DX10 header, DXGI_FORMAT_R32_FLOAT).</summary>
		R32Float,

		/// <summary>One 16-bit unsigned normalised channel (DX10 header, DXGI_FORMAT_R16_UNORM).</summary>
		R16,
	}

	/// <summary>
	/// Writes DirectDraw Surface headers. A DDS file is "DDS ", a 124-byte header, an optional 20-byte DX10 header,
	/// then every surface's mip chain from the largest level down (for a cube map: +X, -X, +Y, -Y, +Z, -Z, each with
	/// its own full chain).
	/// </summary>
	public static class Dds
	{
		/// <summary>Size of "DDS " plus the classic header.</summary>
		public const int HeaderSize = 128;

		/// <summary>Size of the extra DX10 header, when the format needs one.</summary>
		public const int Dx10HeaderSize = 20;

		// Header flags
		const uint Caps = 0x1, Height = 0x2, Width = 0x4, Pitch = 0x8, PixelFormat = 0x1000, MipMapCount = 0x20000,
			LinearSize = 0x80000, DepthFlag = 0x800000;

		// Pixel format flags
		const uint AlphaPixels = 0x1, Alpha = 0x2, FourCc = 0x4, Rgb = 0x40, Luminance = 0x20000;

		// Caps and Caps2
		const uint Complex = 0x8, Texture = 0x1000, MipMap = 0x400000;
		const uint CubeMapAllFaces = 0x200 | 0xFC00, Volume = 0x200000;

		/// <summary>True when the format needs the DX10 extension header.</summary>
		public static bool NeedsDx10( DdsFormat format ) => format == DdsFormat.R32Float || format == DdsFormat.R16;

		/// <summary>True for the 4x4 block-compressed formats.</summary>
		public static bool IsBlockCompressed( DdsFormat format )
		{
			return format == DdsFormat.Bc1 || format == DdsFormat.Bc2 || format == DdsFormat.Bc3
				|| format == DdsFormat.Bc4 || format == DdsFormat.Bc5;
		}

		/// <summary>Bytes per 4x4 block for block formats, bytes per pixel for the others.</summary>
		public static int UnitSize( DdsFormat format )
		{
			switch ( format )
			{
				case DdsFormat.Bc1: case DdsFormat.Bc4: return 8;
				case DdsFormat.Bc2: case DdsFormat.Bc3: case DdsFormat.Bc5: return 16;
				case DdsFormat.Bgra8: case DdsFormat.R32Float: return 4;
				case DdsFormat.R16: return 2;
				default: return 1;
			}
		}

		/// <summary>Bytes of one level (one slice of one face) of the given size.</summary>
		public static int LevelSize( DdsFormat format, int width, int height )
		{
			width = Math.Max( 1, width );
			height = Math.Max( 1, height );
			if ( IsBlockCompressed( format ) )
				return Math.Max( 1, (width + 3) / 4 ) * Math.Max( 1, (height + 3) / 4 ) * UnitSize( format );
			return width * height * UnitSize( format );
		}

		/// <summary>
		/// Builds the header (and DX10 header when needed). <paramref name="depth"/> above 1 makes a volume texture;
		/// <paramref name="cube"/> a cube map with all six faces. The data must follow in DDS order.
		/// </summary>
		public static byte[] Header( DdsFormat format, int width, int height, int depth, int mipCount, bool cube )
		{
			bool dx10 = NeedsDx10( format );
			var header = new byte[HeaderSize + (dx10 ? Dx10HeaderSize : 0)];
			var span = header.AsSpan();

			uint flags = Caps | Height | Width | PixelFormat;
			if ( mipCount > 1 ) flags |= MipMapCount;
			if ( depth > 1 ) flags |= DepthFlag;
			bool block = IsBlockCompressed( format );
			flags |= block ? LinearSize : Pitch;
			int pitchOrSize = block ? LevelSize( format, width, height ) : Math.Max( 1, width ) * UnitSize( format );

			uint caps = Texture;
			if ( mipCount > 1 ) caps |= Complex | MipMap;
			if ( cube || depth > 1 ) caps |= Complex;
			uint caps2 = (cube ? CubeMapAllFaces : 0) | (depth > 1 ? Volume : 0);

			Write( span, 0, 0x20534444 ); // "DDS "
			Write( span, 4, 124 );
			Write( span, 8, flags );
			Write( span, 12, (uint)height );
			Write( span, 16, (uint)width );
			Write( span, 20, (uint)pitchOrSize );
			Write( span, 24, (uint)(depth > 1 ? depth : 0) );
			Write( span, 28, (uint)mipCount );

			// Pixel format (32 bytes at 76): size, flags, FourCC, bit count, R, G, B, A masks
			Write( span, 76, 32 );
			switch ( format )
			{
				case DdsFormat.Bgra8:
					PixelMasks( span, Rgb | AlphaPixels, 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000 );
					break;
				case DdsFormat.A8:
					PixelMasks( span, Alpha, 8, 0, 0, 0, 0xFF );
					break;
				case DdsFormat.L8:
					PixelMasks( span, Luminance, 8, 0xFF, 0, 0, 0 );
					break;
				default:
					Write( span, 80, FourCc );
					Write( span, 84, FourCcOf( format ) );
					break;
			}

			Write( span, 108, caps );
			Write( span, 112, caps2 );

			if ( dx10 )
			{
				// DXGI format, resource dimension (3 = 2D, 4 = 3D), misc flags (4 = cube), array size, misc flags 2
				Write( span, 128, format == DdsFormat.R32Float ? 41u : 56u );
				Write( span, 132, depth > 1 ? 4u : 3u );
				Write( span, 136, cube ? 4u : 0u );
				Write( span, 140, 1 );
				Write( span, 144, 0 );
			}

			return header;
		}

		static uint FourCcOf( DdsFormat format )
		{
			switch ( format )
			{
				case DdsFormat.Bc1: return 0x31545844; // "DXT1"
				case DdsFormat.Bc2: return 0x33545844; // "DXT3"
				case DdsFormat.Bc3: return 0x35545844; // "DXT5"
				case DdsFormat.Bc4: return 0x31495441; // "ATI1"
				case DdsFormat.Bc5: return 0x32495441; // "ATI2"
				default: return 0x30315844; // "DX10"
			}
		}

		static void PixelMasks( Span<byte> span, uint flags, uint bits, uint r, uint g, uint b, uint a )
		{
			Write( span, 80, flags );
			Write( span, 88, bits );
			Write( span, 92, r );
			Write( span, 96, g );
			Write( span, 100, b );
			Write( span, 104, a );
		}

		static void Write( Span<byte> span, int offset, uint value )
		{
			BinaryPrimitives.WriteUInt32LittleEndian( span.Slice( offset, 4 ), value );
		}
	}
}
