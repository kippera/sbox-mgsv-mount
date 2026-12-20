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
		/// Recorded MD5. Checked on every Phantom Pain archive (version 1): for a compressed file it is the MD5 of the
		/// unpacked file; otherwise of the stored bytes after layer 1 (any layer 2 header and scrambling still on). In
		/// version 2 (Metal Gear Survive) it is always the MD5 of the stored bytes after layer 1, compressed or not, and
		/// it also keys layer 1.
		/// </summary>
		public byte[] DataHash;

		/// <summary>Layer 2 magic (0xA0F8EFE6 or 0xE3F8EFE6), or 0 when the file has no second encryption layer.</summary>
		public uint Encryption;

		/// <summary>Layer 2 key, or 0.</summary>
		public uint Key;
	}

	/// <summary>
	/// Reads an "SQAR" archive: The Phantom Pain's master/*.dat and mgo/*.dat (version 1), Metal Gear Survive's master/*.dat
	/// (version 2).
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
	/// <para>
	/// Opening reads one 32-byte entry header per file, which is slow across a whole game (130,000 small reads spread over
	/// 23 GB). An archive can instead be reopened from entries saved earlier (see <see cref="IndexCache"/>): only the
	/// header and table are read, and they must hash to the saved <see cref="Fingerprint"/>. Every read also rechecks
	/// the entry header that sits just before the file's data, so a stale entry can never return the wrong bytes.
	/// </para>
	/// </summary>
	public sealed class QarArchive : IStreamArchive, IRangeArchive
	{
		const uint Magic = 0x52415153; // "SQAR"
		const int EntryHeaderSize = 32;
		const int HeaderSize = 32;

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

		/// <inheritdoc/>
		public long Length { get; }

		/// <summary>
		/// MD5 of the 32-byte archive header plus the whole entry table as stored. The table holds every file's hash and
		/// start block, so rewriting the archive (as SnakeBite or a game update does) changes it unless every file keeps
		/// both; the per-read header check covers that last case.
		/// </summary>
		public byte[] Fingerprint { get; }

		/// <summary>
		/// Set when a read found an entry header that no longer matches what was indexed: the file changed on disk since
		/// the entries were read or cached. Reads of such entries throw; the caller should drop its index cache.
		/// </summary>
		public bool ChangedOnDisk { get; private set; }

		// Start of each file's entry header, from the table (sorted).
		readonly long[] tableOffsets;

		/// <summary>Reads the header and entry table. The archive keeps the stream and disposes it unless <paramref name="leaveOpen"/>.</summary>
		public QarArchive( Stream stream, string name, bool leaveOpen = false )
			: this( stream, name, leaveOpen, out _ )
		{
			// Each entry header plus the first 8 data bytes (which hold a layer 2 header, if any). The offsets are
			// sorted, so the reads go forwards through the archive.
			var buffer = new byte[EntryHeaderSize + 8];
			foreach ( long offset in tableOffsets )
			{
				int read = ReadAt( offset, buffer, 0, buffer.Length );
				if ( read < EntryHeaderSize )
					throw new InvalidDataException( $"{name}: entry header at {offset} runs past the end" );
				AddEntry( ParseEntry( buffer, read, offset ) );
			}
		}

		/// <summary>
		/// Reopens an archive from entries saved earlier (<see cref="QarEntries"/> of an archive opened the slow way, in the
		/// same order). Reads only the header and table; throws <see cref="InvalidDataException"/> when they don't hash to
		/// <paramref name="fingerprint"/>, when the saved entries don't sit where the table puts them, or when a sample of
		/// entry headers differs from the saved values. <see cref="ArchiveEntry.Name"/> starts out null.
		/// </summary>
		public QarArchive( Stream stream, string name, IReadOnlyList<QarEntry> cachedEntries, byte[] fingerprint, bool leaveOpen = false )
			: this( stream, name, leaveOpen, out _ )
		{
			if ( fingerprint == null || !Fingerprint.AsSpan().SequenceEqual( fingerprint ) )
				throw new InvalidDataException( $"{name}: header or entry table changed since the entries were saved" );
			if ( cachedEntries.Count != tableOffsets.Length )
				throw new InvalidDataException( $"{name}: {cachedEntries.Count} saved entries for {tableOffsets.Length} in the table" );

			for ( int i = 0; i < cachedEntries.Count; i++ )
			{
				var qar = cachedEntries[i];
				qar.MetaFlag = (qar.Hash & Hashing.MetaFlag) != 0;
				qar.Compressed = qar.UncompressedSize != qar.StoredSize;
				if ( qar.DataOffset - EntryHeaderSize != tableOffsets[i] || qar.DataHash == null || qar.DataHash.Length != 16
					|| qar.DataOffset + qar.StoredSize > Length )
					throw new InvalidDataException( $"{name}: saved entry {i} doesn't match the table" );
				AddEntry( qar );
			}

			// A few real entry headers must still say what was saved.
			int samples = Math.Min( 8, qarEntries.Count );
			for ( int i = 0; i < samples; i++ )
			{
				int index = samples == 1 ? 0 : (int)((long)i * (qarEntries.Count - 1) / (samples - 1));
				if ( !HeaderMatches( qarEntries[index] ) )
					throw new InvalidDataException( $"{name}: entry header {index} changed since the entries were saved" );
			}
		}

		/// <summary>Reads and checks the archive header and entry table; fills everything but the entries.</summary>
		QarArchive( Stream stream, string name, bool leaveOpen, out bool unused )
		{
			unused = false;
			this.stream = stream;
			this.leaveOpen = leaveOpen;
			Name = name;
			Length = stream.Length;

			var header = new byte[HeaderSize];
			if ( ReadAt( 0, header, 0, header.Length ) != HeaderSize || ReadUInt32( header, 0 ) != Magic )
				throw new InvalidDataException( $"{name}: not an SQAR archive" );

			Flags = ReadUInt32( header, 4 ) ^ QarCrypto.Mask1;
			uint fileCount = ReadUInt32( header, 8 ) ^ QarCrypto.Mask2;
			Version = ReadUInt32( header, 24 ) ^ QarCrypto.Mask1;
			int blockShift = (Flags & 0x800) != 0 ? 12 : 10;

			if ( fileCount > 1000000 )
				throw new InvalidDataException( $"{name}: implausible file count {fileCount}" );

			var raw = new byte[HeaderSize + fileCount * 8];
			Buffer.BlockCopy( header, 0, raw, 0, HeaderSize );
			if ( ReadAt( HeaderSize, raw, HeaderSize, (int)fileCount * 8 ) != fileCount * 8 )
				throw new InvalidDataException( $"{name}: entry table runs past the end" );
			Fingerprint = Hashing.Md5( raw );

			var tableData = new byte[fileCount * 8];
			Buffer.BlockCopy( raw, HeaderSize, tableData, 0, tableData.Length );
			ulong[] table = QarCrypto.DecryptTable( tableData, (int)fileCount, Version );

			tableOffsets = new long[fileCount];
			for ( int i = 0; i < fileCount; i++ )
				tableOffsets[i] = (long)(table[i] >> 40) << blockShift;
			Array.Sort( tableOffsets );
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
		/// file this is what <see cref="QarEntry.DataHash"/> covers. The entry header in front of the data is read in the
		/// same go and must still match <paramref name="qar"/>.
		/// </summary>
		public byte[] ReadStored( QarEntry qar )
		{
			var buffer = new byte[EntryHeaderSize + qar.StoredSize];
			int read = ReadAt( qar.DataOffset - EntryHeaderSize, buffer, 0, buffer.Length );
			if ( read != buffer.Length )
				throw new InvalidDataException( $"{Name}: file {qar.Hash:x16} runs past the end of the archive" );
			CheckHeader( buffer, qar );

			var data = new byte[qar.StoredSize];
			Buffer.BlockCopy( buffer, EntryHeaderSize, data, 0, data.Length );
			QarCrypto.DecryptLayer1( data, 0, data.Length, Version, (uint)qar.Hash, qar.DataHash );
			return data;
		}

		/// <inheritdoc/>
		/// <remarks>
		/// The stream removes both scrambling layers and unpacks as it goes, reading the archive 16 KB at a time, so only
		/// as much is read as the caller asks for. It does not check the zlib checksum (use <see cref="Read"/> for that).
		/// </remarks>
		public Stream OpenRead( ArchiveEntry entry )
		{
			QarEntry qar = qarEntries[entry.Index];
			var header = new byte[EntryHeaderSize];
			if ( ReadAt( qar.DataOffset - EntryHeaderSize, header, 0, header.Length ) != header.Length )
				throw new InvalidDataException( $"{Name}: file {qar.Hash:x16} runs past the end of the archive" );
			CheckHeader( header, qar );

			var raw = new QarEntryStream( this, qar );
			if ( !qar.Compressed )
				return raw;

			// zlib = 2-byte header + raw deflate + 4-byte checksum; DeflateStream wants the raw part.
			int cmf = raw.ReadByte(), flags = raw.ReadByte();
			if ( cmf < 0 || flags < 0 || (cmf & 0x0F) != 8 || (flags & 0x20) != 0 )
				throw new InvalidDataException( $"{Name}: file {entry.Hash:x16} is not zlib data" );
			return new DeflateStream( raw, CompressionMode.Decompress );
		}

		/// <inheritdoc/>
		/// <remarks>
		/// An uncompressed entry is read in place: only the bytes asked for (rounded out to whole words) come off the disk,
		/// layer 1 is removed with its 88-byte keystream and layer 2's running key is jumped ahead to the first word (it
		/// steps k = a * k + c, so n steps are one affine map, composed by squaring). A compressed entry is unpacked whole
		/// and sliced. Asking past the end gives fewer bytes.
		/// </remarks>
		public byte[] ReadRange( ArchiveEntry entry, long offset, int count )
		{
			QarEntry qar = qarEntries[entry.Index];
			if ( offset < 0 || count < 0 ) throw new ArgumentOutOfRangeException( nameof( offset ) );
			if ( qar.Compressed )
			{
				var all = Read( entry );
				if ( offset >= all.Length ) return Array.Empty<byte>();
				var slice = new byte[(int)Math.Min( count, all.Length - offset )];
				Buffer.BlockCopy( all, (int)offset, slice, 0, slice.Length );
				return slice;
			}

			long start = QarCrypto.Layer2HeaderSize( qar.Encryption );
			long end = qar.StoredSize;
			long from = start + offset;
			if ( from >= end || count == 0 ) return Array.Empty<byte>();
			// The entry header in front of the data must still be this entry's (the archive unchanged on disk)
			var header = new byte[EntryHeaderSize];
			if ( ReadAt( qar.DataOffset - EntryHeaderSize, header, 0, header.Length ) != header.Length )
				throw new InvalidDataException( $"{Name}: file {qar.Hash:x16} runs past the end of the archive" );
			CheckHeader( header, qar );
			long to = Math.Min( end, from + count );
			// Whole words of layer 2, counted from its start
			long first = from - ( from - start ) % 4;
			var raw = new byte[(int)( to - first )];
			if ( ReadAt( qar.DataOffset + first, raw, 0, raw.Length ) != raw.Length )
				throw new InvalidDataException( $"{Name}: file {qar.Hash:x16} runs past the end of the archive" );

			var keystream = new byte[88];
			QarCrypto.DecryptLayer1( keystream, 0, keystream.Length, Version, (uint)qar.Hash, qar.DataHash );
			for ( int i = 0; i < raw.Length; i++ ) raw[i] ^= keystream[( first + i ) % 88];

			if ( start != 0 )
			{
				long layer2End = start + ( end - start ) / 4 * 4;
				uint step = 278 * qar.Key, key = qar.Key | ( ( qar.Key ^ 25974 ) << 16 );
				key = QarCrypto.JumpLayer2Key( key, step, ( first - start ) / 4 );
				for ( int i = 0; i + 4 <= raw.Length && first + i + 4 <= layer2End; i += 4 )
				{
					var word = raw.AsSpan( i, 4 );
					BinaryPrimitives.WriteUInt32LittleEndian( word, BinaryPrimitives.ReadUInt32LittleEndian( word ) ^ key );
					key = step + 48828125 * key;
				}
			}

			int skip = (int)( from - first );
			if ( skip == 0 ) return raw;
			var result = new byte[raw.Length - skip];
			Buffer.BlockCopy( raw, skip, result, 0, result.Length );
			return result;
		}

		/// <summary>Throws (and sets <see cref="ChangedOnDisk"/>) when the raw entry header at the start of <paramref name="buffer"/> isn't <paramref name="qar"/>'s.</summary>
		void CheckHeader( byte[] buffer, QarEntry qar )
		{
			var actual = ParseEntry( buffer, EntryHeaderSize, qar.DataOffset - EntryHeaderSize );
			if ( actual.Hash == qar.Hash && actual.StoredSize == qar.StoredSize && actual.UncompressedSize == qar.UncompressedSize
				&& actual.DataHash.AsSpan().SequenceEqual( qar.DataHash ) )
				return;

			ChangedOnDisk = true;
			throw new InvalidDataException( $"{Name}: file {qar.Hash:x16} changed on disk since the archive was indexed" );
		}

		/// <summary>True when the entry header on disk still matches <paramref name="qar"/>, including its layer 2 header.</summary>
		bool HeaderMatches( QarEntry qar )
		{
			var buffer = new byte[EntryHeaderSize + 8];
			int read = ReadAt( qar.DataOffset - EntryHeaderSize, buffer, 0, buffer.Length );
			if ( read < EntryHeaderSize )
				return false;
			var actual = ParseEntry( buffer, read, qar.DataOffset - EntryHeaderSize );
			return actual.Hash == qar.Hash && actual.StoredSize == qar.StoredSize && actual.UncompressedSize == qar.UncompressedSize
				&& actual.DataHash.AsSpan().SequenceEqual( qar.DataHash ) && actual.Encryption == qar.Encryption && actual.Key == qar.Key;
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
				// Both versions store the packed size first, which the data proves: the zlib stream ends, checksum
				// included, exactly at size1 and unpacks to size2. That holds for all of The Phantom Pain (version 1) and
				// all of Metal Gear Survive (version 2, 15,292 compressed packages). GzsTool labels the two the other way
				// round, and swaps them for version 2, and gets away with it because its zlib reader stops by itself.
				StoredSize = size1,
				UncompressedSize = size2,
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
		internal int ReadAt( long offset, byte[] buffer, int index, int count )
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
