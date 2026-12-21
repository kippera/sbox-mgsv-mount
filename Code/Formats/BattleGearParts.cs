using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// The Battle Gear as the game keeps it: one static model of the finished machine in Mother Base's hangar
	/// (btg0_main4_obj, the last of the hangar's five build stages), no bones. Its turret and railgun are loose pieces of
	/// that mesh, so they are cut out by where they sit (<see cref="PropSplit"/>): what stands wholly above the hull's top
	/// (1.9 m) is the turret, and of that, what lies out on its right (past 1.3 m) is the railgun on its mount. Each moving
	/// part is shifted so its pivot is its origin. Measures are s&amp;box space (inches, X forward, Y left, Z up).
	/// </summary>
	public static class BattleGearParts
	{
		public const string Model = "/Assets/tpp/mecha/btg/Scenes/btg0_main4_obj.fmdl";

		/// <summary>The railgun on its own (the hangar's bench piece), for reference: the turret's is the same gun.</summary>
		public const string Railgun = "/Assets/tpp/mecha/btg/Scenes/bgt0_mwep0_obj.fmdl";

		public const int Hull = 0, Turret = 1, Barrel = 2, Count = 3;

		const float Metre = 39.37f;

		/// <summary>The hull's top: pieces wholly above it ride the turret.</summary>
		public const float TurretAbove = 1.9f * Metre;

		/// <summary>The turret's pieces out on its right past this are the railgun's.</summary>
		public const float BarrelRight = -1.3f * Metre;

		/// <summary>Where the turret turns (the centre of its ring on the hull's top) and the railgun pitches (its trunnion).</summary>
		public static readonly Vector3 TurretPivot = new Vector3( -0.2f, 0f, 1.93f ) * Metre;
		public static readonly Vector3 BarrelPivot = new Vector3( -0.2f, -1.58f, 2.89f ) * Metre;

		/// <summary>Each part's origin in the model (the pivots; the hull's is the model's).</summary>
		public static Vector3[] Origins => new[] { Vector3.Zero, TurretPivot, BarrelPivot };

		public static int Classify( PropSplit.Piece piece ) =>
			piece.Min.Z < TurretAbove ? Hull : piece.Centre.Y < BarrelRight ? Barrel : Turret;

		/// <summary>The three parts of a read model, each about its own pivot.</summary>
		public static PropGeometry[] Split( PropGeometry whole ) => PropSplit.Split( whole, Count, Classify, Origins );

		/// <summary>
		/// The hull's collision: its middle and its four leg pods, each a box of its own (the turret ring sits on the middle),
		/// so it sits on its pods like the machine does rather than in one box. Corner pairs, s&amp;box space.
		/// </summary>
		public static List<(Vector3 Min, Vector3 Max)> HullBoxes( PropGeometry hull )
		{
			var boxes = new List<(Vector3, Vector3)>();
			var sets = new (Vector3 Min, Vector3 Max, bool Any)[5];
			for ( int i = 0; i < sets.Length; i++ ) sets[i] = (new Vector3( float.MaxValue ), new Vector3( float.MinValue ), false);
			foreach ( var batch in hull.Batches )
			{
				foreach ( var p in batch.Positions )
				{
					int set = MathF.Abs( p.Y ) <= 1.15f * Metre ? 0 : 1 + ( p.Y > 0f ? 0 : 2 ) + ( p.X > 0.2f * Metre ? 0 : 1 );
					sets[set] = (Vector3.Min( sets[set].Min, p ), Vector3.Max( sets[set].Max, p ), true);
				}
			}
			foreach ( var s in sets ) if ( s.Any ) boxes.Add( (s.Min, s.Max) );
			return boxes;
		}
	}
}
