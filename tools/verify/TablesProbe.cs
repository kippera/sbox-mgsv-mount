using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// The game's soldier face and body tables and the character recipes built from them (SoldierTables, LuaData).
/// Enabled with TABLES=1.
///   TABLES=1            read the Lua tables (counts per list, faces by sex, bodies, face groups), build every recipe and
///                       print each with its model and variation counts and whether every path resolves; then the bone
///                       overlap (by name hash) between the body and each attached model for TABLES_BONES recipes
///   TABLES_FACES=n      extra faces per soldier body (default 0)
///   TABLES_BONES=a,b,c  recipe ids (or parts of them) to check bone overlap for (default: three soldiers/staff)
///   TABLES_LUA=path     run one archive .lua through LuaData and print its calls and returned table, then stop;
///                       TABLES_LUA=all runs every archive .lua and lists the ones it can't run
///   TABLES_PARTS=text   print the paths every .parts / .fv2 whose path contains text names, then stop
///   TABLES_QUIET=1      don't print every recipe (counts and failures only)
/// Returns the number of failures: scripts that didn't read, bodies without a model, recipes with missing files.
/// </summary>
public static class TablesProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "TABLES" ) != "1" ) return 0;

		if ( Env( "TABLES_LUA" ) is { } luaPath ) return RunLua( game, index, luaPath );
		int selfTest = SelfTest( game );

		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		Console.WriteLine( $"{game}: tables: package index {watch.ElapsedMilliseconds} ms" );

		if ( Env( "TABLES_PARTS" ) is { } filter ) return Parts( game, packages, filter );

		watch.Restart();
		var problems = new List<string>();
		var tables = SoldierTables.Read( index, problems, FoxContent.FromName( game ) );
		if ( tables == null )
		{
			Console.WriteLine( $"{game}: tables: no {SoldierTables.FaceAndBodyScript} (expected for Ground Zeroes); no recipes" );
			foreach ( var problem in problems ) Console.WriteLine( $"{game}: tables: ! {problem}" );
			return selfTest;
		}
		Console.WriteLine( $"{game}: tables: read in {watch.ElapsedMilliseconds} ms: " + string.Join( ", ", tables.Lists.Select( l => $"{l.Key} {l.Value.Count}" ) ) );
		Console.WriteLine( $"{game}: tables: {tables.Faces.Count} faces ({tables.Faces.Values.Count( f => !f.Female )} male, {tables.Faces.Values.Count( f => f.Female )} female, {tables.Faces.Values.Count( f => f.Hair != null )} with hair, {tables.FaceTypes.Count} typed: {string.Join( ",", tables.FaceTypes.Values.Distinct() )}), {tables.Bodies.Count} bodies ({tables.Bodies.Values.Select( b => b.Variation ).Distinct().Count()} distinct variations), {tables.BodyIds.Count} body id names, {tables.FaceIds.Count} face id names, {tables.FaceGroups.Count} face groups ({tables.FaceGroups.Values.Sum( g => g.Length )} entries)" );
		Console.WriteLine( $"{game}: tables: face kinds: " + string.Join( ", ", tables.Faces.Values.GroupBy( f => f.Kind ).OrderBy( g => g.Key ).Select( g => $"{g.Key}:{g.Count()}" ) ) + "; skin values: " + string.Join( ", ", tables.Faces.Values.GroupBy( f => f.SkinTone ).OrderBy( g => g.Key ).Select( g => $"{g.Key}:{g.Count()}" ) ) );
		int missingLists = 0;
		foreach ( var list in tables.Lists )
		{
			// Rows naming a variation the game doesn't ship (with no package either) are unused: noted, not failures
			int missing = list.Value.Count( e => !string.IsNullOrEmpty( e.Variation ) && !Exists( index, packages, e.Variation ) && !string.IsNullOrEmpty( e.Package ) );
			int missingPackages = list.Value.Count( e => !string.IsNullOrEmpty( e.Package ) && !index.TryGet( e.Package, out _ ) );
			missingLists += missing;
			int unused = list.Value.Count( e => !string.IsNullOrEmpty( e.Variation ) && !Exists( index, packages, e.Variation ) && string.IsNullOrEmpty( e.Package ) );
			Console.WriteLine( $"{game}: tables: {list.Key}: {list.Value.Count} entries, {missing} variations not found, {unused} unused (no file, no package), {missingPackages} packages not found, {list.Value.Count( e => string.IsNullOrEmpty( e.Package ) )} without a package" );
			foreach ( var e in list.Value.Where( e => !string.IsNullOrEmpty( e.Variation ) && !Exists( index, packages, e.Variation ) ) ) Console.WriteLine( $"{game}: tables:   no such file: {e.Variation}{( string.IsNullOrEmpty( e.Package ) ? " (no package either: unused row)" : "" )}" );
		}

		watch.Restart();
		int extra = int.TryParse( Env( "TABLES_FACES" ), out var f ) ? f : 0;
		var resolver = new SoldierTables.Resolver( index, packages, FoxContent.FromName( game ) );
		var recipes = SoldierTables.BuildRecipes( index, packages, problems, extra, tables, resolver );
		Console.WriteLine( $"{game}: tables: {recipes.Count} recipes in {watch.ElapsedMilliseconds} ms: " + string.Join( ", ", recipes.GroupBy( r => r.Group ).Select( g => $"{g.Key} {g.Count()}" ) ) );

		// How each body's model was found
		var byRule = tables.Bodies.Values.Where( b => Exists( index, packages, b.Variation ) ).Select( b => (Body: b, Found: SoldierTables.FindBodyModel( b, resolver )) ).ToList();
		Console.WriteLine( $"{game}: tables: body models: " + string.Join( ", ", byRule.GroupBy( x => x.Found.Rule ?? "none" ).Select( g => $"{g.Key} {g.Count()}" ) ) + $"; {byRule.Count( x => x.Found.Parts != null )} with a .parts" );
		foreach ( var weak in byRule.Where( x => x.Found.Rule == "match" && x.Found.Matched * 2 < x.Found.Wanted ).GroupBy( x => x.Body.Variation ) )
		{
			var x = weak.First();
			Console.WriteLine( $"{game}: tables:   weak match: {SoldierTables.Stem( x.Body.Variation )} -> {SoldierTables.Stem( x.Found.Model )} ({x.Found.Matched}/{x.Found.Wanted} names)" );
		}

		if ( Env( "TABLES_MATCH" ) is { } matchText )
			foreach ( var body in tables.Bodies.Values.Where( b => b.Variation.Contains( matchText ) ).GroupBy( b => b.Variation ).Select( g => g.First() ) )
			{
				var variation = resolver.Variation( body.Variation );
				var wanted = new HashSet<uint>();
				if ( variation != null )
					foreach ( var change in variation.AllChanges ) { wanted.UnionWith( change.HideMeshGroups ); wanted.UnionWith( change.ShowMeshGroups ); foreach ( var t in change.Textures ) wanted.Add( t.Material ); }
				var attached = resolver.Attachments( variation );
				Console.WriteLine( $"{game}: match {body.Variation}: {wanted.Count} names, attaches {string.Join( " ", attached.Select( SoldierTables.Stem ) )}, package {body.Package}" );
				var pool = resolver.ModelsInFolder( SoldierTables.CharaFolder( body.Variation ) ).ToList();
				if ( body.Package != null && index.TryGet( body.Package, out _ ) && packages.TryGetPackage( body.Package, out var pkg ) ) pool.AddRange( pkg.Files.Where( x => x.Extension == "fmdl" ).Select( x => x.Path ) );
				foreach ( var model in pool.Distinct() )
				{
					var info = resolver.Model( model );
					Console.WriteLine( $"{game}:   {model}: {wanted.Count( w => info.Names.Contains( w ) )} ({info.MeshCount} meshes, {info.Bones.Count} bones){( info.Error != null ? " " + info.Error : "" )}" );
				}
			}

		bool quiet = Env( "TABLES_QUIET" ) == "1";
		int unresolved = 0;
		foreach ( var recipe in recipes )
		{
			var missing = recipe.Models.Concat( recipe.Variations ).Where( p => !Exists( index, packages, p ) ).ToList();
			if ( recipe.Rig != null && !Exists( index, packages, recipe.Rig ) ) missing.Add( recipe.Rig );
			unresolved += missing.Count > 0 ? 1 : 0;
			if ( !quiet || missing.Count > 0 )
			{
				Console.WriteLine( $"{game}: recipe {recipe.Id}  \"{recipe.Title}\" [{recipe.Group}] {recipe.Models.Count} models, {recipe.Variations.Count} variations, rig {SoldierTables.Stem( recipe.Rig ) ?? "-"}{( missing.Count == 0 ? ", all found" : ", MISSING " + string.Join( " ", missing ) )}" );
				if ( !quiet ) Console.WriteLine( $"{game}:     models {string.Join( " ", recipe.Models.Select( SoldierTables.Stem ) )} | variations {string.Join( " ", recipe.Variations.Select( SoldierTables.Stem ) )}" );
			}
		}

		var gear = recipes.Where( r => r.Source.Contains( "connection points" ) ).ToList();
		Console.WriteLine( $"{game}: tables: {recipes.Count( r => r.Models.Count == 1 )} recipes are a single model; {recipes.Count( r => r.Rig == null )} have no .frig; {gear.Count} leave out gear hung at connection points: {string.Join( " ", gear.Select( r => SoldierTables.Stem( r.Id ) ) )}" );

		// Bone overlap: every piece must share bone names with the body to be merged onto its skeleton
		var checks = ( Env( "TABLES_BONES" ) ?? "svs0_rfl_v00_a,pfs0_rfl_v00_b,dds3_main0_v00,ddr1_main0_v00" ).Split( ',' );
		foreach ( var check in checks )
		{
			var recipe = recipes.FirstOrDefault( r => r.Id.EndsWith( "/" + check, StringComparison.OrdinalIgnoreCase ) ) ?? recipes.FirstOrDefault( r => r.Id.Contains( check ) );
			if ( recipe == null ) { Console.WriteLine( $"{game}: bones: no recipe matches {check}" ); continue; }
			var body = resolver.Model( recipe.Models[0] );
			var bodyBones = new HashSet<ulong>( body.Bones );
			Console.WriteLine( $"{game}: bones: {recipe.Id}: body {SoldierTables.Stem( body.Path )} {body.Bones.Count} bones" );
			foreach ( var piece in recipe.Models.Skip( 1 ) )
			{
				var info = resolver.Model( piece );
				int shared = info.Bones.Count( b => bodyBones.Contains( b ) );
				Console.WriteLine( $"{game}: bones:   {SoldierTables.Stem( piece )}: {info.Bones.Count} bones, {shared} also in the body, {info.Bones.Count - shared} only in the piece" + ( info.Error != null ? " ERROR " + info.Error : "" ) );
			}
		}

		foreach ( var problem in problems ) Console.WriteLine( $"{game}: tables: ! {problem}" );
		int failures = selfTest + missingLists + unresolved + problems.Count;
		Console.WriteLine( $"{game}: tables: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	/// <summary>LuaData on small scripts with known answers: the constructs the game's minified data scripts use.</summary>
	static int SelfTest( string game )
	{
		var cases = new (string Script, string Expected)[]
		{
			( "local a={1,2,{3,'x'},k=5,[10]=6;}return a[3][2]..a.k..a[10]..#a", "x563" ),
			( "local a={}function a.F(o)local l={10,20,30}if o>=#l then return l[1]end return l[o+1]end return a.F(1)+a.F(5)", "30" ),
			( "local t=EnemyFova.INVALID_FOVA_VALUE local r={1,t}Foo.Bar{table=r}Foo.Baz\"s\"return tostring(t)", "EnemyFova.INVALID_FOVA_VALUE" ),
			( "local s=0 for i=1,10,3 do s=s+i end for k,v in ipairs({5,6})do s=s+v end for k,v in pairs({a=1})do s=s+v end return s", "34" ),
			( "local function f(...)return ...end local t={f(1,2,3)}return #t..select('#',f(1,2))", "32" ),
			( "return [==[a]]b]==]..'\\65\\x41\\n'..0x10 ..1e2", "a]]bAA\n16100" ),
			( "local n=0 while true do n=n+1 if n>4 then break end end repeat n=n-1 until n<2 return n", "1" ),
			( "local a=nil or false and 1 or 'y' local b=not nil return a..tostring(b)..(2^3)..(7%3)..(-2)", "ytrue81-2" ),
			( "--[[ comment ]] local x=1 -- line\nreturn string.format('%03d-%s',x,'z')", "001-z" ),
			( "if X~=nil then return 'ext' else return 'nil' end", "ext" ),
		};
		int failed = 0;
		foreach ( var c in cases )
		{
			string got;
			try { got = LuaData.ToText( LuaData.Run( c.Script ).Returned ); }
			catch ( LuaDataException e ) { got = "error: " + e.Message; }
			if ( got == c.Expected ) continue;
			failed++;
			Console.WriteLine( $"{game}: lua self-test FAIL: {c.Script} -> {got}, expected {c.Expected}" );
		}
		var calls = LuaData.Run( "Foo.Bar{table={1}}Foo.Baz\"s\"Obj:M(2)" ).Calls;
		if ( calls.Count != 3 || calls[0].Function != "Foo.Bar" || calls[1].Args[0] as string != "s" || calls[2].Function != "Obj:M" || LuaData.Int( calls[2].Args[0] ) != 2 )
		{
			failed++;
			Console.WriteLine( $"{game}: lua self-test FAIL: engine calls recorded as {string.Join( ", ", calls )}" );
		}
		Console.WriteLine( $"{game}: lua self-test: {cases.Length + 1 - failed} of {cases.Length + 1} passed" );
		return failed;
	}

	static bool Exists( FileIndex index, PackageIndex packages, string path ) => index.TryGet( path, out _ ) || packages.TryGet( path, out _ );

	static int RunLua( string game, FileIndex index, string path )
	{
		if ( path == "all" )
		{
			// Every archive script: how many LuaData can run (most are code, not data; a failure there is not a bug in the tables)
			int ok = 0, bytecode = 0;
			var failures = new List<string>();
			foreach ( var script in index.Files.Where( l => l.Entry.Extension == "lua" ) )
			{
				var data = script.Read();
				if ( data.Length > 0 && data[0] == 0x1B ) { bytecode++; continue; }
				try { LuaData.Run( data, null, 200_000 ); ok++; }
				catch ( LuaDataException e ) { failures.Add( $"{script.Entry.Name}: {e.Message}" ); }
			}
			Console.WriteLine( $"{game}: lua: {ok} scripts ran, {bytecode} bytecode, {failures.Count} failed" );
			foreach ( var failure in failures ) Console.WriteLine( $"{game}: lua:   {failure}" );
			return 0;
		}

		if ( !index.TryGet( path, out var found ) ) { Console.WriteLine( $"{game}: {path} not found" ); return 1; }
		try
		{
			var chunk = LuaData.Run( found.Read() );
			Console.WriteLine( $"{game}: {path}: {chunk.Calls.Count} engine calls, returned {LuaData.ToText( chunk.Returned )}" );
			foreach ( var call in chunk.Calls ) Console.WriteLine( $"{game}:   {call.Function}( {string.Join( ", ", call.Args.Select( Show ) )} )" );
			if ( chunk.Module != null ) Console.WriteLine( $"{game}:   module: {Show( chunk.Module )}" );
			return 0;
		}
		catch ( LuaDataException e )
		{
			Console.WriteLine( $"{game}: {path}: FAIL {e.Message}" );
			return 1;
		}
	}

	static string Show( object value )
	{
		if ( !( value is LuaTable table ) ) return value is string s ? "\"" + s + "\"" : LuaData.ToText( value );
		var keys = table.Keys.Take( 8 ).Select( k => LuaData.ToText( k ) + "=" + ( table.Get( k ) is LuaTable ? "{...}" : LuaData.ToText( table.Get( k ) ) ) );
		return $"{{#{table.Length}{( table.Length > 0 ? " first " + ( table.Array[0] is LuaTable ? "{...}" : LuaData.ToText( table.Array[0] ) ) : "" )}; {string.Join( ", ", keys )}{( table.Keys.Count > 8 ? ", ..." : "" )}}}";
	}

	static int Parts( string game, PackageIndex packages, string filter )
	{
		foreach ( var ext in new[] { "parts", "fv2" } )
			foreach ( var file in packages.WithExtension( ext ).Where( f => f.Path.Contains( filter ) ).Take( 400 ) )
			{
				var data = packages.Read( file );
				var paths = ext == "parts" ? SoldierTables.ReadPartsPaths( data ) : new List<string>();
				Console.WriteLine( $"{game}: {file.Path} [{file.Package.Path}] {data.Length} bytes: {string.Join( " ", paths )}" );
			}
		return 0;
	}
}
