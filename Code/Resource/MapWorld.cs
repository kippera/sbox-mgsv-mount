using System.Runtime.InteropServices;
using FoxEngine.Formats;
using FoxEngine.Mounts;
using PackageInfo = FoxEngine.Formats.PackageInfo;

namespace FoxEngine.Resource;

/// <summary>
/// A level's ground and everything standing on it, as few objects: all copies that share a material are one
/// <see cref="AggregateRenderer"/>, which the engine culls piece by piece and draws in one go (Camp Omega's 7,600 things
/// make a few hundred). See-through ones are objects of their own, as they must be drawn in order, and so is whatever can
/// break or be switched (<see cref="MgsvMapFixture"/>), with its own collision. What else is solid is one
/// collider from the game's own collision, with a second for fences shots pass through and a third for signs people do.
/// Holds every model and the collision: the scene knows them only by name.
/// </summary>
internal sealed partial class MapWorld( FoxMount host, MapEntry map, string path )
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
		/// <summary>Inches across one.</summary>
		public float Square = 128 * FmdlCoordinates.Scale;

		readonly Dictionary<(int, int), (List<Vector3> Points, List<uint> Indices, List<byte> Surfaces)> squares = new();
		public int Triangles;

		public (List<Vector3> Points, List<uint> Indices, List<byte> Surfaces) At( Vector3 place )
		{
			var key = ((int)MathF.Floor( place.x / Square ), (int)MathF.Floor( place.y / Square ));
			if ( !squares.TryGetValue( key, out var mesh ) ) squares[key] = mesh = (new(), new(), new());
			return mesh;
		}

		/// <summary>Hands over every triangle.</summary>
		public void Each( Action<System.Numerics.Vector3, System.Numerics.Vector3, System.Numerics.Vector3> take )
		{
			static System.Numerics.Vector3 Plain( Vector3 v ) => new( v.x, v.y, v.z );
			foreach ( var (points, indices, _) in squares.Values )
				for ( int i = 0; i + 2 < indices.Count; i += 3 ) take( Plain( points[(int)indices[i]] ), Plain( points[(int)indices[i + 1]] ), Plain( points[(int)indices[i + 2]] ) );
		}

		/// <summary>Its squares, each as one of its own.</summary>
		public IEnumerable<Collision> Apart()
		{
			foreach ( var (key, mesh) in squares )
			{
				var one = new Collision();
				one.squares[key] = mesh;
				yield return one;
			}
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
	readonly List<string> surfaces = new();
	readonly Dictionary<string, byte> surfaceIndex = new();
	readonly Dictionary<uint, byte> surfaceOfMaterial = new();
	Dictionary<string, Texture> squares = new();
	readonly Collision solid = new(), fences = new(), shotsOnly = new();
	readonly List<(MgsvMapFixture Component, MapFixture Fixture)> fixtures = new();
	int placed, aggregates, single, triangles, doorCount, decals, decalMeshes;

	/// <summary>The models decals lie on, by path; kept until these are cut.</summary>
	readonly Dictionary<string, MapModel> underDecals = new( StringComparer.OrdinalIgnoreCase );

	public readonly List<string> Problems = new();

	/// <summary>The lights that burn.</summary>
	public List<MapLight> Lights { get; private set; } = new();

	/// <summary>The soldiers of the level's mission.</summary>
	public List<MapSoldier> Soldiers { get; private set; } = new();
	public List<MapAnimals> Animals { get; private set; } = new();

	/// <summary>The vehicles and guns of the level's mission, a gun with its fixture's number, a vehicle with -1.</summary>
	public List<(MapVehicle Vehicle, int Fixture)> Vehicles { get; private set; } = new();

	/// <summary>What lies about to be knocked over.</summary>
	public List<MapLoose> Loose { get; private set; } = new();

	/// <summary>The land walked on: everywhere its fine ground is.</summary>
	public BBox Bounds { get; private set; }

	/// <summary>The sea's height in metres; null without one.</summary>
	public float? SeaLevel { get; private set; }

	public override string ToString() =>
		$"{placed} things as {aggregates} groups and {single} see-through objects, {decals} decals and roads as {decalMeshes}, {fixtures.Count} that break or switch, {doorCount} doors, {triangles} triangles drawn, {solid.Triangles} solid, {fences.Triangles} in fences, {shotsOnly.Triangles} for shots only, {Lights.Count} lights";

	public void Build( GameObject root )
	{
		var names = new FoxDataNames();
		names.AddKnownPaths( host.Files, host.Packages );
		var placements = MapCatalog.Read( map, host.Packages, names );
		var ground = MapCatalog.ReadTerrain( placements, host.Packages );
		SeaLevel = placements.SeaLevel;
		Lights = placements.Lights;
		Soldiers = placements.Soldiers;
		Animals = placements.Animals;
		Loose = placements.Loose;
		Vehicles = placements.Vehicles.Select( v => (v, v.Fixture is null ? -1 : placements.Fixtures.IndexOf( v.Fixture )) ).ToList();

		// Everything is set up while off and switched on at the end, so nothing is built twice
		var world = new GameObject( false, "World" ) { Parent = root, NetworkMode = NetworkMode.Never, IsStatic = true };
		world.Tags.Add( "world" );
		SurfaceIndex( "default" );
		if ( map.Rainy && ground is not null ) StartRain( ground );
		if ( ground is not null ) AddGround( MapScene.Child( world, "Ground" ), ground, placements );
		Done( AddModels( MapScene.Child( world, "Models" ), placements ) );
		Done( AddDecals( MapScene.Child( world, "Decals" ), () => ground is null ? new() : Land( ground ), placements ) );
		AddCollider( world, "Solid", solid );
		// Bullets and the mount's own shots leave out "playerclip"; people and vehicles don't
		AddCollider( world, "Fences", fences, "playerclip" );
		// And the other way round: nothing moving bumps into "noclip", and paths don't go round it
		AddCollider( world, "Signs", shotsOnly, "noclip", "nonav" );
		var walls = new Collision();
		foreach ( var shape in MapCatalog.ReadWalls( placements, host.Packages ) ) AddSolid( walls, shape, shape.Points.Select( ToEngine ) );
		if ( AddCollider( world, "Walls", walls, "playerclip", "nonav" ) is { } barrier ) barrier.GameObject.AddComponent<MgsvMapWalls>().Solid = barrier;
		world.Enabled = true;
		FinishRain();
		// Without any ground, all that is solid is the land
		if ( ground is null )
		{
			bool any = false;
			if ( map.Base is not null )
			{
				// The other platforms are kilometres of steel nobody walks on
				var ours = placements.Models.Where( m => !m.Remote ).Select( m => ToEngine( m.Position ) ).ToList();
				if ( ours.Count > 0 ) Bounds = BBox.FromPoints( ours ).Grow( 30 * FmdlCoordinates.Scale );
			}
			else solid.Each( ( a, b, c ) =>
			{
				var at = new Vector3( a.X, a.Y, a.Z );
				Bounds = any ? Bounds.AddPoint( at ) : new BBox( at, at );
				any = true;
			} );
		}

		var things = new GameObject( false, "Fixtures" ) { Parent = root, NetworkMode = NetworkMode.Never };
		things.Tags.Add( "world" );
		Done( AddFixtures( things, placements ) );
		things.Enabled = true;
		Problems.AddRange( placements.Problems );
	}

	// ---- Rain ----

	/// <summary>Inches across a square of the picture of what the sky is over.</summary>
	const float RoofSquare = 0.5f * FmdlCoordinates.Scale;

	RainOnMap rain;
	MapRoofs roofs;
	Texture roofPicture;

	/// <summary>The materials want the picture before what goes in it is known: it starts empty.</summary>
	void StartRain( TerrainMesh ground )
	{
		var points = new List<Vector3>();
		for ( int row = 0; row < ground.Rows; row++ )
			for ( int column = 0; column < ground.Columns; column++ )
				foreach ( var patch in ground.Patches( column, row ) ) points.AddRange( patch.Positions.Select( ToEngine ) );
		if ( points.Count == 0 ) return;
		var land = BBox.FromPoints( points );
		roofs = new MapRoofs( land.Mins.x, land.Mins.y, land.Size.x, land.Size.y, RoofSquare );
		roofPicture = Texture.Create( roofs.Width, roofs.Height, ImageFormat.R16F ).WithDynamicUsage().WithData( roofs.Halves() ).Finish();
		rain = new RainOnMap( roofPicture, new Vector4( roofs.X, roofs.Y, 1f / (roofs.Width * roofs.Cell), 1f / (roofs.Height * roofs.Cell) ) );
	}

	void FinishRain()
	{
		if ( roofs is null ) return;
		solid.Each( roofs.Add );
		// Awnings and the like, too
		shotsOnly.Each( roofs.Add );
		roofPicture.Update( roofs.Halves() );
		roofs = null;
	}

	PhysicsCollider AddCollider( GameObject world, string name, Collision collision, params string[] tags )
	{
		var description = collision.Create( $"{path}/{name}.vphys".ToLowerInvariant(), Surfaces() );
		if ( description is null ) return null;
		physics.Add( description );
		var go = new GameObject( false, name ) { Parent = world, NetworkMode = NetworkMode.Never };
		foreach ( var tag in tags ) go.Tags.Add( tag );
		var collider = go.AddComponent<PhysicsCollider>();
		collider.Static = true;
		collider.Physics = description;
		go.Enabled = true;
		return collider;
	}

	Model Keep( Mesh mesh, BBox bounds ) => Keep( Model.Builder.WithViewBounds( bounds ).AddMesh( mesh ) );

	Model Keep( ModelBuilder builder )
	{
		var model = builder.WithName( $"{path}/part{models.Count}.vmdl" ).Create();
		models.Add( model );
		return model;
	}

	// ---- Things ----

	/// <summary>A part of a model with everywhere it stands and what its material is made from.</summary>
	sealed class Look
	{
		public PropSurface Surface;
		public PackageInfo Package;
		public Vector4 Sway;
		public bool Distant, Shadow;
		public Piece Piece;
		public string Name;
	}

	/// <summary>Held here as well as by the engine, so that other pieces of the level find it.</summary>
	readonly HashSet<Material> held = new();

	Material MaterialOf( PropSurface surface, PackageInfo package, RainOnMap rain, Vector4 sway )
	{
		var material = host.GetMaterial( surface, package, Problems, rain, sway, scope );
		if ( scope is not null ) held.Add( material );
		return material;
	}

	async Task AddModels( GameObject parent, MapPlacements placements )
	{
		var looks = await Aside( () => Gather( placements ) );
		// The same material and shadow go together, in the order first met
		var groups = new Dictionary<(Material Material, bool Shadow), List<Piece>>();
		for ( int i = 0; i < looks.Count; i++ )
		{
			var look = looks[i];
			if ( pace is not null && i % AtOnce == 0 ) await ReadAhead( looks.Skip( i ).Take( AtOnce ).Select( l => (l.Surface, l.Package, l.Sway) ).ToList() );
			await Rest();
			var material = MaterialOf( look.Surface, look.Package, look.Distant ? null : rain, look.Sway );
			if ( look.Surface.Blend is PropBlend.Translucent or PropBlend.Additive )
			{
				AddSingle( parent, look.Piece, material, look.Name );
				continue;
			}
			if ( !groups.TryGetValue( (material, look.Shadow), out var group ) ) groups[(material, look.Shadow)] = group = new();
			group.Add( look.Piece );
		}
		foreach ( var (look, pieces) in groups ) await AddGroup( parent, look.Material, look.Shadow, pieces );
	}

	/// <summary>Reads every model and puts what is solid with the rest. Touches nothing of the engine's.</summary>
	List<Look> Gather( MapPlacements placements )
	{
		var looks = new List<Look>();
		foreach ( var target in placements.Decals.SelectMany( d => d.On ) ) underDecals[target.Model] = null;
		foreach ( var copies in placements.Models.GroupBy( m => (Model: m.Model.ToLowerInvariant(), Geom: m.Geom?.ToLowerInvariant(), m.Lit, m.Distant, m.Sway, m.Water) ) )
		{
			MapModel model;
			var first = copies.First();
			try
			{
				model = MapModel.Read( first.Model, first.Geom, first.Lit ? MapLook.On : MapLook.Off, host.Packages, FoxMount.ModelNames, solidAsItLooks: map.Filmed );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException )
			{
				Problems.Add( $"{first.Model}: {e.Message}" );
				continue;
			}
			placed += copies.Count();
			if ( underDecals.TryGetValue( first.Model, out var known ) && known is null ) underDecals[first.Model] = model;
			// Inches the top moves, how often a second, how high it is as it mostly stands, and how far off it is drawn
			Vector4 sway = default;
			if ( first.Sway is { } wind && model.Parts.Count > 0 )
			{
				float height = model.Max.Z * copies.Average( c => c.Scale.Z );
				// Pebbles lying flat: half of all the triangles, and not to be told from the ground far off
				float reach = wind.Reach == 0 && height < 5 ? 100 : wind.Reach;
				if ( wind.Metres > 0 || reach > 0 ) sway = new Vector4( wind.Metres * FmdlCoordinates.Scale, wind.Speed, MathF.Max( height, 4 ), reach * FmdlCoordinates.Scale );
			}

			if ( !first.Distant && first.Water <= 0 )
				foreach ( var copy in copies ) AddSolid( model, copy );

			foreach ( var part in model.Parts )
			{
				var piece = MakePiece( part.Batch );
				foreach ( var copy in copies ) piece.Places.Add( new Transform( ToEngine( copy.Position ), ToEngine( copy.Rotation ) ) { Scale = ToEngine( copy.Scale ) } );
				triangles += piece.Indices.Count / 3 * piece.Places.Count;
				var surface = part.Batch.Surface;
				if ( first.Water > 0 )
				{
					surface = surface.Copy();
					(surface.Water, surface.Blend) = (first.Water, PropBlend.Translucent);
				}
				looks.Add( new Look { Surface = surface, Package = model.Package, Sway = sway, Distant = first.Distant, Shadow = part.Shadow && !first.Distant && sway.w <= 0, Piece = piece, Name = System.IO.Path.GetFileNameWithoutExtension( first.Model ) } );
			}
		}
		return looks;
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
	async Task AddGroup( GameObject parent, Material material, bool shadow, List<Piece> pieces )
	{
		int most = AggregateRenderer.MaxFragments;
		foreach ( var (chunk, vertices, indices, starts, bounds, fragments) in await Aside( () => Compose( pieces, most ) ) )
		{
			await Rest();
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer<Vertex>( vertices.Count, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices );
			mesh.Bounds = bounds;
			// The mesh's own draw is the first copy
			mesh.SetVertexRange( 0, chunk[0].Piece.Vertices.Length );
			mesh.SetIndexRange( 0, chunk[0].Piece.Indices.Count );
			foreach ( var (piece, _) in chunk.Skip( 1 ) )
				mesh.AddSubMesh( material, starts[piece].Index, piece.Indices.Count, starts[piece].Vertex, piece.Vertices.Length );

			var go = new GameObject( false, $"Group {aggregates++}" ) { Parent = parent, NetworkMode = NetworkMode.Never };
			var renderer = go.AddComponent<AggregateRenderer>();
			renderer.Model = Keep( mesh, bounds );
			renderer.Fragments = fragments;
			renderer.RenderType = shadow ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
			go.Enabled = true;
		}
	}

	static List<((Piece Piece, Transform Place)[] Chunk, List<Vertex> Vertices, List<int> Indices, Dictionary<Piece, (int Vertex, int Index)> Starts, BBox Bounds, List<AggregateFragmentInfo> Fragments)> Compose( List<Piece> pieces, int most )
	{
		var result = new List<((Piece, Transform)[], List<Vertex>, List<int>, Dictionary<Piece, (int, int)>, BBox, List<AggregateFragmentInfo>)>();
		foreach ( var chunk in pieces.SelectMany( p => p.Places.Select( place => (Piece: p, Place: place) ) ).Chunk( most ) )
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
			result.Add( (chunk, vertices, indices, starts, bounds, chunk.Select( c => new AggregateFragmentInfo( c.Piece.Bounds ) { LocalTransform = c.Place } ).ToList()) );
		}
		return result;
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
			var go = new GameObject( false, name ) { Parent = parent, NetworkMode = NetworkMode.Never };
			go.WorldTransform = place;
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			go.Enabled = true;
			single++;
		}
	}

	void AddSolid( MapModel model, MapPlacement place )
	{
		var target = model.Stops switch { MapStops.People => fences, MapStops.Shots => shotsOnly, _ => solid };
		foreach ( var shape in model.Solid ) AddSolid( target, shape, shape.Points.Select( point => ToEngine( place.ToWorld( point ) ) ) );
	}

	void AddSolid( Collision target, GeomShape shape, IEnumerable<Vector3> corners )
	{
		var list = corners.ToList();
		if ( list.Count == 0 ) return;
		var (points, indices, kinds) = target.At( list[0] );
		uint first = (uint)points.Count;
		points.AddRange( list );
		foreach ( int index in shape.Indices ) indices.Add( first + (uint)index );
		foreach ( uint material in shape.Materials ) kinds.Add( material == 0 ? (byte)0 : SurfaceOf( material ) );
		target.Triangles += shape.Materials.Length;
	}

	// ---- Decals ----

	/// <summary>
	/// Decals and roads, each drawn after those it lies on: of one kind of look and one place in that order, all within
	/// <see cref="DecalSquare"/> are one mesh.
	/// </summary>
	async Task AddDecals( GameObject parent, Func<GroundTriangles> land, MapPlacements placements )
	{
		if ( placements.Decals.Count + placements.Roads.Count == 0 ) return;
		foreach ( var (look, cuts) in await Aside( () => CutDecals( land(), placements ) ) )
		{
			await ReadAhead( new[] { look.Color, look.Normal, look.Specular } );
			await Rest();
			var material = host.GetDecal( look.Color, look.Normal, look.Specular, Problems, rain, scope );
			foreach ( var (cut, vertices, bounds) in cuts )
			{
				await Rest();
				var mesh = new Mesh( material );
				mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
				mesh.CreateIndexBuffer( cut.Indices.Count, cut.Indices );
				mesh.Bounds = bounds;
				triangles += cut.Indices.Count / 3;
				decalMeshes++;
				var go = new GameObject( false, look.Name ) { Parent = parent, NetworkMode = NetworkMode.Never };
				var renderer = go.AddComponent<ModelRenderer>();
				renderer.Model = Keep( mesh, bounds );
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				go.Enabled = true;
			}
		}
	}

	static GroundTriangles Land( TerrainMesh ground )
	{
		var land = new GroundTriangles();
		for ( int row = 0; row < ground.Rows; row++ )
			for ( int column = 0; column < ground.Columns; column++ )
				foreach ( var patch in ground.Patches( column, row ) ) land.Add( patch );
		return land;
	}

	sealed class DecalTextures
	{
		public string Name;
		public FtexSource Color, Normal, Specular;
	}

	List<(DecalTextures Look, List<(MapDecalMesh Cut, Vertex[] Vertices, BBox Bounds)> Cuts)> CutDecals( GroundTriangles land, MapPlacements placements )
	{
		var names = new Dictionary<string, FtexSource>();
		FtexSource Find( string path )
		{
			if ( path is null ) return null;
			if ( names.TryGetValue( path, out var found ) ) return found;
			if ( host.Files.TryGet( path, out var location ) ) found = TextureLibrary.FromArchive( location );
			else if ( host.Packages.TryGet( path, out var packed ) ) found = TextureLibrary.FromPackage( packed );
			else Problems.Add( $"decal texture {path} not found" );
			return names[path] = found;
		}

		// Roads first: decals lie on them
		var meshes = new Dictionary<(bool Road, int Priority, MapDecalLook Look), Dictionary<(int, int), MapDecalMesh>>();
		MapDecalMesh At( bool road, int priority, MapDecalLook look, System.Numerics.Vector3 place )
		{
			if ( !meshes.TryGetValue( (road, priority, look), out var squares ) ) meshes[(road, priority, look)] = squares = new();
			var key = ((int)MathF.Floor( place.X / DecalSquare ), (int)MathF.Floor( place.Y / DecalSquare ));
			if ( !squares.TryGetValue( key, out var mesh ) ) squares[key] = mesh = new();
			return mesh;
		}
		foreach ( var road in placements.Roads ) At( true, road.Priority, road.Look, FmdlCoordinates.Position( road.Points[0] ) ).Add( road, land );
		foreach ( var decal in placements.Decals )
		{
			var mesh = At( false, decal.Priority, decal.Look, FmdlCoordinates.Position( decal.Position ) );
			if ( decal.OnGround ) mesh.Add( decal, land.Near( decal ) );
			foreach ( var target in decal.On )
				if ( underDecals.TryGetValue( target.Model, out var model ) && model is not null ) mesh.Add( decal, GroundTriangles.Of( model, target ) );
		}
		underDecals.Clear();
		decals = placements.Roads.Count + placements.Decals.Count;

		var result = new List<(DecalTextures, List<(MapDecalMesh, Vertex[], BBox)>)>();
		foreach ( var (key, squares) in meshes.OrderBy( m => m.Key.Road ? 0 : 1 ).ThenBy( m => m.Key.Priority ) )
		{
			if ( squares.Values.All( m => m.Indices.Count == 0 ) ) continue;
			var look = new DecalTextures { Name = key.Look.Name, Color = Find( key.Look.Color ), Normal = Find( key.Look.Normal ), Specular = Find( key.Look.Specular ) };
			var cuts = new List<(MapDecalMesh, Vertex[], BBox)>();
			result.Add( (look, cuts) );
			foreach ( var cut in squares.Values )
			{
				if ( cut.Indices.Count == 0 ) continue;
				var vertices = new Vertex[cut.Positions.Count];
				for ( int i = 0; i < vertices.Length; i++ )
					vertices[i] = new Vertex
					{
						Position = ToEngine( cut.Positions[i] ), Normal = ToEngine( cut.Normals[i] ), Tangent = new Vector4( cut.Tangents[i].X, cut.Tangents[i].Y, cut.Tangents[i].Z, cut.Tangents[i].W ),
						Uv = new Vector2( cut.Uvs[i].X, cut.Uvs[i].Y ), Uv2 = new Vector2( cut.Alphas[i], 0 ),
					};
				cuts.Add( (cut, vertices, BBox.FromPoints( vertices.Select( v => v.Position ) )) );
			}
		}
		return result;
	}

	/// <summary>Inches across the squares decals are gathered by.</summary>
	const float DecalSquare = 48 * FmdlCoordinates.Scale;

	// ---- What breaks ----

	/// <summary>A kind of fixture, built: a model with and one without a shadow for each look, its collision and its pieces.</summary>
	sealed class FixtureParts
	{
		public MapFixtureModel Source;
		public readonly Model[] Shadowed = new Model[3], Clear = new Model[3];
		public PhysicsGroupDescription Solid, Wreck;
		public readonly List<Model> Pieces = new();

		/// <summary>For what turns: each part's looks.</summary>
		public readonly List<(Model[] Shadowed, Model[] Clear)> Joints = new();
	}

	/// <summary>Reads every kind of fixture once.</summary>
	Dictionary<MapFixtureKind, MapFixtureModel> ReadFixtures( MapPlacements placements )
	{
		var sources = new Dictionary<MapFixtureKind, MapFixtureModel>();
		foreach ( var fixture in placements.Fixtures )
		{
			if ( sources.ContainsKey( fixture.Kind ) ) continue;
			sources[fixture.Kind] = null;
			try
			{
				sources[fixture.Kind] = MapFixtureModel.Read( fixture.Kind, host.Packages, FoxMount.ModelNames );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException ) { Problems.Add( $"{fixture.Model}: {e.Message}" ); }
		}
		return sources;
	}

	async Task AddFixtures( GameObject parent, MapPlacements placements )
	{
		if ( placements.Fixtures.Count == 0 ) return;
		var sources = await Aside( () => ReadFixtures( placements ) );
		var kinds = new Dictionary<MapFixtureKind, FixtureParts>();
		var byName = new Dictionary<string, MgsvMapFixture>();
		var doors = new Dictionary<MapFixture, MgsvMapDoor>();
		for ( int i = 0; i < placements.Fixtures.Count; i++ )
		{
			var fixture = placements.Fixtures[i];
			if ( !kinds.TryGetValue( fixture.Kind, out var parts ) )
			{
				if ( sources[fixture.Kind] is { } source ) parts = await BuildFixture( source, kinds.Count );
				kinds[fixture.Kind] = parts;
			}
			if ( parts is null ) continue;
			await Rest();
			if ( fixture.Door is not null )
			{
				Doors.Add( doors[fixture] = AddDoor( parent, fixture, parts, FirstFixture + i ) );
				continue;
			}
			var component = AddFixture( parent, fixture, parts, FirstFixture + i );
			fixtures.Add( (component, fixture) );
			if ( fixture.Name is not null ) byName.TryAdd( fixture.Name, component );
		}

		foreach ( var (component, fixture) in fixtures )
		{
			foreach ( var name in fixture.Switches ) if ( byName.TryGetValue( name, out var lamp ) ) component.Switches.Add( lamp );
			if ( fixture.Opens is not null && doors.TryGetValue( fixture.Opens, out var gate ) ) component.Opens = gate;
			// What stands more than a metre up on something that falls apart
			if ( fixture.Kind.Fragments )
				component.Carries = fixtures.Select( f => f.Component ).Where( other => other != component && component.WorldTransform.PointToLocal( other.WorldPosition ) is var at
					&& at.z > component.Bounds.Mins.z + 60 && component.Bounds.Grow( 10 ).Contains( at ) ).ToList();
		}
	}

	async Task<FixtureParts> BuildFixture( MapFixtureModel source, int number )
	{
		var parts = new FixtureParts { Source = source };
		for ( int look = 0; look < 3; look++ )
		{
			if ( source.Looks[look] is not { } models ) continue;
			var all = models.SelectMany( m => m.Parts.Select( p => (p.Batch, m.Package, Shadow: p.Shadow && p.Batch.Surface.Blend is not (PropBlend.Translucent or PropBlend.Additive)) ) ).ToList();
			parts.Shadowed[look] = await LookModel( all.Where( p => p.Shadow ).Select( p => (p.Batch, p.Package) ) );
			parts.Clear[look] = await LookModel( all.Where( p => !p.Shadow ).Select( p => (p.Batch, p.Package) ) );
		}
		parts.Solid = FixtureSolid( source.Solid, $"{path}/fixture{number}.vphys" );
		if ( !Stays( source ) ) parts.Wreck = FixtureSolid( source.BrokenSolid, $"{path}/fixture{number}_broken.vphys" );
		foreach ( var piece in source.Pieces )
		{
			var builder = await LookBuilder( piece.Look.Batches.Select( b => (Batch: b, source.Package) ) );
			builder.WithSurface( "wood" ).WithMass( piece.Mass );
			if ( SafeHulls.Accepted( piece.Hull.Select( ToEngine ).ToList(), out _ ) is { } hull ) builder.AddCollisionHull( hull );
			parts.Pieces.Add( Keep( builder ) );
		}
		foreach ( var joint in source.Joints )
		{
			var (shadowed, clear) = (new Model[3], new Model[3]);
			for ( int look = 0; look < 3; look++ )
			{
				var all = joint.Looks[look].Select( p => (Part: (p.Batch, source.Package), Shadow: p.Shadow && p.Batch.Surface.Blend is not (PropBlend.Translucent or PropBlend.Additive)) ).ToList();
				shadowed[look] = await LookModel( all.Where( p => p.Shadow ).Select( p => p.Part ) );
				clear[look] = await LookModel( all.Where( p => !p.Shadow ).Select( p => p.Part ) );
			}
			parts.Joints.Add( (shadowed, clear) );
		}
		return parts;
	}

	/// <summary>Broken, it is as solid as before.</summary>
	static bool Stays( MapFixtureModel source ) => source.BrokenSolid.Count > 0 && source.BrokenSolid.SequenceEqual( source.Solid );

	async Task<Model> LookModel( IEnumerable<(PropBatch Batch, PackageInfo Package)> batches ) => await LookBuilder( batches ) is { } builder ? Keep( builder ) : null;

	async Task<ModelBuilder> LookBuilder( IEnumerable<(PropBatch Batch, PackageInfo Package)> batches )
	{
		ModelBuilder builder = null;
		BBox bounds = default;
		var all = batches.ToList();
		if ( pace is not null ) await ReadAhead( all.Select( b => (b.Batch.Surface, b.Package, default( Vector4 )) ).ToList() );
		foreach ( var (batch, package) in all )
		{
			await Rest();
			var piece = MakePiece( batch );
			var mesh = new Mesh( MaterialOf( batch.Surface, package, rain, default ) );
			mesh.CreateVertexBuffer<Vertex>( piece.Vertices.Length, piece.Vertices );
			mesh.CreateIndexBuffer( piece.Indices.Count, piece.Indices );
			mesh.Bounds = piece.Bounds;
			bounds = builder is null ? piece.Bounds : bounds.AddBBox( piece.Bounds );
			builder ??= Model.Builder;
			builder.AddMesh( mesh );
		}
		return builder?.WithViewBounds( bounds );
	}

	PhysicsGroupDescription FixtureSolid( List<GeomShape> shapes, string name )
	{
		var solid = new Collision();
		foreach ( var shape in shapes )
		{
			var (points, indices, kinds) = solid.At( Vector3.Zero );
			uint first = (uint)points.Count;
			foreach ( var point in shape.Points ) points.Add( ToEngine( point ) );
			foreach ( int index in shape.Indices ) indices.Add( first + (uint)index );
			foreach ( uint material in shape.Materials ) kinds.Add( material == 0 ? (byte)0 : SurfaceOf( material ) );
		}
		var description = solid.Create( name.ToLowerInvariant(), Surfaces() );
		if ( description is not null ) physics.Add( description );
		return description;
	}

	/// <summary>Its object, still off. The same id on every machine: a player's shots tell the host by it what they hit.</summary>
	GameObject Stand( GameObject parent, MapFixture fixture, int index )
	{
		var go = MapScene.WithId( parent, fixture.Name?.Split( '|' )[0] ?? "Fixture", $"{ids ?? path}/fixture/{index}".ToGuid() );
		go.WorldTransform = new Transform( ToEngine( fixture.Position ), ToEngine( fixture.Rotation ) ) { Scale = ToEngine( fixture.Scale ) };
		return go;
	}

	/// <summary>A door: one box for its leaf, as it moves.</summary>
	MgsvMapDoor AddDoor( GameObject parent, MapFixture fixture, FixtureParts parts, int index )
	{
		var source = parts.Source;
		var go = Stand( parent, fixture, index );
		if ( source.Stops == MapStops.People ) go.Tags.Add( "playerclip" );
		// Paths lead through doors people can open, but round the gate
		if ( !fixture.Door.Remote ) go.Tags.Add( "nonav" );
		AddLook( go, parts.Shadowed, false, ModelRenderer.ShadowRenderType.On );
		AddLook( go, parts.Clear, false, ModelRenderer.ShadowRenderType.Off );

		var solid = go.AddComponent<BoxCollider>();
		var leaf = BBox.FromPoints( source.Solid.SelectMany( s => s.Points ).Select( ToEngine ) );
		solid.Center = leaf.Center;
		solid.Scale = Vector3.Max( leaf.Size, 1.5f );
		solid.Surface = SurfaceNamed( surfaces[source.Solid.SelectMany( s => s.Materials ).Where( m => m != 0 ).Select( SurfaceOf ).FirstOrDefault()] );

		var door = go.AddComponent<MgsvMapDoor>();
		door.Index = index;
		door.Slides = fixture.Door.Slides;
		door.Seconds = MathF.Max( fixture.Door.Seconds, 0.4f );
		door.Locked = fixture.Door.Locked;
		door.Pickable = fixture.Door.Pickable;
		door.Remote = fixture.Door.Remote;
		door.Leaf = leaf;
		door.Solid = solid;
		door.Sound = fixture.Door.Sound;
		doorCount++;
		triangles += source.Looks[0].Sum( l => l.TriangleCount );
		go.Enabled = true;
		return door;
	}

	MgsvMapFixture AddFixture( GameObject parent, MapFixture fixture, FixtureParts parts, int index )
	{
		var source = parts.Source;
		var go = Stand( parent, fixture, index );
		if ( source.Stops == MapStops.Shots ) go.Tags.Add( "noclip", "nonav" );
		else if ( source.Stops == MapStops.People ) go.Tags.Add( "playerclip" );

		var component = go.AddComponent<MgsvMapFixture>();
		component.Index = index;
		component.Lit = fixture.Lit;
		component.Off = parts.Shadowed[0];
		component.OffGlass = parts.Clear[0];
		component.On = parts.Shadowed[1];
		component.OnGlass = parts.Clear[1];
		component.Wreck = parts.Shadowed[2];
		component.WreckGlass = parts.Clear[2];
		bool on = fixture.Lit && source.Looks[1] is not null;
		if ( parts.Joints.Count > 0 && fixture.Searchlight is { } beam ) AddSearchlight( go, component, parts, beam );
		else
		{
			component.Body = AddLook( go, parts.Shadowed, on, ModelRenderer.ShadowRenderType.On );
			component.Glass = AddLook( go, parts.Clear, on, ModelRenderer.ShadowRenderType.Off );
		}
		component.Solid = AddSolid( go, parts.Solid, true );
		component.WreckSolid = AddSolid( go, parts.Wreck, false );
		component.KeepsSolid = Stays( source );

		component.Bounds = new BBox( ToEngine( source.Min ), ToEngine( source.Max ) );
		component.Switches = new();
		if ( fixture.Kind.Breaks )
		{
			component.Life = fixture.Life;
			component.ExplosionsOnly = fixture.ExplosionsOnly;
			component.Vehicles = fixture.Vehicles;
			component.BlastDamage = fixture.Blast.Damage;
			component.BlastMetres = fixture.Blast.Metres;
			component.Effect = fixture.Kind.Effect;
			component.Smoke = fixture.Kind.Smoke;
			component.EffectPoints = source.EffectPoints.Select( ToEngine ).ToList();
			component.Pieces = parts.Pieces;
			component.PiecePlaces = source.Pieces.Select( p => new Transform( ToEngine( p.Position ), ToEngine( p.Rotation ) ) ).ToList();
		}
		triangles += source.Looks[on ? 1 : 0].Sum( l => l.TriangleCount );
		go.Enabled = true;
		return component;
	}

	/// <summary>A searchlight: its foot, its fork turning on that, its head tilting in the fork, and the light in the head.</summary>
	void AddSearchlight( GameObject go, MgsvMapFixture fixture, FixtureParts parts, MapSearchlight beam )
	{
		var searchlight = go.AddComponent<MgsvMapSearchlight>();
		var parent = go;
		var at = Vector3.Zero;
		for ( int i = 0; i < parts.Joints.Count; i++ )
		{
			var place = ToEngine( parts.Source.Joints[i].Position );
			var turning = MapScene.Child( parent, i switch { 0 => "Foot", 1 => "Fork", _ => "Head" } );
			turning.LocalTransform = new Transform( place - at );
			var part = turning.AddComponent<MgsvMapPart>();
			var (shadowed, clear) = parts.Joints[i];
			part.Shadowed = shadowed.ToList();
			part.Clear = clear.ToList();
			part.Body = AddLook( turning, shadowed, false, ModelRenderer.ShadowRenderType.On );
			part.Glass = AddLook( turning, clear, false, ModelRenderer.ShadowRenderType.Off );
			fixture.Parts.Add( part );
			if ( i == 1 ) searchlight.Fork = turning;
			else if ( i == 2 ) searchlight.Head = turning;
			parent = turning;
			at = place;
		}

		var lamp = new GameObject( searchlight.Head, false, "Light" ) { NetworkMode = NetworkMode.Never };
		lamp.LocalTransform = new Transform( ToEngine( parts.Source.Front ) );
		var light = lamp.AddComponent<SpotLight>();
		// The game's own effect has it as a light of 20 degrees and 30,000 lumens reaching 80 m; the rest as for the level's lamps
		const float falloff = 10f;
		light.Radius = 80f * FmdlCoordinates.Scale;
		light.Attenuation = falloff;
		light.ConeOuter = 10f;
		light.ConeInner = 6f;
		light.LightColor = new Color( 1f, 1f, 0.55f );
		light.Intensity = 30000f / (4f * MathF.PI) / MathF.PI * MathF.Max( map.Lighting.LampExposure, 0.05f ) * falloff / 6.4516f;
		light.Shadows = true;
		light.FogMode = Light.FogInfluence.Disabled;
		searchlight.Lamp = lamp;
		searchlight.Fixture = fixture;
		searchlight.Yaw = beam.Yaw;
		searchlight.Up = beam.Up;
		searchlight.Down = beam.Down;
		searchlight.SureMetres = beam.SureRange;
		searchlight.SureAngle = beam.SureAngle;
		searchlight.DimMetres = beam.DimRange;
		searchlight.DimAngle = beam.DimAngle;
		searchlight.BehindMetres = beam.Behind;
	}

	static ModelRenderer AddLook( GameObject go, Model[] looks, bool on, ModelRenderer.ShadowRenderType shadow )
	{
		if ( looks.All( l => l is null ) ) return null;
		var renderer = go.AddComponent<ModelRenderer>( false );
		renderer.Model = looks[on ? 1 : 0] ?? looks.First( l => l is not null );
		renderer.RenderType = shadow;
		renderer.Enabled = looks[on ? 1 : 0] is not null;
		return renderer;
	}

	static PhysicsCollider AddSolid( GameObject go, PhysicsGroupDescription description, bool enabled )
	{
		if ( description is null ) return null;
		var collider = go.AddComponent<PhysicsCollider>( false );
		collider.Static = true;
		collider.Physics = description;
		collider.Enabled = enabled;
		return collider;
	}

	/// <summary>Ties the lamps to the lights they make, once those stand under <paramref name="lights"/>.</summary>
	public void LinkLights( GameObject lights )
	{
		var byName = new Dictionary<string, GameObject>();
		foreach ( var light in lights.Children ) byName.TryAdd( light.Name, light );
		foreach ( var (component, fixture) in fixtures )
			for ( int i = 0; i < fixture.Lights.Count; i++ )
				if ( byName.TryGetValue( fixture.Lights[i], out var light ) )
				{
					component.Lights.Add( light );
					component.LightShares.Add( fixture.LightShares[i] );
				}
	}

	// ---- Ground ----

	void AddGround( GameObject parent, TerrainMesh ground, MapPlacements placements )
	{
		var looks = new Dictionary<string, Material>();
		bool any = false;
		for ( int row = 0; row < ground.Rows; row++ )
			for ( int column = 0; column < ground.Columns; column++ )
				foreach ( var patch in ground.Patches( column, row ) )
				{
					var key = string.Join( ",", patch.Materials );
					if ( !looks.TryGetValue( key, out var look ) ) looks[key] = look = GroundLook( patch.Materials.Select( id => GroundTextures( placements, id ) ).ToList(), rain );
					AddPatch( parent, patch, look, $"Ground {column} {row}" );
					var box = BBox.FromPoints( patch.Positions.Select( ToEngine ) );
					Bounds = any ? Bounds.AddBBox( box ) : box;
					any = true;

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

	void AddPatch( GameObject parent, TerrainPatch patch, Material look, string name ) => AddPatch( parent, patch, GroundVertices( patch ), look, name );

	static GroundVertex[] GroundVertices( TerrainPatch patch )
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
		return vertices;
	}

	ModelRenderer AddPatch( GameObject parent, TerrainPatch patch, GroundVertex[] vertices, Material look, string name )
	{
		var bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
		var mesh = new Mesh( look );
		mesh.CreateVertexBuffer<GroundVertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( patch.Indices.Length, patch.Indices );
		mesh.Bounds = bounds;
		triangles += patch.Indices.Length / 3;
		var go = new GameObject( false, name ) { Parent = parent, NetworkMode = NetworkMode.Never };
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = Keep( mesh, bounds );
		go.Enabled = true;
		return renderer;
	}

	FtexSource[] GroundTextures( MapPlacements placements, byte id )
	{
		if ( id < placements.GroundMaterials.Length && placements.GroundMaterials[id] is not null ) return MapCatalog.GroundTextures( map, placements, id, host.Files );
		Problems.Add( $"ground material {id} isn't in the level's list" );
		return new FtexSource[3];
	}

	/// <summary>A picture of the land from above and what it covers: its corner's x and y in inches, then 1 / its size. Everywhere: seen from near too.</summary>
	internal sealed record FarPicture( Texture Texture, Vector4 Area, bool Everywhere = false );

	/// <summary>Inches from where to where the picture takes over from the ground's own materials; the game's 230 and 256 m, but softer.</summary>
	const float FarFrom = 150 * FmdlCoordinates.Scale, FarTo = 256 * FmdlCoordinates.Scale;

	static int groundLooks;

	/// <summary>Colour, normal and specular map of up to eight ground materials in one material.</summary>
	Material GroundLook( List<FtexSource[]> layers, RainOnMap rain = null, FarPicture far = null )
	{
		var material = Material.Create( $"foxengine/{host.Ident}/ground/{map.Id}{groundLooks++}", "shaders/fox_ground.shader" );
		for ( int i = 0; i < TerrainPatch.MostMaterials; i++ )
		{
			var layer = i < layers.Count ? layers[i] : null;
			material.Set( $"g_tColor{i}", Load( layer?[0] ) ?? PropMaterials.Flat( "grey", new Color32( 128, 128, 128, 255 ) ) );
			material.Set( $"g_tNormal{i}", Load( layer?[1] ) ?? PropMaterials.Flat( "normal", new Color32( 128, 128, 128, 128 ) ) );
			material.Set( $"g_tSpecular{i}", Load( layer?[2] ) ?? PropMaterials.Flat( "ground", new Color32( 64, 230, 0, 255 ) ) );
		}
		material.Set( "g_bHasFar", far is not null );
		material.Set( "g_tFar", far?.Texture ?? Texture.White );
		material.Set( "g_vFarArea", far?.Area ?? default );
		material.Set( "g_vFarFade", far is { Everywhere: true } ? new Vector4( -2, -1, 0, 0 ) : new Vector4( FarFrom, FarTo, 0, 0 ) );
		if ( rain is null ) material.Set( "g_bWet", false );
		else rain.Set( material );
		return material;
	}

	Texture Load( FtexSource source )
	{
		if ( source is null ) return null;
		// A square of a sheet is no file of the game's, so nothing has it by name
		if ( source.Square >= 0 )
		{
			if ( squares.TryGetValue( source.Key, out var square ) ) return square;
			return squares[source.Key] = host.CreateTexture( source );
		}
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
		surfaces.Add( name );
		return surfaceIndex[name] = (byte)(surfaces.Count - 1);
	}

	static Surface SurfaceNamed( string name ) => Surface.FindByName( name ) ?? Surface.FindByName( "default" );

	List<Surface> Surfaces() => surfaces.Select( SurfaceNamed ).ToList();

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
	static Rotation ToEngine( System.Numerics.Quaternion q ) => new( q.X, q.Y, q.Z, q.W );
}
