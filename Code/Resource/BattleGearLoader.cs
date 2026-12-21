using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// One part of the Battle Gear (see <see cref="BattleGearParts"/>) as a model: the hull, the turret or the railgun, cut
/// from the hangar's static model and set about its own pivot. The hull collides as its middle and four leg pods, plus
/// the turret's housing (it turns about its middle, so it stays there); the turret and railgun draw only.
/// </summary>
internal sealed class BattleGearLoader( PackagedFile file, int part ) : ResourceLoader<FoxMount>
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
	}

	public static readonly string[] Names = { "hull", "turret", "railgun" };

	public static string ResourcePathOf( int part ) => $"vehicles/btg/battle_gear_{Names[part]}";

	/// <summary>Its weight, kg (the files have none): the hull carries it all.</summary>
	public const float Mass = 9000f;

	protected override object Load()
	{
		PropGeometry geometry;
		try
		{
			var model = FmdlFile.Read( Host.Packages.ReadMemory( file ).Span, FoxMount.ModelNames );
			var whole = PropBuilder.Build( model );
			try { PropBuilder.ApplyVariation( whole, Host.Variations?.FindDefault( file.Path, model, file.Package ) ); }
			catch ( Exception e ) { Log.Warning( e, $"{Host.LogName}: couldn't apply the form variation of {file}" ); }
			geometry = BattleGearParts.Split( whole )[part];
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: couldn't read the Battle Gear ({file})" );
			throw;
		}

		var builder = Model.Builder.WithName( Path );
		if ( geometry.Batches.Count == 0 )
		{
			Log.Warning( $"{Host.LogName}: Battle Gear {BattleGearLoader.Names[part]}: nothing in it; loaded empty" );
			return builder.Create();
		}
		var bounds = new BBox( ToEngine( geometry.Min ), ToEngine( geometry.Max ) );
		var problems = new List<string>();
		foreach ( var batch in geometry.Batches )
		{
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
			var mesh = new Mesh( Host.GetMaterial( batch.Surface, file.Package, problems ) );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}

		if ( part == BattleGearParts.Hull )
		{
			builder.WithMass( Mass ).WithSurface( "metal" );
			foreach ( var (min, max) in BattleGearParts.HullBoxes( geometry ) )
			{
				var a = ToEngine( min );
				var b = ToEngine( max );
				builder.AddCollisionBox( ( b - a ) * 0.5f, ( a + b ) * 0.5f );
			}
			// The turret's housing, about its ring: there whichever way it faces
			var pivot = ToEngine( BattleGearParts.TurretPivot );
			builder.AddCollisionBox( new Vector3( 1.0f, 1.0f, 0.5f ) * Npc.SoldierSettings.Metre, pivot + Vector3.Up * 0.5f * Npc.SoldierSettings.Metre );
			if ( geometry.SolidIndices.Count > 0 )
				builder.AddTraceMesh( geometry.SolidPoints.Select( ToEngine ).ToList(), geometry.SolidIndices );
		}

		foreach ( var problem in problems.Distinct().Take( 8 ) ) Log.Warning( $"{Host.LogName}: {file.Path}: {problem}" );
		return builder.Create();
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}
