using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using FoxEngine.Formats;

/// <summary>
/// Builds characters from recipes the way the mount's character loader does: package index → CharacterBuilder (pieces,
/// merged skeleton, variations, skinned LOD0 batches in s&amp;box space) → CharacterRagdoll (bodies, masses, joints).
/// Enabled with CHARACTERS=1 (TPP only unless CHARACTER_RECIPE says otherwise; the test recipes are TPP's).
///   CHARACTERS=1          build the built-in test recipes (Snake, a Soviet soldier with a head, a Mother Base staff
///                         member with a head, the bear) and report, per recipe: pieces and how each joined (bones matched
///                         and added, offset from the body), variations applied, meshes drawn and hidden, bone counts
///                         before and after merging, ragdoll bodies with masses and capsule sizes, problems. Checks: every
///                         vertex finite, weights summing to 1, bone indices in range, every bone's parent before it, at
///                         least one mesh, at most 256 bones; any failure counts
///   CHARACTER_RECIPE=...  build this recipe instead: "fmdl1;fmdl2|fv2a;fv2b" (game paths; the first model is the body;
///                         the part after "|" is optional). Several recipes separated by "+"
///   CHARACTER_ONLY=text   only the built-in recipes whose id contains text
///   CHARACTER_DICT=path   bone name dictionary for the report (e.g. mgsv-lookup-strings FmdlTool/fmdl_dictionary.txt)
///   CHARACTER_BONES=1     also list the merged skeleton (index, name, parent, position)
///   CHARACTER_GROUPS=1    also list each piece's mesh groups with their visibility as stored and as built
///   CHARACTER_RENDER=1    write each recipe as OBJ + MTL + PNG (bind pose, s&amp;box space) into CHARACTER_OUT, in the
///   CHARACTER_OUT=dir     layout PropProbe's PROPS_RENDER writes (render.py reads it), plus "&lt;id&gt;_ragdoll.obj" with
///                         the ragdoll capsules as boxes. Never into the project: game data stays private
///   CHARACTER_FIND=text   list every package file whose path contains text (with its package), then stop
///   CHARACTER_ALL=text    build every .fmdl whose path contains text ("/chara/" for every person and animal) as a
///                         one-model recipe with its default variation, plus its ragdoll: counts, bone and body
///                         histograms, exceptions and models that draw nothing; exceptions and over-256-bone skeletons fail
/// Returns the number of failures.
/// </summary>
public static class CharacterProbe
{
	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "CHARACTERS" ) != "1" ) return 0;
		var custom = Env( "CHARACTER_RECIPE" );
		if ( custom == null && game != "tpp" ) return 0;

		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _ );
		Console.WriteLine( $"{game}: characters: package index {watch.ElapsedMilliseconds} ms" );

		if ( Env( "CHARACTER_FIND" ) is { } find )
		{
			foreach ( var file in packages.Files.Where( f => f.Path != null && f.Path.IndexOf( find, StringComparison.OrdinalIgnoreCase ) >= 0 ).OrderBy( f => f.Path ).Take( 400 ) )
				Console.WriteLine( $"{game}: characters: {file.Path}  [{file.Package.Label}, {packages.GetCopies( file.Path ).Count} copies]" );
			return 0;
		}

		var fmdlNames = FmdlNames.CreateDefault();
		var reportNames = FmdlNames.CreateDefault();
		if ( Env( "CHARACTER_DICT" ) is { } dict )
			using ( var reader = File.OpenText( dict ) ) reportNames.Load( reader );

		watch.Restart();
		var variations = game != "gz" ? new FormVariationLibrary( index, packages ) : null;
		variations?.EnsureLoaded();
		var builder = new CharacterBuilder( packages, variations, fmdlNames );
		Console.WriteLine( $"{game}: characters: variations loaded in {watch.ElapsedMilliseconds} ms" );

		if ( Env( "CHARACTER_ALL" ) is { } all ) return Sweep( game, packages, builder, all );

		var recipes = custom != null ? Parse( custom ) : TestRecipes();
		var only = Env( "CHARACTER_ONLY" );
		int failures = 0;
		foreach ( var recipe in recipes )
		{
			if ( only != null && recipe.Id.IndexOf( only, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
			watch.Restart();
			CharacterGeometry geometry;
			CharacterRagdoll ragdoll;
			try
			{
				geometry = builder.Build( recipe );
				ragdoll = CharacterRagdoll.Build( geometry );
			}
			catch ( Exception e )
			{
				Console.WriteLine( $"{game}: characters: {recipe.Id}: FAILED {e.GetType().Name}: {e.Message}\n{e.StackTrace}" );
				failures++;
				continue;
			}
			long ms = watch.ElapsedMilliseconds;
			failures += Report( game, recipe, geometry, ragdoll, reportNames, ms );
			if ( Env( "CHARACTER_RENDER" ) == "1" && Env( "CHARACTER_OUT" ) is { } outDir )
				Export( recipe, geometry, ragdoll, new TextureLibrary( index, packages ), outDir );
		}
		Console.WriteLine( $"{game}: characters: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	/// <summary>Every matching model as a one-model recipe: does the builder hold up across the game?</summary>
	static int Sweep( string game, PackageIndex packages, CharacterBuilder builder, string filter )
	{
		var watch = Stopwatch.StartNew();
		var models = packages.WithExtension( "fmdl" ).Where( f => f.Named && f.Path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0 ).ToList();
		int failures = 0, empty = 0, named = 0, shaped = 0, noRagdoll = 0, maxBones = 0, pruned = 0;
		string biggest = null;
		var bodies = new SortedDictionary<int, int>();
		var problems = new Dictionary<string, int>();
		var examples = new List<string>();
		foreach ( var file in models )
		{
			var recipe = new CharacterRecipe { Id = file.Path, Source = "sweep" };
			recipe.Models.Add( file.Path );
			try
			{
				var geometry = builder.Build( recipe );
				foreach ( var problem in geometry.Problems )
				{
					string key = problem.Contains( " not found" ) ? "texture or model not found" : problem.Contains( "no skeleton" ) ? "no skeleton" : problem.Length > 60 ? problem.Substring( 0, 60 ) : problem;
					problems[key] = problems.TryGetValue( key, out int n ) ? n + 1 : 1;
				}
				if ( geometry.IsEmpty ) { empty++; continue; }
				if ( geometry.Bones.Count > maxBones ) { maxBones = geometry.Bones.Count; biggest = file.Path; }
				if ( geometry.PrunedBones > 0 ) pruned++;
				if ( geometry.FoldedBones > 0 ) examples.Add( $"(note) {file.Path}: {geometry.FoldedBones} leaf bones folded into their parents" );
				if ( geometry.Bones.Count > CharacterBuilder.MaxBones ) { failures++; examples.Add( $"{file.Path}: {geometry.Bones.Count} bones" ); }
				var ragdoll = CharacterRagdoll.Build( geometry );
				if ( ragdoll.Named ) named++; else shaped++;
				if ( ragdoll.Bodies.Count < 2 ) noRagdoll++;
				bodies[ragdoll.Bodies.Count] = bodies.TryGetValue( ragdoll.Bodies.Count, out int c ) ? c + 1 : 1;
				foreach ( var body in ragdoll.Bodies )
					if ( !float.IsFinite( body.Mass ) || !float.IsFinite( body.Radius ) || !float.IsFinite( body.A.X ) || !float.IsFinite( body.B.Z ) )
					{ failures++; examples.Add( $"{file.Path}: body {body.Role} has bad numbers" ); break; }
			}
			catch ( Exception e )
			{
				failures++;
				examples.Add( $"{file.Path}: {e.GetType().Name}: {e.Message}" );
			}
		}
		Console.WriteLine( $"{game}: characters: sweep '{filter}': {models.Count} models in {watch.ElapsedMilliseconds} ms; {empty} draw nothing; ragdolls {named} by name, {shaped} by shape, {noRagdoll} with under 2 bodies; most bones {maxBones} ({biggest}); {pruned} skeletons had unused bones dropped to fit 256" );
		Console.WriteLine( $"{game}: characters: sweep: bodies per ragdoll: {string.Join( ", ", bodies.Select( kv => $"{kv.Key}: {kv.Value}" ) )}" );
		foreach ( var kv in problems.OrderByDescending( x => x.Value ).Take( 15 ) ) Console.WriteLine( $"{game}: characters: sweep: problem x{kv.Value}: {kv.Key}" );
		foreach ( var example in examples.Take( 30 ) ) Console.WriteLine( $"{game}: characters: sweep: ! {example}" );
		Console.WriteLine( $"{game}: characters: sweep: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	/// <summary>"fmdl1;fmdl2|fv2a;fv2b+fmdl3|..." as recipes.</summary>
	static List<CharacterRecipe> Parse( string text )
	{
		var list = new List<CharacterRecipe>();
		foreach ( var part in text.Split( '+' ) )
		{
			var halves = part.Split( '|' );
			var recipe = new CharacterRecipe { Source = "CHARACTER_RECIPE", Title = part };
			recipe.Models.AddRange( halves[0].Split( ';' ).Select( s => s.Trim() ).Where( s => s.Length > 0 ) );
			if ( halves.Length > 1 ) recipe.Variations.AddRange( halves[1].Split( ';' ).Select( s => s.Trim() ).Where( s => s.Length > 0 ) );
			recipe.Id = "custom_" + ( recipe.Models.Count > 0 ? Path.GetFileNameWithoutExtension( recipe.Models[0] ) : "empty" ) + "_" + list.Count;
			list.Add( recipe );
		}
		return list;
	}

	/// <summary>Hand-written test recipes (see the report in the stage 2 notes for how each was found).</summary>
	static List<CharacterRecipe> TestRecipes()
	{
		CharacterRecipe Make( string id, string title, string group, string[] models, params string[] variations )
		{
			var recipe = new CharacterRecipe { Id = id, Title = title, Group = group, Source = "CharacterProbe test recipe" };
			recipe.Models.AddRange( models );
			recipe.Variations.AddRange( variations );
			return recipe;
		}

		return new List<CharacterRecipe>
		{
			Make( "test/snake", "Snake (Phantom Pain)", "Main characters",
				new[] { "/Assets/tpp/chara/sna/Scenes/sna0_main0_def.fmdl", "/Assets/tpp/chara/sna/Scenes/sna0_face0_cov.fmdl", "/Assets/tpp/chara/sna/Scenes/sna0_arm0_cov.fmdl" } ),
			Make( "test/svs0_face", "Soviet soldier with a head", "Soldiers",
				new[] { "/Assets/tpp/chara/svs/Scenes/svs0_main0_def.fmdl" },
				"/Assets/tpp/fova/chara/svs/svs0_rfl_v00_a.fv2",
				"/Assets/tpp/fova/common_source/chara/cm_head/face/cm_m0_h0_v000_eye0.fv2" ),
			Make( "test/dds_face", "Mother Base staff with a head", "Mother Base staff",
				new[] { "/Assets/tpp/chara/dds/Scenes/dds5_main0_def.fmdl" },
				"/Assets/tpp/fova/common_source/chara/cm_head/face/cm_m0_h0_v001_eye0.fv2" ),
			Make( "test/bear", "Bear", "Animals",
				new[] { "/Assets/tpp/chara/ber/Scenes/ber0_main0_def.fmdl" } ),
		};
	}

	static int Report( string game, CharacterRecipe recipe, CharacterGeometry geometry, CharacterRagdoll ragdoll, FmdlNames names, long ms )
	{
		string p = $"{game}: characters: {recipe.Id}:";
		Console.WriteLine( $"{p} {recipe.Title} ({ms} ms)" );
		int failures = 0;
		void Fail( string message ) { Console.WriteLine( $"{p} FAIL {message}" ); failures++; }

		foreach ( var problem in geometry.Problems ) Console.WriteLine( $"{p}   problem: {problem}" );
		if ( geometry.IsEmpty ) { Fail( "nothing drawn" ); return failures; }

		string NameOf( CharacterBone bone ) => names.TryGet( bone.NameHash, out var n ) ? n : bone.Name;
		for ( int i = 0; i < geometry.Pieces.Count; i++ )
		{
			var piece = geometry.Pieces[i];
			Console.WriteLine( $"{p}   piece {i} {piece.Path} ({piece.AddedBy}): {piece.Model.Bones.Count} bones, {piece.MatchedBones} matched, {piece.AddedBones} added; "
				+ $"offset from body {F( piece.Offset )} m (spread {piece.OffsetSpread * 100:0.##} cm); meshes {piece.DrawnMeshes} drawn, {piece.HiddenMeshes} hidden; {piece.TextureSwaps} texture swaps" );
			foreach ( var v in piece.Variations ) Console.WriteLine( $"{p}     variation: {v}" );
			// Matched bones whose offset differs from the piece's average by over a centimetre: where the piece doesn't fit the body
			var misfits = new List<string>();
			for ( int b = 0; b < piece.Model.Bones.Count; b++ )
			{
				var bone = piece.Model.Bones[b];
				int merged = piece.BoneMap[b];
				if ( merged < 0 || geometry.Bones[merged].Piece != 0 && i > 0 && piece.Added.Contains( geometry.Bones[merged].Name ) ) continue;
				var offset = geometry.Bones[merged].FoxPosition - new Vector3( bone.WorldPosition.X, bone.WorldPosition.Y, bone.WorldPosition.Z );
				float off = Vector3.Distance( offset, piece.Offset );
				int users = 0; float most = 0;
				foreach ( var mesh in piece.Model.Meshes )
					for ( int k = 0; mesh.BoneIndices != null && k < mesh.BoneIndices.Length; k++ )
						if ( mesh.BoneIndices[k] == b && mesh.BoneWeights[k] > 0 ) { users++; most = MathF.Max( most, mesh.BoneWeights[k] ); }
				if ( off > 0.01f ) misfits.Add( $"{NameOf( geometry.Bones[merged] )} {off * 100:0.#} cm, {users} weights up to {most:0.##} (piece {F( new Vector3( bone.WorldPosition.X, bone.WorldPosition.Y, bone.WorldPosition.Z ) )}, body {F( geometry.Bones[merged].FoxPosition )})" );
			}
			if ( misfits.Count > 0 ) Console.WriteLine( $"{p}     {misfits.Count} matched bones off the piece's offset by over 1 cm: {string.Join( "; ", misfits.Take( 12 ) )}" );
			if ( piece.Added.Count > 0 )
				Console.WriteLine( $"{p}     added bones: {string.Join( ", ", piece.Added.Take( 40 ).Select( a => names.TryGet( FmdlNames.Hash( a ), out var n ) ? n : a ) )}" );
			if ( Env( "CHARACTER_GROUPS" ) == "1" )
				for ( int g = 0; g < piece.Model.MeshGroups.Count; g++ )
				{
					var group = piece.Model.MeshGroups[g];
					string name = group.Name ?? ( names.TryGet( group.NameHash, out var n ) ? n : group.NameHash.ToString( "x12" ) );
					Console.WriteLine( $"{p}     group {g} {name} ({(uint)group.NameHash:x8}) parent {group.Parent}: stored {( group.Invisible ? "hidden" : "shown" )}, built {( piece.GroupVisible[g] ? "SHOWN" : "hidden" )}, meshes {group.Meshes.Count}" );
				}
		}

		var size = geometry.Max - geometry.Min;
		Console.WriteLine( $"{p}   skeleton {geometry.BaseBones} bones in the body, {geometry.Bones.Count} merged{( geometry.PrunedBones > 0 ? $" ({geometry.PrunedBones} unused bones dropped to fit 256)" : "" )}{( geometry.FoldedBones > 0 ? $" ({geometry.FoldedBones} leaf bones folded into their parents to fit 256)" : "" )}; {geometry.Batches.Count} batches, "
			+ $"{geometry.VertexCount} vertices, {geometry.TriangleCount} triangles; size {size.X:0.#} x {size.Y:0.#} x {size.Z:0.#} in "
			+ $"({size.Z / FmdlCoordinates.Scale:0.00} m tall), z from {geometry.Min.Z:0.#} to {geometry.Max.Z:0.#}" );
		if ( Env( "CHARACTER_BONES" ) == "1" )
			for ( int b = 0; b < geometry.Bones.Count; b++ )
			{
				var bone = geometry.Bones[b];
				Console.WriteLine( $"{p}     bone {b} {NameOf( bone )} parent {bone.Parent} at {F( bone.Position )} in (piece {bone.Piece})" );
			}

		// Checks
		if ( geometry.Bones.Count > CharacterBuilder.MaxBones ) Fail( $"{geometry.Bones.Count} bones" );
		for ( int b = 0; b < geometry.Bones.Count; b++ )
			if ( geometry.Bones[b].Parent >= b || ( b > 0 && geometry.Bones[b].Parent < 0 ) ) Fail( $"bone {b} {geometry.Bones[b].Name} has parent {geometry.Bones[b].Parent}" );
		var names2 = new HashSet<string>();
		foreach ( var bone in geometry.Bones ) if ( !names2.Add( bone.Name ) ) Fail( $"duplicate bone name {bone.Name}" );
		int badWeights = 0, badIndices = 0, badNumbers = 0;
		var usedBones = new HashSet<int>();
		foreach ( var batch in geometry.Batches )
		{
			int n = batch.Mesh.Positions.Count;
			if ( batch.Bones.Count != n * 4 || batch.Weights.Count != n * 4 || batch.Mesh.Tangents.Count != n || batch.Mesh.Normals.Count != n ) Fail( "batch list sizes differ" );
			for ( int v = 0; v < n; v++ )
			{
				float sum = 0;
				for ( int k = 0; k < 4; k++ )
				{
					int bone = batch.Bones[v * 4 + k];
					float w = batch.Weights[v * 4 + k];
					if ( bone < 0 || bone >= geometry.Bones.Count ) badIndices++;
					if ( w > 0 ) usedBones.Add( bone );
					sum += w;
				}
				if ( MathF.Abs( sum - 1 ) > 1e-3f ) badWeights++;
				var pos = batch.Mesh.Positions[v];
				if ( !float.IsFinite( pos.X ) || !float.IsFinite( pos.Y ) || !float.IsFinite( pos.Z ) ) badNumbers++;
			}
			foreach ( int index in batch.Mesh.Indices ) if ( index < 0 || index >= n ) badIndices++;
		}
		if ( badWeights > 0 ) Fail( $"{badWeights} vertices whose weights don't sum to 1" );
		if ( badIndices > 0 ) Fail( $"{badIndices} bad bone or vertex indices" );
		if ( badNumbers > 0 ) Fail( $"{badNumbers} non-finite positions" );
		Console.WriteLine( $"{p}   {usedBones.Count} bones carry vertices" );

		Console.WriteLine( $"{p}   ragdoll: {ragdoll.Bodies.Count} bodies ({( ragdoll.Named ? "by bone name" : "by shape" )}), {ragdoll.TotalMass:0.#} kg{( ragdoll.SkinVolume > 0 ? $" (skin encloses {ragdoll.SkinVolume:0.###} m3)" : "" )}" );
		foreach ( var body in ragdoll.Bodies )
		{
			string parent = body.Parent >= 0 ? ragdoll.Bodies[body.Parent].Role + "/" + NameOf( geometry.Bones[ragdoll.Bodies[body.Parent].Bone] ) : "-";
			Console.WriteLine( $"{p}     {body.Role,-11} {NameOf( geometry.Bones[body.Bone] ),-16} {body.Mass,6:0.0} kg  r {body.Radius,4:0.0} in  length {Vector3.Distance( body.A, body.B ),5:0.0} in  "
				+ $"{body.Points,5} pts  joint to {parent}  swing {body.Swing:0} twist {body.TwistMin:0}..{body.TwistMax:0} axis {F( body.JointAxis )}" );
			if ( !float.IsFinite( body.Mass ) || !float.IsFinite( body.Radius ) || body.Radius <= 0 ) Fail( $"body {body.Role} has bad numbers" );
		}
		if ( ragdoll.Bodies.Count < 2 ) Fail( "ragdoll has fewer than two bodies" );
		return failures;
	}

	static string F( Vector3 v ) => string.Format( CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", v.X, v.Y, v.Z );

	/// <summary>Writes the character as OBJ (s&amp;box space) with a .mtl and PNG colours, as PropProbe's renders, plus the ragdoll as boxes.</summary>
	/// <param name="indices">Per batch, the triangles to draw instead of its own (null: its own), as "headless.vmdl" is drawn.</param>
	internal static void Export( CharacterRecipe recipe, CharacterGeometry geometry, CharacterRagdoll ragdoll, TextureLibrary library, string outDir, List<int>[] indices = null, string suffix = "" )
	{
		Directory.CreateDirectory( outDir );
		string stem = recipe.Id.Replace( '/', '_' ) + suffix;
		var obj = new StringBuilder();
		var mtl = new StringBuilder();
		var inv = CultureInfo.InvariantCulture;
		obj.AppendLine( $"# {recipe}" );
		obj.AppendLine( $"mtllib {stem}.mtl" );
		int baseIndex = 1;
		// The outfit to draw: choice 0 of every body group unless RENDER_CHOICES names others ("headgear=2;gas mask=1"),
		// and the textures as built unless RENDER_MATERIAL names a material group ("skin 4", "coat ber0_c01")
		var picked = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		foreach ( var pair in ( Environment.GetEnvironmentVariable( "RENDER_CHOICES" ) ?? "" ).Split( ';', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var parts = pair.Split( '=' );
			if ( parts.Length == 2 && int.TryParse( parts[1], out int choice ) ) picked[parts[0].Trim()] = choice;
		}
		var materialGroup = geometry.MaterialGroups.Find( g => string.Equals( g.Name, Environment.GetEnvironmentVariable( "RENDER_MATERIAL" ), StringComparison.OrdinalIgnoreCase ) );
		obj.AppendLine( $"# body groups: {string.Join( "; ", geometry.BodyGroups )}; material group {materialGroup?.Name ?? "default"}" );
		// RENDER_HELMET=1: the helmet alone, as "helmet.vmdl" below a soldier is made (SoldierGear.HelmetBatches)
		var helmetOnly = Environment.GetEnvironmentVariable( "RENDER_HELMET" ) == "1" ? SoldierGear.HelmetBatches( geometry ) : null;
		if ( helmetOnly != null ) Console.WriteLine( $"characters: {recipe.Id}: helmet batches [{string.Join( ", ", helmetOnly )}]" );
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var built = geometry.Batches[b];
			if ( helmetOnly != null && !helmetOnly.Contains( b ) ) continue;
			if ( built.BodyGroup >= 0 && helmetOnly == null )
			{
				var group = geometry.BodyGroups[built.BodyGroup];
				if ( !built.Choices.Contains( picked.TryGetValue( group.Name, out int want ) ? want : 0 ) ) continue;
			}
			var batch = built.Mesh;
			var drawn = indices?[b] ?? batch.Indices;
			if ( drawn.Count == 0 ) continue;
			var package = built.Package;
			var surface = batch.Surface;
			if ( materialGroup != null && materialGroup.Swaps.Exists( w => w.Batch == b ) )
			{
				surface = surface.Copy();
				surface.Overrides = surface.Overrides == null ? new Dictionary<string, FtexSource>() : new Dictionary<string, FtexSource>( surface.Overrides );
				foreach ( var swap in materialGroup.Swaps ) if ( swap.Batch == b ) surface.Overrides[swap.Role] = swap.Source;
			}
			string material = $"m{b}";
			mtl.AppendLine( $"newmtl {material}" );
			mtl.AppendLine( $"# blend {surface.Blend} twosided {surface.TwoSided} shader {surface.Shader} piece {geometry.Batches[b].Piece}" );
			var color = Decode( "base", surface.Color, surface.Override( "Base_Tex_SRGB" ) );
			bool layered = surface.LayerMode != PropLayerMode.None && surface.Layer != null && !surface.LayerNeedsSecondUv;
			var layer = layered ? Decode( "layer", surface.Layer, surface.Override( "Layer_Tex_SRGB" ) ) : null;
			var mask = layered && surface.LayerMask != null ? Decode( "mask", surface.LayerMask, surface.Override( "LayerMask_Tex_LIN" ) ) : Rgba.Solid( 255, 255, 255, 255 );
			if ( mask == null ) layer = null;
			if ( color != null || layer != null )
			{
				var image = layer == null ? color : LayerComposite.Combine( color, layer, mask, surface.LayerMode, surface.LayerUv, 1024 );
				string texName = $"{stem}_{b}.png";
				image.WritePng( Path.Combine( outDir, texName ) );
				mtl.AppendLine( $"map_Kd {texName}" );
			}

			Rgba Decode( string role, FmdlTexture texture, FtexSource swapped )
			{
				var source = swapped ?? library.Find( texture, package );
				if ( source == null ) { if ( texture != null ) mtl.AppendLine( $"# {role} texture not found" ); return null; }
				mtl.AppendLine( $"# {role} {source} ({source.Origin}){( swapped != null ? " swapped in" : "" )}" );
				try
				{
					var dds = library.ToDds( source, 1024, out _ );
					return dds == null ? null : Rgba.FromDds( dds );
				}
				catch ( Exception e )
				{
					mtl.AppendLine( $"# {role} texture failed: {e.Message}" );
					return null;
				}
			}

			obj.AppendLine( $"o batch{b}_{surface.Blend}" );
			obj.AppendLine( $"usemtl {material}" );
			foreach ( var v in batch.Positions ) obj.AppendLine( string.Format( inv, "v {0:0.####} {1:0.####} {2:0.####}", v.X, v.Y, v.Z ) );
			foreach ( var t in batch.Uvs ) obj.AppendLine( string.Format( inv, "vt {0:0.#####} {1:0.#####}", t.X, t.Y ) );
			foreach ( var n in batch.Normals ) obj.AppendLine( string.Format( inv, "vn {0:0.####} {1:0.####} {2:0.####}", n.X, n.Y, n.Z ) );
			for ( int i = 0; i + 2 < drawn.Count; i += 3 )
			{
				int a = drawn[i] + baseIndex, c1 = drawn[i + 1] + baseIndex, c2 = drawn[i + 2] + baseIndex;
				obj.AppendLine( $"f {a}/{a}/{a} {c1}/{c1}/{c1} {c2}/{c2}/{c2}" );
			}
			baseIndex += batch.Positions.Count;
		}
		File.WriteAllText( Path.Combine( outDir, stem + ".obj" ), obj.ToString() );
		File.WriteAllText( Path.Combine( outDir, stem + ".mtl" ), mtl.ToString() );

		// The ragdoll: each capsule as an 8-corner box around its segment, in model space
		var robj = new StringBuilder();
		var rmtl = new StringBuilder();
		robj.AppendLine( $"mtllib {stem}_ragdoll.mtl" );
		rmtl.AppendLine( "newmtl r" );
		int vbase = 1;
		robj.AppendLine( "usemtl r" );
		foreach ( var body in ragdoll.Bodies )
		{
			var origin = geometry.Bones[body.Bone].Position;
			var a = origin + body.A;
			var c = origin + body.B;
			var axis = c - a;
			var dir = axis.LengthSquared() > 1e-6f ? Vector3.Normalize( axis ) : Vector3.UnitZ;
			var side = Vector3.Normalize( Vector3.Cross( dir, MathF.Abs( dir.Z ) < 0.9f ? Vector3.UnitZ : Vector3.UnitX ) );
			var up = Vector3.Cross( side, dir );
			float r = body.Radius;
			var corners = new List<Vector3>();
			foreach ( var end in new[] { a - dir * r, c + dir * r } )
				foreach ( var (s, u) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) } )
					corners.Add( end + side * ( s * r ) + up * ( u * r ) );
			foreach ( var v in corners ) robj.AppendLine( string.Format( inv, "v {0:0.###} {1:0.###} {2:0.###}", v.X, v.Y, v.Z ) );
			// One uv and normal per corner: render.py indexes them by vertex
			for ( int k = 0; k < 8; k++ ) robj.AppendLine( "vt 0 0" );
			for ( int k = 0; k < 8; k++ ) robj.AppendLine( "vn 0 0 1" );
			int[][] faces = { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 } };
			foreach ( var f in faces )
			{
				robj.AppendLine( $"f {vbase + f[0]} {vbase + f[1]} {vbase + f[2]}" );
				robj.AppendLine( $"f {vbase + f[0]} {vbase + f[2]} {vbase + f[3]}" );
			}
			vbase += 8;
		}
		File.WriteAllText( Path.Combine( outDir, stem + "_ragdoll.obj" ), robj.ToString() );
		File.WriteAllText( Path.Combine( outDir, stem + "_ragdoll.mtl" ), rmtl.ToString() );
		Console.WriteLine( $"characters: wrote {stem}.obj ({geometry.Batches.Count} batches) and {stem}_ragdoll.obj ({ragdoll.Bodies.Count} bodies) to {outDir}" );
	}

	/// <summary>
	/// The paint layer on the CPU, as fox.shader draws it, in the base texture's space (exact because the mount only draws
	/// layers whose maps all read the first UV set). Colours combine in linear light; the mask is its red channel.
	/// </summary>
	static class LayerComposite
	{
		public static Rgba Combine( Rgba color, Rgba layer, Rgba mask, PropLayerMode mode, Vector4 layerUv, int maxSize )
		{
			color ??= Rgba.Solid( 255, 255, 255, 255 );
			mask ??= Rgba.Solid( 255, 255, 255, 255 );
			int width = Math.Min( maxSize, Math.Max( Math.Max( color.Width, mask.Width ), (int)Math.Ceiling( layer.Width * Math.Abs( layerUv.X ) ) ) );
			int height = Math.Min( maxSize, Math.Max( Math.Max( color.Height, mask.Height ), (int)Math.Ceiling( layer.Height * Math.Abs( layerUv.Y ) ) ) );
			var result = new Rgba( Math.Max( 1, width ), Math.Max( 1, height ) );
			for ( int y = 0; y < result.Height; y++ )
			{
				float v = ( y + 0.5f ) / result.Height;
				for ( int x = 0; x < result.Width; x++ )
				{
					float u = ( x + 0.5f ) / result.Width;
					var b = color.Sample( u, v );
					var l = layer.Sample( u * layerUv.X + layerUv.Z, v * layerUv.Y + layerUv.W );
					float m = mask.Sample( u, v ).X;
					int at = ( y * result.Width + x ) * 4;
					for ( int c = 0; c < 3; c++ )
					{
						float baseLinear = ToLinear( b[c] ), layerLinear = ToLinear( l[c] );
						float mixed = mode == PropLayerMode.Blend ? layerLinear : baseLinear * layerLinear;
						result.Pixels[at + c] = ToByte( ToSrgb( baseLinear + ( mixed - baseLinear ) * m ) );
					}
					result.Pixels[at + 3] = ToByte( b.W );
				}
			}
			return result;
		}

		static float ToLinear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( ( c + 0.055f ) / 1.055f, 2.4f );
		static float ToSrgb( float c ) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow( c, 1 / 2.4f ) - 0.055f;
		static byte ToByte( float c ) => (byte)Math.Clamp( (int)MathF.Round( c * 255 ), 0, 255 );
	}

	/// <summary>An 8-bit RGBA image: the top level of a DDS the ftex converter writes, decoded; written out as PNG.</summary>
	sealed class Rgba
	{
		public readonly int Width, Height;
		public readonly byte[] Pixels;

		public Rgba( int width, int height )
		{
			Width = width;
			Height = height;
			Pixels = new byte[width * height * 4];
		}

		public static Rgba Solid( byte r, byte g, byte b, byte a )
		{
			var image = new Rgba( 1, 1 );
			image.Pixels[0] = r; image.Pixels[1] = g; image.Pixels[2] = b; image.Pixels[3] = a;
			return image;
		}

		/// <summary>Nearest texel at uv, wrapping (0..1 across the image, v = 0 at the top), channels 0..1.</summary>
		public Vector4 Sample( float u, float v )
		{
			int x = (int)MathF.Floor( ( u - MathF.Floor( u ) ) * Width ), y = (int)MathF.Floor( ( v - MathF.Floor( v ) ) * Height );
			x = Math.Clamp( x, 0, Width - 1 );
			y = Math.Clamp( y, 0, Height - 1 );
			int at = ( y * Width + x ) * 4;
			return new Vector4( Pixels[at], Pixels[at + 1], Pixels[at + 2], Pixels[at + 3] ) / 255f;
		}

		/// <summary>Reads the top level of a DDS: BGRA8, A8 (alpha, white colour), L8 (grey), BC1-BC5 (BC4 grey, BC5 red/green).</summary>
		public static Rgba FromDds( byte[] dds )
		{
			if ( dds.Length < 128 || BitConverter.ToUInt32( dds, 0 ) != 0x20534444 ) throw new InvalidDataException( "Not a DDS file" );
			int height = BitConverter.ToInt32( dds, 12 ), width = BitConverter.ToInt32( dds, 16 );
			uint flags = BitConverter.ToUInt32( dds, 80 ), fourCc = BitConverter.ToUInt32( dds, 84 ), bits = BitConverter.ToUInt32( dds, 88 );
			var image = new Rgba( width, height );
			var p = image.Pixels;
			int at = 128;
			if ( ( flags & 4 ) == 0 )
			{
				for ( int i = 0; i < width * height; i++ )
				{
					if ( bits == 32 ) { p[i * 4] = dds[at + 2]; p[i * 4 + 1] = dds[at + 1]; p[i * 4 + 2] = dds[at]; p[i * 4 + 3] = dds[at + 3]; at += 4; }
					else if ( ( flags & 2 ) != 0 && ( flags & 0x20000 ) == 0 ) { p[i * 4] = p[i * 4 + 1] = p[i * 4 + 2] = 255; p[i * 4 + 3] = dds[at++]; }
					else { p[i * 4] = p[i * 4 + 1] = p[i * 4 + 2] = dds[at++]; p[i * 4 + 3] = 255; }
				}
				return image;
			}

			int kind = fourCc switch { 0x31545844 => 1, 0x33545844 => 2, 0x35545844 => 3, 0x31495441 => 4, 0x32495441 => 5, _ => 0 };
			if ( kind == 0 ) throw new InvalidDataException( $"DDS format {fourCc:x8} not decoded" );
			var block = new byte[64];
			for ( int by = 0; by < ( height + 3 ) / 4; by++ )
			{
				for ( int bx = 0; bx < ( width + 3 ) / 4; bx++ )
				{
					switch ( kind )
					{
						case 1: ColorBlock( dds, at, block, true ); at += 8; break;
						case 2:
							ColorBlock( dds, at + 8, block, false );
							for ( int i = 0; i < 16; i++ ) block[i * 4 + 3] = (byte)( ( ( dds[at + i / 2] >> ( ( i & 1 ) * 4 ) ) & 15 ) * 17 );
							at += 16;
							break;
						case 3: ColorBlock( dds, at + 8, block, false ); ChannelBlock( dds, at, block, 3 ); at += 16; break;
						case 4:
							ChannelBlock( dds, at, block, 0 );
							for ( int i = 0; i < 16; i++ ) { block[i * 4 + 1] = block[i * 4 + 2] = block[i * 4]; block[i * 4 + 3] = 255; }
							at += 8;
							break;
						default:
							ChannelBlock( dds, at, block, 0 );
							ChannelBlock( dds, at + 8, block, 1 );
							for ( int i = 0; i < 16; i++ ) { block[i * 4 + 2] = 0; block[i * 4 + 3] = 255; }
							at += 16;
							break;
					}
					for ( int i = 0; i < 16; i++ )
					{
						int x = bx * 4 + ( i & 3 ), y = by * 4 + ( i >> 2 );
						if ( x < width && y < height ) Buffer.BlockCopy( block, i * 4, p, ( y * width + x ) * 4, 4 );
					}
				}
			}
			return image;
		}

		static void ColorBlock( byte[] data, int at, byte[] block, bool punchThrough )
		{
			int c0 = data[at] | data[at + 1] << 8, c1 = data[at + 2] | data[at + 3] << 8;
			Span<int> palette = stackalloc int[16];
			Expand( c0, palette, 0 );
			Expand( c1, palette, 4 );
			bool four = c0 > c1 || !punchThrough;
			for ( int c = 0; c < 3; c++ )
			{
				palette[8 + c] = four ? ( 2 * palette[c] + palette[4 + c] ) / 3 : ( palette[c] + palette[4 + c] ) / 2;
				palette[12 + c] = four ? ( palette[c] + 2 * palette[4 + c] ) / 3 : 0;
			}
			palette[3] = palette[7] = palette[11] = 255;
			palette[15] = four ? 255 : 0;
			uint indices = BitConverter.ToUInt32( data, at + 4 );
			for ( int i = 0; i < 16; i++ )
			{
				int index = (int)( ( indices >> ( i * 2 ) ) & 3 );
				for ( int c = 0; c < 4; c++ ) block[i * 4 + c] = (byte)palette[index * 4 + c];
			}
		}

		static void Expand( int c, Span<int> palette, int at )
		{
			palette[at] = ( ( c >> 11 ) & 31 ) * 255 / 31;
			palette[at + 1] = ( ( c >> 5 ) & 63 ) * 255 / 63;
			palette[at + 2] = ( c & 31 ) * 255 / 31;
		}

		static void ChannelBlock( byte[] data, int at, byte[] block, int channel )
		{
			int a0 = data[at], a1 = data[at + 1];
			Span<int> values = stackalloc int[8];
			values[0] = a0;
			values[1] = a1;
			if ( a0 > a1 ) for ( int i = 1; i < 7; i++ ) values[i + 1] = ( ( 7 - i ) * a0 + i * a1 ) / 7;
			else
			{
				for ( int i = 1; i < 5; i++ ) values[i + 1] = ( ( 5 - i ) * a0 + i * a1 ) / 5;
				values[6] = 0;
				values[7] = 255;
			}
			ulong indices = 0;
			for ( int i = 0; i < 6; i++ ) indices |= (ulong)data[at + 2 + i] << ( i * 8 );
			for ( int i = 0; i < 16; i++ ) block[i * 4 + channel] = (byte)values[(int)( ( indices >> ( i * 3 ) ) & 7 )];
		}

		/// <summary>Writes the image as an 8-bit RGBA PNG.</summary>
		public void WritePng( string path )
		{
			using var output = File.Create( path );
			output.Write( new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A } );
			var header = new byte[13];
			BigEndian( header, 0, (uint)Width );
			BigEndian( header, 4, (uint)Height );
			header[8] = 8; header[9] = 6;
			Chunk( output, "IHDR", header );
			var raw = new MemoryStream();
			using ( var z = new ZLibStream( raw, CompressionLevel.Fastest, true ) )
			{
				for ( int y = 0; y < Height; y++ )
				{
					z.WriteByte( 0 );
					z.Write( Pixels, y * Width * 4, Width * 4 );
				}
			}
			Chunk( output, "IDAT", raw.ToArray() );
			Chunk( output, "IEND", Array.Empty<byte>() );
		}

		static void Chunk( Stream output, string type, byte[] data )
		{
			var length = new byte[4];
			BigEndian( length, 0, (uint)data.Length );
			output.Write( length );
			var typed = new byte[4 + data.Length];
			for ( int i = 0; i < 4; i++ ) typed[i] = (byte)type[i];
			Buffer.BlockCopy( data, 0, typed, 4, data.Length );
			output.Write( typed );
			var crc = new byte[4];
			BigEndian( crc, 0, Crc( typed ) );
			output.Write( crc );
		}

		static uint Crc( byte[] data )
		{
			uint crc = 0xFFFFFFFF;
			foreach ( byte d in data )
			{
				crc ^= d;
				for ( int k = 0; k < 8; k++ ) crc = ( crc & 1 ) != 0 ? 0xEDB88320 ^ ( crc >> 1 ) : crc >> 1;
			}
			return ~crc;
		}

		static void BigEndian( byte[] data, int at, uint value )
		{
			data[at] = (byte)( value >> 24 ); data[at + 1] = (byte)( value >> 16 ); data[at + 2] = (byte)( value >> 8 ); data[at + 3] = (byte)value;
		}
	}
}
