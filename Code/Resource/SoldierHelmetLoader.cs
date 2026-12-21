using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// "helmet.vmdl" below an armed soldier: his helmet on its own, a loose prop to knock off his head (stage 3d). Made of
/// the meshes his headgear body group draws with the helmet on and not bare-headed (<see cref="SoldierGear.HelmetBatches"/>),
/// moved so its origin is his head bone (bind rotations are the identity, so placing it on the head bone's transform puts
/// it where it was worn), with a hull round it, metal, 1.5 kg. Empty for a soldier with no helmet to lose.
/// </summary>
internal sealed class SoldierHelmetLoader( CharacterRecipe recipe ) : ResourceLoader<FoxMount>
{
	public const string ChildName = "helmet.vmdl";

	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
	}

	protected override object Load()
	{
		var builder = Model.Builder.WithName( Path );
		var geometry = SoldierGraphLoader.RememberedGeometry( recipe.Id ) ?? CharacterLoader.Builders.For( Host ).Build( recipe );
		var layout = CharacterRagdoll.Build( geometry );
		var head = layout?.Bodies.Find( b => b.Role == "head" );
		var helmet = SoldierGear.HelmetBatches( geometry );
		if ( head is null || helmet.Count == 0 ) return builder.Create();

		var origin = ToEngine( geometry.Bones[head.Bone].Position );
		var problems = new List<string>();
		var points = new List<Vector3>();
		foreach ( int b in helmet )
		{
			var batch = geometry.Batches[b];
			var source = batch.Mesh;
			var vertices = new Vertex[source.Positions.Count];
			for ( int i = 0; i < vertices.Length; i++ )
			{
				var t = source.Tangents[i];
				vertices[i] = new Vertex
				{
					Position = ToEngine( source.Positions[i] ) - origin,
					Normal = ToEngine( source.Normals[i] ),
					Tangent = new Vector4( t.X, t.Y, t.Z, t.W ),
					Uv = new Vector2( source.Uvs[i].X, source.Uvs[i].Y ),
					Uv2 = i < source.Uvs2.Count ? new Vector2( source.Uvs2[i].X, source.Uvs2[i].Y ) : Vector2.Zero,
				};
				points.Add( vertices[i].Position );
			}
			if ( vertices.Length == 0 ) continue;
			var mesh = new Mesh( Host.GetMaterial( source.Surface, batch.Package, problems ) );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( source.Indices.Count, source.Indices );
			mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
			builder.AddMesh( mesh );
		}
		if ( points.Count < 4 ) return builder.Create();

		builder.WithSurface( SoldierHitboxes.Metal );
		builder.WithMass( 1.5f );
		// The engine silently drops some hulls (SafeHulls): a helmet without one had no shape and floated off
		var hull = SafeHulls.Accepted( points, out string how );
		if ( hull is null ) problems.Add( $"collision hull of {points.Count} points dropped by the engine, even as a box" );
		else
		{
			if ( how != "as built" ) Log.Info( $"{Host.LogName}: {Path}: the engine dropped its {points.Count}-point hull; collides with the {how} hull ({hull.Count} points)" );
			builder.AddCollisionHull( hull );
		}
		foreach ( var problem in problems.Distinct().Take( 4 ) ) Log.Warning( $"{Host.LogName}: {Path}: {problem}" );
		return builder.Create();
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}
