using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Binary DataSet files (.fox2, .parts) and what character .parts files list. Enabled with FOXDATA=1.
///   FOXDATA=1             parse every .fox2 and .parts copy in every package (and any loose in the archives): counts,
///                         failures, time, string resolution, class-name histogram; then every .parts under "/chara/":
///                         the models, rigs, variations and other files it lists, whether each is found in the
///                         packages or archives, and how many describe a complete person (body + face/head + hair)
///   FOXDATA_FILTER=text   only .parts whose path contains text in the character report (the parse census still
///                         covers every file)
///   FOXDATA_DUMP=path     print one file's entities and properties (a .fox2/.parts inner path; the first copy), and
///                         skip the census
///   FOXDATA_LIST=text     list .fox2/.parts inner paths containing text (first copy, with its package), and stop
///   FOXDATA_DICT=file     also load a global string list (one string per line) before parsing, e.g. FoxTool's
///                         fox_dictionary.txt, to see how many unnamed hashes it names
///   FOXDATA_KNOWN=0       don't add every known file path (archives and packages) to the global names (default: add)
///   FOXDATA_LIMIT=n       print at most n lines per list (default 40)
/// Returns the number of files that failed to parse.
/// </summary>
public static class FoxDataProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "FOXDATA" ) != "1" && Env( "FOXDATA_DUMP" ) == null && Env( "FOXDATA_LIST" ) == null ) return 0;
		int limit = int.TryParse( Env( "FOXDATA_LIMIT" ), out var l ) ? l : 40;

		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		Console.WriteLine( $"{game}: foxdata: package index {watch.ElapsedMilliseconds} ms" );

		FoxDataNames global = null;
		if ( Env( "FOXDATA_DICT" ) is { } dict )
		{
			global = new FoxDataNames();
			using ( var reader = File.OpenText( dict ) ) global.Load( reader );
			Console.WriteLine( $"{game}: foxdata: global names {global.Count} from {dict}" );
		}

		if ( Env( "FOXDATA_KNOWN" ) != "0" )
		{
			global ??= new FoxDataNames();
			var w = Stopwatch.StartNew();
			int added = global.AddKnownPaths( index, packages );
			Console.WriteLine( $"{game}: foxdata: global names: {added} known file paths added ({w.ElapsedMilliseconds} ms)" );
		}

		if ( Env( "FOXDATA_LIST" ) is { } listFilter )
		{
			foreach ( var file in packages.Files.Where( f => (f.Extension == "parts" || f.Extension == "fox2") && f.Path.IndexOf( listFilter, StringComparison.OrdinalIgnoreCase ) >= 0 ).Take( limit ) )
				Console.WriteLine( $"{game}: foxdata: {file.Path}  [{file.Package.Label}]" );
			return 0;
		}

		if ( Env( "FOXDATA_DUMP" ) is { } dump )
		{
			Dump( game, index, packages, global, dump );
			return 0;
		}

		var census = Census( game, index, packages, global, limit );
		Characters( game, index, packages, census, limit );
		return census.Failed;
	}

	/// <summary>What the parse of every file found.</summary>
	sealed class CensusResult
	{
		public int Failed;

		/// <summary>The first parse of every distinct .parts path.</summary>
		public readonly ConcurrentDictionary<string, FoxDataSet> Parts = new ConcurrentDictionary<string, FoxDataSet>( StringComparer.OrdinalIgnoreCase );
	}

	static void Count( ConcurrentDictionary<string, int> map, string key, int by = 1 ) => map.AddOrUpdate( key, by, ( _, n ) => n + by );

	/// <summary>Parses every .fox2 and .parts copy, in packages and loose.</summary>
	static CensusResult Census( string game, FileIndex index, PackageIndex packages, FoxDataNames global, int limit )
	{
		var result = new CensusResult();
		var watch = Stopwatch.StartNew();
		var copies = new ConcurrentDictionary<string, int>();
		var distinct = new ConcurrentDictionary<string, byte>( StringComparer.OrdinalIgnoreCase );
		var failures = new ConcurrentBag<string>();
		var classByEntity = new ConcurrentDictionary<string, int>();
		var classByFile = new ConcurrentDictionary<string, int>();
		var typeUse = new ConcurrentDictionary<string, int>();
		var unresolvedHashes = new ConcurrentDictionary<ulong, int>();
		var unresolvedWhere = new ConcurrentDictionary<string, int>();
		var versions = new ConcurrentDictionary<string, int>();
		long layout = 0, entities = 0, bytes = 0, obfuscated = 0, filesObfuscated = 0, filesUnresolved = 0, namedGlobally = 0, packagesRead = 0;

		void Parse( string path, string ext, ReadOnlySpan<byte> data )
		{
			Count( copies, ext );
			Interlocked.Add( ref bytes, data.Length );
			bool first = distinct.TryAdd( path, 0 );
			FoxDataSet set;
			try
			{
				set = FoxDataSet.Read( data, global );
			}
			catch ( Exception e )
			{
				failures.Add( $"{path}: {e.Message}" );
				return;
			}

			Count( versions, "0x" + set.FormatVersion.ToString( "x" ) );
			Interlocked.Add( ref entities, set.Entities.Count );
			if ( set.LayoutMismatches > 0 ) { Interlocked.Add( ref layout, set.LayoutMismatches ); if ( first ) failures.Add( $"{path}: {set.LayoutMismatches} properties whose values don't fill their stored size" ); }
			Interlocked.Add( ref namedGlobally, set.NamedGlobally );
			if ( set.ObfuscatedStrings > 0 ) { Interlocked.Add( ref obfuscated, set.ObfuscatedStrings ); Interlocked.Increment( ref filesObfuscated ); }
			if ( !first ) return;

			// Histograms over distinct paths only (copies of a file are nearly always identical)
			if ( ext == "parts" ) result.Parts.TryAdd( path, set );
			if ( set.UnresolvedStrings > 0 )
			{
				Interlocked.Increment( ref filesUnresolved );
				foreach ( var hash in set.UnresolvedHashes ) Count2( unresolvedHashes, hash );
				foreach ( var entity in set.Entities )
				{
					if ( entity.ClassName == null ) Count( unresolvedWhere, "class name" );
					foreach ( var property in entity.Properties )
					{
						if ( property.Name == null ) Count( unresolvedWhere, "property name" );
						if ( property.Keys != null ) foreach ( var key in property.Keys ) if ( !key.Resolved ) Count( unresolvedWhere, "map key" );
						if ( property.IsString ) foreach ( FoxDataString value in property.Values ) if ( !value.Resolved ) Count( unresolvedWhere, $"{property.Type} value ({entity.ClassName}.{property.Name})" );
						if ( property.Type == FoxDataType.EntityLink ) foreach ( FoxDataEntityLink link in property.Values ) if ( !link.PackagePath.Resolved || !link.ArchivePath.Resolved || !link.NameInArchive.Resolved ) Count( unresolvedWhere, "entity link" );
					}
				}
			}
			var seen = new HashSet<string>();
			foreach ( var entity in set.Entities )
			{
				var name = entity.ClassName ?? "0x" + entity.ClassNameHash.ToString( "x" );
				Count( classByEntity, name );
				if ( seen.Add( name ) ) Count( classByFile, name );
				foreach ( var property in entity.Properties ) Count( typeUse, $"{property.Type}/{property.Container}" );
			}
		}

		// Loose files in the archives
		foreach ( var file in index.Files )
		{
			var ext = file.Entry.Extension;
			if ( ext != "fox2" && ext != "parts" ) continue;
			Parse( file.Entry.Name ?? file.Entry.Hash.ToString( "x16" ), ext, file.Read() );
		}

		// Every copy in every package: read each package that holds one once
		var holders = packages.Packages.Where( p => p.Files.Any( f => f.Extension == "fox2" || f.Extension == "parts" ) ).ToList();
		Parallel.ForEach( holders, new ParallelOptions { MaxDegreeOfParallelism = 8 }, package =>
		{
			byte[] data;
			try
			{
				data = package.Location.Read();
			}
			catch ( Exception e )
			{
				failures.Add( $"{package.Label}: read: {e.Message}" );
				return;
			}
			Interlocked.Increment( ref packagesRead );
			foreach ( var file in package.Files )
				if ( file.Extension == "fox2" || file.Extension == "parts" )
					Parse( file.Path, file.Extension, new ReadOnlySpan<byte>( data, file.Offset, file.Size ) );
		} );

		result.Failed = failures.Count;
		int total = copies.Values.Sum();
		Console.WriteLine( $"{game}: foxdata: parsed {total} files ({string.Join( ", ", copies.Select( c => $"{c.Value} {c.Key}" ) )}; {distinct.Count} distinct paths) from {packagesRead} packages, {bytes / (1024 * 1024)} MiB in {watch.Elapsed.TotalSeconds:0.0} s; {failures.Count} failed" );
		Console.WriteLine( $"{game}: foxdata: {entities} entities, {layout} property size mismatches, format versions {string.Join( ", ", versions.Select( v => $"{v.Key} x{v.Value}" ) )}" );
		Console.WriteLine( $"{game}: foxdata: strings: {obfuscated} obfuscated table entries in {filesObfuscated} files; {filesUnresolved} distinct files with unnamed hashes ({unresolvedHashes.Count} distinct hashes); {namedGlobally} named only by the global list" );
		foreach ( var item in unresolvedWhere.OrderByDescending( x => x.Value ).Take( limit ) ) Console.WriteLine( $"{game}: foxdata:   unnamed in {item.Key}: {item.Value}" );
		foreach ( var item in unresolvedHashes.OrderByDescending( x => x.Value ).Take( Math.Min( limit, 10 ) ) ) Console.WriteLine( $"{game}: foxdata:   unnamed hash 0x{item.Key:x} in {item.Value} files" );
		foreach ( var failure in failures.Take( limit ) ) Console.WriteLine( $"{game}: foxdata: FAIL {failure}" );
		Console.WriteLine( $"{game}: foxdata: property types used: {string.Join( ", ", typeUse.OrderByDescending( x => x.Value ).Select( x => $"{x.Key} {x.Value}" ) )}" );
		Console.WriteLine( $"{game}: foxdata: {classByEntity.Count} classes; top by files holding them (files / entities):" );
		foreach ( var item in classByFile.OrderByDescending( x => x.Value ).Take( limit ) ) Console.WriteLine( $"{game}: foxdata:   {item.Key,-48} {item.Value,6} / {classByEntity[item.Key]}" );
		return result;
	}

	/// <summary>What one model file holds that tells a body from a head: vertices hanging off the head bone, and face/hair textures.</summary>
	sealed class ModelTraits
	{
		public bool Found;
		public string Error;
		public int Vertices;

		/// <summary>Vertices (of meshes drawn by default) whose strongest weight is the head bone or a bone below it.</summary>
		public int HeadVertices;

		/// <summary>Distinct texture file names containing "face" / "hair" / "head" (lower case).</summary>
		public readonly SortedSet<string> FaceTextures = new SortedSet<string>(), HairTextures = new SortedSet<string>();

		/// <summary>True when the skeleton has the human head bone (SKL_004_HEAD) at all.</summary>
		public bool HumanSkeleton;

		public bool HasHead => HeadVertices >= 200;
		public bool HasHair => HairTextures.Count > 0;
	}

	static readonly ConcurrentDictionary<string, ModelTraits> traitCache = new ConcurrentDictionary<string, ModelTraits>( StringComparer.OrdinalIgnoreCase );

	static ModelTraits Traits( FileIndex index, PackageIndex packages, string path )
	{
		return traitCache.GetOrAdd( path, p =>
		{
			var traits = new ModelTraits();
			byte[] data = null;
			if ( packages.TryGet( p, out var file ) ) data = packages.Read( file );
			else if ( index.TryGet( p, out var location ) ) data = location.Read();
			if ( data == null ) return traits;
			traits.Found = true;
			try
			{
				var boneNames = FmdlNames.CreateDefault();
				boneNames.Add( "SKL_004_HEAD" );
				var fmdl = FmdlFile.Read( data, boneNames );
				// The head bone and everything under it
				var head = new bool[fmdl.Bones.Count];
				for ( int i = 0; i < fmdl.Bones.Count; i++ )
				{
					var name = fmdl.Bones[i].Name ?? "";
					int parent = fmdl.Bones[i].Parent;
					if ( name == "SKL_004_HEAD" ) traits.HumanSkeleton = true;
					head[i] = name == "SKL_004_HEAD"
						|| (parent >= 0 && parent < i && head[parent]);
				}
				foreach ( var mesh in fmdl.Meshes )
				{
					if ( !fmdl.IsVisibleByDefault( mesh ) ) continue;
					traits.Vertices += mesh.VertexCount;
					if ( mesh.BoneIndices == null || mesh.BoneGroup < 0 || mesh.BoneGroup >= fmdl.BoneGroups.Count ) continue;
					var group = fmdl.BoneGroups[mesh.BoneGroup];
					int per = mesh.BoneIndices.Length / Math.Max( 1, mesh.VertexCount );
					for ( int v = 0; v < mesh.VertexCount; v++ )
					{
						int best = 0;
						for ( int k = 1; k < per; k++ ) if ( mesh.BoneWeights[v * per + k] > mesh.BoneWeights[v * per + best] ) best = k;
						int local = mesh.BoneIndices[v * per + best];
						if ( local < group.Length && group[local] < head.Length && head[group[local]] ) traits.HeadVertices++;
					}
				}
				foreach ( var texture in fmdl.Textures )
				{
					string name = texture.FileName ?? texture.FtexPath;
					if ( name == null && FmdlTextureResolver.TryResolve( texture, index, out var location ) ) name = location.Entry.Name;
					if ( name == null ) continue;
					name = Path.GetFileName( name ).ToLowerInvariant();
					if ( name.Contains( "hair" ) ) traits.HairTextures.Add( name );
					if ( name.Contains( "face" ) || name.Contains( "head" ) ) traits.FaceTextures.Add( name );
				}
			}
			catch ( Exception e )
			{
				traits.Error = e.Message;
			}
			return traits;
		} );
	}

	static bool Exists( FileIndex index, PackageIndex packages, string path ) => path != null && (packages.TryGet( path, out _ ) || index.TryGet( path, out _ ));

	/// <summary>Every character .parts: what it lists, whether each file is found, and whether it makes a whole person.</summary>
	static void Characters( string game, FileIndex index, PackageIndex packages, CensusResult census, int limit )
	{
		var filter = Env( "FOXDATA_FILTER" );
		var all = census.Parts.Where( p => p.Key.IndexOf( "/chara/", StringComparison.OrdinalIgnoreCase ) >= 0 && (filter == null || p.Key.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0) )
			.OrderBy( p => p.Key, StringComparer.OrdinalIgnoreCase ).Select( p => PartsFile.FromDataSet( p.Key, p.Value ) ).ToList();

		var byExt = new ConcurrentDictionary<string, int>();
		var missingByExt = new ConcurrentDictionary<string, int>();
		var unnamedByExt = new ConcurrentDictionary<string, int>();
		var verdicts = new Dictionary<string, List<string>>();
		int models = 0, modelsMissing = 0, withRig = 0, rigsMissing = 0, variationRefs = 0;
		var rigs = new ConcurrentDictionary<string, int>();

		foreach ( var parts in all )
		{
			foreach ( var reference in parts.References )
			{
				var ext = reference.Extension ?? "(unnamed " + reference.Property + ")";
				Count( byExt, ext );
				if ( !reference.Value.Resolved ) { Count( unnamedByExt, reference.Property ); continue; }
				if ( !Exists( index, packages, reference.Path ) ) Count( missingByExt, ext );
				if ( ext == "fv2" || ext == "fova" ) variationRefs++;
			}

			var lines = new List<string>();
			bool body = false, head = false, hair = false, human = false;
			var bodyNotes = new List<string>();
			foreach ( var model in parts.Models )
			{
				models++;
				string file = model.ModelFile;
				bool found = Exists( index, packages, file );
				if ( !found ) modelsMissing++;
				string name = file == null ? "" : Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
				var traits = file != null ? Traits( index, packages, file ) : new ModelTraits();
				bool isFace = name.Contains( "_face" ) || name.Contains( "_head" );
				bool isHair = name.Contains( "_hair" );
				if ( model.Kind == "ModelDescription" && !isFace && !isHair ) body = true;
				if ( isFace || traits.HasHead ) head = true;
				if ( isHair || traits.HasHair ) hair = true;
				if ( model.Kind == "ModelDescription" && traits.HumanSkeleton ) human = true;
				string where = model.ConnectDestination != null ? " -> " + model.ConnectDestination : "";
				lines.Add( $"    {model.Kind} \"{model.PartName}\"{where}: {file ?? (model.UnnamedModelHash != 0 ? $"unnamed 0x{model.UnnamedModelHash:x}" : "(none)")} [{(found ? "found" : "MISSING")}]"
					+ (traits.Found ? $" {traits.Vertices} verts, {traits.HeadVertices} on head bones{(traits.FaceTextures.Count > 0 ? ", face tex " + string.Join( " ", traits.FaceTextures.Take( 3 ) ) : "")}{(traits.HairTextures.Count > 0 ? ", hair tex " + string.Join( " ", traits.HairTextures.Take( 3 ) ) : "")}{(traits.Error != null ? ", fmdl error: " + traits.Error : "")}" : "")
					+ (model.GameRigFile != null ? $"; rig {model.GameRigFile} [{(Exists( index, packages, model.GameRigFile ) ? "found" : "MISSING")}]" : "")
					+ (model.InvisibleMeshNames.Count > 0 ? $"; hides {string.Join( ",", model.InvisibleMeshNames )}" : "") );
			}
			var rig = parts.Rig;
			if ( rig != null ) { withRig++; Count( rigs, rig ); if ( !Exists( index, packages, rig ) ) rigsMissing++; }

			string verdict = !body ? (parts.Models.Count == 0 ? "no model" : "no body (extra models only)")
				: !human ? "not a human skeleton (animal or machine: one model)"
				: head && hair ? "complete (body + head + hair)"
				: head ? "body + head, no hair found"
				: "body only";
			if ( !verdicts.TryGetValue( verdict, out var list ) ) verdicts.Add( verdict, list = new List<string>() );
			list.Add( parts.Path );

			Console.WriteLine( $"{game}: foxdata: parts {parts.Path}: {verdict}; {parts.Models.Count} models, {parts.References.Count} files ({string.Join( ", ", parts.References.GroupBy( r => r.Extension ?? "unnamed" ).Select( g => $"{g.Count()} {g.Key}" ) )})" );
			foreach ( var line in lines ) Console.WriteLine( $"{game}: foxdata: {line}" );
		}

		Console.WriteLine( $"{game}: foxdata: {all.Count} character .parts; {models} models ({modelsMissing} not found); {withRig} name a rig ({rigsMissing} not found): {string.Join( ", ", rigs.OrderByDescending( r => r.Value ).Select( r => $"{r.Key} x{r.Value}" ) )}" );
		Console.WriteLine( $"{game}: foxdata: references by type (count / not found): {string.Join( ", ", byExt.OrderByDescending( x => x.Value ).Select( x => $"{x.Key} {x.Value}/{(missingByExt.TryGetValue( x.Key, out var m ) ? m : 0)}" ) )}; {variationRefs} form variations (.fv2/.fova)" );
		if ( unnamedByExt.Count > 0 ) Console.WriteLine( $"{game}: foxdata: unnamed references: {string.Join( ", ", unnamedByExt.Select( x => $"{x.Key} {x.Value}" ) )}" );
		foreach ( var pair in verdicts.OrderByDescending( v => v.Value.Count ) )
			Console.WriteLine( $"{game}: foxdata: {pair.Value.Count,4} {pair.Key}: {string.Join( ", ", pair.Value.Take( 12 ).Select( Path.GetFileNameWithoutExtension ) )}{(pair.Value.Count > 12 ? ", ..." : "")}" );
	}

	static void Count2( ConcurrentDictionary<ulong, int> map, ulong key ) => map.AddOrUpdate( key, 1, ( _, n ) => n + 1 );

	static void Dump( string game, FileIndex index, PackageIndex packages, FoxDataNames global, string path )
	{
		byte[] data;
		if ( packages.TryGet( path, out var file ) ) data = packages.Read( file );
		else if ( index.TryGet( path, out var location ) ) data = location.Read();
		else
		{
			var match = packages.Files.FirstOrDefault( f => f.Path.EndsWith( path, StringComparison.OrdinalIgnoreCase ) );
			if ( match == null ) { Console.WriteLine( $"{game}: foxdata: {path} not found" ); return; }
			data = packages.Read( match );
			path = match.Path;
		}

		var set = FoxDataSet.Read( data, global );
		Console.WriteLine( $"{game}: foxdata: {path}: {set.Entities.Count} entities, {set.StringTable.Count} strings, {set.ObfuscatedStrings} obfuscated, {set.UnresolvedStrings} unresolved" );
		foreach ( var entity in set.Entities )
		{
			Console.WriteLine( $"  [{entity.Index}] {entity.ClassName ?? "0x" + entity.ClassNameHash.ToString( "x" )} v{entity.Version} class id {entity.ClassId} @0x{entity.Address:x} id 0x{entity.Id:x}" );
			foreach ( var property in entity.StaticProperties ) Console.WriteLine( "      " + property );
			foreach ( var property in entity.DynamicProperties ) Console.WriteLine( "    + " + property );
		}
	}
}
