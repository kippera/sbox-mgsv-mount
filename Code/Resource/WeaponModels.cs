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

	/// <summary>A ready-assembled weapon by its equip id: its model ("mount://mgsvtpp/weapons/...vmdl") and the root of its fire sounds ("ar01"; null when unknown).</summary>
	internal sealed record Equipped( string Model, string FireSound, string Group );

	/// <summary>Per mount (by ident): the ready-assembled weapons by equip id ("EQP_WP_East_ar_010"), for the soldiers (stage 5b).</summary>
	static readonly Dictionary<string, Dictionary<string, Equipped>> byEquip = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The weapon a mount registered for an equip id, or null (not registered, or not The Phantom Pain).</summary>
	internal static Equipped ForEquip( string ident, string equipId )
	{
		if ( ident is null || equipId is null ) return null;
		lock ( byEquip ) return byEquip.TryGetValue( ident, out var weapons ) && weapons.TryGetValue( equipId, out var weapon ) ? weapon : null;
	}

	/// <summary>The Phantom Pain's weapon tables as the last registration read them (the vehicles' guns take their rows), by mount.</summary>
	internal static readonly Dictionary<string, WeaponTables> TablesByMount = new( StringComparer.Ordinal );

	/// <summary>Registers every weapon; returns how many.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		WeaponCatalog catalog;
		WeaponTables tables = null;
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
				tables = WeaponTables.Read( path => Read( host, path ) );
				lock ( TablesByMount ) TablesByMount[host.Ident] = tables;
				foreach ( var problem in tables.Problems ) Log.Info( $"{host.LogName}: weapon tables: {problem}" );
				LangFile names = null;
				if ( Read( host, WeaponCatalog.NamesPath ) is { } lang ) names = LangFile.Read( lang );
				catalog = WeaponCatalog.ForPhantomPain( tables, id => names?.Get( id ), path => host.Packages.TryGet( path, out _ ) );
				var items = Read( host, WeaponCatalog.ItemNamesPath ) is { } itemLang ? LangFile.Read( itemLang ) : null;
				paints = WeaponCatalog.PaintChoices( tables, PaintCount, id => items?.Get( id ) );
			}
			else return 0;
		}
		catch ( Exception e ) when ( e is InvalidDataException or LuaDataException or ArgumentException or IndexOutOfRangeException or InvalidCastException )
		{
			Log.Warning( e, $"{host.LogName}: couldn't read the weapon tables; no weapons this time" );
			return 0;
		}

		int count = 0;
		var equipped = new Dictionary<string, Equipped>( StringComparer.OrdinalIgnoreCase );
		foreach ( var recipe in catalog.Recipes )
		{
			if ( !taken.Add( recipe.Id + ".vmdl" ) ) continue;
			context.Add( ResourceType.Model, recipe.Id, new WeaponLoader( recipe, recipe.Customised ? paints : null, partsNames ) );
			count++;
			// The equip table's weapons and support weapons, by equip id, for the soldiers (guns, the hand grenade)
			if ( !recipe.Customised && recipe.Source is { } equip && ( equip.StartsWith( "EQP_WP_", StringComparison.Ordinal ) || equip.StartsWith( "EQP_SWP_", StringComparison.Ordinal ) )
				&& !equipped.ContainsKey( equip ) )
				equipped[equip] = new Equipped( $"mount://{host.Ident}/{recipe.Id}.vmdl", tables?.FireSoundRoot( recipe.WeaponId ), recipe.Group );
		}
		lock ( byEquip ) byEquip[host.Ident] = equipped;
		// The player's guns (5c): each with the game's stats, on the spawn menu's Weapons page
		int guns = tables is null ? 0 : GunPrefab.Register( host, context, taken, tables, catalog.Recipes );
		// The support weapons (grenades, C-4, mines, decoys), usable too
		int support = tables is null ? 0 : SupportPrefab.Register( host, context, taken, tables, catalog.Recipes );
		int shields = ShieldPrefab.Register( host, context, taken, tables, catalog.Recipes );
		// Ground Zeroes' guns, with the numbers of The Phantom Pain's of their family
		if ( host.Game == FoxGame.Gz ) guns += GzGunPrefab.Register( host, context, taken, catalog.Recipes );
		Log.Info( $"{host.LogName}: registered {count} weapons ({catalog.Recipes.Count( r => r.Customised )} built from parts, {guns} as player guns, {support} as support weapons, {shields} as shields) in {timer.ElapsedMilliseconds} ms" );
		foreach ( var problem in catalog.Problems.Take( 5 ) ) Log.Info( $"{host.LogName}: weapons: {problem}" );
		return count;
	}

	static byte[] Read( FoxMount host, string path )
	{
		if ( host.Packages.TryGet( path, out var packaged ) ) return host.Packages.Read( packaged );
		return host.Files.TryGet( path, out var location ) ? location.Read() : null;
	}
}
