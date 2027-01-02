using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A person or animal assembled from a <see cref="CharacterRecipe"/> as one skinned model in its bind pose: the merged
/// skeleton as bones, every visible mesh of every piece skinned to them (see <see cref="CharacterBuilder"/>), materials
/// shared with props (<see cref="PropMaterials"/>), and physics:
/// <list type="bullet">
/// <item>the model itself (as registered) collides as one convex hull of its solid surface, like a prop, so it can be
/// spawned and stand; bullets hit the exact surface;</item>
/// <item>"ragdoll.vmdl" below it is the same model with jointed physics bodies (see <see cref="CharacterRagdoll"/>), as
/// the Fallout 3 mount's creatures and corpses have.</item>
/// </list>
/// Register with <c>context.Add( ResourceType.Model, recipe.Id, new CharacterLoader( recipe ) )</c>. Loading is synchronous
/// on the caller's thread, as for props (see <see cref="PropLoader"/>). A recipe that can't be built (its body missing)
/// logs why and loads as an empty model rather than throwing.
/// <para>
/// With <paramref name="animate"/> the standing model also carries the character's core clips from the mount's
/// <see cref="FoxMount.Motions"/> (<see cref="MotionCatalog"/>: "idle", "walk", "run", "crouch_idle", "aim_idle" or
/// "fly", each the game's own clip, named in the log line), baked by <see cref="AnimationBaker"/> and played without an
/// animation graph. Characters with no motion set (rats, birds, the whale) get none. The ragdoll never carries them: it
/// takes its first pose from the standing model (<see cref="CharacterRagdollSwitch"/>).
/// </para>
/// <para>
/// With <paramref name="headless"/> it is the person without a head (<see cref="CharacterHead"/>: "headless.vmdl" below
/// a person, for player addons that put the player's own head on the body): the same bones, clips, body groups, material
/// groups, ragdoll and hitboxes, only the head's triangles cut, and no helmet dome in its hitboxes.
/// </para>
/// </summary>
internal sealed class CharacterLoader( CharacterRecipe recipe, bool ragdoll = false, bool animate = false, bool headless = false ) : ResourceLoader<FoxMount>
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

	/// <summary>The person without a head, below its model.</summary>
	public const string HeadlessName = "headless.vmdl";

	/// <summary>Loads slower than this are logged.</summary>
	const long SlowMs = 500;

	/// <summary>
	/// "ragdoll.vmdl" below a character is the same character with a jointed ragdoll; "soldier.ag" below an armed
	/// soldier is his animation graph (<see cref="SoldierGraphLoader"/>), "player.ag" below a person the player's moveset
	/// as one (<see cref="PlayerGraphLoader"/>), "helmet.vmdl" his helmet alone, to knock off (<see cref="SoldierHelmetLoader"/>),
	/// and "headless.vmdl" the person without a head, with its own "ragdoll.vmdl" (wherever "player.ag" is offered).
	/// </summary>
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Model;
		if ( ragdoll ) return null;
		if ( name.Equals( "ragdoll.vmdl", StringComparison.OrdinalIgnoreCase ) )
			return new CharacterLoader( recipe, true, headless: headless ) { Flags = ResourceFlags.DeveloperOnly };
		// Nothing else below the headless model: its graph is the full body's player.ag (the same bones)
		if ( headless ) return null;
		if ( animate && PlayerGraphLoader.Offers( recipe, Host.Game ) )
		{
			if ( name.Equals( HeadlessName, StringComparison.OrdinalIgnoreCase ) )
				return new CharacterLoader( recipe, animate: true, headless: true ) { Flags = ResourceFlags.DeveloperOnly };
			// Asked of the body before headless.vmdl itself is registered (the nearest registered parent is handed the rest)
			if ( name.Equals( HeadlessName + "/ragdoll.vmdl", StringComparison.OrdinalIgnoreCase ) )
				return new CharacterLoader( recipe, true, headless: true ) { Flags = ResourceFlags.DeveloperOnly };
		}
		if ( animate && name.Equals( SoldierGraphLoader.ChildName, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationGraph;
			return new SoldierGraphLoader( recipe ) { Flags = ResourceFlags.DeveloperOnly };
		}
		// The player's moveset as a graph, for player addons (PlayerGraphLoader): any person, in a game with the player set
		if ( animate && name.Equals( PlayerGraphLoader.ChildName, StringComparison.OrdinalIgnoreCase ) && PlayerGraphLoader.Offers( recipe, Host.Game ) )
		{
			type = ResourceType.AnimationGraph;
			return new PlayerGraphLoader( recipe ) { Flags = ResourceFlags.DeveloperOnly };
		}
		if ( animate && name.Equals( SoldierHelmetLoader.ChildName, StringComparison.OrdinalIgnoreCase ) )
			return new SoldierHelmetLoader( recipe ) { Flags = ResourceFlags.DeveloperOnly };
		return null;
	}

	/// <summary>A Survive creature's health and weak points (<see cref="SurviveVitals"/>), or null.</summary>
	SurviveVitals Vitals => Host.Game == FoxGame.Survive ? SurviveVitals.Find( recipe ) : null;

	/// <summary>The one-choice body group holding the meshes every outfit draws, when a character has body groups.</summary>
	const string BaseGroup = "body";

	protected override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var builder = Model.Builder.WithName( Path );
		CharacterGeometry geometry;
		CharacterRagdoll layout;
		try
		{
			geometry = Builders.For( Host ).Build( recipe );
			// The Bomber's head sac in a body group of its own, so it can burst (the ragdoll too, so it stays burst)
			if ( Vitals?.Id == "bomber" ) SurviveSac.Separate( geometry );
			layout = CharacterRagdoll.Build( geometry );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: couldn't build character {recipe}; loaded empty" );
			return builder.Create();
		}
		foreach ( var problem in geometry.Problems.Distinct().Take( 12 ) ) Log.Warning( $"{Host.LogName}: character {recipe.Id}: {problem}" );
		if ( geometry.IsEmpty )
		{
			Log.Warning( $"{Host.LogName}: character {recipe.Id} has nothing to draw; loaded empty" );
			return builder.Create();
		}
		if ( geometry.Bones.Count > CharacterBuilder.MaxBones )
		{
			Log.Warning( $"{Host.LogName}: character {recipe.Id} has {geometry.Bones.Count} bones, more than s&box can skin; loaded empty" );
			return builder.Create();
		}
		long buildMs = timer.ElapsedMilliseconds;
		var cut = headless ? CharacterHead.Plan( geometry ) : null;
		if ( headless && cut is null ) Log.Warning( $"{Host.LogName}: character {recipe.Id} has no head bone; {HeadlessName} is the whole body" );
		else if ( cut is not null )
			Log.Info( $"{Host.LogName}: character {recipe.Id} headless{( ragdoll ? " ragdoll" : "" )}: cut {cut.Removed} of {cut.Removed + cut.Kept} triangles ({cut.BatchesGone} meshes gone, {cut.BatchesSplit} split)" );

		// Bones: bind rotations are the identity (Fox Engine stores positions only), so each bone is its model-space position
		foreach ( var bone in geometry.Bones )
			builder.AddBone( bone.Name, ToEngine( bone.Position ), Rotation.Identity, bone.Parent >= 0 ? geometry.Bones[bone.Parent].Name : null );
		// The facing bone last (indices of the game's bones unchanged), for the graphs' head turn (AnimationBaker.FacingBone)
		bool facing = AnimationBaker.HasFacing( geometry );
		if ( facing ) builder.AddBone( AnimationBaker.FacingBone, Vector3.Zero, Rotation.Identity, null );

		var problems = new List<string>();
		var bounds = new BBox( ToEngine( geometry.Min ), ToEngine( geometry.Max ) );
		long animationMs = timer.ElapsedMilliseconds;
		var clips = animate && !ragdoll ? Clips( geometry, problems ) : null;
		if ( Driven( geometry, clips, problems ) is { } driven ) geometry.FoldStillBones( driven, layout.Bodies.Select( b => b.Bone ) );
		// A soldier's graph (soldier.ag) is made from the same bones and clips: kept for it so it needn't build them again
		if ( clips is { Count: > 0 } && clips.Any( c => c.Name == MotionRoles.Notice ) ) SoldierGraphLoader.Remember( recipe.Id, geometry, clips );
		// The sound events in its clips, kept by model, per clip: Survive's creatures post them (CreatureSounds), and so do
		// MGSV soldiers playing clips by name rather than through their graph (MgsvSoldier.Sounds)
		if ( clips is { Count: > 0 } ) CreatureSoundLoader.Remember( Path, clips );
		// An animal's gaits' pace and its one-shots' length, for MgsvAnimal
		if ( clips is { Count: > 0 } && AnimalProfiles.Find( MotionCatalog.SetFor( recipe, Host.Game )?.Name ) is not null ) AnimalPaces.Remember( Path, geometry, clips );
		// Moving limbs reach outside the bind pose's box: draw bounds cover every baked frame, so nothing is culled early
		if ( clips is { Count: > 0 } ) bounds = AnimationBaker.Bounds( geometry, clips, bounds );
		// Where the body stands (its idle's skin), for colliders and the NPCs' eyes: the draw bounds are far wider than that
		if ( !ragdoll && CharacterStances.Measure( geometry, clips, out var stance ) ) CharacterStances.Remember( Path, stance );
		// A huge one (a statue, a boss, a machine) collides with boxes on its bones instead of one box round it all
		// (CharacterPrefab: taller than 8 m, or a machine that drives, which is a statue whatever its size)
		if ( !ragdoll && ( bounds.Size.z > CharacterPrefab.HugeHeight || MachineProfiles.Find( MotionCatalog.SetFor( recipe, Host.Game )?.Name ) is not null ) )
			CharacterStances.RememberShapes( Path, geometry, clips );
		animationMs = timer.ElapsedMilliseconds - animationMs;
		// Body groups: every choice is registered in order first, so choice 0 (the outfit as built) is each group's default
		// (s&box makes a group's first registered choice its default) and choices that draw nothing ("none") still exist
		if ( geometry.BodyGroups.Count > 0 ) builder.AddMesh( null, BaseGroup, 0 );
		foreach ( var group in geometry.BodyGroups )
			for ( int c = 0; c < group.Choices.Count; c++ ) builder.AddMesh( null, group.Name, c );
		var meshMaterials = new Material[geometry.Batches.Count];
		(Vertex Vertex, Material Material)? placeholder = null;
		var built = new Mesh[geometry.Batches.Count];
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			var source = batch.Mesh;
			// Without its head: the triangles kept (none left: the mesh isn't drawn at all)
			var indices = cut?.Indices[b] ?? source.Indices;
			if ( indices.Count == 0 ) continue;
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
					// The second uv set, filled only for layers that need it
					Uv2 = i < source.Uvs2.Count ? new Vector2( source.Uvs2[i].X, source.Uvs2[i].Y ) : Vector2.Zero,
				};
				(vertices[i].Bones, vertices[i].Weights) = Pack( batch, i );
			}

			meshMaterials[b] = Host.GetMaterial( source.Surface, batch.Package, problems );
			var mesh = new Mesh( meshMaterials[b] );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices );
			mesh.Bounds = bounds;
			built[b] = mesh;
			if ( placeholder is null && vertices.Length > 0 ) placeholder = (vertices[0], meshMaterials[b]);
		}
		// Each choice's label mesh before any real one: s&box names a choice after the first mesh drawn in it
		AddChoiceLabels( builder, geometry, placeholder, bounds );
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			if ( built[b] is null ) continue;
			// With body groups, the always-drawn meshes sit in a one-choice "body" group of their own (as Facepunch's GoldSrc
			// mount does): a mesh added "in every group" (mask all ones) counts as part of every choice, so every choice
			// was named after it and picking any choice switched on every group's meshes
			if ( batch.BodyGroup < 0 && geometry.BodyGroups.Count > 0 ) builder.AddMesh( built[b], BaseGroup, 0 );
			else if ( batch.BodyGroup < 0 ) builder.AddMesh( built[b] );
			else foreach ( int choice in batch.Choices ) builder.AddMesh( built[b], geometry.BodyGroups[batch.BodyGroup].Name, choice );
		}
		AddMaterialGroups( builder, geometry, meshMaterials, problems );

		// The jointed ragdoll in the main model too, so spawning it from the mount's model list (a plain prop) gives a
		// ragdoll, not a stiff statue. The NPC prefabs stand on their own box collider and never use the model's
		// physics, so this doesn't change them. A character with no ragdoll layout keeps the single hull.
		if ( ragdoll || layout.Bodies.Count > 1 ) AddRagdoll( builder, geometry, layout );
		else AddHull( builder, geometry, layout );
		// A soldier's hit areas (stage 3d): flesh, or metal under his helmet and armour
		if ( !ragdoll && clips is { Count: > 0 } && clips.Any( c => c.Name == MotionRoles.Notice ) )
			SoldierHitboxes.Add( builder, geometry, layout, recipe, Path, ToEngine, bareHead: headless );
		// A Survive creature's hit areas and weak points (its glowing crystals and sacs)
		else if ( !ragdoll && Vitals is { } vitals )
			SurviveHitboxes.Add( builder, geometry, layout, vitals, Path, ToEngine );
		int baked = 0;
		if ( clips is { Count: > 0 } )
		{
			long bakeMs = timer.ElapsedMilliseconds;
			// In place: an NPC's mover carries it, so one-shots (a soldier's start at a noise) mustn't step off its hull either
			baked = AnimationBaker.Add( builder, geometry, clips, problems, CharacterPose.RootMotion.InPlace, facing );
			animationMs += timer.ElapsedMilliseconds - bakeMs;
		}

		var result = builder.Create();
		if ( clips is { Count: > 0 } )
			Log.Info( $"{Host.LogName}: character {recipe.Id}: {baked} animations in {animationMs} ms ({string.Join( ", ", clips.Select( c => $"{c.Name} = {c.Source}" ) )})" );
		foreach ( var problem in problems.Distinct().Take( 8 ) ) Log.Warning( $"{Host.LogName}: character {recipe.Id}: {problem}" );
		if ( timer.ElapsedMilliseconds > SlowMs )
			Log.Info( $"{Host.LogName}: character {recipe.Id} took {timer.ElapsedMilliseconds} ms (assembly {buildMs} ms, the rest textures, materials and animations): "
				+ $"{geometry.Pieces.Count} models, {geometry.Bones.Count} bones, {geometry.Batches.Count} meshes, {geometry.TriangleCount} triangles" );
		return result;
	}

	/// <summary>
	/// The character's material groups (<see cref="CharacterGeometry.MaterialGroups"/>: skin tones, an animal's coats):
	/// "default" lists the meshes' materials as built, each in the order first used, and every other group the same list
	/// with its texture swaps applied (as Facepunch's id Tech 3 mount lays them out). A material shared by batches that a
	/// group swaps differently takes the first batch's.
	/// </summary>
	void AddMaterialGroups( ModelBuilder builder, CharacterGeometry geometry, Material[] meshMaterials, List<string> problems )
	{
		if ( geometry.MaterialGroups.Count == 0 ) return;
		var defaults = new List<Material>();
		var firstBatch = new List<int>();
		for ( int b = 0; b < meshMaterials.Length; b++ )
			if ( meshMaterials[b] is not null && !defaults.Contains( meshMaterials[b] ) ) { defaults.Add( meshMaterials[b] ); firstBatch.Add( b ); }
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

	/// <summary>The bones each character's clips move, by recipe: its ragdoll's model has no clips of its own.</summary>
	static readonly Dictionary<string, HashSet<ulong>> drivenBones = new();

	/// <summary>The bones the character's clips move (null when it has none, or nothing it wears can be switched).</summary>
	HashSet<ulong> Driven( CharacterGeometry geometry, List<AnimationClip> clips, List<string> problems )
	{
		if ( geometry.BodyGroups.Count == 0 || !animate && !ragdoll ) return null;
		string key = $"{Host.Ident}/{recipe.Id}";
		if ( clips is null ) lock ( drivenBones ) if ( drivenBones.TryGetValue( key, out var known ) ) return known;
		clips ??= Clips( geometry, problems );
		if ( clips is not { Count: > 0 } ) return null;
		var driven = clips.SelectMany( c => c.Tracks.Keys ).ToHashSet();
		lock ( drivenBones ) drivenBones[key] = driven;
		return driven;
	}

	/// <summary>The character's core clips, decoded for its skeleton; a failure is logged and leaves the model unanimated.</summary>
	List<AnimationClip> Clips( CharacterGeometry geometry, List<string> problems )
	{
		try
		{
			return Host.Motions.ClipsFor( recipe, geometry, problems );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: character {recipe.Id}: couldn't decode its animations" );
			return null;
		}
	}

	/// <summary>
	/// One invisible, zero-area triangle per body-group choice, named after it ("helmet", "no chest rig"): s&amp;box labels
	/// a choice with the name of the first mesh in it (as Facepunch's GoldSrc mount names its body-part meshes), and our
	/// outfit meshes are shared between choices, so they can't carry the names. It also gives "none" a mesh of its own.
	/// </summary>
	static void AddChoiceLabels( ModelBuilder builder, CharacterGeometry geometry, (Vertex Vertex, Material Material)? placeholder, BBox bounds )
	{
		if ( placeholder is not { } source ) return;
		foreach ( var group in geometry.BodyGroups )
			for ( int c = 0; c < group.Choices.Count; c++ )
			{
				string label = string.IsNullOrWhiteSpace( group.Choices[c].Label ) ? $"option {c}" : group.Choices[c].Label;
				var mesh = new Mesh( label, source.Material );
				var corner = source.Vertex;
				mesh.CreateVertexBuffer<Vertex>( 3, new[] { corner, corner, corner } );
				mesh.CreateIndexBuffer( 3, new[] { 0, 1, 2 } );
				mesh.Bounds = bounds;
				builder.AddMesh( mesh, group.Name, c );
			}
	}

	/// <summary>A standing character: one hull of its solid surface (so it can stand), the exact surface for traces, the ragdoll's weight.</summary>
	static void AddHull( ModelBuilder builder, CharacterGeometry geometry, CharacterRagdoll layout )
	{
		var points = geometry.SolidPoints.Count > 0 ? geometry.SolidPoints : geometry.Batches.SelectMany( b => b.Mesh.Positions ).ToList();
		if ( points.Count < 4 ) return;
		var hull = ConvexHull.Build( points );
		if ( hull.Points.Count < 4 ) return;
		builder.WithSurface( "flesh" );
		if ( layout.TotalMass > 0 ) builder.WithMass( layout.TotalMass );
		builder.AddCollisionHull( hull.Points.Select( ToEngine ).ToList() );
		if ( geometry.SolidIndices.Count > 0 )
			builder.AddTraceMesh( geometry.SolidPoints.Select( ToEngine ).ToList(), geometry.SolidIndices );
	}

	/// <summary>
	/// A body per <see cref="RagdollBody"/> on its bone, joined to its parent body by a limited ball joint at the child's
	/// bone. The joint frames turn Z onto the limb, since the solver measures twist about the frame's Z (as Facepunch's
	/// GoldSrc and Unity mounts set theirs).
	/// </summary>
	static void AddRagdoll( ModelBuilder builder, CharacterGeometry geometry, CharacterRagdoll layout )
	{
		var surface = Surface.FindByName( "flesh" );
		foreach ( var body in layout.Bodies )
		{
			var bone = geometry.Bones[body.Bone];
			var physics = builder.AddBody( body.Mass, surface, bone.Name ).SetBindPose( new Transform( ToEngine( bone.Position ), Rotation.Identity ) );
			var a = ToEngine( body.A );
			var b = ToEngine( body.B );
			if ( a.Distance( b ) < 0.01f ) physics.AddSphere( new Sphere( a, body.Radius ) );
			else physics.AddCapsule( new Capsule( a, b, body.Radius ) );
		}

		for ( int i = 0; i < layout.Bodies.Count; i++ )
		{
			var body = layout.Bodies[i];
			if ( body.Parent < 0 ) continue;
			var child = new Transform( ToEngine( geometry.Bones[body.Bone].Position ), Rotation.Identity );
			var parent = new Transform( ToEngine( geometry.Bones[layout.Bodies[body.Parent].Bone].Position ), Rotation.Identity );
			var frame = new Transform( Vector3.Zero, JointRotation( ToEngine( body.JointAxis ) ) );
			builder.AddBallJoint( i, body.Parent, frame, parent.ToLocal( child.ToWorld( frame ) ), false )
				.WithSwingLimit( body.Swing ).WithTwistLimit( body.TwistMin, body.TwistMax );
		}
	}

	/// <summary>
	/// The rotation taking up (+Z) to a joint's axis. FromToRotation is undefined for an axis pointing straight down (any
	/// half turn would do) and returns NaN, which the physics refuses: animals' legs hang exactly vertical. Turn about X
	/// there, and fall back to no rotation for anything else that isn't a finite unit quaternion.
	/// </summary>
	static Rotation JointRotation( Vector3 axis )
	{
		if ( axis.LengthSquared < 1e-8f ) return Rotation.Identity;
		axis = axis.Normal;
		float along = Vector3.Dot( Vector3.Up, axis );
		if ( along > 0.9999f ) return Rotation.Identity;
		if ( along < -0.9999f ) return Rotation.FromAxis( Vector3.Forward, 180f );

		var rotation = Rotation.FromToRotation( Vector3.Up, axis );
		bool finite = float.IsFinite( rotation.x ) && float.IsFinite( rotation.y ) && float.IsFinite( rotation.z ) && float.IsFinite( rotation.w );
		return finite ? rotation.Normal : Rotation.Identity;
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
		// Rounding leftovers go to the strongest (the first)
		weight[0] = (byte)Math.Clamp( weight[0] + 255 - sum, 0, 255 );
		return (new Color32( index[0], index[1], index[2], index[3] ), new Color32( weight[0], weight[1], weight[2], weight[3] ));
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	/// <summary>
	/// One <see cref="CharacterBuilder"/> per mount, kept while its package index stays the same (it caches which model each
	/// path hash names).
	/// </summary>
	internal static class Builders
	{
		static readonly Dictionary<string, (PackageIndex Packages, FormVariationLibrary Variations, CharacterBuilder Builder)> byMount = new();

		public static CharacterBuilder For( FoxMount mount )
		{
			lock ( byMount )
			{
				if ( byMount.TryGetValue( mount.Ident, out var known ) && known.Packages == mount.Packages && known.Variations == mount.Variations )
					return known.Builder;
				// The dressing follows the variations (both are remade together). GZ scrambles the strings in its .parts, so the
				// models they hang at connection points (a staff member's glasses) need the known paths' names (built once; the whole GZ character list takes under half a second)
				FoxDataNames partsNames = null;
				if ( mount.Packages.Unnamed > 0 )
				{
					partsNames = new FoxDataNames();
					partsNames.AddKnownPaths( mount.Files, mount.Packages );
				}
				var builder = new CharacterBuilder( mount.Packages, mount.Variations, FoxMount.ModelNames, mount.Dressing, partsNames );
				byMount[mount.Ident] = (mount.Packages, mount.Variations, builder);
				return builder;
			}
		}
	}
}
