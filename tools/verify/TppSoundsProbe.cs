using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// TPP_SOUNDS=1 (GAME=tpp): the sounds The Phantom Pain's effects name, as the mount plays them. Indexes the effect sound
/// banks (<see cref="TppSounds.Sources"/>, bank version 88: hierarchies and media tables only), checks how many of each
/// container kind are laid out, then reads every .vfx, collects the Wwise events they post and resolves each one: in no
/// bank, plays nothing (source plugins), or plays wems, every one of which is decoded with the codebooks from
/// mgsvtpp.exe. The events of the effects the soldiers and the UAV play (<c>FoxEngine.Effects.MgsvEffects</c>) must all
/// resolve and decode. Options: TPP_SOUNDS_OUT=dir writes those effects' sounds (.wav/.ogg); TPP_SOUNDS_EVENTS=a,b
/// resolves these events too (names or ids). Names from Assets/dictionary/local/tpp_wwnames.txt when present (debug only).
/// </summary>
public static class TppSoundsProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	/// <summary>The effects the soldiers and the UAV play (MgsvEffects; the mount's class isn't compiled into the tool).</summary>
	static readonly string[] Wired =
	{
		"fx_tpp_mzf00_s0", "fx_tpp_wepgreexp01_s2LG", "fx_tpp_wepsmkbmb01_m2MLG", "fx_tpp_rctirn01L_s0LG", "fx_tpp_mzfasr10m_s0FG",
		"fx_tpp_mzfgrl01_s0LG", "fx_tpp_mchctvflrchf01_s0", "fx_tpp_gunlgt02_s5MG", "fx_tpp_smkmchbrk01_m1LG", "fx_tpp_expgrnd01_s2LG",
		"fx_tpp_expuav01_s2",
	};

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "TPP_SOUNDS" ) != "1" || game != "tpp" ) return 0;
		int failures = 0;
		var watch = Stopwatch.StartNew();

		WwiseCodebooks books = null;
		string exe = Path.Combine( Program.GameDir( game ), VoiceLines.Executable( false ) );
		try
		{
			using var stream = File.OpenRead( exe );
			var blob = WwiseCodebooks.Find( stream, out _ );
			if ( blob != null ) books = new WwiseCodebooks( blob );
		}
		catch ( Exception e ) { Console.WriteLine( $"{game}: tpp sounds: ! can't read {exe}: {e.Message}" ); }
		if ( books == null ) { Console.WriteLine( $"{game}: tpp sounds: ! no codebooks in {exe}" ); failures++; }

		var wwnames = WwiseNames.Empty;
		var namesPath = Path.Combine( Program.ProjectDir, "Assets", WwiseNames.TppLocalPath );
		if ( File.Exists( namesPath ) ) wwnames = WwiseNames.Parse( File.ReadAllText( namesPath ) );

		// Which packages there are, by folder
		var folders = index.Files.Where( f => f.Entry.Extension == "sbp" )
			.GroupBy( f => f.Entry.Name is { } n ? n.Substring( 0, n.LastIndexOf( '/' ) + 1 ) : "(unnamed)" )
			.OrderByDescending( g => g.Count() );
		Console.WriteLine( $"{game}: tpp sounds: sbp folders: {string.Join( ", ", folders.Take( 12 ).Select( g => $"{g.Key} {g.Count()}" ) )}" );

		watch.Restart();
		var sources = TppSounds.Sources( index );
		var library = SoundLibrary.Build( sources );
		Console.WriteLine( $"{game}: tpp sounds: indexed {library.PackageCount} packages in {watch.ElapsedMilliseconds} ms: {library.ObjectCount} objects "
			+ $"({library.SharedCount} in several banks), {library.EventCount} events, {library.WemCount} wems; {library.HierarchyBytes / 1024} KB of hierarchy, "
			+ $"{library.BytesRead / 1024} KB read; {wwnames.Count} optional names" );
		foreach ( var problem in library.Problems.Take( 10 ) ) Console.WriteLine( $"{game}: tpp sounds: ! {problem}" );
		failures += library.Problems.Count;
		var versions = library.Banks.GroupBy( b => b.Version ).Select( g => $"v{g.Key} {g.Count()}" );
		Console.WriteLine( $"{game}: tpp sounds: bank versions {string.Join( ", ", versions )}" );

		int switches = 0, switchesRead = 0, randoms = 0, randomsRead = 0, layers = 0, layersRead = 0;
		foreach ( var bank in library.Banks )
			foreach ( var obj in bank.Objects.Values )
			{
				if ( obj.Type == WwiseBank.SwitchType ) { switches++; if ( bank.TryGetSwitch( obj, out _, out _, out _, out _ ) ) switchesRead++; }
				else if ( obj.Type == WwiseBank.RandomSequenceType ) { randoms++; if ( bank.TryGetPlaylist( obj, out _, out _ ) ) randomsRead++; }
				else if ( obj.Type == WwiseBank.LayerType ) { layers++; bank.Children( obj, out int at ); if ( at >= 0 ) layersRead++; }
			}
		Console.WriteLine( $"{game}: tpp sounds: containers laid out: switch {switchesRead}/{switches}, random/sequence {randomsRead}/{randoms}, layer {layersRead}/{layers}" );

		// Every effect's events
		watch.Restart();
		var packages = PackageScanner.Build( index, null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		var byEvent = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
		int effectsWithSounds = 0;
		foreach ( var f in packages.WithExtension( "vfx" ) )
		{
			var bytes = packages.Read( f );
			if ( bytes.Length < 3 || bytes[0] != 'v' ) continue;
			VfxEffect effect;
			try { effect = VfxEffect.Build( VfxFile.Read( bytes ), VfxCatalog.NameOf( f.Path ) ); }
			catch ( InvalidDataException ) { continue; }
			if ( effect.Sounds.Count == 0 ) continue;
			effectsWithSounds++;
			foreach ( var sound in effect.Sounds )
				if ( sound.Event is { } name )
				{
					if ( !byEvent.TryGetValue( name, out var list ) ) byEvent[name] = list = new List<string>();
					if ( !list.Contains( effect.Name ) ) list.Add( effect.Name );
				}
		}

		var player = new WwiseEventPlayer( library );
		int missing = 0, silent = 0, playing = 0;
		foreach ( var pair in byEvent )
		{
			uint id = WwiseBank.Fnv1Lower( pair.Key );
			if ( !library.HasEvent( id ) ) missing++;
			else if ( player.All( id ).Count == 0 ) silent++;
			else playing++;
		}
		Console.WriteLine( $"{game}: tpp sounds: {effectsWithSounds} effects post {byEvent.Count} distinct events: {playing} play sounds, {silent} play no file, {missing} in no bank ({watch.ElapsedMilliseconds} ms)" );
		foreach ( var pair in byEvent.Where( p => !library.HasEvent( WwiseBank.Fnv1Lower( p.Key ) ) ).Take( 12 ) )
			Console.WriteLine( $"{game}: tpp sounds: note: {pair.Key} (from {pair.Value[0]}{( pair.Value.Count > 1 ? $" and {pair.Value.Count - 1} more" : "" )}) is in no bank" );

		// The wired effects' events, and any asked for, resolved and decoded
		var wanted = new List<(string Event, string From)>();
		foreach ( var pair in byEvent )
			foreach ( var effect in Wired )
				if ( pair.Value.Contains( effect ) ) wanted.Add( (pair.Key, effect) );
		foreach ( var effect in Wired )
			if ( !byEvent.Any( p => p.Value.Contains( effect ) ) ) Console.WriteLine( $"{game}: tpp sounds: {effect}: names no sound" );
		if ( Env( "TPP_SOUNDS_EVENTS" ) is { } extra )
			foreach ( var item in extra.Split( ',' ) ) wanted.Add( (item, "asked") );
		string outDir = Env( "TPP_SOUNDS_OUT" );
		if ( outDir != null ) Directory.CreateDirectory( outDir );
		foreach ( var (name, from) in wanted )
		{
			uint id = uint.TryParse( name, out var n ) ? n : WwiseBank.Fnv1Lower( name );
			bool wiredEvent = from != "asked";
			if ( !library.HasEvent( id ) ) { Console.WriteLine( $"{game}: tpp sounds: {( wiredEvent ? "!" : "note:" )} {name} ({from}): in no bank" ); if ( wiredEvent ) failures++; continue; }
			var all = player.All( id ).Select( p => p.Wem ).Distinct().ToList();
			var once = player.Resolve( id, null, new Random( 1 ) );
			int decoded = 0;
			double seconds = 0;
			var codecs = new HashSet<string>();
			foreach ( var wem in all )
			{
				var bytes = library.ReadWem( wem );
				if ( bytes == null ) { Console.WriteLine( $"{game}: tpp sounds: ! {name}: wem {wem} in no package" ); failures++; continue; }
				var clip = WwiseAudio.Decode( bytes, $"{name}_{wem}", books, 1, out var problem );
				if ( clip == null ) { Console.WriteLine( $"{game}: tpp sounds: ! {name}: wem {wem}: {problem}" ); failures++; continue; }
				decoded++;
				seconds += clip.Seconds;
				var riff = WwiseRiff.Read( bytes );
				codecs.Add( riff.Codec == WwiseRiff.Vorbis ? "vorbis" : riff.Codec == WwiseRiff.ImaAdpcm ? "adpcm" : "pcm" );
				if ( outDir != null ) File.WriteAllBytes( Path.Combine( outDir, $"{name}_{wem}.{( clip.Pcm ? "wav" : "ogg" )}" ), clip.Pcm ? Wav( clip ) : clip.Data );
			}
			if ( wiredEvent && once.Count == 0 ) { Console.WriteLine( $"{game}: tpp sounds: ! {name}: one posting plays nothing" ); failures++; }
			Console.WriteLine( $"{game}: tpp sounds: {name} ({from}, {library.PackageOf( id )}): one posting plays {once.Count}, {all.Count} wems in all, "
				+ $"{decoded} decoded ({string.Join( "/", codecs )}, {seconds:0.0} s)" );
		}

		Console.WriteLine( $"{game}: tpp sounds: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	static byte[] Wav( VoiceClip clip )
	{
		using var ms = new MemoryStream();
		using var w = new BinaryWriter( ms );
		int block = clip.Channels * clip.Bits / 8;
		w.Write( System.Text.Encoding.ASCII.GetBytes( "RIFF" ) ); w.Write( 36 + clip.Data.Length ); w.Write( System.Text.Encoding.ASCII.GetBytes( "WAVEfmt " ) ); w.Write( 16 );
		w.Write( (short)1 ); w.Write( (short)clip.Channels ); w.Write( clip.Rate ); w.Write( clip.Rate * block ); w.Write( (short)block ); w.Write( (short)clip.Bits );
		w.Write( System.Text.Encoding.ASCII.GetBytes( "data" ) ); w.Write( clip.Data.Length ); w.Write( clip.Data );
		w.Flush();
		return ms.ToArray();
	}
}
