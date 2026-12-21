using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>Where a hit on a Survive creature landed, for its defence (<see cref="SurviveVitals.DefenseFor"/>).</summary>
	public enum SurviveBodyPart { Body, Head, ArmLeft, ArmRight, Legs }

	/// <summary>
	/// A weak point the game places by hand (its .tgt hit volumes, or where the mesh can't tell): a box (or a sphere when
	/// <see cref="Radius"/> is above 0) on a bone, in Fox space: metres, +Y up, +Z forward, the offset from the bone's
	/// bind position (bind rotations are the identity, so that is model space moved to the bone), the size full extents.
	/// </summary>
	public sealed class SurviveWeakPoint
	{
		public string Name, Bone;
		public Vector3 Offset, Size;
		public float Radius;

		/// <summary>True for a crystal, a sac or a brain (×2 by default); false for an ordinary head (×1.5).</summary>
		public bool VeryWeak;

		/// <summary>Where it comes from, for the probe and the docs.</summary>
		public string Source;
	}

	/// <summary>
	/// The health and defence of one kind of Survive creature, from the game's SsdNpcLevelParameters.param (decoded:
	/// Blowfish-ECB with a key held in mgv.exe, then zlib, then JSON; see docs/SURVIVE_RESEARCH.md, "Health and weak
	/// points"). The decoded values are written down here; the mount ships no decoder. Defence works as the game's
	/// numbers say: damage × 1000 / defence (1000 is normal; the insects' 0 is taken as normal).
	/// </summary>
	public sealed class SurviveVitals
	{
		/// <summary>Our name for the kind ("wanderer", "shell", "gluttony" ...).</summary>
		public string Id;

		/// <summary>The table entry the numbers come from ("Zombie.baseParam_shell"), or why there is none.</summary>
		public string Source;

		/// <summary>Life at level 1; 0 for one the game gives no life (it can't be killed).</summary>
		public float Life;

		/// <summary>The game's "Zombie" types scale their life 3% a level, every other type 5%.</summary>
		public bool Zombie;

		/// <summary>Defence of the body, and of the head, arms and legs where the game sets them apart (0: as the body).</summary>
		public float Defense = 1000, DefenseHead, DefenseArmLeft, DefenseArmRight, DefenseLegs;

		/// <summary>True when the life is our guess (not in the game's table).</summary>
		public bool Guess;

		/// <summary>A machine or one in armour plate: its hit areas are metal (sparks, not blood).</summary>
		public bool Metal;

		/// <summary>One of the huge ones (a statue on boxes on its bones): weak points are tested by where a hit lands, not by model hitboxes.</summary>
		public bool Boss;

		/// <summary>A wanderer on the human rig: its glowing crystals and sacs (emissive meshes) are its very weak points.</summary>
		public bool CrystalsFromMesh;

		/// <summary>Weak points placed by hand; for a wanderer, used only when its model shows no glowing mesh.</summary>
		public readonly List<SurviveWeakPoint> WeakPoints = new List<SurviveWeakPoint>();

		public bool Killable => Life > 0;

		public const int MinLevel = 1, MaxLevel = 99;

		/// <summary>Life at <paramref name="level"/> (1 to 99): the table's lifeRate is 100 + 3 (zombies) or 5 (the rest) per level above 1, in percent.</summary>
		public float LifeAt( int level )
		{
			level = Math.Clamp( level, MinLevel, MaxLevel );
			int rate = 100 + ( Zombie ? 3 : 5 ) * ( level - 1 );
			return Life * rate / 100f;
		}

		/// <summary>The defence a part is hit with (never below 1).</summary>
		public float DefenseFor( SurviveBodyPart part )
		{
			float value = part switch
			{
				SurviveBodyPart.Head => DefenseHead,
				SurviveBodyPart.ArmLeft => DefenseArmLeft,
				SurviveBodyPart.ArmRight => DefenseArmRight,
				SurviveBodyPart.Legs => DefenseLegs,
				_ => 0,
			};
			if ( value <= 0 ) value = Defense;
			return value <= 0 ? 1000 : value;
		}

		/// <summary>The damage multiplier for a part: 1000 / its defence.</summary>
		public float DefenseScale( SurviveBodyPart part ) => 1000f / DefenseFor( part );

		public override string ToString() => $"{Id}: life {Life}{( Guess ? " (guess)" : "" )}, defence {Defense}, {Source}";

		// Hitbox tags shared by the model (SurviveHitboxes) and the damage code. Not "head": the sandbox game doubles any
		// NPC hit tagged "head" (its headshot rule), which would stack on the weak-point multipliers
		public const string TagHead = "ssd_head", TagBody = "ssd_body", TagArmLeft = "ssd_arm_l", TagArmRight = "ssd_arm_r", TagLegs = "ssd_leg",
			TagWeak = "weak", TagVeryWeak = "veryweak";

		/// <summary>The part a ragdoll body (<see cref="RagdollBody.Role"/>) is hit as; a creature's shape-picked parts are its body.</summary>
		public static SurviveBodyPart PartFor( string role ) => role switch
		{
			"head" => SurviveBodyPart.Head,
			"upperarm_l" or "forearm_l" or "hand_l" => SurviveBodyPart.ArmLeft,
			"upperarm_r" or "forearm_r" or "hand_r" => SurviveBodyPart.ArmRight,
			"thigh_l" or "calf_l" or "foot_l" or "thigh_r" or "calf_r" or "foot_r" => SurviveBodyPart.Legs,
			_ => SurviveBodyPart.Body,
		};

		/// <summary>The hitbox tag of a part.</summary>
		public static string TagFor( SurviveBodyPart part ) => part switch
		{
			SurviveBodyPart.Head => TagHead,
			SurviveBodyPart.ArmLeft => TagArmLeft,
			SurviveBodyPart.ArmRight => TagArmRight,
			SurviveBodyPart.Legs => TagLegs,
			_ => TagBody,
		};

		static readonly Dictionary<string, SurviveVitals> byCode = new Dictionary<string, SurviveVitals>( StringComparer.OrdinalIgnoreCase );
		static readonly List<SurviveVitals> all = new List<SurviveVitals>();

		public static IReadOnlyList<SurviveVitals> All => all;

		/// <summary>The kind called <paramref name="id"/>, or null.</summary>
		public static SurviveVitals Get( string id ) => id == null ? null : all.Find( v => string.Equals( v.Id, id, StringComparison.OrdinalIgnoreCase ) );

		/// <summary>
		/// The kind of a Survive character by its main model's code ("zmb4" of ".../zmb4_main0_def.fmdl"), or null (people,
		/// animals). "zmb1" is matched whole, not as the start of zmb10 to zmb12; another zmb is a plain wanderer.
		/// </summary>
		public static SurviveVitals Find( CharacterRecipe recipe )
		{
			if ( recipe == null || recipe.Models.Count == 0 ) return null;
			string model = recipe.Models[0];
			int slash = model.LastIndexOf( '/' );
			string stem = slash >= 0 ? model.Substring( slash + 1 ) : model;
			int bar = stem.IndexOf( '_' );
			string code = bar > 0 ? stem.Substring( 0, bar ) : stem;
			if ( byCode.TryGetValue( code, out var vitals ) ) return vitals;
			return code.StartsWith( "zmb", StringComparison.OrdinalIgnoreCase ) ? Get( "wanderer" ) : null;
		}

		static SurviveVitals Add( string id, string source, float life, bool zombie, params string[] codes )
		{
			var vitals = new SurviveVitals { Id = id, Source = source, Life = life, Zombie = zombie };
			all.Add( vitals );
			foreach ( var code in codes ) byCode[code] = vitals;
			return vitals;
		}

		static SurviveWeakPoint Point( string name, string bone, Vector3 offset, Vector3 size, bool veryWeak, string source, float radius = 0 ) =>
			new SurviveWeakPoint { Name = name, Bone = bone, Offset = offset, Size = size, VeryWeak = veryWeak, Source = source, Radius = radius };

		/// <summary>A weak point given as a centre in bind-pose model space (the waist at the origin) on <paramref name="bone"/> at <paramref name="bind"/>.</summary>
		static SurviveWeakPoint Crystal( string name, string bone, Vector3 bind, Vector3 centre, Vector3 size ) =>
			Point( name, bone, centre - bind, size, true, "glowing mesh bounds (fallback when the model shows none)" );

		static SurviveVitals()
		{
			// Wanderers: SsdNpcLevelParameters "Zombie" (life at level 1; defense per part, 1000 normal)
			var headBind = new Vector3( 0, 0.534f, -0.015f );
			var chestBind = new Vector3( 0, 0.154f, 0 );
			var wanderer = Add( "wanderer", "Zombie.baseParam_normal", 240, true, "zmb4" );
			wanderer.CrystalsFromMesh = true;
			wanderer.WeakPoints.Add( Crystal( "head crystal", "SKL_004_HEAD", headBind, new Vector3( 0.002f, 0.600f, 0.042f ), new Vector3( 0.10f, 0.22f, 0.14f ) ) );
			wanderer.WeakPoints.Add( Crystal( "back crystal", "SKL_002_CHEST", chestBind, new Vector3( 0, 0.438f, -0.118f ), new Vector3( 0.13f, 0.18f, 0.09f ) ) );
			Add( "pack", "Zombie.baseParam_pack", 240, true, "zmb10" ).CrystalsFromMesh = true;
			Add( "wcs", "Zombie.baseParam_wcs", 240, true, "zmb11" ).CrystalsFromMesh = true;
			Add( "xof", "Zombie.baseParam_xof", 240, true, "zmb12" ).CrystalsFromMesh = true;
			// zmb7 ("Armored wanderer" and "Armored gunner"): the armour entry, defence 5000 all over
			var armoured = Add( "armoured", "Zombie.baseParam_armor", 600, true, "zmb7" );
			armoured.Defense = 5000;
			armoured.Metal = true;
			armoured.CrystalsFromMesh = true;
			// Shell: the crystal arm (the right) defends 10x, the legs 2x
			var shellHead = new Vector3( 0, 0.762f, -0.021f );
			var shellChest = new Vector3( 0, 0.217f, 0 );
			var shell = Add( "shell", "Zombie.baseParam_shell", 960, true, "zmb1" );
			shell.DefenseArmRight = 10000;
			shell.DefenseLegs = 2000;
			shell.CrystalsFromMesh = true;
			shell.WeakPoints.Add( Crystal( "head crystal", "SKL_004_HEAD", shellHead, new Vector3( -0.008f, 0.953f, 0.007f ), new Vector3( 0.29f, 0.39f, 0.35f ) ) );
			shell.WeakPoints.Add( Crystal( "back crystal", "SKL_002_CHEST", shellChest, new Vector3( -0.021f, 0.605f, -0.163f ), new Vector3( 0.32f, 0.28f, 0.15f ) ) );
			// The infected Seth (mbs2, and the Mk II's mbs3): the Shell's rig, the arm 50x, the legs 3x
			var seth = Add( "seth", "Zombie.baseParam_seth", 6000, true, "mbs2", "mbs3" );
			seth.DefenseArmRight = 50000;
			seth.DefenseLegs = 3000;
			seth.CrystalsFromMesh = true;
			seth.WeakPoints.AddRange( shell.WeakPoints );
			var dasher = Add( "dasher", "Zombie.baseParam_dash", 480, true, "zmb5" );
			dasher.CrystalsFromMesh = true;
			dasher.WeakPoints.Add( Crystal( "head crystal", "SKL_004_HEAD", headBind, new Vector3( 0.003f, 0.655f, 0.138f ), new Vector3( 0.21f, 0.26f, 0.55f ) ) );
			dasher.WeakPoints.Add( Crystal( "back crystal", "SKL_002_CHEST", chestBind, new Vector3( 0.012f, 0.309f, -0.118f ), new Vector3( 0.38f, 0.46f, 0.15f ) ) );
			var bomber = Add( "bomber", "Zombie.baseParam_bom", 720, true, "zmb2" );
			bomber.CrystalsFromMesh = true;
			bomber.WeakPoints.Add( Crystal( "head sac", "SKL_050_NECK", new Vector3( 0, 0.734f, -0.015f ), new Vector3( 0.004f, 0.841f, 0.011f ), new Vector3( 1.22f, 0.92f, 1.22f ) ) );
			bomber.WeakPoints.Add( Crystal( "back sac", "SKL_002_CHEST", chestBind, new Vector3( 0.033f, 0.409f, -0.374f ), new Vector3( 0.32f, 0.34f, 0.17f ) ) );

			// Creatures (life only; their defence is 0 in the table, taken as normal)
			Add( "spider", "Spider.baseParam", 100, false, "isc2" );
			Add( "mimic", "Mimic.baseParam", 160, false, "isc0" );
			Add( "sirencamera", "SirenCamera.baseParam", 160, false, "isc3" ).Metal = true;
			// The Gecko has no entry in the table: our guess. Its weak point is GeckoTargetDefense.tgt's "Weak_Head"
			var gecko = Add( "gecko", "none (not in SsdNpcLevelParameters: life guessed)", 4000, false, "gec0" );
			gecko.Guess = true;
			gecko.Metal = true;
			gecko.WeakPoints.Add( Point( "Weak_Head", "SKL_007_HEAD", new Vector3( 0, 0, -0.281f ), new Vector3( 0.42f, 0.35f, 0.52f ), true, "GeckoTargetDefense.tgt Weak_Head" ) );

			// Bosses. Gluttony: defence 3000; its head (bss0_main0_def.tgt "Head", a sphere on SKL_201_NECK) is weak
			var gluttony = Add( "gluttony", "Gluttony.baseParam", 20000, false, "bss0" );
			gluttony.Defense = 3000;
			gluttony.Boss = true;
			gluttony.WeakPoints.Add( Point( "Head", "SKL_201_NECK", new Vector3( 0, 0.126561f, 0.230691f ), new Vector3( 1.5f ), false, "bss0_main0_def.tgt Head", 0.75f ) );
			// Aerial: defence 3000; the four WeakPoint volumes on its head (bss1_main0_def.tgt), the glowing dome in quarters.
			// The films over them (film_life 800) are left out: the weak points are always open
			var aerial = Add( "aerial", "Aerial.baseParam", 20000, false, "bss1" );
			aerial.Defense = 3000;
			aerial.Boss = true;
			foreach ( var (name, x, z) in new[] { ("WeakPointLF", 0.503f, 0.482f), ("WeakPointRF", -0.503f, 0.482f), ("WeakPointLB", 0.503f, -0.482f), ("WeakPointRB", -0.503f, -0.482f) } )
				aerial.WeakPoints.Add( Point( name, "SKL_013_HEAD", new Vector3( x, 0.76f, z ), new Vector3( 1.3f, 2.3f, 1.3f ), true, "bss1_main0_def.tgt " + name ) );

			// No life in the game: the Lord of Dust ("Kaiju" has no life entry), and the Metal Gears and Shagohod (allied machines)
			foreach ( var (id, code) in new[] { ("lordofdust", "kij0"), ("rex", "rex0"), ("shagohod", "shh0"), ("ray", "ray0") } )
				Add( id, "none (the game gives it no life: it can't be killed)", 0, false, code ).Boss = true;
		}
	}
}
