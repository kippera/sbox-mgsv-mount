// Generated from the S5 animation research (docs/SURVIVE_RESEARCH.md, "S5 Weapons"): the stored path hashes, frame
// counts (60 a second) and hit windows of Metal Gear Survive's player weapon clips in SsdPlayer_layers.mtar, picked as
// the game's player code picks them (mgv.exe). Numbers only; do not edit by hand.
namespace FoxEngine.Formats
{
	public static partial class SurviveWeaponClips
	{
		/// <summary>One-handed weapons (EQP_TYPE_Slash).</summary>
		public static readonly SurviveMeleeClips Slash = new SurviveMeleeClips
		{
			Draw = new SurviveClip( 0xfc527b1ddbc3d5caUL, 30, null, null ),
			Holster = new SurviveClip( 0xfc537e0746d44398UL, 30, null, null ),
			Idle = new SurviveClip( 0xfc515d9264bd08b5UL, 50, null, null ),
			Combo = new[] { new SurviveClip( 0xfc5052a929465c65UL, 90, new[] { 20, 26 }, new[] { 18, 21 } ), new SurviveClip( 0xfc50673bb5897c8eUL, 102, new[] { 30, 37 }, new[] { 29, 32 } ), new SurviveClip( 0xfc52f9d23b4c2414UL, 108, new[] { 40, 45 }, new[] { 39, 40 } ) },
			StepCombo = new[] { new SurviveClip( 0xfc50c526589ed6f6UL, 100, new[] { 18, 24 }, new[] { 17, 20 } ), new SurviveClip( 0xfc52240d78a2f3a9UL, 110, new[] { 27, 34 }, new[] { 26, 29 } ), new SurviveClip( 0xfc50f2709390498aUL, 140, new[] { 57, 64 }, new[] { 56, 59 } ) },
			Specials = new[] { new SurviveClip( 0xfc537599b91731dcUL, 210, new[] { 65, 71, 102, 111, 138, 145 }, new[] { 64, 66, 101, 104, 137, 139 } ), new SurviveClip( 0xfc5315db81c8e9a6UL, 74, new[] { 18, 21 }, new[] { 17, 19 } ), new SurviveClip( 0xfc518e7bdb698156UL, 110, new[] { 14, 17 }, null ), new SurviveClip( 0xfc50eb863ba77088UL, 110, new[] { 29, 35 }, new[] { 28, 31 } ), new SurviveClip( 0xfc51be9c23030fb1UL, 90, new[] { 27, 34 }, new[] { 26, 29 } ) },
			ChargeStart = new SurviveClip( 0xfc5149d6b7f71930UL, 60, null, null ),
			ChargeLoop = new SurviveClip( 0xfc53eaf2995149a4UL, 40, null, null ),
			ChargeHold = new SurviveClip( 0xfc53298fd4583386UL, 40, null, null ),
			ChargeCancel = new SurviveClip( 0xfc50c8788da16f41UL, 30, null, null ),
		};

		/// <summary>Two-handed weapons (EQP_TYPE_Slash_Two).</summary>
		public static readonly SurviveMeleeClips SlashTwo = new SurviveMeleeClips
		{
			Draw = new SurviveClip( 0xfc51d9defad36bc2UL, 50, null, null ),
			Holster = new SurviveClip( 0xfc53b024fdef86d2UL, 54, null, null ),
			Idle = new SurviveClip( 0xfc51d361d2fef5fdUL, 90, null, null ),
			Combo = new[] { new SurviveClip( 0xfc50155fd36d2a9fUL, 245, new[] { 73, 81 }, new[] { 74, 77 } ), new SurviveClip( 0xfc53599f0f808914UL, 140, new[] { 33, 42 }, new[] { 34, 36 } ), new SurviveClip( 0xfc51c4f348e69cedUL, 230, new[] { 65, 72 }, new[] { 65, 69 } ) },
			StepCombo = new[] { new SurviveClip( 0xfc50e1ba29eb4369UL, 245, new[] { 91, 100 }, new[] { 91, 95 } ), new SurviveClip( 0xfc53b648403f8bb9UL, 170, new[] { 25, 32 }, new[] { 25, 29 } ), new SurviveClip( 0xfc5251b50801f5efUL, 214, new[] { 54, 62 }, new[] { 54, 58 } ) },
			Specials = new[] { new SurviveClip( 0xfc50933ffd57e202UL, 214, new[] { 41, 45, 129, 149 }, new[] { 41, 43, 134, 141 } ), new SurviveClip( 0xfc52cf4d8c21e585UL, 245, new[] { 29, 41, 49, 60 }, new[] { 51, 58 } ), new SurviveClip( 0xfc5158b8488e3ceaUL, 160, new[] { 13, 17 }, null ), new SurviveClip( 0xfc53ff9af88fd0b2UL, 180, new[] { 26, 35 }, new[] { 25, 30 } ), new SurviveClip( 0xfc52071bd708eeb2UL, 120, new[] { 39, 44 }, new[] { 39, 40 } ) },
			ChargeStart = new SurviveClip( 0xfc5139d96d8b7c22UL, 125, null, null ),
			ChargeLoop = new SurviveClip( 0xfc516a460087e5ceUL, 70, null, null ),
			ChargeHold = new SurviveClip( 0xfc500ae49c33e10dUL, 90, null, null ),
			ChargeCancel = new SurviveClip( 0xfc5191726cd82741UL, 36, null, null ),
		};

