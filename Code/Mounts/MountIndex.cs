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

	/// <summary>The keystore key for a game's character list (see <see cref="CharacterCatalog"/>), e.g. "foxengine:mgsvtpp:characters:v1".</summary>
	public static string CharactersKey( string ident ) => $"foxengine:{ident}:characters:v{CharacterCatalog.Version}";

	/// <summary>
	/// A game's character list: the saved one when it was built from the index with this <paramref name="stamp"/>,
	/// otherwise built now (1 to 3 s) and saved under the stamp. A null stamp (the index wasn't saved) builds without saving.
	/// <paramref name="dressing"/> (TPP; may give null) gives the avatar its own face and hair; it is only asked for when the list is built.
	/// <paramref name="content"/> is the game's; Survive's list is kept under the stamp plus its own revision
	/// (<see cref="FoxContent.CatalogStamp"/>), so Survive-only rule changes rebuild only Survive's list.
	/// </summary>
	public static CharacterCatalog Characters( string ident, string stamp, FoxContent content, FileIndex files, PackageIndex packages, Func<TableDressing> dressing, out bool reused )
	{
		reused = false;
		stamp = content.CatalogStamp( stamp );
		if ( stamp != null )
		{
			try
			{
				if ( FileSystem.Cache.TryGet( CharactersKey( ident ), out var saved ) && CharacterCatalog.Load( saved, stamp ) is { } loaded )
				{
					reused = true;
					return loaded;
				}
			}
			catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
			{
				Log.Warning( e, $"Fox Engine mount: couldn't read the saved {ident} character list; building it" );
			}
		}

		var catalog = CharacterCatalog.Build( files, packages, null, dressing?.Invoke(), content );
		if ( stamp != null )
		{
			try
			{
				FileSystem.Cache.Set( CharactersKey( ident ), catalog.Save( stamp ) );
			}
			catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or ArgumentException )
			{
				Log.Warning( e, $"Fox Engine mount: couldn't save the {ident} character list; it will be rebuilt next time" );
			}
		}
		return catalog;
	}

	/// <summary>Reopens a game from its saved index. False (with the reason) when there is none or it doesn't match the game on disk.</summary>
	public static bool TryLoad( string ident, string source, IReadOnlyList<string> archives, BaseFileSystem game,
		out FileIndex files, out PackageIndex packages, out string reason ) =>
		TryLoad( ident, source, archives, game, out files, out packages, out reason, out _ );

	/// <summary>As above, also giving the saved index's <see cref="Stamp"/>, which things kept alongside it (the character list) are checked against.</summary>
	public static bool TryLoad( string ident, string source, IReadOnlyList<string> archives, BaseFileSystem game,
		out FileIndex files, out PackageIndex packages, out string reason, out string stamp )
	{
		files = null;
		packages = null;
		stamp = null;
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

		if ( !IndexCache.TryLoad( data, ident, source, archives, path => game.OpenRead( path ), out files, out packages, out reason ) ) return false;
		stamp = Stamp( data );
		return true;
	}

	/// <summary>What identifies one saved index: a hash of its bytes. A new index (archives changed) gets a new stamp.</summary>
	public static string Stamp( byte[] data ) => $"{data.Length:x}-{CityHash.Hash64( data ):x16}";

	/// <summary>Saves a freshly built index. Returns the size written, or -1 (with a warning logged) when it couldn't.</summary>
	public static long Save( string ident, string source, FileIndex files, PackageIndex packages ) => Save( ident, source, files, packages, out _ );

	/// <summary>As above, also giving the saved index's <see cref="Stamp"/> (null when it wasn't saved).</summary>
	public static long Save( string ident, string source, FileIndex files, PackageIndex packages, out string stamp )
	{
		stamp = null;
		try
		{
			var data = IndexCache.Save( ident, source, files, packages );
			FileSystem.Cache.Set( Key( ident ), data );
			stamp = Stamp( data );
			return data.Length;
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or ArgumentException )
		{
			Log.Warning( e, $"Fox Engine mount: couldn't save the {ident} index; it will be rebuilt next time" );
			return -1;
		}
	}

	/// <summary>Drops a game's saved index and character list, e.g. after a read found the archives changed on disk.</summary>
	public static void Forget( string ident )
	{
		try
		{
			FileSystem.Cache.Remove( Key( ident ) );
			FileSystem.Cache.Remove( CharactersKey( ident ) );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Warning( e, $"Fox Engine mount: couldn't remove the saved {ident} index" );
		}
	}
}
