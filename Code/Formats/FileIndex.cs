using System;
using System.Collections.Generic;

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
	/// Every file of one game across its archives. Archives are added highest priority first; a file (by archive hash)
	/// already seen in an earlier archive hides the later copies, as the game's own patch archives override its chunks.
	/// </summary>
	public sealed class FileIndex : IDisposable
	{
		readonly List<IFoxArchive> archives = new List<IFoxArchive>();
		readonly Dictionary<ulong, FileLocation> byHash = new Dictionary<ulong, FileLocation>();
		readonly Dictionary<string, FileLocation> byPath = new Dictionary<string, FileLocation>( StringComparer.OrdinalIgnoreCase );

		public IReadOnlyList<IFoxArchive> Archives => archives;

		/// <summary>Every visible file, named or not.</summary>
		public IEnumerable<FileLocation> Files => byHash.Values;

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
				if ( entry.Name != null && !byPath.ContainsKey( entry.Name ) ) byPath.Add( entry.Name, location );
			}
		}

		public bool TryGet( string path, out FileLocation location ) => byPath.TryGetValue( path, out location );

		public bool TryGet( ulong hash, out FileLocation location ) => byHash.TryGetValue( hash, out location );

		public void Dispose()
		{
			foreach ( var archive in archives ) archive.Dispose();
			archives.Clear();
			byHash.Clear();
			byPath.Clear();
		}
	}
}
