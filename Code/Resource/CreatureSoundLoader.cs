using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// Metal Gear Survive's creature sounds, from the game's own banks (see <see cref="SoundLibrary"/>), for
/// <see cref="Npc.CreatureSounds"/>:
/// <list type="bullet">
/// <item>the sound events of each character's baked clips, remembered when its model is built (<see cref="Remember"/>);</item>
/// <item>the banks, indexed on a worker the first time a creature makes a sound (about 50 ms: only the banks' tables and
/// hierarchies, about 4 MB, are read; the audio stays in the archives), with the game's anim event registrations
/// (setup.lua, SoundTppSoldier.lua) and the Vorbis codebooks from mgv.exe (read in place);</item>
/// <item>each wem decoded on a worker the first time it is wanted (PCM and IMA ADPCM to PCM folded to mono, Vorbis to
/// Ogg), kept decoded; a creature's wems are decoded ahead when it first appears (<see cref="Prepare"/>), so few of its
/// first sounds are missed;</item>
/// <item>the playable SoundFile made on the main thread on first play and cached.</item>
/// </list>
/// Anything that fails is logged once and leaves the creature silent. Event names (optional, debug output only) come from
/// a local list embedded at build time when present.
/// </summary>
internal static class CreatureSoundLoader
{
	/// <summary>The sound events of one baked clip: its length and whether it loops (as baked) and its events by frame.</summary>
	internal sealed class ClipTrack
	{
		public int Frames;
		public float FrameRate;
		public bool Looping;
		public ClipSoundEvent[] Events;
		public float Duration => FrameRate > 0 ? Frames / FrameRate : 0;
	}

	/// <summary>One game's banks, once indexed.</summary>
	internal sealed class Bank
	{
		/// <summary>The mounted archives it reads from: a remount disposes them, and the bank is built again.</summary>
		public FileIndex Files;
		/// <summary>Its decoded wems (null: can't be decoded) and those decoding (under <see cref="gate"/>).</summary>
		public readonly Dictionary<uint, VoiceClip> Clips = new();
		public readonly HashSet<uint> Decoding = new();
		public SoundLibrary Library;
		public WwiseEventPlayer Player;
		public WwiseCodebooks Books;
		public AnimEventMap Setup, Soldier;
		public WwiseNames Names;
	}

	static readonly Dictionary<string, Dictionary<string, ClipTrack>> tracks = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, System.Threading.Tasks.Task<Bank>> loading = new();
	static readonly Dictionary<string, Bank> banks = new();
	static readonly Queue<(FoxMount Mount, Bank Bank, uint Wem)> queue = new();
	static readonly Dictionary<VoiceClip, SoundFile> sounds = new();
	static readonly HashSet<string> warned = new();
	static readonly object gate = new();
	static int workers;

	/// <summary>Workers decoding at once (each takes wems off the queue until it is empty).</summary>
	const int MaxWorkers = 2;

	/// <summary>Remembers the sound events of a model's clips (<see cref="CharacterLoader"/>), by its path, per clip name.</summary>
	internal static void Remember( string path, IReadOnlyList<AnimationClip> clips )
	{
		if ( string.IsNullOrEmpty( path ) || clips is null ) return;
		var byName = new Dictionary<string, ClipTrack>( StringComparer.OrdinalIgnoreCase );
		foreach ( var clip in clips )
		{
			if ( clip is null || clip.Sounds is not { Count: > 0 } || string.IsNullOrEmpty( clip.Name ) ) continue;
			byName[clip.Name.Trim().ToLowerInvariant()] = new ClipTrack
			{
				Frames = Math.Max( clip.FrameCount, 1 ), FrameRate = clip.FrameRate > 0 ? clip.FrameRate : 60, Looping = clip.Looping,
				Events = clip.Sounds.ToArray(),
			};
		}
		lock ( tracks ) tracks[path] = byName;
	}

