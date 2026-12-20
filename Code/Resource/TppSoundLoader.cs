using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's sound banks (<see cref="TppSounds"/>: 84 packages, bank version 88) for its effects and its soldiers'
/// animations (with TPP's anim event registrations, setup.lua and SoundTppSoldier.lua), indexed on a worker the
/// first time one is wanted (about 60 ms: only the banks' tables and hierarchies, about 4.5 MB, are read), with
/// the Vorbis codebooks from mgsvtpp.exe (<see cref="VoiceLoader.Codebooks"/>). Its sounds decode and load through
/// <see cref="CreatureSoundLoader"/>'s queue and cache (the same <see cref="CreatureSoundLoader.Bank"/> shape, built
/// here; that loader itself only builds Survive's). Built again after a remount; a failed build leaves TPP effects silent.
/// </summary>
internal static class TppSoundLoader
{
	static System.Threading.Tasks.Task<CreatureSoundLoader.Bank> loading;
	static CreatureSoundLoader.Bank ready;
	static readonly object gate = new();
	static bool warned;

	/// <summary>The indexed banks, or null while they load (the load starts here) or when they can't.</summary>
	internal static CreatureSoundLoader.Bank BankFor( FoxMount mount )
	{
		if ( mount is null || !mount.IsMounted || mount.Files is null || mount.Game != FoxGame.Tpp ) return null;
		lock ( gate )
		{
			var files = mount.Files;
			if ( ready is not null )
			{
				if ( ready.Files == files ) return ready.Library is null ? null : ready;
				ready = null;
			}
			if ( loading is null )
			{
				loading = GameTask.RunInThreadAsync( () => Build( mount, files ) );
				return null;
			}
			if ( !loading.IsCompleted ) return null;
			var task = loading;
			loading = null;
			var bank = task.IsFaulted ? null : task.Result;
			if ( bank is not null && bank.Files != files ) return null; // Built before a remount: build again next time
			if ( bank is null && !warned )
			{
				warned = true;
				Log.Warning( $"{mount.LogName}: TPP effect and soldier sounds stay silent: {task.Exception?.InnerException?.Message ?? "no sound banks"}" );
			}
			// A failed build is remembered for these archives (an empty bank), so it isn't tried every frame
			ready = bank ?? new CreatureSoundLoader.Bank { Files = files };
			return bank;
		}
	}

	static CreatureSoundLoader.Bank Build( FoxMount mount, FileIndex files )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var library = SoundLibrary.Build( TppSounds.Sources( files ) );
		foreach ( var problem in library.Problems.Take( 5 ) ) Log.Warning( $"{mount.LogName}: TPP sound banks: {problem}" );
		if ( library.EventCount == 0 ) return null;
		var bank = new CreatureSoundLoader.Bank
		{
			Files = files,
			Library = library,
			Player = new WwiseEventPlayer( library ),
			Books = VoiceLoader.Codebooks( mount ),
			Setup = AnimEventMap.Parse( Text( mount, TppSounds.SetupPath ) ),
			Soldier = AnimEventMap.ParseSoldier( Text( mount, TppSounds.SoldierPath ) ),
			Names = Dictionaries.Optional( WwiseNames.TppLocalPath ) is { } list ? WwiseNames.Parse( list ) : WwiseNames.Empty,
		};
		Log.Info( $"{mount.LogName}: TPP sound banks ready in {timer.ElapsedMilliseconds} ms: {library.PackageCount} sound banks, {library.EventCount} events, "
			+ $"{library.WemCount} sounds indexed ({library.HierarchyBytes / 1024} KB of tables kept)" );
		return bank;
	}

	static string Text( FoxMount mount, string path )
	{
		try
		{
			if ( mount.Packages is { } packages && packages.TryGet( path, out var packaged ) ) return System.Text.Encoding.UTF8.GetString( packages.Read( packaged ) );
			return mount.Files.TryGet( path, out var location ) ? System.Text.Encoding.UTF8.GetString( location.Read() ) : null;
		}
		catch ( Exception e ) when ( e is System.IO.InvalidDataException || e is System.IO.IOException )
		{
			return null;
		}
	}
}