		/// <summary>Hammers (EQP_TYPE_Hammer).</summary>
		public static readonly SurviveMeleeClips Hammer = new SurviveMeleeClips
		{
			Draw = new SurviveClip( 0xfc53935dd6d6d5a9UL, 60, null, null ),
			Holster = new SurviveClip( 0xfc529ae241601ed7UL, 70, null, null ),
			Idle = new SurviveClip( 0xfc519b29cf164707UL, 98, null, null ),
			Combo = new[] { new SurviveClip( 0xfc5125da694ae907UL, 341, new[] { 113, 124 }, new[] { 110, 116 } ), new SurviveClip( 0xfc52e797a8f5aa05UL, 260, new[] { 90, 104 }, new[] { 89, 94 } ), new SurviveClip( 0xfc521ddacbf7f6b1UL, 360, new[] { 162, 175 }, new[] { 165, 169 } ) },
			StepCombo = new[] { new SurviveClip( 0xfc50ab6528509f4aUL, 370, new[] { 132, 142 }, new[] { 131, 137 } ), new SurviveClip( 0xfc525137598b6a21UL, 270, new[] { 106, 115 }, new[] { 103, 110 } ), new SurviveClip( 0xfc51b12b9d4def17UL, 370, new[] { 180, 187 }, new[] { 176, 181 } ) },
			Specials = new[] { new SurviveClip( 0xfc5081cd667b35beUL, 492, new[] { 104, 127, 191, 210, 260, 265 }, new[] { 102, 111, 189, 195, 257, 262 } ), new SurviveClip( 0xfc5159ac2fe72b52UL, 402, new[] { 87, 95, 178, 185 }, new[] { 87, 90, 178, 181 } ), new SurviveClip( 0xfc511b718a7d4b14UL, 240, new[] { 19, 22 }, null ), new SurviveClip( 0xfc52489ecf31967aUL, 295, new[] { 56, 66 }, new[] { 55, 61 } ), new SurviveClip( 0xfc5023c2f9d6070eUL, 260, new[] { 38, 42 }, new[] { 37, 38 } ) },
			ChargeStart = new SurviveClip( 0xfc53e930c4a146a7UL, 120, null, null ),
			ChargeLoop = new SurviveClip( 0xfc52c3347546479dUL, 60, null, null ),
			ChargeHold = new SurviveClip( 0xfc5291aad0090660UL, 98, null, null ),
			ChargeCancel = new SurviveClip( 0xfc5211eea5c2b954UL, 60, null, null ),
		};

		/// <summary>Spears (EQP_TYPE_Thrust_Two).</summary>
		public static readonly SurviveMeleeClips ThrustTwo = new SurviveMeleeClips
		{
			Draw = new SurviveClip( 0xfc51f8f0f7d968acUL, 35, null, null ),
			Holster = new SurviveClip( 0xfc510af6f00b6bfbUL, 30, null, null ),
			Idle = new SurviveClip( 0xfc517cf9c83fb97bUL, 140, null, null ),
			Combo = new[] { new SurviveClip( 0xfc5077dc8e9defa7UL, 115, new[] { 43, 47 }, new[] { 43, 43 } ), new SurviveClip( 0xfc51a3c373cbda36UL, 110, new[] { 37, 44 }, new[] { 37, 37 } ), new SurviveClip( 0xfc5008742038b8faUL, 165, new[] { 67, 72 }, new[] { 68, 68 } ) },
			StepCombo = new[] { new SurviveClip( 0xfc53b17345ef7310UL, 150, new[] { 43, 49 }, new[] { 43, 43 } ), new SurviveClip( 0xfc51965c7786c5c5UL, 135, new[] { 41, 45 }, new[] { 41, 41 } ), new SurviveClip( 0xfc51ac65f6e5d49dUL, 150, new[] { 59, 63 }, new[] { 59, 59 } ) },
			Specials = new[] { new SurviveClip( 0xfc50813f74865262UL, 188, new[] { 52, 55, 65, 68, 88, 91 }, new[] { 51, 53, 65, 67, 88, 90 } ), new SurviveClip( 0xfc51017ca83501edUL, 182, new[] { 15, 29, 32, 41, 71, 78 }, new[] { 70, 73 } ), new SurviveClip( 0xfc5350fb2e50e25eUL, 110, new[] { 11, 14 }, null ), new SurviveClip( 0xfc5159815c722a48UL, 120, new[] { 13, 19 }, new[] { 13, 13 } ), new SurviveClip( 0xfc504e4daf70f68cUL, 110, new[] { 40, 49 }, new[] { 40, 43 } ) },
			ChargeStart = new SurviveClip( 0xfc52342ac4304996UL, 20, null, null ),
			ChargeLoop = new SurviveClip( 0xfc52342ac4304996UL, 20, null, null ),
			ChargeHold = new SurviveClip( 0xfc501a61da4ea5d5UL, 140, null, null ),
			ChargeCancel = new SurviveClip( 0xfc52314fcf35c10dUL, 42, null, null ),
		};

		/// <summary>Bows (EQP_TYPE_Bow).</summary>
		public static readonly SurviveBowClips Bow = new SurviveBowClips
		{
			Ready = new SurviveClip( 0xfc524810e5433eaaUL, 32, null, null ),
			Draw = new SurviveClip( 0xfc5323bbb5d5dc02UL, 68, null, null ),
			Hold = new SurviveClip( 0xfc52dde343ff136cUL, 150, null, null ),
			Release = new SurviveClip( 0xfc5105f78e997071UL, 35, null, null ),
			Recover = new SurviveClip( 0xfc516e04c4711da3UL, 47, null, null ),
		};
	}
}
