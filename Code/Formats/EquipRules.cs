using System;

namespace FoxEngine.Formats
{
	/// <summary>Where the game's equip menu puts a weapon (its weapon slots: PRIMARY_HIP, PRIMARY_BACK, SECONDARY, SUPPORT; and the item arm).</summary>
	public enum EquipCategory { PrimaryHip, PrimaryBack, Secondary, Support, Item }

	/// <summary>The damage tag the equip menu shows for a weapon: DMG (lethal), STN (stun), ZZZ (sleep), or none.</summary>
	public enum EquipDamage { None, Lethal, Stun, Sleep }

	/// <summary>
	/// The equip menu's rules for a weapon, engine-neutral. Its slot by equip type, as the game equips them: handguns and
	/// SMGs secondary; assault rifles, shotguns and grenade launchers on the hip; sniper rifles, machine guns, missiles and
	/// shields on the back (the game checks only the missiles there; the rest is how its starting loadouts and menus place
	/// them); throwing and placed weapons support; items the item arm. Its damage tag by its attack's damage row
	/// (DamageParameterTables: life taken, column 1, is lethal; else the sleep flag, column 15; else the stun flag, column 16).
	/// </summary>
	public static class EquipRules
	{
		/// <summary>The menu slot for an equip type ("EQP_TYPE_Assault"), else for a spawn menu group ("Assault rifles"); null for neither.</summary>
		public static EquipCategory? CategoryOf( string equipType, string group )
		{
			switch ( equipType )
			{
				case "EQP_TYPE_Handgun": case "EQP_TYPE_Submachinegun": return EquipCategory.Secondary;
				case "EQP_TYPE_Assault": case "EQP_TYPE_Shotgun": case "EQP_TYPE_GrenadeLauncher": return EquipCategory.PrimaryHip;
				case "EQP_TYPE_Sniper": case "EQP_TYPE_Machinegun": case "EQP_TYPE_Missile": case "EQP_TYPE_Shield": return EquipCategory.PrimaryBack;
				case "EQP_TYPE_Throwing": case "EQP_TYPE_Placed": return EquipCategory.Support;
				case "EQP_TYPE_Item": return EquipCategory.Item;
			}
			switch ( group )
			{
				case "Handguns": case "Submachine guns": return EquipCategory.Secondary;
				case "Assault rifles": case "Shotguns": case "Grenade launchers": return EquipCategory.PrimaryHip;
				case "Sniper rifles": case "Machine guns": case "Missiles": case "Shields": return EquipCategory.PrimaryBack;
				case "Throwing": case "Placed": return EquipCategory.Support;
				case "Items": return EquipCategory.Item;
			}
			return null;
		}

		/// <summary>The damage tag of an attack's DamageParameterTables row ({id, life, stamina, ...}); none for no row.</summary>
		public static EquipDamage DamageOf( object[] damageRow )
		{
			if ( damageRow == null ) return EquipDamage.None;
			if ( Number( damageRow, 1 ) > 0f ) return EquipDamage.Lethal;
			if ( Number( damageRow, 15 ) == 1f ) return EquipDamage.Sleep;
			if ( Number( damageRow, 16 ) == 1f ) return EquipDamage.Stun;
			return EquipDamage.None;
		}

		/// <summary>The lang id of a damage tag's label (tpp_hud/gz_hud: "DMG", "STN", "ZZZ"), or null for none.</summary>
		public static string LabelOf( EquipDamage damage )
		{
			switch ( damage )
			{
				case EquipDamage.Lethal: return "damage_type_dmg";
				case EquipDamage.Stun: return "damage_type_stn";
				case EquipDamage.Sleep: return "damage_type_zzz";
				default: return null;
			}
		}

		/// <summary>The weapon's name without the " grade N" the mount adds where R&amp;D grades share one.</summary>
		public static string BaseName( string displayName )
		{
			if ( displayName == null ) return null;
			int at = displayName.LastIndexOf( " grade ", StringComparison.Ordinal );
			return at > 0 && int.TryParse( displayName.Substring( at + 7 ), out _ ) ? displayName.Substring( 0, at ) : displayName;
		}

		static float Number( object[] row, int index ) => row == null || index >= row.Length ? 0f : row[index] switch
		{
			double d => (float)d,
			float f => f,
			int i => i,
			long l => l,
			_ => 0f,
		};
	}
}