	/// <summary>A model's clips with sound events, by name; null when it has none (or wasn't built here).</summary>
	internal static Dictionary<string, ClipTrack> TracksOf( Model model )
	{
		if ( model is null ) return null;
		lock ( tracks )
		{
			if ( model.ResourcePath is { Length: > 0 } path && tracks.TryGetValue( path, out var found ) ) return found;
			if ( model.Name is { Length: > 0 } name && tracks.TryGetValue( name, out found ) ) return found;
		}
		return null;
	}

	/// <summary>The mount a model belongs to ("mount://mgsurvive/..."), or null.</summary>
	internal static FoxMount MountOf( Model model )
	{
		var path = model?.ResourcePath ?? model?.Name ?? "";
		const string prefix = "mount://";
		if ( !path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) return null;
		int slash = path.IndexOf( '/', prefix.Length );
		if ( slash < 0 ) return null;
		return Sandbox.Mounting.Directory.Get( path.Substring( prefix.Length, slash - prefix.Length ) ) as FoxMount;
	}

	/// <summary>The game's indexed banks, or null while they load (the load starts here) or when they can't.</summary>
	internal static Bank BankFor( FoxMount mount )
	{
		if ( mount is null || !mount.IsMounted || mount.Files is null || mount.Game != FoxGame.Survive ) return null;
		lock ( gate )
		{
			// Built for this mounting's archives (a remount disposes the old ones; the bank is built again)
			var files = mount.Files;
			if ( banks.TryGetValue( mount.Ident, out var ready ) )
			{
				if ( ready.Files == files ) return ready.Library is null ? null : ready;
				banks.Remove( mount.Ident );
			}
			if ( !loading.TryGetValue( mount.Ident, out var task ) )
			{
				loading[mount.Ident] = GameTask.RunInThreadAsync( () => Build( mount, files ) );
				return null;
			}
			if ( !task.IsCompleted ) return null;
			loading.Remove( mount.Ident );
			Bank bank = task.IsFaulted ? null : task.Result;
			if ( bank is not null && bank.Files != files ) return null; // Built before a remount: build again next time
			if ( bank is null ) Warn( $"{mount.LogName}: creatures stay silent: {task.Exception?.InnerException?.Message ?? "no sound banks"}" );
			// A failed build is remembered for these archives (an empty bank), so it isn't tried every frame
			banks[mount.Ident] = bank ?? new Bank { Files = files };
			return bank;
		}
	}

	static Bank Build( FoxMount mount, FileIndex files )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var library = SoundLibrary.Build( SurviveSounds.Sources( files ) );
		foreach ( var problem in library.Problems.Take( 5 ) ) Log.Warning( $"{mount.LogName}: sound banks: {problem}" );
		if ( library.EventCount == 0 ) return null;
		var motions = mount.Motions;
		var bank = new Bank
		{
			Files = files,
			Library = library,
			Player = new WwiseEventPlayer( library ),
			Books = Codebooks( mount ),
			Setup = motions.AnimEvents,
			Soldier = AnimEventMap.ParseSoldier( Text( mount, AnimEventMap.SoldierPath ) ),
			Names = Dictionaries.Optional( WwiseNames.LocalPath ) is { } list ? WwiseNames.Parse( list ) : WwiseNames.Empty,
		};
		Log.Info( $"{mount.LogName}: creature sounds ready in {timer.ElapsedMilliseconds} ms: {library.PackageCount} sound banks, {library.EventCount} events, "
			+ $"{library.WemCount} sounds indexed ({library.HierarchyBytes / 1024} KB of tables kept){( bank.Names.Count > 0 ? $", {bank.Names.Count} event names" : "" )}" );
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

	static WwiseCodebooks Codebooks( FoxMount mount )
	{
		try
		{
			var fs = mount.GameFileSystem;
			if ( fs is not null && fs.FileExists( SurviveSounds.Executable ) )
			{
				using var stream = fs.OpenRead( SurviveSounds.Executable );
				var blob = WwiseCodebooks.Find( stream, out _ );
				if ( blob is not null ) return new WwiseCodebooks( blob );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"{mount.LogName}: couldn't read the Vorbis codebooks from {SurviveSounds.Executable}: {e.Message}" );
		}
		Warn( $"{mount.LogName}: Vorbis creature sounds stay silent: no Wwise codebook library found in {SurviveSounds.Executable}" );
		return null;
	}

