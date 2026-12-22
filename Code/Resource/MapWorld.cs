using System.Runtime.InteropServices;
using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A level's ground and everything standing on it, as few objects: all copies that share a material are one
/// <see cref="AggregateRenderer"/>, which the engine culls piece by piece and draws in one go (Camp Omega's 7,600 things
/// make a few hundred). See-through ones are objects of their own, as they must be drawn in order. What is solid is one
/// collider from the game's own collision, with a second for fences shots pass through and a third for signs people do.
/// Holds every model and the collision: the scene knows them only by name.
/// </summary>
internal sealed class MapWorld( FoxMount host, MapEntry map, string path )
{
	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
	}

	[StructLayout( LayoutKind.Sequential )]
	struct GroundVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector4 Weights0;
		[VertexLayout.TexCoord( 2 )] public Vector4 Weights1;
	}

	/// <summary>A piece of a model and everywhere it stands.</summary>
	sealed class Piece
	{
		public Vertex[] Vertices;
		public List<int> Indices;
		public BBox Bounds;
		public readonly List<Transform> Places = new();
	}

	/// <summary>Solid triangles gathered into one collision body: one mesh per square of the level.</summary>
	sealed class Collision
	{
		const float Square = 128 * FmdlCoordinates.Scale;

		readonly Dictionary<(int, int), (List<Vector3> Points, List<uint> Indices, List<byte> Surfaces)> squares = new();
		public int Triangles;

		public (List<Vector3> Points, List<uint> Indices, List<byte> Surfaces) At( Vector3 place )
		{
			var key = ((int)MathF.Floor( place.x / Square ), (int)MathF.Floor( place.y / Square ));
			if ( !squares.TryGetValue( key, out var mesh ) ) squares[key] = mesh = (new(), new(), new());
			return mesh;
		}

		public PhysicsGroupDescription Create( string name, List<Surface> surfaces )
		{
			var body = new PhysicsBodyBuilder { Surface = surfaces[0], Mass = 1000 };
			bool any = false;
			foreach ( var (points, indices, kinds) in squares.Values )
			{
				if ( indices.Count == 0 ) continue;
				body.AddMesh( CollectionsMarshal.AsSpan( points ), CollectionsMarshal.AsSpan( indices ), CollectionsMarshal.AsSpan( kinds ) );
				any = true;
			}
			return any ? PhysicsGroupDescription.Create( name, new List<PhysicsBodyBuilder> { body }, surfaces ) : null;
		}
	}

	readonly List<Model> models = new();
	readonly List<PhysicsGroupDescription> physics = new();
	readonly List<Surface> surfaces = new();
	readonly Dictionary<string, byte> surfaceIndex = new();
	readonly Dictionary<uint, byte> surfaceOfMaterial = new();
	readonly Collision solid = new(), fences = new(), shotsOnly = new();
	int placed, aggregates, single, triangles;

	public readonly List<string> Problems = new();

	/// <summary>The lights that burn.</summary>
	public List<MapLight> Lights { get; private set; } = new();

	/// <summary>The sea's height in metres; null without one.</summary>
	public float? SeaLevel { get; private set; }

	public override string ToString() =>
		$"{placed} things as {aggregates} groups and {single} see-through objects, {triangles} triangles drawn, {solid.Triangles} solid, {fences.Triangles} in fences, {shotsOnly.Triangles} for shots only, {Lights.Count} lights";

	public void Build( GameObject root )
	{
		var names = new FoxDataNames();
		names.AddKnownPaths( host.Files, host.Packages );
		var placements = MapCatalog.Read( map, host.Packages, names );
		var ground = MapCatalog.ReadTerrain( placements, host.Packages );
		SeaLevel = placements.SeaLevel;
		Lights = placements.Lights;

		// Everything is set up while off and switched on at the end, so nothing is built twice
		var world = new GameObject( false, "World" ) { Parent = root, NetworkMode = NetworkMode.Never, IsStatic = true };
		world.Tags.Add( "world" );
		SurfaceIndex( "default" );
		if ( ground is not null ) AddGround( MapScene.Child( world, "Ground" ), ground, placements );
		AddModels( MapScene.Child( world, "Models" ), placements );
		AddCollider( world, "Solid", solid );
		// Bullets and the mount's own shots leave out "playerclip"; people and vehicles don't
		AddCollider( world, "Fences", fences, "playerclip" );
		// And the other way round: nothing moving bumps into "noclip", and paths don't go round it
		AddCollider( world, "Signs", shotsOnly, "noclip", "nonav" );
		world.Enabled = true;
		Problems.AddRange( placements.Problems );
	}

	void AddCollider( GameObject world, string name, Collision collision, params string[] tags )
	{
		var description = collision.Create( $"{path}/{name}.vphys".ToLowerInvariant(), surfaces );
		if ( description is null ) return;
		physics.Add( description );
		var go = MapScene.Child( world, name );
		foreach ( var tag in tags ) go.Tags.Add( tag );
		var collider = go.AddComponent<PhysicsCollider>();
		collider.Static = true;
		collider.Physics = description;
	}

	Model Keep( Mesh mesh, BBox bounds )
	{
		var model = Model.Builder.WithName( $"{path}/part{models.Count}.vmdl" ).WithViewBounds( bounds ).AddMesh( mesh ).Create();
		models.Add( model );
		return model;
	}

	// ---- Things ----

	void AddModels( GameObject parent, MapPlacements placements )
	{
		// The same material and shadow go together, in the order first met
		var groups = new Dictionary<(Material Material, bool Shadow), List<Piece>>();
		foreach ( var copies in placements.Models.GroupBy( m => (Model: m.Model.ToLowerInvariant(), Geom: m.Geom?.ToLowerInvariant(), m.Lit, m.Distant) ) )
		{
			MapModel model;
			var first = copies.First();
			try
			{
				model = MapModel.Read( first.Model, first.Geom, first.Lit, host.Packages, FoxMount.ModelNames );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException )
			{
				Problems.Add( $"{first.Model}: {e.Message}" );
				continue;
			}
			placed += copies.Count();

			if ( !first.Distant )
				foreach ( var copy in copies ) AddSolid( model, copy );

			foreach ( var part in model.Parts )
			{
				var piece = MakePiece( part.Batch );
				foreach ( var copy in copies ) piece.Places.Add( new Transform( ToEngine( copy.Position ), ToEngine( copy.Rotation ) ) { Scale = ToEngine( copy.Scale ) } );
				triangles += piece.Indices.Count / 3 * piece.Places.Count;
				var material = host.GetMaterial( part.Batch.Surface, model.Package, Problems );
				bool shadow = part.Shadow && !first.Distant;
				if ( part.Batch.Surface.Blend is PropBlend.Translucent or PropBlend.Additive )
				{
					AddSingle( parent, piece, material, System.IO.Path.GetFileNameWithoutExtension( first.Model ) );
					continue;
				}
				if ( !groups.TryGetValue( (material, shadow), out var group ) ) groups[(material, shadow)] = group = new();
				group.Add( piece );
			}
		}
		foreach ( var (look, pieces) in groups ) AddGroup( parent, look.Material, look.Shadow, pieces );
	}

	static Piece MakePiece( PropBatch batch )
	{
		var piece = new Piece { Vertices = new Vertex[batch.Positions.Count], Indices = batch.Indices };
		for ( int i = 0; i < piece.Vertices.Length; i++ )
		{
			var t = batch.Tangents[i];
			piece.Vertices[i] = new Vertex
			{
				Position = ToEngine( batch.Positions[i] ),
				Normal = ToEngine( batch.Normals[i] ),
				Tangent = new Vector4( t.X, t.Y, t.Z, t.W ),
				Uv = new Vector2( batch.Uvs[i].X, batch.Uvs[i].Y ),
				Uv2 = i < batch.Uvs2.Count ? new Vector2( batch.Uvs2[i].X, batch.Uvs2[i].Y ) : Vector2.Zero,
			};
		}
		piece.Bounds = BBox.FromPoints( piece.Vertices.Select( v => v.Position ) );
		return piece;
	}

	/// <summary>Each distinct piece's triangles go in once; every copy is one more draw of them, with its own place.</summary>
	void AddGroup( GameObject parent, Material material, bool shadow, List<Piece> pieces )
	{
		foreach ( var chunk in pieces.SelectMany( p => p.Places.Select( place => (Piece: p, Place: place) ) ).Chunk( AggregateRenderer.MaxFragments ) )
		{
			var vertices = new List<Vertex>();
			var indices = new List<int>();
			var starts = new Dictionary<Piece, (int Vertex, int Index)>();
			var bounds = chunk[0].Piece.Bounds.Transform( chunk[0].Place );
			foreach ( var (piece, place) in chunk )
			{
				bounds = bounds.AddBBox( piece.Bounds.Transform( place ) );
				if ( starts.ContainsKey( piece ) ) continue;
				starts[piece] = (vertices.Count, indices.Count);
				vertices.AddRange( piece.Vertices );
				indices.AddRange( piece.Indices );
			}

			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer<Vertex>( vertices.Count, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices );
			mesh.Bounds = bounds;
			// The mesh's own draw is the first copy
			mesh.SetVertexRange( 0, chunk[0].Piece.Vertices.Length );
			mesh.SetIndexRange( 0, chunk[0].Piece.Indices.Count );
			foreach ( var (piece, _) in chunk.Skip( 1 ) )
				mesh.AddSubMesh( material, starts[piece].Index, piece.Indices.Count, starts[piece].Vertex, piece.Vertices.Length );

			var renderer = MapScene.Child( parent, $"Group {aggregates++}" ).AddComponent<AggregateRenderer>();
			renderer.Model = Keep( mesh, bounds );
			renderer.Fragments = chunk.Select( c => new AggregateFragmentInfo( c.Piece.Bounds ) { LocalTransform = c.Place } ).ToList();
			renderer.RenderType = shadow ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		}
	}

	void AddSingle( GameObject parent, Piece piece, Material material, string name )
	{
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer<Vertex>( piece.Vertices.Length, piece.Vertices );
		mesh.CreateIndexBuffer( piece.Indices.Count, piece.Indices );
		mesh.Bounds = piece.Bounds;
		var model = Keep( mesh, piece.Bounds );
		foreach ( var place in piece.Places )
		{
			var go = MapScene.Child( parent, name );
			go.WorldTransform = place;
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			single++;
		}
	}

	void AddSolid( MapModel model, MapPlacement place )
	{
		var target = model.Stops switch { MapStops.People => fences, MapStops.Shots => shotsOnly, _ => solid };
		foreach ( var shape in model.Solid )
		{
			var (points, indices, kinds) = target.At( ToEngine( place.Position ) );
			uint first = (uint)points.Count;
			foreach ( var point in shape.Points ) points.Add( ToEngine( place.ToWorld( point ) ) );
			foreach ( int index in shape.Indices ) indices.Add( first + (uint)index );
			foreach ( uint material in shape.Materials ) kinds.Add( SurfaceOf( material ) );
			target.Triangles += shape.Materials.Length;
		}
	}

	// ---- Ground ----

	void AddGround( GameObject parent, TerrainMesh ground, MapPlacements placements )
	{
		var looks = new Dictionary<string, Material>();
		for ( int row = 0; row < ground.Rows; row++ )
			for ( int column = 0; column < ground.Columns; column++ )
				foreach ( var patch in ground.Patches( column, row ) )
				{
					var key = string.Join( ",", patch.Materials );
					if ( !looks.TryGetValue( key, out var look ) ) looks[key] = look = GroundLook( patch.Materials.Select( id => GroundTextures( placements, id ) ).ToList() );
					AddPatch( parent, patch, look, $"Ground {column} {row}" );

					var kinds = patch.Materials.Select( id => GroundSurface( placements, id ) ).ToArray();
					var (points, indices, surfaces) = solid.At( ToEngine( patch.Positions[patch.Positions.Length / 2] ) );
					uint first = (uint)points.Count;
					foreach ( var point in patch.Positions ) points.Add( ToEngine( point ) );
					foreach ( int index in patch.Indices ) indices.Add( first + (uint)index );
					foreach ( byte slot in patch.TriangleMaterials ) surfaces.Add( kinds[slot] );
					solid.Triangles += patch.TriangleMaterials.Length;
				}

		// The land beyond, too far to walk to: one picture over it all, and nothing solid
		if ( ground.Surroundings() is not { } rest ) return;
		FtexSource picture = placements.WorldTexture is not null && host.Files.TryGet( placements.WorldTexture, out var location ) ? TextureLibrary.FromArchive( location ) : null;
		if ( picture is null ) Problems.Add( "the picture of the land beyond wasn't found" );
		AddPatch( parent, rest, GroundLook( new List<FtexSource[]> { new[] { picture, null, null } } ), "Ground beyond" );
	}

	void AddPatch( GameObject parent, TerrainPatch patch, Material look, string name )
	{
		var vertices = new GroundVertex[patch.Positions.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var a = patch.Weights0 is null ? System.Numerics.Vector4.UnitX : patch.Weights0[i];
			var b = patch.Weights1 is null ? default : patch.Weights1[i];
			vertices[i] = new GroundVertex
			{
				Position = ToEngine( patch.Positions[i] ),
				Normal = ToEngine( patch.Normals[i] ),
				Uv = new Vector2( patch.Uvs[i].X, patch.Uvs[i].Y ),
				Weights0 = new Vector4( a.X, a.Y, a.Z, a.W ),
				Weights1 = new Vector4( b.X, b.Y, b.Z, b.W ),
			};
		}
		var bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
		var mesh = new Mesh( look );
		mesh.CreateVertexBuffer<GroundVertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( patch.Indices.Length, patch.Indices );
		mesh.Bounds = bounds;
		triangles += patch.Indices.Length / 3;
		var renderer = MapScene.Child( parent, name ).AddComponent<ModelRenderer>();
		renderer.Model = Keep( mesh, bounds );
	}

	FtexSource[] GroundTextures( MapPlacements placements, byte id )
	{
		if ( id < placements.GroundMaterials.Length && placements.GroundMaterials[id] is { } material ) return MapCatalog.GroundTextures( map, material, host.Files );
		Problems.Add( $"ground material {id} isn't in the level's list" );
		return new FtexSource[3];
	}

	/// <summary>Colour, normal and specular map of up to eight ground materials in one material.</summary>
	Material GroundLook( List<FtexSource[]> layers )
	{
		var material = Material.Create( $"foxengine/{host.Ident}/ground/{map.Id}{models.Count}", "shaders/fox_ground.shader" );
		for ( int i = 0; i < TerrainPatch.MostMaterials; i++ )
		{
			var layer = i < layers.Count ? layers[i] : null;
			material.Set( $"g_tColor{i}", Load( layer?[0] ) ?? PropMaterials.Flat( "grey", new Color32( 128, 128, 128, 255 ) ) );
			material.Set( $"g_tNormal{i}", Load( layer?[1] ) ?? PropMaterials.Flat( "normal", new Color32( 128, 128, 128, 128 ) ) );
			material.Set( $"g_tSpecular{i}", Load( layer?[2] ) ?? PropMaterials.Flat( "ground", new Color32( 64, 230, 0, 255 ) ) );
		}
		return material;
	}

	Texture Load( FtexSource source )
	{
		if ( source is null ) return null;
		if ( host.TextureLoaderFor( source ) is { } loader && Texture.Load( loader.Path ) is { IsValid: true, IsError: false } texture ) return texture;
		Problems.Add( $"ground texture {source} failed to load" );
		return null;
	}

	// ---- What things are made of ----

	byte GroundSurface( MapPlacements placements, byte id ) =>
		id < placements.GroundMaterials.Length && placements.GroundMaterials[id]?.Surface is { } name ? SurfaceIndex( MapSurfaces.Of( name ) ) : (byte)0;

	byte SurfaceOf( uint hash )
	{
		if ( surfaceOfMaterial.TryGetValue( hash, out byte index ) ) return index;
		return surfaceOfMaterial[hash] = SurfaceIndex( MapSurfaces.Of( hash ) );
	}

	byte SurfaceIndex( string name )
	{
		if ( surfaceIndex.TryGetValue( name, out byte index ) ) return index;
		if ( Surface.FindByName( name ) is not { } surface )
		{
			if ( surfaces.Count > 0 ) return surfaceIndex[name] = 0;
			surface = Surface.FindByName( "default" );
		}
		surfaces.Add( surface );
		return surfaceIndex[name] = (byte)(surfaces.Count - 1);
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
	static Rotation ToEngine( System.Numerics.Quaternion q ) => new( q.X, q.Y, q.Z, q.W );
}
