// The fpk layout follows Atvaark/GzsTool (MIT): GzsTool.Core/Fpk/FpkFile.cs, FpkEntry.cs and FpkString.cs, as does
// Fpk.cs; this reads the same tables from the front of a package without holding the whole package.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Builds a <see cref="PackageIndex"/> by reading only the front of every package. An fpk starts with a 48-byte
	/// header, the entry table (48 bytes per file), the reference table (16 bytes per reference) and then the path
	/// strings; the files' data only comes after those. So each package is streamed (unscrambled and unpacked) just far
	/// enough to cover its strings, usually a few KB of a package that may be megabytes.
	/// </summary>
	public static class PackageScanner
	{
		const int HeaderSize = 48;
		const int EntrySize = 48;
		const int ReferenceSize = 16;
		const int FirstRead = 4096;

		/// <summary>
		/// Lists every visible .fpk/.fpkd of <paramref name="files"/>. <paramref name="names"/> (may be null) names files
		/// whose packages keep only the path's MD5 (Ground Zeroes). <paramref name="forEach"/>, when given, runs the body
		/// for indices 0..n-1 and may do so in parallel (the offline tool passes Parallel.For); the result is the same
		/// either way. Packages that fail to parse are left out and described in <paramref name="errors"/>.
		/// </summary>
		public static PackageIndex Build( FileIndex files, NameDictionary names, out List<string> errors, Action<int, Action<int>> forEach = null )
		{
			var locations = new List<FileLocation>();
			foreach ( var location in files.InPriorityOrder )
			{
				string extension = location.Entry.Extension;
				if ( extension == "fpk" || extension == "fpkd" ) locations.Add( location );
			}

			var results = new PackageInfo[locations.Count];
			var failures = new string[locations.Count];
			Action<int> body = i =>
			{
				try
				{
					results[i] = Scan( locations[i], names );
				}
				catch ( Exception e ) when ( e is InvalidDataException || e is IOException || e is ArgumentException )
				{
					failures[i] = $"{locations[i].Archive.Name}:{locations[i].Entry.Name ?? locations[i].Entry.Hash.ToString( "x16" )}: {e.Message}";
				}
			};

			if ( forEach != null ) forEach( locations.Count, body );
			else for ( int i = 0; i < locations.Count; i++ ) body( i );

			var index = new PackageIndex();
			errors = new List<string>();
			for ( int i = 0; i < results.Length; i++ )
			{
				if ( results[i] != null ) index.Add( results[i] );
				else errors.Add( failures[i] );
			}
			return index;
		}

		/// <summary>Reads one package's tables. The result is not yet in an index (its <see cref="PackageInfo.Id"/> is 0).</summary>
		public static PackageInfo Scan( FileLocation location, NameDictionary names )
		{
			Stream stream = location.Archive is IStreamArchive streaming
				? streaming.OpenRead( location.Entry )
				: new MemoryStream( location.Read(), false );

			using ( stream )
			{
				var front = new Front( stream );
				if ( !front.Ensure( HeaderSize ) || !FpkFile.IsFpk( front.Data ) )
					throw new InvalidDataException( "not an fpk package" );

				// Header: "foxfpk", type byte ('d' for fpkd), a platform tag, the package size, 18 zero bytes, 2, entry
				// count, reference count, 4 zero bytes.
				var type = front.Data[6] == 'd' ? FpkType.Fpkd : FpkType.Fpk;
				int size = ReadInt32( front.Data, 10 );
				int entryCount = ReadInt32( front.Data, 36 );
				int referenceCount = ReadInt32( front.Data, 40 );
				long tablesEnd = HeaderSize + (long)entryCount * EntrySize + (long)referenceCount * ReferenceSize;
				if ( entryCount < 0 || referenceCount < 0 || size < HeaderSize || tablesEnd > size )
					throw new InvalidDataException( "fpk header is implausible" );
				if ( location.Entry.Size >= 0 && size > location.Entry.Size )
					throw new InvalidDataException( $"fpk header says {size} bytes, the archive holds {location.Entry.Size}" );
				if ( !front.Ensure( (int)tablesEnd ) )
					throw new InvalidDataException( "fpk tables run past the end of the package" );

				// Find how far the strings reach, then make sure that much is read.
				long stringsEnd = tablesEnd;
				for ( int i = 0; i < entryCount + referenceCount; i++ )
				{
					int record = i < entryCount ? HeaderSize + i * EntrySize + 16 : HeaderSize + entryCount * EntrySize + (i - entryCount) * ReferenceSize;
					int offset = ReadInt32( front.Data, record );
					int length = ReadInt32( front.Data, record + 8 );
					if ( offset < 0 || length < 0 || (long)offset + length > size )
						throw new InvalidDataException( "fpk string lies outside the package" );
					stringsEnd = Math.Max( stringsEnd, (long)offset + length );
				}
				if ( !front.Ensure( (int)stringsEnd ) )
					throw new InvalidDataException( "fpk strings run past the end of the package" );

				var package = new PackageInfo { Location = location, Type = type, Size = size };
				var files = new PackagedFile[entryCount];
				for ( int i = 0; i < entryCount; i++ )
				{
					// Entry: data offset, 0, data size, 0, path string (16 bytes), MD5 of the path (16 bytes).
					int record = HeaderSize + i * EntrySize;
					int offset = ReadInt32( front.Data, record );
					int length = ReadInt32( front.Data, record + 8 );
					if ( offset < 0 || length < 0 || (long)offset + length > size )
						throw new InvalidDataException( "fpk entry " + i + " lies outside the package" );

					var md5 = new byte[16];
					Buffer.BlockCopy( front.Data, record + 32, md5, 0, 16 );
					files[i] = NameFile( StringAt( front.Data, record + 16 ), md5, names );
					files[i].Index = i;
					files[i].Offset = offset;
					files[i].Size = length;
				}

				var references = new string[referenceCount];
				for ( int i = 0; i < referenceCount; i++ )
				{
					var stored = StringAt( front.Data, HeaderSize + entryCount * EntrySize + i * ReferenceSize );
					references[i] = Encoding.Latin1.GetString( stored );
				}

				package.Files = files;
				package.References = references;
				return package;
			}
		}

		/// <summary>
		/// The path of one entry, by the same rules as <see cref="FpkFile.Read"/> and <see cref="FpkFile.ResolveNames"/>:
		/// the stored string when its MD5 matches, else the dictionary's path for the MD5, else the MD5 in hex plus the
		/// stored extension. Drive letters ("Z:/Assets/...") are dropped.
		/// </summary>
		static PackagedFile NameFile( byte[] stored, byte[] md5, NameDictionary names )
		{
			string storedName = Encoding.Latin1.GetString( stored );
			var file = new PackagedFile { Extension = ExtensionOf( storedName ) };

			if ( Hashing.Md5( stored ).AsSpan().SequenceEqual( md5 ) )
			{
				file.Path = StripDrive( storedName );
				file.Named = true;
				return file;
			}

			string path = null;
			if ( names != null && names.TryGetFpkName( md5, storedName, out path ) )
			{
				file.Path = StripDrive( path );
				file.Named = true;
				file.Extension = ExtensionOf( file.Path ) ?? file.Extension;
				return file;
			}

			// TryGetFpkName's fallback spelling, also used when there is no dictionary at all.
			file.Path = path ?? BitConverter.ToString( md5 ).Replace( "-", "" ) + ExtensionWithDot( storedName );
			return file;
		}

		static string ExtensionWithDot( string storedName )
		{
			int dot = storedName.LastIndexOf( '.' );
			return dot < 0 ? "" : storedName.Substring( dot );
		}

		/// <summary>A string record (offset from the package start, 0, length, 0) as bytes.</summary>
		static byte[] StringAt( byte[] data, int record )
		{
			int offset = ReadInt32( data, record );
			int length = ReadInt32( data, record + 8 );
			var bytes = new byte[length];
			Buffer.BlockCopy( data, offset, bytes, 0, length );
			return bytes;
		}

		/// <summary>As in <see cref="FpkFile"/>: a drive letter is ignored by the game.</summary>
		static string StripDrive( string path )
		{
			int colon = path.IndexOf( ':' );
			return colon < 0 ? path : path.Substring( colon + 1 );
		}

		/// <summary>As <see cref="FpkEntry.Extension"/>: after the last dot of the file name, minus any "#language" suffix.</summary>
		static string ExtensionOf( string path )
		{
			int dot = path.LastIndexOf( '.' );
			if ( dot < 0 || dot < path.LastIndexOf( '/' ) || dot < path.LastIndexOf( '\\' ) ) return null;
			int end = path.IndexOf( '#', dot );
			if ( end < 0 ) end = path.Length;
			return end == dot + 1 ? null : path.Substring( dot + 1, end - dot - 1 );
		}

		static int ReadInt32( byte[] data, int offset ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( offset, 4 ) );

		/// <summary>The front of a package, read from its stream only as far as asked.</summary>
		sealed class Front
		{
			readonly Stream stream;
			public byte[] Data = new byte[FirstRead];
			int length;
			bool ended;

			public Front( Stream stream )
			{
				this.stream = stream;
			}

			/// <summary>True once at least <paramref name="count"/> bytes are in <see cref="Data"/>; false if the package is shorter.</summary>
			public bool Ensure( int count )
			{
				if ( count <= length ) return true;
				if ( ended ) return false;

				// Read a little past what's asked (whole 4 KB), as the strings usually follow straight on.
				int target = Math.Max( FirstRead, (count + 4095) / 4096 * 4096 );
				if ( Data.Length < target ) Array.Resize( ref Data, target );
				while ( length < target )
				{
					int n = stream.Read( Data, length, target - length );
					if ( n <= 0 )
					{
						ended = true;
						break;
					}
					length += n;
				}
				return count <= length;
			}
		}
	}
}
