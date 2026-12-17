using System.Security.Cryptography;
using System.Text;
using FoxEngine.Formats;

namespace FoxEngine.Mounts;

/// <summary>
/// Loads the path dictionaries shipped in the mount's Assets/dictionary folder. The archives only store path hashes,
/// so without these the files can't be named. Assets are served without the "Assets/" prefix.
/// </summary>
static class Dictionaries
{
	/// <summary>The dictionary's lines, or an empty list (with a warning saying why) when it can't be read.</summary>
	public static List<string> Lines( string path )
	{
		try
		{
			if ( !FileSystem.Mounted.FileExists( path ) )
			{
				Log.Warning( $"Fox Engine mount: {path} not found in the mounted file system; files stay unnamed" );
				return new List<string>();
			}

			return GameLayout.Lines( FileSystem.Mounted.ReadAllText( path ) );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Fox Engine mount: couldn't read {path}; files stay unnamed" );
			return new List<string>();
		}
	}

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
	/// SHA-256 of the given dictionaries' text (a missing file counts as empty), for tying a saved index to the names it
	/// was built with: a changed dictionary means a rebuild. Reading and hashing the 4.7 MB takes a few tens of ms.
	/// </summary>
	public static string Fingerprint( params string[] paths )
	{
		var text = new StringBuilder();
		foreach ( var path in paths )
		{
			text.Append( path ).Append( '\n' );
			try
			{
				if ( FileSystem.Mounted.FileExists( path ) ) text.Append( FileSystem.Mounted.ReadAllText( path ) );
			}
			catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
			{
				text.Append( "unreadable" );
			}
			text.Append( '\0' );
		}
		return Convert.ToHexString( SHA256.HashData( Encoding.UTF8.GetBytes( text.ToString() ) ) );
	}
}
