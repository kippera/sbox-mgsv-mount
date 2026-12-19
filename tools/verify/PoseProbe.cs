using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Poses built characters with animation clips (CharacterPose, AnimationSpace) offline: the checks that the Fox to
/// s&amp;box conversion of animation agrees with the built skeleton, hand-made clips with known answers, and posed
/// renders. Enabled with POSE=1 (TPP unless GAME says otherwise).
///   POSE=1                math checks (transform composition; the basis change commutes with rotation on random
///                         values), then builds POSE_RECIPE and checks the bind clip (every rotation the identity, every
///                         position the bind offset) gives back the bind skeleton and skin, then applies POSE_CLIP and
///                         checks the synthetic clips' known answers (which way the arm, shin and face point)
///   POSE_RECIPE=id        the catalogue recipe (exact id, else the first whose id ends with or contains it);
///                         default sna0_main0_def (Snake; GZ uss0_main0_def, a US soldier)
///   POSE_CLIP=a,b         clips to apply: synthetic names (bind, arm_up, arm_down, knee, head, combo, wave, lift; "all",
///                         the default, is every one), or "&lt;mtar path&gt;#&lt;clip&gt;" once a decoder is hooked in through
///                         <see cref="ClipLoader"/>
///                         Without a ClipLoader of its own the probe uses <see cref="CatalogClip"/>: "core#&lt;role&gt;" is the
///                         recipe's own MotionCatalog clip for that role (idle, walk, run, crouch_idle, aim_idle, fly),
///                         "&lt;set&gt;#&lt;role&gt;" a named set's (e.g. tpp_soldier#walk), decoded by MotionLibrary as the mount does
///   POSE_FRAMES=0,7       frames to report and render (default: first, middle and last of each clip; "quarters": 0, 1/4,
///                         1/2 and 3/4 of the clip)
///   POSE_OUT=dir          write each posed frame as OBJ + MTL + PNG for render.py ("&lt;recipe&gt;_&lt;clip&gt;_f&lt;frame&gt;"),
///                         CharacterProbe's layout. Never into the project: game data stays private
///   POSE_BAKE=n|all|text  decode every catalogue clip for the first n recipes, all, or those whose id contains text, as
///                         the mount bakes them (MotionLibrary, then every frame's locals and every fourth frame's bones):
///                         clips per set, time per character (decode, bake work), non-finite values, recipes whose set
///                         gave fewer clips than it lists
///   POSE_SWEEP=n|all|text also check the bind clip on the first n catalogue recipes, all of them, or those whose id
///                         contains text: bone, rotation and vertex error, roots, bones
/// Synthetic clips (Fox axes: +X the model's left, +Y up, +Z forward; positive angles turn by the right-hand rule):
///   arm_up    left upper arm (SKL_011_LUARM) +90 degrees about Fox +Z: the arm, out to the left at rest, points up
///   arm_down  the same, -90 degrees: the arm hangs down the side
///   knee      left knee (SKL_031_LLEG) +90 degrees about Fox +X: the shin swings back (heel to the seat)
///   head      head (SKL_004_HEAD) +45 degrees about Fox +Y: the face turns to the character's left
///   combo     all of arm_up, knee and head at once
///   wave      31 frames, the left upper arm from -80 to +80 degrees about Fox +Z and back, looping
///   lift      the root (bone 0, SKL_000_WAIST on people) raised 0.3 m in Fox +Y, nothing else: the whole body rises 11.8 in
///   travel    31 frames, looping: the root walks 1 m forward (Fox +Z) bobbing 2 cm; played in place, the forward travel
///             is taken out (last frame over the first) and the bob kept
/// Returns the number of failures.
/// </summary>
public static class PoseProbe
{
	/// <summary>
	/// Turns a POSE_CLIP entry with a '#' ("&lt;mtar path&gt;#&lt;clip name or index&gt;") into a clip: set by whoever wires the
	/// decoder in. Arguments: game ("tpp"/"gz"), the POSE_CLIP entry, file index, package index, names, the built
	/// character (its recipe names the rig). Null until then.
	/// </summary>
	public static Func<string, string, FileIndex, PackageIndex, NameDictionary, CharacterGeometry, AnimationClip> ClipLoader;

