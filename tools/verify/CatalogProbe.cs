using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// The mount's character list (CharacterCatalog): what the spawn menu will offer. Enabled with CATALOG=1.
///   CATALOG=1             build the catalogue as the mount does (soldier tables, then character .parts), time it, check
///                         it: unique ids, every model, variation and rig found, a body first, no two recipes alike; print
///                         counts per group and source, the problems, and a save/load round trip of the cached text
///   CATALOG_LIST=text     print every recipe whose id, title, group or source contains text ("all" for every one)
///   CATALOG_OUTFITS=1     (TPP) the player outfits' titles in the game's own words (OutfitNames, the R&amp;D suit rows'
///                         names from tpp_item); fails if one other than the hospital gown (sna1) and avatar (avm0) has none
///   CATALOG_ART=1|text    the chooser's pictures and names (MgsvBodyInfo, BodyArt): per body its picture (the first the
///                         game has, in this game's files), its kind, staff photo, suit swatch, name id and its English
///                         text, and whether it's a woman; counts per group; fails on a name id without text. text lists
///                         the bodies whose id contains it
///   CATALOG_BUILD=n|text  also build recipes into merged models and ragdolls (CharacterBuilder, CharacterRagdoll): the
///                         first n, "all", or those whose id or title contains text; exceptions, empty models and skeletons
///                         over 256 bones fail. TPP builds as the mount does: with the table dressing and connection-point
///                         attachments; each built line names the attached models and dressed pieces
///   CATALOG_TSV=path      with CATALOG_BUILD, write one line per built recipe to path.&lt;game&gt;.tsv (bones, triangles drawn
///                         by default, ground offset, box, solid points, ragdoll bodies and mass): diff two builds' outfits
///   CATALOG_RENDER=a,b    write these recipes (ids or parts of ids, first match each) as OBJ + PNG for render.py into
///   CATALOG_OUT=dir       CATALOG_OUT (CharacterProbe's layout, plus "&lt;id&gt;_ragdoll.obj"). Never into the project
///   CATALOG_HEADLESS=1    with CATALOG_BUILD, cut each person's head as "headless.vmdl" is made (CharacterHead): per person
///                         the triangles cut and kept, how deep and how high; fails on no head bone, nothing cut, a kept
///                         triangle the rule cuts, or a changed geometry. Renders also write "&lt;id&gt;_headless.obj"
/// Returns the number of failures.
/// </summary>
public static class CatalogProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "CATALOG" ) != "1" ) return 0;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		Console.WriteLine( $"{game}: catalog: package index {watch.ElapsedMilliseconds} ms" );

		// As the mount: TPP's table dressing gives the avatar its face and hair, and dresses pieces when building
		FormVariationLibrary variations = null;
		TextureLibrary library = new TextureLibrary( index, packages );
		TableDressing dressing = null;
		if ( game != "gz" )
		{
			variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			dressing = new TableDressing( index, packages, variations, library, SoldierTables.Read( index, new List<string>(), FoxContent.FromName( game ) ), FoxContent.FromName( game ) );
		}
		// GZ's .parts store hashed strings; the mount names them from the known paths (the builder needs them for connected models)
		FoxDataNames partsNames = null;
		if ( packages.Unnamed > 0 )
		{
			partsNames = new FoxDataNames();
			partsNames.AddKnownPaths( index, packages );
		}
		watch.Restart();
		var catalog = CharacterCatalog.Build( index, packages, partsNames, dressing, FoxContent.FromName( game ) );
		Console.WriteLine( $"{game}: catalog: built in {catalog.Milliseconds} ms: {catalog}" );
		foreach ( var problem in catalog.Problems.Distinct().Take( 30 ) ) Console.WriteLine( $"{game}: catalog: problem: {problem}" );

		int failures = 0;
		var ids = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var shapes = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		bool Found( string path ) => path != null && ( packages.TryGet( path, out _ ) || index.TryGet( path, out _ ) );
		foreach ( var recipe in catalog.Recipes )
		{
			void Fail( string why ) { failures++; Console.WriteLine( $"{game}: catalog: ! {recipe.Id}: {why}" ); }
			if ( !ids.Add( recipe.Id ) ) Fail( "duplicate id" );
			if ( string.IsNullOrEmpty( recipe.Title ) || string.IsNullOrEmpty( recipe.Group ) ) Fail( "no title or group" );
			foreach ( var model in recipe.Models ) if ( !Found( model ) ) Fail( "model not found: " + model );
			foreach ( var variation in recipe.Variations ) if ( !Found( variation ) ) Fail( "variation not found: " + variation );
			if ( recipe.Rig != null && !Found( recipe.Rig ) ) Fail( "rig not found: " + recipe.Rig );
			string shape = string.Join( ";", recipe.Models ) + "|" + string.Join( ";", recipe.Variations );
			if ( shapes.TryGetValue( shape, out var other ) ) Console.WriteLine( $"{game}: catalog: (note) {recipe.Id} is built like {other}" );
			else shapes[shape] = recipe.Id;
		}

		var covered = catalog.CoveredPieces();
		Console.WriteLine( $"{game}: catalog: {covered.Count} head, face and hair models covered by the people (kept off the Props page)" );
		if ( game == "survive" )
		{
			var shared = catalog.Recipes.Where( CharacterCatalog.IsSharedWithTpp ).ToList();
			Console.WriteLine( $"{game}: catalog: {shared.Count} listed by The Phantom Pain's mount when it is installed (CharacterCatalog.IsSharedWithTpp): "
				+ string.Join( " ", shared.Select( r => SoldierTables.Stem( r.Id ) ) ) );
		}
		Console.WriteLine( $"{game}: catalog: per group: " + string.Join( ", ", catalog.Recipes.GroupBy( r => r.Group ).OrderBy( g => g.Key ).Select( g => $"{g.Key} {g.Count()}" ) ) );

		// The cached form must come back the same
		watch.Restart();
		var saved = catalog.Save( "probe" );
		var loaded = CharacterCatalog.Load( saved, "probe" );
		bool same = loaded != null && loaded.Recipes.Count == catalog.Recipes.Count && loaded.Recipes.Zip( catalog.Recipes, ( a, b ) =>
			a.Id == b.Id && a.Title == b.Title && a.Group == b.Group && a.Rig == b.Rig && a.Source == b.Source && a.Portrait == b.Portrait && a.Female == b.Female
			&& a.Models.SequenceEqual( b.Models ) && a.Variations.SequenceEqual( b.Variations ) && a.Choices.SequenceEqual( b.Choices ) ).All( x => x );
		Console.WriteLine( $"{game}: catalog: saved {saved.Length / 1024} KB, reloaded in {watch.ElapsedMilliseconds} ms: {( same ? "same" : "DIFFERENT" )}; "
			+ $"wrong stamp {( CharacterCatalog.Load( saved, "other" ) == null ? "refused" : "ACCEPTED" )}" );
		if ( !same ) failures++;

		if ( Env( "CATALOG_LIST" ) is { } filter )
			foreach ( var recipe in catalog.Recipes.Where( r => filter == "all" || Contains( r.Id, filter ) || Contains( r.Title, filter ) || Contains( r.Group, filter ) || Contains( r.Source, filter ) ) )
			{
				Console.WriteLine( $"{game}: catalog: {recipe.Id}  \"{recipe.Title}\"  [{recipe.Group}]  rig {recipe.Rig ?? "-"}" );
				Console.WriteLine( $"{game}: catalog:     models {string.Join( " ", recipe.Models.Select( SoldierTables.Stem ) )}" );
				if ( recipe.Variations.Count > 0 ) Console.WriteLine( $"{game}: catalog:     variations {string.Join( " ", recipe.Variations.Select( SoldierTables.Stem ) )}" );
				if ( recipe.Choices.Count > 0 ) Console.WriteLine( $"{game}: catalog:     choices {string.Join( " ", recipe.Choices.Select( c => $"{c.Key}:{c.Value}" ) )}" );
				Console.WriteLine( $"{game}: catalog:     from {recipe.Source}" );
			}

		if ( Env( "CATALOG_ART" ) is { } artOf )
		{
			byte[] ReadFile( string path ) => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null;
			var suits = game == "tpp" ? WeaponTables.Read( ReadFile ).SuitNames : null;
			var text = LangTables.Load( packages, game == "gz", "eng" );
			foreach ( uint hash in BodyArt.CastNameHashes )
				if ( !text.ContainsKey( hash ) ) Console.WriteLine( $"{game}: catalog: art: (note) cast name {hash:x8} isn't in this game's text" );
			var counts = new SortedDictionary<string, int[]>();
			int womenCount = 0;
			foreach ( var recipe in catalog.Recipes.Where( r => r.Group is "Player outfits" or "Mother Base staff" or "Main characters" or "Soldiers" ) )
			{
				string stem = Path.GetFileName( recipe.Id );
				bool playerOutfit = recipe.Group == "Player outfits";
				var keys = BodyArt.SuitKeys( stem, Path.GetFileNameWithoutExtension( recipe.Models[0] ), playerOutfit ).ToList();
				var picture = BodyArt.Candidates( stem, keys, recipe.Portrait ).FirstOrDefault( c => Found( c.Path ) );
				string swatch = keys.Select( BodyArt.SuitIcon ).FirstOrDefault( Found );
				string portrait = Found( BodyArt.StaffPhoto( recipe.Portrait ) ) ? BodyArt.StaffPhoto( recipe.Portrait ) : null;
				string nameId = BodyArt.NameIdOf( stem, keys, suits, playerOutfit );
				string name = nameId is null ? null : text.TryGetValue( LangTables.HashOf( nameId ), out var t ) ? t : null;
				if ( nameId != null && name == null && !( game == "gz" && nameId.Length != 8 ) )
				{
					// (the cast's names missing from Ground Zeroes' text are noted above; MgsvLang reads The Phantom Pain's when it's mounted)
					if ( game == "tpp" ) { failures++; Console.WriteLine( $"{game}: catalog: art: ! {recipe.Id}: name {nameId} has no text" ); }
				}
				if ( recipe.Female ) womenCount++;
				if ( !counts.TryGetValue( recipe.Group, out var c ) ) counts[recipe.Group] = c = new int[6];
				c[0]++;
				if ( picture.Kind != BodyPictureKind.None ) c[(int)picture.Kind]++;
				if ( nameId != null ) c[5]++;
				if ( artOf != "1" && Contains( recipe.Id, artOf ) || artOf == "all" )
					Console.WriteLine( $"{game}: catalog: art: {recipe.Id}  {( recipe.Female ? "woman" : "man" )}  {picture.Kind} {( picture.Path is null ? "-" : Path.GetFileNameWithoutExtension( picture.Path ) )}"
						+ $"  photo {( portrait is null ? "-" : Path.GetFileNameWithoutExtension( portrait ) )}  swatch {( swatch is null ? "-" : Path.GetFileNameWithoutExtension( swatch ) )}  name {nameId ?? "-"} \"{name?.Replace( "\n", " " ) ?? "-"}\"" );
			}
			foreach ( var group in counts )
				Console.WriteLine( $"{game}: catalog: art: {group.Key}: {group.Value[0]} bodies: {group.Value[1]} swatches, {group.Value[2]} portraits, {group.Value[3]} plates, {group.Value[4]} photos, "
					+ $"{group.Value[0] - group.Value[1] - group.Value[2] - group.Value[3] - group.Value[4]} without; {group.Value[5]} named" );
			Console.WriteLine( $"{game}: catalog: art: {womenCount} women" );
		}

		if ( Env( "CATALOG_OUTFITS" ) != null && game == "tpp" )
		{
			byte[] Read( string path ) => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null;
			var tables = WeaponTables.Read( Read );
			var items = Read( WeaponCatalog.ItemNamesPath ) is { } lang ? LangFile.Read( lang ) : null;
			Console.WriteLine( $"{game}: catalog: outfits: {tables.SuitNames.Count} suit icon keys, {( items == null ? "no tpp_item" : items.Count + " item names" )}" );
			int named = 0, unnamed = 0;
			foreach ( var recipe in catalog.Recipes.Where( r => r.Group == "Player outfits" ) )
			{
				string body = Path.GetFileNameWithoutExtension( recipe.Models[0] );
				string name = items == null ? null : OutfitNames.For( body, tables.SuitNames, items.Get, items.Get );
				string stem = Path.GetFileName( recipe.Id );
				bool excused = body.StartsWith( "sna1", StringComparison.OrdinalIgnoreCase ) || body.StartsWith( "avm0", StringComparison.OrdinalIgnoreCase );
				if ( name != null ) named++;
				else if ( !excused ) { unnamed++; failures++; }
				Console.WriteLine( $"{game}: catalog: outfits: {stem} ({body}): {( name != null ? "\"" + OutfitNames.Title( OutfitNames.Labelled( name, stem ), stem ) + "\"" : excused ? "keeps \"" + recipe.Title + "\" (the game names it nowhere)" : "! no name; keeps \"" + recipe.Title + "\"" )}" );
			}
			Console.WriteLine( $"{game}: catalog: outfits: {named} named, {unnamed} not" );
		}

		var build = Env( "CATALOG_BUILD" );
		var render = Env( "CATALOG_RENDER" );
		if ( build != null || render != null )
		{
			var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault(), dressing, partsNames );
			var picked = new List<CharacterRecipe>();
			if ( build == "all" ) picked.AddRange( catalog.Recipes );
			else if ( build != null )
				picked.AddRange( int.TryParse( build, out int first ) ? catalog.Recipes.Take( first ) : catalog.Recipes.Where( r => Contains( r.Id, build ) || Contains( r.Title, build ) ) );
			var toRender = new List<CharacterRecipe>();
			if ( render != null )
				foreach ( var key in render.Split( ',' ) )
					if ( catalog.Recipes.FirstOrDefault( r => Contains( r.Id, key.Trim() ) ) is { } match ) { toRender.Add( match ); if ( !picked.Contains( match ) ) picked.Add( match ); }
					else { Console.WriteLine( $"{game}: catalog: ! no recipe matches '{key}'" ); failures++; }

			long slowest = 0;
			string slowestId = null;
			var headless = new HeadlessTally();
			var tsv = Env( "CATALOG_TSV" ) != null ? new StringBuilder() : null;
			foreach ( var recipe in picked )
			{
				watch.Restart();
				try
				{
					var geometry = builder.Build( recipe );
					var ragdoll = CharacterRagdoll.Build( geometry );
					long ms = watch.ElapsedMilliseconds;
					if ( ms > slowest ) { slowest = ms; slowestId = recipe.Id; }
					string verdict = geometry.IsEmpty ? "EMPTY" : geometry.Bones.Count > CharacterBuilder.MaxBones ? "TOO MANY BONES" : "ok";
					if ( verdict != "ok" ) failures++;
					Console.WriteLine( $"{game}: catalog: built {recipe.Id}: {verdict}, {geometry.Pieces.Count} pieces, {geometry.Bones.Count} bones, {geometry.Batches.Count} meshes, "
						+ $"{geometry.TriangleCount} triangles, height {( geometry.Max.Z - geometry.Min.Z ) * 0.0254f:0.00} m, ragdoll {ragdoll.Bodies.Count} bodies {ragdoll.TotalMass:0} kg, {ms} ms"
						+ ( geometry.Problems.Count > 0 ? "; " + string.Join( "; ", geometry.Problems.Distinct().Take( 3 ) ) : "" ) );
					var attached = geometry.Pieces.Where( p => p.AddedBy != null && p.AddedBy.StartsWith( "attachment", StringComparison.Ordinal ) ).Select( p => SoldierTables.Stem( p.Path ) ).ToList();
					var dressed = geometry.Pieces.Where( p => p.Variations.Any( v => v.StartsWith( "dressing", StringComparison.Ordinal ) ) ).Select( p => SoldierTables.Stem( p.Path ) ).ToList();
					if ( attached.Count + dressed.Count > 0 )
						Console.WriteLine( $"{game}: catalog:     {( attached.Count > 0 ? "attached " + string.Join( " ", attached ) : "" )}{( attached.Count > 0 && dressed.Count > 0 ? "; " : "" )}{( dressed.Count > 0 ? "dressed " + string.Join( " ", dressed ) : "" )}" );
					if ( geometry.BodyGroups.Count + geometry.MaterialGroups.Count > 0 )
						Console.WriteLine( $"{game}: catalog:     body groups: {( geometry.BodyGroups.Count > 0 ? string.Join( "; ", geometry.BodyGroups.Select( g => $"{g} ({g.Batches} meshes)" ) ) : "none" )}"
							+ $"; material groups: {( geometry.MaterialGroups.Count > 0 ? string.Join( ", ", geometry.MaterialGroups.Select( g => g.Name == geometry.DefaultMaterialGroup ? g.Name + " (built)" : g.Name ) ) : "none" )}" );
						// Random gear (as MgsvSoldier rolls it at spawn): a few seeded outfits
						var wardrobe = SoldierGear.Wardrobe( geometry );
						if ( wardrobe.Count > 0 )
						{
							var gearRandom = new Random( 1 );
							for ( int roll = 0; roll < 4; roll++ )
							{
								var picks = SoldierGear.Roll( wardrobe, new SoldierGear.Odds(), gearRandom.NextDouble );
								Console.WriteLine( $"{game}: catalog:     random gear {roll}: " + string.Join( ", ", picks.Select( p =>
									$"{p.Key} {geometry.BodyGroups.Find( g => g.Name == p.Key ).Choices[p.Value].Label}" ) ) );
							}
						}
					if ( tsv != null )
					{
						int defaultTriangles = geometry.Batches.Where( b => b.DrawnByDefault ).Sum( b => b.Mesh.Indices.Count / 3 );
						tsv.AppendLine( string.Join( "\t", recipe.Id, geometry.Bones.Count, defaultTriangles, geometry.GroundOffset.ToString( "0.000" ),
							geometry.Min.ToString(), geometry.Max.ToString(), geometry.SolidPoints.Count, ragdoll.Bodies.Count, ragdoll.TotalMass.ToString( "0.0" ) ) );
					}
					if ( toRender.Contains( recipe ) && Env( "CATALOG_OUT" ) is { } outDir ) CharacterProbe.Export( recipe, geometry, ragdoll, library, outDir );
					// Where the mount offers it: as player.ag, a person in a game with the player set (not Survive)
					if ( Env( "CATALOG_HEADLESS" ) == "1" && game != "survive" && MotionCatalog.ForPeople( MotionCatalog.SetFor( recipe, FoxContent.FromName( game ).Game ) ) )
						failures += Headless( game, recipe, geometry, ragdoll, library, toRender.Contains( recipe ) ? Env( "CATALOG_OUT" ) : null, headless );
				}
				catch ( Exception e )
				{
					failures++;
					Console.WriteLine( $"{game}: catalog: ! {recipe.Id}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}" );
				}
			}
			if ( picked.Count > 0 ) Console.WriteLine( $"{game}: catalog: built {picked.Count} recipes; slowest {slowest} ms ({slowestId})" );
			if ( headless.People > 0 )
				Console.WriteLine( $"{game}: catalog: headless: people {headless.People}, done {headless.Done}, left out {headless.People - headless.Done}; triangles cut {headless.Cut} (loose {headless.Islands}), "
					+ $"meshes gone {headless.Gone}, split {headless.Split}; deep (> 4 in): {string.Join( " ", headless.Deep )}; high (> 2 in): {string.Join( " ", headless.High )}" );
			if ( tsv != null ) File.WriteAllText( Env( "CATALOG_TSV" ) + "." + game + ".tsv", tsv.ToString() );
		}

		Console.WriteLine( $"{game}: catalog: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	static bool Contains( string text, string part ) => text != null && text.IndexOf( part, StringComparison.OrdinalIgnoreCase ) >= 0;

	sealed class HeadlessTally
	{
		public int People, Done, Cut, Islands, Gone, Split;
		public readonly List<string> Deep = new List<string>(), High = new List<string>();
	}

	/// <summary>The person's head cut as "headless.vmdl" is made, checked: returns the failures.</summary>
	static int Headless( string game, CharacterRecipe recipe, CharacterGeometry geometry, CharacterRagdoll ragdoll, TextureLibrary library, string outDir, HeadlessTally tally )
	{
		tally.People++;
		long Hash()
		{
			ulong h = 14695981039346656037UL;
			foreach ( var batch in geometry.Batches )
				foreach ( int i in batch.Mesh.Indices ) h = ( h ^ (uint)i ) * 1099511628211UL;
			return (long)h;
		}
		long before = Hash();
		int batches = geometry.Batches.Count, bones = geometry.Bones.Count;
		var cut = CharacterHead.Plan( geometry );
		string Fail( string why ) => $"{game}: catalog: headless: ! {recipe.Id}: {why}";
		if ( cut is null ) { Console.WriteLine( Fail( "no head bone" ) ); return 1; }
		if ( Hash() != before || geometry.Batches.Count != batches || geometry.Bones.Count != bones ) { Console.WriteLine( Fail( "the geometry changed" ) ); return 1; }
		if ( cut.Removed == 0 ) { Console.WriteLine( Fail( "nothing cut" ) ); return 1; }
		// Every kept triangle passes the rule
		var head = CharacterHead.HeadSet( geometry, out _ );
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var kept = cut.Indices[b];
			if ( kept is null ) continue;
			var shares = CharacterHead.Shares( geometry.Batches[b], head );
			for ( int i = 0; i + 2 < kept.Count; i += 3 )
				if ( ( shares[kept[i]] > CharacterHead.Share ? 1 : 0 ) + ( shares[kept[i + 1]] > CharacterHead.Share ? 1 : 0 ) + ( shares[kept[i + 2]] > CharacterHead.Share ? 1 : 0 ) >= CharacterHead.Corners )
				{ Console.WriteLine( Fail( $"mesh {b} keeps a head triangle" ) ); return 1; }
		}
		tally.Done++;
		tally.Cut += cut.Removed; tally.Islands += cut.Islands; tally.Gone += cut.BatchesGone; tally.Split += cut.BatchesSplit;
		if ( cut.Deepest > 4 ) tally.Deep.Add( $"{recipe.Id}={cut.Deepest:0.0}" );
		if ( cut.HighestKept > 2 ) tally.High.Add( $"{recipe.Id}={cut.HighestKept:0.0}" );
		Console.WriteLine( $"{game}: catalog: headless {recipe.Id}: cut {cut.Removed} (loose {cut.Islands}) of {cut.Removed + cut.Kept} triangles, {cut.BatchesGone} meshes gone, {cut.BatchesSplit} split, "
			+ $"deepest {cut.Deepest:0.0} in below the head joint, highest kept {( float.IsNegativeInfinity( cut.HighestKept ) ? "-" : cut.HighestKept.ToString( "0.0" ) )} in" );
		if ( Env( "CATALOG_HEADLESS_NOTES" ) == "1" ) foreach ( var note in cut.Notes ) Console.WriteLine( $"{game}: catalog:     {note}" );
		if ( outDir != null ) CharacterProbe.Export( recipe, geometry, ragdoll, library, outDir, cut.Indices, "_headless" );
		return 0;
	}
}