	/// <summary>A decoded wem, or null while it decodes (the decode starts here) or when it can't.</summary>
	internal static VoiceClip Clip( FoxMount mount, Bank bank, uint wem )
	{
		lock ( gate )
		{
			if ( bank.Clips.TryGetValue( wem, out var clip ) ) return clip;
			Enqueue( mount, bank, wem );
			return null;
		}
	}

	/// <summary>Starts decoding every wem these events can play (a creature's whole repertoire), without waiting.</summary>
	internal static void Prepare( FoxMount mount, Bank bank, IEnumerable<uint> events )
	{
		var wems = new HashSet<uint>();
		foreach ( var ev in events )
			foreach ( var play in bank.Player.All( ev ) ) wems.Add( play.Wem );
		lock ( gate )
			foreach ( var wem in wems )
				if ( !bank.Clips.ContainsKey( wem ) ) Enqueue( mount, bank, wem );
	}

	/// <summary>Queues a decode (under <see cref="gate"/>) and starts a worker when fewer than <see cref="MaxWorkers"/> run.</summary>
	static void Enqueue( FoxMount mount, Bank bank, uint wem )
	{
		if ( !bank.Decoding.Add( wem ) ) return;
		queue.Enqueue( (mount, bank, wem) );
		if ( workers >= MaxWorkers ) return;
		workers++;
		_ = GameTask.RunInThreadAsync( Work );
	}

	static void Work()
	{
		while ( true )
		{
			(FoxMount Mount, Bank Bank, uint Wem) key;
			lock ( gate )
			{
				if ( queue.Count == 0 ) { workers--; return; }
				key = queue.Dequeue();
			}
			var (mount, bank) = (key.Mount, key.Bank);
			// A bank from before a remount (its archives disposed) is dropped, not read
			if ( mount.Files != bank.Files )
			{
				lock ( gate ) bank.Decoding.Remove( key.Wem );
				continue;
			}
			VoiceClip clip = null;
			try
			{
				var bytes = bank.Library.ReadWem( key.Wem );
				if ( bytes is not null )
				{
					// Mono: every creature sound is a 3D one-shot, placed at a bone
					clip = WwiseAudio.Decode( bytes, $"{key.Wem}", bank.Books, 1, out var problem );
					if ( clip is null ) Warn( $"{mount.LogName}: creature sound {key.Wem} can't be decoded: {problem}" );
				}
			}
			catch ( ObjectDisposedException ) when ( mount.Files != bank.Files )
			{
				// Remounted while it decoded: the new bank decodes it again
			}
			catch ( Exception e )
			{
				Warn( $"{mount.LogName}: creature sound {key.Wem}: {e.Message}" );
			}
			lock ( gate )
			{
				bank.Clips[key.Wem] = clip;
				bank.Decoding.Remove( key.Wem );
			}
		}
	}

	/// <summary>The playable sound of a decoded wem (made once on the main thread, then cached); null if s&amp;box can't load it.</summary>
	internal static SoundFile Sound( string ident, VoiceClip clip )
	{
		if ( clip is null ) return null;
		lock ( sounds )
		{
			if ( sounds.TryGetValue( clip, out var known ) ) return known;
			SoundFile file = null;
			try
			{
				string name = $"mgsv/sfx/{ident}/{clip.Name}";
				file = clip.Pcm
					? SoundFile.FromPcm( name + ".wav", clip.Data, new SoundFile.PcmOptions { Channels = clip.Channels, Rate = (uint)clip.Rate, Bits = clip.Bits } )
					: SoundFile.FromOgg( name + ".ogg", clip.Data );
			}
			catch ( Exception e )
			{
				Warn( $"MG Survive creature sound {clip.Name}: couldn't load it: {e.Message}" );
			}
			sounds[clip] = file;
			return file;
		}
	}

	static void Warn( string message )
	{
		lock ( warned )
			if ( !warned.Add( message ) ) return;
		Log.Warning( message );
	}
}