	const float BindTolerance = 1e-3f; // inches
	const float AngleTolerance = 0.01f; // degrees

	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "POSE" ) != "1" ) return 0;
		if ( game != "tpp" && Env( "GAME" ) == null ) return 0;
		int failures = MathChecks( game );

		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		FormVariationLibrary variations = null;
		var library = new TextureLibrary( index, packages );
		TableDressing dressing = null;
		if ( game != "gz" )
		{
			variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			dressing = new TableDressing( index, packages, variations, library, SoldierTables.Read( index, new List<string>(), FoxContent.FromName( game ) ), FoxContent.FromName( game ) );
		}
		FoxDataNames partsNames = null;
		if ( packages.Unnamed > 0 )
		{
			partsNames = new FoxDataNames();
			partsNames.AddKnownPaths( index, packages );
		}
		var catalog = CharacterCatalog.Build( index, packages, partsNames, dressing, FoxContent.FromName( game ) );
		var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault(), dressing, partsNames );
		Console.WriteLine( $"{game}: pose: catalogue of {catalog.Recipes.Count} recipes ready in {watch.ElapsedMilliseconds} ms" );

		var key = Env( "POSE_RECIPE" ) ?? ( game == "gz" ? "uss0_main0_def" : "sna0_main0_def" );
		var recipe = Find( catalog.Recipes, key );
		if ( recipe == null )
		{
			Console.WriteLine( $"{game}: pose: ! no recipe matches '{key}'" );
			return failures + 1;
		}

		watch.Restart();
		var geometry = builder.Build( recipe );
		Console.WriteLine( $"{game}: pose: built {recipe.Id}: {geometry.Bones.Count} bones, {geometry.Batches.Count} meshes, {geometry.VertexCount} vertices, "
			+ $"ground offset {geometry.GroundOffset:0.###} in, rig {recipe.Rig ?? "-"} ({watch.ElapsedMilliseconds} ms)" );
		if ( geometry.IsEmpty ) { Console.WriteLine( $"{game}: pose: ! {recipe.Id} is empty" ); return failures + 1; }

		failures += CheckBind( game, geometry, true );

		var outDir = Env( "POSE_OUT" );
		var ragdoll = outDir != null ? CharacterRagdoll.Build( geometry ) : null;
		ClipLoader ??= CatalogClip;
		var wanted = ( Env( "POSE_CLIP" ) ?? "all" ).Split( ',' ).Select( s => s.Trim() ).Where( s => s.Length > 0 ).ToList();
		if ( wanted.Remove( "all" ) ) wanted.InsertRange( 0, SyntheticNames );
		foreach ( var name in wanted )
		{
			AnimationClip clip;
			if ( name.IndexOf( '#' ) >= 0 )
			{
				if ( ClipLoader == null ) { Console.WriteLine( $"{game}: pose: ! {name}: no decoder hooked in (PoseProbe.ClipLoader)" ); failures++; continue; }
				try { clip = ClipLoader( game, name, index, packages, names, geometry ); }
				catch ( Exception e ) { Console.WriteLine( $"{game}: pose: ! {name}: {e.GetType().Name}: {e.Message}" ); failures++; continue; }
				if ( clip == null ) { Console.WriteLine( $"{game}: pose: ! {name}: the decoder returned nothing" ); failures++; continue; }
			}
			else
			{
				clip = Synthetic( name, geometry );
				if ( clip == null ) { Console.WriteLine( $"{game}: pose: ! unknown synthetic clip '{name}'" ); failures++; continue; }
			}
			failures += Apply( game, geometry, ragdoll, library, clip, outDir, Frames( clip ) );
		}

		if ( Env( "POSE_SWEEP" ) is { } sweep ) failures += Sweep( game, catalog.Recipes, builder, sweep );
		if ( Env( "POSE_BAKE" ) is { } bake ) failures += BakeSweep( game, index, packages, names, catalog.Recipes, builder, bake );

		Console.WriteLine( $"{game}: pose: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	static MotionLibrary motions;
	static string motionsGame;

	/// <summary>
	/// The default <see cref="ClipLoader"/>: "core#role" (the recipe's catalogue set) or "set#role" (a named set), loaded
	/// and decoded through <see cref="MotionLibrary"/>, exactly as the mount bakes them.
	/// </summary>
	public static AnimationClip CatalogClip( string game, string spec, FileIndex index, PackageIndex packages, NameDictionary names, CharacterGeometry geometry )
	{
		bool gz = game == "gz";
		if ( motions == null || motionsGame != game )
		{
			motions = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, gz );
			motionsGame = game;
		}
		var split = spec.Split( '#' );
		string setName = split[0], role = split[1];
		if ( setName == "core" )
		{
			var problems = new List<string>();
			var watch = Stopwatch.StartNew();
			var clips = motions.ClipsFor( geometry.Recipe, geometry, problems );
			Console.WriteLine( $"{game}: pose: {geometry.Recipe?.Id}: set {MotionCatalog.SetFor( geometry.Recipe, gz )?.Name ?? "none"}, {clips.Count} clips ({string.Join( ", ", clips.Select( c => c.Name + " = " + c.Source ) )}) in {watch.ElapsedMilliseconds} ms, {motions.SharedMs} ms of it shared"
				+ ( problems.Count > 0 ? "; " + string.Join( "; ", problems ) : "" ) );
			return clips.FirstOrDefault( c => c.Name == role );
		}
		var set = MotionCatalog.Find( setName ) ?? throw new ArgumentException( $"no motion set {setName}" );
		var reference = MotionCatalog.Resolve( set ).FirstOrDefault( c => c.Role == role ) ?? throw new ArgumentException( $"set {setName} has no {role}" );
		var rig = set.Rig ?? MotionCatalog.Find( set.Base )?.Rig;
		return motions.Load( reference, rig, geometry, !rig.EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase ) );
	}

	static CharacterRecipe Find( IEnumerable<CharacterRecipe> recipes, string key )
	{
		var list = recipes.ToList();
		return list.FirstOrDefault( r => string.Equals( r.Id, key, StringComparison.OrdinalIgnoreCase ) )
			?? list.FirstOrDefault( r => r.Id.EndsWith( "/" + key, StringComparison.OrdinalIgnoreCase ) )
			?? list.FirstOrDefault( r => r.Id.IndexOf( key, StringComparison.OrdinalIgnoreCase ) >= 0 );
	}

	static IEnumerable<int> Frames( AnimationClip clip )
	{
		int count = Math.Max( clip.FrameCount, 1 );
		if ( Env( "POSE_FRAMES" ) == "quarters" ) return new[] { 0, count / 4, count / 2, count * 3 / 4 }.Distinct();
		if ( Env( "POSE_FRAMES" ) is { } text )
			return text.Split( ',' ).Select( s => int.TryParse( s.Trim(), out int f ) ? f : -1 ).Where( f => f >= 0 && f < Math.Max( clip.FrameCount, 1 ) ).Distinct();
		int last = Math.Max( clip.FrameCount, 1 ) - 1;
		return new[] { 0, last / 2, last }.Distinct();
	}

	/// <summary>
	/// Checks that need no game data: composing transforms is the same as applying them in turn, and the basis change
	/// commutes with rotation (rotate in Fox then convert == convert then rotate in s&amp;box), so local rotations and
	/// positions convert consistently, handedness included.
	/// </summary>
	static int MathChecks( string game )
	{
		var random = new Random( 1234 );
		float R() => (float)( random.NextDouble() * 2 - 1 );
		Quaternion Q() => Quaternion.Normalize( new Quaternion( R(), R(), R(), R() ) );
		float compose = 0, commute = 0;
		for ( int i = 0; i < 1000; i++ )
		{
			var a = new BoneTransform( new Vector3( R(), R(), R() ) * 30, Q() );
			var b = new BoneTransform( new Vector3( R(), R(), R() ) * 30, Q() );
			var p = new Vector3( R(), R(), R() ) * 30;
			compose = Math.Max( compose, Vector3.Distance( a.Then( b ).Apply( p ), a.Apply( b.Apply( p ) ) ) );

			var q = Q();
			var v = new Vector3( R(), R(), R() );
			var foxFirst = AnimationSpace.Position( Vector3.Transform( v, q ) );
			var sboxFirst = Vector3.Transform( AnimationSpace.Position( v ), AnimationSpace.Rotation( q ) );
			commute = Math.Max( commute, Vector3.Distance( foxFirst, sboxFirst ) );
		}
		// The named case: +90 degrees about Fox +Z takes Fox +X (the model's left) to Fox +Y (up); in s&box, +Y (left) to +Z (up)
		var quarter = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, MathF.PI / 2 );
		var left = Vector3.Transform( Vector3.UnitY, AnimationSpace.Rotation( quarter ) );
		bool ok = compose < 1e-3f && commute < 1e-3f && Vector3.Distance( left, Vector3.UnitZ ) < 1e-5f;
		Console.WriteLine( $"{game}: pose: math: composition error {compose:0.######} in, basis change vs rotation {commute:0.######} in (1000 random cases); "
			+ $"+90 about Fox +Z takes s&box left to {F( left )}: {( ok ? "ok" : "FAILED" )}" );
		return ok ? 0 : 1;
	}

	/// <summary>The bind clip (identity rotations, bind offsets) and the bind locals must give back the built skeleton and skin.</summary>
	static int CheckBind( string game, CharacterGeometry geometry, bool verbose )
	{
		var pose = new CharacterPose( geometry, CharacterPose.BindClip( geometry, 2 ) );
		var fromClip = CharacterPose.BindError( geometry, pose.Model( 1 ) );
		var fromBind = CharacterPose.BindError( geometry, CharacterPose.ToModel( geometry, CharacterPose.BindLocals( geometry ) ) );
		bool ok = fromClip.Bone < BindTolerance && fromClip.Vertex < BindTolerance && fromClip.RotationDegrees < AngleTolerance
			&& fromBind.Bone < BindTolerance && fromBind.Vertex < BindTolerance && fromBind.RotationDegrees < AngleTolerance
			&& pose.MatchedBones == geometry.Bones.Count;
		if ( verbose || !ok )
			Console.WriteLine( $"{game}: pose: bind clip on {geometry.Recipe?.Id}: {pose.MatchedBones}/{geometry.Bones.Count} bones driven; largest error bones {fromClip.Bone:0.#######} in, "
				+ $"rotations {fromClip.RotationDegrees:0.#####} deg, skin {fromClip.Vertex:0.#######} in; bind locals alone: bones {fromBind.Bone:0.#######} in, skin {fromBind.Vertex:0.#######} in: {( ok ? "ok" : "FAILED" )}" );
		return ok ? 0 : 1;
	}

	/// <summary>Applies a clip to a built character: reports, checks the synthetic clips' answers, writes the frames when asked.</summary>
	public static int Apply( string game, CharacterGeometry geometry, CharacterRagdoll ragdoll, TextureLibrary library, AnimationClip clip, string outDir, IEnumerable<int> frames )
	{
		var pose = new CharacterPose( geometry, clip );
		Console.WriteLine( $"{game}: pose: clip {clip}: drives {pose.MatchedBones} of {geometry.Bones.Count} bones"
			+ ( pose.UnmatchedTracks.Count > 0 ? $"; {pose.UnmatchedTracks.Count} tracks for bones the character lacks ({string.Join( ", ", pose.UnmatchedTracks.Take( 8 ) )})" : "" )
			+ ( pose.ShortTracks.Count > 0 ? $"; {pose.ShortTracks.Count} tracks with the wrong sample count" : "" ) );
		int failures = pose.MatchedBones == 0 ? 1 : 0;
		if ( failures > 0 ) Console.WriteLine( $"{game}: pose: ! {clip.Name} drives no bone of this character" );

		foreach ( int frame in frames )
		{
			var model = pose.Model( frame );
			var (positions, normals) = CharacterPose.Skin( geometry, model );
			var (stretch, torn) = Stretch( geometry, positions );
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			foreach ( var list in positions ) foreach ( var p in list ) { min = Vector3.Min( min, p ); max = Vector3.Max( max, p ); }
			Console.WriteLine( $"{game}: pose:   frame {frame}: box {F( min )} .. {F( max )}; longest edge stretch x{stretch:0.00}, {torn} edges over 3x"
				+ $"; root at {F( model[0].Position )}" );
			// The bones whose local position moved furthest from their bind offset (a position track in the wrong space shows here)
			var locals = pose.Local( frame );
			var moved = Enumerable.Range( 0, locals.Length ).Where( b => geometry.Bones[b].Parent >= 0 )
				.Select( b => (Bone: geometry.Bones[b].Name, Distance: Vector3.Distance( locals[b].Position, AnimationSpace.BindLocal( geometry, b ).Position )) )
				.OrderByDescending( x => x.Distance ).Take( 3 ).Where( x => x.Distance > 0.01f ).ToList();
			if ( moved.Count > 0 ) Console.WriteLine( $"{game}: pose:     child bones moved furthest from their bind offset: {string.Join( ", ", moved.Select( x => $"{x.Bone} {x.Distance:0.##} in" ) )}" );
			failures += Expect( game, geometry, clip.Name, frame, model );
			if ( outDir != null ) Export( geometry, ragdoll, library, $"{clip.Name}_f{frame}", positions, normals, outDir );
		}
		return failures;
	}

	/// <summary>The synthetic clips' known answers, checked on the bones (a decoded clip has none).</summary>
	static int Expect( string game, CharacterGeometry geometry, string clip, int frame, BoneTransform[] model )
	{
		Vector3 Dir( string from, string to )
		{
			int a = geometry.FindBone( from ), b = geometry.FindBone( to );
			return a < 0 || b < 0 ? Missing : Vector3.Normalize( model[b].Position - model[a].Position );
		}
		Vector3 BindDir( string from, string to )
		{
			int a = geometry.FindBone( from ), b = geometry.FindBone( to );
			return a < 0 || b < 0 ? Missing : Vector3.Normalize( geometry.Bones[b].Position - geometry.Bones[a].Position );
		}
		var checks = new List<(string What, Vector3 Got, Vector3 Want, float Tolerance)>();
		bool arm = clip == "arm_up" || clip == "arm_down" || clip == "combo";
		if ( arm )
		{
			// The arm's bind direction turned by the clip's angle about s&box +X (Fox +Z): exact, whatever the arm's slight tilt
			float angle = clip == "arm_down" ? -90 : 90;
			var want = Vector3.Transform( BindDir( "SKL_011_LUARM", "SKL_013_LHAND" ), Quaternion.CreateFromAxisAngle( Vector3.UnitX, angle * MathF.PI / 180 ) );
			checks.Add( ("left arm (upper arm to hand)", Dir( "SKL_011_LUARM", "SKL_013_LHAND" ), want, 1e-3f) );
			checks.Add( ("left arm roughly " + ( angle > 0 ? "up (+Z)" : "down (-Z)" ), Dir( "SKL_011_LUARM", "SKL_013_LHAND" ), new Vector3( 0, 0, Math.Sign( angle ) ), 0.15f) );
		}
		if ( clip == "knee" || clip == "combo" )
		{
			var want = Vector3.Transform( BindDir( "SKL_031_LLEG", "SKL_032_LFOOT" ), Quaternion.CreateFromAxisAngle( Vector3.UnitY, MathF.PI / 2 ) );
			checks.Add( ("left shin (knee to ankle)", Dir( "SKL_031_LLEG", "SKL_032_LFOOT" ), want, 1e-3f) );
			checks.Add( ("left shin roughly backwards (-X)", Dir( "SKL_031_LLEG", "SKL_032_LFOOT" ), -Vector3.UnitX, 0.15f) );
		}
		if ( clip == "head" || clip == "combo" )
		{
			int head = geometry.FindBone( "SKL_004_HEAD" );
			if ( head >= 0 )
			{
				var forward = model[head].ApplyDirection( Vector3.UnitX );
				checks.Add( ("face direction (head bone's +X)", forward, new Vector3( MathF.Cos( MathF.PI / 4 ), MathF.Sin( MathF.PI / 4 ), 0 ), 1e-3f) );
			}
		}
		if ( clip == "lift" )
		{
			int root = 0;
			checks.Add( ("root raised 0.3 m", model[root].Position - geometry.Bones[root].Position, new Vector3( 0, 0, 0.3f * FmdlCoordinates.Scale ), 1e-3f) );
		}
		if ( clip == "travel" )
		{
			// In place: the root stays over its bind spot; only the bob (Fox Y, s&box Z) is left
			float bob = 0.02f * MathF.Cos( frame / 30f * 2 * MathF.PI ) * FmdlCoordinates.Scale;
			checks.Add( ("root in place, bobbing", model[0].Position - geometry.Bones[0].Position, new Vector3( 0, 0, bob ), 1e-3f) );
		}
		if ( clip == "wave" )
		{
			float t = frame / 30f;
			float angle = -80 + 160 * ( t <= 0.5f ? t * 2 : 2 - t * 2 );
			var want = Vector3.Transform( BindDir( "SKL_011_LUARM", "SKL_013_LHAND" ), Quaternion.CreateFromAxisAngle( Vector3.UnitX, angle * MathF.PI / 180 ) );
			checks.Add( ($"left arm at {angle:0} degrees", Dir( "SKL_011_LUARM", "SKL_013_LHAND" ), want, 1e-3f) );
		}

		int failures = 0;
		foreach ( var (what, got, want, tolerance) in checks )
		{
			bool ok = Vector3.Distance( got, want ) <= tolerance; // false for a missing bone (NaN)
			if ( !ok ) failures++;
			Console.WriteLine( $"{game}: pose:     {what}: {F( got )}, expected {F( want )}: {( ok ? "ok" : "FAILED" )}" );
		}
		return failures;
	}

	/// <summary>How far the posed skin's triangle edges stretched against the bind pose: the largest ratio, and edges over 3x (tears).</summary>
	static (float Largest, int Torn) Stretch( CharacterGeometry geometry, List<Vector3>[] positions )
	{
		float largest = 1;
		int torn = 0;
		for ( int i = 0; i < geometry.Batches.Count; i++ )
		{
			var bind = geometry.Batches[i].Mesh.Positions;
			var indices = geometry.Batches[i].Mesh.Indices;
			var posed = positions[i];
			for ( int t = 0; t + 2 < indices.Count; t += 3 )
				for ( int e = 0; e < 3; e++ )
				{
					int a = indices[t + e], b = indices[t + ( e + 1 ) % 3];
					float rest = Vector3.Distance( bind[a], bind[b] );
					if ( rest < 0.05f ) continue; // under a millimetre: ratios of slivers say nothing
					float ratio = Vector3.Distance( posed[a], posed[b] ) / rest;
					largest = Math.Max( largest, ratio );
					if ( ratio > 3 ) torn++;
				}
		}
		return (largest, torn);
	}

	/// <summary>Writes a posed frame with CharacterProbe's exporter: the skin swapped in for the export, then put back.</summary>
	public static void Export( CharacterGeometry geometry, CharacterRagdoll ragdoll, TextureLibrary library, string suffix, List<Vector3>[] positions, List<Vector3>[] normals, string outDir )
	{
		var saved = new List<(List<Vector3> P, List<Vector3> N)>();
		for ( int i = 0; i < geometry.Batches.Count; i++ )
		{
			var mesh = geometry.Batches[i].Mesh;
			saved.Add( (mesh.Positions.ToList(), mesh.Normals.ToList()) );
			mesh.Positions.Clear();
			mesh.Positions.AddRange( positions[i] );
			mesh.Normals.Clear();
			mesh.Normals.AddRange( normals[i] );
		}
		try
		{
			var id = ( geometry.Recipe?.Id ?? "character" ).Replace( '/', '_' );
			var named = new CharacterRecipe { Id = $"{id}_{suffix}", Source = geometry.Recipe?.Source };
			CharacterProbe.Export( named, geometry, ragdoll ?? CharacterRagdoll.Build( geometry ), library, outDir );
		}
		finally
		{
			for ( int i = 0; i < geometry.Batches.Count; i++ )
			{
				var mesh = geometry.Batches[i].Mesh;
				mesh.Positions.Clear();
				mesh.Positions.AddRange( saved[i].P );
				mesh.Normals.Clear();
				mesh.Normals.AddRange( saved[i].N );
			}
		}
	}

	/// <summary>The mount's bake on many recipes: every catalogue clip decodes, drives bones and stays finite; time per character.</summary>
	static int BakeSweep( string game, FileIndex index, PackageIndex packages, NameDictionary names, List<CharacterRecipe> recipes, CharacterBuilder builder, string which )
	{
		var picked = which == "all" ? recipes : int.TryParse( which, out int n ) ? recipes.Take( n ).ToList()
			: recipes.Where( r => r.Id.IndexOf( which, StringComparison.OrdinalIgnoreCase ) >= 0 ).ToList();
		bool gz = game == "gz";
		var library = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, gz );
		int failures = 0, animated = 0, without = 0, clipsTotal = 0;
		long decodeMs = 0, bakeMs = 0, worstMs = 0;
		string worstId = null;
		var perSet = new SortedDictionary<string, int>();
		var watch = new Stopwatch();
		foreach ( var recipe in picked )
		{
			var set = MotionCatalog.SetFor( recipe, gz );
			var geometry = builder.Build( recipe );
			if ( geometry.IsEmpty ) continue;
			var problems = new List<string>();
			watch.Restart();
			var clips = library.ClipsFor( recipe, geometry, problems );
			long decode = watch.ElapsedMilliseconds;
			watch.Restart();
			var locals = new BoneTransform[geometry.Bones.Count];
			bool finite = true;
			foreach ( var clip in clips )
			{
				var pose = new CharacterPose( geometry, clip );
				if ( pose.MatchedBones == 0 ) { problems.Add( $"{clip.Name} drives no bone" ); continue; }
				for ( int f = 0; f < pose.FrameCount; f++ )
				{
					pose.Local( f, locals );
					foreach ( var t in locals )
						finite &= float.IsFinite( t.Position.X + t.Position.Y + t.Position.Z ) && float.IsFinite( t.Rotation.X + t.Rotation.Y + t.Rotation.Z + t.Rotation.W );
				}
				for ( int f = 0; f < pose.FrameCount; f += 4 ) pose.Model( f );
			}
			long bake = watch.ElapsedMilliseconds;
			decodeMs += decode;
			bakeMs += bake;
			if ( decode + bake > worstMs ) { worstMs = decode + bake; worstId = recipe.Id; }
			string key = set?.Name ?? "(none)";
			perSet[key] = perSet.TryGetValue( key, out int c ) ? c + 1 : 1;
			if ( clips.Count > 0 ) animated++; else without++;
			clipsTotal += clips.Count;
			int listed = set != null && ( set.Rig ?? MotionCatalog.Find( set.Base )?.Rig ) != null ? MotionCatalog.Resolve( set ).Count : 0;
			if ( !finite || clips.Count < listed || problems.Count > 0 && listed > 0 )
			{
				failures++;
				Console.WriteLine( $"{game}: pose: bake: ! {recipe.Id} ({key}): {clips.Count} of {listed} clips{( finite ? "" : ", NON-FINITE values" )}; {string.Join( "; ", problems )}" );
			}
		}
		int count = animated + without;
		Console.WriteLine( $"{game}: pose: bake: {count} characters, {animated} animated ({clipsTotal} clips), {without} without; per set: {string.Join( ", ", perSet.Select( p => $"{p.Key} {p.Value}" ) )}" );
		Console.WriteLine( $"{game}: pose: bake: decode {decodeMs} ms in all ({library.SharedMs} ms of it reading archives and curves, shared), bake work {bakeMs} ms; "
			+ $"average {( count > 0 ? ( decodeMs + bakeMs ) / (double)count : 0 ):0.0} ms a character, worst {worstMs} ms ({worstId}); archives still held {library.OpenArchives}; {failures} failures" );
		return failures;
	}

	/// <summary>The bind clip on many recipes: every skeleton type must come back exactly.</summary>
	static int Sweep( string game, List<CharacterRecipe> recipes, CharacterBuilder builder, string sweep )
	{
		var picked = sweep == "all" ? recipes : int.TryParse( sweep, out int n ) ? recipes.Take( n ).ToList()
			: recipes.Where( r => r.Id.IndexOf( sweep, StringComparison.OrdinalIgnoreCase ) >= 0 ).ToList();
		int failures = 0, multiRoot = 0, empty = 0;
		float worstBone = 0, worstVertex = 0;
		string worstId = null;
		foreach ( var recipe in picked )
		{
			var geometry = builder.Build( recipe );
			if ( geometry.IsEmpty ) { empty++; continue; }
			int roots = geometry.Bones.Count( b => b.Parent < 0 );
			if ( roots > 1 ) multiRoot++;
			var pose = new CharacterPose( geometry, CharacterPose.BindClip( geometry ) );
			var error = CharacterPose.BindError( geometry, pose.Model( 0 ) );
			if ( error.Vertex > worstVertex ) { worstVertex = error.Vertex; worstId = recipe.Id; }
			worstBone = Math.Max( worstBone, error.Bone );
			if ( error.Bone >= BindTolerance || error.Vertex >= BindTolerance || error.RotationDegrees >= AngleTolerance )
			{
				failures++;
				Console.WriteLine( $"{game}: pose: sweep: ! {recipe.Id}: bind error bones {error.Bone} in, skin {error.Vertex} in, rotation {error.RotationDegrees} deg" );
			}
		}
		Console.WriteLine( $"{game}: pose: sweep: {picked.Count} recipes ({empty} empty skipped, {multiRoot} with more than one root bone): "
			+ $"largest bind error bones {worstBone:0.#######} in, skin {worstVertex:0.#######} in ({worstId}); {failures} failures" );
		return failures;
	}

	static readonly string[] SyntheticNames = { "bind", "arm_up", "arm_down", "knee", "head", "combo", "wave", "lift", "travel" };

	/// <summary>A hand-made clip (Fox space, as a decoder would give it); null for an unknown name.</summary>
	public static AnimationClip Synthetic( string name, CharacterGeometry geometry )
	{
		var clip = new AnimationClip { Name = name, Source = "PoseProbe synthetic", FrameCount = 1, FrameRate = 30 };
		void Turn( string bone, Vector3 axis, float degrees, int frame = 0 )
		{
			ulong hash = FmdlNames.Hash( bone );
			if ( !clip.Tracks.TryGetValue( hash, out var track ) )
			{
				track = new AnimationTrack { BoneHash = hash, BoneName = bone, Rotations = new Quaternion[clip.FrameCount] };
				for ( int f = 0; f < clip.FrameCount; f++ ) track.Rotations[f] = Quaternion.Identity;
				clip.Tracks[hash] = track;
			}
			track.Rotations[frame] = Quaternion.CreateFromAxisAngle( axis, degrees * MathF.PI / 180 );
		}
		switch ( name )
		{
			case "bind":
				// Every bone: identity rotation and its bind offset as the position, as a decoder would write the rest pose
				clip = CharacterPose.BindClip( geometry );
				clip.Source = "PoseProbe synthetic";
				break;
			case "arm_up": Turn( "SKL_011_LUARM", Vector3.UnitZ, 90 ); break;
			case "arm_down": Turn( "SKL_011_LUARM", Vector3.UnitZ, -90 ); break;
			case "knee": Turn( "SKL_031_LLEG", Vector3.UnitX, 90 ); break;
			case "head": Turn( "SKL_004_HEAD", Vector3.UnitY, 45 ); break;
			case "combo":
				Turn( "SKL_011_LUARM", Vector3.UnitZ, 90 );
				Turn( "SKL_031_LLEG", Vector3.UnitX, 90 );
				Turn( "SKL_004_HEAD", Vector3.UnitY, 45 );
				break;
			case "wave":
				clip.FrameCount = 31;
				clip.Looping = true;
				for ( int f = 0; f < clip.FrameCount; f++ )
				{
					float t = f / 30f;
					Turn( "SKL_011_LUARM", Vector3.UnitZ, -80 + 160 * ( t <= 0.5f ? t * 2 : 2 - t * 2 ), f );
				}
				break;
			case "lift":
			{
				// A position track holds the whole local position: the root's bind place (Fox model space) plus the lift
				var root = geometry.Bones[0];
				clip.Tracks[root.NameHash] = new AnimationTrack { BoneHash = root.NameHash, BoneName = root.Name, Positions = new[] { root.FoxPosition + new Vector3( 0, 0.3f, 0 ) } };
				break;
			}
			case "travel":
			{
				clip.FrameCount = 31;
				clip.Looping = true;
				var root = geometry.Bones[0];
				var positions = new Vector3[clip.FrameCount];
				for ( int f = 0; f < clip.FrameCount; f++ )
					positions[f] = geometry.Bones[0].FoxPosition + new Vector3( 0, 0.02f * MathF.Cos( f / 30f * 2 * MathF.PI ), f / 30f );
				clip.Tracks[root.NameHash] = new AnimationTrack { BoneHash = root.NameHash, BoneName = root.Name, Positions = positions };
				break;
			}
			default:
				return null;
		}
		return clip;
	}

	/// <summary>A bone the character lacks: NaN fails every comparison.</summary>
	static readonly Vector3 Missing = new Vector3( float.NaN );

	static string F( Vector3 v ) => string.Format( CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", v.X, v.Y, v.Z );
}
