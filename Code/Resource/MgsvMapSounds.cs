using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// Plays the sounds of a level's doors and switches (<see cref="MapSounds"/>) from the banks of the game the level is
/// from. Ground Zeroes' (<see cref="TppSounds.Sources"/> finds them too: 37 packages) are indexed here on a worker the
/// first time they are wanted; decoding goes through <see cref="CreatureSoundLoader"/>'s queue and cache. This machine only.
/// </summary>
internal static class MgsvMapSounds
{
	static System.Threading.Tasks.Task<CreatureSoundLoader.Bank> loading;
	static CreatureSoundLoader.Bank ready;
	static readonly object gate = new();

	/// <summary>The sounds of an event that go on until it is told to end.</summary>
	internal sealed class Held
	{
		readonly List<(SoundHandle Handle, float Round, RealTimeSince Since)> handles = new();
		bool over;

		/// <summary><paramref name="round"/>: seconds of one go of a sound that is let finish the go it is in (the gate's bell); 0 for one that just fades.</summary>
		internal void Add( SoundHandle handle, float round )
		{
			// One that starts late may come after the end
			if ( over ) handle.Stop( 0.1f );
			else handles.Add( (handle, round, 0) );
		}

		public void Stop()
		{
			over = true;
			foreach ( var (handle, round, since) in handles )
				if ( handle.IsValid() ) handle.Stop( round > 0f ? MathF.Max( round - since % round, 0.2f ) : 0.4f );
			handles.Clear();
		}
	}

	/// <summary>The indexed banks, or null while they load (the load starts here) or when they can't.</summary>
	internal static CreatureSoundLoader.Bank BankFor( FoxMount mount )
	{
		if ( mount is null || !mount.IsMounted || mount.Files is null ) return null;
		if ( mount.Game == FoxGame.Survive ) return CreatureSoundLoader.BankFor( mount );
		if ( !mount.GroundZeroes ) return TppSoundLoader.BankFor( mount );
		lock ( gate )
		{
			var files = mount.Files;
			if ( ready?.Files == files ) return ready.Library is null ? null : ready;
			ready = null;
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
			if ( bank is null ) Log.Warning( $"{mount.LogName}: doors and switches stay silent: {task.Exception?.InnerException?.Message ?? "no sound banks"}" );
			// A failed build is remembered for these archives, so it isn't tried every frame
			ready = bank ?? new CreatureSoundLoader.Bank { Files = files };
			return bank;
		}
	}

	static CreatureSoundLoader.Bank Build( FoxMount mount, FileIndex files )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var library = SoundLibrary.Build( TppSounds.Sources( files ) );
		foreach ( var problem in library.Problems.Take( 5 ) ) Log.Warning( $"{mount.LogName}: sound banks: {problem}" );
		if ( library.EventCount == 0 ) return null;
		Log.Info( $"{mount.LogName}: sound banks ready in {timer.ElapsedMilliseconds} ms: {library.PackageCount} sound banks, {library.EventCount} events" );
		return new CreatureSoundLoader.Bank
		{
			Files = files, Library = library, Player = new WwiseEventPlayer( library ), Books = VoiceLoader.Codebooks( mount ), Names = WwiseNames.Empty,
		};
	}

	static FoxMount MountOf( string ident ) => string.IsNullOrEmpty( ident ) || Application.IsDedicatedServer ? null : Sandbox.Mounting.Directory.Get( ident ) as FoxMount;

	/// <summary>The mount whose level a scene has; null without one.</summary>
	internal static string GameOf( Scene scene ) => scene.GetAllComponents<MgsvMapEnvironment>().FirstOrDefault()?.Mount;

	/// <summary>Starts decoding these events' sounds, so the first isn't missed; false while the banks still load (call again).</summary>
	internal static bool Prepare( string ident, IEnumerable<string> events )
	{
		if ( MountOf( ident ) is not { IsMounted: true } mount ) return true;
		if ( BankFor( mount ) is not { } bank ) return ready is not null && ready.Library is null;
		CreatureSoundLoader.Prepare( mount, bank, events.Select( WwiseBank.Fnv1Lower ).Distinct().ToArray() );
		return true;
	}

	/// <summary>
	/// Plays an event at a point, heard as far as <paramref name="metres"/>; through walls as well when <paramref name="muffled"/>
	/// is off. What it leaves going on is returned, to be stopped; null when nothing is.
	/// </summary>
	internal static Held Play( string ident, string name, Vector3 position, float metres, bool muffled = true )
	{
		float volume = Math.Clamp( MgsvEffects.Volume, 0f, 1f );
		if ( volume <= 0f || MountOf( ident ) is not { } mount || BankFor( mount ) is not { } bank ) return null;
		uint id = WwiseBank.Fnv1Lower( name );
		List<WwisePlay> plays;
		HashSet<uint> endless;
		try
		{
			plays = bank.Player.Resolve( id, null, new Random( Game.Random.Int( 0, int.MaxValue - 1 ) ) );
			endless = MapSounds.Endless( bank.Library, id, plays );
		}
		catch ( Exception ) { return null; }
		Held held = null;
		foreach ( var play in plays )
		{
			if ( CreatureSoundLoader.Clip( mount, bank, play.Wem ) is not { } clip ) continue;
			var envelope = MapSounds.Envelope( bank.Library, id, play.Sound );
			bool loops = endless.Contains( play.Sound );
			var file = loops ? WwiseLoop.Looped( mount.Ident, clip ) : CreatureSoundLoader.Sound( mount.Ident, clip );
			if ( file is null ) continue;
			// One the event itself ends later needs nobody to stop it
			if ( loops && !( envelope?.StopAt >= 0f ) ) held ??= new();
			var keeper = loops ? held : null;
			float round = loops && clip.Pcm && !MapSounds.Repeats( bank.Library, play.Sound ) ? clip.Data.Length / (float)Math.Max( clip.Rate * clip.Channels * clip.Bits / 8, 1 ) : 0f;
			MgsvSoundEnvelopes.Post( () =>
			{
				var handle = Sound.PlayFile( file, volume, 1f );
				if ( handle is null || !handle.IsValid() ) return null;
				handle.Position = position;
				handle.OcclusionEnabled = muffled;
				handle.Distance = metres * SoldierSettings.Metre;
				handle.MinDistance = MathF.Max( metres * 0.05f, 1f ) * SoldierSettings.Metre;
				return handle;
			}, envelope, volume, handle => keeper?.Add( handle, round ) );
		}
		return held;
	}
}
