using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Connection points (.fcnp) and the models characters hang on them (CharacterAttachments). Enabled with ATTACH=1.
///   ATTACH=1              parse every .fcnp copy in every package: counts, failures, names, parents, turned and scaled
///                         points, name hashes checked; every form variation's connection-point attachments; then build
///                         the catalogue's characters and list each one's attachments with the bone and offset they get
///   ATTACH_FILTER=text    only characters whose id, title or source contains text (default: every one)
///   ATTACH_QUIET=1        print only characters that have attachments, and the totals
///   ATTACH_ADD=1          also add the attachments to every listed character (CharacterAttachments.Attach) and check
///                         the result: full weight on a real bone, still standing on its origin, one piece each
///   ATTACH_FCNP=text      print every point of the .fcnp files whose path contains text
///   ATTACH_RENDER=a,b     build these catalogue entries (ids or parts of ids, first match each) with their attachments
///   ATTACH_OUT=dir        and write them for render.py into dir (CharacterProbe's layout). Never into the project
///   ATTACH_MODEL=a,b      print the bones, box and mesh groups of models whose path contains one of the texts
/// Returns the number of failures (unreadable .fcnp files, characters that throw).
/// </summary>
public static class AttachProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "ATTACH" ) != "1" && Env( "ATTACH_MODEL" ) == null && Env( "ATTACH_FCNP" ) == null && Env( "ATTACH_RENDER" ) == null ) return 0;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		Console.WriteLine( $"{game}: attach: package index {watch.ElapsedMilliseconds} ms" );
		int failures = 0;

		if ( Env( "ATTACH_MODEL" ) is { } models )
		{
			foreach ( var key in models.Split( ',' ) )
				foreach ( var f in packages.WithExtension( "fmdl" ).Where( f => f.Path.IndexOf( key.Trim(), StringComparison.OrdinalIgnoreCase ) >= 0 ).GroupBy( f => f.Path ).Select( g => g.First() ).Take( 6 ) )
				{
					var m = FmdlFile.Read( packages.ReadMemory( f ).Span, FmdlNames.CreateDefault() );
					var min = new Vector3( float.MaxValue );
					var max = -min;
					foreach ( var mesh in m.Meshes )
						if ( mesh.Positions != null )
							foreach ( var v in mesh.Positions ) { min = Vector3.Min( min, v ); max = Vector3.Max( max, v ); }
					Console.WriteLine( $"{game}: attach: {f.Path}: {m.Bones.Count} bones, {m.Meshes.Count} meshes, box {min} .. {max}" );
					foreach ( var b in m.Bones.Take( 12 ) ) Console.WriteLine( $"{game}: attach:    bone {b.Name ?? b.NameHash.ToString( "x12" )} parent {b.Parent} world {b.WorldPosition}" );
					foreach ( var g in m.MeshGroups ) Console.WriteLine( $"{game}: attach:    group {g.Name ?? g.NameHash.ToString( "x12" )} invisible {g.Invisible} parent {g.Parent}" );
				}
		}

		if ( Env( "ATTACH" ) == "1" || Env( "ATTACH_FCNP" ) != null ) failures += Census( game, packages );
		if ( Env( "ATTACH" ) == "1" || Env( "ATTACH_RENDER" ) != null ) failures += Characters( game, index, packages );
		Console.WriteLine( $"{game}: attach: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	/// <summary>Every .fcnp copy parsed; what the points look like.</summary>
	static int Census( string game, PackageIndex packages )
	{
		var watch = Stopwatch.StartNew();
		var files = packages.WithExtension( "fcnp" );
		int copies = 0, failed = 0, unnamed = 0, badHash = 0, turned = 0, scaled = 0, noParent = 0, parentIsPoint = 0, points = 0, hashOnly = 0;
		var paths = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var pointNames = new Dictionary<string, int>();
		var parents = new Dictionary<string, int>();
		var versions = new Dictionary<uint, int>();
		string filter = Env( "ATTACH_FCNP" );
		foreach ( var file in files )
		{
			copies++;
			paths.Add( file.Path );
			ConnectPointFile cnp;
			try { cnp = ConnectPointFile.Read( packages.ReadMemory( file ).Span ); }
			catch ( Exception e ) when ( e is System.IO.InvalidDataException || e is ArgumentException )
			{
				failed++;
				if ( failed <= 10 ) Console.WriteLine( $"{game}: attach: ! {file}: {e.Message}" );
				continue;
			}
			versions[cnp.Version] = versions.TryGetValue( cnp.Version, out var v ) ? v + 1 : 1;
			if ( cnp.Name == null ) unnamed++;
			bool print = filter != null && file.Path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0;
			if ( print ) Console.WriteLine( $"{game}: attach: {file}: {cnp}" );
			foreach ( var point in cnp.Points )
			{
				points++;
				if ( point.Name.StartsWith( "CNP_", StringComparison.Ordinal ) && point.Name.Length == 12 && point.Name.Substring( 4 ) == point.NameHash.ToString( "x8" ) ) hashOnly++;
				else if ( ConnectPointFile.StrCode32( point.Name ) != point.NameHash ) badHash++;
				if ( point.Parent != null && ConnectPointFile.StrCode32( point.Parent ) != point.ParentHash ) badHash++;
				if ( Math.Abs( point.Rotation.W ) < 0.99999f ) turned++;
				if ( Vector3.Distance( point.Scale, Vector3.One ) > 1e-4f ) scaled++;
				if ( point.ParentHash == 0 ) noParent++;
				if ( cnp.Find( point.ParentHash ) != null ) parentIsPoint++;
				pointNames[point.Name] = pointNames.TryGetValue( point.Name, out var n ) ? n + 1 : 1;
				string parent = point.Parent ?? point.ParentHash.ToString( "x8" );
				parents[parent] = parents.TryGetValue( parent, out n ) ? n + 1 : 1;
				if ( print )
				{
					var e = ToEuler( point.Rotation );
					Console.WriteLine( $"{game}: attach:    {point.Name,-24} on {point.Parent ?? point.ParentHash.ToString( "x8" ),-20} at {F( point.Translation )} turned {F( e )} deg scale {F( point.Scale )}" );
				}
			}
		}
		Console.WriteLine( $"{game}: attach: fcnp: {copies} copies, {paths.Count} distinct, {failed} failed, {watch.ElapsedMilliseconds} ms; {points} points ({hashOnly} hash only), "
			+ $"{unnamed} files unnamed; {badHash} name hashes wrong; {turned} points turned, {scaled} scaled, {noParent} with no parent, {parentIsPoint} on another point; "
			+ $"versions {string.Join( ", ", versions.Select( kv => $"{kv.Key}: {kv.Value}" ) )}" );
		Console.WriteLine( $"{game}: attach: fcnp: point names ({pointNames.Count} distinct): " + string.Join( ", ", pointNames.OrderByDescending( kv => kv.Value ).Take( 40 ).Select( kv => $"{kv.Key} {kv.Value}" ) ) );
		Console.WriteLine( $"{game}: attach: fcnp: parents ({parents.Count} distinct): " + string.Join( ", ", parents.OrderByDescending( kv => kv.Value ).Take( 30 ).Select( kv => $"{kv.Key} {kv.Value}" ) ) );
		return failed;
	}

	/// <summary>The variations' connection-point attachments, then every (filtered) character's attachments; renders.</summary>
	static int Characters( string game, FileIndex index, PackageIndex packages )
	{
		int failures = 0;
		var watch = Stopwatch.StartNew();
		FoxDataNames partsNames = null;
		if ( packages.Unnamed > 0 )
		{
			partsNames = new FoxDataNames();
			partsNames.AddKnownPaths( index, packages );
		}
		var catalog = CharacterCatalog.Build( index, packages, partsNames, null, FoxContent.FromName( game ) );
		var variations = game != "gz" ? new FormVariationLibrary( index, packages ) : null;
		variations?.EnsureLoaded();
		var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() );
		var attachments = new CharacterAttachments( packages, variations, FmdlNames.CreateDefault(), partsNames );
		Console.WriteLine( $"{game}: attach: catalogue {catalog.Recipes.Count} characters, set up in {watch.ElapsedMilliseconds} ms" );

		// Every variation's connection-point attachments, whatever uses it
		if ( variations != null && Env( "ATTACH" ) == "1" )
		{
			int files = 0, entries = 0;
			var byPoint = new Dictionary<uint, int>();
			var known = new Dictionary<uint, string>();
			foreach ( var file in packages.WithExtension( "fcnp" ) )
				try { foreach ( var point in ConnectPointFile.Read( packages.ReadMemory( file ).Span ).Points ) known[point.NameHash] = point.Name; }
				catch ( System.IO.InvalidDataException ) { }
			foreach ( var name in new[] { "CNP_EYE", "CNP_MOUTH", "CNP_HEAD", "CNP_CHEST", "CNP_RIGHT_HAND", "CNP_LEFT_HAND", "CNP_RIGHT_FOOT", "CNP_LEFT_FOOT", "CNP_BACK", "CNP_NECK", "CNP_HIP", "CNP_WAIST" } )
				known[ConnectPointFile.StrCode32( name )] = name;
			foreach ( var variation in variations.Variations )
			{
				if ( variation.Data == null ) continue;
				bool any = false;
				foreach ( var change in variation.Data.AllChanges )
					foreach ( var item in change.Attachments.Where( a => a.ConnectPoint != 0 ) )
					{
						entries++;
						any = true;
						Console.WriteLine( $"{game}: attach: variation {variation.Path}: {( known.TryGetValue( item.ConnectPoint, out var pointName ) ? pointName : item.ConnectPoint.ToString( "x8" ) )} model {attachments.ModelPath( item.Model ) ?? item.Model.ToString( "x16" )}"
							+ ( change == variation.Data.Fixed ? " (fixed)" : " (in a choice)" ) );
						byPoint[item.ConnectPoint] = byPoint.TryGetValue( item.ConnectPoint, out var n ) ? n + 1 : 1;
					}
				if ( any ) files++;
			}
			Console.WriteLine( $"{game}: attach: variations: {files} files with {entries} connection-point attachments (all options); points: "
				+ string.Join( ", ", byPoint.OrderByDescending( kv => kv.Value ).Select( kv => $"{( known.TryGetValue( kv.Key, out var s ) ? s : kv.Key.ToString( "x8" ) )} {kv.Value}" ) ) );
		}

		// Every character .parts's connected models, and whether the catalogue has a character from that .parts
		if ( Env( "ATTACH" ) == "1" )
		{
			var fromParts = new HashSet<string>( catalog.Recipes.Select( CharacterAttachments.PartsPathOf ).Where( p => p != null ), StringComparer.OrdinalIgnoreCase );
			var bodies = new HashSet<string>( catalog.Recipes.Select( r => r.Models[0] ), StringComparer.OrdinalIgnoreCase );
			int connected = 0, inCatalogue = 0;
			foreach ( var file in packages.WithExtension( "parts" ).Where( f => f.Named && f.Path.IndexOf( "/chara/", StringComparison.OrdinalIgnoreCase ) >= 0 ).GroupBy( f => f.Path, StringComparer.OrdinalIgnoreCase ).Select( g => g.First() ).OrderBy( f => f.Path ) )
			{
				PartsFile parts;
				try { parts = PartsFile.Read( file.Path, packages.Read( file ), partsNames ); }
				catch ( Exception ) { continue; }
				foreach ( var model in parts.Models.Where( m => m.Kind == "ConnectModelDescription" ) )
				{
					connected++;
					bool listed = fromParts.Contains( parts.Path );
					if ( listed ) inCatalogue++;
					string body = parts.MainModel?.ModelFile;
					Console.WriteLine( $"{game}: attach: parts {SoldierTables.Stem( parts.Path )}: {SoldierTables.Stem( model.ModelFile ?? "?" )} at {model.ConnectDestination} ({model.PartName})"
						+ ( listed ? " [catalogue character from this .parts]" : body != null && bodies.Contains( body ) ? " [body dressed by the soldier tables instead]" : " [not in the catalogue]" ) );
				}
			}
			Console.WriteLine( $"{game}: attach: parts: {connected} connected models in character .parts, {inCatalogue} in .parts the catalogue builds from" );
		}

		string filter = Env( "ATTACH_FILTER" );
		bool quiet = Env( "ATTACH_QUIET" ) == "1";
		var picked = new List<CharacterRecipe>();
		if ( Env( "ATTACH" ) == "1" )
			picked.AddRange( catalog.Recipes.Where( r => filter == null || Contains( r.Id, filter ) || Contains( r.Title, filter ) || Contains( r.Source, filter ) ) );
		var toRender = new List<CharacterRecipe>();
		if ( Env( "ATTACH_RENDER" ) is { } render )
			foreach ( var key in render.Split( ',' ) )
				if ( catalog.Recipes.FirstOrDefault( r => Contains( r.Id, key.Trim() ) ) is { } match ) { toRender.Add( match ); if ( !picked.Contains( match ) ) picked.Add( match ); }
				else { Console.WriteLine( $"{game}: attach: ! no recipe matches '{key}'" ); failures++; }

		int withAny = 0, placed = 0, unplaced = 0, total = 0;
		var problems = new Dictionary<string, int>();
		var models = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var library = new TextureLibrary( index, packages );
		watch.Restart();
		foreach ( var recipe in picked )
		{
			try
			{
				var geometry = builder.Build( recipe );
				bool export = toRender.Contains( recipe );
				bool add = export || Env( "ATTACH_ADD" ) == "1";
				int piecesBefore = geometry.Pieces.Count;
				var list = add ? attachments.Attach( geometry ) : attachments.Find( geometry );
				if ( add )
				{
					// What was added must be skinned to real bones with full weight, and the character still stand on its origin
					foreach ( var batch in geometry.Batches.Where( b => b.Piece >= piecesBefore ) )
						for ( int i = 0; i < batch.Bones.Count; i += 4 )
							if ( batch.Bones[i] < 0 || batch.Bones[i] >= geometry.Bones.Count || batch.Weights[i] != 1f ) { failures++; Console.WriteLine( $"{game}: attach: ! {recipe.Id}: vertex weight {batch.Weights[i]} on bone {batch.Bones[i]}" ); break; }
					if ( Math.Abs( geometry.Min.Z ) > 0.01f ) { failures++; Console.WriteLine( $"{game}: attach: ! {recipe.Id}: lowest point at Z = {geometry.Min.Z:0.00} after attaching" ); }
					if ( geometry.Pieces.Count - piecesBefore != list.Count( a => a.Piece >= 0 ) ) { failures++; Console.WriteLine( $"{game}: attach: ! {recipe.Id}: piece count doesn't match" ); }
				}
				total += list.Count;
				if ( list.Count > 0 ) withAny++;
				if ( list.Count == 0 && quiet ) continue;
				Console.WriteLine( $"{game}: attach: {recipe.Id}: {list.Count} attachments" + ( list.Count == 0 ? "" : "" ) );
				foreach ( var a in list )
				{
					if ( a.Problem == null ) placed++;
					else
					{
						unplaced++;
						string kind = a.Problem.StartsWith( "model ", StringComparison.Ordinal ) ? "model not found" : a.Problem;
						problems[kind] = problems.TryGetValue( kind, out var n ) ? n + 1 : 1;
					}
					string stem = SoldierTables.Stem( a.Model ?? "?" );
					models[stem] = models.TryGetValue( stem, out var c ) ? c + 1 : 1;
					var euler = ToEuler( a.Rotation );
					Console.WriteLine( $"{game}: attach:    {stem} at {a.ConnectPoint} on {a.ParentBone ?? "?"}"
						+ ( a.Bone >= 0 ? $" (bone {geometry.Bones[a.Bone].Name})" : "" )
						+ $" offset {F( a.Offset )} m turned {F( euler )} deg; s&box {F( a.Position )}"
						+ ( add ? $"; added {a.Meshes} meshes, {a.Triangles} triangles" : "" )
						+ $"; from {a.Source}" + ( a.PointFile != null ? $", {SoldierTables.Stem( a.PointFile )}.fcnp" : "" )
						+ ( a.Problem != null ? $"; LEFT OUT: {a.Problem}" : "" ) );
				}
				if ( export && Env( "ATTACH_OUT" ) is { } outDir )
				{
					var ragdoll = CharacterRagdoll.Build( geometry );
					Console.WriteLine( $"{game}: attach:    built: {geometry.Pieces.Count} pieces, {geometry.Bones.Count} bones, height {( geometry.Max.Z - geometry.Min.Z ) * 0.0254f:0.00} m, ground offset {geometry.GroundOffset:0.0}" );
					CharacterProbe.Export( recipe, geometry, ragdoll, library, outDir );
					ReportFit( game, geometry, list );
				}
			}
			catch ( Exception e )
			{
				failures++;
				Console.WriteLine( $"{game}: attach: ! {recipe.Id}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}" );
			}
		}
		if ( picked.Count > 0 )
		{
			Console.WriteLine( $"{game}: attach: {picked.Count} characters in {watch.ElapsedMilliseconds} ms: {withAny} with attachments, {total} attachments, {placed} placeable, {unplaced} left out" );
			if ( problems.Count > 0 ) Console.WriteLine( $"{game}: attach: left out because: " + string.Join( "; ", problems.OrderByDescending( kv => kv.Value ).Select( kv => $"{kv.Key} x{kv.Value}" ) ) );
			Console.WriteLine( $"{game}: attach: models ({models.Count} distinct): " + string.Join( ", ", models.OrderByDescending( kv => kv.Value ).Take( 40 ).Select( kv => $"{kv.Key} {kv.Value}" ) ) );
		}
		return failures;
	}

	/// <summary>
	/// How an added attachment sits against the rest of the character: its box, and how far its vertices are from the
	/// nearest vertex of the other pieces (glasses on a nose should touch the face: a few millimetres, not centimetres).
	/// </summary>
	static void ReportFit( string game, CharacterGeometry geometry, List<CharacterAttachment> list )
	{
		foreach ( var a in list.Where( a => a.Piece >= 0 ) )
		{
			var mine = geometry.Batches.Where( b => b.Piece == a.Piece ).SelectMany( b => b.Mesh.Positions ).ToList();
			var carrier = geometry.Bones[a.Bone].Position;
			// Other pieces' vertices near the carrier bone (within 12 in)
			var near = geometry.Batches.Where( b => b.Piece != a.Piece ).SelectMany( b => b.Mesh.Positions ).Where( p => Vector3.Distance( p, a.Position ) < 12f ).ToList();
			var min = mine.Aggregate( new Vector3( float.MaxValue ), Vector3.Min );
			var max = mine.Aggregate( new Vector3( float.MinValue ), Vector3.Max );
			var gaps = new List<float>();
			for ( int i = 0; i < mine.Count; i += Math.Max( 1, mine.Count / 200 ) )
				gaps.Add( near.Count == 0 ? float.NaN : near.Min( p => Vector3.Distance( p, mine[i] ) ) );
			gaps.Sort();
			Console.WriteLine( $"{game}: attach:    fit {SoldierTables.Stem( a.Model )}: box {F( min )} .. {F( max )} in; carrier bone at {F( carrier )}; "
				+ $"gap to the nearest other vertex (in): min {gaps.First():0.00}, median {gaps[gaps.Count / 2]:0.00}, max {gaps.Last():0.00} over {gaps.Count} samples" );
		}
	}

	static Vector3 ToEuler( Quaternion q )
	{
		// Degrees about X, Y, Z (Fox axes), for reading only
		float sinr = 2 * ( q.W * q.X + q.Y * q.Z ), cosr = 1 - 2 * ( q.X * q.X + q.Y * q.Y );
		float sinp = 2 * ( q.W * q.Y - q.Z * q.X );
		float siny = 2 * ( q.W * q.Z + q.X * q.Y ), cosy = 1 - 2 * ( q.Y * q.Y + q.Z * q.Z );
		const float deg = 180f / MathF.PI;
		return new Vector3( MathF.Atan2( sinr, cosr ) * deg, MathF.Asin( Math.Clamp( sinp, -1f, 1f ) ) * deg, MathF.Atan2( siny, cosy ) * deg );
	}

	static string F( Vector3 v ) => string.Format( System.Globalization.CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", v.X, v.Y, v.Z );

	static bool Contains( string text, string part ) => text != null && text.IndexOf( part, StringComparison.OrdinalIgnoreCase ) >= 0;
}
