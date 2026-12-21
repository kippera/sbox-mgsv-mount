using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A vehicle's collision as a model of its own, with no bones: its pieces' convex hulls (<see cref="VehicleLoader.Rig.Hulls"/>)
/// and its exact surface for bullets and looks. The body's model is skinned, and a skinned model's own collision didn't
/// hold on the rigid body (the player walked through it); a bone-less one does, as the props' do. Loads the body's model
/// first, which works the hulls out.
/// </summary>
internal sealed class VehicleCollisionLoader( string bodyModelPath ) : ResourceLoader<FoxMount>
{
	/// <summary>The collision model's resource path for a body's (no extension).</summary>
	public static string ResourcePathOf( string bodyPath ) => bodyPath + "_collision";

	protected override object Load()
	{
		var builder = Model.Builder.WithName( Path );
		var body = Model.Load( $"mount://{Host.Ident}/{bodyModelPath}.vmdl" );
		if ( VehicleLoader.RigOf( body ) is not { Hulls.Count: > 0 } rig ) return builder.Create();
		builder.WithSurface( "metal" );
		builder.WithMass( 1000f );
		foreach ( var hull in rig.Hulls ) builder.AddCollisionHull( hull );
		if ( rig.TraceIndices.Count > 0 ) builder.AddTraceMesh( rig.TracePoints, rig.TraceIndices );
		return builder.Create();
	}

	/// <summary>Registers the collision model beside a body's; returns its mount path.</summary>
	internal static string Register( FoxMount mount, MountContext context, HashSet<string> taken, string bodyPath )
	{
		string path = ResourcePathOf( bodyPath );
		if ( taken.Add( path + ".vmdl" ) ) context.Add( ResourceType.Model, path, new VehicleCollisionLoader( bodyPath ) { Flags = ResourceFlags.DeveloperOnly } );
		return path;
	}
}
