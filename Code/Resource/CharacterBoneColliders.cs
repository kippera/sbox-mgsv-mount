namespace FoxEngine.Resource;

/// <summary>
/// A huge character's collision that follows its body (see <see cref="CharacterPrefab"/>): a box per part of its
/// skeleton (<see cref="CharacterStances.ShapesOf"/>), each on a child object placed on its bone every frame, so the gaps
/// between legs and joints stay open and shots hit only the body.
/// <list type="bullet">
/// <item>No rigid body above them: each box gets an animated (keyframed) body of its own, which the engine moves to the
/// box each physics step, so it pushes what it walks into and carries what stands on it.</item>
/// <item>A hit on a box reaches the character's <see cref="CharacterRagdollSwitch"/> (and its boss) through the parents, as
/// the sandbox's weapons and the NPCs' rounds look for damage receivers up the hit object's parents.</item>
/// <item>Its own movers and attacks ignore them: their traces skip the whole object (IgnoreGameObjectHierarchy).</item>
/// </list>
/// The boxes are made on each machine when it starts (not saved, not networked): every client poses its own copy.
/// </summary>
public sealed class CharacterBoneColliders : Component
{
	/// <summary>The renderer whose bones carry the boxes.</summary>
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>Inches and degrees: a box is moved only when its bone has moved more than this since it was last placed.</summary>
	const float Still = 0.05f;

	readonly List<(int Bone, Transform Local, GameObject Box)> boxes = new();

	protected override void OnStart()
	{
		Renderer ??= GetComponent<SkinnedModelRenderer>();
		var shapes = CharacterStances.ShapesOf( Renderer?.Model );
		if ( shapes is null ) return;
		var flesh = Surface.FindByName( "flesh" );
		for ( int i = 0; i < shapes.Count; i++ )
		{
			var shape = shapes[i];
			var go = new GameObject( GameObject, true, $"Collision {i + 1}" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var box = go.AddComponent<BoxCollider>();
			box.Scale = shape.Size;
			box.Surface = flesh;
			boxes.Add( (shape.Bone, shape.Local, go) );
		}
		Place( true );
	}

	protected override void OnUpdate() => Place( false );

	/// <summary>Each box onto its bone as it stands now.</summary>
	void Place( bool always )
	{
		if ( boxes.Count == 0 || !Renderer.IsValid() ) return;
		var bones = Renderer.BoneWorldTransforms;
		if ( bones.IsEmpty ) return;
		foreach ( var (bone, local, go) in boxes )
		{
			if ( bone >= bones.Length || !go.IsValid() ) continue;
			var world = bones[bone].ToWorld( local );
			var now = go.WorldTransform;
			if ( !always && now.Position.Distance( world.Position ) < Still && now.Rotation.Distance( world.Rotation ) < Still ) continue;
			go.WorldTransform = world.WithScale( 1f );
		}
	}
}
