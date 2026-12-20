using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// SOUNDS=1 (GAME=survive): the creature sound pipeline as the mount runs it. Finds the Vorbis codebooks in mgv.exe (read
/// only), indexes the sound packages (<see cref="SurviveSounds.Sources"/>: hierarchies and media tables only, read a slice
/// at a time), checks that reading a slice in place gives the same bytes as reading the whole file, then for every clip of
/// every Survive motion set reads the clip's motion events, resolves each sound event to its Wwise event (anim events
/// through setup.lua), follows every event to every wem it can play and decodes each (PCM, IMA ADPCM, Vorbis to Ogg).
/// Reports counts per set and every failure. Options:
///   SOUNDS_OUT=dir     write each decoded wem once (.wav for PCM, .ogg for Vorbis), named by event (name when known)
///   SOUNDS_TREE=a,b    print the container tree of these events (ids or names); SOUNDS_TREE_DEPTH=n stops expanding switch
///                      cases below depth n, SOUNDS_TREE_CASES=n after n cases per switch
///   SOUNDS_ALL=1       also decode every wem of every indexed package (codec census)
///   SOUNDS_CLIPS=1     list every clip's sound events
/// Names come from Assets/dictionary/local/survive_wwnames.txt when present (debug output only). Wems no package has and
/// wems that fail to decode are failures; events no bank has (the game's data posts two) and events that play nothing
/// (source plugins only) are notes.
/// </summary>
public static class SoundsProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "SOUNDS" ) != "1" || game != "survive" ) return 0;
		int failures = 0;
		var watch = Stopwatch.StartNew();

		WwiseCodebooks books = null;
		string exe = Path.Combine( Program.GameDir( game ), SurviveSounds.Executable );
		try
		{
			using var stream = File.OpenRead( exe );
			var blob = WwiseCodebooks.Find( stream, out long offset );
			if ( blob != null ) books = new WwiseCodebooks( blob );
			Console.WriteLine( $"{game}: sounds: codebooks {( books == null ? "NOT FOUND" : $"at {offset}" )} in {SurviveSounds.Executable} ({watch.ElapsedMilliseconds} ms)" );
		}
		catch ( Exception e ) { Console.WriteLine( $"{game}: sounds: ! can't read {exe}: {e.Message}" ); }
		if ( books == null ) failures++;

		var wwnames = WwiseNames.Empty;
		var namesPath = Path.Combine( Program.ProjectDir, "Assets", WwiseNames.LocalPath );
		if ( File.Exists( namesPath ) ) wwnames = WwiseNames.Parse( File.ReadAllText( namesPath ) );
		Console.WriteLine( $"{game}: sounds: {wwnames.Count} optional Wwise names{( wwnames.Count == 0 ? " (no local list)" : "" )}" );

		watch.Restart();
		var sources = SurviveSounds.Sources( index );
		var library = SoundLibrary.Build( sources );
		Console.WriteLine( $"{game}: sounds: indexed {library.PackageCount} of {index.Files.Count( f => f.Entry.Extension == "sbp" )} packages in {watch.ElapsedMilliseconds} ms: "
			+ $"{library.ObjectCount} objects ({library.SharedCount} split across banks), {library.EventCount} events, {library.WemCount} wems; hierarchies {library.HierarchyBytes / 1024} KB held, {library.BytesRead / 1024} KB read" );
		foreach ( var problem in library.Problems.Take( 20 ) ) Console.WriteLine( $"{game}: sounds: ! {problem}" );
		failures += library.Problems.Count;

		failures += CheckRanges( game, index );

		// Every container's layout found (its child list placed by what follows it)
		int switchCount = 0, switchesRead = 0, randoms = 0, randomsRead = 0, layers = 0, layersRead = 0;
		foreach ( var bank in library.Banks )
			foreach ( var obj in bank.Objects.Values )
			{
				if ( obj.Type == WwiseBank.SwitchType ) { switchCount++; if ( bank.TryGetSwitch( obj, out _, out _, out _, out _ ) ) switchesRead++; }
				else if ( obj.Type == WwiseBank.RandomSequenceType ) { randoms++; if ( bank.TryGetPlaylist( obj, out _, out _ ) ) randomsRead++; }
				else if ( obj.Type == WwiseBank.LayerType ) { layers++; bank.Children( obj, out int at ); if ( at >= 0 ) layersRead++; }
			}
		Console.WriteLine( $"{game}: sounds: containers laid out: switch {switchesRead}/{switchCount}, random/sequence {randomsRead}/{randoms}, layer {layersRead}/{layers}" );

		var player = new WwiseEventPlayer( library );
		if ( Env( "SOUNDS_TREE" ) is { } trees )
			foreach ( var item in trees.Split( ',' ) )
			{
				uint id = uint.TryParse( item, out var n ) ? n : WwiseBank.Fnv1Lower( item );
				Tree( game, library, wwnames, id );
			}

		// The clips the mount bakes for Survive's creatures, and the sound events in them
		var packages = PackageScanner.Build( index, null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		var map = AnimEventMap.Parse( Text( index, packages, AnimEventMap.SetupPath ) );
		Console.WriteLine( $"{game}: sounds: anim events: {map.Count} registered ({( map.FromGame ? "from " + AnimEventMap.SetupPath : "built-in list: setup.lua not read" )})" );
		if ( !map.FromGame ) failures++;
		var soldierMap = AnimEventMap.ParseSoldier( Text( index, packages, AnimEventMap.SoldierPath ) );
		Console.WriteLine( $"{game}: sounds: soldier anim events: {soldierMap.Count} ({( soldierMap.FromGame ? "from " + AnimEventMap.SoldierPath : "built-in list: SoundTppSoldier.lua not read" )})" );
		if ( !soldierMap.FromGame ) failures++;

		var archives = new Dictionary<string, MtarFile>( StringComparer.OrdinalIgnoreCase );
		var decoded = new Dictionary<uint, VoiceClip>();
		var decodeProblems = new Dictionary<uint, string>();
		string outDir = Env( "SOUNDS_OUT" );
		bool listClips = Env( "SOUNDS_CLIPS" ) == "1";
		int clipCount = 0, clipsWithSounds = 0, postings = 0, animPostings = 0, dropped = 0;
		var allEvents = new HashSet<uint>();
		var missingEvents = new Dictionary<uint, string>();
		var silentEvents = new HashSet<uint>();
		var missingWems = new HashSet<uint>();
		var codecs = new Dictionary<string, int>();
		double seconds = 0;
		long pcmBytes = 0;
		watch.Restart();

		foreach ( var set in MotionCatalog.SetsFor( FoxGame.Survive ) )
		{
			if ( !set.Name.StartsWith( "ssd_", StringComparison.Ordinal ) ) continue;
			int setEvents = 0, setPostings = 0, setWems = 0;
			var setIds = new HashSet<uint>();
			bool soldierLike = SurviveSounds.IsSoldierLike( set.Name );
			foreach ( var reference in MotionCatalog.Resolve( set ) )
			{
				if ( !archives.TryGetValue( reference.Mtar, out var mtar ) )
				{
					var bytes = Read( index, packages, reference.Mtar );
					try { mtar = bytes == null ? null : MtarFile.Read( bytes ); }
					catch ( InvalidDataException e ) { Console.WriteLine( $"{game}: sounds: ! {reference.Mtar}: {e.Message}" ); }
					archives[reference.Mtar] = mtar;
				}
				if ( mtar == null ) { Console.WriteLine( $"{game}: sounds: ! {set.Name} {reference.Role}: no {reference.Mtar}" ); failures++; continue; }
				int clipIndex = mtar.IndexOf( reference.ClipKey( false ), false );
				if ( clipIndex < 0 ) { Console.WriteLine( $"{game}: sounds: ! {set.Name} {reference.Role}: clip not found" ); failures++; continue; }
				clipCount++;
				var raw = mtar.IsCompact ? MotionEvents.Sounds( MotionEvents.Read( mtar.Data, mtar.Entries[clipIndex].EventsOffset ), map ) : new List<ClipSoundEvent>();
				int frames = mtar.ReadClip( clipIndex ).FrameCount;
				if ( reference.IsRange ) frames = Math.Min( reference.RangeEnd, frames ) - reference.RangeStart;
				var fitted = MotionEvents.Fit( raw, frames, reference.RangeStart, reference.RangeEnd, reference.HeldFrame >= 0 );
				int inRange = reference.IsRange ? raw.Count( e => e.Frame >= reference.RangeStart && e.Frame < reference.RangeEnd ) : raw.Count;
				dropped += reference.HeldFrame >= 0 ? 0 : inRange - fitted.Count;
				if ( fitted.Count > 0 ) clipsWithSounds++;
				foreach ( var sound in fitted )
				{
					postings++;
					setPostings++;
					if ( sound.AnimEvent != null ) animPostings++;
					uint id = SurviveSounds.EventFor( sound, map, soldierLike ? soldierMap : null, library.HasEvent );
					var switches = SurviveSounds.SwitchesFor( set.Name, null, SurviveSounds.IsFast( reference.Role ) );
					if ( listClips )
						Console.WriteLine( $"{game}: sounds:   {set.Name} {reference.Role} f{sound.Frame} {( sound.AnimEvent != null ? sound.AnimEvent + " -> " : "" )}{wwnames.Show( id )} @{sound.Locator:x12}" );
					if ( id == 0 || !library.HasEvent( id ) )
					{
						uint key = id != 0 ? id : sound.WwiseEvent != 0 ? sound.WwiseEvent : WwiseBank.Fnv1Lower( sound.AnimEvent ?? "" );
						missingEvents[key] = $"{set.Name} {reference.Role} f{sound.Frame}{( sound.AnimEvent != null ? " " + sound.AnimEvent : "" )}";
						continue;
					}
					allEvents.Add( id );
					if ( !setIds.Add( id ) ) continue;
					setEvents++;
					// What this creature would actually play, then everything the event could play
					if ( player.Resolve( id, switches, new Random( 1 ) ).Count == 0 && player.All( id ).Count > 0 )
						Console.WriteLine( $"{game}: sounds: note: {set.Name}: {wwnames.Show( id )} plays nothing with its switches (only other cases)" );
					var plays = player.All( id );
					if ( plays.Count == 0 ) { silentEvents.Add( id ); continue; }
					foreach ( var play in plays.Select( p => p.Wem ).Distinct() )
					{
						setWems++;
						if ( decoded.ContainsKey( play ) || decodeProblems.ContainsKey( play ) ) continue;
						var wem = library.ReadWem( play );
						if ( wem == null ) { missingWems.Add( play ); decodeProblems[play] = "no package has it"; continue; }
						var clip = WwiseAudio.Decode( wem, $"{wwnames.Show( id )}_{play}", books, 1, out var problem );
						if ( clip == null ) { decodeProblems[play] = $"{wwnames.Show( id )}: {problem}"; continue; }
						decoded[play] = clip;
						var riff = WwiseRiff.Read( wem );
						string codec = riff.Codec == WwiseRiff.Vorbis ? "vorbis" : riff.Codec == WwiseRiff.ImaAdpcm ? "adpcm" : "pcm";
						codecs[codec + "/" + riff.Channels + "ch"] = codecs.TryGetValue( codec + "/" + riff.Channels + "ch", out int c ) ? c + 1 : 1;
						seconds += clip.Seconds;
						pcmBytes += clip.Pcm ? clip.Data.Length : 0;
						if ( outDir != null ) Write( outDir, $"{Safe( set.Name )}_{Safe( wwnames.Show( id ) )}_{play}", clip );
					}
				}
			}
			Console.WriteLine( $"{game}: sounds: {set.Name,-16} {setPostings,4} postings, {setEvents,3} distinct events, {setWems,4} wems reachable" );
		}

		int failedDecodes = decodeProblems.Count - missingWems.Count;
		Console.WriteLine( $"{game}: sounds: {clipCount} clips, {clipsWithSounds} with sound events; {postings} postings ({animPostings} anim events), {dropped} past a clip's end dropped" );
		Console.WriteLine( $"{game}: sounds: {allEvents.Count} distinct events resolved, {missingEvents.Count} in no bank, {silentEvents.Count} play no file" );
		Console.WriteLine( $"{game}: sounds: {decoded.Count} wems decoded ({string.Join( ", ", codecs.OrderByDescending( c => c.Value ).Select( c => $"{c.Key} {c.Value}" ) )}), "
			+ $"{seconds:0} s of audio, {pcmBytes / 1024} KB PCM; {missingWems.Count} wems in no package, {failedDecodes} failed ({watch.ElapsedMilliseconds} ms)" );
		// The game's own data posts a few events no bank holds (the Shell's walk): noted, as the game itself plays nothing there
		foreach ( var miss in missingEvents.Take( 20 ) ) Console.WriteLine( $"{game}: sounds: note: event {wwnames.Show( miss.Key )} is in no bank ({miss.Value})" );
		foreach ( var silent in silentEvents.Take( 20 ) ) Console.WriteLine( $"{game}: sounds: note: {wwnames.Show( silent )} plays no file (source plugins or nothing)" );
		foreach ( var problem in decodeProblems.Take( 20 ) ) Console.WriteLine( $"{game}: sounds: ! wem {problem.Key}: {problem.Value}" );
		failures += decodeProblems.Count;

		if ( Env( "SOUNDS_ALL" ) == "1" ) failures += Census( game, library, books );
		Console.WriteLine( $"{game}: sounds: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	/// <summary>Reading a slice in place must match the same bytes of the whole file (a few packages, several offsets).</summary>
	static int CheckRanges( string game, FileIndex index )
	{
		int failures = 0, checks = 0;
		foreach ( var file in index.InPriorityOrder.Where( f => f.Entry.Extension == "sbp" && f.Entry.Size > 0 && f.Entry.Size < 12_000_000 ).Take( 6 ) )
		{
			var all = file.Read();
			var random = new Random( (int)file.Entry.Hash );
			for ( int i = 0; i < 8; i++ )
			{
				long offset = i == 0 ? 0 : random.Next( 0, all.Length );
				int count = random.Next( 1, 70000 );
				var part = FileIndex.ReadRange( file, offset, count );
				int expect = (int)Math.Min( count, all.Length - offset );
				checks++;
				if ( part.Length != expect || !part.AsSpan().SequenceEqual( all.AsSpan( (int)offset, expect ) ) )
				{
					failures++;
					Console.WriteLine( $"{game}: sounds: ! slice {offset}+{count} of {file.Entry.Name ?? file.Entry.Hash.ToString( "X16" )} differs from the whole file" );
				}
			}
		}
		Console.WriteLine( $"{game}: sounds: {checks} in-place slices checked against whole reads, {failures} differ" );
		return failures;
	}

	static int Census( string game, SoundLibrary library, WwiseCodebooks books )
	{
		var watch = Stopwatch.StartNew();
		var codecs = new Dictionary<string, int>();
		int failed = 0, missing = 0, total = 0;
		var seen = new HashSet<uint>();
		var problems = new List<string>();
		var player = new WwiseEventPlayer( library );
		foreach ( var ev in library.Events.ToList() )
			foreach ( var play in player.All( ev ) )
			{
				if ( !seen.Add( play.Wem ) ) continue;
				total++;
				var wem = library.ReadWem( play.Wem );
				if ( wem == null ) { missing++; continue; }
				var clip = WwiseAudio.Decode( wem, play.Wem.ToString(), books, 2, out var problem );
				string key;
				try { var riff = WwiseRiff.Read( wem ); key = $"{riff.Codec:X4}/{riff.Channels}ch"; }
				catch ( InvalidOperationException ) { key = "broken"; }
				codecs[key] = codecs.TryGetValue( key, out int c ) ? c + 1 : 1;
				if ( clip == null ) { failed++; if ( problems.Count < 20 ) problems.Add( $"{play.Wem}: {problem}" ); }
			}
		Console.WriteLine( $"{game}: sounds: census: {total} wems reachable from {library.EventCount} events, {missing} in no package, {failed} failed to decode "
			+ $"({string.Join( ", ", codecs.OrderByDescending( c => c.Value ).Select( c => $"{c.Key} {c.Value}" ) )}) in {watch.ElapsedMilliseconds} ms" );
		foreach ( var p in problems ) Console.WriteLine( $"{game}: sounds: census: ! {p}" );
		return 0;
	}

	static void Tree( string game, SoundLibrary library, WwiseNames names, uint id )
	{
		Console.WriteLine( $"{game}: sounds: tree of {names.Show( id )} ({id}) in {library.PackageOf( id ) ?? "no bank"}" );
		if ( !library.TryGetObject( id, out var bank, out var ev ) ) return;
		foreach ( var actionId in bank.EventActions( ev ) )
		{
			if ( !library.TryGetObject( actionId, out var ab, out var action ) || !ab.TryGetAction( action, out var type, out var target ) ) continue;
			Console.WriteLine( $"  action 0x{type:x4} -> {target}" );
			if ( type == WwiseBank.PlayAction ) Node( library, names, target, 2, 0 );
		}
	}

	static void Node( SoundLibrary library, WwiseNames names, uint id, int indent, int depth )
	{
		string pad = new string( ' ', indent * 2 );
		if ( depth > 10 || !library.TryGetObject( id, out var bank, out var obj ) ) { Console.WriteLine( $"{pad}{id}: not found" ); return; }
		switch ( obj.Type )
		{
			case WwiseBank.SoundType:
				bank.TryGetSource( obj, out var plugin, out var stream, out var wem );
				Console.WriteLine( $"{pad}sound {id}: plugin 0x{plugin:x}, stream {stream}, wem {wem}{( library.HasWem( wem ) ? "" : " (no media)" )}" );
				return;
			case WwiseBank.RandomSequenceType:
				bank.TryGetPlaylist( obj, out bool seq, out bool continuous, out var playlist );
				Console.WriteLine( $"{pad}{( seq ? continuous ? "continuous sequence" : "sequence" : "random" )} {id}: {string.Join( " ", playlist.Select( p => $"{p.Id}:{p.Weight}" ) )}" );
				foreach ( var c in bank.Children( obj ) ) Node( library, names, c, indent + 1, depth + 1 );
				return;
			case WwiseBank.SwitchType:
			{
				// Every bank's share, merged
				var defs = library.Definitions( id );
				var merged = new Dictionary<uint, List<uint>>();
				uint group = 0, def = 0;
				bool state = false, found = false;
				foreach ( var (b, o) in defs )
				{
					if ( !b.TryGetSwitch( o, out bool st, out var g, out var d, out var cases ) ) continue;
					if ( !found ) { found = true; state = st; group = g; def = d; }
					foreach ( var pair in cases )
					{
						if ( !merged.TryGetValue( pair.Key, out var list ) ) merged[pair.Key] = list = new List<uint>();
						foreach ( var n in pair.Value ) if ( !list.Contains( n ) ) list.Add( n );
					}
				}
				Console.WriteLine( $"{pad}{( state ? "state" : "switch" )} {id} ({defs.Count} banks): group {names.Show( group )}, default {names.Show( def )}, {merged.Count} cases" );
				int shown = 0;
				foreach ( var pair in merged )
				{
					Console.WriteLine( $"{pad}  case {names.Show( pair.Key )}:" );
					if ( depth >= TreeDepth || shown++ >= TreeCases ) continue;
					foreach ( var n in pair.Value ) Node( library, names, n, indent + 2, depth + 1 );
				}
				return;
			}
			default:
				Console.WriteLine( $"{pad}type {obj.Type} {id}" );
				foreach ( var c in bank.Children( obj ) ) Node( library, names, c, indent + 1, depth + 1 );
				return;
		}
	}

	static int TreeDepth => int.TryParse( Env( "SOUNDS_TREE_DEPTH" ), out var d ) ? d : 10;
	static int TreeCases => int.TryParse( Env( "SOUNDS_TREE_CASES" ), out var c ) ? c : 1000;

	static string Safe( string text )
	{
		var chars = text.ToCharArray();
		for ( int i = 0; i < chars.Length; i++ ) if ( !char.IsLetterOrDigit( chars[i] ) && chars[i] != '_' ) chars[i] = '_';
		return new string( chars );
	}

	static byte[] Read( FileIndex index, PackageIndex packages, string path )
	{
		if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return index.TryGet( path, out var location ) ? location.Read() : null;
	}

	static string Text( FileIndex index, PackageIndex packages, string path )
	{
		var bytes = Read( index, packages, path );
		return bytes == null ? null : System.Text.Encoding.UTF8.GetString( bytes );
	}

	static void Write( string dir, string name, VoiceClip clip )
	{
		Directory.CreateDirectory( dir );
		string stem = Path.Combine( dir, name );
		if ( !clip.Pcm ) { File.WriteAllBytes( stem + ".ogg", clip.Data ); return; }
		using var w = new BinaryWriter( File.Create( stem + ".wav" ) );
		int blockAlign = clip.Channels * clip.Bits / 8;
		w.Write( 0x46464952 ); w.Write( 36 + clip.Data.Length ); w.Write( 0x45564157 );
		w.Write( 0x20746D66 ); w.Write( 16 ); w.Write( (short)1 ); w.Write( (short)clip.Channels ); w.Write( clip.Rate );
		w.Write( clip.Rate * blockAlign ); w.Write( (short)blockAlign ); w.Write( (short)clip.Bits );
		w.Write( 0x61746164 ); w.Write( clip.Data.Length ); w.Write( clip.Data );
	}
}
