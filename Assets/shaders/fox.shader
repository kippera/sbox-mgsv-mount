// Fox Engine (Metal Gear Solid V) props, drawn with the engine's standard lighting.
// The game's textures are used as they are stored, so no texture has to be rebuilt on load:
//   Color     "_bsm": base colour (sRGB); alpha is the opacity of cut-out and see-through surfaces
//   Normal    "_nrm": tangent-space normal with x in alpha and y in green ("DXT5nm"); the blue channel is unused and z is
//             rebuilt. Green grows towards the bottom of the image (DirectX convention), i.e. along increasing V, which
//             is the direction of the mesh's second tangent (the mount builds tangents that way), so it is used as is.
//             NormalGreen = -1 flips it should that ever turn out wrong in game.
//   Specular  "_srm": red specular amount, green roughness (bright is rough), blue metalness (bright is metal)
// Layered materials (F_LAYERED, the game's "LayerMul" / "LayerBl" techniques) paint a second colour over the base:
//   Layer     "Layer_Tex_SRGB", read at uv * LayerUv.xy + LayerUv.zw (the material's repeat and shift)
//   LayerMask "LayerMask_Tex_LIN": red is where the layer goes, or blue (MaskInBlue) in the techniques with two detail
//   normals (the other channels steer those normals, unused here); the layer's own alpha counts too
//   colour = lerp( base, lerp( base * layer, layer, LayerBlend ), mask ): LayerBlend 0 multiplies (camouflage, horse
//   tack, D-Dog's coat over a near-white base), 1 replaces (dirt and wear on environment pieces)
// Eyes (Eye, the game's "fox_3ddf_eye"): Color is the eyeball with a flat dark disc where the iris goes; Iris
// ("Base_Tex2_SRGB", the face's eye colour) is read at 0.5 + ( uv - 0.5 ) * IrisScale and drawn over the disc where
// LensHeight ("LensHeight_Tex_LIN", the cornea's bulge) is up. Their specular blue isn't metalness: eyes are non-metal.
import sbox.surface.v1;
import fox_wet;

// Layers the game puts on the mesh's second uv set (its "_NrmUV_", "_NrmLyMskUV_" and "_MaskUV_" techniques: rocks,
// cliffs, D-Dog's coat) read i.Uv2, which the engine streams when F_SECONDARY_UV is on.
[StreamWhen( Stream.SecondaryUv, SecondaryUv )]
public struct Fox : ISurface
{
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool Layered;
	[Feature] bool SecondaryUv;
	[Feature] bool Sway;
	bool Unlit;
	bool Emissive;
	float4 SelfColor = float4( 1, 1, 1, 1 );

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D Specular;
	[Srgb] Texture2D Layer;
	Texture2D LayerMask;

	float NormalGreen = 1;
	float AlphaTestReference = 0.5;
	float4 LayerUv = float4( 1, 1, 0, 0 );
	float LayerBlend = 0;
	bool LayerOnUv2;
	bool MaskOnUv2;
	bool MaskInBlue;

	bool Eye;
	bool HasIris;
	[Srgb] Texture2D Iris;
	Texture2D LensHeight;
	float IrisScale = 1.7;

	// Plants in the wind (Sway): inches their top moves, how often a second, its height, and how far off they are still
	// drawn (0 always)
	float4 SwayShape;

	// A level in the rain (see fox_wet.slang)
	bool Wet;
	Texture2D Roofs;
	float4 RoofArea;

	public void Vertex( inout WorldVertexInput v, inout NoVaryings values )
	{
		if ( !Sway ) return;
		float3 root = v.ObjectOrigin;
		float part = saturate( ( v.Position.z - root.z ) / max( SwayShape.z, 1 ) );
		// Gusts pass over the land from one side; each plant trembles in them by itself
		float2 way = float2( 0.8, 0.6 );
		float along = dot( root.xy, way ), own = frac( dot( root.xy, float2( 0.137, 0.071 ) ) ) * 6.283;
		float gust = 0.6 + 0.4 * sin( v.Time * 0.7 - along * 0.004 );
		float swing = sin( v.Time * SwayShape.y * 6.283 + own ), across = sin( v.Time * SwayShape.y * 8.1 + own * 1.7 );
		v.Position.xy += SwayShape.x * part * part * gust * ( way * ( 0.4 + swing ) + float2( -way.y, way.x ) * across * 0.4 );
		// Small ones sink into their root towards the end of their reach
		if ( SwayShape.w > 0 )
			v.Position = lerp( v.Position, root, smoothstep( SwayShape.w * 0.8, SwayShape.w, distance( root, v.Camera ) ) );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float4 normal = i.Sample( Normal, i.Uv );
		float4 specular = i.Sample( Specular, i.Uv );

		float3 tangentNormal = ComputeNormalFromRGTexture( normal.ag );
		tangentNormal.y *= NormalGreen;
		o.Normal = i.ToWorld( tangentNormal );

		float3 albedo = color.rgb;
		if ( Layered )
		{
			// A repeated uv: its gradients scale with it, so the layer's mip is right in every pass
			// (on the second uv set the first set's gradients stand in: a mip off at worst)
			float2 layerBase = SecondaryUv && LayerOnUv2 ? i.Uv2 : i.Uv;
			float2 layerUv = layerBase * LayerUv.xy + LayerUv.zw;
			float4 layer = i.SampleGrad( Layer, layerUv, i.UvDdx * LayerUv.xy, i.UvDdy * LayerUv.xy );
			float4 where = i.Sample( LayerMask, SecondaryUv && MaskOnUv2 ? i.Uv2 : i.Uv );
			albedo = lerp( albedo, lerp( albedo * layer.rgb, layer.rgb, LayerBlend ), ( MaskInBlue ? where.b : where.r ) * layer.a );
		}

		if ( Eye && HasIris )
		{
			float2 irisUv = 0.5 + ( i.Uv - 0.5 ) * IrisScale;
			float3 iris = i.SampleGrad( Iris, irisUv, i.UvDdx * IrisScale, i.UvDdy * IrisScale ).rgb;
			float cornea = saturate( i.Sample( LensHeight, i.Uv ).r * 12 );
			albedo = lerp( albedo, iris, cornea );
		}

		o.Albedo = albedo * i.VertexTint.rgb;
		o.Opacity = i.VertexTint.a * ( AlphaTest || Translucent || Additive ? color.a : 1 );
		o.AlphaTestReference = AlphaTestReference;
		o.Roughness = Unlit ? 1 : specular.g;
		o.Metalness = Unlit || Eye ? 0 : specular.b;
		o.SpecularScale = specular.r;
		o.Unlit = Unlit;
		if ( Emissive )
		{
			// Glow techniques: the greyscale texture times the material's colour and intensity
			o.Emission = o.Albedo * SelfColor.rgb * SelfColor.w;
			o.Albedo = 0;
		}
		o.Additive = Additive;
		if ( Wet && !Unlit && !Emissive ) WetSurface( i, o, Roofs, RoofArea );
	}
}
