using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Form variations (.fv2 in TPP, .fova in GZ) and the colours they put on models. Enabled with FOVA=1.
///   FOVA=1              parse every variation (counts, failures, what they change, whether every swapped-in texture
///                       is found), then every model whose colour (Base_Tex_SRGB) or Layer_Tex_SRGB is the flat-white
///                       placeholder: which default variation FormVariationLibrary picks and whether it replaces the
///                       placeholder with a real, findable texture; counts of fixed and unfixed models
///   FOVA_FILTER=text    only models whose path contains text (the variation summary still covers every file)
///   FOVA_LIST=1         one line per placeholder model: white slots, default variation and rule, fixed or why not
///   FOVA_MODEL=text     per model whose path contains text: materials and their textures, every variation in its
///                       folder that targets it, and the default's textures with where each is read from
///   FOVA_TEX=dir        with FOVA_MODEL: write each such model's default colour textures (Base/Layer/LayerMask) as
///                       DDS into dir, for QA renders outside the project (never into it; game data stays private)
///   FOVA_DUMP=text      print every variation whose path contains text, with role and texture names
///   FOVA_EVIDENCE=1     check the default rule against the game's own pairing: read every .fpkd's .fox2/.parts and
///                       every archive .lua, take the .fv2/.fova paths each lists in order and the models it names
///                       (directly or through a .parts), and count, per model, which variation each lists first that
///                       targets the model (one under "/default/" first); then compare with the rule for every model
///                       the rule gives a default to and every placeholder model (slow: unpacks every .fpkd)
///   FOVA_GREP=a,b       print where texts occur in every .fpkd's files (scripts decrypted) and every archive .lua
///                       (FOVA_GREP_EXT=fpkd,fpk to search other package types too)
/// Returns the number of variations that failed to parse.
/// </summary>
public static class FovaProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	static bool IsFlat( string path ) => path != null && path.IndexOf( "/flat/", StringComparison.OrdinalIgnoreCase ) >= 0;

	static bool IsFlatWhite( string path ) => path != null && path.IndexOf( "cm_flat_white", StringComparison.OrdinalIgnoreCase ) >= 0;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "FOVA" ) != "1" ) return 0;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out var errors, ( n, body ) => Parallel.For( 0, n, body ) );
		Console.WriteLine( $"{game}: fova: package index {watch.ElapsedMilliseconds} ms" );

		watch.Restart();
		var library = new FormVariationLibrary( index, packages, names );
		library.EnsureLoaded();
		var all = library.Variations;
		int failed = all.Count( v => v.Error != null );
		Console.WriteLine( $"{game}: fova: {all.Count} variations ({string.Join( ", ", all.Where( v => v.Data != null ).GroupBy( v => v.Data.Magic ).Select( g => $"{g.Count()} {g.Key}" ) )}) listed and parsed in {watch.ElapsedMilliseconds} ms, {failed} failed" );
		foreach ( var v in all.Where( v => v.Error != null ) ) Console.WriteLine( $"{game}: fova: FAIL {v.Path}: {v.Error}" );

		if ( Env( "FOVA_GREP" ) is { } grep ) { Grep( index, names, grep.Split( ',' ) ); return failed; }

		Summary( game, library, all );
		var dump = Env( "FOVA_DUMP" );
		if ( dump != null )
			foreach ( var v in all.Where( v => v.Data != null && v.Path.IndexOf( dump, StringComparison.OrdinalIgnoreCase ) >= 0 ) )
				Dump( library, v );

		var census = Census( game, index, packages, library );
		if ( Env( "FOVA_EVIDENCE" ) == "1" ) Evidence( game, index, names, packages, library, census );
		return failed;
	}

	/// <summary>What the variations hold, and whether every texture they swap in can be found.</summary>
	static void Summary( string game, FormVariationLibrary library, IReadOnlyList<FormVariationRef> all )
	{
		var parsed = all.Where( v => v.Data != null ).ToList();
		int withChoices = parsed.Count( v => v.Data.Choices.Count > 0 );
		int withAttach = parsed.Count( v => v.Data.AllChanges.Any( c => c.Attachments.Count > 0 ) );
		int withGroups = parsed.Count( v => v.Data.AllChanges.Any( c => c.HideMeshGroups.Count + c.ShowMeshGroups.Count > 0 ) );
		int withSwaps = parsed.Count( v => v.Data.AllChanges.Any( c => c.Textures.Count > 0 ) );
		int withParams = parsed.Count( v => v.Data.MaterialParameters.Count > 0 );
		Console.WriteLine( $"{game}: fova: {withSwaps} swap textures, {withGroups} hide/show mesh groups, {withAttach} attach models, {withChoices} have choices, {withParams} have material parameters" );
		var kinds = parsed.SelectMany( v => v.Data.Choices ).GroupBy( c => $"kind {c.Kind} flag {c.Flag}" ).OrderByDescending( g => g.Count() );
		Console.WriteLine( $"{game}: fova: choices: {string.Join( ", ", kinds.Take( 12 ).Select( g => $"{g.Key} x{g.Count()}" ) )}" );

		// Every distinct (variation, texture) pair: where it is read from
		var origins = new ConcurrentDictionary<string, int>();
		var missing = new ConcurrentBag<string>();
		int swaps = 0;
		Parallel.ForEach( parsed, new ParallelOptions { MaxDegreeOfParallelism = 8 }, v =>
		{
			var seen = new HashSet<string>();
			foreach ( var change in v.Data.AllChanges )
				foreach ( var swap in change.Textures )
				{
					if ( swap.IsParameter ) { origins.AddOrUpdate( "parameter swaps (no texture)", 1, ( _, n ) => n + 1 ); continue; }
					if ( !seen.Add( swap.TexturePath ?? swap.TextureHash.ToString( "x16" ) ) ) continue;
					Interlocked.Increment( ref swaps );
					var source = library.FindTexture( swap, v, null );
					string kind = source == null ? "NOT FOUND" : source.Location != null ? "archive" : source.Packaged != null ? "package" : "pftxs next to the variation's package";
					origins.AddOrUpdate( kind, 1, ( _, n ) => n + 1 );
					if ( source == null ) missing.Add( $"{v.Path}: {swap.TexturePath ?? library.NameOf( swap.TextureHash ) ?? swap.TextureHash.ToString( "x16" )}" );
				}
		} );
		Console.WriteLine( $"{game}: fova: {swaps} distinct swapped-in textures per variation: {string.Join( ", ", origins.OrderByDescending( p => p.Value ).Select( p => $"{p.Value} {p.Key}" ) )}" );
		foreach ( var line in missing.OrderBy( l => l ).Take( 8 ) ) Console.WriteLine( $"{game}: fova:   not found: {line}" );
	}

	sealed class CensusRow
	{
		public string Path;
		public PackagedFile File;
		public FmdlFile Model;
		public List<string> WhiteBase = new List<string>(), WhiteLayer = new List<string>();
		public FovaDefault Default;
		public bool FixesBase, FixesLayer;
		public string Why;
	}

	/// <summary>Every model, its flat-white colour slots and what the default variation does about them.</summary>
	static List<CensusRow> Census( string game, FileIndex index, PackageIndex packages, FormVariationLibrary library )
	{
		var filter = Env( "FOVA_FILTER" );
		var detail = Env( "FOVA_MODEL" );
		var texDir = Env( "FOVA_TEX" );
		var fmdlNames = FmdlNames.CreateDefault();
		var textures = new TextureLibrary( index, packages );
		var models = packages.WithExtension( "fmdl" ).Where( f => filter == null || f.Path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0 ).ToList();
		var rows = new ConcurrentBag<CensusRow>();
		int withDefault = 0;
		var watch = Stopwatch.StartNew();
		Parallel.ForEach( models, new ParallelOptions { MaxDegreeOfParallelism = 8 }, file =>
		{
			FmdlFile model;
			try { model = FmdlFile.Read( packages.ReadMemory( file ).Span, fmdlNames ); }
			catch ( Exception ) { return; }
			var row = new CensusRow { Path = file.Path, File = file, Model = model };
			for ( int m = 0; m < model.Materials.Count; m++ )
				foreach ( var slot in model.Materials[m].Textures )
				{
					if ( slot.Role != "Base_Tex_SRGB" && slot.Role != "Layer_Tex_SRGB" ) continue;
					var texture = model.Textures[slot.Texture];
					if ( !IsFlatWhite( texture.FtexPath ?? library.NameOf( texture.PathHash ) ) ) continue;
					( slot.Role == "Base_Tex_SRGB" ? row.WhiteBase : row.WhiteLayer ).Add( m + ":" + slot.Role );
				}
			row.Default = library.FindDefault( file.Path, model, file.Package );
			if ( row.Default != null ) Interlocked.Increment( ref withDefault );
			row.FixesBase = row.WhiteBase.Count > 0 && row.WhiteBase.All( s => Fixes( row.Default, s ) );
			row.FixesLayer = row.WhiteLayer.Count > 0 && row.WhiteLayer.All( s => Fixes( row.Default, s ) );
			if ( row.Default == null ) row.Why = model.Materials.Any( m => library.SwapsFor( (uint)m.NameHash ).Count > 0 ) ? "no variation in its folder targets it (only other models' variations share its material names)" : "no variation targets its materials";
			else if ( row.WhiteBase.Count > 0 && !row.FixesBase ) row.Why = "default leaves a white base";
			rows.Add( row );
			if ( detail != null && file.Path.IndexOf( detail, StringComparison.OrdinalIgnoreCase ) >= 0 ) lock ( rows ) Detail( library, textures, row, texDir );
		} );
		var list = rows.OrderBy( r => r.Path, StringComparer.Ordinal ).ToList();
		Console.WriteLine( $"{game}: fova: {list.Count} models read in {watch.ElapsedMilliseconds} ms; the rule gives {withDefault} of them a default variation" );
		Console.WriteLine( $"{game}: fova: default rules used: {string.Join( ", ", list.Where( r => r.Default != null ).GroupBy( r => r.Default.Rule ).OrderByDescending( g => g.Count() ).Select( g => $"{g.Count()} {g.Key}" ) )}" );

		// Do the variations' names match the models'? Material and mesh group StrCode32s against every model's (unfiltered runs only)
		if ( filter == null )
		{
			var materialCodes = new HashSet<uint>( list.SelectMany( r => r.Model.Materials.Select( m => (uint)m.NameHash ) ) );
			var groupCodes = new HashSet<uint>( list.SelectMany( r => r.Model.MeshGroups.Select( g => (uint)g.NameHash ) ) );
			var changes = library.Variations.Where( v => v.Data != null ).SelectMany( v => v.Data.AllChanges ).ToList();
			var swapMaterials = changes.SelectMany( c => c.Textures.Select( t => t.Material ) ).Distinct().ToList();
			var groups = changes.SelectMany( c => c.HideMeshGroups.Concat( c.ShowMeshGroups ) ).Distinct().ToList();
			Console.WriteLine( $"{game}: fova: names: {swapMaterials.Count( materialCodes.Contains )} of {swapMaterials.Count} swapped material names and {groups.Count( groupCodes.Contains )} of {groups.Count} mesh group names match a model's" );
		}

		var white = list.Where( r => r.WhiteBase.Count + r.WhiteLayer.Count > 0 ).ToList();
		var whiteBase = white.Where( r => r.WhiteBase.Count > 0 ).ToList();
		var layerOnly = white.Where( r => r.WhiteBase.Count == 0 ).ToList();
		Console.WriteLine( $"{game}: fova: {white.Count} models have a flat-white Base_Tex_SRGB or Layer_Tex_SRGB" );
		Console.WriteLine( $"{game}: fova:   {whiteBase.Count} with a white Base_Tex_SRGB: {whiteBase.Count( r => r.FixesBase )} fixed by the default variation, "
			+ $"{whiteBase.Count( r => r.Default != null && !r.FixesBase )} have a default that leaves a white base, {whiteBase.Count( r => r.Default == null )} have no default" );
		Console.WriteLine( $"{game}: fova:   {layerOnly.Count} with only a white Layer_Tex_SRGB (harmless: a white layer multiplies by 1): {layerOnly.Count( r => r.FixesLayer )} get a real layer from the default, "
			+ $"{layerOnly.Count( r => r.Default != null && !r.FixesLayer )} have a default that keeps it white, {layerOnly.Count( r => r.Default == null )} have no default" );
		foreach ( var group in whiteBase.Where( r => !r.FixesBase ).GroupBy( r => r.Why ) )
			Console.WriteLine( $"{game}: fova:   white base not fixed ({group.Key}): {group.Count()}: {string.Join( " ", group.Take( 12 ).Select( r => Stem( r.Path ) ) )}{( group.Count() > 12 ? " ..." : "" )}" );

		if ( Env( "FOVA_LIST" ) == "1" )
			foreach ( var r in white )
				Console.WriteLine( $"{game}: fova: WHITE {r.Path}  base [{string.Join( ",", r.WhiteBase.Select( s => s.Split( ':' )[0] ) )}] layer [{string.Join( ",", r.WhiteLayer.Select( s => s.Split( ':' )[0] ) )}]  "
					+ ( r.Default == null ? $"no default ({r.Why})" : $"{Stem( r.Default.Variation.Path )} ({r.Default.Rule}){( r.WhiteBase.Count > 0 ? r.FixesBase ? " fixes base" : " BASE STAYS WHITE" : "" )}{( r.WhiteLayer.Count > 0 ? r.FixesLayer ? " fixes layer" : " layer stays white" : "" )}" ) );
		return list;
	}

	/// <summary>True when the default puts a real (not flat), findable texture into the slot "material:role".</summary>
	static bool Fixes( FovaDefault result, string slot )
	{
		if ( result == null ) return false;
		var parts = slot.Split( ':' );
		int material = int.Parse( parts[0] );
		FovaTexture last = null;
		foreach ( var texture in result.Textures )
			if ( texture.Material == material && texture.Role == parts[1] ) last = texture;
		return last != null && last.Source != null && !IsFlat( last.Path ?? last.Source.Path );
	}

	static string Stem( string path ) => path.Substring( path.LastIndexOf( '/' ) + 1 );

	static void Detail( FormVariationLibrary library, TextureLibrary textures, CensusRow row, string texDir )
	{
		var model = row.Model;
		Console.WriteLine( $"== model {row.Path} [{row.File.Package.Label}] variation folder {FormVariationLibrary.VariationFolder( row.Path )}" );
		var folder = FormVariationLibrary.VariationFolder( row.Path ) ?? "\0";
		for ( int m = 0; m < model.Materials.Count; m++ )
		{
			var material = model.Materials[m];
			Console.WriteLine( $"   material {m} {material.Name ?? material.NameHash.ToString( "x12" )} (StrCode32 {(uint)material.NameHash:x8}) {material.Shader} {material.Technique}" );
			foreach ( var slot in material.Textures )
			{
				var texture = model.Textures[slot.Texture];
				Console.WriteLine( $"     {slot.Role ?? slot.RoleHash.ToString( "x" ),-22} {texture.FtexPath ?? library.NameOf( texture.PathHash ) ?? texture.PathHash.ToString( "x16" )}" );
			}
			var hits = library.SwapsFor( (uint)material.NameHash );
			var inFolder = hits.Where( h => h.Variation.Path.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) ).Select( h => Stem( h.Variation.Path ) ).Distinct().ToList();
			Console.WriteLine( $"     targeted by {hits.Select( h => h.Variation ).Distinct().Count()} variations, {inFolder.Count} in its folder: {string.Join( " ", inFolder.Take( 16 ) )}{( inFolder.Count > 16 ? " ..." : "" )}" );
		}
		var result = row.Default;
		if ( result == null ) { Console.WriteLine( $"   default: none ({row.Why})" ); return; }
		Console.WriteLine( $"   default: {result.Variation.Path} ({result.Rule}), read from {result.Variation.File?.Package.Label ?? result.Variation.Location?.Archive.Name}" );
		foreach ( var t in result.Textures )
			Console.WriteLine( $"     material {t.Material} {t.Role,-22} {t.Path ?? t.Hash.ToString( "x16" )}  @ {t.Source?.Origin ?? "NOT FOUND"}" );
		foreach ( var p in result.Parameters ) Console.WriteLine( $"     material {p.Material} {p.Role,-22} = {p.Value}" );
		string Group( uint code )
		{
			int g = model.MeshGroups.FindIndex( x => (uint)x.NameHash == code );
			if ( g < 0 ) return code.ToString( "x8" ) + " (not in the model)";
			var group = model.MeshGroups[g];
			return $"{group.Name ?? code.ToString( "x8" )} (group {g}, {( group.Invisible ? "hidden" : "visible" )} by default, {group.Meshes.Count} meshes)";
		}
		if ( result.HideMeshGroups.Count + result.ShowMeshGroups.Count > 0 )
			Console.WriteLine( $"     mesh groups: hide [{string.Join( ", ", result.HideMeshGroups.Select( Group ) )}] show [{string.Join( ", ", result.ShowMeshGroups.Select( Group ) )}]" );

		if ( texDir == null ) return;
		Directory.CreateDirectory( texDir );
		foreach ( var t in result.Textures.Where( t => t.Source != null && ( t.Role.StartsWith( "Base_Tex" ) || t.Role.StartsWith( "Layer" ) ) ) )
		{
			try
			{
				var dds = textures.ToDds( t.Source, 1024, out _ );
				if ( dds == null ) continue;
				var target = Path.Combine( texDir, $"{Path.GetFileNameWithoutExtension( row.Path )}__m{t.Material}_{t.Role}__{Path.GetFileNameWithoutExtension( t.Path ?? t.Hash.ToString( "x16" ) )}.dds" );
				File.WriteAllBytes( target, dds );
				Console.WriteLine( $"     wrote {target}" );
			}
			catch ( Exception e ) { Console.WriteLine( $"     texture {t.Path}: {e.Message}" ); }
		}
	}

	/// <summary>Searches every .fpkd's files (scripts decrypted) and every archive .lua for texts.</summary>
	static void Grep( FileIndex index, NameDictionary names, string[] texts )
	{
		var needles = texts.Select( t => Encoding.ASCII.GetBytes( t ) ).ToArray();
		var hits = new ConcurrentBag<string>();
		ForEachDataFile( index, names, ( where, data ) =>
		{
			for ( int n = 0; n < needles.Length; n++ )
			{
				int from = 0, count = 0;
				while ( count < 6 )
				{
					int i = data.AsSpan( from ).IndexOf( needles[n] );
					if ( i < 0 ) break;
					int at = from + i;
					int start = Math.Max( 0, at - 120 ), end = Math.Min( data.Length, at + needles[n].Length + 120 );
					var context = new string( Encoding.ASCII.GetString( data, start, end - start ).Select( ch => ch < 32 || ch > 126 ? '.' : ch ).ToArray() );
					hits.Add( $"GREP {texts[n]} in {where} @{at}: {context}" );
					from = at + needles[n].Length;
					count++;
				}
			}
		}, hits );
		foreach ( var hit in hits.OrderBy( h => h ) ) Console.WriteLine( hit );
	}

	/// <summary>Runs <paramref name="body"/> on every file of every .fpkd (or FOVA_GREP_EXT package types) and every archive .lua.</summary>
	static void ForEachDataFile( FileIndex index, NameDictionary names, Action<string, byte[]> body, ConcurrentBag<string> errors )
	{
		var exts = ( Env( "FOVA_GREP_EXT" ) ?? "fpkd" ).Split( ',' );
		var locations = index.Files.Where( f => exts.Contains( f.Entry.Extension ) || f.Entry.Extension == "lua" ).ToList();
		Parallel.ForEach( locations, new ParallelOptions { MaxDegreeOfParallelism = 8 }, location =>
		{
			try
			{
				var data = location.Read();
				string label = location.Entry.Name ?? location.Entry.Hash.ToString( "x16" );
				if ( !FpkFile.IsFpk( data ) ) { body( label, data ); return; }
				var fpk = FpkFile.Read( data );
				fpk.ResolveNames( names );
				foreach ( var entry in fpk.Entries ) body( label + ":" + ( entry.Name ?? entry.StoredName ), fpk.ReadData( entry ) );
			}
			catch ( Exception e ) { errors.Add( $"error {location.Entry.Name}: {e.Message}" ); }
		} );
	}

	static readonly Regex PathPattern = new Regex( @"/Assets/[A-Za-z0-9_/\.\-]+?\.(fv2|fova|fmdl|parts)(?![A-Za-z])", RegexOptions.Compiled );

	/// <summary>The game's own pairing of models and variations, from .fox2/.parts/.lua path lists, against the rule.</summary>
	static void Evidence( string game, FileIndex index, NameDictionary names, PackageIndex packages, FormVariationLibrary library, List<CensusRow> census )
	{
		var watch = Stopwatch.StartNew();
		var units = new ConcurrentBag<(string Where, List<string> Paths)>();
		var errors = new ConcurrentBag<string>();
		ForEachDataFile( index, names, ( where, data ) =>
		{
			string ext = where.Substring( where.LastIndexOf( '.' ) + 1 );
			if ( ext != "fox2" && ext != "parts" && ext != "lua" ) return;
			string text = Encoding.Latin1.GetString( data );
			if ( ext == "lua" )
			{
				// Each innermost {...} of a Lua table is its own unit (a ChimeraPartsPackageTable row, a soldier table entry)
				foreach ( Match group in Regex.Matches( text, @"\{[^{}]*\}" ) )
				{
					var paths = PathPattern.Matches( group.Value ).Select( m => m.Value ).ToList();
					if ( paths.Count > 1 ) units.Add( (where, paths) );
				}
				return;
			}
			var list = PathPattern.Matches( text ).Select( m => m.Value ).ToList();
			if ( list.Count > 0 ) units.Add( (where, list) );
		}, errors );

		// .parts → the models it names
		var partsModels = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var unit in units.Where( u => u.Where.EndsWith( ".parts", StringComparison.OrdinalIgnoreCase ) ) )
		{
			string parts = unit.Where.Substring( unit.Where.IndexOf( ':' ) + 1 );
			if ( !partsModels.TryGetValue( parts, out var models ) ) partsModels[parts] = models = new List<string>();
			models.AddRange( unit.Paths.Where( p => p.EndsWith( ".fmdl", StringComparison.OrdinalIgnoreCase ) ) );
		}

		var byPath = census.ToDictionary( r => r.Path, StringComparer.OrdinalIgnoreCase );
		var variationsByPath = library.Variations.Where( v => v.Data != null ).GroupBy( v => v.Path, StringComparer.OrdinalIgnoreCase ).ToDictionary( g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase );
		var votes = new Dictionary<string, Dictionary<string, int>>( StringComparer.OrdinalIgnoreCase );
		var sources = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		int unitsWithBoth = 0;
		foreach ( var unit in units )
		{
			var fovas = unit.Paths.Where( p => p.EndsWith( ".fv2", StringComparison.OrdinalIgnoreCase ) || p.EndsWith( ".fova", StringComparison.OrdinalIgnoreCase ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
			if ( fovas.Count == 0 ) continue;
			var models = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var p in unit.Paths )
			{
				if ( p.EndsWith( ".fmdl", StringComparison.OrdinalIgnoreCase ) ) models.Add( p );
				else if ( p.EndsWith( ".parts", StringComparison.OrdinalIgnoreCase ) && partsModels.TryGetValue( p, out var pm ) ) models.UnionWith( pm );
			}
			if ( models.Count == 0 ) continue;
			unitsWithBoth++;
			foreach ( var modelPath in models )
			{
				if ( !byPath.TryGetValue( modelPath, out var row ) ) continue;
				var materials = new HashSet<uint>( row.Model.Materials.Select( m => (uint)m.NameHash ) );
				var targeting = fovas.Where( f => variationsByPath.TryGetValue( f, out var v ) && v.Data.AllChanges.Any( c => c.Textures.Any( s => materials.Contains( s.Material ) ) ) ).ToList();
				if ( targeting.Count == 0 ) continue;
				string pick = targeting.FirstOrDefault( f => f.IndexOf( "/default/", StringComparison.OrdinalIgnoreCase ) >= 0 ) ?? targeting[0];
				if ( !votes.TryGetValue( modelPath, out var tally ) ) votes[modelPath] = tally = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
				tally[pick] = tally.TryGetValue( pick, out var n ) ? n + 1 : 1;
				if ( !sources.ContainsKey( modelPath + "|" + pick ) ) sources[modelPath + "|" + pick] = unit.Where;
			}
		}
		Console.WriteLine( $"{game}: fova: evidence: {units.Count} path lists read in {watch.Elapsed.TotalSeconds:0.0} s ({errors.Count} errors), {unitsWithBoth} name both a model and variations; {votes.Count} models get a variation from them" );

		int agree = 0, disagree = 0, ruleOnly = 0, evidenceOnly = 0;
		var lines = new List<string>();
		foreach ( var row in census )
		{
			votes.TryGetValue( row.Path, out var tally );
			bool white = row.WhiteBase.Count + row.WhiteLayer.Count > 0;
			if ( tally == null )
			{
				if ( row.Default != null ) ruleOnly++;
				continue;
			}
			var top = tally.OrderByDescending( p => p.Value ).First();
			string summary = string.Join( " ", tally.OrderByDescending( p => p.Value ).Take( 4 ).Select( p => $"{Stem( p.Key )} x{p.Value}" ) );
			if ( row.Default == null ) { evidenceOnly++; lines.Add( $"  NO RULE DEFAULT {row.Path}: the game lists {summary} (e.g. {sources[row.Path + "|" + top.Key]})" ); continue; }
			bool same = string.Equals( row.Default.Variation.Path, top.Key, StringComparison.OrdinalIgnoreCase );
			if ( same ) agree++;
			else
			{
				disagree++;
				lines.Add( $"  DIFFERENT {row.Path}{( white ? " (placeholder)" : "" )}: rule {Stem( row.Default.Variation.Path )} ({row.Default.Rule}), the game lists {summary} (e.g. {sources[row.Path + "|" + top.Key]})" );
			}
			if ( white && same ) lines.Add( $"  agrees {row.Path} (placeholder): {Stem( top.Key )} ({row.Default.Rule}); the game lists {summary} (e.g. {sources[row.Path + "|" + top.Key]})" );
		}
		Console.WriteLine( $"{game}: fova: evidence vs rule: {agree} agree, {disagree} differ, {evidenceOnly} have a listed variation but no rule default, {ruleOnly} have a rule default the scanned lists don't confirm" );
		foreach ( var line in lines.OrderBy( l => l ) ) Console.WriteLine( $"{game}: fova:{line}" );
	}

	static void Dump( FormVariationLibrary library, FormVariationRef v )
	{
		var fova = v.Data;
		Console.WriteLine( $"== {v.Path} [{v.File?.Package.Label ?? v.Location?.Archive.Name}, {v.Copies.Count} copies] {fova.Magic}, {fova.Files.Count} files, {fova.MaterialParameters.Count} parameters, {fova.Choices.Count} choices" );
		Print( library, v, "fixed", fova.Fixed );
		foreach ( var c in fova.Choices )
		{
			Console.WriteLine( $"   choice kind {c.Kind} flag {c.Flag}, {c.Options.Count} options" );
			for ( int o = 0; o < c.Options.Count; o++ ) Print( library, v, "  option " + o, c.Options[o] );
		}
	}

	static void Print( FormVariationLibrary library, FormVariationRef v, string label, FovaChange c )
	{
		Console.WriteLine( $"   {label}: hide [{string.Join( ",", c.HideMeshGroups.Select( h => h.ToString( "x8" ) ) )}] show [{string.Join( ",", c.ShowMeshGroups.Select( h => h.ToString( "x8" ) ) )}]" );
		foreach ( var t in c.Textures )
		{
			var source = library.FindTexture( t, v, null );
			Console.WriteLine( $"     material {t.Material:x8} {FormVariationLibrary.RoleName( t.Role ),-22} {t.TexturePath ?? library.NameOf( t.TextureHash ) ?? t.TextureHash.ToString( "x16" )}{( t.Parameter >= 0 ? $" parameter {v.Data.MaterialParameters[t.Parameter]}" : "" )}  @ {source?.Origin ?? "NOT FOUND"}" );
		}
		foreach ( var a in c.Attachments )
			Console.WriteLine( $"     attach {( a.ConnectPoint != 0 ? "at " + a.ConnectPoint.ToString( "x8" ) : "to bones" )}: {library.NameOf( a.Model ) ?? a.Model.ToString( "x16" )} rig {library.NameOf( a.Frdv ) ?? "-"} sim {library.NameOf( a.Sim ) ?? "-"}" );
	}
}
