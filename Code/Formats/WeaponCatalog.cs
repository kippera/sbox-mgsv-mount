using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>Where a weapon part goes: the slot of a gunBasic row, or the whole gun for an assembled model.</summary>
	public enum WeaponSlot
	{
		/// <summary>A ready-assembled gun (an "assemble" .parts) or the receiver of a customised one: drawn at the origin, the grip.</summary>
		Receiver,
		Barrel,
		Magazine,
		Stock,

		/// <summary>A muzzle device ("MZ_": flash hider, brake), on the barrel's CNP_MUZZLE_OPTION.</summary>
		Muzzle,

		/// <summary>A muzzle option ("MO_": suppressor), on the barrel's CNP_MUZZLE_OPTION.</summary>
		MuzzleOption,

		/// <summary>The first sight ("ST_"), on the receiver's rail.</summary>
		Sight,

		/// <summary>The second sight ("ST_"), on the barrel's rail.</summary>
		Sight2,

		/// <summary>An under-barrel grenade launcher, shotgun or grip ("UB_"/"UD_").</summary>
		UnderBarrel,

		/// <summary>A flashlight or laser ("LT_"/"LS_").</summary>
		Option,
	}

	/// <summary>What an item does (the first set only shows them: <see cref="WeaponCatalog.AddItems"/>). Same order as MgsvItem.Kinds.</summary>
	public enum ItemKind { Box, NightVision, StealthCamo, Cigar, Drug }

	/// <summary>An item of the equip menu's ITEM arm, made into a recipe (its model, name and icon) with what only items have.</summary>
	public sealed class ItemRecipe
	{
		public WeaponRecipe Recipe;
		public ItemKind Kind;

		/// <summary>The grades the game has of it (the NVG's 1 to 5), lowest first; the recipe's own is the lowest.</summary>
		public int[] Grades = Array.Empty<int>();

		/// <summary>How many are carried (the mount's choice; the game's are in its executable); -1 for one never used up.</summary>
		public int Count;
	}

	/// <summary>One part of a weapon recipe: its slot, its id in the tables and its files.</summary>
	public sealed class WeaponPartRef
	{
		public WeaponSlot Slot;

		/// <summary>The part id ("RC_30001"), or null for an assembled gun.</summary>
		public string PartId;

		/// <summary>The .parts (or, for a few equips, an .fmdl) and the package the game loads it from (either may be null).</summary>
		public string Parts, Package;

		/// <summary>The variations the game dresses the part with (see <see cref="ChimeraPartFiles"/>); null when none.</summary>
		public string DefaultVariation, CamoVariation, CleanVariation;

		public override string ToString() => $"{Slot} {PartId ?? ""} {Parts}";
	}

	/// <summary>
	/// A weapon the mount lists: its title, group and the parts it is assembled from (<see cref="WeaponAssembly"/>).
	/// </summary>
	public sealed class WeaponRecipe
	{
		/// <summary>The resource path without extension, e.g. "weapons/assault_rifles/am_mrs_4".</summary>
		public string Id;

		/// <summary>The name the game shows ("AM MRS-4"), else one made from the file name.</summary>
		public string Title;

		/// <summary>The spawn menu group, e.g. "Assault rifles".</summary>
		public string Group;

		/// <summary>Where it comes from: the equip id ("EQP_WP_East_ar_010") or the R&amp;D weapon ("EQP_WP_30001"), or the .parts (GZ).</summary>
		public string Source;

		/// <summary>The gunBasic row it fires with (for the stats, stage 5c), or null.</summary>
		public string WeaponId;

		/// <summary>The equip type ("EQP_TYPE_Assault"), or null.</summary>
		public string EquipType;

		/// <summary>True for a gun built from customisation parts (the R&amp;D weapons); false for a ready-assembled model.</summary>
		public bool Customised;

		/// <summary>
		/// Another recipe whose model this one uses: a support weapon the game draws with another's model (the sleep
		/// grenade with the smoke grenade's, the active and E-Stun decoys with the decoy's), or null for its own.
		/// </summary>
		public WeaponRecipe ModelOf;

		/// <summary>The resource path of the model it is drawn with: its own, or <see cref="ModelOf"/>'s.</summary>
		public string ModelId => ModelOf?.Id ?? Id;

		/// <summary>The R&amp;D grade (1-15) of a customised weapon or a support weapon; 0 otherwise.</summary>
		public int Grade;

		/// <summary>
		/// The first of the support weapon line this one is a later grade of (the hand grenade for SWP_Grenade_G02, an equip
		/// id of its own with other numbers, drawn with the same model: <see cref="ModelOf"/>), or null.
		/// </summary>
		public WeaponRecipe GradeOf;

		/// <summary>
		/// What a placed decoy (the folded pack the equip table names) inflates into: the balloon's recipe (its own model,
		/// not a weapon of its own: <see cref="WeaponCatalog.DecoyBalloon"/>), or null.
		/// </summary>
		public WeaponRecipe Inflated;

		/// <summary>
		/// The name the game shows for it ("AM D114"; "M2000-D grade 3" where R&amp;D grades share a name, "HAND GRENADE
		/// grade 4" for every grade of a support weapon with more than one), from
		/// <see cref="WeaponCatalog.NameAndIcon"/>; null to show <see cref="Title"/> (which also keeps the ids apart).
		/// </summary>
		public string DisplayName;

		/// <summary>The game path of its menu icon (".../EquipIcon/weapon/ui_wp_sr01_00_20_alp.ftex"), or null.</summary>
		public string Icon;

		/// <summary>
		/// The lang ids of the name and description the game shows for it ("name_wp_1000", "info_wp_1000"; Ground Zeroes'
		/// "name_weapon_WP_ar00"), from the R&amp;D row its name comes from; null when it has none.
		/// </summary>
		public string NameId, DescriptionId;

		public readonly List<WeaponPartRef> Parts = new List<WeaponPartRef>();

		public override string ToString() => $"{Id} \"{Title}\" ({Group}, {Source}, {Parts.Count} parts)";
	}

	/// <summary>
	/// The weapons the mount lists on the spawn menu (stage 5a), read from the tables (<see cref="WeaponTables"/>):
	/// <list type="bullet">
	/// <item>every equip weapon of EquipIdTable.lua (the guns soldiers, buddies and the player pick up, the throwables and
	/// placed weapons), one per model: an "assemble" .parts naming a ready-made model; and each support weapon of its own
	/// drawn with another's model (the sleep grenade with the smoke grenade's) and each grade of a support weapon (an
	/// equip id of its own: SWP_Grenade_G01 to _G08), with that model;</item>
	/// <item>every R&amp;D weapon of EquipDevelopConstSetting.lua that is built from customisation parts (gunBasic rows of
	/// receiver, barrel, magazine, ...), one per distinct look: grades and ammunition that only change the stats share one.</item>
	/// </list>
	/// Ground Zeroes has no tables: its ready-assembled weapons are found by path (<see cref="ForGroundZeroes"/>).
	/// Titles are the game's own (tpp_weapon.*.lng2) where it names the weapon. Engine-neutral.
	/// </summary>
	public sealed class WeaponCatalog
	{
		public readonly List<WeaponRecipe> Recipes = new List<WeaponRecipe>();

		/// <summary>What was skipped and why, for the log.</summary>
		public readonly List<string> Problems = new List<string>();

		/// <summary>The item arm's items made into recipes (<see cref="AddItems"/>), with what only items have.</summary>
		public readonly List<ItemRecipe> Items = new List<ItemRecipe>();

		/// <summary>
		/// The items offered (the equip menu's ITEM arm, a first set): the nine cardboard boxes (one each, each in the camo
		/// its description names: the box's own .fv2 under /Assets/tpp/fova/item/cbx/), the NVG, both stealth camos, the
		/// Phantom Cigar and the three drugs. Left out: the Parasites (the Skulls' suit), the Energy Wall (online bases), the
		/// TDG, the limited and DLC boxes, and the tools (Int-Scope, iDroid, Fulton), which the game doesn't carry on the
		/// item arm. Counts are the mount's own (the game keeps them in its executable): -1 for one never used up.
		/// </summary>
		static readonly (string Equip, ItemKind Kind, string Slug, string Box, int Count)[] ItemChoices =
		{
			("EQP_IT_CBox_DSR", ItemKind.Box, "cbox_desert", "base_desert", -1),
			("EQP_IT_CBox_WR", ItemKind.Box, "cbox_waterproof", "water_proof", -1),
			("EQP_IT_CBox_SMK", ItemKind.Box, "cbox_smoke", "base_smokefox", -1),
			("EQP_IT_CBox_FRST", ItemKind.Box, "cbox_forest", "base_woodland", -1),
			("EQP_IT_CBox_BOLE", ItemKind.Box, "cbox_red", "base_rockysanday", -1),
			("EQP_IT_CBox_CITY", ItemKind.Box, "cbox_city", "base_urban", -1),
			("EQP_IT_CBox_CLB_A", ItemKind.Box, "cbox_apd", "allpd", -1),
			("EQP_IT_CBox_CLB_B", ItemKind.Box, "cbox_rocky", "base_rocky", -1),
			("EQP_IT_CBox_CLB_C", ItemKind.Box, "cbox_wetland", "base_wetland", -1),
			("EQP_IT_Nvg", ItemKind.NightVision, "nvg", null, -1),
			("EQP_IT_InstantStealth", ItemKind.StealthCamo, "stealth_camo_pp", null, 1),
			("EQP_IT_Stealth", ItemKind.StealthCamo, "stealth_camo", null, -1),
			("EQP_IT_TimeCigarette", ItemKind.Cigar, "phantom_cigar", null, 10),
			("EQP_IT_Pentazemin", ItemKind.Drug, "pentazemin", null, 3),
			("EQP_IT_Clairvoyance", ItemKind.Drug, "noctocyanin", null, 3),
			("EQP_IT_ReflexMedicine", ItemKind.Drug, "acceleramin", null, 3),
		};

		/// <summary>
		/// Adds the items (<see cref="ItemChoices"/>) as recipes under weapons/items/, group "Items": each with its model
		/// (the equip table's; the boxes in their camo), the R&amp;D row's name, description and icon, and its grades (a box's
		/// grades are equip ids of their own, "_G01"; the rest share one). <paramref name="names"/> gives the English text.
		/// </summary>
		public void AddItems( WeaponTables tables, Func<string, string> names, Func<string, bool> exists = null )
		{
			if ( tables == null ) return;
			int added = 0;
			foreach ( var choice in ItemChoices )
			{
				var rows = tables.ItemDevelop.Where( r => r.EquipId == choice.Equip || r.EquipId.StartsWith( choice.Equip + "_G", StringComparison.Ordinal ) )
					.OrderBy( r => r.Grade ).ThenBy( r => r.DevelopId ).ToList();
				if ( rows.Count == 0 ) { Problems.Add( $"items: {choice.Equip}: no R&D row" ); continue; }
				var first = rows[0];
				string name = names?.Invoke( first.NameId )?.Trim();
				var recipe = new WeaponRecipe
				{
					Id = "weapons/items/" + choice.Slug, Title = string.IsNullOrEmpty( name ) ? choice.Slug : name, Group = "Items", Source = choice.Equip,
					EquipType = "EQP_TYPE_Item", Grade = first.Grade, DisplayName = string.IsNullOrEmpty( name ) ? null : name,
					NameId = first.NameId, DescriptionId = first.InfoId,
				};
				if ( !string.IsNullOrEmpty( first.Icon ) )
				{
					string icon = System.IO.Path.ChangeExtension( first.Icon, null ) + ".ftex";
					if ( exists == null || exists( icon ) ) recipe.Icon = icon;
				}
				var equip = tables.ItemEquips.FirstOrDefault( e => e.EquipId == choice.Equip );
				if ( !string.IsNullOrEmpty( equip?.Parts ) )
					recipe.Parts.Add( new WeaponPartRef
					{
						Slot = WeaponSlot.Receiver, Parts = equip.Parts, Package = equip.Package,
						DefaultVariation = choice.Box != null ? "/Assets/tpp/fova/item/cbx/" + choice.Box + ".fv2" : null,
					} );
				Recipes.Add( recipe );
				Items.Add( new ItemRecipe
				{
					Recipe = recipe, Kind = choice.Kind, Count = choice.Count,
					Grades = rows.Select( r => r.Grade ).Where( g => g > 0 ).Distinct().OrderBy( g => g ).ToArray(),
				} );
				added++;
			}
			Problems.Add( $"items: {added} of {ItemChoices.Length}" );
		}

		/// <summary>The language table with the weapons' names.</summary>
		public const string NamesPath = "/Assets/tpp/lang/ui/tpp_weapon.eng.lng2";

		/// <summary>The language table with the suits' (and so the paints' patterns') names.</summary>
		public const string ItemNamesPath = "/Assets/tpp/lang/ui/tpp_item.eng.lng2";

		/// <summary>The folder ready-assembled weapons live in.</summary>
		public const string AssembledFolder = "/Assets/tpp/parts/weapon/assemble/";

		/// <summary>Spawn menu groups by equip type.</summary>
		static readonly Dictionary<string, string> TypeGroups = new Dictionary<string, string>( StringComparer.Ordinal )
		{
			["EQP_TYPE_Handgun"] = "Handguns",
			["EQP_TYPE_Submachinegun"] = "Submachine guns",
			["EQP_TYPE_Assault"] = "Assault rifles",
			["EQP_TYPE_Shotgun"] = "Shotguns",
			["EQP_TYPE_Sniper"] = "Sniper rifles",
			["EQP_TYPE_Machinegun"] = "Machine guns",
			["EQP_TYPE_Missile"] = "Missiles",
			["EQP_TYPE_GrenadeLauncher"] = "Grenade launchers",
			["EQP_TYPE_Throwing"] = "Throwing",
			["EQP_TYPE_Placed"] = "Placed",
			["EQP_TYPE_AttackArm"] = "Arms",
		};

		/// <summary>Spawn menu groups by the weapon folder a model lives in ("/Assets/tpp/parts/weapon/asr/...").</summary>
		static readonly Dictionary<string, string> FolderGroups = new Dictionary<string, string>( StringComparer.Ordinal )
		{
			["hag"] = "Handguns", ["sas"] = "Grenade launchers", ["smg"] = "Submachine guns", ["asr"] = "Assault rifles", ["shg"] = "Shotguns", ["snr"] = "Sniper rifles",
			["mag"] = "Machine guns", ["mis"] = "Missiles", ["grl"] = "Grenade launchers", ["thr"] = "Throwing", ["put"] = "Placed",
			["hew"] = "Heavy weapons", ["bld"] = "Blades", ["sld"] = "Shields",
		};

		/// <summary>The spawn menu group for a weapon folder ("asr"), or "Other".</summary>
		public static string GroupOfFolder( string folder ) => folder != null && FolderGroups.TryGetValue( folder, out var group ) ? group : "Other";

		/// <summary>The weapon folder of a .parts or .fmdl path: ".../weapon/assemble/asr/x.parts" → "asr", ".../weapon/hag/Scenes/x.fmdl" → "hag".</summary>
		public static string FolderOf( string path )
		{
			if ( path == null ) return null;
			var pieces = path.Split( '/' );
			for ( int i = 0; i + 1 < pieces.Length; i++ )
			{
				if ( pieces[i] != "weapon" ) continue;
				string next = pieces[i + 1];
				return next == "assemble" && i + 2 < pieces.Length ? pieces[i + 2] : next;
			}
			return null;
		}

		/// <summary>
		/// The Phantom Pain's weapons from <paramref name="tables"/>. <paramref name="names"/> turns a lang id into the
		/// game's text (null when unknown; the function itself may be null). <paramref name="exists"/> says whether a game
		/// file is there (a weapon whose parts are all missing is skipped).
		/// </summary>
		public static WeaponCatalog ForPhantomPain( WeaponTables tables, Func<string, string> names, Func<string, bool> exists )
		{
			var catalog = new WeaponCatalog();
			var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			string Name( string langId ) => langId == null ? null : names?.Invoke( langId );

			// Ready-assembled weapons, one per model; the title from the first equip of it the R&D menu names
			var byParts = new Dictionary<string, WeaponRecipe>( StringComparer.OrdinalIgnoreCase );
			// Support weapons of their own drawn with another's model, by their weapon id without its grade
			var sharing = new Dictionary<string, WeaponRecipe>( StringComparer.OrdinalIgnoreCase );
			// The later grades of support weapons, each with its title and the recipe that has its model
			var grades = new List<(EquipWeaponRow Equip, string Title, SupportWeaponStats Stats, WeaponRecipe Model)>();
			foreach ( var equip in tables.Equips )
			{
				if ( equip.Parts == null ) continue;
				string title = tables.Develop.TryGetValue( equip.EquipId, out var develop ) ? Name( develop.NameId ) : null;
				if ( byParts.TryGetValue( equip.Parts, out var known ) )
				{
					if ( known.Title == null && title != null ) { known.Title = title; known.Source = equip.EquipId; known.WeaponId = equip.WeaponId; }
					// A later grade of a support weapon: a recipe of its own beside its line's first, once they are all known
					else if ( title != null && equip.EquipId.StartsWith( "EQP_SWP_", StringComparison.Ordinal ) && equip.WeaponId != null
						&& SupportWeaponStats.For( tables, equip.WeaponId, equip.Type ) is { Step: > 0 } graded )
						grades.Add( (equip, title, graded, known) );
					// Another support weapon on the same model (not a grade of the same one): a recipe of its own
					else if ( title != null && equip.EquipId.StartsWith( "EQP_SWP_", StringComparison.Ordinal ) && equip.WeaponId != null && known.WeaponId != null
						&& BaseWeapon( equip.WeaponId ) is var own && !own.Equals( BaseWeapon( known.WeaponId ), StringComparison.OrdinalIgnoreCase ) && !sharing.ContainsKey( own )
						&& SupportWeaponStats.For( tables, equip.WeaponId, equip.Type ) is not null )
						sharing[own] = new WeaponRecipe
						{
							Title = title, Source = equip.EquipId, WeaponId = equip.WeaponId, EquipType = equip.Type, Group = known.Group,
							Parts = { known.Parts[0] }, ModelOf = known,
						};
					continue;
				}
				if ( exists != null && !exists( equip.Parts ) ) { catalog.Problems.Add( $"{equip.EquipId}: {equip.Parts} not found" ); continue; }
				var recipe = new WeaponRecipe
				{
					Title = title, Source = equip.EquipId, WeaponId = equip.WeaponId, EquipType = equip.Type,
					Group = equip.Type != null && TypeGroups.TryGetValue( equip.Type, out var group ) ? group : GroupOfFolder( FolderOf( equip.Parts ) ),
				};
				recipe.Parts.Add( new WeaponPartRef { Slot = WeaponSlot.Receiver, Parts = equip.Parts, Package = equip.Package.Length > 0 ? equip.Package : null } );
				byParts.Add( equip.Parts, recipe );
				catalog.Recipes.Add( recipe );
			}
			foreach ( var recipe in catalog.Recipes ) recipe.Title ??= TitleFromEquip( recipe.Source, recipe.Parts[0].Parts );

			// Customised weapons of the R&D menu, one per distinct look (grades that only change stats share it)
			var byKey = new HashSet<string>( StringComparer.Ordinal );
			foreach ( var develop in tables.DevelopOrder )
			{
				string weaponId = develop.EquipId.Substring( "EQP_".Length );
				var gun = tables.Gun( weaponId );
				if ( gun?.Receiver == null || !tables.PartFiles.ContainsKey( gun.Receiver ) ) continue;
				// Weapons the equip table already lists with a ready-made model are there
				if ( tables.Equips.Any( e => e.EquipId == develop.EquipId && e.Parts != null ) ) continue;

				var recipe = new WeaponRecipe { Title = Name( develop.NameId ), Source = develop.EquipId, WeaponId = weaponId, Customised = true, Grade = gun.Grade };
				AddPart( recipe, tables, WeaponSlot.Receiver, gun.Receiver );
				AddPart( recipe, tables, WeaponSlot.Barrel, gun.Barrel );
				AddPart( recipe, tables, WeaponSlot.Magazine, gun.Magazine );
				AddPart( recipe, tables, WeaponSlot.Stock, gun.Stock );
				AddPart( recipe, tables, WeaponSlot.Muzzle, gun.Muzzle );
				AddPart( recipe, tables, WeaponSlot.MuzzleOption, gun.MuzzleOption );
				AddPart( recipe, tables, WeaponSlot.Sight, gun.Sight1 );
				AddPart( recipe, tables, WeaponSlot.Sight2, gun.Sight2 );
				AddPart( recipe, tables, WeaponSlot.UnderBarrel, gun.UnderBarrel );
				AddPart( recipe, tables, WeaponSlot.Option, gun.Option1 );
				AddPart( recipe, tables, WeaponSlot.Option, gun.Option2 );
				// Grades and ammunition that look the same share one: the key is the files drawn, not the part ids
				if ( !byKey.Add( string.Join( "+", recipe.Parts.Select( p => p.Parts ) ) ) ) continue;
				if ( exists != null && !exists( recipe.Parts[0].Parts ) ) { catalog.Problems.Add( $"{develop.EquipId}: receiver {recipe.Parts[0].Parts} not found" ); continue; }
				recipe.Group = GroupOfFolder( FolderOf( recipe.Parts[0].Parts ) );
				recipe.Title ??= weaponId;
				catalog.Recipes.Add( recipe );
			}

			catalog.Recipes.AddRange( sharing.Values );

			// The support weapons' grades: each after the last of its line, titled with its grade ("HAND GRENADE grade 4";
			// the line's first keeps its title, and so its id), its count, fuse and damage its own row's
			var lines = new Dictionary<string, WeaponRecipe>( StringComparer.OrdinalIgnoreCase );
			foreach ( var recipe in catalog.Recipes )
				if ( !recipe.Customised && SupportWeaponStats.For( tables, recipe.WeaponId, recipe.EquipType ) is { } stats )
				{
					recipe.Grade = stats.Grade;
					if ( stats.Step == 0 ) lines.TryAdd( BaseWeapon( recipe.WeaponId ), recipe );
				}
			foreach ( var (equip, title, stats, model) in grades.OrderBy( g => g.Stats.Step ) )
			{
				if ( !lines.TryGetValue( BaseWeapon( equip.WeaponId ), out var first ) ) { catalog.Problems.Add( $"{equip.EquipId}: a grade without its line's first" ); continue; }
				var recipe = new WeaponRecipe
				{
					Title = $"{title} grade {( stats.Grade > 0 ? stats.Grade : stats.Step + 1 )}", Source = equip.EquipId, WeaponId = equip.WeaponId,
					EquipType = equip.Type, Group = first.Group, Grade = stats.Grade, GradeOf = first, ModelOf = model.ModelOf ?? model,
					Parts = { model.Parts[0] },
				};
				int last = catalog.Recipes.FindLastIndex( r => r == first || r.GradeOf == first );
				catalog.Recipes.Insert( last + 1, recipe );
			}

			// The decoys' balloon, which every placed decoy's pack inflates into: the player's, Snake (pt07_main2, 3 and 4 are
			// the enemies' balloons, by region); a model of its own, not a weapon
			var decoys = catalog.Recipes.Where( r => !r.Customised && SupportWeaponStats.For( tables, r.WeaponId, r.EquipType ) is { Kind: SupportKind.Decoy, Use: SupportUse.Placed } ).ToList();
			if ( decoys.Count > 0 && ( exists == null || exists( DecoyBalloon ) ) )
			{
				var balloon = new WeaponRecipe
				{
					// (an EQP_SWP_ source, as support weapons have: no muzzle is looked for; no equip has this id)
					Title = "Decoy balloon", Source = "EQP_SWP_DecoyBalloon", Group = decoys[0].Group,
					Parts = { new WeaponPartRef { Slot = WeaponSlot.Receiver, Parts = DecoyBalloon } },
				};
				catalog.Recipes.Add( balloon );
				foreach ( var decoy in decoys ) decoy.Inflated = balloon;
			}

			// What only soldiers carry: their shields (the Soviets' and the private forces': the equip table has no model for
			// either) and the knife
			foreach ( var (source, title, group, parts) in SoldiersOwn )
				if ( ( exists == null || exists( parts ) ) && !catalog.Recipes.Any( r => r.Source == source ) )
					catalog.Recipes.Add( new WeaponRecipe { Title = title, Source = source, Group = group, Parts = { new WeaponPartRef { Slot = WeaponSlot.Receiver, Parts = parts } } } );

			catalog.AssignIds( taken );
			return catalog;
		}

		/// <summary>The shields' ids are the game's; the knife has none of its own.</summary>
		public const string SovietShield = "EQP_SLD_SV", PrivateForceShield = "EQP_SLD_PF_01", SoldierKnife = "EQP_BLD_Knife";

		static readonly (string Source, string Title, string Group, string Parts)[] SoldiersOwn =
		{
			(SovietShield, "Soviet shield", "Shields", "/Assets/tpp/parts/weapon/sld/sd00_main0_def_v00.parts"),
			(PrivateForceShield, "Private force shield", "Shields", "/Assets/tpp/parts/weapon/sld/sd01_main0_def_v00.parts"),
			(SoldierKnife, "Soldier's knife", "Blades", "/Assets/tpp/parts/weapon/bld/bl00_main0_def.parts"),
		};

		/// <summary>Snake's decoy balloon (the player's: TppDecoyAssetsLoader's playerDecoyType SNAKE), drawn with its puff and pop.</summary>
		public const string DecoyBalloon = "/Assets/tpp/parts/weapon/put/pt07_main0_def_v00.parts";

		/// <summary>A weapon id without its grade: "SWP_Decoy_G01" → "SWP_Decoy".</summary>
		static string BaseWeapon( string weaponId ) => System.Text.RegularExpressions.Regex.Replace( weaponId, "_G[0-9]+$", "" );

		/// <summary>
		/// Each weapon's name as the game shows it and its menu icon (<see cref="WeaponRecipe.DisplayName"/>,
		/// <see cref="WeaponRecipe.Icon"/>), from the R&amp;D table's rows (its name id and icon texture). A weapon without a
		/// row of its own (an enemy's or a placed variant) takes the name and icon of the first row found among: rows of
		/// equips firing the same gunBasic row; rows whose gun has the same receiver (the same faction first, then in R&amp;D
		/// order; Quiet's left out); a row whose equip id begins its own (the Molotov for the placed one). Still without an
		/// icon, it takes the first of its model family's ("sr02"). <paramref name="names"/> turns a lang id into text,
		/// <paramref name="exists"/> says whether a game file is there. Ids and titles stay as they were.
		/// </summary>
		public void NameAndIcon( WeaponTables tables, Func<string, string> names, Func<string, bool> exists )
		{
			int ownName = 0, borrowedName = 0, ownIcon = 0, borrowedIcon = 0;
			// Each R&D row's receiver, once (the row's equip's gun, else the gun named like the row)
			var equipWeapons = new Dictionary<string, string>( StringComparer.Ordinal );
			foreach ( var equip in tables.Equips )
				if ( equip.EquipId != null && !equipWeapons.ContainsKey( equip.EquipId ) ) equipWeapons[equip.EquipId] = equip.WeaponId;
			var rowReceivers = new Dictionary<WeaponDevelopRow, string>();
			foreach ( var row in tables.DevelopOrder )
			{
				string weaponId = equipWeapons.TryGetValue( row.EquipId, out var w ) && w != null ? w : row.EquipId.Length > 4 ? row.EquipId.Substring( 4 ) : row.EquipId;
				rowReceivers[row] = tables.Gun( weaponId )?.Receiver;
			}
			string Faction( string equipId )
			{
				if ( equipId == null || !equipId.StartsWith( "EQP_WP_", StringComparison.Ordinal ) ) return null;
				string rest = equipId.Substring( "EQP_WP_".Length );
				int cut = rest.IndexOf( '_' );
				return cut > 0 ? rest.Substring( 0, cut ) : null;
			}
			string IconFile( string icon )
			{
				if ( string.IsNullOrEmpty( icon ) ) return null;
				string path = System.IO.Path.ChangeExtension( icon, null ) + ".ftex";
				return exists == null || exists( path ) ? path : null;
			}
			var names_ = new Dictionary<WeaponRecipe, string>();
			foreach ( var recipe in Recipes )
			{
				var rows = new List<WeaponDevelopRow>();
				WeaponDevelopRow mine = null;
				bool own = recipe.Source != null && tables.Develop.TryGetValue( recipe.Source, out mine );
				if ( own ) rows.Add( mine );
				if ( recipe.WeaponId != null )
					foreach ( var equip in tables.Equips.Where( e => e.WeaponId == recipe.WeaponId && e.EquipId != recipe.Source ) )
						if ( tables.Develop.TryGetValue( equip.EquipId, out var same ) ) rows.Add( same );
				string receiver = tables.Gun( recipe.WeaponId )?.Receiver;
				if ( receiver != null )
				{
					string faction = Faction( recipe.Source );
					rows.AddRange( tables.DevelopOrder
						.Where( r => !r.EquipId.StartsWith( "EQP_WP_Quiet", StringComparison.Ordinal ) && rowReceivers[r] == receiver )
						.Select( ( r, i ) => (Row: r, Same: faction != null && Faction( r.EquipId ) == faction, Order: i) )
						.OrderBy( x => x.Same ? 0 : 1 ).ThenBy( x => x.Order ).Select( x => x.Row ) );
				}
				if ( recipe.Source != null )
					rows.AddRange( tables.DevelopOrder.Where( r => r.EquipId.Length < recipe.Source.Length && recipe.Source.StartsWith( r.EquipId, StringComparison.Ordinal ) ) );

				string name = null;
				for ( int i = 0; i < rows.Count && name == null; i++ )
					if ( names?.Invoke( rows[i].NameId )?.Trim() is { Length: > 0 } text )
					{
						name = text;
						recipe.NameId = rows[i].NameId;
						recipe.DescriptionId = rows[i].InfoId;
						if ( own && i == 0 ) ownName++; else borrowedName++;
					}
				for ( int i = 0; i < rows.Count && recipe.Icon == null; i++ )
					if ( IconFile( rows[i].Icon ) is { } icon )
					{
						recipe.Icon = icon;
						if ( own && i == 0 ) ownIcon++; else borrowedIcon++;
					}
				if ( name != null ) names_[recipe] = name;
			}
			// Still without an icon: its model family's (the first gun of it that has one, Quiet's left out)
			foreach ( var recipe in Recipes.Where( r => r.Icon == null && r.Parts.Count > 0 ) )
			{
				string family = ModelName( recipe.Parts[0].Parts );
				if ( family.Length < 4 ) continue;
				family = family.Substring( 0, 4 );
				var like = Recipes.FirstOrDefault( r => r.Icon != null && r.Parts.Count > 0 && r.Source?.StartsWith( "EQP_WP_Quiet", StringComparison.Ordinal ) != true
					&& ModelName( r.Parts[0].Parts ).StartsWith( family, StringComparison.OrdinalIgnoreCase ) );
				if ( like != null ) { recipe.Icon = like.Icon; borrowedIcon++; }
			}
			// The name shown: R&D grades that share a name keep their grade apart, as do every grade of a support weapon line
			var lines = new HashSet<WeaponRecipe>( Recipes.Where( r => r.GradeOf != null ).Select( r => r.GradeOf ) );
			foreach ( var pair in names_ )
			{
				var recipe = pair.Key;
				bool shared = recipe.Grade > 0 && ( recipe.GradeOf != null || lines.Contains( recipe ) || recipe.Customised
					&& names_.Any( other => other.Key != recipe && string.Equals( other.Value, pair.Value, StringComparison.OrdinalIgnoreCase ) ) );
				recipe.DisplayName = shared ? $"{pair.Value} grade {recipe.Grade}" : pair.Value;
			}
			Problems.Add( $"names: game {ownName}, borrowed {borrowedName}, none {Recipes.Count - names_.Count}; "
				+ $"icons: own {ownIcon}, borrowed {borrowedIcon}, none {Recipes.Count( r => r.Icon == null )}" );
		}

		/// <summary>
		/// Ground Zeroes' names and icons, from its collectible table (<paramref name="collectibleTable"/>, the text of
		/// CollectibleIdTable.lua: each weapon id with its .parts) and its weapon names (<paramref name="lang"/>,
		/// name_weapon_&lt;id&gt;); <paramref name="iconFor"/> finds a weapon id's icon file (or null).
		/// </summary>
		public static void NameGroundZeroes( WeaponCatalog catalog, string collectibleTable, LangFile lang, Func<string, string> iconFor )
		{
			if ( catalog == null || string.IsNullOrEmpty( collectibleTable ) ) return;
			var byParts = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
			foreach ( System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches( collectibleTable,
				"AddTable\\(\\s*\"(WP_[A-Za-z0-9_]+)\"\\s*,[^,]*,\\s*\"([^\"]+\\.parts)\"" ) )
			{
				// By file name: the table gives them from a folder of its own ("snr/sr01_main0_aw1_v00.parts")
				string parts = System.IO.Path.GetFileName( match.Groups[2].Value );
				if ( !byParts.TryGetValue( parts, out var ids ) ) byParts[parts] = ids = new List<string>();
				ids.Add( match.Groups[1].Value );
			}
			int named = 0, iconned = 0;
			foreach ( var recipe in catalog.Recipes )
			{
				if ( recipe.Source == null || !byParts.TryGetValue( System.IO.Path.GetFileName( recipe.Source ), out var ids ) ) continue;
				// One named in the lang file, where the table gives several
				string id = ids.FirstOrDefault( i => lang?.Get( "name_weapon_" + i ) is { Length: > 0 } ) ?? ids[0];
				if ( lang?.Get( "name_weapon_" + id )?.Trim() is { Length: > 0 } name )
				{
					recipe.DisplayName = name;
					recipe.NameId = "name_weapon_" + id;
					if ( lang.Get( "info_weapon_" + id ) != null ) recipe.DescriptionId = "info_weapon_" + id;
					named++;
				}
				foreach ( var each in new[] { id }.Concat( ids ) )
					if ( recipe.Icon == null && iconFor?.Invoke( each ) is { } icon ) { recipe.Icon = icon; iconned++; }
			}
			catalog.Problems.Add( $"names: game {named}, none {catalog.Recipes.Count - named}; icons {iconned}, none {catalog.Recipes.Count - iconned}" );
		}

		/// <summary>
		/// Ground Zeroes' weapons: every ready-assembled .parts under <see cref="AssembledFolder"/> in
		/// <paramref name="partsPaths"/> (the packages' .parts files), titled by file name.
		/// </summary>
		public static WeaponCatalog ForGroundZeroes( IEnumerable<string> partsPaths )
		{
			var catalog = new WeaponCatalog();
			foreach ( var path in partsPaths.Where( p => p != null && p.StartsWith( AssembledFolder, StringComparison.OrdinalIgnoreCase ) )
				.Distinct( StringComparer.OrdinalIgnoreCase ).OrderBy( p => p, StringComparer.Ordinal ) )
			{
				var recipe = new WeaponRecipe { Source = path, Group = GroupOfFolder( FolderOf( path ) ), Title = TitleFromEquip( null, path ) };
				recipe.Parts.Add( new WeaponPartRef { Slot = WeaponSlot.Receiver, Parts = path } );
				catalog.Recipes.Add( recipe );
			}
			catalog.AssignIds( new HashSet<string>( StringComparer.OrdinalIgnoreCase ) );
			return catalog;
		}

		/// <summary>
		/// <paramref name="count"/> of the game's paint colours, spread evenly over its list, as (material group name,
		/// variation): named as the game names the pattern (<paramref name="names"/> turns a lang id into text; the code
		/// in the file's name, wfv_camo_c10.fv2, is the suit pattern's: "woodland"), else after the file ("camo c05").
		/// </summary>
		public static List<(string Name, string Variation)> PaintChoices( WeaponTables tables, int count, Func<string, string> names = null )
		{
			var paints = new List<(string Name, string Variation)>();
			int total = tables.Paints.Count;
			for ( int i = 0; i < count && total > 0; i++ )
			{
				string variation = tables.Paints[(int)( (long)i * total / count )].Variation;
				string file = System.IO.Path.GetFileNameWithoutExtension( variation );
				string name = file.Replace( "wfv_", "" ).Replace( '_', ' ' );
				string code = file.Length >= 3 ? file[^3..] : "";
				// Only the patterns: the solid colours (wfv_scol_c00 ... c24) count on their own
				if ( names != null && file.StartsWith( "wfv_camo_", StringComparison.Ordinal ) && tables.CamoNames.TryGetValue( code, out var langId )
					&& names( langId )?.Trim() is { Length: > 0 } title )
					name = title.ToLowerInvariant();
				if ( !paints.Any( p => p.Name == name ) ) paints.Add( (name, variation) );
			}
			return paints;
		}

		static void AddPart( WeaponRecipe recipe, WeaponTables tables, WeaponSlot slot, string id )
		{
			if ( id == null || !tables.PartFiles.TryGetValue( id, out var files ) || files.Parts == null ) return;
			recipe.Parts.Add( new WeaponPartRef
			{
				Slot = slot, PartId = id, Parts = files.Parts, Package = files.Package,
				DefaultVariation = files.DefaultVariation, CamoVariation = files.CamoVariation, CleanVariation = files.CleanVariation,
			} );
		}

		/// <summary>
		/// A title for a weapon the game doesn't name: "EQP_WP_East_ar_010" → "East ar 010 (ar01_main1_aw0)"; with no equip
		/// id, the model's name ("ar00_main0_aw0").
		/// </summary>
		static string TitleFromEquip( string equipId, string parts )
		{
			string model = ModelName( parts );
			if ( equipId == null ) return model;
			string id = equipId.StartsWith( "EQP_WP_", StringComparison.Ordinal ) ? equipId.Substring( "EQP_WP_".Length ) : equipId;
			// Support weapons' ids are words run together: "EQP_SWP_SmokeGrenade" → "Smoke Grenade"
			if ( id.StartsWith( "EQP_SWP_", StringComparison.Ordinal ) )
				id = System.Text.RegularExpressions.Regex.Replace( id.Substring( "EQP_SWP_".Length ), "(?<=[a-z0-9])(?=[A-Z])", " " );
			return $"{id.Replace( '_', ' ' )} ({model})";
		}

		/// <summary>".../ar01_main1_aw0_v00.parts" → "ar01_main1_aw0".</summary>
		static string ModelName( string parts )
		{
			string model = System.IO.Path.GetFileNameWithoutExtension( parts ?? "" );
			return model.EndsWith( "_v00", StringComparison.Ordinal ) ? model.Substring( 0, model.Length - 4 ) : model;
		}

		/// <summary>
		/// Titles told apart where the game uses one name for several looks: a customised weapon gets its grade ("SVG-76
		/// grade 3"), a ready-assembled one its model ("AM D114 (hg00_main2_aw0)"), then any still shared a number. Then
		/// each id: "weapons/&lt;group&gt;/&lt;title&gt;", unique across the catalogue.
		/// </summary>
		void AssignIds( HashSet<string> taken )
		{
			foreach ( var shared in Recipes.GroupBy( r => r.Title, StringComparer.OrdinalIgnoreCase ).Where( g => g.Count() > 1 ).ToList() )
				foreach ( var recipe in shared )
					recipe.Title = recipe.Customised && recipe.Grade > 0 ? $"{recipe.Title} grade {recipe.Grade}"
						: recipe.Customised ? recipe.Title : $"{recipe.Title} ({ModelName( recipe.Parts[0].Parts )})";
			foreach ( var shared in Recipes.GroupBy( r => r.Title, StringComparer.OrdinalIgnoreCase ).Where( g => g.Count() > 1 ).ToList() )
			{
				int n = 1;
				foreach ( var recipe in shared ) recipe.Title = $"{recipe.Title} ({n++})";
			}

			foreach ( var recipe in Recipes )
			{
				string id = $"weapons/{Slug( recipe.Group )}/{Slug( recipe.Title )}";
				string unique = id;
				for ( int n = 2; !taken.Add( unique ); n++ ) unique = $"{id}_{n}";
				recipe.Id = unique;
			}
		}

		/// <summary>"AM MRS-4" → "am_mrs_4".</summary>
		public static string Slug( string text )
		{
			var builder = new StringBuilder( text?.Length ?? 0 );
			foreach ( char c in ( text ?? "" ).ToLowerInvariant() )
			{
				if ( c < 128 && char.IsLetterOrDigit( c ) ) builder.Append( c );
				else if ( builder.Length > 0 && builder[builder.Length - 1] != '_' ) builder.Append( '_' );
			}
			string slug = builder.ToString().TrimEnd( '_' );
			return slug.Length > 0 ? slug : "weapon";
		}
	}
}
