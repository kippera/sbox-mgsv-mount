namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// Fox Engine model space to s&amp;box model space. Worked out from the data (see docs): Fox Engine is right-handed,
	/// Y up, +Z forward (characters' noses and toes, vehicles' bonnets, gun muzzles), +X to the model's left, in metres,
	/// with clockwise front faces and V = 0 at the top of the image. s&amp;box is right-handed, Z up, +X forward, +Y left,
	/// in inches, with counter-clockwise front faces and V = 0 at the top.
	/// <list type="bullet">
	/// <item>position: (x, y, z) -> (z, x, y) * 39.3701 (a rotation, no mirror)</item>
	/// <item>normal / tangent xyz: (x, y, z) -> (z, x, y); tangent w unchanged</item>
	/// <item>triangles: reverse each one (a, b, c) -> (a, c, b), since the rotation keeps Fox's clockwise order</item>
	/// <item>UVs: unchanged</item>
	/// </list>
	/// </summary>
	public static class FmdlCoordinates
	{
		/// <summary>Inches per metre.</summary>
		public const float Scale = 39.3701f;

		public static Vector3 Position( Vector3 fox ) => new Vector3( fox.Z, fox.X, fox.Y ) * Scale;

		public static Vector3 Direction( Vector3 fox ) => new Vector3( fox.Z, fox.X, fox.Y );

		public static Vector4 Tangent( Vector4 fox ) => new Vector4( fox.Z, fox.X, fox.Y, fox.W );

		/// <summary>A triangle list in s&amp;box winding: a copy with the second and third index of every triangle swapped.</summary>
		public static int[] Triangles( int[] fox )
		{
			var result = new int[fox.Length];
			for ( int i = 0; i + 2 < fox.Length; i += 3 )
			{
				result[i] = fox[i];
				result[i + 1] = fox[i + 2];
				result[i + 2] = fox[i + 1];
			}
			return result;
		}
	}
}
