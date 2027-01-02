using System;
using System.Collections.Generic;
using FoxEngine.Formats;

/// <summary>
/// The Battle Gear's float over made-up ground (HOVER=1), from the side: <see cref="HoverGround"/> with the spring and lean
/// of MgsvBattleGear, driven at its two speeds. Says how deep its pods' undersides get into the ground (there is no
/// contact here: in s&amp;box that is what it would catch on) and whether it got across.
/// </summary>
static class HoverProbe
{
	const float Metre = 39.37f, Gravity = 386f, Sag = 5f, Height = 14f, Lean = 12f, LeanRate = 150f * MathF.PI / 180f;

	public static int Run()
	{
		if ( Environment.GetEnvironmentVariable( "HOVER" ) is not { Length: > 0 } ) return 0;
		float Ramp( float x, float degrees ) => Math.Clamp( x, 0f, 1500f ) * MathF.Tan( degrees * MathF.PI / 180f );
		var grounds = new List<(string Name, Func<float, float> At, bool Crosses)>
		{
			("flat", x => 0f, true),
			("up 10 degrees and level", x => Ramp( x, 10f ), true), ("up 20", x => Ramp( x, 20f ), true), ("up 30", x => Ramp( x, 30f ), true), ("up 38", x => Ramp( x, 38f ), true),
			("down 20", x => -Ramp( x, 20f ), true), ("down 35", x => -Ramp( x, 35f ), true),
			("over a hill of 25", x => Ramp( x, 25f ) - Ramp( x - 1500f, 25f ), true),
			("through a dip of 25", x => -Ramp( x, 25f ) + Ramp( x - 1500f, 25f ), true),
			("waves", x => x < 0f ? 0f : 40f * ( 1f - MathF.Cos( x / 120f ) ), true),
			("a kerb of 10 in", x => x > 0f ? 10f : 0f, true), ("a step of 30 in", x => x > 0f ? 30f : 0f, true),
			("stairs", x => MathF.Floor( Math.Clamp( x, 0f, 600f ) / 12f ) * 7f, true),
			("a ditch 80 in wide", x => x is > 0f and < 80f ? -200f : 0f, true),
			("a wall of 90 in", x => x > 0f ? 90f : 0f, false),
		};
		int failures = 0;
		foreach ( var (name, at, crosses) in grounds )
			foreach ( float metres in new[] { 4f, 16f, 24f } )
			{
				var (dig, lift, tilt) = Drive( at, metres * Metre, crosses );
				bool ok = !crosses || dig < 12f;
				if ( !ok ) failures++;
				Console.WriteLine( $"{( ok ? "ok  " : "FAIL" )} hover: {name}, {metres:0} m/s: pods at most {dig:0.0} in into the ground, {lift:0} over it; leans up to {tilt:0} degrees" );
			}
		return failures;
	}

	static (float Dig, float Lift, float Tilt) Drive( Func<float, float> ground, float speed, bool through )
	{
		const float dt = 1f / 50f;
		float x = -600f, z = Height, vz = 0f, pitch = 0f, dig = 0f, lift = 0f, most = 0f;
		var rows = new[] { 125f + speed * 0.1f, 125f, 62f, 0f, -85f, -168f, -168f };
		// Up to a wall only as far as its nose
		float end = through ? 4200f : -130f;
		while ( x < end )
		{
			var left = new HoverGround.Feel[rows.Length];
			for ( int i = 0; i < rows.Length; i++ )
			{
				float own = z + rows[i] * MathF.Tan( pitch ), h = ground( x + rows[i] );
				float rise = ( ground( x + rows[i] + 0.5f ) - ground( x + rows[i] - 0.5f ) );
				if ( MathF.Abs( rise ) > 3f ) rise = 0f; // on a step's very edge
				if ( h > own + 110f ) left[i] = new HoverGround.Feel { Hit = true, Height = own + 110f - z, Ahead = 10f };
				else if ( h > own - HoverGround.Below ) left[i] = new HoverGround.Feel { Hit = true, Height = h - z, Ahead = rise };
			}
			var plane = HoverGround.Fit( rows, 58f, left, (HoverGround.Feel[])left.Clone() );
			float push = 0f, want = 0f;
			if ( plane is { } p && p.Height > -HoverGround.Below )
			{
				push = Gravity * HoverGround.Lift( Height + Sag + p.Height, p.Ahead * speed - vz, Sag, Gravity );
				want = MathF.Atan( p.Ahead );
				pitch += Math.Clamp( MathF.Sin( want - pitch ) * Lean, -LeanRate, LeanRate ) * dt;
			}
			else pitch += Math.Clamp( -MathF.Sin( pitch ), -0.52f, 0.52f ) * dt;
			vz += ( push - Gravity ) * dt;
			z += vz * dt;
			x += speed * dt;
			most = MathF.Max( most, MathF.Abs( pitch ) * 180f / MathF.PI );
			for ( float f = -167f; f <= 122f; f += 8f )
			{
				float gap = z + f * MathF.Sin( pitch ) - ground( x + f * MathF.Cos( pitch ) );
				dig = MathF.Max( dig, -gap );
				if ( f is > -4f and < 4f ) lift = MathF.Max( lift, gap );
			}
		}
		return (dig, lift, most);
	}
}
