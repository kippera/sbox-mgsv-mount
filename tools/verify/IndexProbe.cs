using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Checks the package index and the index cache on the real game data. Enabled with INDEX=1.
///   INDEX=1            rebuild the game's index the way the mount does (one archive after another, then the package
///                      index), save it as a cache file, reload it, and check the reload equals the build entry by entry;
///                      then damage the cache in several ways and check each is refused; count packages, inner files,
///                      duplicates and fmdl/ftex; read a few inner files back.
///   INDEX_FULL=1       also unpack every package in full: compare the front-only scan with FpkFile, compare streamed
///                      reads with whole reads, and compare the contents of every inner path found in several packages.
///   INDEX_DIR=folder   where the cache files go (default: the folder of the verify tool's TEMP, i.e. $TMPDIR).
/// Run( game, index, names ) takes the index Program opened (or null) only to cross-check counts; it rebuilds its own
/// so the timings are the mount's. Game folders come from the verify tool's command line (TPP dir, GZ dir, project).
/// </summary>
public static class IndexProbe
{
	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "INDEX" ) != "1" ) return 0;

		var args = Environment.GetCommandLineArgs();
		string dir = game == "tpp" ? args[1] : args[2];
		string project = args[3];
		string cacheDir = Environment.GetEnvironmentVariable( "INDEX_DIR" ) ?? Path.GetTempPath();
		Directory.CreateDirectory( cacheDir );
		int failures = 0;
		void Fail( string message )
		{
			failures++;
			Console.WriteLine( $"{game}: FAIL {message}" );
		}

		if ( Environment.GetEnvironmentVariable( "INDEX_LOADONLY" ) == "1" )
			return LoadOnly( game, dir, Path.Combine( cacheDir, $"{game}.index" ) );

		// 1. Full build, as the mount does it: archives one after another, then the package index.
		var total = Stopwatch.StartNew();
		var watch = Stopwatch.StartNew();
		List<string> paths;
		var fresh = OpenSequential( game, dir, project, names, out paths );
		long indexMs = watch.ElapsedMilliseconds;
		watch.Restart();
		var packages = PackageScanner.Build( fresh, game == "gz" ? names : null, out var errors );
		long packageMs = watch.ElapsedMilliseconds;
		Console.WriteLine( $"{game}: full build: index {indexMs} ms ({fresh.Archives.Count} archives, {fresh.Count} files), "
			+ $"package index {packageMs} ms ({packages.Packages.Count} packages), total {total.ElapsedMilliseconds} ms" );
		foreach ( var error in errors.Take( 10 ) ) Fail( "scan: " + error );
		if ( errors.Count > 10 ) Fail( $"{errors.Count} package scans failed in all" );

		if ( index != null && ( index.Count != fresh.Count || index.Named.Count != fresh.Named.Count ) )
			Fail( $"index differs from the tool's own: {index.Count}/{index.Named.Count} vs {fresh.Count}/{fresh.Named.Count}" );

		// Same build with the scan spread over threads, for comparison.
		watch.Restart();
		var parallel = PackageScanner.Build( fresh, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		Console.WriteLine( $"{game}: package index on {Environment.ProcessorCount} threads: {watch.ElapsedMilliseconds} ms" );
		failures += Compare( game, fresh, packages, fresh, parallel, "parallel scan" );

		// 2. Save, reload, compare.
		string source = "probe-source-v1";
		watch.Restart();
		var bytes = IndexCache.Save( game, source, fresh, packages );
		long saveMs = watch.ElapsedMilliseconds;
		string file = Path.Combine( cacheDir, $"{game}.index" );
		File.WriteAllBytes( file, bytes );
		Console.WriteLine( $"{game}: cache {bytes.Length / 1024} KB written in {saveMs} ms to {file}" );

		Func<string, Stream> open = p => File.OpenRead( Path.Combine( dir, p ) );
		for ( int run = 1; run <= 2; run++ )
		{
			watch.Restart();
			var data = File.ReadAllBytes( file );
			bool ok = IndexCache.TryLoad( data, game, source, paths, open, out var loaded, out var loadedPackages, out var reason );
			long loadMs = watch.ElapsedMilliseconds;
			if ( !ok )
			{
				Fail( "cache load: " + reason );
				continue;
			}
			Console.WriteLine( $"{game}: cached load #{run}: {loadMs} ms (file read included)" );
			if ( run == 1 ) failures += Compare( game, fresh, packages, loaded, loadedPackages, "cache reload" );
			if ( run == 2 ) failures += ReadBack( game, loaded, loadedPackages );
			loaded.Dispose();
		}

		failures += Damage( game, bytes, source, paths, open );
		failures += Stats( game, fresh, packages );
		failures += StaleEntries( game, fresh );
		failures += StreamSample( game, fresh );

		if ( Environment.GetEnvironmentVariable( "INDEX_FULL" ) == "1" )
			failures += Full( game, fresh, packages, names );

		fresh.Dispose();
		Console.WriteLine( $"{game}: index probe {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	/// <summary>Times reopening from the cache file a full run left behind, in a process that holds nothing else (as the mount does).</summary>
	static int LoadOnly( string game, string dir, string file )
	{
		List<string> paths;
		if ( game == "tpp" )
			paths = GameLayout.TppArchives( p => File.Exists( Path.Combine( dir, p ) ),
				p => Directory.Exists( Path.Combine( dir, p ) ) ? Directory.GetDirectories( Path.Combine( dir, p ) ).Select( Path.GetFileName ) : Enumerable.Empty<string>(), out _ );
		else
			paths = GameLayout.GzArchives( p => File.Exists( Path.Combine( dir, p ) ) ).Where( p =>
			{
				using var stream = File.OpenRead( Path.Combine( dir, p ) );
				return G0sArchive.IsG0s( stream );
			} ).ToList();

		for ( int run = 1; run <= 3; run++ )
		{
			var watch = Stopwatch.StartNew();
			var data = File.ReadAllBytes( file );
			long readMs = watch.ElapsedMilliseconds;
			if ( !IndexCache.TryLoad( data, game, "probe-source-v1", paths, p => File.OpenRead( Path.Combine( dir, p ) ), out var files, out var packages, out var reason ) )
			{
				Console.WriteLine( $"{game}: FAIL load: {reason}" );
				return 1;
			}
			Console.WriteLine( $"{game}: cached load #{run}: {watch.ElapsedMilliseconds} ms ({readMs} ms reading the file); {files.Count} files, {packages.TotalFiles} package files; "
				+ $"managed heap {GC.GetTotalMemory( false ) / (1024 * 1024)} MB" );
			files.Dispose();
		}
		return 0;
	}

	static FileIndex OpenSequential( string game, string dir, string project, NameDictionary names, out List<string> paths )
	{
		var index = new FileIndex();
		if ( game == "tpp" )
		{
			paths = GameLayout.TppArchives( p => File.Exists( Path.Combine( dir, p ) ),
				p => Directory.Exists( Path.Combine( dir, p ) ) ? Directory.GetDirectories( Path.Combine( dir, p ) ).Select( Path.GetFileName ) : Enumerable.Empty<string>(),
				out _ );
			foreach ( var path in paths )
			{
				var archive = new QarArchive( File.OpenRead( Path.Combine( dir, path ) ), path );
				GameLayout.NameTppEntries( archive, names );
				index.Add( archive );
			}
			return index;
		}

		var lines = new List<string>();
		foreach ( var dictionary in new[] { GameLayout.QarDictionary, GameLayout.GzsDictionary } )
			using ( var reader = File.OpenText( Path.Combine( project, "Assets", dictionary ) ) ) lines.AddRange( GameLayout.Lines( reader ) );

		paths = new List<string>();
		foreach ( var path in GameLayout.GzArchives( p => File.Exists( Path.Combine( dir, p ) ) ) )
		{
			var stream = File.OpenRead( Path.Combine( dir, path ) );
			if ( !G0sArchive.IsG0s( stream ) )
			{
				stream.Dispose();
				continue;
			}
			var archive = new G0sArchive( stream, path );
			archive.ApplyNames( lines );
			index.Add( archive );
			paths.Add( path );
		}
		return index;
	}

	/// <summary>Every archive entry and every package file must be identical.</summary>
	static int Compare( string game, FileIndex a, PackageIndex pa, FileIndex b, PackageIndex pb, string what )
	{
		var problems = new List<string>();
		if ( a.Archives.Count != b.Archives.Count ) problems.Add( "archive count" );
		long entries = 0;
		for ( int i = 0; i < Math.Min( a.Archives.Count, b.Archives.Count ) && problems.Count < 20; i++ )
		{
			var x = a.Archives[i];
			var y = b.Archives[i];
			if ( x.Name != y.Name || x.Entries.Count != y.Entries.Count ) { problems.Add( $"archive {i} header" ); continue; }
			var sx = (IStreamArchive)x;
			var sy = (IStreamArchive)y;
			if ( sx.Length != sy.Length || !sx.Fingerprint.AsSpan().SequenceEqual( sy.Fingerprint ) ) problems.Add( $"{x.Name}: identity" );
			for ( int e = 0; e < x.Entries.Count; e++ )
			{
				entries++;
				var ex = x.Entries[e];
				var ey = y.Entries[e];
				if ( ex.Hash != ey.Hash || ex.Name != ey.Name || ex.Extension != ey.Extension || ex.Size != ey.Size || ex.Index != ey.Index )
					problems.Add( $"{x.Name}: entry {e}" );
				if ( x is QarArchive qx && y is QarArchive qy )
				{
					var rx = qx.QarEntries[e];
					var ry = qy.QarEntries[e];
					if ( rx.Hash != ry.Hash || rx.MetaFlag != ry.MetaFlag || rx.DataOffset != ry.DataOffset || rx.StoredSize != ry.StoredSize
						|| rx.UncompressedSize != ry.UncompressedSize || rx.Compressed != ry.Compressed || !rx.DataHash.AsSpan().SequenceEqual( ry.DataHash )
						|| rx.Encryption != ry.Encryption || rx.Key != ry.Key )
						problems.Add( $"{x.Name}: qar entry {e}" );
				}
				if ( problems.Count >= 20 ) break;
			}
		}
		if ( a.Count != b.Count || a.Named.Count != b.Named.Count || a.Shadowed != b.Shadowed ) problems.Add( "file index totals" );
		var la = a.InPriorityOrder;
		var lb = b.InPriorityOrder;
		for ( int i = 0; i < Math.Min( la.Count, lb.Count ) && problems.Count < 20; i++ )
			if ( la[i].Entry.Hash != lb[i].Entry.Hash || la[i].Archive.Name != lb[i].Archive.Name ) problems.Add( $"visible file {i}" );

		long files = 0;
		if ( pa.Packages.Count != pb.Packages.Count ) problems.Add( "package count" );
		for ( int p = 0; p < Math.Min( pa.Packages.Count, pb.Packages.Count ) && problems.Count < 20; p++ )
		{
			var x = pa.Packages[p];
			var y = pb.Packages[p];
			if ( x.Id != y.Id || x.Location.Entry.Hash != y.Location.Entry.Hash || x.Location.Archive.Name != y.Location.Archive.Name
				|| x.Type != y.Type || x.Size != y.Size || x.Path != y.Path || !x.References.SequenceEqual( y.References ) || x.Files.Count != y.Files.Count )
			{
				problems.Add( $"package {p} ({x.Label})" );
				continue;
			}
			if ( !ReferenceEquals( y.Location, FindLocation( b, y.Location.Entry.Hash ) ) ) problems.Add( $"package {p} location is not the index's" );
			for ( int f = 0; f < x.Files.Count; f++ )
			{
				files++;
				var fx = x.Files[f];
				var fy = y.Files[f];
				if ( fx.Index != fy.Index || fx.Path != fy.Path || fx.Extension != fy.Extension || fx.Named != fy.Named || fx.Offset != fy.Offset || fx.Size != fy.Size )
					problems.Add( $"{x.Label}: file {f} ({fx.Path})" );
				// Same first copy for the path?
				pa.TryGet( fx.Path, out var firstA );
				pb.TryGet( fy.Path, out var firstB );
				if ( firstA.Package.Id != firstB.Package.Id || firstA.Index != firstB.Index ) problems.Add( $"{fx.Path}: different first copy" );
			}
		}
		if ( pa.Count != pb.Count || pa.TotalFiles != pb.TotalFiles || pa.DuplicatedPaths != pb.DuplicatedPaths || pa.Unnamed != pb.Unnamed )
			problems.Add( "package index totals" );
		foreach ( var extension in pa.Extensions )
			if ( pa.WithExtension( extension ).Count != pb.WithExtension( extension ).Count ) problems.Add( $"type {extension} count" );

		foreach ( var problem in problems ) Console.WriteLine( $"{game}: FAIL {what}: {problem}" );
		if ( problems.Count == 0 ) Console.WriteLine( $"{game}: {what} identical: {entries} archive entries, {files} package files" );
		return problems.Count;
	}

	static FileLocation FindLocation( FileIndex index, ulong hash ) => index.TryGet( hash, out var location ) ? location : null;

	/// <summary>Reads a few inner files through the reloaded index and checks their magics; exercises the package cache.</summary>
	static int ReadBack( string game, FileIndex files, PackageIndex packages )
	{
		int failures = 0;
		var watch = Stopwatch.StartNew();
		int count = 0;
		foreach ( var (extension, magic) in new[] { ("fmdl", "FMDL"), ("ftex", "FTEX"), ("fv2", "FOV2") } )
		{
			var list = packages.WithExtension( extension );
			for ( int i = 0; i < Math.Min( 50, list.Count ); i++ )
			{
				var file = list[i * (list.Count / Math.Min( 50, list.Count ))];
				var data = packages.Read( file );
				count++;
				if ( data.Length < 4 || System.Text.Encoding.ASCII.GetString( data, 0, 4 ) != magic )
				{
					failures++;
					Console.WriteLine( $"{game}: FAIL read back {file}: bad magic" );
				}
				// The same file again comes from the package cache.
				if ( !packages.ReadMemory( file ).Span.SequenceEqual( data ) ) failures++;
			}
		}
		Console.WriteLine( $"{game}: read back {count} fmdl/ftex/fv2 inner files from the reloaded index in {watch.ElapsedMilliseconds} ms" );

		// Many threads at once over the same packages (the package cache and the shared archive streams).
		var models = packages.WithExtension( "fmdl" );
		int take = Math.Min( 2000, models.Count ), bad = 0;
		watch.Restart();
		Parallel.For( 0, take * 2, new ParallelOptions { MaxDegreeOfParallelism = 12 }, i =>
		{
			var file = models[( i % take ) * ( models.Count / take )];
			var data = packages.Read( file );
			if ( data.Length != file.Size || data.Length < 4 || data[0] != 'F' || data[1] != 'M' || data[2] != 'D' || data[3] != 'L' )
				Interlocked.Increment( ref bad );
		} );
		Console.WriteLine( $"{game}: {take * 2} fmdl reads on 12 threads in {watch.ElapsedMilliseconds} ms, {bad} bad" );
		return failures + bad;
	}

	/// <summary>Damaged or mismatched caches must be refused.</summary>
	static int Damage( string game, byte[] good, string source, List<string> paths, Func<string, Stream> open )
	{
		int failures = 0;
		void Expect( string what, byte[] data, string src, IReadOnlyList<string> list, Func<string, Stream> opener )
		{
			bool ok = IndexCache.TryLoad( data, game, src, list, opener, out var files, out _, out var reason );
			if ( ok )
			{
				failures++;
				files.Dispose();
				Console.WriteLine( $"{game}: FAIL damaged cache accepted: {what}" );
			}
			else Console.WriteLine( $"{game}: refused ({what}): {reason}" );
		}

		var flipped = (byte[])good.Clone();
		flipped[flipped.Length / 2] ^= 0x40;
		Expect( "one byte flipped", flipped, source, paths, open );
		Expect( "truncated", good.AsSpan( 0, good.Length - 100 ).ToArray(), source, paths, open );
		Expect( "other dictionaries", good, source + "x", paths, open );
		var versioned = (byte[])good.Clone();
		versioned[8]++;
		Expect( "other version", versioned, source, paths, open );
		Expect( "archive missing", good, source, paths.Skip( 1 ).ToList(), open );
		var swapped = paths.ToList();
		if ( swapped.Count > 1 )
		{
			(swapped[0], swapped[1]) = (swapped[1], swapped[0]);
			Expect( "archives reordered", good, source, swapped, open );
		}
		// An archive replaced by another file of a different length or table: open the second archive in place of the first.
		if ( paths.Count > 1 )
			Expect( "archive replaced", good, source, paths, p => p == paths[0] ? open( paths[1] ) : open( p ) );
		return failures;
	}

	/// <summary>
	/// A cached entry that no longer matches its header on disk (as if the archive changed without its table changing)
	/// must make the read fail, not return other bytes.
	/// </summary>
	static int StaleEntries( string game, FileIndex files )
	{
		if ( !( files.Archives.FirstOrDefault() is QarArchive source ) ) return 0;
		var copies = source.QarEntries.Select( e => new QarEntry
		{
			Hash = e.Hash, DataOffset = e.DataOffset, StoredSize = e.StoredSize, UncompressedSize = e.UncompressedSize,
			DataHash = (byte[])e.DataHash.Clone(), Encryption = e.Encryption, Key = e.Key,
		} ).ToList();
		int victim = copies.Count / 3; // not one of the 8 sampled entries
		copies[victim].DataHash[0] ^= 1;

		var dir = Environment.GetCommandLineArgs()[1];
		using ( var archive = new QarArchive( File.OpenRead( Path.Combine( dir, source.Name ) ), source.Name, copies, source.Fingerprint ) )
		{
			try
			{
				archive.Read( archive.Entries[victim] );
				Console.WriteLine( $"{game}: FAIL stale entry was read" );
				return 1;
			}
			catch ( InvalidDataException e )
			{
				bool streamed;
				try { archive.OpenRead( archive.Entries[victim] ).Dispose(); streamed = true; }
				catch ( InvalidDataException ) { streamed = false; }
				Console.WriteLine( $"{game}: stale entry refused ({e.Message}); ChangedOnDisk={archive.ChangedOnDisk}; stream refused={!streamed}" );
				return archive.ChangedOnDisk && !streamed ? 0 : 1;
			}
		}
	}

	/// <summary>Streamed reads must equal whole reads: every keyed (layer 2) entry, every 400th other entry, and each read cut short at 1 KB.</summary>
	static int StreamSample( string game, FileIndex files )
	{
		int checkedCount = 0, keyed = 0, bad = 0;
		var watch = Stopwatch.StartNew();
		foreach ( var archive in files.Archives.OfType<IStreamArchive>() )
		{
			var qar = archive as QarArchive;
			for ( int i = 0; i < archive.Entries.Count; i++ )
			{
				var entry = archive.Entries[i];
				bool isKeyed = qar != null ? qar.GetQarEntry( entry ).Encryption != 0 : entry.Extension == "lua" || entry.Extension == "fpk" || entry.Extension == "json";
				if ( !isKeyed && i % 400 != 0 ) continue;
				if ( isKeyed ) keyed++;
				checkedCount++;

				var whole = archive.Read( entry );
				using var stream = archive.OpenRead( entry );
				var copy = new MemoryStream();
				stream.CopyTo( copy );
				var prefix = FileIndex.ReadPrefix( new FileLocation { Archive = archive, Entry = entry }, 1024 );
				if ( !copy.ToArray().AsSpan().SequenceEqual( whole ) || !prefix.AsSpan().SequenceEqual( whole.AsSpan( 0, Math.Min( 1024, whole.Length ) ) ) )
				{
					if ( bad++ < 10 ) Console.WriteLine( $"{game}: FAIL streamed read of {archive.Name}:{entry.Name ?? entry.Hash.ToString( "x16" )} differs" );
				}
			}
		}
		Console.WriteLine( $"{game}: streamed vs whole reads: {checkedCount} entries ({keyed} keyed) in {watch.ElapsedMilliseconds} ms, {bad} differ" );
		return bad;
	}

	static int Stats( string game, FileIndex files, PackageIndex packages )
	{
		int fpk = packages.Packages.Count( p => p.Type == FpkType.Fpk );
		int fpkd = packages.Packages.Count - fpk;
		Console.WriteLine( $"{game}: {packages.Packages.Count} packages ({fpk} fpk, {fpkd} fpkd), {packages.TotalFiles} inner files, "
			+ $"{packages.Count} distinct paths, {packages.DuplicatedPaths} paths in 2+ packages "
			+ $"({packages.TotalFiles - packages.Count} extra copies), {packages.Unnamed} unnamed" );

		foreach ( var extension in new[] { "fmdl", "ftex", "ftexs", "fv2", "frig", "parts", "fox2", "mtar", "gani" } )
		{
			var list = packages.WithExtension( extension );
			int copies = packages.Packages.Sum( p => p.Files.Count( f => f.Extension == extension ) );
			Console.WriteLine( $"{game}:   {extension,-6} {list.Count,6} distinct, {copies,6} with copies" );
		}
		var top = packages.Extensions.Select( e => (e, packages.WithExtension( e ).Count) ).OrderByDescending( x => x.Count ).Take( 20 );
		Console.WriteLine( $"{game}: inner types (distinct): " + string.Join( ", ", top.Select( x => $"{( x.e.Length == 0 ? "?" : x.e )} {x.Count}" ) ) );

		// Unnamed packages (by archive name) - packages whose own path is unknown
		int unnamedPackages = packages.Packages.Count( p => p.Path == null );
		if ( unnamedPackages > 0 ) Console.WriteLine( $"{game}: {unnamedPackages} packages have no known path of their own" );
		return 0;
	}

	/// <summary>Unpacks every package: scan vs FpkFile, stream vs whole read, and duplicate contents.</summary>
	static int Full( string game, FileIndex files, PackageIndex packages, NameDictionary names )
	{
		var watch = Stopwatch.StartNew();
		var problems = new ConcurrentBag<string>();
		var hashes = new ConcurrentDictionary<PackagedFile, ulong>();
		var duplicated = new HashSet<string>( packages.Packages.SelectMany( p => p.Files ).GroupBy( f => f.Path, StringComparer.OrdinalIgnoreCase )
			.Where( g => g.Count() > 1 ).Select( g => g.Key ), StringComparer.OrdinalIgnoreCase );
		long streamed = 0, bytes = 0;

		Parallel.ForEach( packages.Packages, new ParallelOptions { MaxDegreeOfParallelism = 10 }, package =>
		{
			byte[] data;
			try { data = package.Location.Read(); }
			catch ( Exception e ) { problems.Add( $"{package.Label}: read: {e.Message}" ); return; }
			Interlocked.Add( ref bytes, data.Length );

			// Every 20th package (and every layer 2 one) also streamed in full and compared.
			var qar = package.Location.Archive as QarArchive;
			bool layer2 = qar != null && qar.GetQarEntry( package.Location.Entry ).Encryption != 0;
			if ( package.Id % 20 == 0 || layer2 )
			{
				using var stream = ( (IStreamArchive)package.Location.Archive ).OpenRead( package.Location.Entry );
				var copy = new MemoryStream();
				stream.CopyTo( copy );
				if ( !copy.ToArray().AsSpan().SequenceEqual( data ) ) problems.Add( $"{package.Label}: streamed read differs" );
				Interlocked.Increment( ref streamed );
			}

			var fpk = FpkFile.Read( data );
			if ( names != null && game == "gz" ) fpk.ResolveNames( names );
			if ( fpk.Entries.Count != package.Files.Count || fpk.Type != package.Type || !fpk.References.SequenceEqual( package.References )
				|| package.Size != data.Length )
				problems.Add( $"{package.Label}: table differs (size {package.Size} vs {data.Length})" );
			else
			{
				for ( int i = 0; i < fpk.Entries.Count; i++ )
				{
					var entry = fpk.Entries[i];
					var file = package.Files[i];
					string expected = entry.Name ?? BitConverter.ToString( entry.Md5 ).Replace( "-", "" ) + ( entry.StoredName.LastIndexOf( '.' ) is int d && d >= 0 ? entry.StoredName.Substring( d ) : "" );
					if ( expected != file.Path || entry.Extension != file.Extension || entry.Offset != file.Offset || entry.Size != file.Size || (entry.Name != null) != file.Named )
						problems.Add( $"{package.Label}: entry {i} {entry.Name ?? entry.StoredName} vs {file.Path}" );
					if ( duplicated.Contains( file.Path ) ) hashes[file] = Hash( data.AsSpan( file.Offset, file.Size ) );
				}
			}
		} );

		var groups = packages.Packages.SelectMany( p => p.Files ).Where( f => duplicated.Contains( f.Path ) ).GroupBy( f => f.Path, StringComparer.OrdinalIgnoreCase ).ToList();
		int same = 0, different = 0, differentSize = 0;
		var differingTypes = new Dictionary<string, int>();
		var examples = new List<string>();
		foreach ( var group in groups )
		{
			var values = group.Select( f => hashes.TryGetValue( f, out var h ) ? h : 0 ).Distinct().Count();
			if ( values == 1 ) { same++; continue; }
			different++;
			if ( group.Select( f => f.Size ).Distinct().Count() > 1 ) differentSize++;
			var type = group.First().Extension ?? "?";
			differingTypes[type] = differingTypes.TryGetValue( type, out var n ) ? n + 1 : 1;
			if ( examples.Count < 8 ) examples.Add( $"{group.Key} ({group.Count()} copies, {values} versions, first in {group.First().Package.Label})" );
		}

		Console.WriteLine( $"{game}: full check: unpacked {packages.Packages.Count} packages ({bytes / (1024 * 1024)} MiB) in {watch.Elapsed.TotalSeconds:0.0} s; "
			+ $"{streamed} also streamed in full" );
		Console.WriteLine( $"{game}: duplicated paths: {groups.Count}; identical in every copy {same}; differing {different} "
			+ $"({differentSize} with different sizes); differing by type: " + string.Join( ", ", differingTypes.OrderByDescending( x => x.Value ).Select( x => $"{x.Key} {x.Value}" ) ) );
		foreach ( var example in examples ) Console.WriteLine( $"{game}:   differs: {example}" );
		foreach ( var problem in problems.Take( 20 ) ) Console.WriteLine( $"{game}: FAIL full: {problem}" );
		return problems.Count;
	}

	static ulong Hash( ReadOnlySpan<byte> data )
	{
		ulong hash = 14695981039346656037;
		int i = 0;
		for ( ; i + 8 <= data.Length; i += 8 )
		{
			hash ^= BinaryPrimitives.ReadUInt64LittleEndian( data.Slice( i ) );
			hash *= 1099511628211;
			hash ^= hash >> 29;
		}
		for ( ; i < data.Length; i++ )
		{
			hash ^= data[i];
			hash *= 1099511628211;
		}
		return hash ^ (ulong)data.Length;
	}
}
