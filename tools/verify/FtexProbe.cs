using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Converts every .ftex of a game to DDS in memory and reports what it found. Enabled with FTEX=1. Options:
///   FTEX_FILTER=text   only textures whose path contains text
///   FTEX_FPK=1         also convert .ftex files found inside fpk/fpkd packages (reads every package: slow)
///   FTEX_PFTXS=1       also read every .pftxs package and convert the textures in it that the archives lack
///   FTEX_OUT=dir       write sample DDS files there (never into the project)
///   FTEX_SAMPLE=n      how many samples per name suffix (default 3 when FTEX_OUT is set), smallest dimension first
///                      above 256 px so the samples stay small
///   FTEX_DUMP=path     convert one texture, print its header and mip table, write it to FTEX_OUT
///   FTEX_MAX=n         leave out levels larger than n pixels (FtexFile.ToDds' size limit)
///   FTEX_TSV=file      write one line per converted texture (name, format, size, mips, flags, side files) to file
///   FTEX_TABLE=1       print a per-suffix table (count, formats, flags)
/// Returns the number of textures that failed to convert.
/// </summary>
public static class FtexProbe
{
	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "FTEX" ) != "1" && Env( "FTEX_DUMP" ) == null ) return 0;
		var outDir = Env( "FTEX_OUT" );
		if ( outDir != null ) Directory.CreateDirectory( outDir );

		if ( Env( "FTEX_DUMP" ) is { } dump ) return Dump( game, index, dump, outDir );

		var filter = Env( "FTEX_FILTER" );
		int samples = int.TryParse( Env( "FTEX_SAMPLE" ), out var s ) ? s : (outDir != null ? 3 : 0);

		var watch = Stopwatch.StartNew();
		var ftexFiles = index.Files.Where( f => f.Entry.Extension == "ftex" && (filter == null || (f.Entry.Name ?? "").IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0) ).ToList();

		var stats = new Stats();
		var sampleQueue = new ConcurrentDictionary<string, ConcurrentBag<(string name, int size, FileLocation file)>>();

		Parallel.ForEach( ftexFiles, new ParallelOptions { MaxDegreeOfParallelism = 8 }, file =>
		{
			var name = file.Entry.Name ?? file.Entry.Hash.ToString( "x16" ) + ".ftex";
			var result = Convert( name, file.Read, FtexLookup.SideFiles( index, file ), stats );
			if ( result != null && samples > 0 )
			{
				var bag = sampleQueue.GetOrAdd( Suffix( name ), _ => new ConcurrentBag<(string, int, FileLocation)>() );
				bag.Add( (name, Math.Min( result.Width, result.Height ), file) );
			}
		} );
		Console.WriteLine( $"{game}: ftex: {ftexFiles.Count} archive textures converted in {watch.Elapsed.TotalSeconds:0.0} s" );

		if ( Env( "FTEX_FPK" ) == "1" ) ConvertPackaged( game, index, names, stats, filter );
		if ( Env( "FTEX_PFTXS" ) == "1" ) ConvertPftxs( game, index, names, stats );

		stats.Print( game, Env( "FTEX_TABLE" ) == "1" );
		if ( Env( "FTEX_TSV" ) is { } tsv ) File.AppendAllLines( tsv, stats.Lines.Select( l => game + "\t" + l ) );

		if ( samples > 0 && outDir != null )
		{
			int written = 0;
			foreach ( var pair in sampleQueue.OrderBy( p => p.Key ) )
			{
				// Prefer textures near 512 px so the PNGs are readable but small; then by name for repeatability
				var chosen = pair.Value.OrderBy( x => x.size >= 256 ? 0 : 1 ).ThenBy( x => Math.Abs( x.size - 512 ) ).ThenBy( x => x.name, StringComparer.Ordinal ).Take( samples );
				foreach ( var item in chosen )
				{
					var ftex = FtexFile.Read( item.file.Read() );
					var dds = ftex.ToDds( FtexLookup.SideFiles( index, item.file ) );
					var target = Path.Combine( outDir, game + "_" + item.name.TrimStart( '/' ).Replace( '/', '_' ) + ".dds" );
					File.WriteAllBytes( target, dds );
					written++;
				}
			}
			Console.WriteLine( $"{game}: ftex: wrote {written} sample DDS files to {outDir}" );
		}

		return stats.Failed;
	}

	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	/// <summary>The name's last "_xxx" part (lower case), e.g. "bsm" for ".../sna0_main0_bsm.ftex"; "-" when there is none.</summary>
	public static string Suffix( string name )
	{
		var file = Path.GetFileName( name );
		int dot = file.IndexOf( '.' );
		if ( dot >= 0 ) file = file.Substring( 0, dot );
		int underscore = file.LastIndexOf( '_' );
		return underscore < 0 || underscore == file.Length - 1 ? "-" : file.Substring( underscore + 1 ).ToLowerInvariant();
	}

	/// <summary>Reads, parses and converts one texture, recording what happened. Returns the parsed file, or null on failure.</summary>
	static FtexFile Convert( string name, Func<byte[]> read, Func<int, byte[]> sideFiles, Stats stats )
	{
		FtexFile ftex = null;
		try
		{
			ftex = FtexFile.Read( read() );
			int missingFiles = 0;
			Func<int, byte[]> counting = n =>
			{
				var bytes = sideFiles( n );
				if ( bytes == null ) Interlocked.Increment( ref missingFiles );
				return bytes;
			};
			int maxSize = int.TryParse( Env( "FTEX_MAX" ), out var m ) ? m : 0;
			var dds = ftex.ToDds( counting, maxSize, out int skipped );
			if ( SboxHeaderProblem( dds, ftex.TextureType ) is { } problem ) throw new InvalidDataException( "s&box would reject the DDS: " + problem );
			stats.Record( name, ftex, dds.Length, skipped, missingFiles );
			return ftex;
		}
		catch ( Exception e )
		{
			stats.Fail( name, ftex, e.Message );
			return null;
		}
	}

	/// <summary>
	/// Repeats the checks s&box's DDS reader (Sandbox.Mounting.TextureLoader, read from its IL) makes before loading:
	/// magic, header sizes, the mip count flag and limit, a supported pixel format, 2D-ness, and enough data for every
	/// level. Returns null when it would load, else why not.
	/// </summary>
	public static string SboxHeaderProblem( byte[] dds, FtexTextureType type )
	{
		uint U( int o ) => BitConverter.ToUInt32( dds, o );
		if ( dds.Length < 128 || U( 0 ) != 0x20534444 || U( 4 ) != 124 || U( 76 ) != 32 ) return "bad header";
		uint flags = U( 8 ), height = U( 12 ), width = U( 16 );
		uint depth = (flags & 0x800000) != 0 ? U( 24 ) : 1;
		uint mips = (flags & 0x20000) != 0 ? U( 28 ) : 1;
		if ( width == 0 || height == 0 || width > 32767 || height > 32767 || mips == 0 ) return "bad size";
		if ( mips > (uint)(System.Numerics.BitOperations.Log2( Math.Max( width, height ) ) + 1) ) return "too many mips";
		uint pf = U( 80 ), four = U( 84 ), bits = U( 88 );
		int offset = 128, unit; bool block;
		if ( (pf & 4) != 0 && four == 0x30315844 )
		{
			offset += 20;
			switch ( U( 128 ) ) { case 41: unit = 4; block = false; break; case 56: unit = 2; block = false; break; default: return "unsupported DXGI " + U( 128 ); }
		}
		else if ( (pf & 4) != 0 )
		{
			switch ( four ) { case 0x31545844: case 0x31495441: unit = 8; block = true; break; case 0x33545844: case 0x35545844: case 0x32495441: unit = 16; block = true; break; default: return "unsupported FourCC"; }
		}
		else if ( (pf & 0x40) != 0 && bits == 32 && U( 92 ) == 0xFF0000 && U( 96 ) == 0xFF00 && U( 100 ) == 0xFF && U( 104 ) == 0xFF000000 ) { unit = 4; block = false; }
		else if ( (pf & 0x20000) != 0 && (pf & 1) == 0 && bits == 8 ) { unit = 1; block = false; }
		else return "unsupported pixel format";
		bool is2D = depth == 1 && (U( 112 ) & 0x200) == 0;
		if ( !is2D && type == FtexTextureType.Texture2D ) return "not 2D";
		long total = offset;
		int faces = (U( 112 ) & 0x200) != 0 ? 6 : 1;
		for ( int i = 0; i < mips; i++ )
		{
			long w = Math.Max( 1, width >> i ), h = Math.Max( 1, height >> i ), d = Math.Max( 1, depth >> i );
			total += (block ? Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 ) * unit : w * h * unit) * d * faces;
		}
		return total == dds.Length ? null : $"data is {dds.Length} bytes, header implies {total}";
	}

	/// <summary>Converts the .ftex files inside every fpk/fpkd; their side files are looked up in the package, then by path.</summary>
	static void ConvertPackaged( string game, FileIndex index, NameDictionary names, Stats stats, string filter )
	{
		var watch = Stopwatch.StartNew();
		var packages = index.Files.Where( f => f.Entry.Extension == "fpk" || f.Entry.Extension == "fpkd" ).ToList();
		int found = 0, withSideFiles = 0;
		var seen = new ConcurrentDictionary<string, bool>( StringComparer.OrdinalIgnoreCase );
		Parallel.ForEach( packages, new ParallelOptions { MaxDegreeOfParallelism = 8 }, package =>
		{
			FpkFile fpk;
			try
			{
				fpk = FpkFile.Read( package.Read() );
				fpk.ResolveNames( names );
			}
			catch
			{
				return;
			}

			var byName = fpk.Entries.Where( e => e.Name != null ).GroupBy( e => e.Name, StringComparer.OrdinalIgnoreCase ).ToDictionary( g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase );
			foreach ( var entry in fpk.Entries )
			{
				if ( entry.Extension != "ftex" ) continue;
				var name = entry.Name ?? entry.StoredName;
				if ( filter != null && name.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
				if ( !seen.TryAdd( name, true ) ) continue; // the same texture is packed into many packages
				Interlocked.Increment( ref found );
				if ( fpk.Entries.Any( e => e.Extension == "ftexs" || (e.Name ?? "").EndsWith( ".ftexs", StringComparison.Ordinal ) ) ) Interlocked.Increment( ref withSideFiles );
				Func<string, byte[]> local = path => byName.TryGetValue( path, out var inner ) ? fpk.ReadData( inner ) : null;
				Convert( "fpk:" + name, () => fpk.ReadData( entry ), FtexLookup.SideFiles( index, name, local ), stats );
			}
		} );
		Console.WriteLine( $"{game}: ftex: {found} distinct textures inside {packages.Count} packages ({withSideFiles} in packages that also hold .ftexs) in {watch.Elapsed.TotalSeconds:0.0} s" );
	}

	/// <summary>
	/// Reads every .pftxs package. Its textures are compared with the archives' own copies; those the archives lack are
	/// converted from the package's side files, then the archives'.
	/// </summary>
	static void ConvertPftxs( string game, FileIndex index, NameDictionary names, Stats stats )
	{
		var watch = Stopwatch.StartNew();
		var packages = index.Files.Where( f => f.Entry.Extension == "pftxs" ).ToList();
		int textures = 0, inArchives = 0, identical = 0, unique = 0, badPackages = 0, sideFiles = 0;
		var seen = new ConcurrentDictionary<string, bool>();
		Parallel.ForEach( packages, new ParallelOptions { MaxDegreeOfParallelism = 8 }, package =>
		{
			PftxsFile pftxs;
			try { pftxs = PftxsFile.Read( package.Read() ); }
			catch ( Exception e )
			{
				Interlocked.Increment( ref badPackages );
				stats.Fail( "pftxs:" + package.Entry.Name, null, e.Message );
				return;
			}

			foreach ( var entry in pftxs.Entries )
			{
				Interlocked.Increment( ref textures );
				Interlocked.Add( ref sideFiles, entry.SideFiles.Count );
				string path = entry.Path != null ? entry.Path + ".ftex" : names.TryGetQarName( entry.Hash, out var named ) ? named : entry.Hash.ToString( "x16" ) + ".ftex";
				FileLocation location;
				bool found = entry.Path != null ? index.TryGet( path, out location ) : index.TryGet( entry.Hash, out location );
				if ( found )
				{
					Interlocked.Increment( ref inArchives );
					if ( location.Read().AsSpan().SequenceEqual( entry.Ftex ) ) Interlocked.Increment( ref identical );
					continue;
				}
				if ( !seen.TryAdd( path, true ) ) continue;
				Interlocked.Increment( ref unique );
				if ( Env( "FTEX_PFTXS_LIST" ) == "1" ) Console.WriteLine( $"{game}: pftxs-only: {path} in {package.Entry.Name}" );
				var fromArchives = entry.Path != null ? FtexLookup.SideFiles( index, path, null ) : null;
				Func<int, byte[]> side = n => entry.SideFiles.TryGetValue( n, out var bytes ) ? bytes
					: fromArchives != null ? fromArchives( n )
					: index.TryGet( FtexLookup.SideFileHash( package.Archive, entry.Hash, n ), out var l ) ? l.Read() : null;
				Convert( "pftxs:" + path, () => entry.Ftex, side, stats );
			}
		} );
		Console.WriteLine( $"{game}: ftex: {packages.Count} pftxs packages ({badPackages} unreadable), {textures} textures with {sideFiles} side files; "
			+ $"{inArchives} also in the archives ({identical} byte-identical .ftex), {unique} distinct ones only in packages (converted above) in {watch.Elapsed.TotalSeconds:0.0} s" );
	}

	static int Dump( string game, FileIndex index, string path, string outDir )
	{
		if ( !index.TryGet( path, out var location ) ) { Console.WriteLine( $"{game}: {path} not found" ); return 0; }
		var ftex = FtexFile.Read( location.Read() );
		Console.WriteLine( $"{game}: {path}: v{ftex.Version:0.00} {ftex.PixelFormat} {ftex.Width}x{ftex.Height}x{ftex.Depth} mips {ftex.MipCount} {ftex.TextureType} "
			+ $"features {ftex.Features} (0x{(uint)ftex.Features:x}) filter {ftex.FilterType} addressing 0x{ftex.AddressingMode:x} ftexs {ftex.FtexsFileCount} highest {ftex.HighestMip}" );
		foreach ( var mip in ftex.Mips )
			Console.WriteLine( $"  face {mip.Face} level {mip.Index,2} file {mip.FileNumber} offset {mip.Offset,9} size {mip.UncompressedSize,9} packed {mip.CompressedSize,9} chunks {mip.ChunkCount,4} expected {ftex.ExpectedLevelSize( mip.Index ),9}" );
		var side = FtexLookup.SideFiles( index, location );
		for ( int n = 1; n <= ftex.FtexsFileCount; n++ )
			Console.WriteLine( $"  .{n}.ftexs: {(side( n ) is { } b ? b.Length + " bytes" : "missing")}" );
		// Every archive entry that shares the texture's path hash (low 48 bits), whatever its type
		foreach ( var other in index.Files.Where( f => (f.Entry.Hash & 0xFFFFFFFFFFFF) == (location.Entry.Hash & 0xFFFFFFFFFFFF) ) )
			Console.WriteLine( $"  same path: {other.Entry.Hash:x16} {other.Entry.Extension ?? "?"} type {other.Entry.Hash >> 52} {other.Entry.Size} bytes in {other.Archive.Name}" );
		var dds = ftex.ToDds( side, out int skipped );
		Console.WriteLine( $"  DDS {dds.Length} bytes, {skipped} levels skipped" );
		if ( outDir != null )
		{
			var target = Path.Combine( outDir, game + "_" + path.TrimStart( '/' ).Replace( '/', '_' ) + ".dds" );
			File.WriteAllBytes( target, dds );
			Console.WriteLine( $"  wrote {target}" );
			// A colour lookup volume as the mount serves it (TextureLibrary.VolumeStrip)
			if ( ftex.TextureType == FtexTextureType.Volume && TextureLibrary.VolumeStrip( dds ) is { } strip )
			{
				File.WriteAllBytes( Path.ChangeExtension( target, ".strip.dds" ), strip );
				Console.WriteLine( $"  wrote the strip {Path.ChangeExtension( target, ".strip.dds" )} ({strip.Length} bytes)" );
			}
		}
		return 0;
	}

	/// <summary>Thread-safe tallies.</summary>
	sealed class Stats
	{
		readonly object gate = new object();
		readonly Dictionary<string, int> counts = new Dictionary<string, int>();
		readonly Dictionary<string, Dictionary<string, int>> bySuffix = new Dictionary<string, Dictionary<string, int>>();
		readonly List<string> errors = new List<string>();
		readonly Dictionary<string, int> errorKinds = new Dictionary<string, int>();
		public int Converted, Failed, PartialMissing;
		public readonly List<string> Lines = new List<string>();
		long ddsBytes;

		void Count( string key, int n = 1 ) { counts.TryGetValue( key, out var c ); counts[key] = c + n; }

		void CountSuffix( string suffix, string key )
		{
			if ( !bySuffix.TryGetValue( suffix, out var map ) ) bySuffix[suffix] = map = new Dictionary<string, int>();
			map.TryGetValue( key, out var c );
			map[key] = c + 1;
		}

		public void Record( string name, FtexFile ftex, int ddsLength, int skipped, int missingFiles )
		{
			lock ( gate )
			{
				Converted++;
				ddsBytes += ddsLength;
				Lines.Add( $"{name}\t{ftex.PixelFormat}\t{ftex.Width}\t{ftex.Height}\t{ftex.Depth}\t{ftex.MipCount}\t{ftex.TextureType}\t0x{(uint)ftex.Features:x}\t{ftex.FtexsFileCount}\t{skipped}\t{ftex.AddressingMode:x}" );
				Count( "format " + ftex.PixelFormat );
				Count( "type " + ftex.TextureType );
				Count( $"version {ftex.Version:0.00}" );
				Count( $"features 0x{(uint)ftex.Features:x}" );
				Count( $"filter {ftex.FilterType}" );
				Count( $"addressing 0x{ftex.AddressingMode:x}" );
				Count( $"ftexs files {ftex.FtexsFileCount}" );
				Count( $"mips {ftex.MipCount}" );
				if ( ftex.Mips.Any( x => x.FileNumber == 0 ) ) Count( "layout: some levels inside the .ftex" );
				if ( ftex.Mips.Any( x => x.ChunkCount == 0 ) ) Count( "layout: some levels stored raw (no chunk table)" );
				if ( ftex.Mips.GroupBy( x => x.FileNumber ).Any( g => g.Key > 1 && g.Count() > ftex.FaceCount ) ) Count( "layout: a side file above .1 holds several levels" );
				if ( ftex.HighestMip != ftex.FtexsFileCount - 1 ) Count( "highest-mip byte != ftexs count - 1" );
				int maxSide = Math.Max( ftex.Width, ftex.Height );
				Count( $"size max {maxSide}" );
				if ( ftex.Width != ftex.Height ) Count( "non-square" );
				if ( (ftex.Width & (ftex.Width - 1)) != 0 || (ftex.Height & (ftex.Height - 1)) != 0 ) Count( "non-power-of-two" );
				int fullChain = 1 + (int)Math.Floor( Math.Log( maxSide, 2 ) );
				Count( ftex.MipCount == fullChain ? "mip chain full (to 1x1)" : ftex.MipCount < fullChain ? "mip chain partial" : "mip chain longer than full" );
				if ( skipped > 0 && missingFiles == 0 ) Count( $"levels left out for FTEX_MAX {skipped}" );
				if ( skipped > 0 && missingFiles > 0 ) { PartialMissing++; Count( $"skipped top levels {skipped}" ); if ( errors.Count < 40 ) errors.Add( $"{name}: converted without its {skipped} largest level(s): .ftexs missing" ); }
				if ( missingFiles > 0 ) Count( "textures with a missing .ftexs" );

				var suffix = Suffix( name );
				CountSuffix( suffix, "n" );
				CountSuffix( suffix, ftex.PixelFormat.ToString() );
				CountSuffix( suffix, ftex.IsSrgb ? "srgb" : "linear" );
				if ( ftex.IsNormalMap ) CountSuffix( suffix, "normalflag" );
				if ( ftex.TextureType != FtexTextureType.Texture2D ) CountSuffix( suffix, ftex.TextureType.ToString() );
			}
		}

		public void Fail( string name, FtexFile ftex, string message )
		{
			lock ( gate )
			{
				Failed++;
				var kind = ftex == null ? "parse" : ftex.PixelFormat + ": " + System.Text.RegularExpressions.Regex.Replace( message, @"\d+", "#" );
				errorKinds.TryGetValue( kind, out var c );
				errorKinds[kind] = c + 1;
				if ( errors.Count < 40 ) errors.Add( $"{name}: {message}" );
			}
		}

		public void Print( string game, bool table )
		{
			Console.WriteLine( $"{game}: ftex: {Converted} converted, {Failed} failed, {PartialMissing} converted without their largest levels; DDS total {ddsBytes / (1024 * 1024)} MiB" );
			foreach ( var group in counts.GroupBy( c => c.Key.Substring( 0, c.Key.LastIndexOf( ' ' ) < 0 ? c.Key.Length : c.Key.LastIndexOf( ' ' ) ) ) )
				Console.WriteLine( $"{game}: ftex:   " + string.Join( ", ", group.OrderBy( x => x.Key, StringComparer.Ordinal ).Select( x => $"{x.Key} = {x.Value}" ) ) );
			foreach ( var kind in errorKinds.OrderByDescending( x => x.Value ) ) Console.WriteLine( $"{game}: ftex: failure kind x{kind.Value}: {kind.Key}" );
			foreach ( var error in errors ) Console.WriteLine( $"{game}: ftex: ! {error}" );

			if ( !table ) return;
			Console.WriteLine( $"{game}: ftex: suffix table (suffix: count | formats | srgb/linear | flags)" );
			foreach ( var pair in bySuffix.OrderByDescending( p => p.Value["n"] ) )
			{
				var map = pair.Value;
				string Part( Func<string, bool> pick ) => string.Join( " ", map.Where( x => pick( x.Key ) ).OrderByDescending( x => x.Value ).Select( x => $"{x.Key}:{x.Value}" ) );
				Console.WriteLine( $"{game}: ftex:   {pair.Key,-12} {map["n"],6} | {Part( k => Enum.TryParse<FtexPixelFormat>( k, out _ ) )} | {Part( k => k == "srgb" || k == "linear" )} | {Part( k => k == "normalflag" || k == "Cube" || k == "Volume" )}" );
			}
		}
	}
}
