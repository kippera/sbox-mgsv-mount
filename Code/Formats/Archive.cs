using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// One file inside a Fox Engine archive. Archives identify files by a 64-bit path hash; the real path is only known
	/// when a dictionary names it (see <see cref="NameDictionary"/>), so <see cref="Name"/> may be null.
	/// </summary>
	public sealed class ArchiveEntry
	{
		/// <summary>The archive's own hash for the file (format-specific, as stored).</summary>
		public ulong Hash;

		/// <summary>Full path with extension, e.g. "/Assets/tpp/chara/sna/Scenes/sna0_main0_def.fpk", or null when unknown.</summary>
		public string Name;

		/// <summary>Extension without the dot when it can be told from the hash or name, e.g. "fpk"; otherwise null.</summary>
		public string Extension;

		/// <summary>Unpacked size in bytes when the table records it, otherwise -1.</summary>
		public long Size = -1;

		/// <summary>Reader-specific position of the entry (index into the archive's own table).</summary>
		public int Index;
	}

	/// <summary>A Fox Engine archive opened for reading. Reading entries must be safe from several threads at once.</summary>
	public interface IFoxArchive : IDisposable
	{
		/// <summary>File name of the archive, for messages.</summary>
		string Name { get; }

		IReadOnlyList<ArchiveEntry> Entries { get; }

		/// <summary>Returns the entry's file fully unpacked and decrypted.</summary>
		byte[] Read( ArchiveEntry entry );
	}

	/// <summary>An archive that can read part of an entry without reading all of it (large sound packages).</summary>
	public interface IRangeArchive : IFoxArchive
	{
		/// <summary>Up to <paramref name="count"/> bytes of the entry's unpacked file from <paramref name="offset"/> (fewer at its end).</summary>
		byte[] ReadRange( ArchiveEntry entry, long offset, int count );
	}
}
