using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A gun as the player sees it in first person (stage 5c): the weapon built as <see cref="WeaponLoader"/> builds it, but
/// with its parts' bones (<see cref="GunRig"/>: slide, bolt, hammer, cylinder, ...) and the clips Snake's arms play
/// (<see cref="PlayerArmsLoader"/>), baked by <see cref="GunMotion"/>: "idle" ready to fire, "fire" (the slide or bolt
/// cycling, a cylinder turning, a bolt worked by hand) and "reload" (the game's gun clip as long as Snake's reload).
/// <see cref="Npc.MgsvGun"/> plays each with the arms' clip of the same name. No collision: it is only ever in view.
/// Registered as player/&lt;weapon id&gt;.vmdl for every player gun.
/// </summary>
internal sealed class GunViewLoader( WeaponRecipe recipe, string family, bool cocking, GunMotionRow motion ) : ResourceLoader<FoxMount>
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

	/// <summary>The resource path of a gun's first-person model (under the mount).</summary>
	public static string PathFor( WeaponRecipe recipe ) => $"player/{recipe.Id}.vmdl";

	byte[] Read( string path )
	{
		if ( Host.Packages is { } packages && packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return Host.Files is { } files && files.TryGet( path, out var location ) ? location.Read() : null;
	}

	protected override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var builder = Model.Builder.WithName( Path );
		WeaponGeometry weapon;
		GunRig rig;
		Dictionary<string, BoneTransform[][]> clips;
		string matched;
		try
		{
			weapon = WeaponAssembly.Build( recipe, Host.Packages, FoxMount.ModelNames, Host.Variations, null, null, withBones: true );
			rig = GunRig.Build( weapon );
			var picks = family is null ? null : PlayerArms.Pick( family, cocking, Read );
			// The arms are built first (the gun is put in their hand): their reload's left hand carries the magazine
			// ... and the gun stays with the left hand while the right works the action
			var shifts = PlayerArmsLoader.GunShifts( family );
			clips = GunMotion.Clips( rig, motion, picks, Read, out matched, reloadHand: PlayerArmsLoader.ReloadHand( family ), fireShift: shifts.Fire, reloadShift: shifts.Reload,
				emptyHand: PlayerArmsLoader.ReloadHand( family, empty: true ), emptyShift: shifts.ReloadEmpty, spentRound: PlayerArms.SpendsRound( family ) );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: {recipe.Id}: couldn't build its first-person model; it shows without moving parts" );
			return builder.Create();
		}
		if ( weapon.Geometry.Batches.Count == 0 || rig.Bones.Count > 255 ) return builder.Create();

		foreach ( var bone in rig.Bones )
			builder.AddBone( bone.Name, ToEngine( bone.Position ), ToEngine( bone.Rotation ), bone.Parent >= 0 ? rig.Bones[bone.Parent].Name : null );

		// In front of the eyes whatever it does: never culled
		var bounds = new BBox( new Vector3( -60f ), new Vector3( 60f ) );
		var problems = new List<string>();
		var geometry = weapon.Geometry;
		for ( int b = 0; b < geometry.Batches.Count; b++ )
		{
			var batch = geometry.Batches[b];
			var bones = rig.VertexBones[b];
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
					Bones = new Color32( (byte)bones[i], 0, 0, 0 ),
					Weights = new Color32( 255, 0, 0, 0 ),
				};
			}
			var mesh = new Mesh( Host.GetMaterial( batch.Surface, weapon.BatchPackages[b], problems ) );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}

		// Idle first, so it's what plays by default
		foreach ( var name in new[] { PlayerArmsLoader.Idle, PlayerArmsLoader.Fire, PlayerArmsLoader.Reload, GunMotion.LastShot, GunMotion.Empty, GunMotion.ReloadEmpty } )
		{
			if ( !clips.TryGetValue( name, out var frames ) ) continue;
			var animation = builder.AddAnimation( name, 60 ).WithLooping( name == PlayerArmsLoader.Idle || name == GunMotion.Empty );
			var frame = new Transform[rig.Bones.Count];
			foreach ( var locals in frames.Length >= 2 ? frames : new[] { frames[0], frames[0] } )
			{
				for ( int i = 0; i < locals.Length; i++ ) frame[i] = AnimationBaker.ToEngine( locals[i] );
				animation.AddFrame( frame );
			}
		}

		var result = builder.Create();
		Log.Info( $"{Host.LogName}: {recipe.Id} in first person in {timer.ElapsedMilliseconds} ms: {rig.Bones.Count} bones, {matched}" );
		foreach ( var problem in weapon.Problems.Concat( problems ).Distinct().Take( 4 ) ) Log.Warning( $"{Host.LogName}: {recipe.Id} in first person: {problem}" );
		return result;
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
	static Rotation ToEngine( System.Numerics.Quaternion q ) => new( q.X, q.Y, q.Z, q.W );
}
