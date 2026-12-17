// Ported from Atvaark/GzsTool (MIT), read side only, as of commit 2e3c4c10 (the parent of "Removed the g0s
// unpacking/repacking feature"): GzsTool/Gzs/GzsFile.cs, GzsArchiveFooter.cs, GzsEntry.cs, Utility/Encryption.cs,
// and the type table and legacy name hash from GzsTool/Utility/Hashing.cs (commit c889fa8f).
using System;
using System.IO;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A Ground Zeroes .g0s archive (data_01.g0s, data_02.g0s). Files are stored one after another, each starting on a
	/// 16-byte boundary and scrambled with a keystream that depends on its position in the archive. A table of
	/// 16-byte records (path hash, offset / 16, stored size) sits near the end, and a 20-byte footer closes the file.
	/// The archive carries no names, only hashes; <see cref="HashPath"/> and <see cref="ApplyNames"/> name entries
	/// from a list of candidate paths. Reads are serialized on the shared stream, so several threads may read at once.
	/// </summary>
	/// <remarks>
	/// GZ's data_00.g0s is not an archive at all but an ASF (WMV) video; <see cref="IsG0s"/> tells them apart.
	/// </remarks>
	public sealed class G0sArchive : IStreamArchive
	{
		/// <summary>Second footer word of every g0s archive.</summary>
		const uint FooterMagic = 0x71610000;
		const int FooterSize = 20;
		const int RecordSize = 16;

		/// <summary>An entry whose unscrambled data starts with this word carries a second, keyed layer.</summary>
		const uint KeyedMagic = 0xA0F8EFE6;

		/// <summary>The low 48 bits of a hash are the path hash; bits 52 and up index <see cref="TypeExtensions"/>.</summary>
		const ulong PathHashMask = 0xFFFFFFFFFFFF;

		/// <summary>
		/// Ground Zeroes' file types, indexed by the type id kept in the top 12 bits of every hash. This is the engine's
		/// own ordering; Phantom Pain replaced it with hashed extensions.
		/// </summary>
		static readonly string[] TypeExtensions =
		{
			null, "xml", "json", "ese", "fxp", "fpk", "fpkd", "fpkl", "aib", "frig", "mtar", "gani", "evb", "evf",
			"ag.evf", "cc.evf", "fx.evf", "sd.evf", "vo.evf", "fsd", "fage", "fago", "fag", "fagx", "fagp", "frdv",
			"fdmg", "des", "fdes", "aibc", "mtl", "fsml", "fox", "fox2", "las", "fstb", "lua", "fcnp", "fcnpx", "sub",
			"fova", "lad", "lani", "vfx", "vfxbin", "frt", "gpfp", "gskl", "geom", "tgt", "path", "fmdl", "ftex", "htre",
			"tre2", "grxla", "grxoc", "mog", "pftxs", "nav2", "bnd", "parts", "phsd", "ph", "veh", "sdf", "sad", "sim",
			"fclo", "clo", "lng", "uig", "uil", "uif", "uia", "fnt", "utxl", "uigb", "vfxdb", "rbs", "aia", "aim", "aip",
			"aigc", "aig", "ait", "fsm", "obr", "obrb", "lpsh", "sani", "rdb", "phep", "simep", "atsh", "txt", "1.ftexs",
			"2.ftexs", "3.ftexs", "4.ftexs", "5.ftexs", "sbp", "mas", "rdf", "wem", "lba", "uilb",
		};

		readonly Stream stream;
		readonly object gate = new object();
		readonly List<ArchiveEntry> entries;
		readonly uint[] blockOffsets; // offset of each entry's data in 16-byte blocks, as stored
		readonly uint[] storedSizes;

		/// <inheritdoc/>
		public string Name { get; }

		/// <inheritdoc/>
		public IReadOnlyList<ArchiveEntry> Entries => entries;

		/// <inheritdoc/>
		public long Length { get; }

		/// <summary>
		/// MD5 of the 20-byte footer plus the whole entry table as stored. The table holds every file's hash, offset and
		/// size, which is everything this reader keeps, so reopening an archive whose fingerprint matches gives the same
		/// entries.
		/// </summary>
		public byte[] Fingerprint { get; }

		/// <summary>
		/// Reads the footer and the entry table. Nothing else is read until <see cref="Read"/> is called.
		/// <see cref="ArchiveEntry.Size"/> is the size the table records, which is the stored size: keyed entries (in
		/// Ground Zeroes every fpk, fpkd, lua and json) unpack to 8 bytes less, and only reading them tells.
		/// <see cref="ArchiveEntry.Name"/> stays null until <see cref="ApplyNames"/> fills it.
		/// </summary>
		public G0sArchive( Stream stream, string name )
		{
			this.stream = stream;
			Name = name;

			uint count, tableBlock;
			if ( !TryReadFooter( stream, out count, out tableBlock ) )
				throw new InvalidDataException( name + " is not a g0s archive" );

			Length = stream.Length;
			var raw = new byte[count * RecordSize + FooterSize];
			stream.Position = (long)tableBlock * 16;
			stream.ReadExactly( raw.AsSpan( 0, (int)count * RecordSize ) );
			stream.Position = stream.Length - FooterSize;
			stream.ReadExactly( raw.AsSpan( (int)count * RecordSize ) );
			Fingerprint = Hashing.Md5( raw );
			var table = raw;

			entries = new List<ArchiveEntry>( (int)count );
			blockOffsets = new uint[count];
			storedSizes = new uint[count];
			for ( int i = 0; i < count; i++ )
			{
				var record = table.AsSpan( i * RecordSize, RecordSize );
				ulong hash = BinaryPrimitives.ReadUInt64LittleEndian( record );
				blockOffsets[i] = BinaryPrimitives.ReadUInt32LittleEndian( record.Slice( 8 ) );
				storedSizes[i] = BinaryPrimitives.ReadUInt32LittleEndian( record.Slice( 12 ) );

				entries.Add( new ArchiveEntry
				{
					Hash = hash,
					Extension = ExtensionOf( hash ),
					Size = storedSizes[i],
					Index = i,
				} );
			}
		}

		/// <summary>True when the stream ends in a g0s footer. Leaves the stream position where it was.</summary>
		public static bool IsG0s( Stream stream )
		{
			long position = stream.Position;
			try
			{
				uint count, tableBlock;
				return TryReadFooter( stream, out count, out tableBlock );
			}
			finally
			{
				stream.Position = position;
			}
		}

		/// <summary>
		/// The footer: entry count, magic 0x71610000, table offset / 16, zero, and its own size (20). Also checks that
		/// the table fits inside the file.
		/// </summary>
		static bool TryReadFooter( Stream stream, out uint count, out uint tableBlock )
		{
			count = 0;
			tableBlock = 0;
			if ( stream.Length < FooterSize ) return false;

			Span<byte> footer = stackalloc byte[FooterSize];
			stream.Position = stream.Length - FooterSize;
			stream.ReadExactly( footer );
			if ( BinaryPrimitives.ReadUInt32LittleEndian( footer.Slice( 16 ) ) != FooterSize ) return false;
			if ( BinaryPrimitives.ReadUInt32LittleEndian( footer.Slice( 4 ) ) != FooterMagic ) return false;

			count = BinaryPrimitives.ReadUInt32LittleEndian( footer );
			tableBlock = BinaryPrimitives.ReadUInt32LittleEndian( footer.Slice( 8 ) );
			return (long)tableBlock * 16 + (long)count * RecordSize <= stream.Length;
		}

		/// <summary>The file type ("fpk", "ftex", "1.ftexs", ...) from a hash's type id, or null when unknown.</summary>
		public static string ExtensionOf( ulong hash )
		{
			ulong type = hash >> 52;
			return type < (ulong)TypeExtensions.Length ? TypeExtensions[type] : null;
		}

		/// <summary>
		/// The g0s hash of a path, e.g. "/Assets/gz/..../foo.fpk": the legacy (Ground Zeroes) name hash of the path up
		/// to its extension in the low 48 bits, and the extension's type id from bit 52 up. Without a known extension
		/// the type id is 0, so only the low 48 bits (<see cref="PathHashOf"/>) can be compared.
		/// </summary>
		public static ulong HashPath( string path )
		{
			int dot = ExtensionDot( path );
			int type = dot < 0 ? 0 : Math.Max( 0, Array.IndexOf( TypeExtensions, path.Substring( dot + 1 ) ) );
			ulong pathHash = Hashing.HashFileNameLegacy( dot < 0 ? path : path.Substring( 0, dot ), false ) & PathHashMask;
			return pathHash | ( (ulong)type << 52 );
		}

		/// <summary>The part of a g0s hash that comes from the path alone (the low 48 bits).</summary>
		public static ulong PathHashOf( ulong hash )
		{
			return hash & PathHashMask;
		}

		/// <summary>Index of the dot that starts the extension (the first dot of the last path segment), or -1.</summary>
		static int ExtensionDot( string path )
		{
			return path.IndexOf( '.', path.LastIndexOf( '/' ) + 1 );
		}

		/// <summary>
		/// Names entries from candidate paths, such as the lines of a QAR dictionary. A path without an extension
		/// (the dictionaries list them that way) names every entry with its path hash, adding the entry's own extension;
		/// a path with an extension names only the entry of that type. Returns how many entries were newly named.
		/// </summary>
		public int ApplyNames( IEnumerable<string> paths )
		{
			var byPath = new Dictionary<ulong, List<ArchiveEntry>>( entries.Count );
			foreach ( var entry in entries )
			{
				List<ArchiveEntry> list;
				ulong key = entry.Hash & PathHashMask;
				if ( !byPath.TryGetValue( key, out list ) ) byPath[key] = list = new List<ArchiveEntry>( 1 );
				list.Add( entry );
			}

			int named = 0;
			foreach ( string path in paths )
			{
				if ( string.IsNullOrEmpty( path ) ) continue;
				int dot = ExtensionDot( path );
				string stem = dot < 0 ? path : path.Substring( 0, dot );
				string extension = dot < 0 ? null : path.Substring( dot + 1 );

				List<ArchiveEntry> matches;
				if ( !byPath.TryGetValue( Hashing.HashFileNameLegacy( stem, false ) & PathHashMask, out matches ) ) continue;
				foreach ( var entry in matches )
				{
					if ( entry.Name != null ) continue;
					if ( extension != null && extension != entry.Extension ) continue;
					entry.Name = entry.Extension == null ? stem : stem + "." + entry.Extension;
					named++;
				}
			}
			return named;
		}

		/// <inheritdoc/>
		public byte[] Read( ArchiveEntry entry )
		{
			int index = entry.Index;
			uint block = blockOffsets[index];
			var data = new byte[storedSizes[index]];
			lock ( gate )
			{
				stream.Position = (long)block * 16;
				stream.ReadExactly( data );
			}

			Unscramble( data, block * 16u );
			if ( data.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian( data ) == KeyedMagic )
			{
				uint key = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( 4 ) );
				var inner = data.AsSpan( 8 ).ToArray();
				DecryptKeyed( inner, key );
				return inner;
			}
			return data;
		}

		/// <inheritdoc/>
		/// <remarks>Reads the archive 16 KB at a time and unscrambles as it goes, so only what the caller reads is read.</remarks>
		public Stream OpenRead( ArchiveEntry entry )
		{
			return new EntryStream( this, blockOffsets[entry.Index] * 16L, storedSizes[entry.Index] );
		}

		/// <summary>
		/// One entry's data, unscrambled piece by piece. A keyed entry's 8-byte header (magic, key) is consumed up front and
		/// the keyed layer's running value is carried across pieces, which start a multiple of 4 bytes into the data.
		/// </summary>
		sealed class EntryStream : Stream
		{
			const int PieceSize = 16384;

			readonly G0sArchive archive;
			readonly long position;
			readonly long size;
			readonly byte[] piece = new byte[PieceSize];
			long next;
			int pieceOffset, pieceLength;

			bool keyed;
			long keyedEnd;
			uint step, value;

			public EntryStream( G0sArchive archive, long position, long size )
			{
				this.archive = archive;
				this.position = position;
				this.size = size;
				if ( size < 8 )
					return;

				var head = new byte[8];
				archive.ReadUnscrambled( position, head, 8 );
				if ( BinaryPrimitives.ReadUInt32LittleEndian( head ) != KeyedMagic )
					return;

				uint key = BinaryPrimitives.ReadUInt32LittleEndian( head.AsSpan( 4 ) );
				keyed = true;
				next = 8;
				keyedEnd = 8 + (size - 8) / 4 * 4;
				step = 69069 * key;
				value = key | ( ( key ^ 0xFFFFCDEC ) << 16 );
			}

			public override bool CanRead => true;
			public override bool CanSeek => false;
			public override bool CanWrite => false;
			public override long Length => keyed ? size - 8 : size;

			public override long Position
			{
				get => next - (keyed ? 8 : 0) - (pieceLength - pieceOffset);
				set => throw new NotSupportedException();
			}

			public override int Read( byte[] buffer, int offset, int count )
			{
				if ( pieceOffset == pieceLength )
				{
					int n = (int)Math.Min( PieceSize, size - next );
					if ( n <= 0 )
						return 0;
					archive.ReadUnscrambled( position + next, piece, n );
					for ( int i = 0; keyed && i + 4 <= n && next + i + 4 <= keyedEnd; i += 4 )
					{
						var word = piece.AsSpan( i, 4 );
						BinaryPrimitives.WriteUInt32LittleEndian( word, BinaryPrimitives.ReadUInt32LittleEndian( word ) ^ value );
						value = 3 * ( step + 23023 * value );
					}
					next += n;
					pieceOffset = 0;
					pieceLength = n;
				}

				int copy = Math.Min( count, pieceLength - pieceOffset );
				Buffer.BlockCopy( piece, pieceOffset, buffer, offset, copy );
				pieceOffset += copy;
				return copy;
			}

			public override void Flush()
			{
			}

			public override long Seek( long offset, SeekOrigin origin ) => throw new NotSupportedException();
			public override void SetLength( long value ) => throw new NotSupportedException();
			public override void Write( byte[] buffer, int offset, int count ) => throw new NotSupportedException();
		}

		/// <summary>Reads <paramref name="count"/> bytes at an absolute position and removes the outer layer.</summary>
		void ReadUnscrambled( long position, byte[] buffer, int count )
		{
			lock ( gate )
			{
				stream.Position = position;
				stream.ReadExactly( buffer.AsSpan( 0, count ) );
			}
			Unscramble( buffer, count, (uint)position );
		}

		/// <summary>
		/// The outer layer every entry has. Each byte is XORed with bits 16-23 of (its position in the archive ×
		/// 6339797), worked in 32 bits. GzsTool's DeEncryptQar spells this out per 8-byte block plus a tail; it
		/// reduces to this one formula because its constants are all multiples of 6339797.
		/// </summary>
		static void Unscramble( byte[] data, uint position )
		{
			Unscramble( data, data.Length, position );
		}

		static void Unscramble( byte[] data, int count, uint position )
		{
			const uint Step = 6339797;
			uint state = position * Step;
			for ( int i = 0; i < count; i++ )
			{
				data[i] ^= (byte)( state >> 16 );
				state += Step;
			}
		}

		/// <summary>
		/// The optional inner layer: whole 32-bit words are XORed with a linear congruential sequence seeded from the
		/// entry's key. Up to three trailing bytes are left as they are.
		/// </summary>
		static void DecryptKeyed( byte[] data, uint key )
		{
			uint step = 69069 * key;
			uint value = key | ( ( key ^ 0xFFFFCDEC ) << 16 );
			int words = data.Length / 4;
			for ( int i = 0; i < words; i++ )
			{
				var span = data.AsSpan( i * 4, 4 );
				BinaryPrimitives.WriteUInt32LittleEndian( span, BinaryPrimitives.ReadUInt32LittleEndian( span ) ^ value );
				value = 3 * ( step + 23023 * value );
			}
		}

		/// <summary>Closes the underlying stream.</summary>
		public void Dispose()
		{
			stream.Dispose();
		}
	}
}
