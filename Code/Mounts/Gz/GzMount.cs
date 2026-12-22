using FoxEngine.Formats;

namespace FoxEngine.Mounts.Gz;

/// <summary>
/// Metal Gear Solid V: Ground Zeroes. Indexes the game's g0s archives (data_00.g0s is a video and is skipped) and lists
/// every file inside its packages. Both are saved to s&amp;box's cache and reopened from there while the archives stay
/// the same (see <see cref="MountIndex"/>). Every model and texture is then registered (see <see cref="FoxMount"/>).
/// </summary>
public sealed class GzMount : FoxMount
{
	public override string Ident => "mgsvgz";
	public override string Title => "Metal Gear Solid V: Ground Zeroes";

	const long AppId = 311340;
	public override long? SteamAppId => AppId;

	internal override string LogName => "MGSV GZ mount";

	internal override FoxGame Game => FoxGame.Gz;

	BaseFileSystem fileSystem;

	/// <summary>The game install folder, read-only (the voice pipeline reads the executable's Vorbis codebooks from it).</summary>
	internal override BaseFileSystem GameFileSystem => fileSystem;



	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		fileSystem = context.GetFileSystem( AppId );
		IsInstalled = fileSystem is not null && fileSystem.FileExists( "data_01.g0s" );
	}

	protected override void Shutdown()
	{
		if ( Packages?.ChangedOnDisk ?? false )
		{
			Log.Warning( "MGSV GZ mount: the game's packages changed while mounted; the saved index is dropped and rebuilt next time" );
			MountIndex.Forget( Ident );
		}

		ClearResources();
		Files?.Dispose();
		Files = null;
		Packages = null;
	}

	protected override Task Mount( MountContext context )
	{
		Shutdown();
		PreparePhantomPain();
		var timer = System.Diagnostics.Stopwatch.StartNew();

		var paths = GameLayout.GzArchives( fileSystem.FileExists ).Where( IsArchive ).ToList();
		string source = Dictionaries.Fingerprint( GameLayout.QarDictionary, GameLayout.GzsDictionary, GameLayout.FpkDictionary );

		if ( MountIndex.TryLoad( Ident, source, paths, fileSystem, out var files, out var packages, out var reason, out var stamp ) )
		{
			Files = files;
			Packages = packages;
			IndexStamp = stamp;
			Log.Info( $"MGSV GZ mount: reopened from the saved index in {timer.ElapsedMilliseconds} ms: {Files.Archives.Count} archives, "
				+ $"{Files.Count} files, {Files.Named.Count} named; {Packages.Packages.Count} packages, {Packages.TotalFiles} files inside "
				+ $"({Packages.Count} distinct paths, {Packages.Unnamed} unnamed)" );
		}
		else
		{
			Log.Info( $"MGSV GZ mount: indexing the archives ({reason})" );
			BuildIndex( paths, source, timer );
		}

		RegisterResources( context );
		Dictionaries.Release();
		IsMounted = Files.Count > 0;
		return Task.CompletedTask;
	}

	/// <summary>Opens the archives, names their entries, reads every package's tables and saves the result.</summary>
	void BuildIndex( List<string> paths, string source, System.Diagnostics.Stopwatch timer )
	{
		// Ground Zeroes hashes paths differently from The Phantom Pain, so the archive names its own entries from the lines
		var lines = Dictionaries.Lines( GameLayout.QarDictionary );
		lines.AddRange( Dictionaries.Lines( GameLayout.GzsDictionary ) );

		Files = new FileIndex();
		foreach ( var path in paths )
		{
			try
			{
				var archive = new G0sArchive( fileSystem.OpenRead( path ), path );
				archive.ApplyNames( lines );
				Files.Add( archive );
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"MGSV GZ mount: couldn't open {path}" );
			}
		}
		long archivesMs = timer.ElapsedMilliseconds;

		// Some Ground Zeroes packages keep only the MD5 of a file's path; the FPK dictionary names most of them.
		Packages = PackageScanner.Build( Files, Dictionaries.LoadFpkNames(), out var errors );
		foreach ( var error in errors.Take( 20 ) ) Log.Warning( $"MGSV GZ mount: package skipped: {error}" );
		long packagesMs = timer.ElapsedMilliseconds - archivesMs;

		string stamp = null;
		long saved = Files.Archives.Count == paths.Count ? MountIndex.Save( Ident, source, Files, Packages, out stamp ) : -1;
		IndexStamp = stamp;

		Log.Info( $"MGSV GZ mount: indexed in {timer.ElapsedMilliseconds} ms (archives {archivesMs} ms, packages {packagesMs} ms"
			+ ( saved >= 0 ? $", {saved / 1024} KB saved" : ", not saved" ) + $"): {Files.Archives.Count} archives, {Files.Count} files, "
			+ $"{Files.Named.Count} named; {Packages.Packages.Count} packages ({errors.Count} skipped), {Packages.TotalFiles} files inside "
			+ $"({Packages.Count} distinct paths, {Packages.Unnamed} unnamed); {lines.Count} dictionary lines" );
	}

	/// <summary>
	/// The Phantom Pain's index first, when it is installed and enabled: these guns borrow its guns' numbers, and what
	/// breaks, the muzzle flashes and the blasts are its effects. s&amp;box indexes a mount when something of it is first
	/// asked for, so without this they were missing until the spawn menu's games had been opened. Asked for from within a
	/// mount, the index is built before the call returns.
	/// </summary>
	void PreparePhantomPain()
	{
		if ( Sandbox.Mounting.Directory.Get( "mgsvtpp" ) is { IsInstalled: true, IsMounted: true } tpp
			&& tpp.PrepareAsync() is { IsCompletedSuccessfully: true, Result: true } ) return;
		Log.Warning( "MGSV GZ mount: The Phantom Pain isn't mounted: Ground Zeroes' guns are props, and nothing has particle effects" );
	}

	/// <summary>True for a real g0s archive (data_00.g0s is a video).</summary>
	bool IsArchive( string path )
	{
		try
		{
			using var stream = fileSystem.OpenRead( path );
			return G0sArchive.IsG0s( stream );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"MGSV GZ mount: couldn't open {path}" );
			return false;
		}
	}
}
