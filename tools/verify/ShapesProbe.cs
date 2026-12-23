using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// POSE_SHAPES=huge|text (with POSE=1): the boxes a huge character's collision is made of (<see cref="CharacterShapes"/>),
/// posed in its idle's first frame, against its old single box (<see cref="CharacterStance"/>), for every catalogue
/// character over 8 m tall ("huge") or those whose id contains text. Per character: bones, boxes, the share of the old box
/// the boxes fill (sampled), and the share of the idle's skin inside a box (within 4 in). Fails when there are no boxes or
/// more than <see cref="CharacterShapes.MaxShapes"/>, a box isn't finite, or under 85% of the skin is covered.
/// POSE_SHAPES_OUT=dir writes each one's idle skin points, old box and box corners as CSV (never into the project).
/// </summary>
static class ShapesProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, PackageIndex packages, List<CharacterRecipe> recipes, CharacterBuilder builder, string which )
	{
		var library = new MotionLibrary( path => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null, FoxContent.FromName( game ).Game );
		var outDir = Env( "POSE_SHAPES_OUT" );
		if ( outDir != null ) System.IO.Directory.CreateDirectory( outDir );
		const float Huge = 315f, Margin = 4f;
		int failures = 0, shown = 0;
		var seen = new HashSet<string>();
		var random = new Random( 1 );
		foreach ( var recipe in recipes )
		{
			if ( which != "huge" && recipe.Id.IndexOf( which, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
			if ( !seen.Add( recipe.Id ) ) continue;
			CharacterGeometry geometry;
			try { geometry = builder.Build( recipe ); } catch ( Exception ) { continue; }
			if ( geometry.IsEmpty ) continue;
			var clips = library.ClipsFor( recipe, geometry, new List<string>() );
			var idle = clips.FirstOrDefault( c => c.Name == MotionRoles.Idle );
			if ( !CharacterStance.TryBox( geometry, idle, out var min, out var max ) ) continue;
			// Huge as the prefab judges it: the bind box or the idle's box over 8 m (the draw bounds hold both)
			if ( which == "huge" && Math.Max( geometry.Max.Z - geometry.Min.Z, max.Z - min.Z ) <= Huge ) continue;

			var model = idle != null ? new CharacterPose( geometry, idle, CharacterPose.RootMotion.InPlace ).Model( 0 ) : CharacterPose.ToModel( geometry, CharacterPose.BindLocals( geometry ) );
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var shapes = CharacterShapes.Build( geometry, model );
			long ms = watch.ElapsedMilliseconds;
			shown++;

			bool finite = shapes.All( s => float.IsFinite( s.Centre.X + s.Centre.Y + s.Centre.Z + s.Size.X + s.Size.Y + s.Size.Z + s.Rotation.W ) );
			// Filled: random points in the old box inside any box
			int inside = 0;
			const int Samples = 20000;
			for ( int i = 0; i < Samples; i++ )
			{
				var p = new Vector3( Lerp( min.X, max.X ), Lerp( min.Y, max.Y ), Lerp( min.Z, max.Z ) );
				if ( shapes.Any( s => Inside( s, model, p, 0f ) ) ) inside++;
			}
			// Covered: the idle's body skin inside a box
			int skin = 0, covered = 0;
			var points = new List<(Vector3 P, bool Solid)>();
			foreach ( var batch in geometry.Batches )
			{
				if ( !batch.DrawnByDefault ) continue;
				bool solid = batch.Mesh.Surface?.Solid == true;
				for ( int v = 0; v < batch.Mesh.Positions.Count; v += 8 )
				{
					var p = CharacterStance.Skinned( geometry, batch, model, batch.Mesh.Positions[v], v );
					points.Add( (p, solid) );
					if ( !solid && geometry.Batches.Any( b => b.DrawnByDefault && b.Mesh.Surface?.Solid == true ) ) continue;
					skin++;
					if ( shapes.Any( s => Inside( s, model, p, Margin ) ) ) covered++;
				}
			}
			// The same in the bind pose: what the boxes miss by construction (the rest is skin that bends between bones)
			int bindSkin = 0, bindCovered = 0;
			var bind = CharacterPose.ToModel( geometry, CharacterPose.BindLocals( geometry ) );
			foreach ( var batch in geometry.Batches )
			{
				if ( !batch.DrawnByDefault || ( batch.Mesh.Surface?.Solid != true && geometry.Batches.Any( b => b.DrawnByDefault && b.Mesh.Surface?.Solid == true ) ) ) continue;
				for ( int v = 0; v < batch.Mesh.Positions.Count; v += 8 )
				{
					bindSkin++;
					if ( shapes.Any( s => Inside( s, bind, batch.Mesh.Positions[v], Margin ) ) ) bindCovered++;
				}
			}
			// A chain's joints through each clip: the first one's front joint is where its breath comes from
			if ( CharacterChains.Find( recipe.Id ) is { } chain )
				foreach ( var clip in clips.Where( c => c.FrameCount > 0 ) )
				{
					var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
					foreach ( var point in new[] { chain.Front, chain.Back } )
					{
						int bone = geometry.Bones.FindIndex( b => b.Name == point.Bone || b.Name == point.HashedBone );
						if ( bone < 0 ) { Console.WriteLine( $"{game}: shapes: ! {recipe.Id}: no {point.Bone}" ); failures++; continue; }
						var line = new List<string>();
						for ( int f = 0; f < pose.FrameCount; f += Math.Max( pose.FrameCount / 4, 1 ) )
						{
							var at = pose.Model( f )[bone];
							var way = Vector3.Transform( point.EngineForward, at.Rotation );
							line.Add( $"{at.Apply( point.EngineOffset ) / FmdlCoordinates.Scale:0.0} way {way:0.00}" );
						}
						Console.WriteLine( $"{game}: shapes:   {clip.Name} {point.Name} m: {string.Join( "; ", line )}" );
					}
				}
			// Every other clip at its middle frame: how well the boxes still follow the body as it moves
			var others = new List<(float Cover, string Name)>();
			foreach ( var clip in clips )
			{
				if ( clip == idle || clip.FrameCount == 0 ) continue;
				var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
				if ( pose.MatchedBones == 0 ) continue;
				var middle = pose.Model( pose.FrameCount / 2 );
				int all = 0, hit = 0;
				foreach ( var batch in geometry.Batches )
				{
					if ( !batch.DrawnByDefault || ( batch.Mesh.Surface?.Solid != true && geometry.Batches.Any( b => b.DrawnByDefault && b.Mesh.Surface?.Solid == true ) ) ) continue;
					for ( int v = 0; v < batch.Mesh.Positions.Count; v += 16 )
					{
						all++;
						if ( shapes.Any( s => Inside( s, middle, CharacterStance.Skinned( geometry, batch, middle, batch.Mesh.Positions[v], v ), Margin ) ) ) hit++;
					}
				}
				if ( all > 0 ) others.Add( (hit / (float)all, clip.Name) );
			}
			others.Sort( ( a, b ) => a.Cover.CompareTo( b.Cover ) );
			string moving = others.Count == 0 ? "no other clips" : $"other clips' middles: median {others[others.Count / 2].Cover:P0}, worst {others[0].Cover:P0} ({others[0].Name})";
			float fill = inside / (float)Samples, cover = skin > 0 ? covered / (float)skin : 0f;
			float volume = shapes.Sum( s => s.Size.X * s.Size.Y * s.Size.Z ) / ( ( max.X - min.X ) * ( max.Y - min.Y ) * ( max.Z - min.Z ) );
			bool ok = finite && shapes.Count > 0 && shapes.Count <= CharacterShapes.MaxShapes && cover >= 0.85f;
			if ( !ok ) failures++;
			const float M = FmdlCoordinates.Scale;
			Console.WriteLine( $"{game}: pose: shapes: {( ok ? "" : "! " )}{recipe.Id} ({MotionCatalog.SetFor( recipe, FoxContent.FromName( game ).Game )?.Name ?? "no set"}): "
				+ $"{geometry.Bones.Count} bones, {shapes.Count} boxes ({ms} ms); old box {( max.X - min.X ) / M:0.0} x {( max.Y - min.Y ) / M:0.0} x {( max.Z - min.Z ) / M:0.0} m; "
				+ $"boxes fill {fill:P0} of it (volumes sum to {volume:P0}); skin covered {cover:P1} (bind pose {( bindSkin > 0 ? bindCovered / (float)bindSkin : 0f ):P1}); {moving}" );
			if ( Env( "POSE_SHAPES_LIST" ) == "1" )
				foreach ( var s in shapes ) Console.WriteLine( $"{game}: pose: shapes:   {geometry.Bones[s.Bone].Name} {s}" );

			if ( outDir == null ) continue;
			var csv = new System.Text.StringBuilder();
			csv.AppendLine( FormattableString.Invariant( $"box,old,{min.X},{min.Y},{min.Z},{max.X},{max.Y},{max.Z}" ) );
			foreach ( var (p, solid) in points ) csv.AppendLine( FormattableString.Invariant( $"p,{( solid ? 1 : 0 )},{p.X:0.#},{p.Y:0.#},{p.Z:0.#}" ) );
			foreach ( var s in shapes )
				csv.AppendLine( "c," + string.Join( ",", s.Corners( geometry, model ).Select( c => FormattableString.Invariant( $"{c.X:0.#},{c.Y:0.#},{c.Z:0.#}" ) ) ) );
			System.IO.File.WriteAllText( System.IO.Path.Combine( outDir, recipe.Id.Substring( recipe.Id.LastIndexOf( '/' ) + 1 ) + ".csv" ), csv.ToString() );
		}
		Console.WriteLine( $"{game}: pose: shapes: {shown} characters measured, {failures} failures" );
		return failures;

		float Lerp( float a, float b ) => a + ( b - a ) * (float)random.NextDouble();
	}

	/// <summary>True when model-space point <paramref name="p"/> is inside <paramref name="shape"/> as posed by <paramref name="model"/>.</summary>
	static bool Inside( CharacterShape shape, BoneTransform[] model, Vector3 p, float margin )
	{
		var bone = model[shape.Bone];
		var local = Vector3.Transform( p - bone.Position, Quaternion.Conjugate( bone.Rotation ) ) - shape.Centre;
		local = Vector3.Transform( local, Quaternion.Conjugate( shape.Rotation ) );
		var half = shape.Size * 0.5f + new Vector3( margin );
		return MathF.Abs( local.X ) <= half.X && MathF.Abs( local.Y ) <= half.Y && MathF.Abs( local.Z ) <= half.Z;
	}
}
