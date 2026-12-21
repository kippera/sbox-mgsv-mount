using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A weapon (stage 5a) as one static model, assembled by <see cref="WeaponAssembly"/> from its parts at their connection
/// points: every part's meshes in its own default paint, the rails the mounted sights and lights need, collision from
/// the solid surface (<see cref="PropPhysics"/>), and
/// <list type="bullet">
/// <item>a point for every connection point ("muzzle", the shot's origin; "muzzle_flash", "eject", "left_hand",
/// "flash_point", "grip" (the origin, where the right hand holds it), ...), model space, kept per model path
/// (<see cref="InfoOf"/>), not as model attachments: s&amp;box's <c>ModelBuilder.AddAttachment</c> adds a bone, and a
/// model with bones spawns as a ragdoll (<c>Prop</c> gives it <c>ModelPhysics</c>), which left the hull on no bone and the
/// gun without collision;</item>
/// <item>material groups for a spread of the game's paint colours (<see cref="WeaponCatalog.PaintChoices"/>) on the weapons
/// built from customisation parts, whose parts carry a camo-ready finish.</item>
/// </list>
/// What the NPCs and guns of the later steps need of a built weapon (its points and effects) is kept there too.
/// </summary>
internal sealed class WeaponLoader( WeaponRecipe recipe, IReadOnlyList<(string Name, string Variation)> paints, Lazy<FoxDataNames> partsNames ) : ResourceLoader<FoxMount>
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
	}

	/// <summary>What a built weapon offers beyond its model: the recipe, its points (model space) and its effects.</summary>
	internal sealed class Info
	{
		public WeaponRecipe Recipe;
		public readonly Dictionary<string, Transform> Points = new( StringComparer.OrdinalIgnoreCase );
		public readonly List<WeaponEffect> Effects = new();
	}

	static readonly Dictionary<string, Info> infos = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The points and effects of a loaded weapon model, or null when it isn't one (or isn't built yet).</summary>
	internal static Info InfoOf( Model model )
	{
		if ( model is null ) return null;
		lock ( infos )
		{
			if ( model.ResourcePath is { Length: > 0 } path && infos.TryGetValue( path, out var info ) ) return info;
			return model.Name is { Length: > 0 } name && infos.TryGetValue( name, out info ) ? info : null;
		}
	}

	protected override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		WeaponGeometry weapon;
		PropPhysics physics;
		try
		{
			weapon = WeaponAssembly.Build( recipe, Host.Packages, FoxMount.ModelNames, Host.Variations, paints, partsNames?.Value );
			physics = PropPhysics.Build( weapon.Geometry, recipe.Id );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: couldn't build weapon {recipe}" );
			throw;
		}
		long parseMs = timer.ElapsedMilliseconds;

		var builder = Model.Builder.WithName( Path );
		var geometry = weapon.Geometry;
		if ( geometry.Batches.Count == 0 )
		{
			Log.Warning( $"{Host.LogName}: weapon {recipe.Id} has nothing to draw: {string.Join( "; ", weapon.Problems )}" );
			return builder.Create();
		}

		var bounds = new BBox( ToEngine( geometry.Min ), ToEngine( geometry.Max ) );
		var problems = new List<string>();
		var materials = new Material[geometry.Batches.Count];
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			var vertices = new Vertex[batch.Positions.Count];
			for ( int i = 0; i < vertices.Length; i++ )
			{
				var t = batch.Tangents[i];
				vertices[i] = new Vertex
				{
					Position = ToEngine( batch.Positions[i] ),
					Normal = ToEngine( batch.Normals[i] ),
					Tangent = new Vector4( t.X, t.Y, t.Z, t.W ),
					Uv = new Vector2( batch.Uvs[i].X, batch.Uvs[i].Y ),
					Uv2 = i < batch.Uvs2.Count ? new Vector2( batch.Uvs2[i].X, batch.Uvs2[i].Y ) : Vector2.Zero,
				};
			}
			materials[b] = Host.GetMaterial( batch.Surface, weapon.BatchPackages[b], problems );
			var mesh = new Mesh( materials[b] );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}
		AddPaints( builder, weapon, materials, problems );

		if ( physics.Pieces.Count > 0 )
		{
			if ( physics.Surface is not null ) builder.WithSurface( physics.Surface );
			builder.WithMass( physics.Mass );
			foreach ( var piece in physics.Pieces )
			{
				// Tried first: the engine drops some hulls without a word (SafeHulls)
				var hull = SafeHulls.Accepted( piece.Select( ToEngine ).ToList(), out string how );
				if ( hull is null ) { problems.Add( $"collision hull of {piece.Count} points dropped by the engine, even as a box" ); continue; }
				if ( how != "as built" ) Log.Info( $"{Host.LogName}: {recipe.Id}: the engine dropped its {piece.Count}-point hull; collides with the {how} hull ({hull.Count} points)" );
				builder.AddCollisionHull( hull );
			}
			if ( geometry.SolidIndices.Count > 0 ) builder.AddTraceMesh( geometry.SolidPoints.Select( ToEngine ).ToList(), geometry.SolidIndices );
		}

		var info = new Info { Recipe = recipe };
		info.Effects.AddRange( weapon.Effects );
		foreach ( var point in weapon.Points.Values )
		{
			var transform = new Transform( ToEngine( point.Position ), new Rotation( point.Rotation.X, point.Rotation.Y, point.Rotation.Z, point.Rotation.W ) );
			info.Points[point.Name] = transform;
		}
		lock ( infos ) infos[Path] = info;

		var result = builder.Create();
		if ( weapon.Paints.Count > 0 && result.MaterialGroupCount != weapon.Paints.Count + 1 )
			Log.Warning( $"{Host.LogName}: {recipe.Id}: {result.MaterialGroupCount} material groups, not {weapon.Paints.Count + 1} (default and the paints)" );
		int parts = result.Physics?.Parts?.Count ?? 0;
		int hulls = result.Physics?.Parts?.Sum( p => p.Hulls.Count() ) ?? 0;
		if ( result.BoneCount > 0 || ( physics.Pieces.Count > 0 && hulls == 0 ) )
			Log.Warning( $"{Host.LogName}: {recipe.Id}: {result.BoneCount} bones, {parts} physics parts, {hulls} hulls "
				+ $"(of {physics.Pieces.Count}, {string.Join( ",", physics.Pieces.Select( p => p.Count ) )} points): it may spawn without collision" );
		foreach ( var problem in weapon.Problems.Concat( problems ).Distinct().Take( 8 ) ) Log.Warning( $"{Host.LogName}: {recipe.Id}: {problem}" );
		if ( timer.ElapsedMilliseconds > 500 )
			Log.Info( $"{Host.LogName}: weapon {recipe.Id} took {timer.ElapsedMilliseconds} ms (assembly {parseMs} ms): {weapon.Pieces.Count} parts, "
				+ $"{geometry.Batches.Count} meshes, {geometry.TriangleCount} triangles, {weapon.Paints.Count} paints" );
		return result;
	}

	/// <summary>"default" lists the batches' materials as built; each paint the same list with its swaps (as <see cref="UavLoader"/>).</summary>
	void AddPaints( ModelBuilder builder, WeaponGeometry weapon, Material[] meshMaterials, List<string> problems )
	{
		if ( weapon.Paints.Count == 0 ) return;
		var defaults = new List<Material>();
		foreach ( var material in meshMaterials )
			if ( material is not null && !defaults.Contains( material ) ) defaults.Add( material );
		builder.AddMaterialGroup( "default" ).AddMaterials( defaults.ToArray() );

		foreach ( var group in weapon.Paints )
		{
			var replaced = new Material[defaults.Count];
			var swapsByBatch = group.Swaps.GroupBy( s => s.Batch ).ToDictionary( g => g.Key, g => g.ToList() );
			for ( int m = 0; m < defaults.Count; m++ )
			{
				replaced[m] = defaults[m];
				for ( int b = 0; b < meshMaterials.Length; b++ )
				{
					if ( meshMaterials[b] != defaults[m] || !swapsByBatch.TryGetValue( b, out var swaps ) ) continue;
					var surface = weapon.Geometry.Batches[b].Surface.Copy();
					surface.Overrides = surface.Overrides is null ? new() : new Dictionary<string, FtexSource>( surface.Overrides );
					foreach ( var swap in swaps ) surface.Overrides[swap.Role] = swap.Source;
					replaced[m] = Host.GetMaterial( surface, weapon.BatchPackages[b], problems ) ?? defaults[m];
					break;
				}
			}
			builder.AddMaterialGroup( group.Name ).AddMaterials( replaced );
		}
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}
