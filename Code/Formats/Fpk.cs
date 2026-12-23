// Ported from Atvaark/GzsTool (MIT), read side only: GzsTool.Core/Fpk/FpkFile.cs, FpkEntry.cs, FpkString.cs,
// FpkReference.cs and FpkType.cs.
using System;
using System.IO;
using System.Text;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>Whether a package is an .fpk (models, textures, animation) or an .fpkd (data: scripts, parts, sounds).</summary>
	public enum FpkType
	{
		/// <summary>An .fpk package (type byte 0x00 in Ground Zeroes, a space in later games).</summary>
		Fpk,

		/// <summary>An .fpkd package (type byte 'd').</summary>
		Fpkd,
	}

	/// <summary>One file inside an <see cref="FpkFile"/>.</summary>
	public sealed class FpkEntry
	{
		/// <summary>Position in the package's entry table.</summary>
		public int Index { get; internal set; }

		/// <summary>
		/// The file's path, e.g. "/Assets/tpp/chara/sna/Scenes/sna0_main0_def.fmdl". Null when the package only keeps the
		/// path's MD5 and no dictionary has named it yet (see <see cref="FpkFile.ResolveNames"/>).
		/// </summary>
		public string Name { get; internal set; }

		/// <summary>
		/// The string the table holds: the real path, or for hashed entries a scrambled stand-in that still ends in the
		/// real extension.
		/// </summary>
		public string StoredName { get; internal set; }

		/// <summary>MD5 of the real path, as stored.</summary>
		public byte[] Md5 { get; internal set; }

		/// <summary>True when the stored string is not the path (its MD5 doesn't match), so the path must come from a dictionary.</summary>
		public bool NameHashed { get; internal set; }

		/// <summary>
		/// The file type: what follows the last dot of the file name, minus any "#language" suffix, e.g. "fmdl" for
		/// "x.fmdl", "geom" for "x.fox2.geoprim_0_11_steam.geom", "lng" for "x.lng#eng". Taken from the path, or from the
		/// stored stand-in for hashed entries (it keeps the real extension). Null when there is none.
		/// </summary>
		public string Extension { get; internal set; }

		/// <summary>Offset of the file's data from the start of the package.</summary>
		public int Offset { get; internal set; }

		/// <summary>Size of the file's data in bytes.</summary>
		public int Size { get; internal set; }

		/// <inheritdoc/>
		public override string ToString()
		{
			return Name ?? StoredName;
		}
	}

	/// <summary>
	/// A Fox Engine package (.fpk / .fpkd, magic "foxfpk"): a 48-byte header, a table of 48-byte entries (data offset,
	/// size, path string, MD5 of the path), a table of 16-byte references to other packages, the strings, then every
	/// file's data. Packages are small, so the whole file is held in memory and entries are slices of it.
	/// </summary>
	public sealed class FpkFile
	{
		const int HeaderSize = 48;
		const int EntrySize = 48;
		const int ReferenceSize = 16;

		readonly ReadOnlyMemory<byte> data;
		readonly List<FpkEntry> entries;
		readonly List<string> references;

		/// <summary>Package kind, from the header.</summary>
		public FpkType Type { get; }

		/// <summary>The files in the package, in table order.</summary>
		public IReadOnlyList<FpkEntry> Entries => entries;

		/// <summary>Paths of other packages this one depends on, e.g. "/Assets/tpp/pack/.../common.fpk".</summary>
		public IReadOnlyList<string> References => references;

		FpkFile( ReadOnlyMemory<byte> data, FpkType type, int entryCount, int referenceCount )
		{
			this.data = data;
			Type = type;
			entries = new List<FpkEntry>( entryCount );
			references = new List<string>( referenceCount );
		}

		/// <summary>True when the data starts with "foxfpk".</summary>
		public static bool IsFpk( ReadOnlySpan<byte> data )
		{
			return data.Length >= 6 && data[0] == 'f' && data[1] == 'o' && data[2] == 'x' && data[3] == 'f'
				&& data[4] == 'p' && data[5] == 'k';
		}

		/// <summary>
		/// Parses a package. The data is kept, not copied, and must not change while the package is in use.
		/// A byte[] converts to the parameter implicitly.
		/// </summary>
		public static FpkFile Read( ReadOnlyMemory<byte> data )
		{
			var span = data.Span;
			if ( span.Length < HeaderSize || !IsFpk( span ) )
				throw new InvalidDataException( "Not an fpk package" );

			// Header: "foxfpk", type byte ('d' for fpkd), a platform tag ("win" in TPP, "ste" in GZ), file size,
			// 18 zero bytes, 2, entry count, reference count, 4 zero bytes.
			var type = span[6] == 'd' ? FpkType.Fpkd : FpkType.Fpk;
			int entryCount = BinaryPrimitives.ReadInt32LittleEndian( span.Slice( 36 ) );
			int referenceCount = BinaryPrimitives.ReadInt32LittleEndian( span.Slice( 40 ) );
			if ( entryCount < 0 || referenceCount < 0
				|| HeaderSize + (long)entryCount * EntrySize + (long)referenceCount * ReferenceSize > span.Length )
				throw new InvalidDataException( "Fpk tables run past the end of the package" );

			var fpk = new FpkFile( data, type, entryCount, referenceCount );
			for ( int i = 0; i < entryCount; i++ )
			{
				// Entry: data offset, 0, data size, 0, path string (16 bytes), MD5 of the path (16 bytes).
				var record = span.Slice( HeaderSize + i * EntrySize, EntrySize );
				int offset = BinaryPrimitives.ReadInt32LittleEndian( record );
				int size = BinaryPrimitives.ReadInt32LittleEndian( record.Slice( 8 ) );
				if ( offset < 0 || size < 0 || (long)offset + size > span.Length )
					throw new InvalidDataException( "Fpk entry " + i + " lies outside the package" );

				var stored = ReadStringBytes( span, record.Slice( 16 ) );
				var md5 = record.Slice( 32, 16 ).ToArray();
				bool hashed = !Hashing.Md5( stored.ToArray() ).AsSpan().SequenceEqual( md5 );
				string storedName = Encoding.Latin1.GetString( stored );

				fpk.entries.Add( new FpkEntry
				{
					Index = i,
					Name = hashed ? null : StripDrive( storedName ),
					StoredName = storedName,
					Md5 = md5,
					NameHashed = hashed,
					Extension = ExtensionOf( storedName ),
					Offset = offset,
					Size = size,
				} );
			}

			int referencesStart = HeaderSize + entryCount * EntrySize;
			for ( int i = 0; i < referenceCount; i++ )
			{
				var stored = ReadStringBytes( span, span.Slice( referencesStart + i * ReferenceSize, ReferenceSize ) );
				fpk.references.Add( Encoding.Latin1.GetString( stored ) );
			}
			return fpk;
		}

		/// <summary>A string record: offset from the package start, 0, length in bytes (no terminator), 0.</summary>
		static ReadOnlySpan<byte> ReadStringBytes( ReadOnlySpan<byte> package, ReadOnlySpan<byte> record )
		{
			int offset = BinaryPrimitives.ReadInt32LittleEndian( record );
			int length = BinaryPrimitives.ReadInt32LittleEndian( record.Slice( 8 ) );
			if ( offset < 0 || length < 0 || (long)offset + length > package.Length )
				throw new InvalidDataException( "Fpk string lies outside the package" );
			return package.Slice( offset, length );
		}

		/// <summary>Some paths carry a drive letter, e.g. "Z:/Assets/...". The game ignores it, and so do we.</summary>
		static string StripDrive( string path )
		{
			int colon = path.IndexOf( ':' );
			return colon < 0 ? path : path.Substring( colon + 1 );
		}

		/// <summary>See <see cref="FpkEntry.Extension"/>.</summary>
		static string ExtensionOf( string path )
		{
			int dot = path.LastIndexOf( '.' );
			if ( dot < 0 || dot < path.LastIndexOf( '/' ) || dot < path.LastIndexOf( '\\' ) ) return null;
			int end = path.IndexOf( '#', dot );
			if ( end < 0 ) end = path.Length;
			return end == dot + 1 ? null : path.Substring( dot + 1, end - dot - 1 );
		}

		/// <summary>
		/// Fills <see cref="FpkEntry.Name"/> of hashed entries from a dictionary. Returns how many entries are still
		/// unnamed afterwards.
		/// </summary>
		public int ResolveNames( NameDictionary names )
		{
			int unnamed = 0;
			foreach ( var entry in entries )
			{
				string path;
				if ( entry.Name == null && names.TryGetFpkName( entry.Md5, entry.StoredName, out path ) )
				{
					entry.Name = StripDrive( path );
					entry.Extension = ExtensionOf( entry.Name ) ?? entry.Extension;
				}
				if ( entry.Name == null ) unnamed++;
			}
			return unnamed;
		}

		/// <summary>The entry's bytes exactly as stored: a slice of the package, nothing copied.</summary>
		public ReadOnlyMemory<byte> GetData( FpkEntry entry )
		{
			return data.Slice( entry.Offset, entry.Size );
		}

		/// <summary>
		/// A copy of the entry's file, decrypted when it is an obfuscated script: a .lua entry whose first byte is 0x1B or
		/// 0x1C. Decryption needs the entry's name; without it, or if the check fails, the stored bytes are returned.
		/// GzsTool tries every entry starting with those bytes; here only .lua entries are tried, because binary files
		/// (subp, lba) also start with 0x1B and a 1-in-256 false pass of the check would corrupt them.
		/// </summary>
		public byte[] ReadData( FpkEntry entry )
		{
			var stored = GetData( entry ).Span;
			byte[] decrypted;
			if ( stored.Length > 1 && ( stored[0] == 0x1B || stored[0] == 0x1C ) && entry.Name != null
				&& entry.Extension == "lua" && TryDecrypt( stored, entry.Name, out decrypted ) )
				return decrypted;
			return stored.ToArray();
		}

		/// <summary>The text of a script read from a package, whether it was stored plain or not.</summary>
		public static byte[] ReadScript( ReadOnlySpan<byte> stored, string path ) =>
			stored.Length > 1 && (stored[0] == 0x1B || stored[0] == 0x1C) && TryDecrypt( stored, path, out var plain ) ? plain : stored.ToArray();

		/// <summary>
		/// Scripts may be stored as: one marker byte, then the text chained through an 8-byte key. The key starts as the
		/// complement of the legacy name hash of the lower-case file name; each byte XORs into the key slot it uses and
		/// the slot's new value is the output. A correct key leaves a zero as the last decoded byte, which is dropped.
		/// </summary>
		static bool TryDecrypt( ReadOnlySpan<byte> stored, string path, out byte[] result )
		{
			int slash = Math.Max( path.LastIndexOf( '/' ), path.LastIndexOf( '\\' ) );
			string fileName = path.Substring( slash + 1 ).ToLowerInvariant();
			Span<byte> key = stackalloc byte[8];
			BinaryPrimitives.WriteUInt64LittleEndian( key, ~Hashing.HashFileNameLegacy( fileName, false ) );

			result = new byte[stored.Length - 1];
			for ( int i = 0; i < result.Length; i++ )
			{
				key[i & 7] ^= stored[i + 1];
				result[i] = key[i & 7];
			}

			if ( result[result.Length - 1] != 0 )
			{
				result = null;
				return false;
			}
			Array.Resize( ref result, result.Length - 1 );
			return true;
		}
	}
}
