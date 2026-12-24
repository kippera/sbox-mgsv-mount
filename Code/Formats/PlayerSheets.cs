using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// Where each frame of the player's aim sheets (<see cref="PlayerRoles.Sheets"/>) points the gun. The gun is held in
	/// the right hand, so its barrel is one fixed direction in that hand's frame: the direction the standing sheet's
	/// centre frame (<see cref="PlayerRoles.SheetCentre"/>, level and straight ahead) gives the model's front. Each frame
	/// then turns that axis to where it aims. This measures the grids the game authored to the degree, columns 45 degrees
	/// apart and rows at 75 / 37.5 / 0 / -37.5 / -75 standing, and works the same for the rifle and the handgun. The line
	/// from hand to hand that measured the rifle before reads the rows 63 / 35 / 0 / -35 / -67, since the left hand
	/// slides along the gun as it turns, and means nothing for a pistol held in both hands together.
	/// </summary>
	public static class PlayerSheets
	{
		public const string RightHand = "SKL_023_RHAND";

		/// <summary>
		/// The barrel as a direction in the right hand's frame, from a weapon's standing aim sheet (null: no hand, or the
		/// sheet is too short to have a centre).
		/// </summary>
		public static Vector3? Barrel( CharacterGeometry geometry, AnimationClip standSheet )
		{
			int hand = geometry.FindBone( RightHand );
			if ( hand < 0 || standSheet == null || standSheet.FrameCount <= PlayerRoles.SheetCentre ) return null;
			var centre = new CharacterPose( geometry, standSheet, CharacterPose.RootMotion.InPlace ).Model( PlayerRoles.SheetCentre );
			return Vector3.Transform( Vector3.UnitX, Quaternion.Inverse( centre[hand].Rotation ) );
		}

		/// <summary>Where one posed frame points the barrel: degrees left and up of the model's front (s&amp;box space: X forward, Y left, Z up).</summary>
		public static Vector2 Aim( BoneTransform[] model, int hand, Vector3 barrel )
		{
			var d = Vector3.Normalize( Vector3.Transform( barrel, model[hand].Rotation ) );
			float yaw = MathF.Atan2( d.Y, d.X ) * 180f / MathF.PI;
			float pitch = MathF.Asin( Math.Clamp( d.Z, -1f, 1f ) ) * 180f / MathF.PI;
			return new Vector2( yaw, pitch );
		}

		/// <summary>
		/// Every frame of a sheet: its grid turn (<see cref="PlayerRoles.SheetYaw"/>; the measured turn drifts on the steep
		/// rows), its measured pitch, and the measured turn as well, to check against the grid.
		/// </summary>
		public static List<(int Frame, float Yaw, float Pitch, float MeasuredYaw)> Measure( CharacterGeometry geometry, CharacterPose sheet, int columns, Vector3 barrel )
		{
			var result = new List<(int, float, float, float)>();
			int hand = geometry.FindBone( RightHand );
			if ( hand < 0 ) return result;
			for ( int f = 0; f < sheet.FrameCount; f++ )
			{
				var aim = Aim( sheet.Model( f ), hand, barrel );
				result.Add( (f, PlayerRoles.SheetYaw( f, columns ), aim.Y, aim.X) );
			}
			return result;
		}
	}
}
