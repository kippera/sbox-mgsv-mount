using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Offline checks of the game files, using the same readers and archive order as the mounts. Arguments: TPP folder,
/// GZ folder, project folder, Survive folder (all from tools/verify.sh). Probes are picked with environment variables:
///   (none)            summary of both games: archives, file counts, naming coverage, file types
///   GAME=tpp|gz|survive  limit to one game (Survive runs every probe The Phantom Pain does)
///   READALL=1         read every visible file, check its magic; parse every fpk/fpkd and check its inner files' magics
///   LIST=text         list named files whose path contains text (LIMIT=n, default 200)
///   FPK=path          list one package's entries and references
///   EXTRACT=path      write a file to OUT (default: the current folder); "pkg.fpk:inner/name.fmdl" extracts from a package
/// Format probes (each in its own file, each documents its options in its header; several can run in one go):
///   QARXML=folder     QarXmlProbe: every QAR archive against GzsTool's XML of it (kapuragu/FoxQarXml, e.g. ssd/release)
///   INDEX=1           IndexProbe: rebuild the index as the mount does, save and reload the cache, damage tests
///                     (INDEX_FULL=1 unpacks every package, INDEX_LOADONLY=1 times a cache reload, INDEX_DIR=folder)
///   HOVER=1           HoverProbe: the Battle Gear's float driven over made-up slopes, steps and gaps (no game files)
///   FTEX=1            FtexProbe: convert every .ftex to DDS (FTEX_FPK=1, FTEX_PFTXS=1, FTEX_DUMP=path, FTEX_OUT=dir, ...)
///   FMDL=1            FmdlProbe: parse every .fmdl (FMDL_DICT, FMDL_LIST, FMDL_DUMP + FMDL_OUT, FMDL_LOD, FMDL_TOP)
///   FOVA=1            FovaProbe: parse every .fv2/.fova, the default variation of each white-placeholder model
///                     (FOVA_FILTER=text; FOVA_EVIDENCE=1 compares against the game's own tables)
///   PROPS=1           PropProbe: run the mount's prop conversion (meshes, materials, collision, textures) over every
///                     .fmdl (PROPS_RENDER=a,b + PROPS_OUT=dir renders models with their colour, layers and form variations composited)
///   FOXDATA=1         FoxDataProbe: parse every .fox2/.parts, then what each character .parts lists (FOXDATA_FILTER,
///                     FOXDATA_DUMP=path, FOXDATA_LIST=text, FOXDATA_DICT=file, FOXDATA_KNOWN=0, FOXDATA_LIMIT=n)
///   TABLES=1          TablesProbe: the soldier face/body Lua tables and the recipes built from them (TABLES_FACES=n,
///                     TABLES_BONES=a,b, TABLES_LUA=path|all, TABLES_PARTS=text, TABLES_QUIET=1)
///   CHARACTERS=1      CharacterProbe: build test recipes into merged skinned models plus ragdolls (CHARACTER_RECIPE,
///                     CHARACTER_ONLY, CHARACTER_DICT, CHARACTER_BONES, CHARACTER_GROUPS, CHARACTER_RENDER + CHARACTER_OUT,
///                     CHARACTER_FIND, CHARACTER_ALL=text sweeps every matching model)
///   CATALOG=1         CatalogProbe: the mount's character list (CharacterCatalog): counts per group and source, duplicate
///                     and missing-file checks, timing (CATALOG_LIST=text, CATALOG_BUILD=n|text builds recipes,
///                     CATALOG_RENDER=a,b + CATALOG_OUT=dir renders catalogue entries)
///   ATTACH=1          AttachProbe: .fcnp census, connection-point attachments per character (ATTACH_FILTER, ATTACH_QUIET,
///                     ATTACH_ADD, ATTACH_RENDER + ATTACH_OUT, ATTACH_FCNP, ATTACH_MODEL)
///   DRESS=1           DressProbe: models still white after their default variation and what TableDressing does about
///                     them (DRESS_FILTER, DRESS_RENDER + DRESS_OUT, DRESS_AVATAR=1)
///   MOTION=1          MotionProbe: every .frig and .mtar, every clip's curves decoded and checked, clips decoded for a
///                     built skeleton per rig (MOTION_FILTER, MOTION_NAMES, MOTION_DUMP + MOTION_FRAMES, MOTION_IDLES,
///                     MOTION_MOVES, MOTION_JUMPY, MOTION_RECENTRE, MOTION_CHARACTER, MOTION_EXTRACT)
///   MOTIONCAT=1       MotionCatalogProbe: the core clip sets (MotionCatalog) found in their archives, which set every
///                     recipe gets (MOTIONCAT_LIST, MOTIONCAT_EVIDENCE, MOTIONCAT_SKELETON, MOTIONCAT_CLIPS + MOTIONCAT_DICT)
///   SENSES=1          SensesProbe: the soldier sight/hearing table (Soldier2ParameterTables.lua) against the defaults;
///                     on Survive also the boss table and the wanderer profiles (sight day and night, motion sets)
///   VITALS=1          VitalsProbe (GAME=survive): every Survive character's life at levels 1 and 99, defence, hit areas
///                     and weak points (bone found, offset, size, mesh vertices inside), the Bomber's head sac split (VITALS_FILTER)
///   SURVIVE_WEAPONS=1 SurviveWeaponsProbe (GAME=survive): every Survive player weapon: name, model built, numbers, sounds
///                     found in the banks, its class's clips found in SsdPlayer_layers.mtar (SURVIVE_WEAPONS_FILTER, _QUIET)
///   LANG_PROBE=1      LangProbe: the game's display text in every language as MgsvLang serves it (LANG_IDS=a,b, LANG_PLAIN=1)
///   SURVIVE_ARMS=1    SurviveArmsProbe (GAME=survive): the survivor's first-person arms for every melee class, the bow and
///                     every gun family: the melee and bow clips built in code (names, lengths, reach, joins, clear of the
///                     eyes, in view at rest and in the blow, the arrow and nock), the gun clips on the hand and in view
///                     (SURVIVE_ARMS_SEX=m|f, _ONLY=kind, _OUT=dir of OBJs, _FRAMES, _TRACK)
///   POSE=1            PoseProbe: animation space checks, synthetic clips with known answers, and catalogue clips
///                     decoded as the mount bakes them, posed and exported (POSE_RECIPE, POSE_CLIP=core#idle,
///                     POSE_FRAMES=quarters, POSE_OUT, POSE_SWEEP)
///   VOICE=1           VoiceProbe: the soldier callout lines decoded from the voice banks (VOICE_OUT=dir writes .ogg (PCM: .wav),
///                     VOICE_LANG=russian,...)
///   SOUNDS=1          SoundsProbe (GAME=survive): the creature sounds: every sound bank indexed, every sound event of every
///                     Survive creature clip resolved and decoded (SOUNDS_OUT=dir, SOUNDS_TREE=a,b, SOUNDS_ALL=1, SOUNDS_CLIPS=1)
///   TPP_SOUNDS=1      TppSoundsProbe (GAME=tpp): the sounds TPP effects post: the effect banks indexed (v88), every .vfx's events
///                     resolved, the wired effects' decoded (TPP_SOUNDS_OUT=dir, TPP_SOUNDS_EVENTS=a,b)
///   ANIMALS=1         AnimalProbe (GAME=tpp): every animal profile's clips decoded for one of its characters (rig-less rats and
///                     birds on rigs made from their clips), their paces and root travel, its foot, rattle and clips' own sound
///                     events resolved in the game's banks, the hit effects (ANIMALS_FOX2=1, ANIMALS_UNITS=set research)
///   VEHICLES=1        VehicleProbe (GAME=tpp): every drivable vehicle's body, wheels, engine, weapons and model bones [VEHICLES_ONLY=text]
///   MAP=1             MapProbe (GAME=gz): the maps: every placed model, its collision and textures, the ground, the sky, the
///                     start (FMDL_OUT=dir draws each from above; MAP_EXTRACT=package + MAP_OUT=dir unpacks a package)
///   UAV=1             UavProbe (GAME=tpp): the enemy UAV built as the mount builds it: bones, weapon choices, colours,
///                     hit volumes, its idle decoded on its own rig with the side legs folded (UAV_DUMP=1, UAV_EVENTS=1,
///                     UAV_FX=text for the .parts effect census)
///   VFX=1             VfxProbe: particle effects: every .vfx read and played headless, the textures, models and sounds they
///                     name found, the hooked effects listed (VFX_EFFECTS=a,b, VFX_SHAPES=1, VFX_CENSUS=1, VFX_PARTS=1,
///                     VFX_SIM=dir for per-frame CSVs, VFX_CELLS=dir for cut texture cells, VFX_DUMP=dir)
/// </summary>
static class Program
{
	static string project;

