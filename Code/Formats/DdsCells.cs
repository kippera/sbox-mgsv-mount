using System;
using System.Buffers.Binary;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Cuts a flipbook texture (a DDS laid out as a grid of cells) into one DDS per cell, without decoding it: block
	/// formats are cut along their 4 x 4 blocks, plain formats along pixels. Each cell keeps the mip levels that still
	/// split evenly (at least one block across). Used for effect sprites, whose cells the engine can't pick per particle.
	/// </summary>
	public static class DdsCells
	{
		/// <summary>
		/// The cells of <paramref name="dds"/>, row by row from the top left, or null when it can't be cut (a cube map, a
		/// volume, a format with a DX10 header, or cells that aren't a whole number of blocks).
		/// </summary>
		public static byte[][] Cut( byte[] dds, int columns, int rows )
		{
			if ( dds == null || dds.Length < Dds.HeaderSize || columns < 1 || rows < 1 ) return null;
			var span = dds.AsSpan();
			if ( BinaryPrimitives.ReadUInt32LittleEndian( span ) != 0x20534444 ) return null;
			int height = (int)BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 12 ) );
			int width = (int)BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 16 ) );
			int depth = (int)BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 24 ) );
			int mips = Math.Max( 1, (int)BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 28 ) ) );
			uint caps2 = BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 112 ) );
			if ( depth > 1 || ( caps2 & 0x200 ) != 0 ) return null;
			if ( !TryFormat( span, out var format ) ) return null;

			bool block = Dds.IsBlockCompressed( format );
			int unit = block ? 4 : 1;
			if ( width % columns != 0 || height % rows != 0 ) return null;
			int cellWidth = width / columns, cellHeight = height / rows;
			if ( cellWidth % unit != 0 || cellHeight % unit != 0 ) return null;

			// Mip levels that still cut into whole blocks
			int levels = 0;
			for ( int m = 0; m < mips; m++ )
			{
				int cw = cellWidth >> m, ch = cellHeight >> m;
				if ( cw < unit || ch < unit || ( width >> m ) % columns != 0 || ( height >> m ) % rows != 0 || cw % unit != 0 || ch % unit != 0 ) break;
				levels++;
			}
			if ( levels == 0 ) return null;

			// Where each level starts in the source
			var levelOffset = new int[mips];
			int offset = Dds.HeaderSize;
			for ( int m = 0; m < mips; m++ )
			{
				levelOffset[m] = offset;
				offset += Dds.LevelSize( format, Math.Max( 1, width >> m ), Math.Max( 1, height >> m ) );
			}
			if ( offset > dds.Length ) return null;

			int unitSize = Dds.UnitSize( format );
			var cells = new byte[columns * rows][];
			for ( int r = 0; r < rows; r++ )
				for ( int c = 0; c < columns; c++ )
				{
					var header = Dds.Header( format, cellWidth, cellHeight, 1, levels, false );
					int size = header.Length;
					for ( int m = 0; m < levels; m++ ) size += Dds.LevelSize( format, cellWidth >> m, cellHeight >> m );
					var cell = new byte[size];
					header.CopyTo( cell, 0 );
					int write = header.Length;
					for ( int m = 0; m < levels; m++ )
					{
						int levelWidth = width >> m, cw = cellWidth >> m, ch = cellHeight >> m;
						int rowBytes = ( levelWidth / unit ) * unitSize; // one row of blocks (or pixels) of the whole level
						int cellRowBytes = ( cw / unit ) * unitSize;
						int firstRow = r * ( ch / unit ), firstColumn = c * ( cw / unit );
						for ( int y = 0; y < ch / unit; y++ )
						{
							int from = levelOffset[m] + ( firstRow + y ) * rowBytes + firstColumn * unitSize;
							Buffer.BlockCopy( dds, from, cell, write, cellRowBytes );
							write += cellRowBytes;
						}
					}
					cells[r * columns + c] = cell;
				}
			return cells;
		}

		/// <summary>
		/// A copy of <paramref name="dds"/> with every pixel's colour made white and its alpha kept, without decoding it
		/// (for normal maps drawn as a liquid's shape: TppLiquidMaterial2Node). Block formats get white end points (BC1
		/// keeps its transparent texels); BGRA gets white RGB. Null for formats that keep no alpha to show (BC4, BC5, L8,
		/// DX10 headers).
		/// </summary>
		public static byte[] WhiteWithAlpha( byte[] dds )
		{
			if ( dds == null || dds.Length < Dds.HeaderSize ) return null;
			var span = dds.AsSpan();
			if ( BinaryPrimitives.ReadUInt32LittleEndian( span ) != 0x20534444 ) return null;
			if ( !TryFormat( span, out var format ) ) return null;
			var result = new byte[dds.Length];
			Buffer.BlockCopy( dds, 0, result, 0, dds.Length );
			int start = Dds.HeaderSize;
			switch ( format )
			{
				case DdsFormat.Bc1:
					for ( int at = start; at + 8 <= result.Length; at += 8 )
					{
						ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian( result.AsSpan( at ) );
						ushort c1 = BinaryPrimitives.ReadUInt16LittleEndian( result.AsSpan( at + 2 ) );
						uint indices = BinaryPrimitives.ReadUInt32LittleEndian( result.AsSpan( at + 4 ) );
						// Two equal end points select the three-colour mode, where index 3 is transparent: keep those texels
						uint kept = 0;
						if ( c0 <= c1 )
							for ( int t = 0; t < 16; t++ )
								if ( ( ( indices >> ( 2 * t ) ) & 3 ) == 3 ) kept |= 3u << ( 2 * t );
						BinaryPrimitives.WriteUInt16LittleEndian( result.AsSpan( at ), 0xFFFF );
						BinaryPrimitives.WriteUInt16LittleEndian( result.AsSpan( at + 2 ), 0xFFFF );
						BinaryPrimitives.WriteUInt32LittleEndian( result.AsSpan( at + 4 ), kept );
					}
					return result;
				case DdsFormat.Bc2:
				case DdsFormat.Bc3:
					// 8 bytes of alpha, then a colour block (always four-colour here)
					for ( int at = start; at + 16 <= result.Length; at += 16 )
					{
						BinaryPrimitives.WriteUInt16LittleEndian( result.AsSpan( at + 8 ), 0xFFFF );
						BinaryPrimitives.WriteUInt16LittleEndian( result.AsSpan( at + 10 ), 0xFFFF );
						BinaryPrimitives.WriteUInt32LittleEndian( result.AsSpan( at + 12 ), 0 );
					}
					return result;
				case DdsFormat.Bgra8:
					for ( int at = start; at + 4 <= result.Length; at += 4 )
						result[at] = result[at + 1] = result[at + 2] = 255;
					return result;
				case DdsFormat.A8:
					return result;
				default:
					return null;
			}
		}

		static bool TryFormat( ReadOnlySpan<byte> header, out DdsFormat format )
		{
			format = default;
			uint flags = BinaryPrimitives.ReadUInt32LittleEndian( header.Slice( 80 ) );
			uint fourCc = BinaryPrimitives.ReadUInt32LittleEndian( header.Slice( 84 ) );
			uint bits = BinaryPrimitives.ReadUInt32LittleEndian( header.Slice( 88 ) );
			if ( ( flags & 0x4 ) != 0 )
			{
				switch ( fourCc )
				{
					case 0x31545844: format = DdsFormat.Bc1; return true; // DXT1
					case 0x33545844: format = DdsFormat.Bc2; return true; // DXT3
					case 0x35545844: format = DdsFormat.Bc3; return true; // DXT5
					case 0x31495441: format = DdsFormat.Bc4; return true; // ATI1
					case 0x32495441: format = DdsFormat.Bc5; return true; // ATI2
					default: return false; // DX10 and others
				}
			}
			if ( bits == 32 && ( flags & 0x40 ) != 0 ) { format = DdsFormat.Bgra8; return true; }
			if ( bits == 8 && ( flags & 0x2 ) != 0 ) { format = DdsFormat.A8; return true; }
			if ( bits == 8 && ( flags & 0x20000 ) != 0 ) { format = DdsFormat.L8; return true; }
			return false;
		}
	}
}
