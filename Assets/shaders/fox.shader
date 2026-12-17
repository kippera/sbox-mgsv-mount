// Fox Engine (Metal Gear Solid V) props, drawn with the engine's standard lighting.
// The game's textures are used as they are stored, so no texture has to be rebuilt on load:
//   Color     "_bsm": base colour (sRGB); alpha is the opacity of cut-out and see-through surfaces
//   Normal    "_nrm": tangent-space normal with x in alpha and y in green ("DXT5nm"); the blue channel is unused and z is
//             rebuilt. Green grows towards the bottom of the image (DirectX convention), i.e. along increasing V, which
//             is the direction of the mesh's second tangent (the mount builds tangents that way), so it is used as is.
//             NormalGreen = -1 flips it should that ever turn out wrong in game.
//   Specular  "_srm": red specular amount, green roughness (bright is rough), blue metalness (bright is metal)
import sbox.surface.v1;

public struct Fox : ISurface
{
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool RenderBackfaces;
	bool Unlit;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D Specular;

	float NormalGreen = 1;
	float AlphaTestReference = 0.5;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float4 normal = i.Sample( Normal, i.Uv );
		float4 specular = i.Sample( Specular, i.Uv );

		float3 tangentNormal = ComputeNormalFromRGTexture( normal.ag );
		tangentNormal.y *= NormalGreen;
		o.Normal = i.ToWorld( tangentNormal );

		o.Albedo = color.rgb * i.VertexTint.rgb;
		o.Opacity = i.VertexTint.a * ( AlphaTest || Translucent || Additive ? color.a : 1 );
		o.AlphaTestReference = AlphaTestReference;
		o.Roughness = Unlit ? 1 : specular.g;
		o.Metalness = Unlit ? 0 : specular.b;
		o.SpecularScale = specular.r;
		o.Unlit = Unlit;
		o.Additive = Additive;
	}
}
