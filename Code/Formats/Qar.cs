// Ported from Atvaark/GzsTool (MIT): GzsTool.Core/Qar/QarFile.cs, GzsTool.Core/Qar/QarEntry.cs and
// GzsTool.Core/Utility/Compression.cs (read side only).

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace FoxEngine.Formats
{
	/// <summary>
	/// What a QAR archive records about one file, beyond the shared <see cref="ArchiveEntry"/>.
	/// </summary>
	public sealed class QarEntry
	{
		/// <summary>Full 64-bit hash from the entry's own header (extension id, meta flag, path hash).</summary>
		public ulong Hash;

		/// <summary>Set when the hash carries <see cref="Hashing.MetaFlag"/>.</summary>
		public bool MetaFlag;

		/// <summary>Where the file's data starts in the archive (just after its 32-byte entry header).</summary>
		public long DataOffset;

		/// <summary>Bytes stored in the archive (packed size), including any layer 2 header.</summary>
		public uint StoredSize;

		/// <summary>Size recorded as unpacked. Equals <see cref="StoredSize"/> when the file isn't compressed.</summary>
		public uint UncompressedSize;

		/// <summary>True when the data is zlib-compressed (the two recorded sizes differ).</summary>
		public bool Compressed;

		/// <summary>
		/// Recorded MD5. Checked on every Phantom Pain archive: for a compressed file it is the MD5 of the unpacked file;
		/// otherwise of the stored bytes after layer 1 (any layer 2 header and scrambling still on). Version 2 also keys
		/// layer 1 with it.
		/// </summary>
		public byte[] DataHash;

		/// <summary>Layer 2 magic (0xA0F8EFE6 or 0xE3F8EFE6), or 0 when the file has no second encryption layer.</summary>
		public uint Encryption;

		/// <summary>Layer 2 key, or 0.</summary>
		public uint Key;
	}

	/// <summary>
	/// Reads a Phantom Pain "SQAR" archive (master/*.dat, mgo/*.dat).
	/// <para>
	/// Layout: a 32-byte header (magic "SQAR", then words XORed with fixed masks: flags, file count, an unused second
	/// count, end block, first file offset, version), then one scrambled 64-bit word per file. Each word holds 40 bits of
	/// the file's hash and, in its top 24 bits, the block where the file starts; a block is 1 KB, or 4 KB when flag 0x800
	/// is set. At that position sits a 32-byte entry header (full hash, the two sizes, an MD5) followed by the data.
	/// </para>
	/// <para>
	/// The data is XOR-scrambled (see <see cref="QarCrypto"/>), may carry a second key-based layer, and is zlib-compressed
	/// when the two recorded sizes differ. Only the table is read up front; files are read on demand, from any thread.
	/// </para>
	/// </summary>
	public sealed class QarArchive : IFoxArchive
	{
		const uint Magic = 0x52415153; // "SQAR"
		const int EntryHeaderSize = 32;

		readonly Stream stream;
		readonly bool leaveOpen;
		readonly List<ArchiveEntry> entries = new List<ArchiveEntry>();
		readonly List<QarEntry> qarEntries = new List<QarEntry>();
		readonly Dictionary<ulong, ArchiveEntry> byHash = new Dictionary<ulong, ArchiveEntry>();

		/// <inheritdoc/>
		public string Name { get; }

		/// <inheritdoc/>
		public IReadOnlyList<ArchiveEntry> Entries => entries;

		/// <summary>QAR details of every entry, in the same order as <see cref="Entries"/> (match by <see cref="ArchiveEntry.Index"/>).</summary>
		public IReadOnlyList<QarEntry> QarEntries => qarEntries;

		/// <summary>Archive flags from the header (0x800 selects 4 KB blocks).</summary>
		public uint Flags { get; }

		/// <summary>Format version: 1 for The Phantom Pain and MGO3.</summary>
		public uint Version { get; }

		/// <summary>Reads the header and entry table. The archive keeps the stream and disposes it unless <paramref name="leaveOpen"/>.</summary>
		public QarArchive( Stream stream, string name, bool leaveOpen = false )
		{
			this.stream = stream;
			this.leaveOpen = leaveOpen;
			Name = name;

			var header = new byte[32];
			ReadAt( 0, header, 0, header.Length );
			if ( ReadUInt32( header, 0 ) != Magic )
				throw new InvalidDataException( $"{name}: not an SQAR archive" );

			Flags = ReadUInt32( header, 4 ) ^ QarCrypto.Mask1;
			uint fileCount = ReadUInt32( header, 8 ) ^ QarCrypto.Mask2;
			Version = ReadUInt32( header, 24 ) ^ QarCrypto.Mask1;
			int blockShift = (Flags & 0x800) != 0 ? 12 : 10;

			if ( fileCount > 1000000 )
				throw new InvalidDataException( $"{name}: implausible file count {fileCount}" );

			var tableData = new byte[fileCount * 8];
			ReadAt( header.Length, tableData, 0, tableData.Length );
			ulong[] table = QarCrypto.DecryptTable( tableData, (int)fileCount, Version );

			// Visit the entry headers in file order so the reads go forwards through the archive.
			var offsets = new long[fileCount];
			for ( int i = 0; i < fileCount; i++ )
				offsets[i] = (long)(table[i] >> 40) << blockShift;
			Array.Sort( offsets );

			// Each entry header plus the first 8 data bytes (which hold a layer 2 header, if any).
			var buffer = new byte[EntryHeaderSize + 8];
			foreach ( long offset in offsets )
			{
				int read = ReadAt( offset, buffer, 0, buffer.Length );
				if ( read < EntryHeaderSize )
					throw new InvalidDataException( $"{name}: entry header at {offset} runs past the end" );
				AddEntry( ParseEntry( buffer, read, offset ) );
			}
		}

		/// <summary>True when the stream starts with "SQAR". The stream's position is left unchanged.</summary>
		public static bool IsQar( Stream stream )
		{
			long start = stream.Position;
			var magic = new byte[4];
			int read = 0;
			while ( read < 4 )
			{
				int n = stream.Read( magic, read, 4 - read );
				if ( n <= 0 )
					break;
				read += n;
			}
			stream.Position = start;
			return read == 4 && ReadUInt32( magic, 0 ) == Magic;
		}

		/// <summary>Finds an entry by its full 64-bit hash.</summary>
		public bool TryGetEntry( ulong hash, out ArchiveEntry entry ) => byHash.TryGetValue( hash, out entry );

		/// <summary>The QAR details of an entry from this archive.</summary>
		public QarEntry GetQarEntry( ArchiveEntry entry ) => qarEntries[entry.Index];

		/// <inheritdoc/>
		public byte[] Read( ArchiveEntry entry )
		{
			QarEntry qar = qarEntries[entry.Index];
			byte[] data = ReadStored( qar );

			int start = 0;
			int length = data.Length;
			if ( qar.Encryption != 0 )
			{
				int headerSize = QarCrypto.Layer2HeaderSize( qar.Encryption );
				start = headerSize;
				length -= headerSize;
				QarCrypto.DecryptLayer2( data, start, length, qar.Key );
			}

			if ( qar.Compressed )
				return Inflate( data, start, length, (int)qar.UncompressedSize, entry );

			if ( start == 0 )
				return data;

			var result = new byte[length];
			Buffer.BlockCopy( data, start, result, 0, length );
			return result;
		}

		/// <summary>
		/// The entry's stored bytes with only layer 1 removed; layer 2 and compression are still on. For an uncompressed
		/// file this is what <see cref="QarEntry.DataHash"/> covers.
		/// </summary>
		public byte[] ReadStored( QarEntry qar )
		{
			var data = new byte[qar.StoredSize];
			int read = ReadAt( qar.DataOffset, data, 0, data.Length );
			if ( read != data.Length )
				throw new InvalidDataException( $"{Name}: file {qar.Hash:x16} runs past the end of the archive" );

			QarCrypto.DecryptLayer1( data, 0, data.Length, Version, (uint)qar.Hash, qar.DataHash );
			return data;
		}

		/// <inheritdoc/>
		public void Dispose()
		{
			if ( !leaveOpen )
				stream.Dispose();
		}

		QarEntry ParseEntry( byte[] buffer, int read, long headerOffset )
		{
			uint hashLow = ReadUInt32( buffer, 0 ) ^ QarCrypto.Mask1;
			uint hashHigh = ReadUInt32( buffer, 4 ) ^ QarCrypto.Mask1;
			uint size1 = ReadUInt32( buffer, 8 ) ^ QarCrypto.Mask2;
			uint size2 = ReadUInt32( buffer, 12 ) ^ QarCrypto.Mask3;

			// The MD5's four words use masks 4, 1, 1, 2.
			var md5 = new byte[16];
			BinaryPrimitives.WriteUInt32LittleEndian( md5.AsSpan( 0 ), ReadUInt32( buffer, 16 ) ^ QarCrypto.Mask4 );
			BinaryPrimitives.WriteUInt32LittleEndian( md5.AsSpan( 4 ), ReadUInt32( buffer, 20 ) ^ QarCrypto.Mask1 );
			BinaryPrimitives.WriteUInt32LittleEndian( md5.AsSpan( 8 ), ReadUInt32( buffer, 24 ) ^ QarCrypto.Mask1 );
			BinaryPrimitives.WriteUInt32LittleEndian( md5.AsSpan( 12 ), ReadUInt32( buffer, 28 ) ^ QarCrypto.Mask2 );

			var qar = new QarEntry
			{
				Hash = (ulong)hashHigh << 32 | hashLow,
				DataOffset = headerOffset + EntryHeaderSize,
				// Version 1 (all of The Phantom Pain) stores the packed size first, which the data proves: the zlib stream
				// ends, checksum included, exactly at size1 and unpacks to size2. GzsTool labels the two the other way
				// round and gets away with it because its zlib reader stops by itself. Version 2 (taken from GzsTool,
				// untested) swaps them.
				StoredSize = Version != 2 ? size1 : size2,
				UncompressedSize = Version != 2 ? size2 : size1,
				DataHash = md5,
			};
			qar.MetaFlag = (qar.Hash & Hashing.MetaFlag) != 0;
			qar.Compressed = qar.UncompressedSize != qar.StoredSize;

			// A second layer announces itself with a magic word in the first 8 (layer 1 decoded) bytes.
			int dataBytes = Math.Min( 8, Math.Min( read - EntryHeaderSize, (int)Math.Min( qar.StoredSize, 8u ) ) );
			if ( dataBytes == 8 )
			{
				QarCrypto.DecryptLayer1( buffer, EntryHeaderSize, 8, Version, hashLow, md5 );
				uint magic = ReadUInt32( buffer, EntryHeaderSize );
				if ( QarCrypto.Layer2HeaderSize( magic ) != 0 )
				{
					qar.Encryption = magic;
					qar.Key = ReadUInt32( buffer, EntryHeaderSize + 4 );
				}
			}
			return qar;
		}

		void AddEntry( QarEntry qar )
		{
			var entry = new ArchiveEntry
			{
				Hash = qar.Hash,
				Index = entries.Count,
			};

			if ( Hashing.TryGetExtension( qar.Hash, out string extension ) )
				entry.Extension = extension;

			if ( qar.Compressed )
				entry.Size = qar.UncompressedSize;
			else
				entry.Size = qar.StoredSize - QarCrypto.Layer2HeaderSize( qar.Encryption );

			entries.Add( entry );
			qarEntries.Add( qar );
			byHash[qar.Hash] = entry;
		}

		// zlib = 2-byte header + raw deflate + 4-byte checksum; DeflateStream wants the raw part.
		byte[] Inflate( byte[] data, int start, int length, int size, ArchiveEntry entry )
		{
			if ( length < 6 || (data[start] & 0x0F) != 8 || (data[start + 1] & 0x20) != 0 )
				throw new InvalidDataException( $"{Name}: file {entry.Hash:x16} is not zlib data" );

			var result = new byte[size];
			using ( var input = new MemoryStream( data, start + 2, length - 2, false ) )
			using ( var inflater = new DeflateStream( input, CompressionMode.Decompress ) )
			{
				int total = 0;
				while ( total < size )
				{
					int n = inflater.Read( result, total, size - total );
					if ( n <= 0 )
						break;
					total += n;
				}
				if ( total != size || inflater.Read( new byte[1], 0, 1 ) != 0 )
					throw new InvalidDataException( $"{Name}: file {entry.Hash:x16} did not unpack to the recorded {size} bytes" );
			}

			// The stream ends with a big-endian Adler-32 of the unpacked bytes; checking it catches any decode mistake.
			int end = start + length;
			uint expected = BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( end - 4, 4 ) );
			if ( Adler32( result ) != expected )
				throw new InvalidDataException( $"{Name}: file {entry.Hash:x16} failed its zlib checksum" );
			return result;
		}

		static uint Adler32( byte[] data )
		{
			// Sums mod 65521; 5552 bytes is the longest run that can't overflow 32 bits before reducing.
			uint a = 1, b = 0;
			int index = 0;
			while ( index < data.Length )
			{
				int run = Math.Min( 5552, data.Length - index );
				for ( int i = 0; i < run; i++ )
				{
					a += data[index + i];
					b += a;
				}
				a %= 65521;
				b %= 65521;
				index += run;
			}
			return b << 16 | a;
		}

		// One positioned read under the lock, so several threads can share the stream.
		int ReadAt( long offset, byte[] buffer, int index, int count )
		{
			lock ( stream )
			{
				stream.Position = offset;
				int total = 0;
				while ( total < count )
				{
					int n = stream.Read( buffer, index + total, count - total );
					if ( n <= 0 )
						break;
					total += n;
				}
				return total;
			}
		}

		static uint ReadUInt32( byte[] data, int offset ) => BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( offset, 4 ) );
	}
}
