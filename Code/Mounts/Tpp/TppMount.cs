using FoxEngine.Formats;

namespace FoxEngine.Mounts.Tpp;

/// <summary>
/// Metal Gear Solid V: The Phantom Pain. Indexes the game's QAR archives in the game's priority order, reading the
/// vanilla backups of archives SnakeBite has modded. Stage 0: files are indexed and counted; nothing is registered yet.
/// </summary>
public sealed class TppMount : BaseGameMount
{
	public override string Ident => "mgsvtpp";
	public override string Title => "Metal Gear Solid V: The Phantom Pain";

	const long AppId = 287700;
	public override long? SteamAppId => AppId;

	BaseFileSystem fileSystem;

	/// <summary>Every file the mount can see, by archive hash and (when the dictionary knows it) by path.</summary>
	internal FileIndex Files { get; private set; }

	internal NameDictionary Names { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		fileSystem = context.GetFileSystem( AppId );
		IsInstalled = fileSystem is not null && fileSystem.FileExists( "master/chunk1.dat" );
	}

	protected override void Shutdown()
	{
		Files?.Dispose();
		Files = null;
		Names = null;
	}

	protected override Task Mount( MountContext context )
	{
		Shutdown();
		var timer = System.Diagnostics.Stopwatch.StartNew();

		Names = Dictionaries.Load();

		var paths = GameLayout.TppArchives( fileSystem.FileExists, Subfolders, out var notes );
		foreach ( var note in notes ) Log.Info( $"MGSV TPP mount: {note}" );

		// s&box indexes mounts on first use, off the main thread, so open the archives one after another here
		// (its docs ask Mount not to wait on other engine work). Highest priority first.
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

		Log.Info( $"MGSV TPP mount: {Files.Archives.Count}/{paths.Count} archives, {Files.Count} files, {Files.Named.Count} named, "
			+ $"{Files.Shadowed} hidden by patches; {Names.QarNameCount} dictionary names; {timer.ElapsedMilliseconds} ms" );

		IsMounted = Files.Count > 0;
		return Task.CompletedTask;
	}

	IEnumerable<string> Subfolders( string folder )
	{
		if ( !fileSystem.DirectoryExists( folder ) ) return Enumerable.Empty<string>();
		return fileSystem.FindDirectory( folder ).Select( x => System.IO.Path.GetFileName( x.TrimEnd( '/', '\\' ) ) ).ToList();
	}
}
