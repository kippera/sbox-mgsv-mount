using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The soldiers' spoken lines, from the games' own voice banks (see <see cref="VoiceBank"/>). A language's bank is read
/// and its callout lines decoded on a worker the first time a soldier of that language speaks (about a third of a
/// second; that first callout stays silent), then the 50 MB bank is dropped and only the decoded lines (about 3 MB per
/// language) are kept. Sounds are made from them on first play and cached. The Vorbis codebooks come from the game's
/// executable, read in place. Anything that fails is logged once and leaves the soldiers silent.
/// </summary>
internal static class VoiceLoader
{
	sealed class Pending
	{
		public System.Threading.Tasks.Task<VoiceBank> Task;
		public VoiceBank Bank;
		public bool Failed;
	}

	static readonly Dictionary<(string, VoiceLanguage), Pending> banks = new();
	static readonly Dictionary<string, WwiseCodebooks> codebooks = new();
	static readonly Dictionary<VoiceClip, SoundFile> sounds = new();
	static readonly HashSet<string> warned = new();
	static readonly object gate = new();

	/// <summary>The mount a soldier's voice comes from: his own (TPP, GZ), else TPP's (Survive's soldiers speak TPP's lines).</summary>
	public static FoxMount MountFor( string ident )
	{
		if ( ident != "mgsvgz" ) ident = "mgsvtpp";
		return Sandbox.Mounting.Directory.Get( ident ) as FoxMount;
	}

	/// <summary>The decoded bank of a language, or null while it loads (the load starts here) or when it can't.</summary>
	public static VoiceBank Bank( FoxMount mount, VoiceLanguage language )
	{
		if ( mount is null || !mount.IsMounted || mount.Files is null ) return null;
		var key = (mount.Ident, language);
		Pending pending;
		lock ( gate )
		{
			if ( !banks.TryGetValue( key, out pending ) )
			{
				pending = new Pending();
				banks[key] = pending;
				pending.Task = GameTask.RunInThreadAsync( () => Build( mount, language ) );
			}
		}
		if ( pending.Bank is not null || pending.Failed ) return pending.Bank;
		if ( !pending.Task.IsCompleted ) return null;
		if ( pending.Task.IsFaulted || pending.Task.Result is null )
		{
			pending.Failed = true;
			Warn( $"{mount.LogName}: no {language} soldier voice: {pending.Task.Exception?.InnerException?.Message ?? "the bank isn't there or has no callout lines"}" );
			return null;
		}
		pending.Bank = pending.Task.Result;
		pending.Task = null;
		return pending.Bank;
	}

	static VoiceBank Build( FoxMount mount, VoiceLanguage language )
	{
		var books = Codebooks( mount );
		if ( books is null ) return null;
		if ( !mount.Files.TryGet( VoiceLines.BankPath( language ), out var location ) ) return null;
		var bank = VoiceBank.Build( language, location.Read(), books );
		foreach ( var problem in bank.Problems.Take( 5 ) ) Log.Warning( $"{mount.LogName}: voice {language}: {problem}" );
		Log.Info( $"{mount.LogName}: {language} soldier voice ready: {bank.Resolved} lines resolved, {bank.Bytes / 1024} KB" );
		return bank.Resolved > 0 ? bank : null;
	}

	internal static WwiseCodebooks Codebooks( FoxMount mount )
	{
		lock ( codebooks )
		{
			if ( codebooks.TryGetValue( mount.Ident, out var known ) ) return known;
			WwiseCodebooks books = null;
			var exe = VoiceLines.Executable( mount.GroundZeroes );
			try
			{
				var fs = mount.GameFileSystem;
				if ( fs is not null && fs.FileExists( exe ) )
				{
					using var stream = fs.OpenRead( exe );
					var blob = WwiseCodebooks.Find( stream, out _ );
					if ( blob is not null ) books = new WwiseCodebooks( blob );
				}
			}
			catch ( Exception e )
			{
				Log.Warning( $"{mount.LogName}: couldn't read the Vorbis codebooks from {exe}: {e.Message}" );
			}
			if ( books is null ) Warn( $"{mount.LogName}: soldiers stay silent: no Wwise Vorbis codebook library found in {exe}" );
			codebooks[mount.Ident] = books;
			return books;
		}
	}

	/// <summary>The playable sound of a decoded line (made once, then cached); null if s&amp;box can't load it.</summary>
	public static SoundFile Sound( string ident, VoiceClip clip )
	{
		if ( clip is null ) return null;
		lock ( sounds )
		{
			if ( sounds.TryGetValue( clip, out var known ) ) return known;
			SoundFile file = null;
			try
			{
				string name = $"mgsv/vox/{ident}/{clip.Name}";
				file = clip.Pcm
					? SoundFile.FromPcm( name + ".wav", clip.Data, new SoundFile.PcmOptions { Channels = clip.Channels, Rate = (uint)clip.Rate, Bits = clip.Bits } )
					: SoundFile.FromOgg( name + ".ogg", clip.Data );
			}
			catch ( Exception e )
			{
				Warn( $"MGSV voice: couldn't load line {clip.Name}: {e.Message}" );
			}
			sounds[clip] = file;
			return file;
		}
	}

	static System.Threading.Tasks.Task<List<VoiceClip>> decoyTask;
	static List<VoiceClip> decoyLines;

	/// <summary>
	/// The active decoy's lines (<see cref="VoiceLines.DecoyLabels"/>), or null while they load (the load starts here, on a
	/// worker) or when they can't; an empty list once they have failed.
	/// </summary>
	public static List<VoiceClip> DecoyLines( FoxMount mount )
	{
		if ( mount is null || !mount.IsMounted || mount.Files is null || mount.GroundZeroes ) return null;
		lock ( gate )
		{
			if ( decoyLines is not null ) return decoyLines;
			decoyTask ??= GameTask.RunInThreadAsync( () =>
			{
				var books = Codebooks( mount );
				if ( books is null || !mount.Files.TryGet( VoiceLines.DecoyBank, out var location ) ) return new List<VoiceClip>();
				var problems = new List<string>();
				var clips = VoiceBank.Lines( location.Read(), books, VoiceLines.DecoyEvent, VoiceLines.DecoySpeaker, VoiceLines.DecoyLabels, problems );
				foreach ( var problem in problems.Take( 3 ) ) Log.Warning( $"{mount.LogName}: active decoy voice: {problem}" );
				return clips;
			} );
			if ( !decoyTask.IsCompleted ) return null;
			decoyLines = decoyTask.IsFaulted || decoyTask.Result is null ? new List<VoiceClip>() : decoyTask.Result;
			if ( decoyLines.Count == 0 ) Warn( $"{mount.LogName}: the active decoy stays silent: {decoyTask.Exception?.InnerException?.Message ?? "its lines aren't in " + VoiceLines.DecoyBank}" );
			decoyTask = null;
			return decoyLines;
		}
	}

	static void Warn( string message )
	{
		lock ( warned )
			if ( !warned.Add( message ) ) return;
		Log.Warning( message );
	}
}
