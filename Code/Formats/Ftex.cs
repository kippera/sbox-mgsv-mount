// Ported from Atvaark/FtexTool (MIT), read side only: FtexTool/Ftex/FtexFile.cs, FtexFileMipMapInfo.cs,
// FtexTool/Ftexs/FtexsFileMipMap.cs, FtexsFileChunk.cs, FtexsFileChunkIndex.cs and FtexDdsConverter.cs (ConvertToDds).
// Header field names follow kapuragu/FoxEngineTemplates (MIT) ftex.bt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace FoxEngine.Formats
{
	/// <summary>Pixel formats an .ftex can hold (the header's format field).</summary>
	public enum FtexPixelFormat
	{
		/// <summary>8-bit BGRA, uncompressed.</summary>
		B8G8R8A8 = 0,

		/// <summary>One 8-bit channel, a grey value (only a few noise and flat-grey effect textures use it).</summary>
		A8 = 1,

		/// <summary>BC1 / DXT1.</summary>
		Bc1 = 2,

		/// <summary>BC2 / DXT3.</summary>
		Bc2 = 3,

		/// <summary>BC3 / DXT5.</summary>
		Bc3 = 4,

		/// <summary>BC5 (two channels). Not used by either game's data.</summary>
		Bc5 = 5,

		/// <summary>One 32-bit float channel. Not used by either game's data.</summary>
		R32Float = 6,

		/// <summary>16-bit depth. Not used by either game's data.</summary>
		D16 = 7,
	}

	/// <summary>The header's feature flags.</summary>
	[Flags]
	public enum FtexFeatures : uint
	{
		/// <summary>No flags.</summary>
		None = 0,

		/// <summary>Set on every texture in both games.</summary>
		Compressed = 0x1,

		/// <summary>The colour channels are sRGB-encoded (colour textures); clear for data textures.</summary>
		Srgb = 0x2,

		/// <summary>A cube map.</summary>
		Cube = 0x4,

		/// <summary>A normal map (BC3 with X in alpha and Y in green; see <see cref="FtexFile.IsNormalMap"/>).</summary>
		Normal = 0x8,

		/// <summary>Set on every texture in both games (mips live in .N.ftexs side files the game streams).</summary>
		Streamed = 0x1000000,
	}

	/// <summary>What an .ftex holds: a plain 2D image, a cube map, or a volume (depth above 1).</summary>
	public enum FtexTextureType
	{
		/// <summary>A 2D texture.</summary>
		Texture2D,

		/// <summary>A cube map: six faces.</summary>
		Cube,

		/// <summary>A volume texture (several depth slices).</summary>
		Volume,
	}

	/// <summary>Where one mip level (of one cube face) is stored.</summary>
	public sealed class FtexMip
	{
		/// <summary>Offset of the level's chunk table (or of its raw data, when <see cref="ChunkCount"/> is 0) in its file.</summary>
		public int Offset;

		/// <summary>Bytes of the level once unpacked.</summary>
		public int UncompressedSize;

		/// <summary>Bytes the level takes in its file: the chunk table, the packed chunks and padding.</summary>
		public int CompressedSize;

		/// <summary>The level number, 0 being the largest.</summary>
		public int Index;

		/// <summary>Which file holds it: 0 is the .ftex itself, N is "&lt;name&gt;.N.ftexs".</summary>
		public int FileNumber;

		/// <summary>Number of chunks; 0 means one raw, uncompressed block.</summary>
		public int ChunkCount;

		/// <summary>Cube face (0..5 in DDS order +X, -X, +Y, -Y, +Z, -Z); 0 for other textures.</summary>
		public int Face;
	}

	/// <summary>
	/// A Fox Engine texture (.ftex). The .ftex is a small header (format, size, flags) and a table saying where each mip
	/// level lives: in the .ftex itself (file 0) or in a side file "&lt;same path&gt;.N.ftexs". In both games' data every
	/// level is in a side file: ".1.ftexs" holds all the small levels, and each larger level has a file of its own up to
	/// the largest in the highest-numbered file, so the game can stream detail in. A stored level is a table of 8-byte
	/// chunk records (packed size, unpacked size, offset from the table) followed by the chunks, each zlib-compressed
	/// unless both sizes are equal. Unpacked, the pixels are exactly what a DDS file holds, so
	/// <see cref="ToDds(Func{int, byte[]})"/> only adds a DDS header and lays the levels out. A cube map has one table
	/// entry per face and level, face by face, in DDS face order; volume textures (colour grading tables) store all
	/// slices of a level together.
	/// </summary>
	/// <remarks>Parsing and conversion hold no shared state, so different threads may convert textures at once.</remarks>
	public sealed class FtexFile
	{
		/// <summary>"FTEX" read as a little-endian number.</summary>
		const uint Magic = 0x58455446;

		/// <summary>Bytes before the mip table.</summary>
		public const int HeaderSize = 64;

		const int MipRecordSize = 16;
		const int ChunkRecordSize = 8;

		/// <summary>
		/// High bit of a chunk record's offset. FtexTool sets it on a level stored as one unpacked chunk; the offset is the
		/// rest of the word either way.
		/// </summary>
		const uint RawChunkFlag = 0x80000000;

		readonly byte[] ftex;
		readonly List<FtexMip> mips;

		/// <summary>Format version: 2.03 in both The Phantom Pain and Ground Zeroes.</summary>
		public float Version { get; private set; }

		/// <summary>The header's pixel format.</summary>
		public FtexPixelFormat PixelFormat { get; private set; }

		/// <summary>Width of the largest level in pixels.</summary>
		public int Width { get; private set; }

		/// <summary>Height of the largest level in pixels.</summary>
		public int Height { get; private set; }

		/// <summary>Depth: 1 for 2D textures and cube maps, the slice count for volume textures (colour lookup tables).</summary>
		public int Depth { get; private set; }

		/// <summary>Number of mip levels per face.</summary>
		public int MipCount { get; private set; }

		/// <summary>Sampler filter: 0 point, 1 linear with point mips, 2 trilinear.</summary>
		public int FilterType { get; private set; }

		/// <summary>Sampler addressing, one nibble per axis: 0 clamp, 1 wrap, 2 mirror, 3 border (0x111 = wrap).</summary>
		public int AddressingMode { get; private set; }

		/// <summary>The feature flags (sRGB, cube, normal map, streamed).</summary>
		public FtexFeatures Features { get; private set; }

		/// <summary>How many .N.ftexs side files the texture has (0: everything is inside the .ftex).</summary>
		public int FtexsFileCount { get; private set; }

		/// <summary>The header byte after the side file count; always <see cref="FtexsFileCount"/> - 1 on the games' data.</summary>
		public int HighestMip { get; private set; }

		/// <summary>The 16 bytes that end the header (a hash of the texture).</summary>
		public byte[] Hash { get; private set; }

		/// <summary>Every table entry: for a cube map all six faces' levels, face by face.</summary>
		public IReadOnlyList<FtexMip> Mips => mips;

		/// <summary>
		/// True when the colour channels hold sRGB-encoded colour (sample with sRGB decoding): base colour (_bsm), layer
		/// colour (_lym) and cube maps. Masks, specular and normal maps are linear.
		/// </summary>
		public bool IsSrgb => (Features & FtexFeatures.Srgb) != 0;

		/// <summary>
		/// True for normal maps (_nrm, _hnm). They are BC3 "DXT5nm": tangent X in alpha, Y in green, red and blue a
		/// constant 0.51; Z is rebuilt as sqrt(1 - x² - y²). Green grows towards the bottom of the image (the DirectX
		/// convention), so a renderer that expects Y up must flip it.
		/// </summary>
		public bool IsNormalMap => (Features & FtexFeatures.Normal) != 0;

		/// <summary>2D, cube or volume.</summary>
		public FtexTextureType TextureType
		{
			get
			{
				if ( (Features & FtexFeatures.Cube) != 0 ) return FtexTextureType.Cube;
				return Depth > 1 ? FtexTextureType.Volume : FtexTextureType.Texture2D;
			}
		}

		/// <summary>Number of faces: 6 for cube maps, otherwise 1.</summary>
		public int FaceCount => (Features & FtexFeatures.Cube) != 0 ? 6 : 1;

		/// <summary>The DDS format the pixel data converts to unchanged.</summary>
		public DdsFormat DdsFormat => DdsFormatOf( PixelFormat );

		/// <summary>
		/// The DDS format for an ftex pixel format. The one-channel format (1) becomes an 8-bit luminance DDS, which
		/// engines read as grey (the value in red, green and blue).
		/// </summary>
		public static DdsFormat DdsFormatOf( FtexPixelFormat format )
		{
			switch ( format )
			{
				case FtexPixelFormat.B8G8R8A8: return DdsFormat.Bgra8;
				case FtexPixelFormat.A8: return DdsFormat.L8;
				case FtexPixelFormat.Bc1: return DdsFormat.Bc1;
				case FtexPixelFormat.Bc2: return DdsFormat.Bc2;
				case FtexPixelFormat.Bc3: return DdsFormat.Bc3;
				case FtexPixelFormat.Bc5: return DdsFormat.Bc5;
				case FtexPixelFormat.R32Float: return DdsFormat.R32Float;
				case FtexPixelFormat.D16: return DdsFormat.R16;
				default: throw new InvalidDataException( "Unknown ftex pixel format " + (int)format );
			}
		}

		FtexFile( byte[] ftex, int records )
		{
			this.ftex = ftex;
			mips = new List<FtexMip>( records );
		}

		/// <summary>True when the data starts with "FTEX".</summary>
		public static bool IsFtex( ReadOnlySpan<byte> data )
		{
			return data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian( data ) == Magic;
		}

		/// <summary>
		/// Parses an .ftex. The bytes are kept (levels stored inside the .ftex are read from them later), so they must not
		/// change while the texture is in use.
		/// </summary>
		public static FtexFile Read( byte[] ftex )
		{
			if ( ftex == null || ftex.Length < HeaderSize || !IsFtex( ftex ) )
				throw new InvalidDataException( "Not an ftex texture" );

			// Header: "FTEX", version (float), pixel format, width, height, depth (u16 each), mip count, filter (u8),
			// addressing (u16), 1 (u16), 0 (u16), 0 (u32), feature flags (u32), side file count, highest mip (u8),
			// 14 zero bytes, a 16-byte hash. Then the 16-byte mip records: one per level, or for a cube map one per face
			// and level.
			var span = ftex.AsSpan();
			int mipCount = span[16];
			var features = (FtexFeatures)BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 28 ) );
			int faces = (features & FtexFeatures.Cube) != 0 ? 6 : 1;
			int records = mipCount * faces;
			if ( mipCount == 0 || HeaderSize + records * MipRecordSize > ftex.Length )
				throw new InvalidDataException( "Ftex mip table is empty or runs past the end of the file" );

			var file = new FtexFile( ftex, records )
			{
				Version = BinaryPrimitives.ReadSingleLittleEndian( span.Slice( 4 ) ),
				PixelFormat = (FtexPixelFormat)BinaryPrimitives.ReadUInt16LittleEndian( span.Slice( 8 ) ),
				Width = BinaryPrimitives.ReadUInt16LittleEndian( span.Slice( 10 ) ),
				Height = BinaryPrimitives.ReadUInt16LittleEndian( span.Slice( 12 ) ),
				Depth = Math.Max( 1, (int)BinaryPrimitives.ReadUInt16LittleEndian( span.Slice( 14 ) ) ),
				MipCount = mipCount,
				FilterType = span[17],
				AddressingMode = BinaryPrimitives.ReadUInt16LittleEndian( span.Slice( 18 ) ),
				Features = features,
				FtexsFileCount = span[32],
				HighestMip = span[33],
				Hash = span.Slice( 48, 16 ).ToArray(),
			};

			if ( file.Width == 0 || file.Height == 0 )
				throw new InvalidDataException( "Ftex has no size" );
			DdsFormatOf( file.PixelFormat ); // throws on an unknown format

			for ( int i = 0; i < records; i++ )
			{
				// Mip record: offset, unpacked size, packed size (u32 each), level, file number (u8), chunk count (u16)
				var record = span.Slice( HeaderSize + i * MipRecordSize, MipRecordSize );
				var mip = new FtexMip
				{
					Offset = BinaryPrimitives.ReadInt32LittleEndian( record ),
					UncompressedSize = BinaryPrimitives.ReadInt32LittleEndian( record.Slice( 4 ) ),
					CompressedSize = BinaryPrimitives.ReadInt32LittleEndian( record.Slice( 8 ) ),
					Index = record[12],
					FileNumber = record[13],
					ChunkCount = BinaryPrimitives.ReadUInt16LittleEndian( record.Slice( 14 ) ),
					Face = i / mipCount,
				};
				if ( mip.Index != i % mipCount )
					throw new InvalidDataException( $"Ftex mip record {i} is for level {mip.Index}, expected {i % mipCount}" );
				file.mips.Add( mip );
			}

			return file;
		}

		/// <summary>Width of a level in pixels.</summary>
		public int LevelWidth( int level ) => Math.Max( 1, Width >> level );

		/// <summary>Height of a level in pixels.</summary>
		public int LevelHeight( int level ) => Math.Max( 1, Height >> level );

		/// <summary>Depth of a level (1 except for volume textures).</summary>
		public int LevelDepth( int level ) => Math.Max( 1, Depth >> level );

		/// <summary>Bytes one face of a level unpacks to (all its depth slices).</summary>
		public int ExpectedLevelSize( int level )
		{
			return Dds.LevelSize( DdsFormat, LevelWidth( level ), LevelHeight( level ) ) * LevelDepth( level );
		}

		/// <summary>The table entry for a level of a face.</summary>
		public FtexMip MipOf( int face, int level ) => mips[face * MipCount + level];

		/// <summary>
		/// Unpacks one stored level. <paramref name="file"/> is the bytes of the file the level lives in (the .ftex for
		/// file number 0, else the matching .ftexs).
		/// </summary>
		public byte[] ReadMip( FtexMip mip, byte[] file )
		{
			if ( file == null ) throw new ArgumentNullException( nameof( file ) );

			// One Ground Zeroes texture (afgh_irpl001_srm) records a bogus offset for the only level in its .3.ftexs;
			// the game evidently reads such a file from the start, so fall back to that.
			int offset = mip.Offset;
			if ( mip.FileNumber != 0 && !Fits( mip, offset, file ) && OnlyLevelIn( mip.FileNumber ) && Fits( mip, 0, file ) )
				offset = 0;

			var result = new byte[mip.UncompressedSize];
			if ( mip.ChunkCount == 0 )
			{
				// One raw block of the unpacked size
				if ( offset < 0 || (long)offset + mip.UncompressedSize > file.Length )
					throw new InvalidDataException( $"Level {mip.Index} lies outside its file" );
				Buffer.BlockCopy( file, offset, result, 0, mip.UncompressedSize );
				return result;
			}

			if ( offset < 0 || (long)offset + (long)mip.ChunkCount * ChunkRecordSize > file.Length )
				throw new InvalidDataException( $"Level {mip.Index} chunk table lies outside its file" );

			int written = 0;
			for ( int c = 0; c < mip.ChunkCount; c++ )
			{
				// Chunk record: packed size, unpacked size (u16 each), offset from the start of the table (u32)
				int at = offset + c * ChunkRecordSize;
				int packed = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( at ) );
				int size = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( at + 2 ) );
				long start = (long)offset + (BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( at + 4 ) ) & ~RawChunkFlag);

				if ( start + packed > file.Length )
					throw new InvalidDataException( $"Level {mip.Index} chunk {c} lies outside its file" );
				if ( written + size > result.Length )
					throw new InvalidDataException( $"Level {mip.Index} chunks unpack past the level's size" );

				if ( packed == size )
					Buffer.BlockCopy( file, (int)start, result, written, size );
				else
					Inflate( file, (int)start, packed, result, written, size, mip.Index, c );
				written += size;
			}

			if ( written != result.Length )
				throw new InvalidDataException( $"Level {mip.Index} chunks unpack to {written} bytes, expected {result.Length}" );
			return result;
		}

		/// <summary>True when a level's chunk table and every chunk it lists fit inside the file at that offset.</summary>
		static bool Fits( FtexMip mip, int offset, byte[] file )
		{
			if ( offset < 0 ) return false;
			if ( mip.ChunkCount == 0 ) return (long)offset + mip.UncompressedSize <= file.Length;
			if ( (long)offset + (long)mip.ChunkCount * ChunkRecordSize > file.Length ) return false;
			for ( int c = 0; c < mip.ChunkCount; c++ )
			{
				int at = offset + c * ChunkRecordSize;
				int packed = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( at ) );
				long start = (long)offset + (BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( at + 4 ) ) & ~RawChunkFlag);
				if ( start + packed > file.Length ) return false;
			}
			return true;
		}

		bool OnlyLevelIn( int fileNumber )
		{
			int count = 0;
			foreach ( var mip in mips )
				if ( mip.FileNumber == fileNumber ) count++;
			return count == 1;
		}

		/// <summary>
		/// The texture as a DDS file: a header plus the full mip chain, largest level first (for a cube map each face's
		/// whole chain in turn). <paramref name="readFtexs"/> returns the bytes of "&lt;same path&gt;.N.ftexs" for N, or null
		/// when that file doesn't exist. Levels whose file is missing are dropped from the top of the chain, so the result
		/// is smaller but still complete; it throws when no level is left or a gap would be left in the middle.
		/// </summary>
		public byte[] ToDds( Func<int, byte[]> readFtexs )
		{
			int skipped;
			return ToDds( readFtexs, out skipped );
		}

		/// <summary>
		/// As <see cref="ToDds(Func{int, byte[]})"/>; <paramref name="skippedLevels"/> says how many of the largest levels
		/// were left out because their .ftexs was missing.
		/// </summary>
		public byte[] ToDds( Func<int, byte[]> readFtexs, out int skippedLevels )
		{
			return ToDds( readFtexs, 0, out skippedLevels );
		}

		/// <summary>
		/// As <see cref="ToDds(Func{int, byte[]})"/>, leaving out (and not reading) every level wider or taller than
		/// <paramref name="maxSize"/> pixels (0: no limit). <paramref name="skippedLevels"/> counts all levels left out,
		/// for size or for a missing .ftexs. The smallest level is always kept.
		/// </summary>
		public byte[] ToDds( Func<int, byte[]> readFtexs, int maxSize, out int skippedLevels )
		{
			var faces = ReadLevels( readFtexs, maxSize, out skippedLevels );
			int first = skippedLevels;
			int count = faces[0].Count;

			var header = Dds.Header( DdsFormat, LevelWidth( first ), LevelHeight( first ), LevelDepth( first ), count, faces.Count == 6 );
			long total = header.Length;
			foreach ( var levels in faces )
				foreach ( var level in levels )
					total += level.Length;
			if ( total > int.MaxValue ) throw new InvalidDataException( "Texture too large" );

			var dds = new byte[total];
			Buffer.BlockCopy( header, 0, dds, 0, header.Length );
			int at = header.Length;
			foreach ( var levels in faces )
			{
				foreach ( var level in levels )
				{
					Buffer.BlockCopy( level, 0, dds, at, level.Length );
					at += level.Length;
				}
			}
			return dds;
		}

		/// <summary>
		/// Unpacks every level that can be read: one list per face, largest level first, each checked against its
		/// expected size. Levels larger than <paramref name="maxSize"/> (when above 0) or whose side file is missing are
		/// skipped from the top (counted in <paramref name="skippedLevels"/>), the same for every face.
		/// </summary>
		public List<List<byte[]>> ReadLevels( Func<int, byte[]> readFtexs, int maxSize, out int skippedLevels )
		{
			var files = new Dictionary<int, byte[]>();
			byte[] FileOf( int number )
			{
				if ( number == 0 ) return ftex;
				byte[] bytes;
				if ( !files.TryGetValue( number, out bytes ) )
				{
					bytes = readFtexs == null ? null : readFtexs( number );
					files[number] = bytes;
				}
				return bytes;
			}

			// The first level within the size limit whose file (for every face) is present
			skippedLevels = 0;
			if ( maxSize > 0 )
				while ( skippedLevels < MipCount - 1 && Math.Max( LevelWidth( skippedLevels ), LevelHeight( skippedLevels ) ) > maxSize )
					skippedLevels++;
			while ( skippedLevels < MipCount )
			{
				bool present = true;
				for ( int face = 0; face < FaceCount && present; face++ )
					present = FileOf( MipOf( face, skippedLevels ).FileNumber ) != null;
				if ( present ) break;
				skippedLevels++;
			}
			if ( skippedLevels == MipCount )
				throw new InvalidDataException( $"Every level's .ftexs is missing ({FtexsFileCount} side files)" );

			var faces = new List<List<byte[]>>( FaceCount );
			for ( int face = 0; face < FaceCount; face++ )
			{
				var levels = new List<byte[]>( MipCount - skippedLevels );
				for ( int level = skippedLevels; level < MipCount; level++ )
				{
					var mip = MipOf( face, level );
					var file = FileOf( mip.FileNumber );
					if ( file == null )
						throw new InvalidDataException( $"Level {level} is in a missing .{mip.FileNumber}.ftexs but a larger level is present" );

					var data = ReadMip( mip, file );
					int expected = ExpectedLevelSize( level );
					if ( data.Length != expected )
						throw new InvalidDataException( $"Level {level} unpacks to {data.Length} bytes, expected {expected} for {PixelFormat} {LevelWidth( level )}x{LevelHeight( level )}x{LevelDepth( level )}" );
					levels.Add( data );
				}
				faces.Add( levels );
			}
			return faces;
		}

		// zlib = 2-byte header + raw deflate + 4-byte Adler-32; DeflateStream wants the raw part.
		static void Inflate( byte[] source, int start, int length, byte[] target, int targetOffset, int size, int level, int chunk )
		{
			if ( length < 6 || (source[start] & 0x0F) != 8 )
				throw new InvalidDataException( $"Level {level} chunk {chunk} is not zlib data" );

			using ( var input = new MemoryStream( source, start + 2, length - 2, false ) )
			using ( var inflater = new DeflateStream( input, CompressionMode.Decompress ) )
			{
				int total = 0;
				while ( total < size )
				{
					int n = inflater.Read( target, targetOffset + total, size - total );
					if ( n <= 0 ) break;
					total += n;
				}
				if ( total != size )
					throw new InvalidDataException( $"Level {level} chunk {chunk} unpacked to {total} bytes, expected {size}" );
			}
		}
	}
}
