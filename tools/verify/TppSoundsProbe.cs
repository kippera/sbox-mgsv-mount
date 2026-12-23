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
/// resolves these events too (names or ids); with TPP_SOUNDS_CLIPS, TPP_SOUNDS_SWITCHES=a,b shows these events' switch trees
/// too and TPP_SOUNDS_VALUES=a,b names more switch groups and values; TPP_SOUNDS_HOOVES=1 resolves D-Horse's hooves. Names from Assets/dictionary/local/tpp_wwnames.txt when present (debug only).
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
		if ( Env( "TPP_SOUNDS" ) != "1" || game != "tpp" && game != "gz" ) return 0;
		int failures = 0;
		var watch = Stopwatch.StartNew();

		WwiseCodebooks books = null;
		string exe = Path.Combine( Program.GameDir( game ), VoiceLines.Executable( game == "gz" ) );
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
		// Playlists that could pick a feedback node (rumble only: a pick of one plays nothing)
		int rumblePlaylists = 0;
		foreach ( var bank in library.Banks )
			foreach ( var obj in bank.Objects.Values )
				if ( obj.Type == WwiseBank.RandomSequenceType && bank.TryGetPlaylist( obj, out _, out var list )
					&& list.Any( e => library.TryGetObject( e.Id, out _, out var o ) && o.Type == WwiseBank.FeedbackNodeType ) ) rumblePlaylists++;
		Console.WriteLine( $"{game}: tpp sounds: random/sequence playlists listing a feedback node: {rumblePlaylists}" );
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
				if ( outDir != null && riff.Codec == WwiseRiff.Vorbis && (riff.Channels > 2 || Env( "TPP_SOUNDS_VORBIS" ) == "1") )
				{
					// Our own decoder's samples beside the Ogg they are from, to hold against another decoder
					var ogg = WwiseVorbis.ToOgg( riff, books, out _ );
					var samples = VorbisDecoder.Decode( ogg, out _, out _ );
					var raw = new byte[samples.Length * 4];
					Buffer.BlockCopy( samples, 0, raw, 0, raw.Length );
					File.WriteAllBytes( Path.Combine( outDir, $"{name}_{wem}_source.ogg" ), ogg );
					File.WriteAllBytes( Path.Combine( outDir, $"{name}_{wem}.f32" ), raw );
				}
				codecs.Add( riff.Codec == WwiseRiff.Vorbis ? "vorbis" : riff.Codec == WwiseRiff.ImaAdpcm ? "adpcm" : "pcm" );
				if ( outDir != null ) File.WriteAllBytes( Path.Combine( outDir, $"{name}_{wem}.{( clip.Pcm ? "wav" : "ogg" )}" ), clip.Pcm ? Wav( clip ) : clip.Data );
			}
			if ( wiredEvent && once.Count == 0 ) { Console.WriteLine( $"{game}: tpp sounds: ! {name}: one posting plays nothing" ); failures++; }
			Console.WriteLine( $"{game}: tpp sounds: {name} ({from}, {library.PackageOf( id )}): one posting plays {once.Count}, {all.Count} wems in all, "
				+ $"{decoded} decoded ({string.Join( "/", codecs )}, {seconds:0.0} s)" );
		}

		// TPP_SOUNDS_BANK=text: every event a package whose name contains text holds (also those an earlier package defines first), named where the names know it, with
		// how many wems one posting plays and in all and their length
		if ( Env( "TPP_SOUNDS_BANK" ) is { } bankText )
			foreach ( var id in library.PackageNames.Zip( library.Banks ).Where( p => p.First.Contains( bankText, StringComparison.OrdinalIgnoreCase ) )
				.SelectMany( p => p.Second.Objects.Where( o => o.Value.Type == WwiseBank.EventType ).Select( o => o.Key ) ).Distinct().OrderBy( e => wwnames.Show( e ) ) )
			{
				var wems = player.All( id ).Select( p => p.Wem ).Distinct().ToList();
				float length = 0;
				foreach ( var wem in wems.Take( 6 ) )
					if ( library.ReadWem( wem ) is { } bytes && WwiseAudio.Decode( bytes, $"{id}_{wem}", books, 1, out _ ) is { } clip ) length = Math.Max( length, clip.Seconds );
				Console.WriteLine( $"{game}: tpp sounds: bank {library.PackageOf( id )}: {wwnames.Show( id )}: plays {player.Resolve( id, null, new Random( 1 ) ).Count}/{wems.Count}, longest {length:0.0} s" );
			}

		// TPP_SOUNDS_HOOVES=1: D-Horse's hooves and saddle (MgsvHorse) through the animals' switches, every ground and gait
		if ( Env( "TPP_SOUNDS_HOOVES" ) == "1" )
			foreach ( var e in new[] { "sfx_m_Anml_Foot_Grd_L", "sfx_m_Anml_Arm_Grd_R", "sfx_m_Anml_Rtl_Suit" } )
				foreach ( var kind in new[] { "hrs_sdl", "hrs_vol" } )
				{
					var counts = new List<string>();
					foreach ( var ground in new[] { "SOILA", "ROCKA", "GRASA", "GRAVA", "WOODA", "IRONA" } )
						foreach ( var pace in new[] { "Tr", "Cn", "Gp", "jp" } )
						{
							var hoof = new WwiseSwitches().Set( "anml_type_switch", kind ).Set( "anml_foot_switch", ground + "_" + pace ).Set( "anml_suit_switch", pace );
							int plays = player.Resolve( WwiseBank.Fnv1Lower( e ), hoof, new Random( 1 ) ).Count;
							if ( plays == 0 && !( e.Contains( "Rtl" ) && pace == "jp" ) ) { Console.WriteLine( $"{game}: tpp sounds: ! {e} {kind} {ground}_{pace} plays nothing" ); failures++; }
							counts.Add( $"{ground}_{pace} {plays}" );
						}
					Console.WriteLine( $"{game}: tpp sounds: hooves {e} {kind}: {string.Join( ", ", counts.Take( 8 ) )} ..." );
				}

		// ... and the walkers' feet (MgsvWalker): the soldiers' footstep and rattle as soldier_type_switch mgm
		if ( Env( "TPP_SOUNDS_HOOVES" ) == "1" )
			foreach ( var e in new[] { "sfx_E_Fs_Grd_L", "sfx_E_Rtl_Suit" } )
			{
				var counts = new List<string>();
				foreach ( var step in new[] { "Wk", "Rn", "Dh" } )
				{
					var feet = TppSounds.SoldierSwitches( TppSounds.Rock, step ).Set( "soldier_type_switch", "mgm" );
					var plays = player.Resolve( WwiseBank.Fnv1Lower( e ), feet, new Random( 1 ) );
					var nom = player.Resolve( WwiseBank.Fnv1Lower( e ), TppSounds.SoldierSwitches( TppSounds.Rock, step ), new Random( 1 ) );
					if ( plays.Count == 0 ) { Console.WriteLine( $"{game}: tpp sounds: ! walker {e} {step} plays nothing" ); failures++; }
					counts.Add( $"{step} {plays.Count} (wems {string.Join( "/", plays.Select( p => p.Wem ) )}; a soldier's {string.Join( "/", nom.Select( p => p.Wem ) )})" );
				}
				Console.WriteLine( $"{game}: tpp sounds: walker feet {e}: {string.Join( ", ", counts )}" );
			}

		// ... and the Battle Gear's railgun and hover engine (MgsvBattleGear, BattleGearPrefab): its bank's events by name; a tyre going (MgsvVehicleDrive)
		if ( Env( "TPP_SOUNDS_HOOVES" ) == "1" )
			foreach ( var e in new[] { "sfx_e_btlg_rgun_fire", "sfx_e_btlg_rgun_ready", "sfx_e_btlg_rgun_hit_impact", "sfx_e_btlg_hov_idle_lp", "sfx_e_btlg_hov_move_be_lp", "sfx_e_btlg_hov_move_ed_lp", "sfx_a_tire_hit",
				"sfx_e_mgs_rgun_rdy", "sfx_e_mgs_rgun_come", "sfx_e_mgs_rgun_fre", "sfx_e_mgs_rgun_hit_impact", "3776890950", "3009807724", "2651428459" } )
			{
				var plays = player.Resolve( char.IsDigit( e[0] ) ? uint.Parse( e ) : WwiseBank.Fnv1Lower( e ), null, new Random( 1 ) );
				if ( plays.Count == 0 ) { Console.WriteLine( $"{game}: tpp sounds: ! battle gear {e} plays nothing" ); failures++; }
				else Console.WriteLine( $"{game}: tpp sounds: battle gear {e}: {plays.Count} plays (wems {string.Join( "/", plays.Select( p => p.Wem ) )})" );
			}

		if ( Env( "TPP_SOUNDS_CLIPS" ) is { } setName ) failures += Clips( game, index, packages, library, player, wwnames, setName, books );

		Console.WriteLine( $"{game}: tpp sounds: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	static byte[] Read( FileIndex index, PackageIndex packages, string path )
	{
		if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return index.TryGet( path, out var location ) ? location.Read() : null;
	}

	/// <summary>
	/// TPP_SOUNDS_CLIPS=set (tpp_soldier ...): every clip of the set's sound units as stored (ints, strings named where a
	/// candidate name hashes to them), the anim events TPP's own Lua registers, and whether each event resolves.
	/// </summary>
	static int Clips( string game, FileIndex index, PackageIndex packages, SoundLibrary library, WwiseEventPlayer player, WwiseNames wwnames, string setName, WwiseCodebooks books )
	{
		int failures = 0;
		// TPP's sound scripts
		foreach ( var f in packages.WithExtension( "lua" ).Where( f => f.Path.IndexOf( "/sound/", StringComparison.OrdinalIgnoreCase ) >= 0 ).Take( 40 ) )
			Console.WriteLine( $"{game}: tpp sounds: lua {f.Path}" );
		string Text( string path ) => Read( index, packages, path ) is { } b ? System.Text.Encoding.UTF8.GetString( b ) : null;
		string setupPath = "/Assets/tpp/sound/scripts/motion/setup.lua", soldierPath = "/Assets/tpp/sound/scripts/chara/SoundTppSoldier.lua";
		var setupText = Text( setupPath );
		var soldierText = Text( soldierPath );
		var setup = AnimEventMap.Parse( setupText );
		var soldier = AnimEventMap.ParseSoldier( soldierText );
		Console.WriteLine( $"{game}: tpp sounds: {setupPath}: {( setupText == null ? "missing" : setup.Count + " anim events" )}; {soldierPath}: {( soldierText == null ? "missing" : soldier.Count + " references" )}" );
		if ( Env( "TPP_SOUNDS_LUA" ) == "1" ) { Console.WriteLine( setupText ); Console.WriteLine( soldierText ); }
		var candidates = new Dictionary<ulong, string>();
		foreach ( var text in new[] { setupText, soldierText } )
			if ( text != null )
				foreach ( System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches( text, "\"([A-Za-z0-9_]+)\"" ) )
					candidates[MotionEvents.StrCode64( m.Groups[1].Value )] = m.Groups[1].Value;
		foreach ( var n in new[] { "CNP_MOUTH", "CNP_CHEST", "CNP_HEAD", "CNP_LHAND", "CNP_RHAND", "SKL_000_WAIST", "SKL_001_SPINE", "SKL_002_CHEST", "SKL_004_HEAD", "SKL_013_LHAND", "SKL_023_RHAND", "SKL_031_LFOOT", "SKL_041_RFOOT" } )
			candidates[MotionEvents.StrCode64( n )] = n;
		string Show( ulong h ) => candidates.TryGetValue( h & 0xFFFFFFFFFFFF, out var n ) ? n : h.ToString( "x12" );

		var set = MotionCatalog.SetsFor( FoxGame.Tpp ).FirstOrDefault( s => s.Name == setName );
		if ( set == null ) { Console.WriteLine( $"{game}: tpp sounds: ! no motion set {setName}" ); return 1; }
		var archives = new Dictionary<string, MtarFile>( StringComparer.OrdinalIgnoreCase );
		var direct = new HashSet<uint>();
		var anim = new Dictionary<string, int>();
		var shapes = new Dictionary<string, int>();
		foreach ( var reference in MotionCatalog.Resolve( set ) )
		{
			if ( !archives.TryGetValue( reference.Mtar, out var mtar ) )
			{
				var bytes = Read( index, packages, reference.Mtar );
				mtar = bytes == null ? null : MtarFile.Read( bytes );
				archives[reference.Mtar] = mtar;
			}
			if ( mtar == null ) { Console.WriteLine( $"{game}: tpp sounds: ! no {reference.Mtar}" ); continue; }
			int at = mtar.IndexOf( reference.ClipKey( false ), false );
			if ( at < 0 || !mtar.IsCompact ) { Console.WriteLine( $"{game}: tpp sounds:   {reference.Role}: clip not found / not compact" ); continue; }
			var units = MotionEvents.Read( mtar.Data, mtar.Entries[at].EventsOffset );
			var sd = units.Where( u => u.Category == MotionEvents.Sound ).ToList();
			var categories = string.Join( " ", units.GroupBy( u => u.Category == MotionEvents.Sound ? "sd" : u.Category == MotionEvents.Effect ? "fx" : u.Category == MotionEvents.Voice ? "vo" : u.Category.ToString( "x8" ) ).Select( g => $"{g.Key}x{g.Count()}" ) );
			Console.WriteLine( $"{game}: tpp sounds:   {reference.Role} ({reference.Clip}{( reference.IsRange ? $" {reference.RangeStart}-{reference.RangeEnd}" : "" )}): {categories}" );
			foreach ( var u in sd )
			{
				string ints = string.Join( ",", u.Ints ), strings = string.Join( ",", u.Strings.Select( Show ) );
				string frames = string.Join( ",", u.Sections.Select( x => x.Start ) );
				shapes[$"ints[{u.Ints.Length}]{( u.Ints.Length > 0 ? u.Ints[0].ToString() : "" )} strings[{u.Strings.Length}]"] = shapes.TryGetValue( $"ints[{u.Ints.Length}]{( u.Ints.Length > 0 ? u.Ints[0].ToString() : "" )} strings[{u.Strings.Length}]", out int c ) ? c + 1 : 1;
				string what = "";
				if ( u.Ints.Length >= 2 && u.Ints[1] != 0 )
				{
					direct.Add( u.Ints[1] );
					what = $"event {wwnames.Show( u.Ints[1] )} {( library.HasEvent( u.Ints[1] ) ? $"plays {player.All( u.Ints[1] ).Count}" : "NOT IN BANKS" )}";
				}
				else if ( u.Strings.Length >= 2 ) { var n = Show( u.Strings[1] ); anim[n] = anim.TryGetValue( n, out int k ) ? k + 1 : 1; what = $"anim {n} -> {soldier.Target( n ) ?? setup.Target( n ) ?? "?"}"; }
				if ( Env( "TPP_SOUNDS_UNITS" ) == "1" ) Console.WriteLine( $"{game}: tpp sounds:     f{frames} ints {ints} strings {strings}: {what}" );
			}
		}
		Console.WriteLine( $"{game}: tpp sounds: unit shapes: {string.Join( ", ", shapes.Select( p => $"{p.Key} x{p.Value}" ) )}" );
		Console.WriteLine( $"{game}: tpp sounds: anim events: {string.Join( ", ", anim.Select( p => $"{p.Key} x{p.Value} -> {soldier.Target( p.Key ) ?? setup.Target( p.Key ) ?? "?"}" ) )}" );
		int inBanks = direct.Count( library.HasEvent );
		Console.WriteLine( $"{game}: tpp sounds: direct events: {direct.Count}, {inBanks} in the effect banks" );
		foreach ( var id in direct ) Console.WriteLine( $"{game}: tpp sounds:   {wwnames.Show( id )}: {( library.HasEvent( id ) ? $"{library.PackageOf( id )}, plays {player.All( id ).Count}" : "not in banks" )}" );
		// Anim event targets
		foreach ( var n in anim.Keys )
		{
			var target = soldier.Target( n ) ?? setup.Target( n );
			if ( target == null ) continue;
			uint id = WwiseBank.Fnv1Lower( target );
			Console.WriteLine( $"{game}: tpp sounds:   anim {n} -> {target}: {( library.HasEvent( id ) ? $"{library.PackageOf( id )}, plays {player.All( id ).Count}" : "not in banks" )}" );
		}
		// The switches the footstep, rattle and body-fall events go through, cases named from SoundTppSoldier.lua's values
		var values = new Dictionary<uint, string>();
		void Name( string n ) { values[WwiseBank.Fnv1Lower( n )] = n; }
		foreach ( var g in new[] { "soldier_type_switch", "soldier_foot_switch", "soldier_suit_switch", "soldier_chest_switch", "foot_step_switch", "rattle_suit_switch" } ) Name( g );
		var symbols = new[] { "SOILA", "ROCKAW", "ROCKA", "CLOTA", "GRASA", "GRAVA", "WOODA", "IRONA", "TIN_A", "FENCA" };
		var actions = new[] { "Wk", "WkC", "Rn", "RnC", "Dh", "cr", "cp", "hitfenc", "hitwall" };
		foreach ( var t in new[] { "nom", "hvy", "ish", "wmu", "qui", "vol", "hyu", "wsp", "liq", "mgm", "mgs", "boy", "bon", "wms", "wmh", "prs", "zom", "res5" } ) Name( t );
		foreach ( var a in actions ) Name( a );
		foreach ( var sym in symbols ) foreach ( var a in actions ) foreach ( var w in new[] { "", "W", "_W" } ) { Name( sym + w + "_" + a ); Name( sym + "_" + a + w ); }
		// TPP_SOUNDS_VALUES=a,b: more names for switch groups and values; TPP_SOUNDS_SWITCHES=a,b: more events to show
		foreach ( var n in ( Env( "TPP_SOUNDS_VALUES" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) ) Name( n.Trim() );
		foreach ( var e in new[] { "sfx_E_Fs_Grd_L", "sfx_E_Rtl_Suit", "Play_sfx_m_bodyfall_body" }.Concat( ( Env( "TPP_SOUNDS_SWITCHES" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) ) )
		{
			uint id = uint.TryParse( e, out var number ) ? number : WwiseBank.Fnv1Lower( e );
			if ( !library.TryGetObject( id, out var bank, out var ev ) ) continue;
			Console.WriteLine( $"{game}: tpp sounds: switches of {e} ({library.PackageOf( id )?.Substring( library.PackageOf( id ).LastIndexOf( '/' ) + 1 )}):" );
			foreach ( var actionId in bank.EventActions( ev ) )
			{
				if ( !library.TryGetObject( actionId, out var ab, out var action ) || !ab.TryGetAction( action, out ushort actionType, out uint target ) ) continue;
				// TPP_SOUNDS_RAW=1: each action's type and bytes, its target's wem and first bytes (props: delays, volumes)
				if ( Env( "TPP_SOUNDS_RAW" ) == "1" )
				{
					string wem = library.TryGetObject( target, out var tb, out var to ) && tb.TryGetSource( to, out _, out _, out uint w ) ? w.ToString() : "-";
					Console.WriteLine( $"{game}: tpp sounds:   action {actionId} type 0x{actionType:x4} -> {target} wem {wem}: {BitConverter.ToString( ab.Data, action.Body, Math.Min( 48, action.Size ) )}" );
					if ( library.TryGetObject( target, out var sb, out var so ) )
						Console.WriteLine( $"{game}: tpp sounds:     target type {so.Type} {so.Size} bytes: {BitConverter.ToString( sb.Data, so.Body, Math.Min( 96, so.Size ) )}" );
				}
				SwitchTree( game, library, values, target, 1 );
			}
			if ( Env( "TPP_SOUNDS_RAW" ) == "1" )
				foreach ( var pair in WwiseActions.Of( library, id ) )
					Console.WriteLine( $"{game}: tpp sounds:   envelope of {pair.Key}: delay {pair.Value.Delay} fade-in {pair.Value.FadeIn} stop {pair.Value.StopAt}+{pair.Value.StopFade}"
						+ $" volume {string.Join( " ", pair.Value.Volume.Select( r => $"{r.Value}dB@{r.At}/{r.Over}" ) )} pitch {string.Join( " ", pair.Value.Pitch.Select( r => $"{r.Value}c@{r.At}/{r.Over}" ) )}"
						+ $" | at 0.1 s {pair.Value.VolumeAt( 0.1f ):0.#}dB x{pair.Value.FadeAt( 0.1f ):0.##}, 0.4 s {pair.Value.VolumeAt( 0.4f ):0.#}dB x{pair.Value.FadeAt( 0.4f ):0.##}" );
		}
		return failures;
	}

	static void SwitchTree( string game, SoundLibrary library, Dictionary<uint, string> values, uint id, int depth )
	{
		if ( depth > 4 ) return;
		string N( uint v ) => values.TryGetValue( v, out var n ) ? n : v.ToString();
		foreach ( var (bank, obj) in library.Definitions( id ).Take( 1 ) )
		{
			string pad = new string( ' ', depth * 2 );
			if ( obj.Type == WwiseBank.SwitchType && Env( "TPP_SOUNDS_RAW" ) == "1" ) Raw( game, library, values, bank, obj );
			if ( obj.Type == WwiseBank.SwitchType && bank.TryGetSwitch( obj, out bool state, out uint group, out uint def, out var cases ) )
			{
				Console.WriteLine( $"{game}: tpp sounds: {pad}switch {N( group )} default {N( def )}: {cases.Count} cases: {string.Join( " ", cases.Keys.Take( 60 ).Select( N ) )}" );
				foreach ( var c in cases.Take( 2 ) ) foreach ( var n in c.Value.Take( 1 ) ) SwitchTree( game, library, values, n, depth + 1 );
			}
			else if ( obj.Type == WwiseBank.RandomSequenceType || obj.Type == WwiseBank.LayerType )
			{
				var kids = bank.Children( obj );
				Console.WriteLine( $"{game}: tpp sounds: {pad}{( obj.Type == WwiseBank.LayerType ? "layer" : "random" )} {kids.Count}" );
				foreach ( var k in kids.Take( 2 ) ) SwitchTree( game, library, values, k, depth + 1 );
			}
			else Console.WriteLine( $"{game}: tpp sounds: {pad}type {obj.Type}" );
		}
	}

	/// <summary>Every place in a switch's body that reads as (group type, group, default, flag, child count, children all nodes, case count, cases).</summary>
	static void Raw( string game, SoundLibrary library, Dictionary<uint, string> values, WwiseBank bank, WwiseObject obj )
	{
		var d = bank.Data;
		int end = obj.Body + obj.Size;
		var legacy = bank.Children( obj, out int legacyAt );
		string kinds = string.Join( ",", legacy.Select( c => library.TryGetObject( c, out _, out var o ) ? o.Type.ToString() : "?" ) );
		Console.WriteLine( $"{game}: tpp sounds: raw switch: {obj.Size} bytes; legacy children {legacy.Count} at +{legacyAt - obj.Body} ({string.Join( ",", legacy )} types {kinds})" );
		Console.WriteLine( $"{game}: tpp sounds:   head {BitConverter.ToString( d, obj.Body, Math.Min( 140, obj.Size ) )}" );
		for ( int p = obj.Body + 10; p + 4 <= end; p++ )
		{
			uint n = BitConverter.ToUInt32( d, p );
			if ( n == 0 || n > 5000 || p + 4 + 4L * n > end || d[p - 10] > 1 ) continue;
			int known = 0;
			for ( int i = 0; i < n; i++ ) if ( library.TryGetObject( BitConverter.ToUInt32( d, p + 4 + 4 * i ), out _, out _ ) ) known++;
			if ( known < n ) continue;
			int q = p + 4 + 4 * (int)n;
			uint cases = q + 4 <= end ? BitConverter.ToUInt32( d, q ) : 0;
			uint group = BitConverter.ToUInt32( d, p - 9 ), def = BitConverter.ToUInt32( d, p - 5 );
			string types = string.Join( ",", Enumerable.Range( 0, (int)n ).Select( i => library.TryGetObject( BitConverter.ToUInt32( d, p + 4 + 4 * i ), out _, out var o ) ? o.Type.ToString() : "?" ) );
			Console.WriteLine( $"{game}: tpp sounds:   at +{p - obj.Body}: {n} children (types {types}), then {cases} cases; group {( values.TryGetValue( group, out var g ) ? g : group.ToString() )} default {( values.TryGetValue( def, out var v ) ? v : def.ToString() )}; ends {end - q} bytes later" );
		}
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
