using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// The models whose colour stays the flat-white placeholder after their default form variation, and what
/// <see cref="TableDressing"/> makes of each. Enabled with DRESS=1 (TPP only).
///   DRESS=1             every model with a white Base_Tex_SRGB its default variation doesn't paint: the verdict, each white
///                       slot (material, triangles drawn, size, rule, evidence), the swaps and whether each texture is
///                       found; the avatar's recipe variations; counts per verdict. Any swap whose texture isn't found, and
///                       any model the default census and TableDressing disagree on, counts as a failure
///   DRESS_FILTER=text   only models whose path contains text
///   DRESS_RENDER=a,b    export each listed model whose path contains one of the texts as PropProbe's PROPS_RENDER does
///   DRESS_OUT=dir       (OBJ + MTL + PNG, s&amp;box space; render.py reads it) into DRESS_OUT twice: "&lt;stem&gt;" with the
///                       mount's current look (default variation only) and "&lt;stem&gt;_dressed" with the dressing applied.
///                       Never into the project: game data stays private
///   DRESS_AVATAR=1      with DRESS_OUT: also build the avatar (avm0_body0_def plus the recipe variations) as a character and
///                       export it as "avatar_dressed" (and "avatar_plain" without the dressing) through CharacterProbe's exporter
/// Returns the number of failures.
/// </summary>
public static class DressProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	sealed class Row
	{
		public PackagedFile File;
		public FmdlFile Model;
		public FovaDefault Default;
		public DressDecision Decision;
		public string Error;
	}

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "DRESS" ) != "1" || game == "gz" ) return 0;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, null, out _ );
		var variations = new FormVariationLibrary( index, packages, names );
		variations.EnsureLoaded();
		var textures = new TextureLibrary( index, packages );
		var problems = new List<string>();
		var tables = SoldierTables.Read( index, problems, FoxContent.FromName( game ) );
		var dressing = new TableDressing( index, packages, variations, textures, tables, FoxContent.FromName( game ) );
		Console.WriteLine( $"{game}: dress: packages, variations and tables read in {watch.ElapsedMilliseconds} ms ({problems.Count} table problems)" );
		Console.WriteLine( $"{game}: dress: avatar editor packs from {FoxContent.FromName( game ).Locate( TableDressing.AvatarScript, index )}: {dressing.AvatarPackList.Count}{( dressing.AvatarError != null ? $" ({dressing.AvatarError})" : "" )}" );

		var filter = Env( "DRESS_FILTER" );
		var fmdlNames = FmdlNames.CreateDefault();
		var models = packages.WithExtension( "fmdl" ).Where( f => filter == null || f.Path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0 ).ToList();
		var rows = new ConcurrentBag<Row>();
		watch.Restart();
		Parallel.ForEach( models, new ParallelOptions { MaxDegreeOfParallelism = 8 }, file =>
		{
			var row = new Row { File = file };
			try
			{
				row.Model = FmdlFile.Read( packages.ReadMemory( file ).Span, fmdlNames );
				row.Default = variations.FindDefault( file.Path, row.Model, file.Package );
				row.Decision = dressing.Find( file.Path, row.Model, file.Package, row.Default );
			}
			catch ( Exception e )
			{
				row.Error = $"{e.GetType().Name}: {e.Message}";
			}
			if ( row.Decision != null || row.Error != null ) rows.Add( row );
		} );
		Console.WriteLine( $"{game}: dress: {models.Count} models checked in {watch.ElapsedMilliseconds} ms" );

		int failures = 0;
		var list = rows.OrderBy( r => r.File.Path, StringComparer.Ordinal ).ToList();
		foreach ( var row in list.Where( r => r.Error != null ) )
		{
			Console.WriteLine( $"{game}: dress: ! {row.File.Path}: {row.Error}" );
			failures++;
		}

		var white = list.Where( r => r.Decision != null && r.Decision.Slots.Count > 0 ).ToList();
		Console.WriteLine( $"{game}: dress: {white.Count} models keep a white Base_Tex_SRGB after their default variation" );
		foreach ( var row in white )
		{
			var d = row.Decision;
			int drawnBefore = d.Slots.Where( s => s.DrawnTriangles > 0 ).Sum( s => s.DrawnTriangles );
			Console.WriteLine( $"== {row.File.Path} [{row.File.Package.Path}]" );
			Console.WriteLine( $"   verdict {d.Verdict}; default variation {( row.Default == null ? "none" : $"{Path.GetFileName( row.Default.Variation.Path )} ({row.Default.Rule})" )}; "
				+ $"{d.Slots.Count} white slot(s), {drawnBefore} white triangles drawn; {( d.Variation == null ? "no swaps" : $"{d.Variation.Textures.Count} swaps from {d.Variation.Variation.Path}" )}; {d.Unresolved} unresolved" );
			foreach ( var slot in d.Slots )
			{
				var material = row.Model.Materials[slot.Material];
				Console.WriteLine( $"   m{slot.Material} {slot.Code:x8} {material.Technique}: {slot.DrawnTriangles} tris, {slot.Size * 100:0.#} cm -> {slot.Verdict} [{slot.Rule}] {slot.Evidence}" );
			}
			if ( d.Variation != null )
				foreach ( var t in d.Variation.Textures.Where( t => d.Slots.Any( s => s.Material == t.Material ) ) )
					Console.WriteLine( $"     m{t.Material} {t.Role,-20} {t.Path ?? t.Hash.ToString( "x16" )} @ {t.Source?.Origin ?? "NOT FOUND"}" );
			failures += d.Unresolved;
			if ( d.Variation != null )
				foreach ( var t in d.Variation.Textures )
				{
					// Every swap must convert, as the mount would load it
					try
					{
						if ( textures.ToDds( t.Source, 256, out _ ) == null ) { Console.WriteLine( $"   ! {t.Path}: not a 2D texture" ); failures++; }
					}
					catch ( Exception e ) { Console.WriteLine( $"   ! {t.Path}: {e.Message}" ); failures++; }
				}
		}

		foreach ( var row in list.Where( r => r.Decision != null && r.Decision.RecipeVariations.Count > 0 ) )
			Console.WriteLine( $"{game}: dress: recipe variations for {row.File.Path}: {string.Join( ", ", row.Decision.RecipeVariations )}" );

		Console.WriteLine( $"{game}: dress: verdicts: {string.Join( ", ", white.GroupBy( r => r.Decision.Verdict ).OrderBy( g => g.Key ).Select( g => $"{g.Count()} {g.Key}" ) )}" );
		foreach ( var group in white.GroupBy( r => r.Decision.Verdict ).OrderBy( g => g.Key ) )
			Console.WriteLine( $"{game}: dress:   {group.Key}: {string.Join( " ", group.Select( r => Path.GetFileNameWithoutExtension( r.File.Path ) ) )}" );

		// Renders
		var outDir = Env( "DRESS_OUT" );
		var renders = ( Env( "DRESS_RENDER" ) ?? "" ).Split( new[] { ',' }, StringSplitOptions.RemoveEmptyEntries );
		if ( outDir != null )
		{
			var export = typeof( PropProbe ).GetMethod( "Export", BindingFlags.NonPublic | BindingFlags.Static );
			foreach ( var row in white.Where( r => renders.Any( t => r.File.Path.IndexOf( t, StringComparison.OrdinalIgnoreCase ) >= 0 ) ) )
			{
				foreach ( bool dressed in new[] { false, true } )
				{
					var geometry = PropBuilder.Build( row.Model );
					PropBuilder.ApplyVariation( geometry, row.Default );
					if ( dressed ) PropBuilder.ApplyVariation( geometry, row.Decision.Variation );
					var physics = PropPhysics.Build( geometry, row.File.Path );
					string dir = Path.Combine( outDir, dressed ? "dressed" : "plain" );
					// PropProbe names the export after the model; one folder per look keeps both
					export.Invoke( null, new object[] { row.File, geometry, physics, textures, dir } );
				}
			}

			if ( Env( "DRESS_AVATAR" ) == "1" ) failures += Avatar( packages, variations, dressing, textures, fmdlNames, list, outDir );
		}

		Console.WriteLine( $"{game}: dress: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	/// <summary>The avatar as a character: body, plus the avatar editor's first face, hair and skin, with and without the dressing.</summary>
	static int Avatar( PackageIndex packages, FormVariationLibrary variations, TableDressing dressing, TextureLibrary textures, FmdlNames fmdlNames, List<Row> rows, string outDir )
	{
		var body = rows.FirstOrDefault( r => r.Decision != null && r.Decision.RecipeVariations.Count > 0 );
		if ( body == null ) { Console.WriteLine( "tpp: dress: ! no avatar body with recipe variations" ); return 1; }
		var builder = new CharacterBuilder( packages, variations, fmdlNames );
		var dressed = new DressingVariations( variations, dressing );
		int failures = 0;
		foreach ( bool dress in new[] { false, true } )
		{
			var recipe = new CharacterRecipe { Id = dress ? "avatar_dressed" : "avatar_plain", Title = "Avatar", Group = "player_outfits", Source = "DressProbe" };
			recipe.Models.Add( body.File.Path );
			recipe.Variations.AddRange( body.Decision.RecipeVariations );
			var geometry = dress ? dressed.Build( builder, recipe ) : builder.Build( recipe );
			Console.WriteLine( $"tpp: dress: {recipe.Id}: {geometry.Pieces.Count} pieces ({string.Join( ", ", geometry.Pieces.Select( p => Path.GetFileName( p.Path ) ) )}), {geometry.Batches.Count} batches, problems: {string.Join( "; ", geometry.Problems )}" );
			foreach ( var piece in geometry.Pieces ) foreach ( var v in piece.Variations ) Console.WriteLine( $"tpp: dress:   {Path.GetFileName( piece.Path )}: {v}" );
			if ( geometry.Pieces.Count == 0 ) { failures++; continue; }
			CharacterProbe.Export( recipe, geometry, CharacterRagdoll.Build( geometry ), textures, Path.Combine( outDir, "avatar" ) );
		}
		return failures;
	}

	/// <summary>
	/// Builds a character, then puts each piece's dressing on its batches, as the integrated CharacterBuilder would (a
	/// stand-in for the wiring: the builder itself isn't changed here).
	/// </summary>
	sealed class DressingVariations
	{
		readonly FormVariationLibrary variations;
		readonly TableDressing dressing;

		public DressingVariations( FormVariationLibrary variations, TableDressing dressing )
		{
			this.variations = variations;
			this.dressing = dressing;
		}

		public CharacterGeometry Build( CharacterBuilder builder, CharacterRecipe recipe )
		{
			var geometry = builder.Build( recipe );
			for ( int p = 0; p < geometry.Pieces.Count; p++ )
			{
				var piece = geometry.Pieces[p];
				// What the builder applied to this piece: its default unless the recipe dresses it (approximated by the default)
				var applied = variations.FindDefault( piece.Path, piece.Model, piece.File.Package );
				var decision = dressing.Find( piece.Path, piece.Model, piece.File.Package, applied );
				if ( decision?.Variation == null ) continue;
				int swapped = 0;
				foreach ( var batch in geometry.Batches.Where( b => b.Piece == p ) )
					foreach ( var swap in decision.Variation.Textures.Where( t => t.Material == batch.Mesh.Surface.Material && t.Source != null ) )
					{
						batch.Mesh.Surface.Overrides ??= new Dictionary<string, FtexSource>();
						batch.Mesh.Surface.Overrides[swap.Role] = swap.Source;
						swapped++;
					}
				piece.Variations.Add( $"table dressing ({decision.Summary}): {swapped} textures" );
			}
			return geometry;
		}
	}
}
