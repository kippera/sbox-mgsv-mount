using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// The mount's character list (CharacterCatalog): what the spawn menu will offer. Enabled with CATALOG=1.
///   CATALOG=1             build the catalogue as the mount does (soldier tables, then character .parts), time it, check
///                         it: unique ids, every model, variation and rig found, a body first, no two recipes alike; print
///                         counts per group and source, the problems, and a save/load round trip of the cached text
///   CATALOG_LIST=text     print every recipe whose id, title, group or source contains text ("all" for every one)
///   CATALOG_BUILD=n|text  also build recipes into merged models and ragdolls (CharacterBuilder, CharacterRagdoll): the
///                         first n, or those whose id or title contains text; exceptions, empty models and skeletons over
///                         256 bones fail
///   CATALOG_RENDER=a,b    write these recipes (ids or parts of ids, first match each) as OBJ + PNG for render.py into
///   CATALOG_OUT=dir       CATALOG_OUT (CharacterProbe's layout, plus "&lt;id&gt;_ragdoll.obj"). Never into the project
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

		var catalog = CharacterCatalog.Build( index, packages );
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
		Console.WriteLine( $"{game}: catalog: per group: " + string.Join( ", ", catalog.Recipes.GroupBy( r => r.Group ).OrderBy( g => g.Key ).Select( g => $"{g.Key} {g.Count()}" ) ) );

		// The cached form must come back the same
		watch.Restart();
		var saved = catalog.Save( "probe" );
		var loaded = CharacterCatalog.Load( saved, "probe" );
		bool same = loaded != null && loaded.Recipes.Count == catalog.Recipes.Count && loaded.Recipes.Zip( catalog.Recipes, ( a, b ) =>
			a.Id == b.Id && a.Title == b.Title && a.Group == b.Group && a.Rig == b.Rig && a.Source == b.Source
			&& a.Models.SequenceEqual( b.Models ) && a.Variations.SequenceEqual( b.Variations ) ).All( x => x );
		Console.WriteLine( $"{game}: catalog: saved {saved.Length / 1024} KB, reloaded in {watch.ElapsedMilliseconds} ms: {( same ? "same" : "DIFFERENT" )}; "
			+ $"wrong stamp {( CharacterCatalog.Load( saved, "other" ) == null ? "refused" : "ACCEPTED" )}" );
		if ( !same ) failures++;

		if ( Env( "CATALOG_LIST" ) is { } filter )
			foreach ( var recipe in catalog.Recipes.Where( r => filter == "all" || Contains( r.Id, filter ) || Contains( r.Title, filter ) || Contains( r.Group, filter ) || Contains( r.Source, filter ) ) )
			{
				Console.WriteLine( $"{game}: catalog: {recipe.Id}  \"{recipe.Title}\"  [{recipe.Group}]  rig {recipe.Rig ?? "-"}" );
				Console.WriteLine( $"{game}: catalog:     models {string.Join( " ", recipe.Models.Select( SoldierTables.Stem ) )}" );
				if ( recipe.Variations.Count > 0 ) Console.WriteLine( $"{game}: catalog:     variations {string.Join( " ", recipe.Variations.Select( SoldierTables.Stem ) )}" );
				Console.WriteLine( $"{game}: catalog:     from {recipe.Source}" );
			}

		var build = Env( "CATALOG_BUILD" );
		var render = Env( "CATALOG_RENDER" );
		if ( build != null || render != null )
		{
			var variations = game == "tpp" ? new FormVariationLibrary( index, packages ) : null;
			variations?.EnsureLoaded();
			var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() );
			var picked = new List<CharacterRecipe>();
			if ( build != null )
				picked.AddRange( int.TryParse( build, out int first ) ? catalog.Recipes.Take( first ) : catalog.Recipes.Where( r => Contains( r.Id, build ) || Contains( r.Title, build ) ) );
			var toRender = new List<CharacterRecipe>();
			if ( render != null )
				foreach ( var key in render.Split( ',' ) )
					if ( catalog.Recipes.FirstOrDefault( r => Contains( r.Id, key.Trim() ) ) is { } match ) { toRender.Add( match ); if ( !picked.Contains( match ) ) picked.Add( match ); }
					else { Console.WriteLine( $"{game}: catalog: ! no recipe matches '{key}'" ); failures++; }

			var library = new TextureLibrary( index, packages );
			long slowest = 0;
			string slowestId = null;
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
					if ( toRender.Contains( recipe ) && Env( "CATALOG_OUT" ) is { } outDir ) CharacterProbe.Export( recipe, geometry, ragdoll, library, outDir );
				}
				catch ( Exception e )
				{
					failures++;
					Console.WriteLine( $"{game}: catalog: ! {recipe.Id}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}" );
				}
			}
			if ( picked.Count > 0 ) Console.WriteLine( $"{game}: catalog: built {picked.Count} recipes; slowest {slowest} ms ({slowestId})" );
		}

		Console.WriteLine( $"{game}: catalog: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	static bool Contains( string text, string part ) => text != null && text.IndexOf( part, StringComparison.OrdinalIgnoreCase ) >= 0;
}
