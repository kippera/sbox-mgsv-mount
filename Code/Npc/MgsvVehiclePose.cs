using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// Turns and moves a vehicle model's bones (wheels, turrets, barrels) on every machine. Each bone's place is solved
/// from its bind place under its parent, so a turret takes its barrel, hatches and cupola round with it. The result is set
/// with <c>SetBoneTransform</c> in model space, as the UAV's head is: the renderer's bones don't follow their parents
/// on their own.
/// Others ask with <see cref="Turn"/> before drawing (in their update); this sets the bones just before the frame.
/// </summary>
public sealed class MgsvVehiclePose : Component
{
	readonly Dictionary<string, (Rotation Turn, Vector3 Shift)> asked = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, global::Transform> solved = new( StringComparer.OrdinalIgnoreCase );
	VehicleLoader.Rig rig;
	bool dirty = true;

	/// <summary>Things on this object riding a bone (a seat on a turret's hatch): each placed at its place from the bone's bind place, as the bone turns.</summary>
	[Property] public List<GameObject> Riders { get; set; } = new();
	[Property] public List<string> RiderBones { get; set; } = new();
	[Property] public List<global::Transform> RiderPlaces { get; set; } = new();

	protected override void OnUpdate()
	{
		for ( int i = 0; i < Riders.Count && i < RiderBones.Count && i < RiderPlaces.Count; i++ )
			if ( Riders[i].IsValid() ) Riders[i].LocalTransform = ModelSpace( RiderBones[i] ).ToWorld( RiderPlaces[i] );
	}

	/// <summary>
	/// Its model's renderer, found while inactive too: prefabs are built in a disabled scene, where an enabled-only lookup
	/// finds nothing (Rig was null there, and no vehicle's gun was ever fitted).
	/// </summary>
	public SkinnedModelRenderer Renderer => GetComponent<SkinnedModelRenderer>( true );

	internal VehicleLoader.Rig Rig => rig ??= VehicleLoader.RigOf( Renderer?.Model );

	/// <summary>Turns <paramref name="bone"/> by <paramref name="turn"/> under its parent and moves it by <paramref name="shift"/> (model axes).</summary>
	public void Turn( string bone, Rotation turn, Vector3 shift = default )
	{
		if ( string.IsNullOrEmpty( bone ) ) return;
		asked[bone] = (turn, shift);
		dirty = true;
	}

	/// <summary>A bone's place in model space, as now asked (its bind place when it isn't in the rig: the origin).</summary>
	public global::Transform ModelSpace( string bone )
	{
		Solve();
		return bone is not null && solved.TryGetValue( bone, out var place ) ? place : new global::Transform( Vector3.Zero );
	}

	/// <summary>A bone's place in the world, as now asked.</summary>
	public global::Transform World( string bone ) => WorldTransform.WithScale( 1f ).ToWorld( ModelSpace( bone ) );

	/// <summary>A connection point's place in the world, riding its bone; null when the model has none of that name.</summary>
	public Vector3? Point( string name )
	{
		if ( Rig is not { } r || name is null || !r.PointBones.TryGetValue( name, out var on ) ) return null;
		return World( on.Bone ).PointToWorld( on.Offset );
	}

	/// <summary>A bone's parent's name (null for the root or a bone the rig hasn't).</summary>
	public string ParentOf( string bone )
	{
		if ( bone is null || Rig is not { } r ) return null;
		foreach ( var (name, parent, _) in r.Order ) if ( string.Equals( name, bone, StringComparison.OrdinalIgnoreCase ) ) return parent;
		return null;
	}

	public bool HasBone( string bone ) => bone is not null && Rig is { } r && r.Bones.ContainsKey( bone );

	void Solve()
	{
		if ( !dirty || Rig is not { } r ) return;
		dirty = false;
		solved.Clear();
		foreach ( var (name, parent, bind) in r.Order )
		{
			var parentPlace = parent is not null && solved.TryGetValue( parent, out var p ) ? p : new global::Transform( Vector3.Zero );
			var parentBind = parent is not null && r.Bones.TryGetValue( parent, out var pb ) ? pb : Vector3.Zero;
			var local = new global::Transform( bind - parentBind );
			if ( asked.TryGetValue( name, out var a ) ) local = new global::Transform( local.Position + a.Shift, a.Turn );
			solved[name] = parentPlace.ToWorld( local );
		}
	}

	protected override void OnPreRender()
	{
		var renderer = Renderer;
		if ( !renderer.IsValid() || asked.Count == 0 || Rig is not { } r ) return;
		Solve();
		// Every bone under one that's turned or moved
		var moved = new HashSet<string>( asked.Keys, StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, parent, _) in r.Order )
			if ( parent is not null && moved.Contains( parent ) ) moved.Add( name );
		foreach ( var name in moved )
			if ( solved.TryGetValue( name, out var place ) ) renderer.SetBoneTransform( name, place );
	}
}
