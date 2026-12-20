using FoxEngine.Formats;

namespace FoxEngine.Mounts.Survive;

/// <summary>
/// Metal Gear Survive, Konami's 2018 Fox Engine game built on The Phantom Pain's data. Indexes the game's QAR archives
/// (SQAR version 2) in the game's priority order and lists every file inside the game's packages. Its own assets live
/// under /Assets/ssd; many of The Phantom Pain's, under /Assets/tpp, ship again unchanged. Both are saved
/// to s&amp;box's cache and reopened from there while the archives stay the same (see <see cref="MountIndex"/>).
/// Every model and texture is then registered (see <see cref="FoxMount"/>).
/// </summary>
public sealed class SurviveMount : FoxMount
{
	public override string Ident => "mgsurvive";
	public override string Title => "Metal Gear Survive";

	const long AppId = 543900;
	public override long? SteamAppId => AppId;

	internal override string LogName => "MG Survive mount";

	protected override bool UsesFormVariations => true;

	internal override FoxGame Game => FoxGame.Survive;

	/// <summary>The Phantom Pain's Steam app: when it is installed its mount lists the props both games share.</summary>
	const long TppAppId = 287700;
	bool tppInstalled;

	BaseFileSystem fileSystem;

	/// <summary>The game install folder, read-only (the creature sounds read the executable's Vorbis codebooks from it).</summary>
	internal override BaseFileSystem GameFileSystem => fileSystem;

	readonly object namesGate = new();
	NameDictionary names;



	/// <summary>
	/// The path dictionaries. A mount reopened from its saved index doesn't need them, so they are loaded on first use
	/// (about 0.1 s for the 64k QAR names, which already include about 10k of Survive's /Assets/ssd paths).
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
		tppInstalled = context.IsAppInstalled( TppAppId );
		IsInstalled = fileSystem is not null && fileSystem.FileExists( "master/chunk1.dat" );
	}

	protected override void Shutdown()
	{
		if ( Files is not null && (Files.ChangedOnDisk || (Packages?.ChangedOnDisk ?? false)) )
		{
			Log.Warning( "MG Survive mount: the game's archives changed while mounted; the saved index is dropped and rebuilt next time" );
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

		var paths = GameLayout.SurviveArchives( fileSystem.FileExists, Subfolders );
		string source = Dictionaries.Fingerprint( GameLayout.QarDictionary, GameLayout.FpkDictionary );

		if ( MountIndex.TryLoad( Ident, source, paths, fileSystem, out var files, out var packages, out var reason, out var stamp ) )
		{
			Files = files;
			Packages = packages;
			IndexStamp = stamp;
			Log.Info( $"MG Survive mount: reopened from the saved index in {timer.ElapsedMilliseconds} ms: {Files.Archives.Count} archives, "
				+ $"{Files.Count} files, {Files.Named.Count} named, {Files.Shadowed} hidden by patches; {Packages.Packages.Count} packages, "
				+ $"{Packages.TotalFiles} files inside ({Packages.Count} distinct paths)" );
		}
		else
		{
			Log.Info( $"MG Survive mount: indexing the archives ({reason})" );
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
				Log.Warning( e, $"MG Survive mount: couldn't open {path}" );
			}
		}
		long archivesMs = timer.ElapsedMilliseconds;

		// Survive's packages store real paths, like The Phantom Pain's, so no dictionary is needed for their files.
		Packages = PackageScanner.Build( Files, null, out var errors );
		foreach ( var error in errors.Take( 20 ) ) Log.Warning( $"MG Survive mount: package skipped: {error}" );
		long packagesMs = timer.ElapsedMilliseconds - archivesMs;

		// An archive that failed to open would make the saved list differ from the layout every time; don't save then.
		string stamp = null;
		long saved = Files.Archives.Count == paths.Count ? MountIndex.Save( Ident, source, Files, Packages, out stamp ) : -1;
		IndexStamp = stamp;

		Log.Info( $"MG Survive mount: indexed in {timer.ElapsedMilliseconds} ms (archives {archivesMs} ms, packages {packagesMs} ms"
			+ ( saved >= 0 ? $", {saved / 1024} KB saved" : ", not saved" ) + $"): {Files.Archives.Count}/{paths.Count} archives, "
			+ $"{Files.Count} files, {Files.Named.Count} named, {Files.Shadowed} hidden by patches; {Packages.Packages.Count} packages "
			+ $"({errors.Count} skipped), {Packages.TotalFiles} files inside ({Packages.Count} distinct paths); "
			+ $"{Names.QarNameCount} dictionary names" );
	}

	protected override bool ListedByAnotherMount( string gamePath ) => tppInstalled && PropCatalog.IsSharedWithTpp( gamePath );

	/// <summary>The Phantom Pain's animals and people Survive ships again (built from /Assets/tpp/ bodies): The Phantom Pain's mount lists them.</summary>
	protected override bool CharacterListedByAnotherMount( CharacterRecipe recipe ) => tppInstalled && CharacterCatalog.IsSharedWithTpp( recipe );

	IEnumerable<string> Subfolders( string folder )
	{
		if ( !fileSystem.DirectoryExists( folder ) ) return Enumerable.Empty<string>();
		return fileSystem.FindDirectory( folder ).Select( x => System.IO.Path.GetFileName( x.TrimEnd( '/', '\\' ) ) ).ToList();
	}
}