	static int Main( string[] args )
	{
		string tppDir = args[0], gzDir = args[1];
		project = args[2];
		if ( Env( "HOVER" ) != null ) return HoverProbe.Run();
		string surviveDir = args.Length > 3 ? args[3] : "";
		dirs["tpp"] = tppDir;
		dirs["gz"] = gzDir;
		dirs["survive"] = surviveDir;
		var game = Env( "GAME" );

		var names = new NameDictionary();
		var watch = Stopwatch.StartNew();
		using ( var reader = File.OpenText( Dict( GameLayout.QarDictionary ) ) ) names.LoadQarNames( reader );
		using ( var reader = File.OpenText( Dict( GameLayout.FpkDictionary ) ) ) names.LoadFpkNames( reader );
		Console.WriteLine( $"dictionary: {names.QarNameCount} qar names, {names.FpkNameCount} fpk names ({watch.ElapsedMilliseconds} ms)" );

		int failures = 0;
		if ( game == null || game == "tpp" )
		{
			using var tpp = OpenQar( "tpp", tppDir, names );
			if ( tpp != null ) failures += Probe( "tpp", tpp, names );
		}
		if ( game == null || game == "gz" )
		{
			using var gz = OpenGz( gzDir );
			if ( gz != null ) failures += Probe( "gz", gz, names );
		}
		if ( game == null || game == "survive" )
		{
			using var survive = OpenQar( "survive", surviveDir, names );
			if ( survive != null ) failures += Probe( "survive", survive, names );
		}
		return failures == 0 ? 0 : 1;
	}

	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	static string Dict( string relative ) => Path.Combine( project, "Assets", relative );

