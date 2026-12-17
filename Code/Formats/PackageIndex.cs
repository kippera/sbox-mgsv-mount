using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>One .fpk or .fpkd package of a game, as listed in a <see cref="PackageIndex"/>.</summary>
	public sealed class PackageInfo
	{
		/// <summary>Position in <see cref="PackageIndex.Packages"/>, which is priority order.</summary>
		public int Id { get; internal set; }

		/// <summary>Where the package itself lives.</summary>
		public FileLocation Location { get; internal set; }

		/// <summary>The package's own path, e.g. "/Assets/tpp/pack/mission2/free/f30010/f30010.fpk", or null when unnamed.</summary>
		public string Path => Location.Entry.Name;

		/// <summary>The path, or the archive and hash for an unnamed package; for messages.</summary>
		public string Label => Location.Entry.Name ?? Location.Archive.Name + ":" + Location.Entry.Hash.ToString( "x16" );

		public FpkType Type { get; internal set; }

		/// <summary>Size of the unpacked package as its own header records it.</summary>
		public int Size { get; internal set; }

		/// <summary>Paths of other packages this one depends on, as stored.</summary>
		public IReadOnlyList<string> References { get; internal set; }

		/// <summary>The package's files in its own table order.</summary>
		public IReadOnlyList<PackagedFile> Files { get; internal set; }

		/// <inheritdoc/>
		public override string ToString() => Label;
	}

	/// <summary>One file inside a package.</summary>
	public sealed class PackagedFile
	{
		public PackageInfo Package { get; internal set; }

		/// <summary>Position in the package's entry table.</summary>
		public int Index { get; internal set; }

		/// <summary>
		/// The file's path, e.g. "/Assets/tpp/chara/sna/Scenes/sna0_main0_def.fmdl". When only the path's MD5 is stored
		/// and no dictionary names it (some Ground Zeroes files), this is the MD5 in hex plus the stored extension, e.g.
		/// "0123456789ABCDEF0123456789ABCDEF.ftex", as GzsTool names such files; <see cref="Named"/> is then false.
		/// </summary>
		public string Path { get; internal set; }

		/// <summary>True when <see cref="Path"/> is the real path.</summary>
		public bool Named { get; internal set; }

		/// <summary>File type, as <see cref="FpkEntry.Extension"/>: "fmdl", "ftex", "lng" for "x.lng#eng", ... or null.</summary>
		public string Extension { get; internal set; }

		/// <summary>Offset of the data from the start of the unpacked package.</summary>
		public int Offset { get; internal set; }

		/// <summary>Size of the data in bytes.</summary>
		public int Size { get; internal set; }

		/// <inheritdoc/>
		public override string ToString() => Package.Label + ":" + Path;
	}

	/// <summary>
	/// A directory of every file inside every .fpk/.fpkd package of a game, so a file can be found by its inner path or
	/// type without opening packages. Built by <see cref="PackageScanner"/> (which reads only each package's tables) or
	/// restored by <see cref="IndexCache"/>.
	/// <para>
	/// Packages are listed in priority order: archive priority (as in <see cref="FileIndex"/>; shadowed copies of a
	/// package are skipped), then each archive's table order. The same inner path is often in many packages (shared
	/// textures and models copied into every mission pack that uses them, nearly always byte-identical). Lookups by path
	/// return the first copy in that order; <see cref="GetCopies"/> lists all of them and
	/// <see cref="TryGet(string, string, out PackagedFile)"/> picks the copy from a given package.
	/// </para>
	/// Fill it on one thread; afterwards lookups and reads are safe from any thread.
	/// </summary>
	public sealed class PackageIndex
	{
		readonly List<PackageInfo> packages = new List<PackageInfo>();
		readonly Dictionary<string, PackageInfo> packagesByPath = new Dictionary<string, PackageInfo>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, PackagedFile> first = new Dictionary<string, PackagedFile>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, List<PackagedFile>> copies = new Dictionary<string, List<PackagedFile>>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, List<PackagedFile>> byExtension = new Dictionary<string, List<PackagedFile>>( StringComparer.OrdinalIgnoreCase );
		readonly PackageBufferCache buffers;

		/// <summary>An empty index whose reads keep up to <paramref name="cachedPackages"/> unpacked packages (and at most <paramref name="cachedBytes"/>) for reuse.</summary>
		public PackageIndex( int cachedPackages = 16, long cachedBytes = 256L << 20 )
		{
			buffers = new PackageBufferCache( cachedPackages, cachedBytes );
		}

		/// <summary>Every package, in priority order.</summary>
		public IReadOnlyList<PackageInfo> Packages => packages;

		/// <summary>Number of distinct inner paths.</summary>
		public int Count => first.Count;

		/// <summary>Number of inner files counting every copy.</summary>
		public int TotalFiles { get; private set; }

		/// <summary>Inner paths found in more than one package.</summary>
		public int DuplicatedPaths => copies.Count;

		/// <summary>Inner files that only have an MD5 for a name (see <see cref="PackagedFile.Named"/>).</summary>
		public int Unnamed { get; private set; }

		/// <summary>Every file type present, e.g. "fmdl", "ftex".</summary>
		public IEnumerable<string> Extensions => byExtension.Keys;

		/// <summary>Set when a read found a package whose tables no longer match the index (the game changed on disk).</summary>
		public bool ChangedOnDisk { get; private set; }

		/// <summary>The first copy of every distinct inner path, in priority order of the package holding it.</summary>
		public IEnumerable<PackagedFile> Files
		{
			get
			{
				foreach ( var package in packages )
					foreach ( var file in package.Files )
						if ( first[file.Path] == file ) yield return file;
			}
		}

		/// <summary>Adds a package below every package added so far. Its <see cref="PackageInfo.Files"/> must be filled.</summary>
		public void Add( PackageInfo package )
		{
			package.Id = packages.Count;
			packages.Add( package );
			if ( package.Path != null && !packagesByPath.ContainsKey( package.Path ) )
				packagesByPath.Add( package.Path, package );

			foreach ( var file in package.Files )
			{
				file.Package = package;
				TotalFiles++;
				if ( !file.Named ) Unnamed++;

				if ( first.TryGetValue( file.Path, out var earlier ) )
				{
					if ( !copies.TryGetValue( file.Path, out var list ) )
						copies.Add( file.Path, list = new List<PackagedFile> { earlier } );
					list.Add( file );
					continue;
				}

				first.Add( file.Path, file );
				string extension = file.Extension ?? "";
				if ( !byExtension.TryGetValue( extension, out var ofType ) )
					byExtension.Add( extension, ofType = new List<PackagedFile>() );
				ofType.Add( file );
			}
		}

		/// <summary>The first copy of an inner file, by path (case-insensitive).</summary>
		public bool TryGet( string path, out PackagedFile file ) => first.TryGetValue( path, out file );

		/// <summary>The copy of an inner file held by a particular package.</summary>
		public bool TryGet( string packagePath, string path, out PackagedFile file )
		{
			file = null;
			if ( !packagesByPath.TryGetValue( packagePath, out var package ) ) return false;
			foreach ( var candidate in package.Files )
			{
				if ( string.Equals( candidate.Path, path, StringComparison.OrdinalIgnoreCase ) )
				{
					file = candidate;
					return true;
				}
			}
			return false;
		}

		/// <summary>A package by its own path.</summary>
		public bool TryGetPackage( string packagePath, out PackageInfo package ) => packagesByPath.TryGetValue( packagePath, out package );

		/// <summary>Every copy of an inner path in priority order (the first is what <see cref="TryGet(string, out PackagedFile)"/> returns); empty when absent.</summary>
		public IReadOnlyList<PackagedFile> GetCopies( string path )
		{
			if ( copies.TryGetValue( path, out var list ) ) return list;
			if ( first.TryGetValue( path, out var file ) ) return new[] { file };
			return Array.Empty<PackagedFile>();
		}

		/// <summary>The first copy of every inner path of one type, e.g. "fmdl" (no dot, case-insensitive), in priority order.</summary>
		public IReadOnlyList<PackagedFile> WithExtension( string extension )
		{
			return byExtension.TryGetValue( extension ?? "", out var list ) ? list : (IReadOnlyList<PackagedFile>)Array.Empty<PackagedFile>();
		}

		/// <summary>The file's bytes exactly as stored in its package (scripts stay obfuscated; see <see cref="FpkFile.ReadData"/>).</summary>
		public byte[] Read( PackagedFile file ) => ReadMemory( file ).ToArray();

		/// <summary>The file's bytes as a slice of the cached package, without copying. Don't hold on to it for long: it keeps the whole package alive.</summary>
		public ReadOnlyMemory<byte> ReadMemory( PackagedFile file )
		{
			var data = ReadPackage( file.Package );
			return new ReadOnlyMemory<byte>( data, file.Offset, file.Size );
		}

		/// <summary>
		/// The whole unpacked package, from a small cache of recently read packages. The first time a package is read its
		/// tables are checked against the index, so a stale index can't hand out wrong slices.
		/// </summary>
		public byte[] ReadPackage( PackageInfo package ) => buffers.Get( package, LoadPackage );

		byte[] LoadPackage( PackageInfo package )
		{
			var data = package.Location.Read();
			FpkFile fpk;
			try
			{
				fpk = FpkFile.Read( data );
			}
			catch ( InvalidDataException e )
			{
				ChangedOnDisk = true;
				throw new InvalidDataException( $"{package.Label}: package no longer parses ({e.Message}); the index is stale" );
			}

			bool same = fpk.Entries.Count == package.Files.Count && fpk.References.Count == package.References.Count;
			for ( int i = 0; same && i < package.Files.Count; i++ )
			{
				var file = package.Files[i];
				var entry = fpk.Entries[file.Index];
				same = entry.Offset == file.Offset && entry.Size == file.Size;
			}
			if ( !same )
			{
				ChangedOnDisk = true;
				throw new InvalidDataException( $"{package.Label}: package tables changed since it was indexed" );
			}
			return data;
		}
	}
}
