using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The Phantom Pain's names for the player's outfits, as its R&amp;D menu shows them: each suit row's icon
	/// (ui_st_&lt;key&gt;_alp) is keyed by the body's model code, and its name id is read from tpp_item
	/// (<see cref="WeaponCatalog.ItemNamesPath"/>). The fatigues (sna0) are named by the camo their body's texture is
/// (sna0_main0: c00, olive drab; sna0_main1, with the scarf: c01, tiger stripe),
	/// the gold and silver Snake (sna9) by their camo rows; the naked Snake (sna8) has no row, and his name is the item
	/// text with <see cref="NakedName"/>'s hash. The hospital gown (sna1) and the avatar (avm0) have no name in tpp_item.
	/// </summary>
	public static class OutfitNames
	{
		/// <summary>StrCode32 of the naked Snake's name in tpp_item (its key isn't known).</summary>
		public const uint NakedName = 0x3b892a65;

		/// <summary>The R&amp;D icon keys a body's name may be under, best first ("sna4_plyf0_def_v00": sna4, sna).</summary>
		public static IEnumerable<string> Keys( string bodyStem )
		{
			if ( string.IsNullOrEmpty( bodyStem ) || bodyStem.Length < 4 ) yield break;
			string code = bodyStem.Substring( 0, 4 ).ToLowerInvariant();
			if ( code == "sna9" )
			{
				yield return bodyStem.Contains( "main1", StringComparison.OrdinalIgnoreCase ) ? "sna0_sil" : "sna0_gld";
				yield break;
			}
			// The fatigues are named by the camo their body wears: c00 olive drab, the scarf's body (main1) c01 tiger stripe
			if ( code == "sna0" ) { yield return bodyStem.Contains( "main1", StringComparison.OrdinalIgnoreCase ) ? "sna0_c01" : "sna0_c00"; yield break; }
			yield return code;
			yield return code.Substring( 0, 3 );
		}

		/// <summary>
		/// The game's name for the outfit a body stem is ("sna2_main0_def_v00": its sneaking suit), tidied to title case,
		/// or null. <paramref name="text"/> gives tpp_item's text by lang id, <paramref name="hashed"/> by hash.
		/// </summary>
		public static string For( string bodyStem, IReadOnlyDictionary<string, string> suitNames, Func<string, string> text, Func<uint, string> hashed )
		{
			if ( string.IsNullOrEmpty( bodyStem ) ) return null;
			string name = null;
			if ( suitNames != null )
				foreach ( var key in Keys( bodyStem ) )
					if ( suitNames.TryGetValue( key, out var id ) && text( id )?.Trim() is { Length: > 0 } found ) { name = found; break; }
			if ( name == null && bodyStem.StartsWith( "sna8", StringComparison.OrdinalIgnoreCase ) ) name = hashed( NakedName )?.Trim();
			return string.IsNullOrEmpty( name ) ? null : Tidy( name );
		}

		/// <summary>
		/// The menu's capitals in title case: "SV-SNEAKING SUIT" as "SV-Sneaking Suit", "SNAKE'S SUIT" as "Snake's Suit".
		/// Kept as they are: pieces of one or two letters, words with digits ("MGS1"), and a tag alone in brackets
		/// ("FATIGUES (NS)", "JUMPSUIT (EVA)").
		/// </summary>
		public static string Tidy( string text )
		{
			var builder = new System.Text.StringBuilder( text.Length );
			int start = -1;
			bool Inside( int i ) => i > 0 && i + 1 < text.Length && text[i] == '\'' && char.IsLetter( text[i - 1] ) && char.IsLetter( text[i + 1] );
			void Word( int end )
			{
				if ( start < 0 ) return;
				string word = text.Substring( start, end - start );
				bool tag = start > 0 && text[start - 1] == '(' && end < text.Length && text[end] == ')';
				bool keep = word.Length <= 2 || word.Any( char.IsDigit ) || tag;
				builder.Append( keep ? word : char.ToUpperInvariant( word[0] ) + word.Substring( 1 ).ToLowerInvariant() );
				start = -1;
			}
			for ( int i = 0; i < text.Length; i++ )
			{
				if ( char.IsLetterOrDigit( text[i] ) || Inside( i ) ) { if ( start < 0 ) start = i; continue; }
				Word( i );
				builder.Append( text[i] );
			}
			Word( text.Length );
			return builder.ToString();
		}

		/// <summary>The name with "female" or "male" for a staff member's copy ("Battle Dress, female").</summary>
		public static string Labelled( string name, string stem )
		{
			string who = stem.Contains( "_plyf", StringComparison.OrdinalIgnoreCase ) ? ", female" : stem.Contains( "_plym", StringComparison.OrdinalIgnoreCase ) ? ", male" : "";
			return name + who;
		}

		/// <summary>The menu title of a labelled name: "Sneaking Suit (sna2_main0_def_v00)".</summary>
		public static string Title( string labelled, string stem ) => $"{labelled} ({stem})";
	}
}
