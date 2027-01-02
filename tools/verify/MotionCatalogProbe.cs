using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// The motion catalogue (MotionCatalog): which few clips each character gets baked. Enabled with MOTIONCAT=1.
///   MOTIONCAT=1             every set of this game: each clip found in its .mtar (index, frames, loop flag, how many of the
///                           layout's curves it animates), each archive's unit and segment counts against its .frig; then the
///                           character catalogue as the mount builds it: which set each recipe gets (counts per set) and the
///                           recipes with none. A missing archive or clip, a clip not flagged to loop, a rig mismatch fail
///   MOTIONCAT_LIST=text     also print the clips chosen for every recipe whose id, title or group contains text ("all")
///   MOTIONCAT_EVIDENCE=1    also read every .fox2 and list the .parts -> .mtar pairs the game's own entities make
///                           (TppAnimalParameter, TppWolfParameter ... partsFile with mtarFile / extensionMtarFile), and
///                           compare them with the catalogue's choice for each recipe made from those .parts
///   MOTIONCAT_SKELETON=1    also compare the bones of each rig-less recipe's main model with one model per rig (shared
///                           bone name hashes), to see which rig's clips could drive it
///   MOTIONCAT_CLIPS=text    list every clip of the archives whose path contains text: index, frames, looping units,
///   MOTIONCAT_DICT=file     animated segments, name (from a clip-name list, e.g. mgsv-lookup-strings' MtarTool
///                           mtar_dictionary.txt, or its PathCode64Gz list for GZ; unnamed clips show their hash)
/// Returns the number of failures.
/// </summary>
public static class MotionCatalogProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	static bool Contains( string text, string part ) => text != null && text.IndexOf( part, StringComparison.OrdinalIgnoreCase ) >= 0;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "MOTIONCAT" ) != "1" && Env( "MOTIONCAT_CLIPS" ) == null ) return 0;
		bool gz = game == "gz";
		var fox = FoxContent.FromName( game ).Game;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, gz ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		Console.WriteLine( $"{game}: motions: package index {watch.ElapsedMilliseconds} ms" );

		var archives = new Dictionary<string, MtarClipList>( StringComparer.OrdinalIgnoreCase );
		MtarClipList Archive( string path )
		{
			if ( archives.TryGetValue( path, out var cached ) ) return cached;
			byte[] data = Read( index, packages, path );
			MtarClipList list = null;
			if ( data != null )
			{
				try { list = MtarClipList.Read( data ); }
				catch ( InvalidDataException e ) { Console.WriteLine( $"{game}: motions: ! {path}: {e.Message}" ); }
			}
			archives[path] = list;
			return list;
		}

		int failures = 0;
		if ( Env( "MOTIONCAT_CLIPS" ) is { } clipFilter ) ListClips( game, packages, clipFilter );
		if ( Env( "MOTIONCAT" ) != "1" ) return failures;

		// 1. The sets: every clip present, looping, on the right rig
		foreach ( var set in MotionCatalog.SetsFor( fox ) )
		{
			Console.WriteLine( $"{game}: motions: set {set.Name}{( set.Base != null ? " (base " + set.Base + ")" : "" )}: {set.Description}" );
			// Every packed copy of the rig (packages can hold different copies of one path)
			var rigCounts = new List<(int Units, int Segments, string Package)>();
			if ( set.Rig != null )
			{
				var copies = packages.GetCopies( set.Rig );
				foreach ( var copy in copies.Count > 0 ? copies : ( packages.TryGet( set.Rig, out var first ) ? new[] { first } : Array.Empty<PackagedFile>() ) )
					if ( MotionCatalog.ReadRigCounts( packages.Read( copy ), out int u, out int g ) && !rigCounts.Any( c => c.Units == u && c.Segments == g ) )
						rigCounts.Add( (u, g, copy.Package.Path) );
				if ( rigCounts.Count == 0 ) { failures++; Console.WriteLine( $"{game}: motions: ! rig {set.Rig} not found or not a .frig" ); }
				else Console.WriteLine( $"{game}: motions:   rig {SoldierTables.Stem( set.Rig )}: " + string.Join( "; ", rigCounts.Select( c => $"{c.Units} units / {c.Segments} segments in {c.Package}" ) ) );
			}
			foreach ( var clip in set.Clips )
			{
				var list = Archive( clip.Mtar );
				if ( list == null ) { failures++; Console.WriteLine( $"{game}: motions: ! {clip.Role,-12} {clip.Mtar} not found" ); continue; }
				var info = list.Find( clip.Clip );
				if ( info == null ) { failures++; Console.WriteLine( $"{game}: motions: ! {clip.Role,-12} {clip.Name} not in {clip.Mtar} ({list.Clips.Count} clips)" ); continue; }
				// An archive made for the rig has its unit and segment counts (true for the human, dog, D-Dog and goat rigs;
				// the horse, zebra and bear archives differ from every copy of their .frig: noted, not failed)
				string rigNote = "";
				if ( rigCounts.Count > 0 )
					rigNote = rigCounts.Any( c => c.Units == list.UnitCount && c.Segments == list.SegmentCount ) ? "  rig counts match"
						: $"  (note) archive has {list.UnitCount} units / {list.SegmentCount} segments, unlike its rig";
				// The look-around plays only a couple of seconds of each side's clip, never reaching the end: unflagged is fine
				bool shortPlay = clip.Role == MotionRoles.Check || clip.Role == MotionRoles.CheckAlt;
				// TPP's cover fidget is looped on purpose (its first and last frames match; TPP has no looping cover idle)
				// And the player's slide in a box, for as long as it goes
				bool loopedByChoice = clip.Role == MotionRoles.CoverIdle || clip.Role == PlayerRoles.BoxDiveSlide
					// And firing a mounted gun and a mortar: round after round, each from the pose the last ended in
					|| clip.Role is MotionRoles.ManMortarFire or PlayerRoles.SeatManGunFire or PlayerRoles.SeatMortarFire;
				// A stretch of a longer clip, looped (Shagohod's drive): the stretch must lie inside the clip
				string loopNote = clip.IsRange ? clip.RangeEnd <= info.FrameCount ? $"  (frames {clip.RangeStart}-{clip.RangeEnd} of it, looped)" : $"  ! frames {clip.RangeStart}-{clip.RangeEnd} run past its end"
					: clip.HeldFrame >= 0 ? $"  (held: frame {Math.Min( clip.HeldFrame, info.FrameCount - 1 )} as a still pose)"
					: clip.Looping && !info.Loops ? shortPlay ? "  (not flagged to loop; played in short turns)"
					: loopedByChoice ? "  (not flagged to loop; looped by choice)" : "  ! not flagged to loop" : "";
				if ( loopNote.StartsWith( "  !" ) ) failures++;
				string curves = info.Segments > 0 ? $"{info.AnimatedSegments}/{info.Segments} curves" : $"{info.Units} units (FoxData layout)";
				Console.WriteLine( $"{game}: motions:   {clip.Role,-12} {clip.Name,-34} #{info.Index,-5} {info.FrameCount,5} frames, {info.LoopingUnits}/{info.Units} units loop, {curves}  [{Short( clip.Mtar )}, {list.Clips.Count} clips, {Size( index, packages, clip.Mtar )}]{rigNote}{loopNote}{( clip.FaceForward ? "  (root turned to face the front)" : "" )}" );
			}
		}

		// 1b. Survive's attacks (stage 3c): each attack's clip has the length its profile times the blow by
		if ( fox == FoxGame.Survive )
		{
			var attackSets = WandererProfiles.All.Select( p => (p.Set, (IEnumerable<SurviveAttack>)p.Attacks) )
				.Concat( BossProfiles.All.Select( p => (p.Key, (IEnumerable<SurviveAttack>)p.Value) ) );
			int checkedAttacks = 0;
			foreach ( var (setName, setAttacks) in attackSets )
				foreach ( var attack in setAttacks )
				{
					if ( attack.Role == null ) continue;
					MotionClipRef clip = null;
					for ( var s = MotionCatalog.Find( setName ); s != null && clip == null; s = MotionCatalog.Find( s.Base ) )
						clip = s.Clips.FirstOrDefault( c => c.Role == attack.Role );
					var info = clip != null ? Archive( clip.Mtar )?.Find( clip.Clip ) : null;
					checkedAttacks++;
					if ( info == null ) { failures++; Console.WriteLine( $"{game}: motions: ! attack {setName} {attack.Name}: no {attack.Role} clip found" ); continue; }
					if ( info.FrameCount != attack.Frames ) { failures++; Console.WriteLine( $"{game}: motions: ! attack {setName} {attack.Name}: {attack.Role} has {info.FrameCount} frames, the profile says {attack.Frames}" ); }
				}
			Console.WriteLine( $"{game}: motions: {checkedAttacks} attack clips checked against their archives" );
		}

		// 2. The character catalogue as the mount builds it, and the set each recipe gets
		var catalog = BuildCatalog( game, index, packages, out var partsNames );
		var perSet = new Dictionary<string, int>();
		var none = new List<CharacterRecipe>();
		foreach ( var recipe in catalog.Recipes )
		{
			var set = MotionCatalog.SetFor( recipe, fox );
			if ( set == null ) { none.Add( recipe ); continue; }
			perSet[set.Name] = perSet.TryGetValue( set.Name, out int n ) ? n + 1 : 1;
		}
		Console.WriteLine( $"{game}: motions: {catalog.Recipes.Count} recipes, {catalog.Recipes.Count - none.Count} with a set: " + string.Join( ", ", perSet.OrderByDescending( p => p.Value ).Select( p => $"{p.Key} {p.Value}" ) ) );
		var unused = MotionCatalog.SetsFor( fox ).Where( s => !perSet.ContainsKey( s.Name ) && !MotionCatalog.Sets.Any( o => o.Base == s.Name && perSet.ContainsKey( o.Name ) ) ).Select( s => s.Name ).ToList();
		if ( unused.Count > 0 ) Console.WriteLine( $"{game}: motions: sets no recipe gets: {string.Join( ", ", unused )}" );
		Console.WriteLine( $"{game}: motions: {none.Count} recipes with no set:" );
		foreach ( var recipe in none ) Console.WriteLine( $"{game}: motions:   {recipe.Id}  \"{recipe.Title}\"  [{recipe.Group}]  rig {recipe.Rig ?? "-"}" );

		if ( Env( "MOTIONCAT_LIST" ) is { } filter )
			foreach ( var recipe in catalog.Recipes.Where( r => filter == "all" || Contains( r.Id, filter ) || Contains( r.Title, filter ) || Contains( r.Group, filter ) ) )
			{
				var set = MotionCatalog.SetFor( recipe, fox );
				Console.WriteLine( $"{game}: motions: {recipe.Id}  [{recipe.Group}]  rig {SoldierTables.Stem( recipe.Rig ) ?? "-"}  -> {set?.Name ?? "(none)"}" );
				foreach ( var clip in MotionCatalog.ClipsFor( recipe, FoxContent.FromName( game ).Game ) ) Console.WriteLine( $"{game}: motions:     {clip.Role,-12} {clip.Source}" );
			}

		if ( Env( "MOTIONCAT_EVIDENCE" ) == "1" ) Evidence( game, packages, catalog, gz, partsNames );
		if ( Env( "MOTIONCAT_SKELETON" ) == "1" ) Skeletons( game, index, packages, catalog );

		Console.WriteLine( $"{game}: motions: {( failures == 0 ? "OK" : failures + " FAILURES" )} ({watch.ElapsedMilliseconds} ms)" );
		return failures;
	}

	/// <summary>The catalogue as the mount builds it (CatalogProbe does the same).</summary>
	static CharacterCatalog BuildCatalog( string game, FileIndex index, PackageIndex packages, out FoxDataNames partsNames )
	{
		TableDressing dressing = null;
		if ( game != "gz" )
		{
			var variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			dressing = new TableDressing( index, packages, variations, new TextureLibrary( index, packages ), SoldierTables.Read( index, new List<string>(), FoxContent.FromName( game ) ), FoxContent.FromName( game ) );
		}
		partsNames = null;
		if ( packages.Unnamed > 0 )
		{
			partsNames = new FoxDataNames();
			partsNames.AddKnownPaths( index, packages );
		}
		return CharacterCatalog.Build( index, packages, partsNames, dressing, FoxContent.FromName( game ) );
	}

	/// <summary>The game's own .parts -> .mtar pairs, from every .fox2, against the catalogue's choices (GZ's hashed strings are named from the known paths).</summary>
	static void Evidence( string game, PackageIndex packages, CharacterCatalog catalog, bool gz, FoxDataNames names )
	{
		var pairs = new Dictionary<string, SortedSet<string>>( StringComparer.OrdinalIgnoreCase );
		var classes = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var watch = Stopwatch.StartNew();
		int files = 0;
		foreach ( var file in packages.WithExtension( "fox2" ) )
		{
			FoxDataSet set;
			try { set = FoxDataSet.Read( packages.Read( file ), names ); }
			catch ( Exception e ) when ( e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException ) { continue; }
			files++;
			foreach ( var entity in set.Entities )
			{
				string parts = entity.GetString( "partsFile" );
				if ( string.IsNullOrEmpty( parts ) ) continue;
				foreach ( var property in new[] { "mtarFile", "extensionMtarFile" } )
				{
					string mtar = entity.GetString( property );
					if ( string.IsNullOrEmpty( mtar ) ) continue;
					if ( !pairs.TryGetValue( parts, out var list ) ) pairs[parts] = list = new SortedSet<string>( StringComparer.OrdinalIgnoreCase );
					list.Add( mtar );
					classes[parts] = entity.ClassName;
				}
			}
		}
		Console.WriteLine( $"{game}: motions: evidence: {pairs.Count} .parts paired with an .mtar in {files} .fox2 files ({watch.ElapsedMilliseconds} ms)" );
		foreach ( var pair in pairs.OrderBy( p => p.Key ) )
			Console.WriteLine( $"{game}: motions: evidence:   {SoldierTables.Stem( pair.Key ),-24} {classes[pair.Key],-28} {string.Join( ", ", pair.Value.Select( Short ) )}" );

		int agree = 0, differ = 0, unpaired = 0;
		foreach ( var recipe in catalog.Recipes )
		{
			string parts = recipe.Source?.Split( ';' )[0].Trim();
			if ( parts == null || !parts.EndsWith( ".parts", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !pairs.TryGetValue( parts, out var gameMtars ) ) { unpaired++; continue; }
			var chosen = MotionCatalog.ClipsFor( recipe, FoxContent.FromName( game ).Game ).Select( c => c.Mtar ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
			if ( chosen.Any( m => gameMtars.Contains( m ) ) ) { agree++; continue; }
			differ++;
			Console.WriteLine( $"{game}: motions: evidence: (note) {recipe.Id}: game pairs {string.Join( ", ", gameMtars.Select( Short ) )}; catalogue uses {( chosen.Count == 0 ? "nothing" : string.Join( ", ", chosen.Select( Short ) ) )}" );
		}
		Console.WriteLine( $"{game}: motions: evidence: recipes from paired .parts: {agree} use a paired archive, {differ} don't; {unpaired} .parts recipes have no pair in any .fox2" );
	}

	/// <summary>For rig-less recipes: the share of their main model's bones found in one model per rig.</summary>
	static void Skeletons( string game, FileIndex index, PackageIndex packages, CharacterCatalog catalog )
	{
		HashSet<ulong> Bones( string model )
		{
			var data = Read( index, packages, model );
			if ( data == null ) return null;
			try { return new HashSet<ulong>( FmdlFile.Read( data ).Bones.Select( b => b.NameHash ) ); }
			catch ( InvalidDataException ) { return null; }
		}
		var references = catalog.Recipes.Where( r => r.Rig != null ).GroupBy( r => r.Rig ).Select( g => (Rig: SoldierTables.Stem( g.Key ), Bones: Bones( g.First().Models[0] )) ).Where( r => r.Bones != null ).ToList();
		foreach ( var recipe in catalog.Recipes.Where( r => r.Rig == null ) )
		{
			var bones = Bones( recipe.Models[0] );
			if ( bones == null || bones.Count == 0 ) { Console.WriteLine( $"{game}: motions: skeleton: {recipe.Id}: no bones" ); continue; }
			var scores = references.Select( r => (r.Rig, Share: (double)r.Bones.Count( bones.Contains ) / r.Bones.Count) ).OrderByDescending( s => s.Share ).Take( 2 );
			Console.WriteLine( $"{game}: motions: skeleton: {recipe.Id,-48} {bones.Count,4} bones; rig models' bones present: {string.Join( ", ", scores.Select( s => $"{s.Rig} {s.Share:P0}" ) )}; set {MotionCatalog.SetFor( recipe, FoxContent.FromName( game ).Game )?.Name ?? "-"}" );
		}
	}

	static void ListClips( string game, PackageIndex packages, string filter )
	{
		var dict = new Dictionary<ulong, string>();
		if ( Env( "MOTIONCAT_DICT" ) is { } path )
			foreach ( var line in File.ReadAllLines( path ) )
			{
				if ( line.Length == 0 ) continue;
				dict[Hashing.HashFileName( line ) & Hashing.PathMask] = line;
				dict[Hashing.HashFileNameLegacy( line ) | ( 1UL << 63 )] = line;
			}
		foreach ( var file in packages.WithExtension( "mtar" ).Where( f => Contains( f.Path, filter ) ).OrderBy( f => f.Path ) )
		{
			MtarClipList list;
			try { list = MtarClipList.Read( packages.Read( file ) ); }
			catch ( InvalidDataException e ) { Console.WriteLine( $"{game}: motions: ! {file.Path}: {e.Message}" ); continue; }
			Console.WriteLine( $"{game}: motions: {file.Path}: version {list.Version}, flags 0x{list.Flags:x}, {list.UnitCount} units, {list.SegmentCount} segments, {list.Clips.Count} clips, {file.Size} bytes" );
			foreach ( var clip in list.Clips )
			{
				ulong key = list.LegacyNames ? ( clip.PathHash & 0xFFFFFFFFFFFF ) | ( 1UL << 63 ) : clip.PathHash & Hashing.PathMask;
				string name = dict.TryGetValue( key, out var known ) ? known : "0x" + clip.PathHash.ToString( "x16" );
				string curves = clip.Segments > 0 ? $"{clip.AnimatedSegments,3}/{clip.Segments}" : "   -";
				Console.WriteLine( $"{game}: motions:   #{clip.Index,-5} {clip.FrameCount,6} frames  loop {clip.LoopingUnits,3}/{clip.Units,-3}  curves {curves}  {name}" );
			}
		}
	}

	static byte[] Read( FileIndex index, PackageIndex packages, string path )
	{
		if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return index.TryGet( path, out var location ) ? location.Read() : null;
	}

	static string Size( FileIndex index, PackageIndex packages, string path )
	{
		long size = packages.TryGet( path, out var packaged ) ? packaged.Size : index.TryGet( path, out var location ) ? location.Entry.Size : 0;
		return size >= 1 << 20 ? $"{size / 1048576.0:0.0} MB" : $"{size / 1024} KB";
	}

	static string Short( string mtar ) => mtar.StartsWith( "/Assets/tpp/motion/mtar/", StringComparison.OrdinalIgnoreCase ) ? mtar.Substring( 24 ) : mtar;
}
