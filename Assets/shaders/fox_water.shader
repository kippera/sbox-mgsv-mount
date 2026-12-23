// Fox Engine (Metal Gear Solid V) puddles, swamps and pools: the game draws their models through a renderer of its own
// ("PrimRiver"), which fades them out where the water gets shallow. Colour "_bsm" and normal "_nrm" as in fox.shader;
// ripples are the normal map read twice over the land, drifting apart.
import sbox.surface.v1;

[Features( FeatureSet.None )]
public struct FoxWater : ISurface
{
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;

	// Inches of water over which it comes in at the edge, and after which nothing under it is seen
	float Shore = 8;
	float Murk = 40;

	// Whether the colour's alpha says where there is water
	bool HasAlpha;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );

		// One repeat every 3 and every 5 metres
		float2 at = i.Position.xy;
		float2 dx = ddx( at ), dy = ddy( at );
		float2 one = at / 118 + i.Time * float2( 0.021, 0.013 );
		float2 two = at.yx / 197 - i.Time * float2( 0.011, 0.017 );
		float3 ripple = ComputeNormalFromRGTexture( i.SampleGrad( Normal, one, dx / 118, dy / 118 ).ag )
			+ ComputeNormalFromRGTexture( i.SampleGrad( Normal, two, dx.yx / 197, dy.yx / 197 ).ag );
		float2 slope = ripple.xy / max( ripple.z, 0.1 ) * 0.25;
		o.Normal = normalize( i.Normal + float3( slope, 0 ) );

		// How much water there is below: the ground behind it, straight down
		float depth = max( i.Position.z - i.ScenePosition.z, 0 );
		float murk = 1 - exp( -depth / max( Murk, 1 ) * 2 );
		o.Albedo = color.rgb * 0.7;
		o.Opacity = i.VertexTint.a * saturate( depth / max( Shore, 0.1 ) ) * lerp( 0.45, 0.97, murk ) * ( HasAlpha ? color.a : 1 );
		o.Roughness = 0.08;
		o.Metalness = 0;
		o.SpecularScale = 0.5;
	}
}
