using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>Where one file lives: the archive and its entry there.</summary>
	public sealed class FileLocation
	{
		public IFoxArchive Archive;
		public ArchiveEntry Entry;

		public byte[] Read() => Archive.Read( Entry );
	}

	/// <summary>
	/// An archive that can also stream an entry from its start (so a caller can read just a package's tables) and that
	/// identifies its own on-disk state, which is what <see cref="IndexCache"/> checks before trusting saved entries.
	/// </summary>
	public interface IStreamArchive : IFoxArchive
	{
		/// <summary>Size of the archive file in bytes.</summary>
		long Length { get; }

		/// <summary>A 16-byte hash of the archive's header and entry table as stored (format-specific; see the readers).</summary>
		byte[] Fingerprint { get; }

		/// <summary>
		/// The entry's unpacked, decrypted bytes as a forward-only stream. Reading all of it gives what
		/// <see cref="IFoxArchive.Read"/> returns. Each call gets its own stream; several may be open on several threads.
		/// </summary>
		Stream OpenRead( ArchiveEntry entry );
	}

	/// <summary>
	/// Every file of one game across its archives. Archives are added highest priority first; a file (by archive hash)
	/// already seen in an earlier archive hides the later copies, as the game's own patch archives override its chunks.
	/// </summary>
	public sealed class FileIndex : IDisposable
	{
		readonly List<IFoxArchive> archives = new List<IFoxArchive>();
		readonly List<FileLocation> ordered = new List<FileLocation>();
		readonly Dictionary<ulong, FileLocation> byHash = new Dictionary<ulong, FileLocation>();
		readonly Dictionary<string, FileLocation> byPath = new Dictionary<string, FileLocation>( StringComparer.OrdinalIgnoreCase );

		public IReadOnlyList<IFoxArchive> Archives => archives;

		/// <summary>Every visible file, named or not.</summary>
		public IEnumerable<FileLocation> Files => ordered;

		/// <summary>Every visible file in priority order: archive by archive, each in its own table order.</summary>
		public IReadOnlyList<FileLocation> InPriorityOrder => ordered;

		/// <summary>Every visible file with a known path, keyed by that path.</summary>
		public IReadOnlyDictionary<string, FileLocation> Named => byPath;

		public int Count => byHash.Count;

		/// <summary>Copies hidden by a higher priority archive.</summary>
		public int Shadowed { get; private set; }

		/// <summary>Adds an archive below every archive added so far. Name its entries before adding it.</summary>
		public void Add( IFoxArchive archive )
		{
			archives.Add( archive );
			foreach ( var entry in archive.Entries )
			{
				if ( byHash.ContainsKey( entry.Hash ) )
				{
					Shadowed++;
					continue;
				}

				var location = new FileLocation { Archive = archive, Entry = entry };
				byHash.Add( entry.Hash, location );
				ordered.Add( location );
				if ( entry.Name != null && !byPath.ContainsKey( entry.Name ) ) byPath.Add( entry.Name, location );
			}
		}

		public bool TryGet( string path, out FileLocation location ) => byPath.TryGetValue( path, out location );

		public bool TryGet( ulong hash, out FileLocation location ) => byHash.TryGetValue( hash, out location );

		/// <summary>True when any archive has noticed its file changed on disk since it was indexed (see <see cref="QarArchive.ChangedOnDisk"/>).</summary>
		public bool ChangedOnDisk
		{
			get
			{
				foreach ( var archive in archives )
					if ( archive is QarArchive qar && qar.ChangedOnDisk ) return true;
				return false;
			}
		}

		/// <summary>
		/// The first <paramref name="count"/> bytes of a file (fewer when it is shorter). Streams where the archive allows,
		/// so a large compressed package is only unpacked as far as needed.
		/// </summary>
		public static byte[] ReadPrefix( FileLocation location, int count )
		{
			if ( !( location.Archive is IStreamArchive streaming ) )
			{
				var all = location.Read();
				if ( all.Length <= count ) return all;
				var head = new byte[count];
				Buffer.BlockCopy( all, 0, head, 0, count );
				return head;
			}

			using ( var stream = streaming.OpenRead( location.Entry ) )
			{
				var buffer = new byte[count];
				int total = 0;
				while ( total < count )
				{
					int n = stream.Read( buffer, total, count - total );
					if ( n <= 0 ) break;
					total += n;
				}
				if ( total < count ) Array.Resize( ref buffer, total );
				return buffer;
			}
		}

		/// <summary>
		/// Up to <paramref name="count"/> bytes of a file from <paramref name="offset"/>: read in place where the archive allows
		/// (<see cref="IRangeArchive"/>), else the whole file is read and sliced.
		/// </summary>
		public static byte[] ReadRange( FileLocation location, long offset, int count )
		{
			if ( location.Archive is IRangeArchive ranged ) return ranged.ReadRange( location.Entry, offset, count );
			var all = location.Read();
			if ( offset >= all.Length ) return Array.Empty<byte>();
			var slice = new byte[(int)Math.Min( count, all.Length - offset )];
			Buffer.BlockCopy( all, (int)offset, slice, 0, slice.Length );
			return slice;
		}

		public void Dispose()
		{
			foreach ( var archive in archives ) archive.Dispose();
			archives.Clear();
			ordered.Clear();
			byHash.Clear();
			byPath.Clear();
		}
	}
}
