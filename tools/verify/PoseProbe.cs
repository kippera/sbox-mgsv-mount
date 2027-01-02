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
///                         or a model path ending .fmdl that no recipe builds, on the rig POSE_RIG names (a vehicle)
///   POSE_CLIP=a,b         clips to apply: synthetic names (bind, arm_up, arm_down, knee, head, combo, wave, lift; "all",
///                         the default, is every one), or "&lt;mtar path&gt;#&lt;clip&gt;" once a decoder is hooked in through
///                         <see cref="ClipLoader"/>
///                         Without a ClipLoader of its own the probe uses <see cref="CatalogClip"/>: "core#&lt;role&gt;" is the
///                         recipe's own MotionCatalog clip for that role (idle, walk, run, crouch_idle, aim_idle, fly),
///                         "&lt;set&gt;#&lt;role&gt;" a named set's (e.g. tpp_soldier#walk), decoded by MotionLibrary as the mount does
///   POSE_FRAMES=0,7       frames to report and render (default: first, middle and last of each clip; "quarters": 0, 1/4,
///                         1/2 and 3/4 of the clip)
///   POSE_TRACK=a,b        print those bones' model-space positions each frame (where a pose sheet points the hands);
///                         "bone@x/y/z" a point that far from the bone in its Fox frame (metres), as a connection point
///   POSE_MUZZLES=set      print where the set's attacks fire from (SurviveAttack.Muzzles) in each reported frame
///   POSE_HEADING=1        print which way the root faces in each reported frame (degrees about Z from the model's
///                         front, nose up) and where it is (with POSE_ROOTMOVE=1, the clip's own travel)
///   POSE_OUT=dir          write each posed frame as OBJ + MTL + PNG for render.py ("&lt;recipe&gt;_&lt;clip&gt;_f&lt;frame&gt;"),
///                         CharacterProbe's layout. Never into the project: game data stays private
///   POSE_PLAYER=text     the player set (the player graph's clips) decoded for the first recipe whose id contains text:
///                        each clip's length, pace and direction, and each aim sheet's frames as the graph measures them
///                        (POSE_PLAYER_SHEETS=1: every frame's grid turn and measured turn and pitch); the item clips
///                        (box, cigar): waist and head height, and the frames the cigar hand is at the mouth
///   POSE_PAIR=a=b,...      two people's clips posed together (<see cref="PairProbe"/>)
///   POSE_PACE=text       each clip of the first recipe whose id contains text: length, how fast the body moves (cm per
///                        frame, averaged over its bones) in its first and last quarter second and between, and how far
///                        its first and last frames are from the standing, ready and crouched idles (cm)
///   POSE_BAKE=n|all|text  decode every catalogue clip for the first n recipes, all, or those whose id contains text, as
///                         the mount bakes them (MotionLibrary, then every frame's locals and every fourth frame's bones):
///                         clips per set, time per character (decode, bake work), non-finite values, recipes whose set
///                         gave fewer clips than it lists
///   POSE_STANCE=huge|text the standing box (CharacterStance: the idle's skin over its frames) against the model's draw
///                         bounds (the bind box grown by every bone of every clip, as AnimationBaker.Bounds), centre and
///                         size in metres, for every catalogue character over 8 m tall ("huge") or those whose id contains
///                         text; fails when a box isn't finite, is under 10 cm any way or its centre is outside the draw bounds.
///                         POSE_STANCE_OUT=dir also writes each one's idle skin points and both boxes as CSV (never into the project)
///   POSE_LEGS=all|text    human-rig characters whose bind hip height is off the median by more than POSE_LEGS_TOL
///                         (default 0.05; 0 lists all): leg length, and the idle's (POSE_LEGS_CLIP=role) hip height and
///                         knee bend at its first and middle frames; POSE_LEGS_REACH=1 adds each clip's farthest foot
///                         reach from the hip (about the leg length of whoever the clip was made for)
///   POSE_FOLD=all|text    that hanging the never-moving bones' skin on their parents (FoldStillBones) changes no pose
///   POSE_GROUPS=1         each mesh of the recipe: which body group choices draw it, its size, its bones and its textures
///   POSE_SHAPES=huge|text the boxes huge characters collide with (CharacterShapes), see ShapesProbe; POSE_SHAPES_OUT=dir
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

		if ( Env( "POSE_W2" ) == "1" )
		{
			var seen = new HashSet<string>();
			int withSet2 = 0, fullFirst = 0, partial = 0;
			var examples = new List<string>();
			foreach ( var r in catalog.Recipes )
			{
				CharacterGeometry g;
				try { g = builder.Build( r ); } catch ( Exception ) { continue; }
				foreach ( var piece in g.Pieces )
				{
					if ( piece.Model == null || !seen.Add( piece.Path ) ) continue;
					foreach ( var mesh in piece.Model.Meshes )
					{
						if ( mesh.BoneWeights2 == null ) continue;
						withSet2++;
						int full = 0, n = mesh.Positions.Length;
						float w2 = 0;
						for ( int v = 0; v < n; v++ )
						{
							float a = 0;
							for ( int k = 0; k < 4; k++ ) { a += mesh.BoneWeights[v * 4 + k]; w2 += mesh.BoneWeights2[v * 4 + k]; }
							if ( a >= 0.99f ) full++;
						}
						if ( full == n && w2 > 0 ) { fullFirst++; if ( examples.Count < 40 && !examples.Contains( piece.Path ) ) examples.Add( piece.Path ); }
						else if ( full < n ) partial++;
					}
				}
			}
			Console.WriteLine( $"{game}: pose: w2: {seen.Count} models, {withSet2} meshes with a second weight set: {fullFirst} where set 1 already sums to 1 and set 2 has weight, {partial} with set 1 short (real 8-weight); e.g. {string.Join( " ", examples )}" );
		}
		var key = Env( "POSE_RECIPE" ) ?? ( game == "gz" ? "uss0_main0_def" : game == "survive" ? "survivor_m" : "sna0_main0_def" );
		var recipe = Find( catalog.Recipes, key );
		// A model no catalogue entry builds (a vehicle: the walkers' mgm1_main0_def), on POSE_RIG's rig
		if ( recipe == null && key.EndsWith( ".fmdl", StringComparison.OrdinalIgnoreCase ) )
		{
			recipe = new CharacterRecipe { Id = System.IO.Path.GetFileNameWithoutExtension( key ), Group = "Vehicles", Source = key, Rig = Env( "POSE_RIG" ) };
			recipe.Models.Add( key );
		}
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

		if ( Env( "POSE_GROUPS" ) == "1" ) Groups( geometry );
		failures += CheckBind( game, geometry, true );

		var outDir = Env( "POSE_OUT" );
		if ( Env( "POSE_PAIR" ) is { } pairs )
		{
			var partner = Find( catalog.Recipes, Env( "POSE_PAIR_WITH" ) ?? "svs0_rfl_v00_a" );
			if ( partner == null ) { Console.WriteLine( $"{game}: pose: ! no POSE_PAIR_WITH recipe" ); return failures + 1; }
			return failures + PairProbe.Run( pairs, geometry, builder.Build( partner ), ( spec, body ) => CatalogClip( game, spec, index, packages, names, body ), Frames, outDir );
		}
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
		if ( Env( "POSE_FOLD" ) is { } fold ) failures += Fold( game, index, packages, catalog.Recipes, builder, fold );
		if ( Env( "POSE_PACE" ) is { } paced ) Pace( game, index, packages, catalog.Recipes, builder, paced );
		if ( Env( "POSE_PLAYER" ) is { } player ) failures += Player( game, index, packages, catalog.Recipes, builder, player );
		if ( Env( "POSE_BAKE" ) is { } bake ) failures += BakeSweep( game, index, packages, names, catalog.Recipes, builder, bake );
		if ( Env( "POSE_STANCE" ) is { } stance ) failures += Stance( game, index, packages, catalog.Recipes, builder, stance );
		if ( Env( "POSE_LEGS" ) is { } legs ) Legs( game, index, packages, catalog.Recipes, builder, legs );
		if ( Env( "POSE_SHAPES" ) is { } shapes ) failures += ShapesProbe.Run( game, index, packages, catalog.Recipes, builder, shapes );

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
			motions = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, FoxContent.FromName( game ).Game );
			motionsGame = game;
		}
		var split = spec.Split( '#' );
		string setName = split[0], role = split[1];
		if ( setName.StartsWith( "/" ) ) return DirectClip( setName, role, packages, index, geometry );
		if ( setName == "core" )
		{
			var problems = new List<string>();
			var watch = Stopwatch.StartNew();
			var clips = motions.ClipsFor( geometry.Recipe, geometry, problems );
			Console.WriteLine( $"{game}: pose: {geometry.Recipe?.Id}: set {MotionCatalog.SetFor( geometry.Recipe, FoxContent.FromName( game ).Game )?.Name ?? "none"}, {clips.Count} clips ({string.Join( ", ", clips.Select( c => c.Name + " = " + c.Source ) )}) in {watch.ElapsedMilliseconds} ms, {motions.SharedMs} ms of it shared"
				+ ( problems.Count > 0 ? "; " + string.Join( "; ", problems ) : "" ) );
			return clips.FirstOrDefault( c => c.Name == role );
		}
		var set = MotionCatalog.Find( setName ) ?? throw new ArgumentException( $"no motion set {setName}" );
		var reference = MotionCatalog.Resolve( set ).FirstOrDefault( c => c.Role == role ) ?? throw new ArgumentException( $"set {setName} has no {role}" );
		var rig = set.Rig ?? MotionCatalog.Find( set.Base )?.Rig;
		return motions.Load( reference, rig, geometry, !rig.EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase ) );
	}

	/// <summary>"/Assets/...mtar#n": clip n of any archive, decoded against POSE_RIG or the recipe's rig (rigs study).</summary>
	static AnimationClip DirectClip( string mtarPath, string which, PackageIndex packages, FileIndex index, CharacterGeometry geometry )
	{
		byte[] Read( string path ) => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null;
		var archive = MtarFile.Read( Read( mtarPath ) ?? throw new ArgumentException( "no " + mtarPath ) );
		if ( which == "scan" )
		{
			var scanRig = FoxRig.Read( Read( Env( "POSE_RIG" ) ?? geometry.Recipe.Rig ) );
			bool scanAnimal = !( Env( "POSE_RIG" ) ?? geometry.Recipe.Rig ).EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase );
			for ( int c = 0; c < archive.Entries.Count; c++ )
			{
				try
				{
					var g = archive.ReadClip( c );
					if ( Env( "POSE_SCAN_ALL" ) != "1" && !g.Looping ) continue;
					var rep = new MotionDecodeReport();
					var decoded = MotionDecoder.Decode( g, scanRig, geometry, "", new MotionDecodeOptions { RecentreRoot = scanAnimal }, rep );
					if ( decoded == null ) continue;
					float lifted = ( Env( "POSE_LIFT" ) is { } lf2 ? lf2 == "1" : scanAnimal ) ? CharacterPose.LiftAboveFloor( geometry, decoded ) : 0;
					var pose = new CharacterPose( geometry, decoded );
					string Frame( int f )
					{
						var model = pose.Model( f );
						var (pos, _) = CharacterPose.Skin( geometry, model );
						float lo = float.MaxValue, hi = float.MinValue;
						foreach ( var list in pos ) foreach ( var q in list ) { lo = Math.Min( lo, q.Z ); hi = Math.Max( hi, q.Z ); }
						return $"root z {model[0].Position.Z:0} skin z {lo:0}..{hi:0}";
					}
					Console.WriteLine( $"pose: scan #{c} {g.FrameCount} frames loop {g.Looping}: f0 {Frame( 0 )}; mid {Frame( pose.FrameCount / 2 )}; root travel {F( rep.RootTravel )} m; lift {lifted:0} in; IK miss {rep.WorstIkMiss * 100:0} cm" );
				}
				catch ( Exception e ) { Console.WriteLine( $"pose: scan #{c}: {e.Message}" ); }
			}
			return null;
		}
		int clipIndex = int.Parse( which );
		var rigPath = Env( "POSE_RIG" ) ?? geometry.Recipe?.Rig ?? throw new ArgumentException( "no rig" );
		var rig = FoxRig.Read( Read( rigPath ) ?? throw new ArgumentException( "no " + rigPath ) );
		var gani = archive.ReadClip( clipIndex );
		if ( Env( "POSE_LT" ) == "1" )
		{
			// Position tracks of LocalTransform / Transform units: first value against the bone's bind offset from its parent
			var byCode = new Dictionary<uint, int>();
			for ( int i = 0; i < geometry.Bones.Count; i++ ) byCode[(uint)geometry.Bones[i].NameHash] = i;
			foreach ( var cu in gani.Units )
				for ( int k = 0; k < cu.Curves.Length; k++ )
				{
					var curve = cu.Curves[k];
					if ( curve == null || curve.IsRotation ) continue;
					if ( !rig.TrackOfSegment( cu.Layout.Segments[k].Id, out var ru, out int t ) ) continue;
					if ( ru.Type != RigUnitType.LocalTransform && ru.Type != RigUnitType.Transform ) continue;
					int bone = ru.Bones.Length > 0 && ru.Bones[0] < rig.Bones.Count && byCode.TryGetValue( rig.Bones[ru.Bones[0]].NameHash, out int bi ) ? bi : -1;
					if ( bone < 0 ) continue;
					var bind = AnimationSpace.FoxBindLocal( geometry, bone );
					var v0 = curve.SampleVector( 0 );
					var vm = curve.SampleVector( gani.FrameCount / 2 );
					var parent = geometry.Bones[bone].Parent;
					var modelBind = geometry.Bones[bone].FoxPosition;
					Console.WriteLine( $"pose: lt unit {ru.Index} {ru.Type} {geometry.Bones[bone].Name}: value f0 {F( v0 )} mid {F( vm )}; bind local {F( bind )} (|{bind.Length():0.###}|); bind model {F( modelBind )}" );
				}
		}
		if ( Env( "POSE_LAYOUT" ) == "1" && archive.Layout != null )
		{
			// The archive's units against the rig's: segment ids and kinds per unit
			for ( int u = 0; u < archive.Layout.Units.Count; u++ )
			{
				var unit = archive.Layout.Units[u];
				var ids = string.Join( ",", unit.Segments.Select( x => x.Id + ( x.Type == GaniSegmentType.Quaternion || x.Type == GaniSegmentType.QuaternionDiff ? "q" : "v" ) ) );
				string rigSide = string.Join( "; ", unit.Segments.Select( x => rig.TrackOfSegment( x.Id, out var ru, out int t ) ? $"{ru.Index}:{ru.Type}/{t}" : "none" ).Distinct() );
				Console.WriteLine( $"pose: layout unit {u} hash {unit.NameHash:x8} segs [{ids}] -> rig {rigSide}" );
			}
			for ( int u = 0; u < rig.Units.Count; u++ ) Console.WriteLine( $"pose: rig unit {u} {rig.Units[u].Type} tracks {rig.Units[u].FirstSegment}+{rig.Units[u].TrackCount} bones {string.Join( ",", rig.Units[u].Bones.Select( b => b >= 0 && b < rig.Bones.Count ? rig.Bones[b].NameHash.ToString( "x8" ) : "?" ) )}" );
		}
		bool animal = !rigPath.EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase );
		var options = new MotionDecodeOptions { RecentreRoot = Env( "POSE_RECENTRE" ) is { } r ? r == "1" : animal, ApplyRootTranslation = Env( "POSE_ROOTMOVE" ) == "1" };
		var report = new MotionDecodeReport();
		var clip = MotionDecoder.Decode( gani, rig, geometry, mtarPath + "#" + which, options, report );
		Console.WriteLine( $"pose: pruned {geometry.PrunedBones}, folded {geometry.FoldedBones}, base {geometry.BaseBones}" );
		if ( Env( "POSE_PIECE" ) is { } pieceText )
			foreach ( var piece in geometry.Pieces.Where( x => x.Path.Contains( pieceText ) ) )
			{
				var mb = piece.Model.Bones;
				var weightBy = new int[mb.Count];
				foreach ( var mesh in piece.Model.Meshes )
					if ( mesh.BoneIndices != null )
						for ( int k = 0; k < mesh.BoneIndices.Length; k++ ) if ( mesh.BoneWeights[k] > 0 && mesh.BoneIndices[k] < mb.Count ) weightBy[mesh.BoneIndices[k]]++;
				foreach ( var mesh in piece.Model.Meshes )
				{
					if ( mesh.BoneWeights2 == null ) continue;
					var s1 = new List<float>(); var s2 = new List<float>(); var b2 = new SortedDictionary<int, int>();
					for ( int v = 0; v < mesh.Positions.Length; v++ )
					{
						float a = 0, c = 0;
						for ( int k = 0; k < 4; k++ ) { a += mesh.BoneWeights[v * 4 + k]; c += mesh.BoneWeights2[v * 4 + k]; if ( mesh.BoneWeights2[v * 4 + k] > 0 ) b2[mesh.BoneIndices2[v * 4 + k]] = b2.TryGetValue( mesh.BoneIndices2[v * 4 + k], out int q ) ? q + 1 : 1; }
						s1.Add( a ); s2.Add( c );
					}
					s1.Sort(); s2.Sort();
					Console.WriteLine( $"pose: piece mesh {mesh.Index} ({mesh.Layout}): weight sums set1 min {s1[0]:0.###} med {s1[s1.Count / 2]:0.###} max {s1[^1]:0.###}; set2 min {s2[0]:0.###} med {s2[s2.Count / 2]:0.###} max {s2[^1]:0.###}; set2 bones {string.Join( " ", b2.Take( 10 ).Select( x => x.Key + "x" + x.Value ) )}" );
				}
				for ( int b = 0; b < mb.Count; b++ )
					Console.WriteLine( $"pose: piece bone {b} {mb[b].Name ?? mb[b].NameHash.ToString( "x" )} parent {( mb[b].Parent >= 0 ? mb[b].Parent.ToString() : "-" )} -> merged {( piece.BoneMap[b] >= 0 ? geometry.Bones[piece.BoneMap[b]].Name : "-" )}; weighted {weightBy[b]}" );
			}
		var roots = Enumerable.Range( 0, geometry.Bones.Count ).Where( b => geometry.Bones[b].Parent < 0 ).Select( b => geometry.Bones[b].Name ).ToList();
		Console.WriteLine( $"pose: roots ({roots.Count}): {string.Join( ", ", roots.Take( 12 ) )}" );
		if ( Env( "POSE_BONES" ) == "1" )
			for ( int b = 0; b < geometry.Bones.Count; b++ )
			{
				var bone = geometry.Bones[b];
				bool driven = clip != null && clip.Tracks.ContainsKey( bone.NameHash );
				Console.WriteLine( $"pose: bone {b} {bone.Name} parent {( bone.Parent >= 0 ? geometry.Bones[bone.Parent].Name : "-" )} fox {F( bone.FoxPosition )} {( driven ? "driven" : "" )}" );
			}
		Console.WriteLine( $"pose: direct {mtarPath}#{which} on {rigPath}: {gani.FrameCount} frames, loop {gani.Looping}, units used [{string.Join( ", ", report.UnitsUsed.Select( p => p.Key + " " + p.Value ) )}] skipped [{string.Join( ", ", report.UnitsSkipped.Select( p => p.Key + " " + p.Value ) )}], missing bones {report.MissingBones.Count}, unmapped curves {report.UnmappedCurves}, worst IK miss {report.WorstIkMiss * 100:0.0} cm, root travel {F( report.RootTravel )} m, ground {geometry.GroundOffset / FmdlCoordinates.Scale:0.###} m, recentre {options.RecentreRoot}" );
		if ( clip != null ) clip.Name = System.IO.Path.GetFileNameWithoutExtension( mtarPath ) + "_" + which;
		if ( clip != null && ( Env( "POSE_LIFT" ) is { } lf ? lf == "1" : animal ) ) Console.WriteLine( $"pose: lifted {CharacterPose.LiftAboveFloor( geometry, clip ):0.#} in" );
		return clip;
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
			// POSE_TRACK=bone,bone: those bones' model-space positions (s&box axes, inches), to read where a pose sheet points
			if ( Env( "POSE_TRACK" ) is { } track )
				foreach ( var entry in track.Split( ';', ',' ) )
				{
					// "bone@x/y/z": a point that far from the bone in its own Fox frame (metres), as a connection point hangs
					var parts = entry.Split( '@' );
					string name = parts[0];
					int tb = geometry.Bones.FindIndex( b => string.Equals( b.Name, name, StringComparison.OrdinalIgnoreCase ) );
					if ( tb < 0 ) tb = geometry.FindBone( name );
					if ( tb < 0 ) continue;
					var at = model[tb].Position;
					if ( parts.Length > 1 && parts[1].Split( '/' ) is { Length: 3 } o )
						at += Vector3.Transform( AnimationSpace.Position( new Vector3( float.Parse( o[0], CultureInfo.InvariantCulture ), float.Parse( o[1], CultureInfo.InvariantCulture ), float.Parse( o[2], CultureInfo.InvariantCulture ) ) ), model[tb].Rotation );
					Console.WriteLine( $"{game}: pose:     track {entry} at {F( at )}" );
				}
			// POSE_HEADING=1: which way the root faces (s&box degrees about Z from +X, and how far its nose is up), and where it is
			if ( Env( "POSE_HEADING" ) == "1" )
			{
				var nose = Vector3.Transform( Vector3.UnitX, model[0].Rotation );
				float heading = MathF.Atan2( nose.Y, nose.X ) * 180f / MathF.PI;
				float pitch = MathF.Asin( Math.Clamp( nose.Z, -1f, 1f ) ) * 180f / MathF.PI;
				Console.WriteLine( $"{game}: pose:     heading {heading:0.0} deg, nose up {pitch:0.0} deg, root at {F( model[0].Position )}" );
			}
			// POSE_MUZZLES=set: where that motion set's guns and launchers fire from in this frame (s&box axes, inches; the way as a unit)
			if ( Env( "POSE_MUZZLES" ) is { } muzzleSet )
				foreach ( var attack in ( (IEnumerable<SurviveAttack>)WandererProfiles.Find( muzzleSet )?.Attacks ?? BossProfiles.Find( muzzleSet ) ?? Array.Empty<SurviveAttack>() ) )
					foreach ( var muzzle in attack.Muzzles )
					{
						int mb = geometry.Bones.FindIndex( b => b.Name == muzzle.Bone || b.Name == muzzle.HashedBone );
						if ( mb < 0 ) { Console.WriteLine( $"{game}: pose:     ! muzzle {muzzle.Name}: no bone {muzzle.Bone}" ); failures++; continue; }
						var at = model[mb].Position + Vector3.Transform( muzzle.EngineOffset, model[mb].Rotation );
						var way = Vector3.Transform( muzzle.EngineForward, model[mb].Rotation );
						Console.WriteLine( $"{game}: pose:     muzzle {attack.Name}/{muzzle.Name} at {F( at )} way {F( way )}" );
					}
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
		var tornBy = new Dictionary<int, int>();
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
					if ( ratio > 3 ) { torn++; if ( Env( "POSE_TORN" ) == "1" ) tornBy[i] = tornBy.TryGetValue( i, out int tb ) ? tb + 1 : 1; }
				}
		}
		foreach ( var pair in tornBy )
		{
			var batch = geometry.Batches[pair.Key];
			var piece = geometry.Pieces[batch.Piece];
			// bones this batch's torn-ish vertices use
			var used = new SortedDictionary<string, int>();
			for ( int v = 0; v < batch.Mesh.Positions.Count; v++ ) { var nm = geometry.Bones[batch.Bones[v * 4]].Name; used[nm] = used.TryGetValue( nm, out int u ) ? u + 1 : 1; }
			for ( int v = 0, shown = 0; v < batch.Mesh.Positions.Count && shown < 4; v++ )
				if ( batch.Bones[v * 4] == 0 ) { shown++; Console.WriteLine( $"pose:       v{v}: {string.Join( " ", Enumerable.Range( 0, 4 ).Select( k => geometry.Bones[batch.Bones[v * 4 + k]].Name + ":" + batch.Weights[v * 4 + k].ToString( "0.###" ) ) )}" ); }
			string group = batch.BodyGroup >= 0 ? $", body group {geometry.BodyGroups[batch.BodyGroup].Name} choices {string.Join( "/", batch.Choices )}" : "";
			string Parent( string bone ) { int b = geometry.Bones.FindIndex( x => x.Name == bone ); int p = b >= 0 ? geometry.Bones[b].Parent : -1; return p >= 0 ? geometry.Bones[p].Name : "none"; }
			Console.WriteLine( $"pose:     torn in mesh {pair.Key} ({batch.Mesh.Positions.Count} vertices, piece {piece.Path}, matched {piece.MatchedBones} added {piece.AddedBones}{group}): {pair.Value}; top bones {string.Join( ", ", used.OrderByDescending( x => x.Value ).Take( 6 ).Select( x => x.Key + " " + x.Value + " (under " + Parent( x.Key ) + ")" ) )}" );
		}
		return (largest, torn);
	}

	/// <summary>Each mesh: when it is drawn, its surface, its size as built and the bones it hangs on.</summary>
	static void Groups( CharacterGeometry geometry )
	{
		foreach ( var group in geometry.BodyGroups ) Console.WriteLine( $"pose:   group {group.Name}: {string.Join( " | ", group.Choices.Select( c => c.Label ) )}" );
		for ( int i = 0; i < geometry.Batches.Count; i++ )
		{
			var batch = geometry.Batches[i];
			var (lo, hi) = (new Vector3( float.MaxValue ), new Vector3( float.MinValue ));
			foreach ( var p in batch.Mesh.Positions ) (lo, hi) = (Vector3.Min( lo, p ), Vector3.Max( hi, p ));
			var used = new Dictionary<string, float>();
			for ( int v = 0; v < batch.Bones.Count; v++ ) if ( batch.Weights[v] > 0 ) used[geometry.Bones[batch.Bones[v]].Name] = used.TryGetValue( geometry.Bones[batch.Bones[v]].Name, out float w ) ? w + batch.Weights[v] : batch.Weights[v];
			Console.WriteLine( $"pose:   mesh {i}: {( batch.BodyGroup < 0 ? "always" : $"{geometry.BodyGroups[batch.BodyGroup].Name} {string.Join( "/", batch.Choices )}" )}, {System.IO.Path.GetFileName( geometry.Pieces[batch.Piece].Path )}, {batch.Mesh.Surface.Technique}, {batch.Mesh.Positions.Count} vertices, {lo:0} .. {hi:0}: {string.Join( ", ", used.OrderByDescending( u => u.Value ).Take( 8 ).Select( u => $"{u.Key} {u.Value:0}" ) )}" );
			var surface = batch.Mesh.Surface;
			string Map( string role, FmdlTexture texture ) => surface.Override( role ) is { } swapped ? "swapped " + System.IO.Path.GetFileName( swapped.Path ?? $"{swapped.Hash:x}" ) : texture is null ? "none" : System.IO.Path.GetFileName( texture.FtexPath ?? $"{texture.PathHash:x}" );
			Console.WriteLine( $"pose:     material {surface.Material}, colour {Map( "Base_Tex_SRGB", surface.Color )}, normal {Map( "NormalMap_Tex_NRM", surface.Normal )}, layer {Map( "Layer_Tex_SRGB", surface.Layer )}, mask {Map( "LayerMask_Tex_LIN", surface.LayerMask )}, {surface.Blend}" );
		}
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
	/// <summary>
	/// POSE_PLAYER: the player set (PlayerRoles, the player graph's clips) decoded for the first recipe whose id contains
	/// the text: every clip decodes; each one's length and loop flag, its ground pace (inches a second, as the graph places
	/// it) and which way it goes (forward, left); and each aim sheet's frames as the graph measures them (PlayerSheets:
	/// the right hand's barrel, degrees left and up). Fails a clip that doesn't decode, a ready move that doesn't travel,
	/// a sheet missing or off its grid.
	/// </summary>
	static int Player( string game, FileIndex index, PackageIndex packages, List<CharacterRecipe> recipes, CharacterBuilder builder, string which )
	{
		var fox = FoxContent.FromName( game ).Game;
		var set = fox == FoxGame.Tpp ? MotionCatalog.Find( "tpp_player" ) : fox == FoxGame.Gz ? MotionCatalog.Find( "gz_player" ) : null;
		if ( set is null ) { Console.WriteLine( $"{game}: pose: player: no player set in this game" ); return 0; }
		var recipe = recipes.FirstOrDefault( r => r.Id.IndexOf( which, StringComparison.OrdinalIgnoreCase ) >= 0 );
		if ( set is null || recipe is null ) { Console.WriteLine( $"{game}: pose: player: no player set or nobody like {which}" ); return 1; }
		var library = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, fox );
		var geometry = builder.Build( recipe );
		var problems = new List<string>();
		var clips = library.ClipsFor( set, geometry, problems );
		int failures = problems.Count;
		foreach ( var problem in problems ) Console.WriteLine( $"{game}: pose: player: ! {problem}" );
		Console.WriteLine( $"{game}: pose: player: {recipe.Id} ({recipe.Title}), set {set.Name} for people: {MotionCatalog.ForPeople( MotionCatalog.SetFor( recipe, fox ) )}, {clips.Count} of {set.Clips.Count} clips decoded" );
		foreach ( var clip in clips )
		{
			float speed = MotionLibrary.GroundSpeed( geometry, clip, out var direction ) * 39.3701f;
			string pace = speed > 1f ? $"{speed,6:0} in/s toward ({direction.Z:0.00} ahead, {direction.X:0.00} left)" : "in place";
			Console.WriteLine( $"{game}: pose: player:   {clip.Name,-24} {clip.FrameCount,4} frames {clip.Duration,5:0.00} s {( clip.Looping ? "loop" : "once" )}  {pace}  root travel {clip.RootTravel.Length() * 39.3701f:0} in" );
			if ( PlayerRoles.Actions.Contains( clip.Name ) && MotionLibrary.TravelText( clip, 10, 39.3701f ) is { } travelled )
				Console.WriteLine( $"{game}: pose: player:     root (in, s:ahead/left) {travelled}" );
			if ( clip.Name.Contains( "ready_" ) && clip.Name.Contains( "_walk_" ) | clip.Name.Contains( "_run_" ) | clip.Name.Contains( "_crawl_" ) && speed <= 1f )
			{
				Console.WriteLine( $"{game}: pose: player: ! {clip.Name} doesn't travel: the graph leaves it out" );
				failures++;
			}
		}
		failures += PlayerItems( game, geometry, clips );
		failures += PlayerHoldsProbe( game, geometry, clips );
		// The aim sheets: where each frame points the right hand's barrel (PlayerSheets, from the weapon's standing sheet):
		// each row should hold one pitch, falling row by row, and on the rows short of straight up or down each frame's
		// turn should be its column's (PlayerRoles.SheetYaw). POSE_PLAYER_SHEETS=1 prints every frame
		bool dump = Env( "POSE_PLAYER_SHEETS" ) == "1";
		foreach ( var weapon in PlayerRoles.Weapons )
		{
			var standSheet = clips.FirstOrDefault( c => c.Name == PlayerRoles.SheetFor( weapon, "stand" ) );
			if ( standSheet is null || PlayerSheets.Barrel( geometry, standSheet ) is not { } barrel ) { Console.WriteLine( $"{game}: pose: player: ! {weapon}: no standing sheet or right hand" ); failures++; continue; }
			foreach ( var stance in new[] { "stand", "crouch", "prone" } )
			{
				string sheetRole = PlayerRoles.SheetFor( weapon, stance );
				var sheet = clips.FirstOrDefault( c => c.Name == sheetRole );
				if ( sheet is null ) { Console.WriteLine( $"{game}: pose: player: ! {sheetRole}: no sheet" ); failures++; continue; }
				int columns = PlayerRoles.ColumnsOf( sheetRole );
				var frames = PlayerSheets.Measure( geometry, new CharacterPose( geometry, sheet, CharacterPose.RootMotion.InPlace ), columns, barrel );
				float worstTurn = 0f, worstSpread = 0f;
				var rows = new List<float>();
				for ( int row = 0; row * columns < frames.Count; row++ )
				{
					var cells = frames.Skip( row * columns ).Take( columns ).ToArray();
					float pitch = cells.Average( c => c.Pitch );
					rows.Add( pitch );
					worstSpread = MathF.Max( worstSpread, cells.Max( c => c.Pitch ) - cells.Min( c => c.Pitch ) );
					if ( MathF.Abs( pitch ) < 50f )
						foreach ( var c in cells )
						{
							float off = MathF.Abs( ( ( c.MeasuredYaw - c.Yaw ) % 360f + 540f ) % 360f - 180f );
							worstTurn = MathF.Max( worstTurn, off );
						}
				}
				bool falling = rows.Zip( rows.Skip( 1 ), ( a, b ) => a > b ).All( x => x );
				// (prone his whole body rolls with the turn, and the game's frames land looser: up to 14 degrees)
				float tolerance = stance == "prone" ? 16f : 5f;
				bool bad = worstTurn > tolerance || worstSpread > tolerance || !falling || rows.Count < 3;
				Console.WriteLine( $"{game}: pose: player:   {sheetRole}: {sheet.FrameCount} frames, {columns} columns ({PlayerRoles.SheetYaw( 0, columns ):0} to {PlayerRoles.SheetYaw( columns - 1, columns ):0} deg); rows' pitch "
					+ $"{string.Join( " ", rows.Select( r => r.ToString( "0.#" ) ) )} (spread in a row up to {worstSpread:0}); turn off its column's by up to {worstTurn:0} deg{( bad ? " !" : "" )}" );
				if ( bad ) failures++;
				if ( dump )
					foreach ( var c in frames )
						Console.WriteLine( $"{game}: pose: player:     #{c.Frame,-3} grid {c.Yaw,5:0}  measured {c.MeasuredYaw,5:0}/{c.Pitch,4:0}" );
			}
		}
		return failures;
	}

	/// <summary>
	/// POSE_PLAYER, the holds (PlayerHolds, the player graph's "weapon" values): which kinds are composed; standing and
	/// crouched ready, the right and left wrists (inches, s&amp;box axes, feet origin) and where the gun points (degrees left
	/// and up: the hand's turn against the hold's, the gun level and ahead in its own hold); how far the hands fall short;
	/// each sheet's frames and its centre's aim; the barrel in the right hand. Fails a kind the set has a hold for that isn't
	/// composed, a standing sheet whose centre doesn't point within 5 degrees of ahead and level, a reach short by more than
	/// 3 in when ready.
	/// </summary>
	static int PlayerHoldsProbe( string game, CharacterGeometry geometry, List<AnimationClip> clips )
	{
		var byRole = new Dictionary<string, AnimationClip>( StringComparer.OrdinalIgnoreCase );
		foreach ( var c in clips ) byRole.TryAdd( c.Name, c );
		var composed = PlayerHolds.Compose( geometry, byRole );
		int failures = 0;
		Console.WriteLine( $"{game}: pose: player: holds: {string.Join( ", ", composed.Kinds )}" );
		foreach ( var kind in PlayerHolds.All.Where( k => byRole.ContainsKey( PlayerRoles.HoldOf( k ) ) && !composed.Kinds.Contains( k ) ) )
		{
			Console.WriteLine( $"{game}: pose: player: holds: ! {kind} has a hold but wasn't composed" );
			failures++;
		}
		int right = geometry.FindBone( PlayerHolds.RightHand ), left = geometry.FindBone( PlayerHolds.LeftHand );
		string V( System.Numerics.Vector3 v ) => $"{v.X,5:0.0} {v.Y,5:0.0} {v.Z,5:0.0}";
		foreach ( var kind in composed.Kinds )
		{
			var hold = new CharacterPose( geometry, byRole[PlayerRoles.HoldOf( kind )], CharacterPose.RootMotion.InPlace ).Local( 0 );
			var ownGun = PlayerHolds.GunInHand( geometry, hold );
			foreach ( var stance in new[] { "stand", "crouch", "prone" } )
			{
				if ( !composed.Ready.TryGetValue( (kind, stance), out var ready ) ) continue;
				var model = CharacterPose.ToModel( geometry, ready );
				var d = System.Numerics.Vector3.Normalize( System.Numerics.Vector3.Transform( System.Numerics.Vector3.UnitX, model[right].Rotation * ownGun ) );
				float yaw = MathF.Atan2( d.Y, d.X ) * 180f / MathF.PI, pitch = MathF.Asin( Math.Clamp( d.Z, -1f, 1f ) ) * 180f / MathF.PI;
				Console.WriteLine( $"{game}: pose: player: holds:   {kind,-10} {stance,-6} ready: right wrist {V( model[right].Position )} | left wrist {V( model[left].Position )} | gun {yaw,4:0} {pitch,4:0}" );
			}
			foreach ( var stance in new[] { "stand", "crouch", "prone" } )
				if ( composed.Sheets.TryGetValue( (kind, stance), out var sheet ) )
				{
					var centre = sheet.OrderBy( p => p.Angles.Length() ).First();
					Console.WriteLine( $"{game}: pose: player: holds:   {kind,-10} {stance,-6} sheet: {sheet.Count} frames, pitch {sheet.Max( p => p.Angles.Y ):0} to {sheet.Min( p => p.Angles.Y ):0}, nearest level frame #{centre.Frame} at {centre.Angles.X:0}/{centre.Angles.Y:0}" );
					if ( stance == "stand" && centre.Angles.Length() > 5f ) { Console.WriteLine( $"{game}: pose: player: holds: ! {kind} standing sheet centre off" ); failures++; }
				}
			if ( composed.Aimed.Count > 0 )
				foreach ( var stance in new[] { "stand", "crouch", "prone" } )
					if ( composed.Aimed.ContainsKey( (kind, stance) ) ) Console.WriteLine( $"{game}: pose: player: holds:   {kind,-10} {stance,-6} aims with one pose" );
			if ( composed.Barrels.TryGetValue( kind, out var barrel ) )
				Console.WriteLine( $"{game}: pose: player: holds:   {kind,-10} barrel in the right hand {barrel.X:0.000} {barrel.Y:0.000} {barrel.Z:0.000}" );
		}
		foreach ( var (what, miss) in composed.Misses )
		{
			bool bad = what.EndsWith( "ready", StringComparison.Ordinal ) && miss > 3f;
			Console.WriteLine( $"{game}: pose: player: holds:   reach short {what}: {miss:0.0} in{( bad ? " !" : "" )}" );
			if ( bad ) failures++;
		}
		return failures;
	}

	/// <summary>
	/// POSE_PLAYER, the items (the player graph's "item": the box, the cigar): each item clip the set lists decoded or
	/// not; the waist's and head's height above the feet (inches) at its first, middle and last frames against the
	/// normal idle, crouched idle and prone idle (which stance a box clip is); and for the cigar clips the frames where the
	/// right wrist (SKL_023_RHAND) is within 10 in of the head (SKL_004_HEAD), the cigar at the mouth, with the
	/// distance every 15 frames. Fails an item clip the set lists that doesn't decode.
	/// </summary>
	static int PlayerItems( string game, CharacterGeometry geometry, List<AnimationClip> clips )
	{
		int Bone( string name ) => geometry.Bones.FindIndex( b => string.Equals( b.Name, name, StringComparison.OrdinalIgnoreCase ) );
		int waist = Bone( "SKL_000_WAIST" ), head = Bone( "SKL_004_HEAD" ), hand = Bone( "SKL_023_RHAND" );
		if ( waist < 0 || head < 0 || hand < 0 ) { Console.WriteLine( $"{game}: pose: player: items: ! no waist, head or right hand bone" ); return 1; }
		var fox = FoxContent.FromName( game ).Game;
		var listed = ( fox == FoxGame.Tpp ? MotionCatalog.Find( "tpp_player" ) : MotionCatalog.Find( "gz_player" ) ).Clips
			.Select( c => c.Role ).Where( r => r.StartsWith( "box_", StringComparison.Ordinal ) || r.StartsWith( "cigar_", StringComparison.Ordinal ) ).ToList();
		Console.WriteLine( $"{game}: pose: player: items: {listed.Count} item clips listed, {clips.Count( c => listed.Contains( c.Name ) )} decoded" );
		int failures = 0;
		foreach ( var role in listed.Where( r => !clips.Any( c => c.Name == r ) ) ) { Console.WriteLine( $"{game}: pose: player: items: ! {role} didn't decode" ); failures++; }
		string Heights( AnimationClip clip, int frame )
		{
			var model = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace ).Model( Math.Min( frame, clip.FrameCount - 1 ) );
			return $"waist {model[waist].Position.Z,4:0} head {model[head].Position.Z,4:0}";
		}
		foreach ( var reference in new[] { PlayerRoles.Idle, PlayerRoles.CrouchIdle, PlayerRoles.ProneIdle } )
			if ( clips.FirstOrDefault( c => c.Name == reference ) is { } stance )
				Console.WriteLine( $"{game}: pose: player: items:   (for comparison) {reference,-18} {Heights( stance, 0 )}" );
		foreach ( var clip in clips.Where( c => listed.Contains( c.Name ) ) )
		{
			int last = clip.FrameCount - 1;
			Console.WriteLine( $"{game}: pose: player: items:   {clip.Name,-22} {clip.FrameCount,4} frames {clip.Duration,5:0.00} s {( clip.Looping ? "loop" : "once" )}  first {Heights( clip, 0 )}, middle {Heights( clip, last / 2 )}, last {Heights( clip, last )}" );
			if ( !clip.Name.StartsWith( "cigar_", StringComparison.Ordinal ) ) continue;
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
			var apart = Enumerable.Range( 0, pose.FrameCount ).Select( f => { var m = pose.Model( f ); return Vector3.Distance( m[hand].Position, m[head].Position ); } ).ToArray();
			var windows = new List<string>();
			for ( int f = 0; f < apart.Length; f++ )
			{
				if ( apart[f] >= 10f ) continue;
				int start = f;
				while ( f + 1 < apart.Length && apart[f + 1] < 10f ) f++;
				windows.Add( $"{start}-{f}" );
			}
			Console.WriteLine( $"{game}: pose: player: items:     right wrist within 10 in of the head: frames {( windows.Count > 0 ? string.Join( ", ", windows ) : "none" )}; closest {apart.Min():0.0} in at {Array.IndexOf( apart, apart.Min() )}" );
			Console.WriteLine( $"{game}: pose: player: items:     wrist to head every 15 frames (in): {string.Join( " ", apart.Where( ( _, i ) => i % 15 == 0 ).Select( d => d.ToString( "0" ) ) )}" );
		}
		return failures;
	}

	/// <summary>POSE_PACE: how evenly each clip runs, and what a fade into and out of it has to bridge.</summary>
	static void Pace( string game, FileIndex index, PackageIndex packages, List<CharacterRecipe> recipes, CharacterBuilder builder, string which )
	{
		var library = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, FoxContent.FromName( game ).Game );
		var recipe = recipes.FirstOrDefault( r => r.Id.IndexOf( which, StringComparison.OrdinalIgnoreCase ) >= 0 );
		if ( recipe is null ) { Console.WriteLine( $"{game}: pose: pace: nobody like {which}" ); return; }
		var geometry = builder.Build( recipe );
		var clips = library.ClipsFor( recipe, geometry );
		static float Apart( BoneTransform[] a, BoneTransform[] b )
		{
			float sum = 0;
			for ( int i = 0; i < a.Length; i++ ) sum += Vector3.Distance( a[i].Position, b[i].Position );
			return sum / a.Length * 2.54f;
		}
		BoneTransform[] First( string role ) => clips.FirstOrDefault( c => c.Name == role ) is { } c ? new CharacterPose( geometry, c, CharacterPose.RootMotion.InPlace ).Model( 0 ) : null;
		var stances = new[] { ("idle", First( MotionRoles.Idle )), ("ready", First( MotionRoles.AimIdle )), ("crouch", First( MotionRoles.CrouchIdle )) };
		Console.WriteLine( $"{game}: pose: pace: {recipe.Id}, {clips.Count} clips" );
		foreach ( var clip in clips )
		{
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
			var frames = Enumerable.Range( 0, pose.FrameCount ).Select( pose.Model ).ToArray();
			var steps = Enumerable.Range( 0, Math.Max( frames.Length - 1, 0 ) ).Select( f => Apart( frames[f], frames[f + 1] ) ).ToArray();
			int q = Math.Min( (int)( clip.FrameRate * 0.25f ), steps.Length / 3 );
			string pace = q > 0 ? $"start {steps.Take( q ).Average():0.00} mid {steps.Skip( q ).Take( steps.Length - 2 * q ).Average():0.00} end {steps.Skip( steps.Length - q ).Average():0.00} worst {steps.Max():0.0}@{Array.IndexOf( steps, steps.Max() )}" : "held";
			string from = string.Join( " ", stances.Where( s => s.Item2 != null ).Select( s => $"{s.Item1} {Apart( frames[0], s.Item2 ):0}/{Apart( frames[^1], s.Item2 ):0}" ) );
			Console.WriteLine( $"{game}: pose: pace:   {clip.Name,-26} {frames.Length / clip.FrameRate,6:0.00} s {( clip.Looping ? "loop" : "once" )}  {pace}  from/to {from}" );
		}
	}

	/// <summary>POSE_FOLD: every clip's skin with and without the bones that never move (CharacterGeometry.FoldStillBones).</summary>
	static int Fold( string game, FileIndex index, PackageIndex packages, List<CharacterRecipe> recipes, CharacterBuilder builder, string which )
	{
		var library = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, FoxContent.FromName( game ).Game );
		int failures = 0, seen = 0, changed = 0;
		float worst = 0;
		foreach ( var recipe in recipes.Where( r => which == "all" || r.Id.IndexOf( which, StringComparison.OrdinalIgnoreCase ) >= 0 ) )
		{
			var geometry = builder.Build( recipe );
			if ( geometry.IsEmpty || geometry.BodyGroups.Count == 0 ) continue;
			var clips = library.ClipsFor( recipe, geometry, new List<string>() );
			if ( clips.Count == 0 ) continue;
			seen++;
			var models = clips.Select( c => new CharacterPose( geometry, c ) ).SelectMany( p => new[] { p.Model( 0 ), p.Model( p.FrameCount / 2 ) } ).ToList();
			var before = models.Select( m => CharacterPose.Skin( geometry, m ).Positions ).ToList();
			int folded = geometry.FoldStillBones( clips.SelectMany( c => c.Tracks.Keys ).ToHashSet(), CharacterRagdoll.Build( geometry ).Bodies.Select( b => b.Bone ) );
			if ( folded == 0 ) continue;
			changed++;
			float most = 0;
			for ( int m = 0; m < models.Count; m++ )
			{
				var after = CharacterPose.Skin( geometry, models[m] ).Positions;
				for ( int b = 0; b < after.Length; b++ ) for ( int v = 0; v < after[b].Count; v++ ) most = Math.Max( most, Vector3.Distance( after[b][v], before[m][b][v] ) );
			}
			worst = Math.Max( worst, most );
			bool ok = most < 0.01f;
			if ( !ok ) failures++;
			if ( !ok || which != "all" ) Console.WriteLine( $"{game}: pose: fold: {( ok ? "" : "! " )}{recipe.Id}: {folded} bones emptied, skin moved by {most:0.00000} in at most over {models.Count} poses" );
		}
		Console.WriteLine( $"{game}: pose: fold: {seen} characters with switchable parts and clips, {changed} changed, the skin by {worst:0.00000} in at most; {failures} failures" );
		return failures;
	}

	static int BakeSweep( string game, FileIndex index, PackageIndex packages, NameDictionary names, List<CharacterRecipe> recipes, CharacterBuilder builder, string which )
	{
		var picked = which == "all" ? recipes : int.TryParse( which, out int n ) ? recipes.Take( n ).ToList()
			: recipes.Where( r => r.Id.IndexOf( which, StringComparison.OrdinalIgnoreCase ) >= 0 ).ToList();
		bool gz = game == "gz";
		var library = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, FoxContent.FromName( game ).Game );
		int failures = 0, animated = 0, without = 0, clipsTotal = 0;
		long decodeMs = 0, bakeMs = 0, worstMs = 0;
		string worstId = null;
		var perSet = new SortedDictionary<string, int>();
		var watch = new Stopwatch();
		foreach ( var recipe in picked )
		{
			var set = MotionCatalog.SetFor( recipe, FoxContent.FromName( game ).Game );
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

	/// <summary>POSE_STANCE: the idle's standing box against the old draw bounds (see the summary).</summary>
	static int Stance( string game, FileIndex index, PackageIndex packages, List<CharacterRecipe> recipes, CharacterBuilder builder, string which )
	{
		var library = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, FoxContent.FromName( game ).Game );
		var outDir = Env( "POSE_STANCE_OUT" );
		if ( outDir != null ) System.IO.Directory.CreateDirectory( outDir );
		const float Huge = 315f, Margin = 8f, M = FmdlCoordinates.Scale;
		int failures = 0, shown = 0;
		var seenModels = new HashSet<string>();
		foreach ( var recipe in recipes )
		{
			if ( which != "huge" && recipe.Id.IndexOf( which, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
			CharacterGeometry geometry;
			try { geometry = builder.Build( recipe ); } catch ( Exception ) { continue; }
			if ( geometry.IsEmpty ) continue;
			var clips = library.ClipsFor( recipe, geometry, new List<string>() );
			// The old box: AnimationBaker.Bounds (bind box, every bone of every clip at every fourth frame, a margin)
			Vector3 oldMin = geometry.Min, oldMax = geometry.Max;
			foreach ( var clip in clips )
			{
				var pose = new CharacterPose( geometry, clip );
				for ( int f = 0; f < pose.FrameCount; f += 4 )
					foreach ( var bone in pose.Model( f ) )
					{
						oldMin = Vector3.Min( oldMin, bone.Position - new Vector3( Margin ) );
						oldMax = Vector3.Max( oldMax, bone.Position + new Vector3( Margin ) );
					}
			}
			if ( clips.Count > 0 ) oldMin.Z = Math.Max( oldMin.Z, Math.Min( geometry.Min.Z, 0f ) );
			if ( which == "huge" && oldMax.Z - oldMin.Z <= Huge ) continue;
			var idle = clips.FirstOrDefault( c => c.Name == MotionRoles.Idle );
			if ( !CharacterStance.TryBox( geometry, idle, out var min, out var max ) ) { Console.WriteLine( $"{game}: pose: stance: ! {recipe.Id}: no skin to measure" ); failures++; continue; }
			shown++;
			bool finite = float.IsFinite( min.X + min.Y + min.Z + max.X + max.Y + max.Z );
			// A real box (over 10 cm each way) whose centre is inside the draw bounds. Not wholly inside them: those are bones
			// plus a hand's margin, and a hull's plates reach further from its bones (the Shagohod's top)
			var centre = ( min + max ) * 0.5f;
			bool inside = Vector3.Min( max - min, new Vector3( 4f ) ) == new Vector3( 4f )
				&& centre.X >= oldMin.X && centre.Y >= oldMin.Y && centre.Z >= oldMin.Z && centre.X <= oldMax.X && centre.Y <= oldMax.Y && centre.Z <= oldMax.Z;
			string Box( Vector3 a, Vector3 b ) => $"centre ({( a.X + b.X ) * 0.5f / M:0.0}, {( a.Y + b.Y ) * 0.5f / M:0.0}, {( a.Z + b.Z ) * 0.5f / M:0.0}) size {( b.X - a.X ) / M:0.0} x {( b.Y - a.Y ) / M:0.0} x {( b.Z - a.Z ) / M:0.0}";
			Console.WriteLine( $"{game}: pose: stance: {( finite && inside ? "" : "! " )}{recipe.Id} ({MotionCatalog.SetFor( recipe, FoxContent.FromName( game ).Game )?.Name ?? "no set"}, idle {( idle != null ? idle.Source : "none: bind pose" )}): old {Box( oldMin, oldMax )}; stance {Box( min, max )} m" );
			if ( !finite || !inside ) failures++;
			if ( outDir == null || !seenModels.Add( recipe.Id ) ) continue;
			var csv = new System.Text.StringBuilder();
			csv.AppendLine( FormattableString.Invariant( $"box,old,{oldMin.X},{oldMin.Y},{oldMin.Z},{oldMax.X},{oldMax.Y},{oldMax.Z}" ) );
			csv.AppendLine( FormattableString.Invariant( $"box,stance,{min.X},{min.Y},{min.Z},{max.X},{max.Y},{max.Z}" ) );
			var model = idle != null ? new CharacterPose( geometry, idle, CharacterPose.RootMotion.InPlace ).Model( 0 ) : CharacterPose.ToModel( geometry, CharacterPose.BindLocals( geometry ) );
			foreach ( var batch in geometry.Batches )
			{
				if ( !batch.DrawnByDefault ) continue;
				for ( int v = 0; v < batch.Mesh.Positions.Count; v += 16 )
				{
					var p = CharacterStance.Skinned( geometry, batch, model, batch.Mesh.Positions[v], v );
					csv.AppendLine( FormattableString.Invariant( $"p,{( batch.Mesh.Surface?.Solid == true ? 1 : 0 )},{p.X:0.#},{p.Y:0.#},{p.Z:0.#}" ) );
				}
			}
			System.IO.File.WriteAllText( System.IO.Path.Combine( outDir, recipe.Id.Substring( recipe.Id.LastIndexOf( '/' ) + 1 ) + ".csv" ), csv.ToString() );
		}
		Console.WriteLine( $"{game}: pose: stance: {shown} characters measured, {failures} failures" );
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

	/// <summary>
	/// POSE_LEGS=all|text: characters on the human rig, their bind hip height (thigh joint above the floor) and leg length,
	/// and in their idle (POSE_LEGS_CLIP=role, default idle; frames 0 and middle) the posed hip height and knee bend (degrees
	/// from straight, the larger leg). Lists those whose bind hip height is more than POSE_LEGS_TOL (default 0.05) off the
	/// median, or every one with POSE_LEGS_TOL=0.
	/// </summary>
	static void Legs( string game, FileIndex index, PackageIndex packages, List<CharacterRecipe> recipes, CharacterBuilder builder, string which )
	{
		var library = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, FoxContent.FromName( game ).Game );
		float tolerance = float.TryParse( Env( "POSE_LEGS_TOL" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var t ) ? t : 0.05f;
		string role = Env( "POSE_LEGS_CLIP" ) ?? "idle";
		const float M = FmdlCoordinates.Scale;
		var rows = new List<(string Id, string Set, float Hip, float Leg, string Posed)>();
		var seen = new HashSet<string>();
		foreach ( var recipe in recipes )
		{
			if ( which != "all" && recipe.Id.IndexOf( which, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
			var set = MotionCatalog.SetFor( recipe, FoxContent.FromName( game ).Game );
			var rig = set?.Rig ?? MotionCatalog.Find( set?.Base ?? "" )?.Rig;
			if ( rig == null || !rig.EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase ) ) continue;
			CharacterGeometry geometry;
			try { geometry = builder.Build( recipe ); } catch ( Exception ) { continue; }
			if ( geometry.IsEmpty ) continue;
			int[] l = { geometry.FindBone( "SKL_030_LTHIGH" ), geometry.FindBone( "SKL_031_LLEG" ), geometry.FindBone( "SKL_032_LFOOT" ) };
			int[] r = { geometry.FindBone( "SKL_040_RTHIGH" ), geometry.FindBone( "SKL_041_RLEG" ), geometry.FindBone( "SKL_042_RFOOT" ) };
			if ( l.Any( b => b < 0 ) || r.Any( b => b < 0 ) ) continue;
			var bones = geometry.Bones;
			float hip = bones[l[0]].Position.Z / M;
			float leg = ( Vector3.Distance( bones[l[0]].Position, bones[l[1]].Position ) + Vector3.Distance( bones[l[1]].Position, bones[l[2]].Position ) ) / M;
			string key = $"{set.Name}|{hip:0.000}|{leg:0.000}";
			if ( !seen.Add( key ) && Env( "POSE_LEGS_ALL" ) != "1" ) continue;
			string posed = "-";
			var clip = library.ClipsFor( recipe, geometry, new List<string>() ).FirstOrDefault( c => c.Name == role );
			if ( clip != null )
			{
				var pose = new CharacterPose( geometry, clip );
				var parts = new List<string>();
				foreach ( int f in new[] { 0, pose.FrameCount / 2 } )
				{
					var model = pose.Model( f );
					float Bend( int[] chain )
					{
						var a = model[chain[1]].Position - model[chain[0]].Position;
						var b = model[chain[2]].Position - model[chain[1]].Position;
						return MathF.Acos( Math.Clamp( Vector3.Dot( Vector3.Normalize( a ), Vector3.Normalize( b ) ), -1, 1 ) ) * 180 / MathF.PI;
					}
					float posedHip = ( model[l[0]].Position.Z + model[r[0]].Position.Z ) / 2 / M;
					parts.Add( string.Format( CultureInfo.InvariantCulture, "f{0} hip {1:0.00} m knee {2:0} deg", f, posedHip, Math.Max( Bend( l ), Bend( r ) ) ) );
				}
				posed = string.Join( ", ", parts );
			}
			if ( Env( "POSE_LEGS_REACH" ) == "1" )
			{
				// The farthest each clip's feet get from the hips: about the leg length of whoever it was made for
				var parts = new List<string>();
				foreach ( var c in library.ClipsFor( recipe, geometry, new List<string>() ) )
				{
					var pose = new CharacterPose( geometry, c );
					float reach = 0;
					for ( int f = 0; f < pose.FrameCount; f++ )
					{
						var model = pose.Model( f );
						reach = Math.Max( reach, Math.Max( Vector3.Distance( model[l[0]].Position, model[l[2]].Position ), Vector3.Distance( model[r[0]].Position, model[r[2]].Position ) ) );
					}
					parts.Add( string.Format( CultureInfo.InvariantCulture, "{0} {1:0.000}", c.Name, reach / M ) );
				}
				posed += "; reach " + string.Join( ", ", parts );
			}
			rows.Add( (recipe.Id, set.Name, hip, leg, posed) );
		}
		if ( rows.Count == 0 ) { Console.WriteLine( $"{game}: pose: legs: no human-rig characters match" ); return; }
		var sorted = rows.Select( x => x.Hip ).OrderBy( x => x ).ToList();
		float median = sorted[sorted.Count / 2];
		Console.WriteLine( string.Format( CultureInfo.InvariantCulture, "{0}: pose: legs: {1} distinct human-rig builds, median bind hip height {2:0.000} m; listed: off by more than {3:P0}", game, rows.Count, median, tolerance ) );
		foreach ( var row in rows.OrderBy( x => x.Hip ) )
		{
			float off = row.Hip / median - 1;
			if ( Math.Abs( off ) <= tolerance && tolerance > 0 ) continue;
			Console.WriteLine( string.Format( CultureInfo.InvariantCulture, "{0}: pose: legs: {1} ({2}): bind hip {3:0.00} m ({4:+0%;-0%}), leg {5:0.000} m; {6} {7}", game, row.Id, row.Set, row.Hip, off, row.Leg, role, row.Posed ) );
		}
	}

	/// <summary>A bone the character lacks: NaN fails every comparison.</summary>
	static readonly Vector3 Missing = new Vector3( float.NaN );

	static string F( Vector3 v ) => string.Format( CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", v.X, v.Y, v.Z );
}