	static readonly Dictionary<string, string> dirs = new Dictionary<string, string>();

	/// <summary>The project folder (Assets/dictionary lives under it).</summary>
	public static string ProjectDir => project;

	/// <summary>A game's install folder, as tools/verify.sh passed it.</summary>
	public static string GameDir( string game ) => dirs.TryGetValue( game, out var dir ) ? dir : "";

	/// <summary>The QAR games' archives, highest priority first, exactly as their mounts pick them.</summary>
	public static List<string> QarArchives( string game, string dir, out List<string> notes )
	{
		bool Exists( string p ) => File.Exists( Path.Combine( dir, p ) );
		IEnumerable<string> Subfolders( string p ) => Directory.Exists( Path.Combine( dir, p ) )
			? Directory.GetDirectories( Path.Combine( dir, p ) ).Select( Path.GetFileName ) : Enumerable.Empty<string>();
		if ( game == "survive" )
		{
			notes = new List<string>();
			return GameLayout.SurviveArchives( Exists, Subfolders );
		}
		return GameLayout.TppArchives( Exists, Subfolders, out notes );
	}

	static FileIndex OpenQar( string game, string dir, NameDictionary names )
	{
		if ( string.IsNullOrEmpty( dir ) || !Directory.Exists( dir ) ) { Console.WriteLine( $"{game}: not installed" ); return null; }

		var watch = Stopwatch.StartNew();
		var paths = QarArchives( game, dir, out var notes );
		foreach ( var note in notes ) Console.WriteLine( $"{game}: " + note );

		// Open in parallel, add in priority order (the mount does the same)
		var archives = new IFoxArchive[paths.Count];
		var named = new int[paths.Count];
		var times = new long[paths.Count];
		Parallel.For( 0, paths.Count, i =>
		{
			var w = Stopwatch.StartNew();
			var archive = new QarArchive( File.OpenRead( Path.Combine( dir, paths[i] ) ), paths[i] );
			named[i] = GameLayout.NameTppEntries( archive, names );
			archives[i] = archive;
			times[i] = w.ElapsedMilliseconds;
		} );

		var index = new FileIndex();
		for ( int i = 0; i < paths.Count; i++ )
		{
			index.Add( archives[i] );
			int count = archives[i].Entries.Count;
			Console.WriteLine( $"{game}: {paths[i],-40} {count,6} files  {Pct( named[i], count ),6} named  {times[i],5} ms" );
		}
		Console.WriteLine( $"{game}: opened {paths.Count} archives in {watch.ElapsedMilliseconds} ms" );
		return index;
	}

