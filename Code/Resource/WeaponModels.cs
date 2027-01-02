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
	/// <summary>A soldier's weapon: its model, fire sound and group, and the player weapon of it (null when there is none).</summary>
	internal sealed record Equipped( string Model, string FireSound, string Group, string Prefab = null );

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

	/// <summary>The Phantom Pain's item names (tpp_item) as the last registration read them, by mount: the outfits' names.</summary>
	static readonly Dictionary<string, LangFile> itemNamesByMount = new( StringComparer.Ordinal );

	/// <summary>Drops what the last registration read for this mount (its tables and item names), when it's unmounted or read again.</summary>
	internal static void Forget( string ident )
	{
		if ( ident is null ) return;
		lock ( TablesByMount ) TablesByMount.Remove( ident );
		lock ( itemNamesByMount ) itemNamesByMount.Remove( ident );
	}

	/// <summary>
	/// The menu title of a player outfit in the game's own words ("Sneaking Suit (sna2_main0_def_v00)", <see cref="OutfitNames"/>),
	/// or null (not a player outfit, not The Phantom Pain, or a body the game doesn't name).
	/// </summary>
	internal static string OutfitTitle( FoxMount host, CharacterRecipe recipe ) =>
		OutfitName( host, recipe ) is { } name ? OutfitNames.Title( name, System.IO.Path.GetFileName( recipe.Id ) ) : null;

	/// <summary>A player outfit's name in the game's own words, as <see cref="OutfitTitle"/> without its stem ("Sneaking Suit", "Battle Dress, female").</summary>
	internal static string OutfitName( FoxMount host, CharacterRecipe recipe )
	{
		if ( host?.Game != FoxGame.Tpp || recipe?.Group != "Player outfits" || recipe.Models.Count == 0 ) return null;
		WeaponTables tables;
		LangFile items;
		lock ( TablesByMount ) TablesByMount.TryGetValue( host.Ident, out tables );
		lock ( itemNamesByMount ) itemNamesByMount.TryGetValue( host.Ident, out items );
		if ( tables is null || items is null ) return null;
		string name = OutfitNames.For( System.IO.Path.GetFileNameWithoutExtension( recipe.Models[0] ), tables.SuitNames, items.Get, items.Get );
		return name is null ? null : OutfitNames.Labelled( name, System.IO.Path.GetFileName( recipe.Id ) );
	}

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
				// Their names (its weapon lang file) and icons, by the collectible table's weapon ids (without them: by file)
				try
				{
					var gzLang = Read( host, GzNamesPath ) is { } gzNames ? LangFile.Read( gzNames ) : null;
					var gzIcons = host.Files.InPriorityOrder.Where( f => f.Entry.Extension == "ftex" && f.Entry.Name is { } n && n.StartsWith( GzIconFolder, StringComparison.OrdinalIgnoreCase ) )
						.Select( f => f.Entry.Name ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
					if ( Read( host, GzCollectiblesPath ) is { } collectibles )
						WeaponCatalog.NameGroundZeroes( catalog, System.Text.Encoding.UTF8.GetString( collectibles ), gzLang, id => GzIcon( gzIcons, id ) );
				}
				catch ( Exception e ) when ( e is InvalidDataException or ArgumentException or IndexOutOfRangeException )
				{
					Log.Warning( e, $"{host.LogName}: couldn't read the weapons' names; they keep their file names" );
				}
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
				Forget( host.Ident );
				// The item names first and on their own: the outfits' names need them even if the weapons fail below
				LangFile items = null;
				try { items = Read( host, WeaponCatalog.ItemNamesPath ) is { } itemLang ? LangFile.Read( itemLang ) : null; }
				catch ( Exception e ) when ( e is InvalidDataException or ArgumentException or IndexOutOfRangeException ) { Log.Warning( $"{host.LogName}: couldn't read the item names: {e.Message}" ); }
				if ( items is not null ) lock ( itemNamesByMount ) itemNamesByMount[host.Ident] = items;
				tables = WeaponTables.Read( path => Read( host, path ) );
				lock ( TablesByMount ) TablesByMount[host.Ident] = tables;
				foreach ( var problem in tables.Problems ) Log.Info( $"{host.LogName}: weapon tables: {problem}" );
				LangFile names = null;
				if ( Read( host, WeaponCatalog.NamesPath ) is { } lang ) names = LangFile.Read( lang );
				catalog = WeaponCatalog.ForPhantomPain( tables, id => names?.Get( id ), path => host.Packages.TryGet( path, out _ ) );
				// The names the game shows and the menu icons (Quiet's rifles are named among the items)
				catalog.NameAndIcon( tables, id => names?.Get( id ) ?? items?.Get( id ), path => host.Files.TryGet( path, out _ ) || host.Packages.TryGet( path, out _ ) );
				paints = WeaponCatalog.PaintChoices( tables, PaintCount, id => items?.Get( id ) );
				// The item arm's items (the boxes, the NVG, the cigar ...), as items to carry
				catalog.AddItems( tables, id => items?.Get( id ) ?? names?.Get( id ), path => host.Files.TryGet( path, out _ ) || host.Packages.TryGet( path, out _ ) );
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
			// (an item without a model, the stealth camo or a drug, has none to build)
			if ( recipe.Parts.Count == 0 || recipe.ModelOf is not null || !taken.Add( recipe.Id + ".vmdl" ) ) continue;
			context.Add( ResourceType.Model, recipe.Id, new WeaponLoader( recipe, recipe.Customised ? paints : null, partsNames ) );
			count++;
			// The equip table's weapons and support weapons, by equip id, for the soldiers (guns, the hand grenade, shields, the knife)
			if ( !recipe.Customised && recipe.Source is { } equip && ( equip.StartsWith( "EQP_WP_", StringComparison.Ordinal ) || equip.StartsWith( "EQP_SWP_", StringComparison.Ordinal )
					|| equip.StartsWith( "EQP_SLD_", StringComparison.Ordinal ) || equip.StartsWith( "EQP_BLD_", StringComparison.Ordinal ) )
				&& !equipped.ContainsKey( equip ) )
				equipped[equip] = new Equipped( $"mount://{host.Ident}/{recipe.Id}.vmdl", tables?.FireSound( recipe.WeaponId ), recipe.Group );
		}
		lock ( byEquip ) byEquip[host.Ident] = equipped;
		// The player's guns (5c): each with the game's stats, on the spawn menu's Weapons page
		int guns = tables is null ? 0 : GunPrefab.Register( host, context, taken, tables, catalog.Recipes );
		// The support weapons (grenades, C-4, mines, decoys), usable too
		int support = tables is null ? 0 : SupportPrefab.Register( host, context, taken, tables, catalog.Recipes );
		int shields = ShieldPrefab.Register( host, context, taken, tables, catalog.Recipes );
		int carried = ItemPrefab.Register( host, context, taken, catalog.Items );
		// The player weapon of each, now they are registered: what a soldier who dies leaves (MgsvSoldier.DropGun)
		string models = $"mount://{host.Ident}/";
		lock ( byEquip )
			foreach ( var (equip, weapon) in equipped.ToList() )
			{
				string entity = $"entities/{weapon.Model[models.Length..^".vmdl".Length]}.prefab";
				if ( taken.Contains( entity ) ) equipped[equip] = weapon with { Prefab = models + entity };
			}
		// Ground Zeroes' guns, with the numbers of The Phantom Pain's of their family
		if ( host.Game == FoxGame.Gz ) guns += GzGunPrefab.Register( host, context, taken, catalog.Recipes );
		Log.Info( $"{host.LogName}: registered {count} weapons ({catalog.Recipes.Count( r => r.Customised )} built from parts, {guns} as player guns, {support} as support weapons, {shields} as shields, {carried} items) in {timer.ElapsedMilliseconds} ms" );
		foreach ( var problem in catalog.Problems.Take( 5 ) ) Log.Info( $"{host.LogName}: weapons: {problem}" );
		return count;
	}

	/// <summary>Ground Zeroes' weapon names, its collectible table (weapon ids by .parts) and where its icons are.</summary>
	const string GzNamesPath = "/Assets/tpp/lang/ui/gz/gz_weapon.lng#eng", GzCollectiblesPath = "/Tpp/Scripts/NewCollectibles/CollectibleIdTable.lua",
		GzIconFolder = "/Assets/tpp/ui/texture/EquipIcon/ui_wp_";

	/// <summary>
	/// A Ground Zeroes weapon id's icon ("WP_sr01_v00" → ui_wp_sr01_v00_alp.ftex): the exact one, else the shortest
	/// named after it, else the id with its trailing letters cut ("v03b" → "v03"); null without one.
	/// </summary>
	static string GzIcon( List<string> icons, string id )
	{
		if ( id is null || id.Length < 4 ) return null;
		foreach ( var stem in new[] { id.Substring( 3 ), id.Substring( 3 ).TrimEnd( 'a', 'b', 'c', 'd' ) } )
		{
			string start = GzIconFolder + stem.ToLowerInvariant();
			if ( icons.FirstOrDefault( p => p.Equals( start + "_alp.ftex", StringComparison.OrdinalIgnoreCase ) ) is { } exact ) return exact;
			if ( icons.Where( p => p.StartsWith( start + "_", StringComparison.OrdinalIgnoreCase ) ).OrderBy( p => p.Length ).FirstOrDefault() is { } like ) return like;
		}
		return null;
	}

	static byte[] Read( FoxMount host, string path )
	{
		if ( host.Packages.TryGet( path, out var packaged ) ) return host.Packages.Read( packaged );
		return host.Files.TryGet( path, out var location ) ? location.Read() : null;
	}
}
