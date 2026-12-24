using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A game's display text in one language, every one of its text tables merged (<see cref="LangFile"/>; the first entry
	/// for a hash wins, and the tables' ids don't collide but in the consoles' system tables, which are left out). The
	/// Phantom Pain: /Assets/tpp/lang/ui/&lt;table&gt;.&lt;lang&gt;.lng2 (and a few .lng), 36 tables in eng, fre, ger, ita,
	/// jpn, por, rus and spa. Ground Zeroes: /Assets/tpp/lang/ui/gz/&lt;table&gt;.lng#&lt;lang&gt;, 17 tables, French and
	/// German as fra and deu. Engine-neutral.
	/// </summary>
	public static class LangTables
	{
		/// <summary>The Phantom Pain's language suffixes.</summary>
		public static readonly string[] Languages = { "eng", "fre", "ger", "ita", "jpn", "por", "rus", "spa" };

		/// <summary>
		/// The game's suffix for a language code (s&amp;box's "fr", "pt-br", or the game's own "fre", "fra"): English for
		/// any language the game doesn't have.
		/// </summary>
		public static string SuffixFor( string code, bool groundZeroes )
		{
			string wanted = code?.Trim().ToLowerInvariant() ?? "";
			string ours;
			if ( Array.IndexOf( Languages, wanted ) >= 0 ) ours = wanted;
			else if ( wanted == "fra" ) ours = "fre";
			else if ( wanted == "deu" ) ours = "ger";
			else
				switch ( wanted.Length >= 2 ? wanted.Substring( 0, 2 ) : wanted )
				{
					case "fr": ours = "fre"; break;
					case "de": ours = "ger"; break;
					case "it": ours = "ita"; break;
					case "ja": ours = "jpn"; break;
					case "pt": ours = "por"; break;
					case "ru": ours = "rus"; break;
					case "es": ours = "spa"; break;
					default: ours = "eng"; break;
				}
			if ( groundZeroes && ours == "fre" ) return "fra";
			if ( groundZeroes && ours == "ger" ) return "deu";
			return ours;
		}

		/// <summary>The inner paths of every one of the game's text tables in a language, in name order.</summary>
		public static List<string> Paths( PackageIndex packages, bool groundZeroes, string suffix )
		{
			var paths = new SortedSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var extension in new[] { "lng2", "lng" } )
				foreach ( var file in packages.WithExtension( extension ) )
				{
					string path = file.Path;
					bool ours = groundZeroes
						? path.StartsWith( "/Assets/tpp/lang/ui/gz/", StringComparison.OrdinalIgnoreCase ) && path.EndsWith( "#" + suffix, StringComparison.OrdinalIgnoreCase )
						: path.StartsWith( "/Assets/tpp/lang/ui/", StringComparison.OrdinalIgnoreCase ) && !path.StartsWith( "/Assets/tpp/lang/ui/gz/", StringComparison.OrdinalIgnoreCase )
							&& path.EndsWith( "." + suffix + "." + extension, StringComparison.OrdinalIgnoreCase );
					// The consoles' system tables share ids with the PC's and say other things
					if ( !ours || path.IndexOf( "_system_ps", StringComparison.OrdinalIgnoreCase ) >= 0 || path.IndexOf( "_system_x", StringComparison.OrdinalIgnoreCase ) >= 0 ) continue;
					paths.Add( path );
				}
			return new List<string>( paths );
		}

		/// <summary>Every entry of the language's tables, by its id's hash; <paramref name="problem"/> hears of tables that don't read.</summary>
		public static Dictionary<uint, string> Load( PackageIndex packages, bool groundZeroes, string suffix, Action<string, string> problem = null )
		{
			var merged = new Dictionary<uint, string>();
			foreach ( var path in Paths( packages, groundZeroes, suffix ) )
			{
				try
				{
					if ( !packages.TryGet( path, out var file ) ) continue;
					foreach ( var entry in LangFile.Read( packages.Read( file ) ).Entries )
						if ( !merged.ContainsKey( entry.Key ) ) merged.Add( entry.Key, entry.Value );
				}
				// (a read can fail too: the drive gone, or the archive closed by a re-mount)
				catch ( Exception e ) when ( e is System.IO.IOException || e is ObjectDisposedException || e is IndexOutOfRangeException || e is ArgumentException )
				{
					problem?.Invoke( path, e.Message );
				}
			}
			return merged;
		}

		/// <summary>A lang id's hash, or the hash itself given as 8 hex digits; 0 for nothing.</summary>
		public static uint HashOf( string idOrHash )
		{
			if ( string.IsNullOrEmpty( idOrHash ) ) return 0;
			if ( idOrHash.Length == 8 && uint.TryParse( idOrHash, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hash ) ) return hash;
			return LangFile.StrCode32( idOrHash );
		}

		static readonly Regex Glyph = new Regex( @"<I=G=([^>]*)>" ), Coloured = new Regex( @"<I=C=[^|>]*\|([^>]*)>" ), Other = new Regex( @"<I=[^>]*>" );

		/// <summary>
		/// The text without the game's tags: a coloured run ("&lt;I=C=colour|words&gt;") keeps its words; a button glyph
		/// ("&lt;I=G=HOLD&gt;") becomes its action in brackets ("[HOLD]"); any other tag goes.
		/// </summary>
		public static string Plain( string text )
		{
			if ( string.IsNullOrEmpty( text ) || text.IndexOf( "<I=", StringComparison.Ordinal ) < 0 ) return text;
			text = Coloured.Replace( text, "$1" );
			text = Glyph.Replace( text, "[$1]" );
			return Other.Replace( text, "" );
		}
	}
}