	static FileIndex OpenGz( string dir )
	{
		if ( !Directory.Exists( dir ) ) { Console.WriteLine( "gz: not installed" ); return null; }

		var watch = Stopwatch.StartNew();
		var lines = new List<string>();
		foreach ( var file in new[] { GameLayout.QarDictionary, GameLayout.GzsDictionary } )
			using ( var reader = File.OpenText( Dict( file ) ) ) lines.AddRange( GameLayout.Lines( reader ) );

		var index = new FileIndex();
		foreach ( var path in GameLayout.GzArchives( p => File.Exists( Path.Combine( dir, p ) ) ) )
		{
			var stream = File.OpenRead( Path.Combine( dir, path ) );
			if ( !G0sArchive.IsG0s( stream ) )
			{
				Console.WriteLine( $"gz: {path,-40} not an archive (skipped)" );
				stream.Dispose();
				continue;
			}

			var archive = new G0sArchive( stream, path );
			int named = archive.ApplyNames( lines );
			index.Add( archive );
			Console.WriteLine( $"gz: {path,-40} {archive.Entries.Count,6} files  {Pct( named, archive.Entries.Count ),6} named" );
		}
		Console.WriteLine( $"gz: opened {index.Archives.Count} archives in {watch.ElapsedMilliseconds} ms" );
		return index;
	}

	static string Pct( long part, long whole ) => whole == 0 ? "-" : (100.0 * part / whole).ToString( "0.0" ) + "%";

	static int Probe( string game, FileIndex index, NameDictionary names )
	{
		Console.WriteLine( $"{game}: {index.Count} visible files, {index.Named.Count} named ({Pct( index.Named.Count, index.Count )}), {index.Shadowed} copies hidden by higher priority archives" );

		if ( Env( "LIST" ) is { } filter )
		{
			int limit = int.TryParse( Env( "LIMIT" ), out var l ) ? l : 200;
			foreach ( var path in index.Named.Keys.Where( p => p.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0 ).OrderBy( p => p ).Take( limit ) )
				Console.WriteLine( $"{game}: {path}  [{index.Named[path].Archive.Name}]" );
			return 0;
		}

		if ( Env( "FPK" ) is { } fpkPath )
		{
			if ( !index.TryGet( fpkPath, out var location ) ) { Console.WriteLine( $"{game}: {fpkPath} not found" ); return 0; }
			var fpk = FpkFile.Read( location.Read() );
			int unnamed = fpk.ResolveNames( names );
			Console.WriteLine( $"{game}: {fpkPath}: {fpk.Type}, {fpk.Entries.Count} entries ({unnamed} unnamed), {fpk.References.Count} references" );
			foreach ( var entry in fpk.Entries ) Console.WriteLine( $"  {entry.Size,10}  {entry.Name ?? entry.StoredName}" );
			foreach ( var reference in fpk.References ) Console.WriteLine( $"  -> {reference}" );
			return 0;
		}

		if ( Env( "EXTRACT" ) is { } extract )
		{
			var outDir = Env( "OUT" ) ?? ".";
			var split = extract.Split( new[] { ':' }, 2 );
			if ( !index.TryGet( split[0], out var location ) ) { Console.WriteLine( $"{game}: {split[0]} not found" ); return 0; }
			var data = location.Read();
			var name = split[0];
			if ( split.Length == 2 )
			{
				var fpk = FpkFile.Read( data );
				fpk.ResolveNames( names );
				var entry = fpk.Entries.FirstOrDefault( e => string.Equals( e.Name, split[1], StringComparison.OrdinalIgnoreCase ) || (e.Name ?? "").EndsWith( split[1], StringComparison.OrdinalIgnoreCase ) );
				if ( entry == null ) { Console.WriteLine( $"{game}: {split[1]} not in {split[0]}" ); return 0; }
				data = fpk.ReadData( entry );
				name = entry.Name;
			}
			var target = Path.Combine( outDir, Path.GetFileName( name ) );
			File.WriteAllBytes( target, data );
			Console.WriteLine( $"{game}: wrote {data.Length} bytes to {target}" );
			return 0;
		}

		// File types of everything visible
		var types = index.Files.GroupBy( f => f.Entry.Extension ?? "?" ).OrderByDescending( g => g.Count() );
		Console.WriteLine( $"{game}: types: " + string.Join( ", ", types.Select( g => $"{g.Key} {g.Count()}" ) ) );

		// Each probe does nothing unless its own variable is set
		int failures = 0;
		failures += QarXmlProbe.Run( game, index, names );
		failures += IndexProbe.Run( game, index, names );
		failures += FtexProbe.Run( game, index, names );
		failures += FmdlProbe.Run( game, index, names );
		failures += PropProbe.Run( game, index, names );
		failures += FovaProbe.Run( game, index, names );
		failures += FoxDataProbe.Run( game, index, names );
		failures += TablesProbe.Run( game, index, names );
		failures += CharacterProbe.Run( game, index, names );
		failures += CatalogProbe.Run( game, index, names );
		failures += AttachProbe.Run( game, index, names );
		failures += DressProbe.Run( game, index, names );
		failures += MotionProbe.Run( game, index, names );
		failures += MotionCatalogProbe.Run( game, index, names );
		failures += PoseProbe.Run( game, index, names );
		failures += SensesProbe.Run( game, index, names );
		failures += VoiceProbe.Run( game, index, names );
		failures += SoundsProbe.Run( game, index, names );
		failures += TppSoundsProbe.Run( game, index, names );
		failures += CensusProbe.Run( game, index, names );
		failures += UavProbe.Run( game, index, names );
		failures += VfxProbe.Run( game, index, names );
		failures += WeaponProbe.Run( game, index, names );
		failures += LangProbe.Run( game, index, names );
		failures += VehicleProbe.Run( game, index, names );
		failures += AnimalProbe.Run( game, index, names );
		failures += VitalsProbe.Run( game, index, names );
		failures += SurviveWeaponsProbe.Run( game, index, names );
		failures += SurviveArmsProbe.Run( game, index, names );
		failures += MapProbe.Run( game, index, names );
		if ( Env( "READALL" ) == "1" ) failures += ReadAll( game, index, names );
		return failures;
	}

