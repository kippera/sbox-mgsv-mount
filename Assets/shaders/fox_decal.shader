// Fox Engine (Metal Gear Solid V) decals and roads, as a level builds them: thin meshes cut out of the surfaces they lie
// on, blended over these. Textures as for fox.shader; the colour's alpha is the decal's, and the mesh's second uv set
// holds how much of it shows at a corner (roads fade out at their ends).
import sbox.surface.v1;
import fox_wet;

[NoDepthWrite, DepthBias( 250, 0.5 ), Features( FeatureSet.None ), Stream( Stream.SecondaryUv ), ShaderFlag( "AllowPerDrawCulling" ), ShaderFlag( "overlay" )]
public struct FoxDecal : ISurface
{
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D Specular;

	// A level in the rain (see fox_wet.slang)
	bool Wet;
	Texture2D Roofs;
	float4 RoofArea;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float3 specular = i.Sample( Specular, i.Uv ).rgb;
		o.Albedo = color.rgb;
		o.Opacity = color.a * i.Uv2.x;
		o.Normal = i.ToWorld( ComputeNormalFromRGTexture( i.Sample( Normal, i.Uv ).ag ) );
		o.Roughness = specular.g;
		o.Metalness = specular.b;
		o.SpecularScale = specular.r;
		if ( Wet ) WetSurface( i, o, Roofs, RoofArea );
	}
}
