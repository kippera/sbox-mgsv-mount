using FoxEngine.Formats;

namespace FoxEngine.Mounts.Tpp;

/// <summary>
/// Metal Gear Solid V: The Phantom Pain. Indexes the game's QAR archives in the game's priority order, reading the
/// vanilla backups of archives SnakeBite has modded, and lists every file inside the game's packages. Both are saved
/// to s&amp;box's cache and reopened from there while the archives stay the same (see <see cref="MountIndex"/>).
/// Every model and texture is then registered (see <see cref="FoxMount"/>).
/// </summary>
public sealed class TppMount : FoxMount
{
	public override string Ident => "mgsvtpp";
	public override string Title => "Metal Gear Solid V: The Phantom Pain";

	const long AppId = 287700;
	public override long? SteamAppId => AppId;

	internal override string LogName => "MGSV TPP mount";

	protected override bool UsesFormVariations => true;

	BaseFileSystem fileSystem;

	/// <summary>The game install folder, read-only (the voice pipeline reads the executable's Vorbis codebooks from it).</summary>
	internal override BaseFileSystem GameFileSystem => fileSystem;
	readonly object namesGate = new();
	NameDictionary names;



	/// <summary>
	/// The path dictionaries. A mount reopened from its saved index doesn't need them, so they are loaded on first use
	/// (about 0.1 s for the 64k QAR names).
	/// </summary>
	internal NameDictionary Names
	{
		get
		{
			lock ( namesGate )
				return names ??= Dictionaries.Load();
		}
	}

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		fileSystem = context.GetFileSystem( AppId );
		IsInstalled = fileSystem is not null && fileSystem.FileExists( "master/chunk1.dat" );
	}

	protected override void Shutdown()
	{
		if ( Files is not null && (Files.ChangedOnDisk || (Packages?.ChangedOnDisk ?? false)) )
		{
			Log.Warning( "MGSV TPP mount: the game's archives changed while mounted; the saved index is dropped and rebuilt next time" );
			MountIndex.Forget( Ident );
		}

		ClearResources();
		Files?.Dispose();
		Files = null;
		Packages = null;
		lock ( namesGate )
			names = null;
	}

	protected override Task Mount( MountContext context )
	{
		Shutdown();
		var timer = System.Diagnostics.Stopwatch.StartNew();

		var paths = GameLayout.TppArchives( fileSystem.FileExists, Subfolders, out var notes );
		foreach ( var note in notes ) Log.Info( $"MGSV TPP mount: {note}" );
		string source = Dictionaries.Fingerprint( GameLayout.QarDictionary, GameLayout.FpkDictionary );

		if ( MountIndex.TryLoad( Ident, source, paths, fileSystem, out var files, out var packages, out var reason, out var stamp ) )
		{
			Files = files;
			Packages = packages;
			IndexStamp = stamp;
			Log.Info( $"MGSV TPP mount: reopened from the saved index in {timer.ElapsedMilliseconds} ms: {Files.Archives.Count} archives, "
				+ $"{Files.Count} files, {Files.Named.Count} named, {Files.Shadowed} hidden by patches; {Packages.Packages.Count} packages, "
				+ $"{Packages.TotalFiles} files inside ({Packages.Count} distinct paths)" );
		}
		else
		{
			Log.Info( $"MGSV TPP mount: indexing the archives ({reason})" );
			BuildIndex( paths, source, timer );
		}

		RegisterResources( context );
		Dictionaries.Release();
		IsMounted = Files.Count > 0;
		return Task.CompletedTask;
	}

	/// <summary>
	/// Reads every archive's entry headers and every package's tables, then saves the result. s&amp;box indexes mounts on
	/// first use, maybe off the main thread, and asks Mount not to wait on other engine work, so this runs one archive
	/// and one package after another. Highest priority first.
	/// </summary>
	void BuildIndex( List<string> paths, string source, System.Diagnostics.Stopwatch timer )
	{
		Files = new FileIndex();
		foreach ( var path in paths )
		{
			try
			{
				var archive = new QarArchive( fileSystem.OpenRead( path ), path );
				GameLayout.NameTppEntries( archive, Names );
				Files.Add( archive );
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"MGSV TPP mount: couldn't open {path}" );
			}
		}
		long archivesMs = timer.ElapsedMilliseconds;

		// Phantom Pain packages store real paths, so no dictionary is needed for their files.
		Packages = PackageScanner.Build( Files, null, out var errors );
		foreach ( var error in errors.Take( 20 ) ) Log.Warning( $"MGSV TPP mount: package skipped: {error}" );
		long packagesMs = timer.ElapsedMilliseconds - archivesMs;

		// An archive that failed to open would make the saved list differ from the layout every time; don't save then.
		string stamp = null;
		long saved = Files.Archives.Count == paths.Count ? MountIndex.Save( Ident, source, Files, Packages, out stamp ) : -1;
		IndexStamp = stamp;

		Log.Info( $"MGSV TPP mount: indexed in {timer.ElapsedMilliseconds} ms (archives {archivesMs} ms, packages {packagesMs} ms"
			+ ( saved >= 0 ? $", {saved / 1024} KB saved" : ", not saved" ) + $"): {Files.Archives.Count}/{paths.Count} archives, "
			+ $"{Files.Count} files, {Files.Named.Count} named, {Files.Shadowed} hidden by patches; {Packages.Packages.Count} packages "
			+ $"({errors.Count} skipped), {Packages.TotalFiles} files inside ({Packages.Count} distinct paths); "
			+ $"{Names.QarNameCount} dictionary names" );
	}

	IEnumerable<string> Subfolders( string folder )
	{
		if ( !fileSystem.DirectoryExists( folder ) ) return Enumerable.Empty<string>();
		return fileSystem.FindDirectory( folder ).Select( x => System.IO.Path.GetFileName( x.TrimEnd( '/', '\\' ) ) ).ToList();
	}
}