	/// <summary>Reads every visible file and every package's inner files, checking magics.</summary>
	static int ReadAll( string game, FileIndex index, NameDictionary names )
	{
		var watch = Stopwatch.StartNew();
		var files = index.Files.ToList();
		var checkedByType = new ConcurrentDictionary<string, int>();
		var badByType = new ConcurrentDictionary<string, int>();
		var innerByType = new ConcurrentDictionary<string, int>();
		var innerBad = new ConcurrentDictionary<string, int>();
		var mislabelled = new ConcurrentDictionary<string, int>();
		var errors = new ConcurrentBag<string>();
		long bytes = 0, packages = 0, innerFiles = 0;

		void Count( ConcurrentDictionary<string, int> map, string key ) => map.AddOrUpdate( key, 1, ( _, n ) => n + 1 );

		Parallel.ForEach( files, new ParallelOptions { MaxDegreeOfParallelism = 8 }, file =>
		{
			var ext = file.Entry.Extension ?? "?";
			byte[] data;
			try
			{
				data = file.Read();
			}
			catch ( Exception e )
			{
				Count( badByType, ext );
				errors.Add( $"{Label( file )}: read: {e.Message}" );
				return;
			}

			System.Threading.Interlocked.Add( ref bytes, data.Length );
			Count( checkedByType, ext );
			if ( Magic.Check( ext, data ) == false )
			{
				Count( badByType, ext );
				if ( errors.Count < 200 ) errors.Add( $"{Label( file )}: magic {Magic.Show( data )}" );
			}

			if ( ext != "fpk" && ext != "fpkd" ) return;
			try
			{
				var fpk = FpkFile.Read( data );
				fpk.ResolveNames( names );
				System.Threading.Interlocked.Increment( ref packages );
				foreach ( var entry in fpk.Entries )
				{
					System.Threading.Interlocked.Increment( ref innerFiles );
					var innerExt = entry.Extension ?? "?";
					Count( innerByType, innerExt );
					var inner = fpk.ReadData( entry );
					if ( Magic.Check( innerExt, inner ) == false )
					{
						// The game itself has a few files under the wrong extension (e.g. a fox2 named ".vfx"): note, don't fail
						if ( Magic.Identify( inner ) is { } actual )
						{
							Count( mislabelled, $"{innerExt} holding {actual}" );
							errors.Add( $"{Label( file )}:{entry.Name ?? entry.StoredName}: game data names it {innerExt} but it is {actual}" );
							continue;
						}
						Count( innerBad, innerExt );
						if ( errors.Count < 200 ) errors.Add( $"{Label( file )}:{entry.Name ?? entry.StoredName}: magic {Magic.Show( fpk.GetData( entry ).ToArray() )}" );
					}
				}
			}
			catch ( Exception e )
			{
				Count( badByType, ext + " (parse)" );
				errors.Add( $"{Label( file )}: fpk: {e.Message}" );
			}
		} );

		Console.WriteLine( $"{game}: read {files.Count} files, {bytes / (1024 * 1024)} MiB in {watch.Elapsed.TotalSeconds:0.0} s" );
		Console.WriteLine( $"{game}: per type (read / bad): " + string.Join( ", ", checkedByType.OrderByDescending( x => x.Value ).Select( x => $"{x.Key} {x.Value}/{(badByType.TryGetValue( x.Key, out var b ) ? b : 0)}" ) ) );
		foreach ( var bad in badByType.Where( x => !checkedByType.ContainsKey( x.Key ) ) ) Console.WriteLine( $"{game}: failed {bad.Key}: {bad.Value}" );
		Console.WriteLine( $"{game}: {packages} packages, {innerFiles} inner files; per type (count / bad): " + string.Join( ", ", innerByType.OrderByDescending( x => x.Value ).Take( 40 ).Select( x => $"{x.Key} {x.Value}/{(innerBad.TryGetValue( x.Key, out var b ) ? b : 0)}" ) ) );
		foreach ( var item in mislabelled ) Console.WriteLine( $"{game}: mislabelled in the game data: {item.Key} x{item.Value}" );
		foreach ( var error in errors.Take( 40 ) ) Console.WriteLine( $"{game}: ! {error}" );
		int failed = badByType.Values.Sum() + innerBad.Values.Sum();
		Console.WriteLine( $"{game}: {(failed == 0 ? "OK" : failed + " FAILURES")}" );
		return failed;
	}

