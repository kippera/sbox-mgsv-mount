using System;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// The ground under a machine that floats (the Battle Gear), felt along its length on both its sides: the plane it
	/// should float over, clear of everything between its ends. Inches, in its level frame: X ahead, Y left, heights from
	/// any one level. Steps up to <see cref="Step"/> are floated over; what is higher, or steeper than it climbs, is a wall
	/// to it and left out.
	/// </summary>
	public static class HoverGround
	{
		/// <summary>The steepest it climbs (rise over run: 40 degrees), and the steepest ground counted as such (50).</summary>
		public const float Climb = 0.84f, Wall = 1.19f;

		/// <summary>The highest step it floats over, and how its nose drops where the ground ends under it (rise over run).</summary>
		public const float Step = 40f, Drop = 0.35f;

		/// <summary>How far down it still feels for the ground it is held to, so that it follows it over a crest.</summary>
		public const float Below = 170f;

		/// <summary>
		/// The lift, in its own weights: a spring that its weight presses by <paramref name="sag"/>, damped, which holds it
		/// down to the ground as well as up. <paramref name="squeeze"/>: how far it is pressed; <paramref name="closing"/>: how
		/// fast the ground comes up to it.
		/// </summary>
		public static float Lift( float squeeze, float closing, float sag, float gravity )
		{
			float stiffness = 1f / sag, damping = 1.8f * MathF.Sqrt( stiffness / gravity );
			return Math.Clamp( stiffness * squeeze + damping * closing, -Pull, Push );
		}

		/// <summary>The most it pushes and pulls, in its own weights.</summary>
		const float Push = 8f, Pull = 3f;

		/// <summary>A place the ground was felt at: whether it was there, its height, and how it rises ahead and to the left.</summary>
		public struct Feel
		{
			public bool Hit;
			public float Height, Ahead, Left;
			public bool Steep => MathF.Sqrt( Ahead * Ahead + Left * Left ) > Wall;
		}

		/// <summary>The plane: its height at the machine's origin, and its rise ahead and to the left.</summary>
		public struct Plane
		{
			public float Height, Ahead, Left;
			public float At( float x, float y ) => Height + Ahead * x + Left * y;
			public Vector3 Normal => Vector3.Normalize( new Vector3( -Ahead, -Left, 1f ) );
		}

		/// <summary>
		/// The plane over what was felt at <paramref name="rows"/> (each row's place ahead, front first) on the left and right,
		/// <paramref name="half"/> to either side; null with no ground under it at all. Writes the heights it goes by.
		/// </summary>
		public static Plane? Fit( float[] rows, float half, Feel[] left, Feel[] right )
		{
			bool hasLeft = Fill( rows, left ), hasRight = Fill( rows, right );
			if ( !hasLeft && !hasRight ) return null;
			// Nothing under one side: as the other has it
			if ( !hasLeft ) left = right;
			if ( !hasRight ) right = left;
			int n = rows.Length;
			float middle = 0f, mean = 0f, tilt = 0f;
			for ( int i = 0; i < n; i++ )
			{
				middle += rows[i] / n;
				mean += ( left[i].Height + right[i].Height ) / ( 2 * n );
				tilt += ( left[i].Height - right[i].Height ) / ( 2f * half * n );
			}
			float over = 0f, under = 0f;
			for ( int i = 0; i < n; i++ )
			{
				over += ( rows[i] - middle ) * ( ( left[i].Height + right[i].Height ) / 2f - mean );
				under += ( rows[i] - middle ) * ( rows[i] - middle );
			}
			var plane = new Plane { Ahead = Math.Clamp( over / MathF.Max( under, 1f ), -Climb, Climb ), Left = Math.Clamp( tilt, -Climb, Climb ) };
			// As high as its highest point needs
			float height = float.MinValue;
			for ( int i = 0; i < n; i++ )
				height = MathF.Max( height, MathF.Max( left[i].Height - plane.At( rows[i], half ), right[i].Height - plane.At( rows[i], -half ) ) );
			plane.Height = height;
			return plane;
		}

		/// <summary>One side: outward from the ground nearest its middle, what is a wall or missing made up from what is before it. False with none.</summary>
		static bool Fill( float[] rows, Feel[] side )
		{
			int start = -1;
			for ( int i = 0; i < rows.Length; i++ )
				if ( side[i].Hit && !side[i].Steep && ( start < 0 || MathF.Abs( rows[i] ) < MathF.Abs( rows[start] ) ) ) start = i;
			if ( start < 0 ) return false;
			Walk( rows, side, start, -1 );
			Walk( rows, side, start, 1 );
			return true;
		}

		static void Walk( float[] rows, Feel[] side, int start, int way )
		{
			for ( int i = start + way; i >= 0 && i < rows.Length; i += way )
			{
				var before = side[i - way];
				float run = rows[i] - rows[i - way], rise = side[i].Height - before.Height;
				// What the slopes at both ends explain of the rise; the rest is a step
				float a = before.Ahead * run, b = side[i].Ahead * run;
				float up = rise - MathF.Max( MathF.Max( a, b ), 0f ), down = MathF.Min( MathF.Min( a, b ), 0f ) - rise;
				// Stairs are level at both ends
				float step = MathF.Max( Step, 12f + 0.6f * MathF.Abs( run ) );
				if ( side[i].Hit && !side[i].Steep && up <= step && down <= step ) continue;
				bool wall = side[i].Hit && ( side[i].Steep ? rise > 0f : up > step );
				// Before a wall the ground goes on as it was; over an edge the nose goes down, unless there's ground again beyond
				bool beyond = false;
				for ( int k = i + way; !wall && k >= 0 && k < rows.Length; k += way )
					if ( side[k].Hit && !side[k].Steep && MathF.Abs( side[k].Height - before.Height ) <= Step + Climb * MathF.Abs( rows[k] - rows[i - way] ) ) { beyond = true; break; }
				float slope = before.Ahead;
				side[i] = new Feel { Hit = true, Height = before.Height + ( wall || beyond ? slope * run : MathF.Min( slope * run, -Drop * MathF.Abs( run ) ) ), Ahead = slope, Left = before.Left };
			}
		}
	}
}
