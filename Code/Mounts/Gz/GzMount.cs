using FoxEngine.Formats;

namespace FoxEngine.Mounts.Gz;

/// <summary>
/// Metal Gear Solid V: Ground Zeroes. Indexes the game's g0s archives (data_00.g0s is a video and is skipped).
/// Stage 0: files are indexed and counted; nothing is registered yet.
/// </summary>
public sealed class GzMount : BaseGameMount
{
	public override string Ident => "mgsvgz";
	public override string Title => "Metal Gear Solid V: Ground Zeroes";

	const long AppId = 311340;
	public override long? SteamAppId => AppId;

	BaseFileSystem fileSystem;

	/// <summary>Every file the mount can see, by archive hash and (when the dictionary knows it) by path.</summary>
	internal FileIndex Files { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		fileSystem = context.GetFileSystem( AppId );
		IsInstalled = fileSystem is not null && fileSystem.FileExists( "data_01.g0s" );
	}

	protected override void Shutdown()
	{
		Files?.Dispose();
		Files = null;
	}

	protected override Task Mount( MountContext context )
	{
		Shutdown();
		var timer = System.Diagnostics.Stopwatch.StartNew();

		// Ground Zeroes hashes paths differently from The Phantom Pain, so the archive names its own entries from the lines
		var lines = Dictionaries.Lines( GameLayout.QarDictionary );
		lines.AddRange( Dictionaries.Lines( GameLayout.GzsDictionary ) );

		Files = new FileIndex();
		foreach ( var path in GameLayout.GzArchives( fileSystem.FileExists ) )
		{
			try
			{
				var stream = fileSystem.OpenRead( path );
				if ( !G0sArchive.IsG0s( stream ) )
				{
					stream.Dispose();
					continue;
				}

				var archive = new G0sArchive( stream, path );
				archive.ApplyNames( lines );
				Files.Add( archive );
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"MGSV GZ mount: couldn't open {path}" );
			}
		}

		Log.Info( $"MGSV GZ mount: {Files.Archives.Count} archives, {Files.Count} files, {Files.Named.Count} named; "
			+ $"{lines.Count} dictionary lines; {timer.ElapsedMilliseconds} ms" );

		IsMounted = Files.Count > 0;
		return Task.CompletedTask;
	}
}
