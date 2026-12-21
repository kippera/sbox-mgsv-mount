using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// The Battle Gear as the game keeps it: the rigged machine of the hangar's development cutscenes (btg0_hang0_def, 66
	/// bones, standing tall on its front legs with its big rear legs folded back), which no animation of the game's
	/// reaches outside those cutscenes. Its two postures are posed here from that rig, bone by bone:
	/// <list type="bullet">
	/// <item>Running: as the hangar's finished static model (btg0_main4_obj) has it, low on its four pods, the front legs
	/// folded forward under the nose. Fitted to that model piece by piece, so it matches it to a fraction of an inch.</item>
	/// <item>Standing (to fire): tall on four legs as the machine's concept art draws it, the front legs straight down
	/// (the rig's own bind pose), the rear legs swung down and a little out (30°) onto their pods, and the turret raised on its neck.</item>
	/// </list>
	/// Each moving bone's turn and shift under its parent for each posture (<see cref="Stances"/>). A blend between them
	/// moves each bone's piece about its own middle (<see cref="Stance.Centre"/>): some of the rig's leg bones sit far from
	/// their pieces, and turning about them would swing the legs wide. Measures are s&amp;box space (inches, X forward, Y left,
	/// Z up), the model's own: the ground under it is z 0 in both postures.
	/// </summary>
	public static class BattleGearParts
	{
		public const string Model = "/Assets/tpp/mecha/btg/Scenes/btg0_hang0_def.fmdl";

		/// <summary>Its weight, kilograms (ours: the files give none).</summary>
		public const float Mass = 9000f;

		/// <summary>Bones: the body (the root), the turret (turns on its ring), the railgun's trunnion (pitches it).</summary>
		public const int Body = 0, Turret = 43, Railgun = 58;

		/// <summary>The body bone's bind place: the rig's other places below are measured with it here.</summary>
		public static readonly Vector3 BodyBind = new Vector3( 0f, 0f, 136.698f );
		public static readonly Vector3 TurretBind = new Vector3( 3.681f, 0f, 147.552f );

		/// <summary>One bone's place under its parent in each posture: a turn, and a shift from where the bind pose has it.</summary>
		public readonly struct Stance
		{
			public readonly int Bone;
			public readonly Quaternion RunTurn, StandTurn;
			public readonly Vector3 RunShift, StandShift;
			/// <summary>The middle of the bone's piece, from the bone (bind pose): the blend moves the piece about it.</summary>
			public readonly Vector3 Centre;

			public Stance( int bone, Quaternion runTurn, Vector3 runShift, Quaternion standTurn, Vector3 standShift, Vector3 centre )
			{
				Bone = bone;
				RunTurn = runTurn;
				RunShift = runShift;
				StandTurn = standTurn;
				StandShift = standShift;
				Centre = centre;
			}

			/// <summary>
			/// The bone's turn and shift <paramref name="t"/> of the way from running (0) to standing (1). The body leads: it
			/// rises before the legs straighten under it and comes down after they fold, so no foot goes through the ground.
			/// </summary>
			public (Quaternion Turn, Vector3 Shift) At( float t )
			{
				if ( Bone == Body ) t = 1f - ( 1f - t ) * ( 1f - t );
				var turn = Quaternion.Normalize( Quaternion.Slerp( RunTurn, StandTurn, t ) );
				var run = RunShift + Vector3.Transform( Centre, RunTurn );
				var stand = StandShift + Vector3.Transform( Centre, StandTurn );
				return (turn, Vector3.Lerp( run, stand, t ) - Vector3.Transform( Centre, turn ));
			}
		}

		public static readonly Stance[] Stances =
		{
			new Stance( 0, new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, -71.57f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -16.34f, 0.11f, -11.96f ) ),
			new Stance( 1, new Quaternion( 0.00449f, 0.04319f, -0.00006f, 0.99906f ), new Vector3( 0.01f, -0.00f, 0.08f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.39f, -0.75f, 0.09f ) ),
			new Stance( 2, new Quaternion( -0.00484f, -0.00100f, -0.13042f, 0.99145f ), new Vector3( -0.46f, 0.16f, 0.02f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -12.59f, 1.54f, 2.79f ) ),
			new Stance( 3, new Quaternion( 0.00709f, 0.00172f, 0.15938f, 0.98719f ), new Vector3( 0.60f, 0.00f, -0.08f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( 0.00f, 4.48f, 0.00f ) ),
			new Stance( 4, new Quaternion( 0.62492f, -0.02743f, -0.20279f, 0.75339f ), new Vector3( -0.49f, -3.94f, -2.45f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.04f, 4.82f, -0.18f ) ),
			new Stance( 5, new Quaternion( -0.20541f, -0.61249f, 0.51357f, 0.56472f ), new Vector3( -5.79f, -5.56f, -14.83f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -5.65f, 2.08f, -35.86f ) ),
			new Stance( 6, new Quaternion( -0.00000f, 0.20901f, -0.00000f, 0.97791f ), new Vector3( -0.00f, -0.00f, 0.00f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -13.74f, 0.00f, -41.82f ) ),
			new Stance( 7, new Quaternion( -0.00000f, 0.40866f, 0.00000f, 0.91269f ), new Vector3( 0.00f, 0.00f, -0.00f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -4.05f, 0.00f, -8.81f ) ),
			new Stance( 8, new Quaternion( -0.00000f, 0.18709f, 0.00000f, 0.98234f ), new Vector3( 0.00f, -0.00f, -0.00f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -8.05f, 0.05f, -11.40f ) ),
			new Stance( 11, new Quaternion( -0.00422f, 0.04325f, 0.00008f, 0.99906f ), new Vector3( 0.01f, 0.00f, 0.08f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.33f, 1.37f, 0.08f ) ),
			new Stance( 12, new Quaternion( 0.00438f, -0.00111f, 0.12949f, 0.99157f ), new Vector3( -0.41f, -0.20f, 0.03f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -12.65f, -1.52f, 2.79f ) ),
			new Stance( 13, new Quaternion( 0.07497f, -0.01187f, -0.21324f, 0.97405f ), new Vector3( 1.35f, 0.70f, -0.33f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( 0.00f, -4.48f, 0.00f ) ),
			new Stance( 14, new Quaternion( -0.68235f, -0.04636f, 0.24730f, 0.68636f ), new Vector3( -0.83f, 2.58f, -1.93f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.04f, -4.82f, -0.18f ) ),
			new Stance( 15, new Quaternion( 0.20615f, -0.61316f, -0.51310f, 0.56415f ), new Vector3( -5.77f, 5.56f, -14.85f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -5.67f, -2.06f, -35.85f ) ),
			new Stance( 16, new Quaternion( 0.00000f, 0.20901f, 0.00003f, 0.97791f ), new Vector3( -0.00f, 0.00f, -0.01f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -15.23f, 0.02f, -42.36f ) ),
			new Stance( 17, new Quaternion( -0.00468f, 0.40774f, -0.01785f, 0.91291f ), new Vector3( 0.01f, -0.01f, -0.01f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -7.48f, 0.02f, -10.13f ) ),
			new Stance( 18, new Quaternion( -0.00635f, 0.18797f, 0.01730f, 0.98200f ), new Vector3( -0.04f, -0.08f, -0.02f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -8.63f, -0.02f, -11.03f ) ),
			new Stance( 21, new Quaternion( -0.00000f, 0.03322f, 0.00000f, 0.99945f ), new Vector3( -0.26f, -0.08f, -0.00f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.05f, -1.28f, 0.00f ) ),
			new Stance( 22, new Quaternion( 0.00965f, 0.00751f, -0.13017f, 0.99142f ), new Vector3( 0.62f, 0.04f, 0.05f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -14.03f, 0.45f, 0.08f ) ),
			new Stance( 23, new Quaternion( -0.00321f, 0.00196f, -0.05679f, 0.99838f ), new Vector3( 1.03f, -1.81f, -0.10f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.00f, 2.09f, 0.00f ) ),
			new Stance( 24, new Quaternion( -0.72665f, -0.10261f, 0.10045f, 0.67184f ), new Vector3( -0.98f, -2.41f, -0.59f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.00f, 2.51f, -0.19f ) ),
			new Stance( 25, new Quaternion( 0.81705f, -0.06926f, -0.02220f, 0.57197f ), new Vector3( -1.40f, -18.53f, 17.54f ), new Quaternion( -0.05602f, -0.20906f, -0.25268f, 0.94303f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -8.76f, 3.40f, -5.75f ) ),
			new Stance( 26, new Quaternion( 0.00000f, 0.00969f, -0.00000f, 0.99995f ), new Vector3( 22.07f, -0.00f, 6.71f ), new Quaternion( -0.00000f, -0.42262f, 0.00000f, 0.90631f ), new Vector3( -745.20f, 0.00f, -688.06f ), new Vector3( 331.37f, 1.14f, -1154.34f ) ),
			new Stance( 31, new Quaternion( 0.00000f, 0.03322f, -0.00000f, 0.99945f ), new Vector3( -0.26f, 0.08f, -0.00f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.05f, 1.28f, 0.00f ) ),
			new Stance( 32, new Quaternion( -0.00965f, 0.00751f, 0.13017f, 0.99142f ), new Vector3( 0.62f, -0.04f, 0.05f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -14.03f, -0.45f, 0.08f ) ),
			new Stance( 33, new Quaternion( 0.00321f, 0.00196f, 0.05679f, 0.99838f ), new Vector3( 1.03f, 1.81f, -0.10f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.00f, -2.09f, 0.00f ) ),
			new Stance( 34, new Quaternion( 0.72665f, -0.10261f, -0.10045f, 0.67184f ), new Vector3( -0.98f, 2.41f, -0.59f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -0.00f, -2.51f, -0.19f ) ),
			new Stance( 35, new Quaternion( -0.81705f, -0.06926f, 0.02220f, 0.57197f ), new Vector3( -1.40f, 18.53f, 17.54f ), new Quaternion( 0.05602f, -0.20906f, 0.25268f, 0.94303f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Vector3( -8.73f, -3.43f, -5.54f ) ),
			new Stance( 36, new Quaternion( -0.00000f, 0.00969f, 0.00000f, 0.99995f ), new Vector3( 22.07f, 0.00f, 6.71f ), new Quaternion( 0.00000f, -0.42262f, -0.00000f, 0.90631f ), new Vector3( -745.20f, 0.00f, -688.06f ), new Vector3( 331.37f, -1.14f, -1154.34f ) ),
			new Stance( 42, new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 0.00f ), new Quaternion( 0.00000f, 0.00000f, 0.00000f, 1.00000f ), new Vector3( 0.00f, 0.00f, 14.00f ), new Vector3( 1.64f, -0.08f, 1.00f ) ),
		};

		/// <summary>Its collision in each posture: boxes for its body, turret and four legs (centre, half extents).</summary>
		public static readonly (Vector3 Centre, Vector3 Extents)[] RunningBoxes =
		{
			(new Vector3( -14.5f, 0f, 43f ), new Vector3( 100.4f, 40.1f, 31.6f )),
			(new Vector3( -16.3f, -5.6f, 81.3f ), new Vector3( 69.1f, 48.8f, 47.8f )),
			(new Vector3( 59.9f, 53.8f, 37.5f ), new Vector3( 61.9f, 22.2f, 38.8f )),
			(new Vector3( 60.1f, -53.5f, 37.5f ), new Vector3( 61.9f, 22.3f, 38.8f )),
			(new Vector3( -88.3f, 60.2f, 40.4f ), new Vector3( 79.1f, 29.1f, 40.9f )),
			(new Vector3( -88.3f, -60.2f, 40.4f ), new Vector3( 79.1f, 29.1f, 40.9f )),
		};

		public static readonly (Vector3 Centre, Vector3 Extents)[] StandingBoxes =
		{
			(new Vector3( -14.5f, 0f, 114.6f ), new Vector3( 100.4f, 40.1f, 31.6f )),
			(new Vector3( -16.3f, -5.6f, 166.9f ), new Vector3( 69.1f, 48.8f, 47.8f )),
			(new Vector3( 4.4f, 47.6f, 70.4f ), new Vector3( 32.6f, 20.2f, 70.4f )),
			(new Vector3( 4.4f, -47.6f, 70.4f ), new Vector3( 32.6f, 20.2f, 70.4f )),
			(new Vector3( -63.5f, 59.9f, 75.5f ), new Vector3( 51.8f, 40.0f, 77.0f )),
			(new Vector3( -63.5f, -59.9f, 75.5f ), new Vector3( 51.8f, 40.0f, 77.0f )),
		};
	}
}
