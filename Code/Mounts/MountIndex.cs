using FoxEngine.Formats;

namespace FoxEngine.Mounts;

/// <summary>
/// Keeps each game's <see cref="IndexCache"/> in s&amp;box's cache keystore (<see cref="FileSystem.Cache"/>), as
/// Facepunch's Source and Unity mounts keep theirs. The keystore writes a key to
/// <c>&lt;s&amp;box&gt;/.source2/cache/&lt;md5 of the key&gt;.bin</c>; that folder may be cleared at any time, which only
/// costs one full index on the next mount.
/// </summary>
static class MountIndex
{
	/// <summary>The keystore key for a game, e.g. "foxengine:mgsvtpp:index:v1".</summary>
	public static string Key( string ident ) => $"foxengine:{ident}:index:v{IndexCache.Version}";

	/// <summary>Reopens a game from its saved index. False (with the reason) when there is none or it doesn't match the game on disk.</summary>
	public static bool TryLoad( string ident, string source, IReadOnlyList<string> archives, BaseFileSystem game,
		out FileIndex files, out PackageIndex packages, out string reason )
	{
		files = null;
		packages = null;
		byte[] data;
		try
		{
			if ( !FileSystem.Cache.TryGet( Key( ident ), out data ) || data == null )
			{
				reason = "no saved index";
				return false;
			}
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			reason = "couldn't read the saved index: " + e.Message;
			return false;
		}

		return IndexCache.TryLoad( data, ident, source, archives, path => game.OpenRead( path ), out files, out packages, out reason );
	}

	/// <summary>Saves a freshly built index. Returns the size written, or -1 (with a warning logged) when it couldn't.</summary>
	public static long Save( string ident, string source, FileIndex files, PackageIndex packages )
	{
		try
		{
			var data = IndexCache.Save( ident, source, files, packages );
			FileSystem.Cache.Set( Key( ident ), data );
			return data.Length;
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or ArgumentException )
		{
			Log.Warning( e, $"Fox Engine mount: couldn't save the {ident} index; it will be rebuilt next time" );
			return -1;
		}
	}

	/// <summary>Drops a game's saved index, e.g. after a read found the archives changed on disk.</summary>
	public static void Forget( string ident )
	{
		try
		{
			FileSystem.Cache.Remove( Key( ident ) );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Warning( e, $"Fox Engine mount: couldn't remove the saved {ident} index" );
		}
	}
}
