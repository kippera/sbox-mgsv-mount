// Rain on a surface, for fox.shader and fox_ground.shader: what the game does over the whole picture (its "rain filter"),
// done where the surface is drawn. The numbers marked "game" are from the level's data; the rest are picked by eye.
//   Roofs     the height of the first solid thing under the sky, in metres (R16F, as seen from above, +X right, +Y down)
//   RoofArea  what it covers: its corner's x and y in inches, then 1 / its size
import sbox.surface.v1;

static const float WetMetre = 39.3701;

float WetHash( float2 p )
{
	float3 q = frac( float3( p.xyx ) * 0.1031 );
	q += dot( q, q.yzx + 33.33 );
	return frac( ( q.x + q.y ) * q.z );
}

float WetNoise( float2 p )
{
	float2 c = floor( p ), f = frac( p );
	f = f * f * ( 3 - 2 * f );
	return lerp( lerp( WetHash( c ), WetHash( c + float2( 1, 0 ) ), f.x ), lerp( WetHash( c + float2( 0, 1 ) ), WetHash( c + 1 ), f.x ), f.y );
}

// The slope of the rings drops make: one drop at a time in every cell, each at its own time and place
float2 WetRings( float2 p, float time )
{
	float2 cell = floor( p ), at = frac( p ) - 0.5;
	float turn = time * 1.6 + WetHash( cell ) * 7;
	float age = frac( turn ), round = fmod( floor( turn ), 61 );
	float2 middle = ( float2( WetHash( cell + round * 3.1 ), WetHash( cell + 40 + round * 5.7 ) ) - 0.5 ) * 0.4;
	float2 away = at - middle;
	float r = max( length( away ), 0.0001 ), off = ( r - age * 0.4 ) / 0.07;
	float wave = abs( off ) < 1 ? sin( off * 3.14159 ) * ( 1 - abs( off ) ) : 0;
	float edge = smoothstep( 0.5, 0.42, max( abs( at.x ), abs( at.y ) ) );
	return away / r * wave * ( 1 - age ) * ( 1 - age ) * edge;
}

public void WetSurface<V>( SurfaceInput<V> i, inout SurfaceOutput o, MaterialTexture2D roofs, float4 area )
{
	// Game: gone between 140 and 170 m
	float wet = 1 - smoothstep( 140 * WetMetre, 170 * WetMetre, i.ViewDistance );

	// Rain reaches what the sky is over, a wall if it is over the ground before it, and nothing from below
	float2 uv = ( i.Position.xy + i.Normal.xy * 0.8 * WetMetre - area.xy ) * area.zw;
	if ( all( uv > 0 ) && all( uv < 1 ) )
	{
		float roof = roofs.SampleLevel( g_MaterialFiltering, uv, 0 ).r;
		wet *= smoothstep( -0.9, -0.3, i.Position.z / WetMetre - roof );
	}
	wet *= saturate( 1 + i.Normal.z * 2.5 );
	float up = smoothstep( 0.35, 0.8, i.Normal.z );
	// Game: walls a quarter
	wet *= lerp( 0.25, 1, up );
	if ( wet <= 0.004 ) return;

	// Water darkens what soaks it up, and smooths what is rough (game: to 0.48 of it, from 0.2 on)
	float soaks = saturate( ( o.Roughness - 0.2 ) * 2 ) * ( 1 - o.Metalness );
	o.Albedo *= lerp( 1, 0.55, wet * soaks );
	o.Roughness = lerp( o.Roughness, min( o.Roughness, max( o.Roughness * 0.48, 0.2 ) ), wet );
	o.SpecularScale = lerp( o.SpecularScale, max( o.SpecularScale, 1 ), wet );

	// Where it is flat enough water stands
	float2 place = i.Position.xy / WetMetre;
	float low = WetNoise( place * 0.6 ) * 0.65 + WetNoise( place * 2.3 ) * 0.35;
	float pool = smoothstep( 0.55, 0.7, low ) * smoothstep( 0.965, 0.995, i.Normal.z ) * wet;
	o.Normal = normalize( lerp( o.Normal, i.Normal, max( pool * 0.95, wet * up * 0.3 ) ) );
	o.Roughness = lerp( o.Roughness, 0.06, pool );
	o.Albedo *= lerp( 1, 0.8, pool );

	// Drops falling in it, near enough to see
	float near = ( 1 - smoothstep( 10 * WetMetre, 18 * WetMetre, i.ViewDistance ) ) * up * wet;
	if ( near > 0.01 )
	{
		float2 slope = WetRings( place * 5, i.Time ) + WetRings( float2( place.x * 0.8 - place.y * 0.6, place.x * 0.6 + place.y * 0.8 ) * 3.3 + 11.7, i.Time * 0.9 );
		o.Normal = normalize( o.Normal + float3( slope, 0 ) * near * lerp( 0.12, 0.45, pool ) );
	}
}
