// Fox Engine (Metal Gear Survive) walls of mist round the places the Dust stays out of: the game draws their sheets through a
// renderer of its own ("SsdPutMistWall"). One picture holds three clouds, a colour each, that drift over each other.
import sbox.surface.v1;

[NoDepthWrite, Features( FeatureSet.None )]
public struct FoxMist : ISurface
{
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;

	Texture2D Clouds;

	// Of each cloud: how fast it drifts (repeats a second), then how often it repeats, across and up
	float4 Drift0 = float4( 0.005, -0.038, 2.5, 1.5 );
	float4 Drift1 = float4( -0.017, -0.035, 3, 3 );
	float4 Drift2 = float4( -0.029, 0.038, 1.5, 1.5 );

	// Where along the sheet it is whole, from and to, and the same down it
	float4 Edges = float4( 0.15, 0.85, 0.25, 0.95 );

	// Inches from the camera from where to where it comes in, then goes
	float4 Range = float4( 295, 590, 19685, 23622 );

	// Inches before what stands behind it over which it goes
	float Soft = 197;
	float3 Shade = float3( 0.6, 0.57, 0.52 );
	float Thickness = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 dx = ddx( i.Uv ), dy = ddy( i.Uv );
		float one = i.SampleGrad( Clouds, i.Uv * Drift0.zw + i.Time * Drift0.xy, dx * Drift0.zw, dy * Drift0.zw ).r;
		float two = i.SampleGrad( Clouds, i.Uv * Drift1.zw + i.Time * Drift1.xy, dx * Drift1.zw, dy * Drift1.zw ).g;
		float three = i.SampleGrad( Clouds, i.Uv * Drift2.zw + i.Time * Drift2.xy, dx * Drift2.zw, dy * Drift2.zw ).b;
		float cloud = ( one + two + three ) / 3;

		float edge = smoothstep( 0, max( Edges.x, 0.01 ), i.Uv.x ) * ( 1 - smoothstep( min( Edges.y, 0.99 ), 1, i.Uv.x ) )
			* smoothstep( 0, max( Edges.z, 0.01 ), i.Uv.y ) * ( 1 - smoothstep( min( Edges.w, 0.99 ), 1, i.Uv.y ) );
		// Its edges are eaten into by the clouds rather than evenly thin
		float mist = saturate( edge * 1.6 + cloud * 1.5 - 1.55 ) * saturate( edge * 3 );
		mist *= smoothstep( Range.x, Range.y, i.ViewDistance ) * ( 1 - smoothstep( Range.z, Range.w, i.ViewDistance ) );
		mist *= saturate( length( i.ScenePosition - i.Position ) / max( Soft, 1 ) );

		o.Albedo = Shade * lerp( 0.8, 1.12, cloud );
		o.Opacity = i.VertexTint.a * saturate( mist * Thickness );
		o.Unlit = true;
		o.Specular = false;
	}
}
