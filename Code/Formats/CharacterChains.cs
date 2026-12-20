using System;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Characters the game puts together from several copies of one model, joined end to end: the Lord of Dust is four
	/// kij0 segments (npc_gameobject_kaiju.fox2: SsdKaiju, totalCount 4), each one's CNP_BACK (on its tail chain) on the
	/// next one's CNP_FRONT (on its spine chain). The game links them in code; the mount stands the copies in a row, and
	/// when the head walks the others follow its trail, each one's front joint kept on the back joint before it.
	/// </summary>
	public static class CharacterChains
	{
		/// <summary>
		/// How many copies make the character, how far apart they stand at first (inches along the model's back, -X), the
		/// joints each hangs on the next by (as connection points on their bones), and where those joints are in the
		/// standing idle (inches along the model's front, +X; used until the bones are posed).
		/// </summary>
		public readonly struct Chain
		{
			public readonly int Count;
			public readonly float Spacing;
			public readonly MuzzlePoint Front, Back;
			public readonly float FrontRest, BackRest;
			public Chain( int count, float spacing, MuzzlePoint front, MuzzlePoint back, float frontRest, float backRest )
			{
				Count = count;
				Spacing = spacing;
				Front = front;
				Back = back;
				FrontRest = frontRest;
				BackRest = backRest;
			}
		}

		/// <summary>
		/// The chain for a character id, or null. Lord of Dust (kij0_main0_def.fcnp): CNP_FRONT 2.27 m ahead of
		/// SKL_109_SPINE, CNP_BACK 2.27 m behind SKL_104_TAIL. In Kaiju_layers' standing idle they are 1976 in (50.2 m) apart
		/// with the bind pose's (2102 in) between them averaged in, about 920 in ahead of and 1020 in behind the root; in its
		/// walk (#3) 1890 to 1960 in apart and level within 3 m of the next segment's.
		/// </summary>
		public static Chain? Find( string recipeId )
		{
			if ( recipeId == null ) return null;
			var name = recipeId.Substring( recipeId.LastIndexOf( '/' ) + 1 );
			if ( name.StartsWith( "kij0_", StringComparison.Ordinal ) ) return new Chain( 4, 1976f, KaijuFront, KaijuBack, 920f, -1020f );
			return null;
		}

		static readonly MuzzlePoint KaijuFront = new MuzzlePoint
		{
			Name = "front joint", Bone = "SKL_109_SPINE", Offset = new System.Numerics.Vector3( 0f, 0f, 2.27f ), Chain = new[] { "kij0_main0_def#CNP_FRONT" },
		};

		static readonly MuzzlePoint KaijuBack = new MuzzlePoint
		{
			Name = "back joint", Bone = "SKL_104_TAIL", Offset = new System.Numerics.Vector3( 0f, 0f, -2.27f ), Chain = new[] { "kij0_main0_def#CNP_BACK" },
		};
	}
}
