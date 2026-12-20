using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using FoxEngine.Formats;

namespace FoxEngine.Mounts;

/// <summary>
/// The path dictionaries. The archives only store path hashes, so without these the files can't be named. They are
/// compiled into the assembly (Code/Generated, made from Assets/dictionary at build time) rather than read from the
/// mount's Assets folder: FileSystem.Mounted doesn't serve that folder while a game is loading, which is when s&box
/// first mounts.
/// </summary>
static class Dictionaries
{
	static readonly Dictionary<string, string> unpacked = new();

	/// <summary>A dictionary's full text, or empty (with a warning) when it isn't embedded or can't be unpacked.</summary>
	static string Text( string path )
	{
		lock ( unpacked )
		{
			if ( unpacked.TryGetValue( path, out var text ) ) return text;

			text = "";
			try
			{
				if ( EmbeddedDictionaries.Packed.TryGetValue( path, out var packed ) )
				{
					using var source = new MemoryStream( Convert.FromBase64String( packed ) );
					using var inflate = new DeflateStream( source, CompressionMode.Decompress );
					using var output = new MemoryStream();
					inflate.CopyTo( output );
					text = Encoding.UTF8.GetString( output.ToArray() );
				}
				else
				{
					Log.Warning( $"Fox Engine mount: {path} isn't embedded; files stay unnamed" );
				}
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Fox Engine mount: couldn't unpack {path}; files stay unnamed" );
			}

			unpacked[path] = text;
			return text;
		}
	}

	/// <summary>The dictionary's lines (empty when it is missing).</summary>
	public static List<string> Lines( string path ) => GameLayout.Lines( Text( path ) );

	/// <summary>The QAR and FPK name dictionaries for The Phantom Pain.</summary>
	public static NameDictionary Load()
	{
		var names = new NameDictionary();
		foreach ( var line in Lines( GameLayout.QarDictionary ) ) names.AddQarName( line );
		foreach ( var line in Lines( GameLayout.FpkDictionary ) ) names.AddFpkName( line );
		return names;
	}

	/// <summary>Only the FPK dictionary (Ground Zeroes names its archive entries from lines instead).</summary>
	public static NameDictionary LoadFpkNames()
	{
		var names = new NameDictionary();
		foreach ( var line in Lines( GameLayout.FpkDictionary ) ) names.AddFpkName( line );
		return names;
	}

	/// <summary>
	/// SHA-256 of the given dictionaries' text (a missing one counts as empty), tying a saved index to the names it was
	/// built with: a changed dictionary means a rebuild.
	/// </summary>
	public static string Fingerprint( params string[] paths )
	{
		var text = new StringBuilder();
		foreach ( var path in paths ) text.Append( path ).Append( '\n' ).Append( Text( path ) ).Append( '\0' );
		return Convert.ToHexString( SHA256.HashData( Encoding.UTF8.GetBytes( text.ToString() ) ) );
	}

	/// <summary>
	/// An optional dictionary's text (one the user keeps locally, embedded only when it was there at build time, e.g.
	/// <see cref="WwiseNames.LocalPath"/>), or null when it wasn't: no warning, nothing depends on it.
	/// </summary>
	public static string Optional( string path )
	{
		if ( !EmbeddedDictionaries.Packed.ContainsKey( path ) ) return null;
		var text = Text( path );
		return text.Length > 0 ? text : null;
	}

	/// <summary>Drops the unpacked text (a few MB) once the mount no longer needs it.</summary>
	public static void Release()
	{
		lock ( unpacked ) unpacked.Clear();
	}
}
