using System;
using System.Collections.Generic;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>One row of EquipIdTable.lua: an equip id the game hands out (soldiers' guns, pickups, buddies' weapons; grenades, mines and the other support weapons).</summary>
	public sealed class EquipWeaponRow
	{
		/// <summary>"EQP_WP_East_ar_010".</summary>
		public string EquipId;

		/// <summary>"EQP_TYPE_Assault".</summary>
		public string Type;

		/// <summary>The gunBasic row it fires with, "WP_East_ar_010"; null for none (shields).</summary>
		public string WeaponId;

		/// <summary>What it looks like: a .parts ("/Assets/tpp/parts/weapon/assemble/asr/ar01_main1_aw0_v00.parts") or, for a few, an .fmdl.</summary>
		public string Parts;

		/// <summary>The package the game loads it from ("" for none).</summary>
		public string Package;

		public override string ToString() => $"{EquipId} {Type} {WeaponId} {Parts}";
	}

	/// <summary>One gunBasic row of EquipParameters.lua: the parts a weapon is built from, each a part id or null for none.</summary>
	public sealed class GunBasicRow
	{
		/// <summary>"WP_10101".</summary>
		public string WeaponId;

		public string Receiver, Barrel, Magazine, Stock, Muzzle, MuzzleOption, Sight1, Sight2, UnderBarrel, Option1, Option2;

		/// <summary>The grade the R&amp;D menu shows (1-15).</summary>
		public int Grade;

		/// <summary>The part ids in the game's order, nulls included.</summary>
		public string[] Parts => new[] { Receiver, Barrel, Magazine, Stock, Muzzle, MuzzleOption, Sight1, Sight2, UnderBarrel, Option1, Option2 };

		/// <summary>The parts joined with "+", for telling apart rows that look the same.</summary>
		public string PartsKey
		{
			get
			{
				var builder = new StringBuilder();
				foreach ( var part in Parts ) builder.Append( part ?? "-" ).Append( '+' );
				return builder.ToString();
			}
		}

		public override string ToString() => $"{WeaponId}: {PartsKey} grade {Grade}";
	}

	/// <summary>
	/// A customisation part's files, from ChimeraPartsPackageTable.lua's packageInfos: its .parts and package, and the
	/// three variations the game dresses it with: camo-ready ("_cam": a base the paint layer shows on), clean ("_clv")
	/// and default (under "/default/"), each with its package. Any may be null.
	/// </summary>
	public sealed class ChimeraPartFiles
	{
		public string Parts, Package, CamoVariation, CamoPackage, CleanVariation, CleanPackage, DefaultVariation, DefaultPackage;

		public override string ToString() => Parts;
	}

	/// <summary>One item of the R&amp;D menu's ITEM arm (EquipDevelopConstSetting.lua): one grade of it.</summary>
	public sealed class ItemDevelopRow
	{
		/// <summary>Its place among the R&amp;D rows (0-based) and its development id (12020).</summary>
		public int Index, DevelopId;

		/// <summary>"EQP_IT_Nvg".</summary>
		public string EquipId;

		/// <summary>"name_it_12020", "info_it_12020", and the icon's path without extension.</summary>
		public string NameId, InfoId, Icon;

		/// <summary>Its grade (EquipDevelopFlowSetting), 0 when not given.</summary>
		public int Grade;
	}

	/// <summary>One weapon of the R&amp;D menu (EquipDevelopConstSetting.lua): its equip id and the lang ids of its name and description.</summary>
	public sealed class WeaponDevelopRow
	{
		/// <summary>"EQP_WP_10101" or "EQP_WP_West_hg_010".</summary>
		public string EquipId;

		/// <summary>"name_wp_1000".</summary>
		public string NameId;

		/// <summary>"info_wp_1000".</summary>
		public string InfoId;

		/// <summary>The menu icon texture's path without extension, or null.</summary>
		public string Icon;

		/// <summary>The R&amp;D development group ("EQP_DEV_GROUP_WEAPON_010"): one per weapon line, every grade of it alike.</summary>
		public string Group;

		/// <summary>
		/// The lang ids of the ability lines the R&amp;D menu shows for it ("ability_1004", Stopping Power Up [1]), in order;
		/// empty when none. A support weapon's grades differ only in these (<see cref="SupportWeaponStats.For"/>).
		/// </summary>
		public string[] Abilities = Array.Empty<string>();
	}

	/// <summary>
	/// The Phantom Pain's weapon tables, read from its Lua data scripts with <see cref="LuaData"/> (data only):
	/// <list type="bullet">
	/// <item><c>/Tpp/Scripts/Equip/EquipIdTable.lua</c>: every equip id with its type, weapon id, .parts and package
	/// (<see cref="Equips"/>);</item>
	/// <item><c>/Assets/tpp/level_asset/weapon/ParameterTables/parts/EquipParameters.lua</c> (ReloadEquipParameterTables2,
	/// the full table with ids in every row; the older copy under /Tpp/Scripts/Equip lacks them): each weapon id's parts
	/// (<see cref="GunBasic"/>), and the raw rows of every part table (<see cref="PartRows"/>) for the stats;</item>
	/// <item><c>/Tpp/Scripts/Equip/ChimeraPartsPackageTable.lua</c>: each part id's files (<see cref="PartFiles"/>) and the
	/// paint colours (<see cref="Paints"/>);</item>
	/// <item><c>/Assets/tpp/motherbase/script/EquipDevelopConstSetting.lua</c>: the R&amp;D menu's weapons and their names
	/// (<see cref="Develop"/>).</item>
	/// </list>
	/// Engine constants ("TppEquip.RC_10001") come through as their names without the "TppEquip." prefix; "*_None" and 0
	/// become null. Ground Zeroes has none of these (its weapons are set up in code). Engine-neutral.
	/// </summary>
	public sealed class WeaponTables
	{
		public const string EquipIdPath = "/Tpp/Scripts/Equip/EquipIdTable.lua";
		public const string ParametersPath = "/Assets/tpp/level_asset/weapon/ParameterTables/parts/EquipParameters.lua";
		public const string ChimeraPath = "/Tpp/Scripts/Equip/ChimeraPartsPackageTable.lua";
		public const string DevelopPath = "/Assets/tpp/motherbase/script/EquipDevelopConstSetting.lua";
		public const string DamagePath = "/Assets/tpp/level_asset/damage/ParameterTables/DamageParameterTables.lua";
		public const string FlowPath = "/Assets/tpp/motherbase/script/EquipDevelopFlowSetting.lua";
		public const string BlastPath = "/Assets/tpp/level_asset/weapon/ParameterTables/EquipParameterTables.lua";

		public readonly List<EquipWeaponRow> Equips = new List<EquipWeaponRow>();
		public readonly Dictionary<string, GunBasicRow> GunBasic = new Dictionary<string, GunBasicRow>( StringComparer.Ordinal );

		/// <summary>Every part table's rows by the row's own id ("receiver" → "RC_10001" → its values, id first), for the stats.</summary>
		public readonly Dictionary<string, Dictionary<string, object[]>> PartRows = new Dictionary<string, Dictionary<string, object[]>>( StringComparer.Ordinal );

		/// <summary>
		/// Every parameter table's rows in file order (the pool tables, "receiverParamSetsSound" and the like, are read by
		/// 0-based index from the keyed rows).
		/// </summary>
		public readonly Dictionary<string, List<object[]>> PartLists = new Dictionary<string, List<object[]>>( StringComparer.Ordinal );

		/// <summary>Each part id's files; parts with no model of their own (barrels built into a receiver) are absent.</summary>
		public readonly Dictionary<string, ChimeraPartFiles> PartFiles = new Dictionary<string, ChimeraPartFiles>( StringComparer.Ordinal );

		/// <summary>The paint colours in the game's order: each a variation laying a pattern on every paintable weapon material, and its package.</summary>
		public readonly List<(string Variation, string Package)> Paints = new List<(string, string)>();

		/// <summary>The R&amp;D menu's weapons, by equip id.</summary>
		public readonly Dictionary<string, WeaponDevelopRow> Develop = new Dictionary<string, WeaponDevelopRow>( StringComparer.Ordinal );

		/// <summary>The R&amp;D menu's weapons in its own order.</summary>
		/// <summary>The lang id of each camo code's name ("c10": name_st_19021, WOODLAND), from the suits of the R&amp;D menu.</summary>
		public readonly Dictionary<string, string> CamoNames = new Dictionary<string, string>( StringComparer.Ordinal );

		/// <summary>
		/// The lang id of each suit's name by the key its R&amp;D icon is named with (ui_st_&lt;key&gt;_alp: "sna2", "nin0",
		/// "dla", "sna0_c00", "sna0_gld"), the first row of each; the key starts with the body's model code (<see cref="OutfitNames"/>).
		/// </summary>
		public readonly Dictionary<string, string> SuitNames = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		public readonly List<WeaponDevelopRow> DevelopOrder = new List<WeaponDevelopRow>();

		/// <summary>The equip table's items (EQP_IT_*: the boxes, NVG, the cigar ...), each with its model (.parts, .fmdl, or none).</summary>
		public readonly List<EquipWeaponRow> ItemEquips = new List<EquipWeaponRow>();

		/// <summary>
		/// The R&amp;D menu's ITEM rows (EquipDevelopConstSetting, development type Equip), every grade of each: several
		/// grades share an equip id (the NVG's five), each with its grade (EquipDevelopFlowSetting).
		/// </summary>
		public readonly List<ItemDevelopRow> ItemDevelop = new List<ItemDevelopRow>();

		/// <summary>Each R&amp;D row's place among them all (0-based), as the flow table counts them.</summary>
		int developIndex;

		/// <summary>What couldn't be read, for the log.</summary>
		public readonly List<string> Problems = new List<string>();

		/// <summary>DamageParameterTables' rows by attack id ("ATK_30102"): {id, lethal, stamina, impact, ...}.</summary>
		public readonly Dictionary<string, object[]> Damage = new Dictionary<string, object[]>( StringComparer.Ordinal );

		/// <summary>EquipParameterTables' BlastParameter rows by blast id ("BLA_ms03"): {id, ?, radius m, ?}.</summary>
		public readonly Dictionary<string, object[]> Blasts = new Dictionary<string, object[]>( StringComparer.Ordinal );

		/// <summary>
		/// EquipParameterTables' SupportWeaponParameter rows by support weapon id ("SWP_Grenade"): {id, carried, fuse or
		/// arming seconds, a lasting time (a smoke cloud's seconds), grade}.
		/// </summary>
		public readonly Dictionary<string, object[]> SupportWeapons = new Dictionary<string, object[]>( StringComparer.Ordinal );

		/// <summary>
		/// Reads the tables through <paramref name="read"/> (a game file's bytes by path, null when absent). A table that is
		/// missing or unreadable is noted in <see cref="Problems"/> and left empty.
		/// </summary>
		public static WeaponTables Read( Func<string, byte[]> read )
		{
			var tables = new WeaponTables();
			tables.Run( read, EquipIdPath, "TppEquip.ReloadEquipIdTable", tables.ReadEquipIds );
			tables.Run( read, ParametersPath, "TppEquip.ReloadEquipParameterTables2", tables.ReadParameters );
			tables.Run( read, ChimeraPath, "TppEquip.ReloadChimeraPartsInfoTable", tables.ReadChimera );
			tables.Run( read, DevelopPath, "TppMotherBaseManagement.RegCstDev", null, tables.ReadDevelop );
			tables.Run( read, DamagePath, "TppDamage.ReloadDamageParameter", tables.ReadDamage );
			tables.Run( read, BlastPath, "TppEquip.ReloadEquipParameterTables", tables.ReadBlasts );
			tables.Run( read, FlowPath, "TppMotherBaseManagement.RegFlwDev", null, tables.ReadFlow );
			return tables;
		}

		void Run( Func<string, byte[]> read, string path, string function, Action<LuaTable> table, Action<LuaTable> eachCall = null )
		{
			byte[] data;
			try
			{
				data = read( path );
			}
			catch ( Exception e )
			{
				Problems.Add( $"{path}: {e.Message}" );
				return;
			}
			if ( data == null ) { Problems.Add( $"{path}: not found" ); return; }
			try
			{
				var chunk = LuaData.Run( data, null, 50_000_000 );
				bool any = false;
				foreach ( var call in chunk.CallsTo( function ) )
				{
					if ( call.Table == null ) continue;
					any = true;
					if ( table != null ) { table( call.Table ); break; }
					eachCall?.Invoke( call.Table );
				}
				if ( !any ) Problems.Add( $"{path}: no {function} call" );
			}
			catch ( Exception e ) when ( e is LuaDataException || e is InvalidCastException || e is IndexOutOfRangeException || e is ArgumentException )
			{
				Problems.Add( $"{path}: {e.Message}" );
			}
		}

		/// <summary>An engine constant or value as text: "TppEquip.RC_10001" → "RC_10001"; "*_None", 0 and nil → null.</summary>
		public static string Id( object value )
		{
			string text = value is LuaExternal external ? external.Name : value as string;
			if ( text == null ) return null;
			int dot = text.LastIndexOf( '.' );
			if ( dot >= 0 && value is LuaExternal ) text = text.Substring( dot + 1 );
			if ( text.Length == 0 || text.EndsWith( "_None", StringComparison.Ordinal ) || text.EndsWith( "_", StringComparison.Ordinal ) ) return null;
			return text;
		}

		static string Text( object value ) => value as string is { Length: > 0 } text ? text : null;

		static object At( LuaTable row, int index ) => index <= row.Length ? row.Array[index - 1] : null;

		void ReadEquipIds( LuaTable table )
		{
			foreach ( var item in table.Array )
			{
				if ( !( item is LuaTable row ) || row.Length < 5 ) continue;
				var equip = new EquipWeaponRow
				{
					EquipId = Id( At( row, 1 ) ), Type = Id( At( row, 2 ) ), WeaponId = Id( At( row, 3 ) ),
					Parts = Text( At( row, 5 ) ), Package = Text( At( row, 6 ) ) ?? "",
				};
				// Weapons and support weapons (grenades, mines, the decoy...): the ones with a model
				if ( equip.EquipId != null && ( equip.EquipId.StartsWith( "EQP_WP_", StringComparison.Ordinal ) || equip.EquipId.StartsWith( "EQP_SWP_", StringComparison.Ordinal ) ) ) Equips.Add( equip );
				else if ( equip.EquipId != null && equip.EquipId.StartsWith( "EQP_IT_", StringComparison.Ordinal ) ) ItemEquips.Add( equip );
			}
		}

		void ReadParameters( LuaTable table )
		{
			foreach ( var pair in table.Pairs() )
			{
				if ( !( pair.Key is string name ) || !( pair.Value is LuaTable rows ) ) continue;
				var byId = new Dictionary<string, object[]>( StringComparer.Ordinal );
				var list = new List<object[]>();
				foreach ( var item in rows.Array )
				{
					// A pool row keeps its place even when empty, so the indices still line up
					if ( !( item is LuaTable row ) || row.Length == 0 ) { list.Add( Array.Empty<object>() ); continue; }
					var values = new object[row.Length];
					for ( int i = 0; i < row.Length; i++ ) values[i] = row.Array[i] is LuaExternal e ? Id( e ) ?? "" : row.Array[i];
					list.Add( values );
					if ( values[0] is string id && id.Length > 0 && !byId.ContainsKey( id ) ) byId.Add( id, values );
				}
				PartRows[name] = byId;
				PartLists[name] = list;
				if ( name != "gunBasic" ) continue;
				foreach ( var item in rows.Array )
				{
					// weaponId, receiver, barrel, ammo, stock, muzzle, muzzleOption, sight, sight, underBarrel, option, option, grade
					if ( !( item is LuaTable row ) || row.Length < 13 ) continue;
					var gun = new GunBasicRow
					{
						WeaponId = Id( At( row, 1 ) ), Receiver = Id( At( row, 2 ) ), Barrel = Id( At( row, 3 ) ), Magazine = Id( At( row, 4 ) ),
						Stock = Id( At( row, 5 ) ), Muzzle = Id( At( row, 6 ) ), MuzzleOption = Id( At( row, 7 ) ), Sight1 = Id( At( row, 8 ) ),
						Sight2 = Id( At( row, 9 ) ), UnderBarrel = Id( At( row, 10 ) ), Option1 = Id( At( row, 11 ) ), Option2 = Id( At( row, 12 ) ),
						Grade = LuaData.Int( At( row, 13 ) ) ?? 0,
					};
					if ( gun.WeaponId != null && !GunBasic.ContainsKey( gun.WeaponId ) ) GunBasic.Add( gun.WeaponId, gun );
				}
			}
		}

		void ReadDamage( LuaTable table )
		{
			if ( !( table.Get( "DamageParameter" ) is LuaTable rows ) ) { Problems.Add( $"{DamagePath}: no DamageParameter" ); return; }
			foreach ( var item in rows.Array )
			{
				if ( !( item is LuaTable row ) || row.Length < 2 ) continue;
				var values = new object[row.Length];
				for ( int i = 0; i < row.Length; i++ ) values[i] = row.Array[i] is LuaExternal e ? Id( e ) ?? "" : row.Array[i];
				if ( values[0] is string id && id.Length > 0 && !Damage.ContainsKey( id ) ) Damage.Add( id, values );
			}
		}

		void ReadBlasts( LuaTable table )
		{
			if ( !( table.Get( "BlastParameter" ) is LuaTable rows ) ) { Problems.Add( $"{BlastPath}: no BlastParameter" ); return; }
			foreach ( var item in rows.Array )
			{
				if ( !( item is LuaTable row ) || row.Length < 3 ) continue;
				var values = new object[row.Length];
				for ( int i = 0; i < row.Length; i++ ) values[i] = row.Array[i] is LuaExternal e ? Id( e ) ?? "" : row.Array[i];
				if ( values[0] is string id && id.Length > 0 && !Blasts.ContainsKey( id ) ) Blasts.Add( id, values );
			}
			if ( table.Get( "SupportWeaponParameter" ) is LuaTable support )
				foreach ( var item in support.Array )
				{
					if ( !( item is LuaTable row ) || row.Length < 3 ) continue;
					var values = new object[row.Length];
					for ( int i = 0; i < row.Length; i++ ) values[i] = row.Array[i] is LuaExternal e ? Id( e ) ?? "" : row.Array[i];
					if ( values[0] is string id && id.Length > 0 && !SupportWeapons.ContainsKey( id ) ) SupportWeapons.Add( id, values );
				}
		}

		void ReadChimera( LuaTable table )
		{
			var infos = table.Get( "packageInfos" ) as LuaTable;
			var colors = table.Get( "color" ) as LuaTable;
			if ( colors != null )
				foreach ( var item in colors.Array )
					if ( item is LuaTable row && Text( At( row, 1 ) ) is { } variation ) Paints.Add( (variation, Text( At( row, 2 ) )) );
			if ( infos == null ) { Problems.Add( $"{ChimeraPath}: no packageInfos" ); return; }

			foreach ( var pair in table.Pairs() )
			{
				if ( !( pair.Key is string kind ) || kind == "packageInfos" || kind == "color" || !( pair.Value is LuaTable rows ) ) continue;
				foreach ( var item in rows.Array )
				{
					if ( !( item is LuaTable row ) || row.Length < 2 ) continue;
					string id = Id( At( row, 1 ) );
					int index = LuaData.Int( At( row, 2 ) ) ?? 0;
					if ( id == null || index < 1 || index > infos.Length || !( infos.Array[index - 1] is LuaTable info ) ) continue;
					PartFiles[id] = new ChimeraPartFiles
					{
						Parts = Text( At( info, 1 ) ), Package = Text( At( info, 2 ) ),
						CamoVariation = Text( At( info, 3 ) ), CamoPackage = Text( At( info, 4 ) ),
						CleanVariation = Text( At( info, 5 ) ), CleanPackage = Text( At( info, 6 ) ),
						DefaultVariation = Text( At( info, 7 ) ), DefaultPackage = Text( At( info, 8 ) ),
					};
				}
			}
		}

		void ReadDevelop( LuaTable row )
		{
			int index = developIndex++;
			string equip = Id( row.Get( "p01" ) );
			if ( equip != null && equip.StartsWith( "EQP_IT_", StringComparison.Ordinal ) && Id( row.Get( "p02" ) ) == "EQP_DEV_TYPE_Equip" )
				ItemDevelop.Add( new ItemDevelopRow
				{
					Index = index, DevelopId = LuaData.Int( row.Get( "p00" ) ) ?? 0, EquipId = equip, NameId = Text( row.Get( "p06" ) ),
					InfoId = Text( row.Get( "p07" ) ), Icon = Text( row.Get( "p08" ) ),
				} );
			// A suit: its icon names the camo code its pattern is (ui_st_sna0_c10: WOODLAND), the codes weapon paints share
			if ( equip == "EQP_SUIT" && Text( row.Get( "p08" ) ) is { } icon && Text( row.Get( "p06" ) ) is { } suitName )
			{
				int at = icon.IndexOf( "_sna0_c", StringComparison.Ordinal );
				if ( at >= 0 && icon.Length >= at + 9 ) CamoNames.TryAdd( icon.Substring( at + 6, 3 ), suitName );
				string file = System.IO.Path.GetFileNameWithoutExtension( icon );
				if ( file.StartsWith( "ui_st_", StringComparison.OrdinalIgnoreCase ) && file.EndsWith( "_alp", StringComparison.OrdinalIgnoreCase ) && file.Length > 10 )
					SuitNames.TryAdd( file.Substring( 6, file.Length - 10 ), suitName );
			}
			if ( equip == null || !( equip.StartsWith( "EQP_WP_", StringComparison.Ordinal ) || equip.StartsWith( "EQP_SWP_", StringComparison.Ordinal ) ) || Develop.ContainsKey( equip ) ) return;
			var develop = new WeaponDevelopRow
			{
				EquipId = equip, NameId = Text( row.Get( "p06" ) ), InfoId = Text( row.Get( "p07" ) ), Icon = Text( row.Get( "p08" ) ),
				Group = Id( row.Get( "p09" ) ),
			};
			// Its ability lines: p10 on, while they last (p30 on are other things)
			var abilities = new List<string>();
			for ( int p = 10; p < 30 && Text( row.Get( $"p{p}" ) ) is { } ability; p++ )
				if ( ability.StartsWith( "ability_", StringComparison.Ordinal ) ) abilities.Add( ability );
			develop.Abilities = abilities.ToArray();
			Develop.Add( equip, develop );
			DevelopOrder.Add( develop );
		}

		/// <summary>An R&amp;D flow row: the grade (p52) of the R&amp;D row at its place (p50); kept for the items.</summary>
		void ReadFlow( LuaTable row )
		{
			if ( !( LuaData.Int( row.Get( "p50" ) ) is int index ) || !( LuaData.Int( row.Get( "p52" ) ) is int grade ) ) return;
			foreach ( var item in ItemDevelop )
				if ( item.Index == index ) item.Grade = grade;
		}

		/// <summary>
		/// The root of a weapon's fire sounds ("ar01", "hg00"): its receiver row's sound index (0-based) into
		/// receiverParamSetsSound. Null when the weapon has no gunBasic row or the index is out of range.
		/// </summary>
		public string FireSoundRoot( string weaponId )
		{
			var receiver = Row( "receiver", Gun( weaponId )?.Receiver );
			if ( receiver == null || receiver.Length < 6 || !( LuaData.Int( receiver[5] ) is int index ) ) return null;
			if ( !PartLists.TryGetValue( "receiverParamSetsSound", out var sounds ) || index < 0 || index >= sounds.Count ) return null;
			return sounds[index].Length > 0 ? Text( sounds[index][0] ) : null;
		}

		/// <summary>What the game adds to a sound root for a suppressed gun's shots ("sfx_w_p_ar01_sup_active").</summary>
		public const string SuppressedSound = "_sup";

		/// <summary>
		/// How many shots the gun's suppressor lasts (muzzleOption: {id, factor, durability, is a suppressor}): -1 when it
		/// never wears out (built in), 0 when the gun has none.
		/// </summary>
		public int SuppressorShots( string weaponId ) =>
			Row( "muzzleOption", Gun( weaponId )?.MuzzleOption ) is { Length: > 3 } option && LuaData.Int( option[3] ) == 1
				? LuaData.Int( option[2] ) is int shots && shots > 0 ? shots : -1 : 0;

		/// <summary>
		/// Whether a weapon has a suppressor: its muzzle option's row says so (its fourth column; muzzle brakes have 0), a
		/// suppressor built into the gun, without a part to see, included.
		/// </summary>
		public bool IsSuppressed( string weaponId ) =>
			Row( "muzzleOption", Gun( weaponId )?.MuzzleOption ) is { Length: > 3 } option && LuaData.Int( option[3] ) == 1;

		/// <summary><see cref="FireSoundRoot"/>, with <see cref="SuppressedSound"/> for a suppressed weapon.</summary>
		public string FireSound( string weaponId ) =>
			FireSoundRoot( weaponId ) is { } root ? IsSuppressed( weaponId ) ? root + SuppressedSound : root : null;

		/// <summary>The gunBasic row of a weapon id, or null.</summary>
		public GunBasicRow Gun( string weaponId ) => weaponId != null && GunBasic.TryGetValue( weaponId, out var row ) ? row : null;

		/// <summary>A part table's row by its id ("receiver", "RC_10001"), or null.</summary>
		public object[] Row( string table, string id ) => id != null && PartRows.TryGetValue( table, out var rows ) && rows.TryGetValue( id, out var row ) ? row : null;
	}
}
