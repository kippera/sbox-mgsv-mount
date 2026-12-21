using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's enemy UAV (stage 3e) as one skinned model, built by <see cref="UavModel"/>: its 15 bones, the idle
/// ("idle": rotor, hover bob, legs) baked as the characters' clips are (<see cref="AnimationBaker"/>), and
/// <list type="bullet">
/// <item>a "weapon" body group: machine gun (the default), grenade launcher, unarmed; the body sits in a one-choice
/// "body" group of its own, as on the characters (<see cref="CharacterLoader"/>);</item>
/// <item>material groups for the four other colour variations;</item>
/// <item>hitbox sets from the game's .tgt boxes, metal, tagged by part ("ring", "head", "camera", "gun"): "default" for the
/// machine gun, and one per weapon choice (<see cref="HitboxSet"/>), since each weapon has its own box;</item>
/// <item>one hull of its solid body, metal, for a prop or a wreck.</item>
/// </list>
/// Registered at <see cref="ResourcePath"/> (listed on the Props page in place of the static prop, which drew both
/// weapons and three legs pointing forward). What the NPC needs of it (bone places, the muzzles) is kept per model path
/// (<see cref="RigOf"/>), as every machine builds the model.
/// </summary>
internal sealed class UavLoader : ResourceLoader<FoxMount>
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	/// <summary>The model's resource path under the mount (no extension).</summary>
	public const string ResourcePath = "characters/machines/uav0_main0_def";

	/// <summary>The always-drawn body's one-choice body group.</summary>
	const string BaseGroup = "body";

	/// <summary>The hitbox set for a weapon choice (<see cref="UavModel.Weapons"/>).</summary>
	public static string HitboxSet( int weapon ) => weapon switch
	{
		UavModel.GrenadeLauncher => "grenade_launcher",
		UavModel.Unarmed => "unarmed",
		_ => "machine_gun",
	};

	/// <summary>What the NPC needs of a built UAV: bind places of its bones and the connection points (s&amp;box units, model space).</summary>
	internal sealed class Rig
	{
		public readonly Dictionary<string, Vector3> Bones = new( StringComparer.OrdinalIgnoreCase );
		public readonly Dictionary<string, (string Bone, Vector3 Offset)> Points = new( StringComparer.OrdinalIgnoreCase );

		/// <summary>A bone's bind place relative to another's (zero when either is missing).</summary>
		public Vector3 Offset( string bone, string from ) =>
			Bones.TryGetValue( bone, out var a ) && Bones.TryGetValue( from, out var b ) ? a - b : Vector3.Zero;
	}

	static readonly Dictionary<string, Rig> rigs = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The rig of a UAV model this machine built, or null (as <see cref="CharacterStances.Of"/> finds its boxes).</summary>
	internal static Rig RigOf( Model model )
	{
		if ( model is null ) return null;
		lock ( rigs )
		{
			if ( model.ResourcePath is { Length: > 0 } path && rigs.TryGetValue( path, out var rig ) ) return rig;
			if ( model.Name is { Length: > 0 } name && rigs.TryGetValue( name, out rig ) ) return rig;
		}
		return null;
	}

	protected override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var builder = Model.Builder.WithName( Path );
		UavBuild build;
		try
		{
			build = UavModel.Build( Host.Packages, Host.Variations, FoxMount.ModelNames, ReadGameFile );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: couldn't build the UAV; loaded empty" );
			return builder.Create();
		}
		var geometry = build.Geometry;
		foreach ( var problem in build.Problems.Distinct().Take( 12 ) ) Log.Warning( $"{Host.LogName}: UAV: {problem}" );
		if ( geometry.IsEmpty ) return builder.Create();

		foreach ( var bone in geometry.Bones )
			builder.AddBone( bone.Name, ToEngine( bone.Position ), Rotation.Identity, bone.Parent >= 0 ? geometry.Bones[bone.Parent].Name : null );

		var problems = new List<string>();
		var clips = build.Idle is null ? new List<AnimationClip>() : new List<AnimationClip> { build.Idle };
		var bounds = new BBox( ToEngine( geometry.Min ), ToEngine( geometry.Max ) );
		if ( clips.Count > 0 ) bounds = AnimationBaker.Bounds( geometry, clips, bounds );
		// The gun turns about the head and pitches (MgsvUav aims it in code): room for the barrel all round
		bounds = bounds.AddPoint( bounds.Center + new Vector3( 40f, 40f, 0f ) ).AddPoint( bounds.Center - new Vector3( 40f, 40f, 0f ) );
		if ( CharacterStances.Measure( geometry, clips, out var stance ) ) CharacterStances.Remember( Path, stance );

		// Body groups: the body's group, then every weapon choice in order (the first registered is the default)
		builder.AddMesh( null, BaseGroup, 0 );
		foreach ( var group in geometry.BodyGroups )
			for ( int c = 0; c < group.Choices.Count; c++ ) builder.AddMesh( null, group.Name, c );

		var materials = new Material[geometry.Batches.Count];
		var built = new Mesh[geometry.Batches.Count];
		(Vertex Vertex, Material Material)? placeholder = null;
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			var source = batch.Mesh;
			var vertices = new Vertex[source.Positions.Count];
			for ( int i = 0; i < vertices.Length; i++ )
			{
				var t = source.Tangents[i];
				vertices[i] = new Vertex
				{
					Position = ToEngine( source.Positions[i] ),
					Normal = ToEngine( source.Normals[i] ),
					Tangent = new Vector4( t.X, t.Y, t.Z, t.W ),
					Uv = new Vector2( source.Uvs[i].X, source.Uvs[i].Y ),
					Uv2 = i < source.Uvs2.Count ? new Vector2( source.Uvs2[i].X, source.Uvs2[i].Y ) : Vector2.Zero,
				};
				(vertices[i].Bones, vertices[i].Weights) = Pack( batch, i );
			}
			materials[b] = Host.GetMaterial( source.Surface, batch.Package, problems );
			var mesh = new Mesh( materials[b] );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( source.Indices.Count, source.Indices );
			mesh.Bounds = bounds;
			built[b] = mesh;
			if ( placeholder is null && vertices.Length > 0 ) placeholder = (vertices[0], materials[b]);
		}
		AddChoiceLabels( builder, geometry, placeholder, bounds );
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			if ( batch.BodyGroup < 0 ) builder.AddMesh( built[b], BaseGroup, 0 );
			else foreach ( int choice in batch.Choices ) builder.AddMesh( built[b], geometry.BodyGroups[batch.BodyGroup].Name, choice );
		}
		AddMaterialGroups( builder, geometry, materials, problems );

		// A hull of the solid body: a prop that stands on its legs, a wreck that tumbles
		if ( geometry.SolidPoints.Count >= 4 && ConvexHull.Build( geometry.SolidPoints ) is { Points.Count: >= 4 } hull )
		{
			builder.WithSurface( "metal" );
			builder.WithMass( 40f );
			// The engine silently drops some hulls (SafeHulls): a wreck without one has no shape and floats off
			var kept = SafeHulls.Accepted( hull.Points.Select( ToEngine ).ToList(), out string how );
			if ( kept is not null ) builder.AddCollisionHull( kept );
			if ( kept is null || how != "as built" ) Log.Info( $"{Host.LogName}: UAV: the engine dropped its {hull.Points.Count}-point hull; {( kept is null ? "no hull" : $"collides with the {how} hull" )}" );
			builder.AddTraceMesh( geometry.SolidPoints.Select( ToEngine ).ToList(), geometry.SolidIndices );
		}

		AddHitboxes( builder, geometry );
		int baked = clips.Count > 0 ? AnimationBaker.Add( builder, geometry, clips, problems ) : 0;
		Remember( geometry, build );

		var result = builder.Create();
		foreach ( var problem in problems.Distinct().Take( 8 ) ) Log.Warning( $"{Host.LogName}: UAV: {problem}" );
		Log.Info( $"{Host.LogName}: UAV built in {timer.ElapsedMilliseconds} ms: {geometry.Bones.Count} bones, {geometry.Batches.Count} meshes, "
			+ $"{baked} animation{( baked == 1 ? "" : "s" )}, {geometry.MaterialGroups.Count + 1} colours, legs folded: {string.Join( ", ", build.Folded )}" );
		return result;
	}

	/// <summary>A game file by path, from a package or an archive; null when there's none.</summary>
	byte[] ReadGameFile( string path )
	{
		if ( Host.Packages is { } packages && packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return Host.Files is { } files && files.TryGet( path, out var location ) ? location.Read() : null;
	}

	/// <summary>One metal box per .tgt volume, on its bone, in each set that carries it.</summary>
	static void AddHitboxes( ModelBuilder builder, CharacterGeometry geometry )
	{
		foreach ( var (name, weapon) in new[] { ("default", UavModel.MachineGun), (HitboxSet( UavModel.MachineGun ), UavModel.MachineGun),
			(HitboxSet( UavModel.GrenadeLauncher ), UavModel.GrenadeLauncher), (HitboxSet( UavModel.Unarmed ), UavModel.Unarmed) } )
		{
			var set = builder.AddHitboxSet( name );
			foreach ( var volume in UavModel.HitVolumes )
			{
				if ( volume.Weapons is { } only && Array.IndexOf( only, weapon ) < 0 ) continue;
				if ( geometry.FindBone( volume.Bone ) < 0 ) continue;
				var centre = ToEngine( FmdlCoordinates.Position( volume.Centre ) );
				var size = ToEngine( FmdlCoordinates.Position( volume.Size ) );
				set.AddBox( volume.Name.ToLowerInvariant(), volume.Bone, new BBox( centre - size * 0.5f, centre + size * 0.5f ) )
					.WithSurface( "metal" ).AddTags( "uav", volume.Part );
			}
		}
	}

	/// <summary>Keeps what the NPC needs (<see cref="RigOf"/>).</summary>
	void Remember( CharacterGeometry geometry, UavBuild build )
	{
		var rig = new Rig();
		foreach ( var bone in geometry.Bones ) rig.Bones[bone.Name] = ToEngine( bone.Position );
		foreach ( var pair in build.Points ) rig.Points[pair.Key] = (pair.Value.Bone, ToEngine( FmdlCoordinates.Position( pair.Value.Offset ) ));
		lock ( rigs ) rigs[Path] = rig;
	}

	/// <summary>"default" lists the batches' materials as built; each colour the same list with its swaps (as <see cref="CharacterLoader"/>).</summary>
	void AddMaterialGroups( ModelBuilder builder, CharacterGeometry geometry, Material[] meshMaterials, List<string> problems )
	{
		if ( geometry.MaterialGroups.Count == 0 ) return;
		var defaults = new List<Material>();
		for ( int b = 0; b < meshMaterials.Length; b++ )
			if ( meshMaterials[b] is not null && !defaults.Contains( meshMaterials[b] ) ) defaults.Add( meshMaterials[b] );
		builder.AddMaterialGroup( "default" ).AddMaterials( defaults.ToArray() );

		foreach ( var group in geometry.MaterialGroups )
		{
			var replaced = new Material[defaults.Count];
			var swapsByBatch = group.Swaps.GroupBy( s => s.Batch ).ToDictionary( g => g.Key, g => g.ToList() );
			for ( int m = 0; m < defaults.Count; m++ )
			{
				replaced[m] = defaults[m];
				for ( int b = 0; b < meshMaterials.Length; b++ )
				{
					if ( meshMaterials[b] != defaults[m] || !swapsByBatch.TryGetValue( b, out var swaps ) ) continue;
					var batch = geometry.Batches[b];
					var surface = batch.Mesh.Surface.Copy();
					surface.Overrides = surface.Overrides is null ? new() : new Dictionary<string, FtexSource>( surface.Overrides );
					foreach ( var swap in swaps ) surface.Overrides[swap.Role] = swap.Source;
					replaced[m] = Host.GetMaterial( surface, batch.Package, problems ) ?? defaults[m];
					break;
				}
			}
			builder.AddMaterialGroup( group.Name ).AddMaterials( replaced );
		}
	}

	/// <summary>An invisible label mesh per choice, so s&amp;box names each choice ("machine gun", "unarmed") as on the characters.</summary>
	static void AddChoiceLabels( ModelBuilder builder, CharacterGeometry geometry, (Vertex Vertex, Material Material)? placeholder, BBox bounds )
	{
		if ( placeholder is not { } source ) return;
		foreach ( var group in geometry.BodyGroups )
			for ( int c = 0; c < group.Choices.Count; c++ )
			{
				var mesh = new Mesh( group.Choices[c].Label, source.Material );
				var corner = source.Vertex;
				mesh.CreateVertexBuffer<Vertex>( 3, new[] { corner, corner, corner } );
				mesh.CreateIndexBuffer( 3, new[] { 0, 1, 2 } );
				mesh.Bounds = bounds;
				builder.AddMesh( mesh, group.Name, c );
			}
	}

	/// <summary>A vertex's four influences as byte bone indices and byte weights summing to 255.</summary>
	static (Color32, Color32) Pack( CharacterBatch batch, int vertex )
	{
		Span<byte> index = stackalloc byte[4];
		Span<byte> weight = stackalloc byte[4];
		int sum = 0;
		for ( int k = 0; k < 4; k++ )
		{
			index[k] = (byte)Math.Clamp( batch.Bones[vertex * 4 + k], 0, 255 );
			weight[k] = (byte)MathF.Round( batch.Weights[vertex * 4 + k] * 255 );
			sum += weight[k];
		}
		weight[0] = (byte)Math.Clamp( weight[0] + 255 - sum, 0, 255 );
		return (new Color32( index[0], index[1], index[2], index[3] ), new Color32( weight[0], weight[1], weight[2], weight[3] ));
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}
