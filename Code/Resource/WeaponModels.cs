using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// Registers the weapons (stage 5a) as models on the spawn menu's Props page, under "weapons/&lt;group&gt;/&lt;name&gt;"
/// (<see cref="WeaponCatalog"/>; each built by <see cref="WeaponLoader"/>). The Phantom Pain's come from its tables: every
/// ready-assembled weapon of the equip table and every R&amp;D weapon built from customisation parts, named as the game
/// names them; Ground Zeroes' are its ready-assembled models, named by file. Survive is left out for now.
/// </summary>
internal static class WeaponModels
{
	/// <summary>How many of the game's 120 paint colours each customised weapon offers as material groups.</summary>
	const int PaintCount = 12;

	/// <summary>Registers every weapon; returns how many.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		WeaponCatalog catalog;
		List<(string Name, string Variation)> paints = null;
		// Ground Zeroes' .parts store their paths hashed: named from every path the mount knows, once, on first build
		Lazy<FoxDataNames> partsNames = null;
		try
		{
			if ( host.Game == FoxGame.Gz )
			{
				catalog = WeaponCatalog.ForGroundZeroes( host.Packages.WithExtension( "parts" ).Select( f => f.Path ) );
				var files = host.Files;
				var packages = host.Packages;
				partsNames = new Lazy<FoxDataNames>( () =>
				{
					var names = new FoxDataNames();
					names.AddKnownPaths( files, packages );
					return names;
				}, isThreadSafe: true );
			}
			else if ( host.Game == FoxGame.Tpp )
			{
				var tables = WeaponTables.Read( path => Read( host, path ) );
				foreach ( var problem in tables.Problems ) Log.Info( $"{host.LogName}: weapon tables: {problem}" );
				LangFile names = null;
				if ( Read( host, WeaponCatalog.NamesPath ) is { } lang ) names = LangFile.Read( lang );
				catalog = WeaponCatalog.ForPhantomPain( tables, id => names?.Get( id ), path => host.Packages.TryGet( path, out _ ) );
				paints = WeaponCatalog.PaintChoices( tables, PaintCount );
			}
			else return 0;
		}
		catch ( Exception e ) when ( e is InvalidDataException or LuaDataException or ArgumentException or IndexOutOfRangeException or InvalidCastException )
		{
			Log.Warning( e, $"{host.LogName}: couldn't read the weapon tables; no weapons this time" );
			return 0;
		}

		int count = 0;
		foreach ( var recipe in catalog.Recipes )
		{
			if ( !taken.Add( recipe.Id + ".vmdl" ) ) continue;
			context.Add( ResourceType.Model, recipe.Id, new WeaponLoader( recipe, recipe.Customised ? paints : null, partsNames ) );
			count++;
		}
		Log.Info( $"{host.LogName}: registered {count} weapons ({catalog.Recipes.Count( r => r.Customised )} built from parts) in {timer.ElapsedMilliseconds} ms" );
		foreach ( var problem in catalog.Problems.Take( 5 ) ) Log.Info( $"{host.LogName}: weapons: {problem}" );
		return count;
	}

	static byte[] Read( FoxMount host, string path )
	{
		if ( host.Packages.TryGet( path, out var packaged ) ) return host.Packages.Read( packaged );
		return host.Files.TryGet( path, out var location ) ? location.Read() : null;
	}
}
