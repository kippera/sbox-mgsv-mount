using System;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Characters the game puts together from several copies of one model, joined end to end: the Lord of Dust is four
	/// kij0 segments (npc_gameobject_kaiju.fox2: SsdKaiju, totalCount 4), each one's CNP_BACK (on its tail chain) on the
	/// next one's CNP_FRONT (on its spine chain). The game links them in code; the mount stands the copies in a row.
	/// </summary>
	public static class CharacterChains
	{
		/// <summary>How many copies make the character, and how far apart they stand, in inches along the model's back (-X).</summary>
		public readonly struct Chain
		{
			public readonly int Count;
			public readonly float Spacing;
			public Chain( int count, float spacing ) { Count = count; Spacing = spacing; }
		}

		/// <summary>
		/// The chain for a character id, or null. Lord of Dust: the joint balls on CNP_FRONT and CNP_BACK are 1976 in
		/// (50.2 m) apart in Kaiju_layers' standing idle, level within 2 m (bind pose: 2102 in).
		/// </summary>
		public static Chain? Find( string recipeId )
		{
			if ( recipeId == null ) return null;
			var name = recipeId.Substring( recipeId.LastIndexOf( '/' ) + 1 );
			if ( name.StartsWith( "kij0_", StringComparison.Ordinal ) ) return new Chain( 4, 1976f );
			return null;
		}
	}
}