	static string Label( FileLocation file ) => $"{file.Archive.Name}:{file.Entry.Name ?? file.Entry.Hash.ToString( "x16" )}";
}

/// <summary>Expected leading bytes per file type. Types without a fixed signature are not checked.</summary>
static class Magic
{
	static readonly Dictionary<string, string[]> Signatures = new Dictionary<string, string[]>
	{
		["fpk"] = new[] { "foxfpk" }, ["fpkd"] = new[] { "foxfpk" },
		["ftex"] = new[] { "FTEX" }, ["pftxs"] = new[] { "PFTX" }, ["sbp"] = new[] { "SBPL" }, ["bnk"] = new[] { "BKHD" },
		["wem"] = new[] { "RIFF" }, ["ffnt"] = new[] { "FXFT" }, ["fsm"] = new[] { "SYS ", "DEMO" }, ["sani"] = new[] { "DEMO" },
		["dat"] = new[] { "<?xml" }, ["fox"] = new[] { "<?xml" }, ["fstb"] = new[] { "FSTB" },
		["fmdl"] = new[] { "FMDL" }, ["fox2"] = new[] { "\xf2" + "box" }, ["fv2"] = new[] { "FOV2" }, ["fova"] = new[] { "FOVA" },
		["mog"] = new[] { "FOXM" }, ["lng"] = new[] { "LANG" }, ["uif"] = new[] { "UIF " }, ["frdv"] = new[] { "FRDV" },
		["grxla"] = new[] { "FGxL" }, ["vfx"] = new[] { "vfx" },
	};

	static readonly HashSet<string> Text = new HashSet<string> { "lua", "json", "xml", "txt" };

	/// <summary>True when the data matches, false when it doesn't, null when the type has no known signature.</summary>
	public static bool? Check( string ext, byte[] data )
	{
		if ( Text.Contains( ext ) )
		{
			// Plain text, or precompiled Lua bytecode
			if ( data.Length >= 4 && data[0] == 0x1B && data[1] == (byte)'L' ) return true;
			int n = Math.Min( data.Length, 512 );
			for ( int i = 0; i < n; i++ ) if ( data[i] == 0 ) return false;
			return true;
		}

		if ( !Signatures.TryGetValue( ext, out var options ) ) return null;
		foreach ( var option in options )
		{
			if ( data.Length < option.Length ) continue;
			bool match = true;
			for ( int i = 0; i < option.Length && match; i++ ) match = data[i] == (byte)option[i];
			if ( match ) return true;
		}
		return false;
	}

	/// <summary>The first type whose signature the data matches, or null.</summary>
	public static string Identify( byte[] data )
	{
		foreach ( var type in Signatures.Keys )
			if ( Check( type, data ) == true ) return type;
		return null;
	}

	public static string Show( byte[] data )
	{
		var builder = new StringBuilder();
		for ( int i = 0; i < Math.Min( 8, data.Length ); i++ ) builder.Append( data[i] >= 32 && data[i] < 127 ? ((char)data[i]).ToString() : $"\\x{data[i]:x2}" );
		return builder.ToString();
	}
}
