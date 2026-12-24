using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The game's own display text, for player addons (which carry none): <see cref="Text(string)"/> gives it by lang id
/// ("eqp_cross_item", "name_wp_1000", "info_it_12020") or by the id's StrCode32 as 8 hex digits ("83806dee"), in the
/// player's language where the game has it (English, French, German, Italian, Japanese, Portuguese, Russian, Spanish:
/// s&amp;box's choice, or <c>mgsv_text_language</c>), English for any other language and for any entry missing in it.
/// From The Phantom Pain's tables when it is mounted, else Ground Zeroes' (<see cref="LangTables"/>). Text comes raw:
/// line breaks, "%d" and the game's tags (button glyphs "&lt;I=G=HOLD&gt;", coloured runs "&lt;I=C=colour|words&gt;");
/// <see cref="Plain"/> takes the tags out. Nothing to add to a scene: call the static methods.
/// </summary>
[Title( "MGSV Game Text" ), Category( "MGSV" ), Icon( "translate" )]
public sealed class MgsvLang : Component
{
	[ConVar( "mgsv_text_language", Help = "The language MGSV's game text is shown in: eng, fre, ger, ita, jpn, por, rus, spa; empty follows s&box's language" )]
	public static string Override { get; set; } = "";

	/// <summary>Which game's text it is: "tpp", "gz", or "" when neither is mounted.</summary>
	public static string Game => Mount() is { } mount ? ( mount.Game == FoxGame.Gz ? "gz" : "tpp" ) : "";

	/// <summary>The language the text is in, as the game names it (eng, fre, ger, ita, jpn, por, rus, spa; Ground Zeroes' fra, deu).</summary>
	public static string Language => Mount() is { } mount ? Suffix( mount ) : "eng";

	/// <summary>The text for a lang id or its hash (8 hex digits), or null when the game has none.</summary>
	public static string Text( string idOrHash ) => Tables()?.Get( LangTables.HashOf( idOrHash ) );

	/// <summary>The text for a lang id's StrCode32, or null.</summary>
	public static string Text( uint hash ) => Tables()?.Get( hash );

	/// <summary>True when the game has text for the id or hash.</summary>
	public static bool Has( string idOrHash ) => Text( idOrHash ) != null;

	/// <summary>A lang id's StrCode32 as 8 hex digits ("eqp_cross_item" → "83806dee").</summary>
	public static string Hash( string langId ) => LangFile.StrCode32( langId ?? "" ).ToString( "x8" );

	/// <summary>
	/// The text without the game's tags: a coloured run keeps its words; a button glyph becomes its action in brackets
	/// ("&lt;I=G=HOLD&gt;" → "[HOLD]"); any other tag goes.
	/// </summary>
	public static string Plain( string text ) => LangTables.Plain( text );

	/// <summary>The Phantom Pain's mount while it is mounted (null while it is still reading its files), else Ground Zeroes'.</summary>
	static FoxMount Mount()
	{
		if ( Sandbox.Mounting.Directory.Get( "mgsvtpp" ) is FoxMount { IsMounted: true } tpp ) return tpp.Packages is not null ? tpp : null;
		return Sandbox.Mounting.Directory.Get( "mgsvgz" ) is FoxMount { IsMounted: true, Packages: not null } gz ? gz : null;
	}

	static string Suffix( FoxMount mount ) =>
		LangTables.SuffixFor( string.IsNullOrWhiteSpace( Override ) ? Sandbox.Language.SelectedCode : Override, mount.Game == FoxGame.Gz );

	/// <summary>One language's text, falling back to English entry by entry.</summary>
	sealed class Merged
	{
		public object Packages;
		public Dictionary<uint, string> Own, English;
		public string Get( uint hash ) => Own.TryGetValue( hash, out var text ) || ( English?.TryGetValue( hash, out text ) ?? false ) ? text : null;
	}

	static readonly Dictionary<(string Mount, string Suffix), Merged> cache = new();

	static Merged Tables()
	{
		var mount = Mount();
		if ( mount is null ) return null;
		string suffix = Suffix( mount );
		var packages = mount.Packages;
		lock ( cache )
		{
			if ( cache.TryGetValue( (mount.Ident, suffix), out var known ) && known.Packages == packages ) return known;
			void Problem( string path, string message ) => Log.Warning( $"{mount.LogName}: game text {path}: {message}" );
			// Whatever goes wrong, the script asking gets no text rather than an exception, and it isn't tried again until
			// the mount reads its files again
			var merged = new Merged { Packages = packages, Own = new() };
			try
			{
				merged.Own = LangTables.Load( packages, mount.Game == FoxGame.Gz, suffix, Problem );
				if ( suffix != "eng" ) merged.English = cache.TryGetValue( (mount.Ident, "eng"), out var eng ) && eng.Packages == packages ? eng.Own : LangTables.Load( packages, mount.Game == FoxGame.Gz, "eng", Problem );
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"{mount.LogName}: couldn't read the game text ({suffix})" );
			}
			cache[(mount.Ident, suffix)] = merged;
			return merged;
		}
	}
}
