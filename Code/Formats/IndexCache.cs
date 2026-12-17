using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Saves everything needed to reopen a game without reading its entry headers or packages again: per archive its
	/// identity, its entries and their names, plus the <see cref="PackageIndex"/>. Loading reads only each archive's
	/// header and table (a few hundred KB in all) to prove the archive is the one that was saved.
	/// <para>
	/// File layout: "FOXINDEX", version, game id, a caller-chosen source tag (the dictionaries' fingerprint), the length
	/// and FNV-1a 64 checksum of the payload, then the payload, deflated: the path table (<see cref="PathTable"/>), the
	/// archives, the packages and an end marker.
	/// </para>
	/// <para>
	/// Archive identity is its path relative to the game folder, its length, and the <see cref="IStreamArchive.Fingerprint"/>:
	/// MD5 of the header and the whole entry table as stored. A QAR table records every file's hash and start block, so
	/// SnakeBite rebuilding an archive (or a game update) changes it unless every file keeps its place; and every QAR
	/// read rechecks the entry header (hash, sizes, MD5 of the content) that sits just before the data, so even an edit
	/// that keeps the table can only make a read fail, never return wrong bytes. SnakeBite never writes the *.original
	/// backups the mount prefers; when it restores or creates them the chosen paths change and the cache is rebuilt.
	/// A g0s table records hash, offset and size, which is all its reader keeps.
	/// </para>
	/// Any mismatch or damage makes <see cref="TryLoad"/> fail with a reason; the caller then rebuilds and saves again.
	/// </summary>
	public static class IndexCache
	{
		/// <summary>Bump whenever the layout or anything that decides the saved contents (readers, naming rules) changes.</summary>
		public const int Version = 1;

		static readonly byte[] Magic = Encoding.ASCII.GetBytes( "FOXINDEX" );
		const int EndMarker = 0x21444E45; // "END!"
		const byte KindQar = 1;
		const byte KindG0s = 2;

		/// <summary>Writes the cache for one game. <paramref name="source"/> is any text the cache must match on load, e.g. a hash of the dictionaries.</summary>
		public static byte[] Save( string game, string source, FileIndex files, PackageIndex packages )
		{
			using ( var output = new MemoryStream() )
			{
				Save( output, game, source, files, packages );
				return output.ToArray();
			}
		}

		/// <inheritdoc cref="Save(string, string, FileIndex, PackageIndex)"/>
		public static void Save( Stream output, string game, string source, FileIndex files, PackageIndex packages )
		{
			byte[] payload;
			long rawLength;
			using ( var raw = new MemoryStream() )
			using ( var compressed = new MemoryStream() )
			{
				using ( var writer = new BinaryWriter( raw, Encoding.UTF8, true ) )
					WritePayload( writer, files, packages );
				rawLength = raw.Length;
				raw.Position = 0;
				using ( var deflate = new DeflateStream( compressed, CompressionLevel.Fastest, true ) )
					raw.CopyTo( deflate );
				payload = compressed.ToArray();
			}

			using ( var writer = new BinaryWriter( output, Encoding.UTF8, true ) )
			{
				writer.Write( Magic );
				writer.Write( Version );
				writer.Write( game ?? "" );
				writer.Write( source ?? "" );
				writer.Write( rawLength );
				writer.Write( (long)payload.Length );
				writer.Write( Fnv64( payload ) );
				writer.Write( payload );
			}
		}

		static void WritePayload( BinaryWriter writer, FileIndex files, PackageIndex packages )
		{
			var paths = new PathTable();
			foreach ( var archive in files.Archives )
				foreach ( var entry in archive.Entries )
					paths.Add( entry.Name );
			foreach ( var package in packages.Packages )
			{
				foreach ( var reference in package.References ) paths.Add( reference );
				foreach ( var file in package.Files )
				{
					paths.Add( file.Path );
					paths.Add( file.Extension );
				}
			}
			paths.Write( writer );

			var archiveIds = new Dictionary<IFoxArchive, int>();
			writer.Write7BitEncodedInt( files.Archives.Count );
			foreach ( var archive in files.Archives )
			{
				archiveIds.Add( archive, archiveIds.Count );
				if ( !( archive is IStreamArchive streaming ) )
					throw new ArgumentException( $"{archive.Name}: only QAR and g0s archives can be cached" );

				writer.Write( archive is QarArchive ? KindQar : KindG0s );
				writer.Write( archive.Name );
				writer.Write( streaming.Length );
				writer.Write( streaming.Fingerprint );
				writer.Write7BitEncodedInt( archive.Entries.Count );

				if ( archive is QarArchive qar )
				{
					foreach ( var entry in qar.QarEntries )
					{
						writer.Write( entry.Hash );
						writer.Write( entry.DataOffset );
						writer.Write( entry.StoredSize );
						writer.Write( entry.UncompressedSize );
						writer.Write( entry.DataHash );
						writer.Write( entry.Encryption );
						writer.Write( entry.Key );
					}
				}
				foreach ( var entry in archive.Entries )
					writer.Write7BitEncodedInt( paths[entry.Name] );
			}

			writer.Write7BitEncodedInt( packages.Packages.Count );
			foreach ( var package in packages.Packages )
			{
				writer.Write7BitEncodedInt( archiveIds[package.Location.Archive] );
				writer.Write7BitEncodedInt( package.Location.Entry.Index );
				writer.Write( (byte)package.Type );
				writer.Write( package.Size );
				writer.Write7BitEncodedInt( package.References.Count );
				foreach ( var reference in package.References ) writer.Write7BitEncodedInt( paths[reference] );
				writer.Write7BitEncodedInt( package.Files.Count );
				foreach ( var file in package.Files )
				{
					writer.Write7BitEncodedInt( paths[file.Path] );
					writer.Write7BitEncodedInt( paths[file.Extension] );
					writer.Write( file.Named );
					writer.Write( file.Offset );
					writer.Write( file.Size );
				}
			}
			writer.Write( EndMarker );
		}

		/// <summary>
		/// Reopens a game from a saved cache. <paramref name="archivePaths"/> are the archives the game would be indexed
		/// from now, in priority order, and must equal the saved list; <paramref name="open"/> opens one of them for
		/// reading. On any mismatch, damage or I/O error, returns false with <paramref name="reason"/> set and leaves
		/// nothing open.
		/// </summary>
		public static bool TryLoad( byte[] data, string game, string source, IReadOnlyList<string> archivePaths, Func<string, Stream> open,
			out FileIndex files, out PackageIndex packages, out string reason )
		{
			files = null;
			packages = null;
			var opened = new FileIndex();
			try
			{
				byte[] payload = Unwrap( data, game, source, out long rawLength );

				// Unpacked through a 64 KB buffer: one big array would land on the large object heap and set off full
				// collections while everything below is being allocated; reading fields straight off the DeflateStream
				// would make one small call into it per field.
				var counter = new PayloadStream( new DeflateStream( new MemoryStream( payload, false ), CompressionMode.Decompress ) );
				using ( var reader = new BinaryReader( counter, Encoding.UTF8 ) )
				{
					var paths = PathTable.Read( reader );
					ReadArchives( reader, paths, archivePaths, open, opened );
					packages = ReadPackages( reader, paths, opened );
					if ( reader.ReadInt32() != EndMarker ) throw new InvalidDataException( "end marker missing" );
					if ( reader.Read() >= 0 || counter.Total != rawLength ) throw new InvalidDataException( "cache payload has the wrong length" );
				}

				files = opened;
				reason = null;
				return true;
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is IOException || e is ArgumentException
				|| e is IndexOutOfRangeException || e is KeyNotFoundException || e is FormatException )
			{
				opened.Dispose();
				packages = null;
				reason = e.Message;
				return false;
			}
		}

		/// <summary>Checks the outer header and checksum; returns the compressed payload and its unpacked length.</summary>
		static byte[] Unwrap( byte[] data, string game, string source, out long rawLength )
		{
			if ( data == null ) throw new InvalidDataException( "no cache" );
			using ( var reader = new BinaryReader( new MemoryStream( data, false ), Encoding.UTF8 ) )
			{
				var magic = reader.ReadBytes( Magic.Length );
				if ( !magic.AsSpan().SequenceEqual( Magic ) ) throw new InvalidDataException( "not an index cache" );
				int version = reader.ReadInt32();
				if ( version != Version ) throw new InvalidDataException( $"cache version {version}, expected {Version}" );
				if ( reader.ReadString() != ( game ?? "" ) ) throw new InvalidDataException( "cache is for another game" );
				if ( reader.ReadString() != ( source ?? "" ) ) throw new InvalidDataException( "dictionaries changed" );
				rawLength = reader.ReadInt64();
				long length = reader.ReadInt64();
				ulong checksum = reader.ReadUInt64();
				if ( rawLength < 0 || rawLength > int.MaxValue ) throw new InvalidDataException( "bad payload length" );
				if ( length < 0 || length != data.Length - reader.BaseStream.Position ) throw new InvalidDataException( "cache is truncated" );
				var payload = reader.ReadBytes( (int)length );
				if ( Fnv64( payload ) != checksum ) throw new InvalidDataException( "cache checksum mismatch" );
				return payload;
			}
		}

		static void ReadArchives( BinaryReader reader, string[] paths, IReadOnlyList<string> archivePaths, Func<string, Stream> open, FileIndex files )
		{
			int count = reader.Read7BitEncodedInt();
			if ( count != archivePaths.Count ) throw new InvalidDataException( $"cache has {count} archives, the game now has {archivePaths.Count}" );

			for ( int a = 0; a < count; a++ )
			{
				byte kind = reader.ReadByte();
				string name = reader.ReadString();
				long length = reader.ReadInt64();
				byte[] fingerprint = reader.ReadBytes( 16 );
				int entryCount = reader.Read7BitEncodedInt();
				if ( name != archivePaths[a] ) throw new InvalidDataException( $"archive {a} was {name}, now {archivePaths[a]}" );
				if ( entryCount < 0 || entryCount > 1000000 ) throw new InvalidDataException( $"{name}: bad entry count" );

				List<QarEntry> cached = null;
				if ( kind == KindQar )
				{
					cached = new List<QarEntry>( entryCount );
					for ( int i = 0; i < entryCount; i++ )
					{
						cached.Add( new QarEntry
						{
							Hash = reader.ReadUInt64(),
							DataOffset = reader.ReadInt64(),
							StoredSize = reader.ReadUInt32(),
							UncompressedSize = reader.ReadUInt32(),
							DataHash = reader.ReadBytes( 16 ),
							Encryption = reader.ReadUInt32(),
							Key = reader.ReadUInt32(),
						} );
					}
				}
				else if ( kind != KindG0s )
				{
					throw new InvalidDataException( $"{name}: unknown archive kind {kind}" );
				}

				var stream = open( name );
				IStreamArchive archive;
				try
				{
					if ( stream.Length != length ) throw new InvalidDataException( $"{name}: length changed ({length} -> {stream.Length})" );
					if ( kind == KindQar )
					{
						archive = new QarArchive( stream, name, cached, fingerprint );
					}
					else
					{
						var g0s = new G0sArchive( stream, name );
						if ( !g0s.Fingerprint.AsSpan().SequenceEqual( fingerprint ) || g0s.Entries.Count != entryCount )
						{
							g0s.Dispose();
							throw new InvalidDataException( $"{name}: entry table changed" );
						}
						archive = g0s;
					}
				}
				catch
				{
					stream.Dispose();
					throw;
				}

				try
				{
					var entries = archive.Entries;
					for ( int i = 0; i < entryCount; i++ )
						entries[i].Name = Path( paths, reader );
				}
				catch
				{
					archive.Dispose();
					throw;
				}
				files.Add( archive );
			}
		}

		static PackageIndex ReadPackages( BinaryReader reader, string[] paths, FileIndex files )
		{
			var packages = new PackageIndex();
			int count = reader.Read7BitEncodedInt();
			for ( int p = 0; p < count; p++ )
			{
				var archive = files.Archives[reader.Read7BitEncodedInt()];
				var entry = archive.Entries[reader.Read7BitEncodedInt()];
				if ( !files.TryGet( entry.Hash, out var location ) || location.Entry != entry )
					throw new InvalidDataException( $"{archive.Name}: cached package {entry.Hash:x16} is not a visible file" );

				var package = new PackageInfo { Location = location, Type = (FpkType)reader.ReadByte(), Size = reader.ReadInt32() };
				if ( package.Size < 0 || (entry.Size >= 0 && package.Size > entry.Size) )
					throw new InvalidDataException( $"{package.Label}: bad package size" );

				var references = new string[reader.Read7BitEncodedInt()];
				for ( int i = 0; i < references.Length; i++ ) references[i] = Path( paths, reader );

				var list = new PackagedFile[reader.Read7BitEncodedInt()];
				for ( int i = 0; i < list.Length; i++ )
				{
					var file = new PackagedFile
					{
						Index = i,
						Path = Path( paths, reader ),
						Extension = Path( paths, reader ),
						Named = reader.ReadBoolean(),
						Offset = reader.ReadInt32(),
						Size = reader.ReadInt32(),
					};
					if ( file.Path == null || file.Offset < 0 || file.Size < 0 || (long)file.Offset + file.Size > package.Size )
						throw new InvalidDataException( $"{package.Label}: bad cached file {i}" );
					list[i] = file;
				}

				package.References = references;
				package.Files = list;
				packages.Add( package );
			}
			return packages;
		}

		static string Path( string[] paths, BinaryReader reader )
		{
			int id = reader.Read7BitEncodedInt();
			if ( (uint)id >= (uint)paths.Length ) throw new InvalidDataException( "bad path id" );
			return paths[id];
		}

		/// <summary>Reads the unpacked payload through a 64 KB buffer and counts it, to check the recorded length.</summary>
		sealed class PayloadStream : Stream
		{
			readonly Stream inner;
			readonly byte[] buffer = new byte[1 << 16];
			int offset, length;
			public long Total;

			public PayloadStream( Stream inner )
			{
				this.inner = inner;
			}

			public override int Read( byte[] destination, int index, int count )
			{
				if ( offset == length )
				{
					offset = 0;
					length = inner.Read( buffer, 0, buffer.Length );
					if ( length <= 0 )
					{
						length = 0;
						return 0;
					}
					Total += length;
				}

				int n = Math.Min( count, length - offset );
				Buffer.BlockCopy( buffer, offset, destination, index, n );
				offset += n;
				return n;
			}

			public override bool CanRead => true;
			public override bool CanSeek => false;
			public override bool CanWrite => false;
			public override long Length => throw new NotSupportedException();
			public override long Position { get => Total - (length - offset); set => throw new NotSupportedException(); }
			public override void Flush() { }
			public override long Seek( long position, SeekOrigin origin ) => throw new NotSupportedException();
			public override void SetLength( long value ) => throw new NotSupportedException();
			public override void Write( byte[] source, int index, int count ) => throw new NotSupportedException();

			protected override void Dispose( bool disposing )
			{
				if ( disposing ) inner.Dispose();
				base.Dispose( disposing );
			}
		}

		/// <summary>FNV-1a, 64-bit: a quick checksum against truncated or damaged cache files (not against tampering).</summary>
		static ulong Fnv64( byte[] data )
		{
			ulong hash = 14695981039346656037;
			foreach ( byte b in data )
			{
				hash ^= b;
				hash *= 1099511628211;
			}
			return hash;
		}
	}
}
