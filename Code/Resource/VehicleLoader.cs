using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A Phantom Pain vehicle's body (stage 6) as one skinned model, from its .parts' model (<see cref="VehicleCatalog"/>),
/// built as the characters are (<see cref="CharacterBuilder"/>: every visible mesh skinned to the model's bones), its
/// bones under the names the vehicle's files give them (the wheels' SKL_110_WHEELLF and so on, which
/// <see cref="Npc.MgsvVehicleDrive"/> moves), every connection point of its .fcnp an attachment in model space (seats
/// CNP_ppos_*, lights, exhaust, damage smoke). It collides as the game's .ph boxes (the body; the wheels hold it up),
/// metal, with the game's mass, and bullets hit its exact surface (a trace mesh).
/// </summary>
internal sealed class VehicleLoader( VehicleDef def ) : ResourceLoader<FoxMount>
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

	/// <summary>The steering wheel's bone.</summary>
	public const string HandleBone = "SKL_001_HANDLE";

	/// <summary>The model's resource path for a vehicle (no extension).</summary>
	public static string ResourcePathOf( VehicleDef def ) => $"vehicles/{def.Code}/{def.Id}";

	/// <summary>What the prefab needs of a built body: bone places, connection points and which wheel bone is which (s&amp;box units, model space).</summary>
	internal sealed class Rig
	{
		public readonly Dictionary<string, Vector3> Bones = new( StringComparer.OrdinalIgnoreCase );
		public readonly Dictionary<string, global::Transform> Points = new( StringComparer.OrdinalIgnoreCase );
		/// <summary>Each connection point's bone and its place from that bone's bind place (bones' bind turns are none).</summary>
		public readonly Dictionary<string, (string Bone, Vector3 Offset)> PointBones = new( StringComparer.OrdinalIgnoreCase );
		/// <summary>The bones parents first: name, parent (null at the root), bind place.</summary>
		public readonly List<(string Name, string Parent, Vector3 Bind)> Order = new();
		public float GroundOffset;
		/// <summary>A walker's baked loops: how fast each one's feet cross the ground (s&amp;box units a second), by name.</summary>
		public readonly Dictionary<string, float> ClipSpeeds = new( StringComparer.OrdinalIgnoreCase );
		/// <summary>A walker's baked loops: their length (seconds) and the sounds their motion events post (seconds in, the anim event or Wwise event).</summary>
		public readonly Dictionary<string, float> ClipLengths = new( StringComparer.OrdinalIgnoreCase );
		public readonly Dictionary<string, List<(float At, string AnimEvent, uint Event)>> ClipSounds = new( StringComparer.OrdinalIgnoreCase );
		/// <summary>
		/// What it collides as, model space: the game's .ph boxes, or boxes round what it's built of. The prefabs make these
		/// BoxColliders (as the UAV's hull is): a skinned model's own collision doesn't hold on its rigidbody.
		/// </summary>
		public readonly List<(Vector3 Centre, Vector3 Extents, Rotation Turn)> Boxes = new();
		/// <summary>
		/// Its shape as convex hulls, one per loose piece of the body (hollow ones halved: <see cref="PieceHulls"/>), and its
		/// exact surface for bullets: what <see cref="VehicleCollisionLoader"/> makes its bone-less collision model of.
		/// </summary>
		public readonly List<List<Vector3>> Hulls = new();
		public List<Vector3> TracePoints = new();
		public List<int> TraceIndices = new();
	}

	static readonly Dictionary<string, Rig> rigs = new( StringComparer.OrdinalIgnoreCase );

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

	/// <summary>"vehicle.ag" below a walker or the D-Horse: its animation graph (<see cref="VehicleGraphLoader"/>).</summary>
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Model;
		if ( def.GameRig is null && def.MotionSet is null || !name.Equals( VehicleGraphLoader.ChildName, StringComparison.OrdinalIgnoreCase ) ) return null;
		type = ResourceType.AnimationGraph;
		Func<string, bool> once = def.Code == "hrs" ? HorseRoles.IsOnce : _ => false;
		return new VehicleGraphLoader( Path, once ) { Flags = ResourceFlags.DeveloperOnly };
	}

	protected override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var builder = Model.Builder.WithName( Path );
		CharacterGeometry geometry;
		var recipe = new CharacterRecipe { Id = Path, Title = def.Id, Group = "Vehicles", Source = def.PartsFile };
		recipe.Models.Add( def.ModelFile );
		try
		{
			geometry = CharacterLoader.Builders.For( Host ).Build( recipe );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: couldn't build vehicle {def.Id}; loaded empty" );
			return builder.Create();
		}
		foreach ( var problem in geometry.Problems.Distinct().Take( 8 ) ) Log.Warning( $"{Host.LogName}: vehicle {def.Id}: {problem}" );
		if ( geometry.IsEmpty ) return builder.Create();

		// The points' parents and the files' bone names, by hash (the model keeps hashes only)
		ConnectPointFile points = null;
		if ( def.ConnectFile is not null && ReadGameFile( def.ConnectFile ) is { } cnp )
		{
			try { points = ConnectPointFile.Read( cnp ); }
			catch ( Exception e ) when ( e is System.IO.InvalidDataException ) { Log.Warning( $"{Host.LogName}: vehicle {def.Id}: {def.ConnectFile}: {e.Message}" ); }
		}
		var candidates = VehicleCatalog.BoneNames( def ).Append( HandleBone ).Concat( points?.Points.Select( p => p.Parent ) ?? Enumerable.Empty<string>() )
			.Where( n => !string.IsNullOrEmpty( n ) ).Distinct().ToList();
		var byHash = new Dictionary<ulong, string>();
		foreach ( var name in candidates ) byHash[FmdlNames.Hash( name ) & 0xFFFFFFFFFFFFUL] = name;
		// The wheels' bind places (the .veh names only the bones)
		foreach ( var wheel in def.Wheels )
		{
			ulong hash = FmdlNames.Hash( wheel.Bone ) & 0xFFFFFFFFFFFFUL;
			var bone = geometry.Bones.FirstOrDefault( x => ( x.NameHash & 0xFFFFFFFFFFFFUL ) == hash );
			if ( bone is not null ) wheel.Position = bone.FoxPosition;
		}

		// Bones, named from the files where they can be
		var rig = new Rig { GroundOffset = geometry.GroundOffset };
		var map = new int[geometry.Bones.Count];
		var names = new string[geometry.Bones.Count];
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( int b = 0; b < geometry.Bones.Count; b++ )
		{
			var bone = geometry.Bones[b];
			string name = byHash.TryGetValue( bone.NameHash & 0xFFFFFFFFFFFFUL, out var known ) ? known : bone.Name;
			if ( !used.Add( name ) ) { name = $"{name}_{b}"; used.Add( name ); }
			names[b] = name;
			var at = ToEngine( bone.Position );
			rig.Bones[name] = at;
			builder.AddBone( name, at, Rotation.Identity, bone.Parent >= 0 ? names[bone.Parent] : null );
			rig.Order.Add( (name, bone.Parent >= 0 ? names[bone.Parent] : null, at) );
			map[b] = b;
		}
		int count = geometry.Bones.Count;

		var problems = new List<string>();
		var bounds = new BBox( ToEngine( geometry.Min ), ToEngine( geometry.Max ) );
		// A walker or D-Horse: its rig's clips (MotionCatalog), baked in place; it moves itself at each one's pace
		List<AnimationClip> clips = null;
		if ( def.GameRig is not null )
		{
			recipe.Rig = def.GameRig;
			try
			{
				clips = def.MotionSet is { } setName ? Host.Motions.ClipsFor( MotionCatalog.Find( setName ), geometry, problems )
					: Host.Motions.ClipsFor( recipe, geometry, problems );
			}
			catch ( Exception e ) { Log.Warning( e, $"{Host.LogName}: vehicle {def.Id}: couldn't decode its animations" ); }
			if ( clips is { Count: > 0 } )
			{
				bounds = AnimationBaker.Bounds( geometry, clips, bounds );
				foreach ( var clip in clips )
				{
					rig.ClipSpeeds[clip.Name] = MotionLibrary.GroundSpeed( geometry, clip, out _ ) * Npc.SoldierSettings.Metre;
					rig.ClipLengths[clip.Name] = clip.Duration;
					rig.ClipSounds[clip.Name] = clip.Sounds.Select( x => (x.Frame / 60f, x.AnimEvent, x.WwiseEvent) ).ToList();
				}
			}
		}
		var meshMaterials = new Material[geometry.Batches.Count];
		var kept = def.KeepUnder is not null ? PieceHulls.Kept( def, geometry ) : null;
		var solidPoints = geometry.SolidPoints;
		var solidIndices = geometry.SolidIndices;
		if ( kept is not null ) (solidPoints, solidIndices) = (new(), new());
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			if ( !batch.DrawnByDefault ) continue;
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
				(vertices[i].Bones, vertices[i].Weights) = Pack( batch, i, map );
			}
			var indices = kept is not null ? Kept( batch, kept ) : def.Keep.Count > 0 ? Kept( batch, geometry, def.Keep ) : source.Indices;
			if ( indices.Count == 0 ) continue;
			if ( kept is not null )
			{
				int first = solidPoints.Count;
				solidPoints.AddRange( source.Positions );
				foreach ( int index in indices ) solidIndices.Add( first + index );
			}
			meshMaterials[b] = Host.GetMaterial( source.Surface, batch.Package, problems );
			var mesh = new Mesh( meshMaterials[b] );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices );
			// The wheels drop and turn: a little room all round
			mesh.Bounds = bounds.Grow( 24f );
			builder.AddMesh( mesh );
		}

		// Connection points as attachments, in model space (their parent bone's bind place, Fox's offset and turn)
		if ( points is not null )
		{
			foreach ( var point in points.Points )
			{
				var parentAt = point.Parent is not null && rig.Bones.TryGetValue( point.Parent, out var p ) ? p : new Vector3( 0, 0, geometry.GroundOffset );
				var at = parentAt + ToEngine( FmdlCoordinates.Position( point.Translation ) );
				var q = point.Rotation;
				var axis = FmdlCoordinates.Direction( new System.Numerics.Vector3( q.X, q.Y, q.Z ) );
				var turn = new Rotation( axis.X, axis.Y, axis.Z, q.W );
				var place = new global::Transform( at, turn );
				rig.Points[point.Name] = place;
				string onBone = point.Parent is not null && rig.Bones.ContainsKey( point.Parent ) ? point.Parent : rig.Order.Count > 0 ? rig.Order[0].Name : null;
				if ( onBone is not null ) rig.PointBones[point.Name] = (onBone, place.Position - rig.Bones[onBone]);
				builder.AddAttachment( point.Name, place.Position, place.Rotation, null );
			}
		}

		int baked = clips is { Count: > 0 } ? AnimationBaker.Add( builder, geometry, clips, problems, CharacterPose.RootMotion.InPlace ) : 0;
		// Its footfalls and the like, posted by the clips' motion events (CreatureSounds)
		if ( baked > 0 ) CreatureSoundLoader.Remember( Path, clips );
		// ... and its animation graph, from the same clips (VehicleGraphLoader)
		if ( baked > 0 ) VehicleGraphLoader.Remember( Path, geometry, clips, names );

		// Collision: the game's boxes, its mass; bullets on the exact surface
		builder.WithSurface( "metal" );
		builder.WithMass( def.Mass > 0 ? def.Mass : 1000f );
		var lift = new Vector3( 0, 0, geometry.GroundOffset );
		foreach ( var box in def.Boxes )
		{
			var centre = ToEngine( FmdlCoordinates.Position( box.Centre ) ) + lift;
			var size = ToEngine( FmdlCoordinates.Position( box.Size ) );
			var axis = FmdlCoordinates.Direction( new System.Numerics.Vector3( box.Rotation.X, box.Rotation.Y, box.Rotation.Z ) );
			var extents = new Vector3( MathF.Abs( size.x ), MathF.Abs( size.y ), MathF.Abs( size.z ) ) * 0.5f;
			var turn = new Rotation( axis.X, axis.Y, axis.Z, box.Rotation.W );
			builder.AddCollisionBox( extents, centre, turn );
			rig.Boxes.Add( (centre, extents, turn) );
		}
		if ( def.Rotors.Count > 0 ) RotorlessHulls( builder, geometry, names, def.Rotors, rig );
		// A walker or horse stands on its legs (MgsvWalker, MgsvHorse hold it up): it collides as what is above its knees
		else if ( def.GameRig is not null && geometry.SolidPoints.Count >= 4 )
		{
			float knees = geometry.Min.Z + ( geometry.Max.Z - geometry.Min.Z ) * 0.45f;
			var upper = geometry.SolidPoints.Where( p => p.Z >= knees ).ToList();
			if ( upper.Count >= 8 && ConvexHull.Build( upper ) is { Points.Count: >= 4 } body ) builder.AddCollisionHull( body.Points.Select( ToEngine ).ToList() );
			if ( upper.Count >= 8 ) rig.Boxes.Add( Around( upper.Select( ToEngine ), 0.9f ) );
		}
		else if ( def.Boxes.Count == 0 && geometry.SolidPoints.Count >= 4 && ConvexHull.Build( geometry.SolidPoints ) is { Points.Count: >= 4 } hull )
		{
			builder.AddCollisionHull( hull.Points.Select( ToEngine ).ToList() );
			rig.Boxes.Add( Around( geometry.SolidPoints.Select( ToEngine ), 1f ) );
		}
		if ( solidIndices.Count > 0 ) builder.AddTraceMesh( solidPoints.Select( ToEngine ).ToList(), solidIndices );
		// Wheeled and tracked bodies, helicopters and fitted turrets: their pieces' hulls, for the collision model
		if ( def.GameRig is null )
		{
			try
			{
				foreach ( var piece in PieceHulls.ForVehicle( def, geometry ) ) rig.Hulls.Add( piece.Select( ToEngine ).ToList() );
			}
			catch ( Exception e ) { Log.Warning( e, $"{Host.LogName}: vehicle {def.Id}: couldn't cut its collision into pieces; it collides as boxes" ); }
			rig.TracePoints = solidPoints.Select( ToEngine ).ToList();
			rig.TraceIndices = solidIndices.ToList();
		}

		lock ( rigs ) rigs[Path] = rig;
		var result = builder.Create();
		foreach ( var problem in problems.Distinct().Take( 8 ) ) Log.Warning( $"{Host.LogName}: vehicle {def.Id}: {problem}" );
		Log.Info( $"{Host.LogName}: vehicle {def.Id} built in {timer.ElapsedMilliseconds} ms: {count} bones, {def.Wheels.Count} wheels, "
			+ $"{geometry.Batches.Count} meshes, {rig.Points.Count} points, {def.Boxes.Count} boxes, {rig.Hulls.Count} piece hulls, {def.Mass:0} kg"
			+ ( baked > 0 ? $", {baked} animations ({string.Join( ", ", clips.Select( c => $"{c.Name} = {c.Source.Substring( c.Source.LastIndexOf( '#' ) + 1 )}" ) )})" : "" ) );
		return result;
	}

	/// <summary>
	/// A helicopter's collision: what its rotors don't carry (each vertex goes with its heaviest bone), cut into slices along
	/// its length, a convex piece each (the nose, the cabin, the tail boom ...), so the boom isn't a solid wedge to the
	/// ground and the blades don't sweep the floor.
	/// </summary>
	static void RotorlessHulls( ModelBuilder builder, CharacterGeometry geometry, string[] names, List<string> rotors, Rig rig )
	{
		var spinning = new bool[geometry.Bones.Count];
		for ( int b = 0; b < geometry.Bones.Count; b++ )
		{
			int parent = geometry.Bones[b].Parent;
			spinning[b] = rotors.Contains( names[b], StringComparer.OrdinalIgnoreCase ) || parent >= 0 && parent < b && spinning[parent];
		}
		var points = new List<Vector3>();
		foreach ( var batch in geometry.Batches )
		{
			if ( !batch.DrawnByDefault ) continue;
			var positions = batch.Mesh.Positions;
			for ( int i = 0; i < positions.Count; i++ )
			{
				int heaviest = 0;
				for ( int k = 1; k < 4 && i * 4 + k < batch.Weights.Count; k++ )
					if ( batch.Weights[i * 4 + k] > batch.Weights[i * 4 + heaviest] ) heaviest = k;
				int bone = i * 4 + heaviest < batch.Bones.Count ? batch.Bones[i * 4 + heaviest] : 0;
				if ( bone >= 0 && bone < spinning.Length && spinning[bone] ) continue;
				points.Add( ToEngine( positions[i] ) );
			}
		}
		if ( points.Count < 4 ) return;
		const int slices = 7;
		float back = points.Min( p => p.x ), front = points.Max( p => p.x ), step = ( front - back ) / slices;
		for ( int n = 0; n < slices; n++ )
		{
			// Each slice overlaps the next a little, so the pieces join
			float from = back + step * n - step * 0.1f, to = back + step * ( n + 1 ) + step * 0.1f;
			var slice = points.Where( p => p.x >= from && p.x <= to ).Select( p => new System.Numerics.Vector3( p.x, p.y, p.z ) ).ToList();
			if ( slice.Count >= 8 && ConvexHull.Build( slice ) is { Points.Count: >= 4 } piece ) builder.AddCollisionHull( piece.Points.Select( ToEngine ).ToList() );
			// Its box: a little inside the slice's own, so the tail boom's isn't a slab
			if ( slice.Count >= 8 ) rig.Boxes.Add( Around( slice.Select( ToEngine ), 0.85f ) );
		}
	}

	/// <summary>The box round some points (model space), its sides drawn in by <paramref name="shrink"/> about the middle.</summary>
	static (Vector3 Centre, Vector3 Extents, Rotation Turn) Around( IEnumerable<Vector3> points, float shrink )
	{
		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		foreach ( var p in points )
		{
			min = Vector3.Min( min, p );
			max = Vector3.Max( max, p );
		}
		var extents = ( max - min ) * 0.5f * shrink;
		return ((min + max) * 0.5f, new Vector3( MathF.Max( extents.x, 4f ), MathF.Max( extents.y, 4f ), MathF.Max( extents.z, 4f ) ), Rotation.Identity);
	}

	byte[] ReadGameFile( string path )
	{
		if ( Host.Packages is { } packages && packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return Host.Files is { } files && files.TryGet( path, out var location ) ? location.Read() : null;
	}

	/// <summary>The triangles whose every corner is moved most by one of the bones marked.</summary>
	static List<int> Kept( CharacterBatch batch, bool[] bones )
	{
		bool Holds( int vertex )
		{
			int heaviest = 0;
			for ( int k = 1; k < 4; k++ ) if ( batch.Weights[vertex * 4 + k] > batch.Weights[vertex * 4 + heaviest] ) heaviest = k;
			int bone = batch.Bones[vertex * 4 + heaviest];
			return bone >= 0 && bone < bones.Length && bones[bone];
		}
		var indices = new List<int>();
		var source = batch.Mesh.Indices;
		for ( int i = 0; i + 2 < source.Count; i += 3 )
			if ( Holds( source[i] ) && Holds( source[i + 1] ) && Holds( source[i + 2] ) ) indices.AddRange( new[] { source[i], source[i + 1], source[i + 2] } );
		return indices;
	}

	/// <summary>A cut model's triangles of one batch: those whose corners are each mostly a kept bone's, inside its box.</summary>
	static List<int> Kept( CharacterBatch batch, CharacterGeometry geometry, List<VehicleKeep> keep )
	{
		var rules = keep.Select( k => (Hash: FmdlNames.Hash( k.Bone ) & 0xFFFFFFFFFFFFUL, Rule: k) ).ToList();
		var positions = batch.Mesh.Positions;
		var holds = new bool[positions.Count];
		for ( int i = 0; i < holds.Length; i++ )
		{
			int heaviest = 0;
			for ( int k = 1; k < 4; k++ ) if ( batch.Weights[i * 4 + k] > batch.Weights[i * 4 + heaviest] ) heaviest = k;
			int bone = batch.Bones[i * 4 + heaviest];
			if ( bone < 0 || bone >= geometry.Bones.Count ) continue;
			ulong hash = geometry.Bones[bone].NameHash & 0xFFFFFFFFFFFFUL;
			foreach ( var (h, rule) in rules ) if ( h == hash && rule.Holds( positions[i] ) ) { holds[i] = true; break; }
		}
		var indices = new List<int>();
		var source = batch.Mesh.Indices;
		for ( int i = 0; i + 2 < source.Count; i += 3 )
			if ( holds[source[i]] && holds[source[i + 1]] && holds[source[i + 2]] ) { indices.Add( source[i] ); indices.Add( source[i + 1] ); indices.Add( source[i + 2] ); }
		return indices;
	}

	/// <summary>A vertex's four influences, remapped to the rig's bones, as bytes; weights sum to 255.</summary>
	static (Color32, Color32) Pack( CharacterBatch batch, int vertex, int[] map )
	{
		Span<byte> index = stackalloc byte[4];
		Span<byte> weight = stackalloc byte[4];
		int sum = 0;
		for ( int k = 0; k < 4; k++ )
		{
			int bone = batch.Bones[vertex * 4 + k];
			index[k] = (byte)Math.Clamp( bone >= 0 && bone < map.Length ? map[bone] : 0, 0, 255 );
			weight[k] = (byte)MathF.Round( batch.Weights[vertex * 4 + k] * 255 );
			sum += weight[k];
		}
		weight[0] = (byte)Math.Clamp( weight[0] + 255 - sum, 0, 255 );
		return (new Color32( index[0], index[1], index[2], index[3] ), new Color32( weight[0], weight[1], weight[2], weight[3] ));
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}
