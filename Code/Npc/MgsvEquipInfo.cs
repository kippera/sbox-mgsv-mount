using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// What the game's equip menu knows of the weapon on this object (the mount's guns, support weapons, shields and items
/// have one; a Ground Zeroes gun only with The Phantom Pain mounted too, as without it the gun is just a prop: check
/// <see cref="Find"/> for null), for player addons drawing that menu: its slot (<see cref="Category"/>), equip id, R&amp;D grade, name
/// without its grade, damage tag, suppressor, and the lang ids of its name and description (read them with
/// <see cref="Resource.MgsvLang.Text(string)"/>, in the player's language; the prefab's own title is English).
/// </summary>
[Title( "MGSV Equip Info" ), Category( "Metal Gear Solid V" ), Icon( "info" )]
public sealed class MgsvEquipInfo : Component
{
	/// <summary>The equip menu's slots: the weapon slots PRIMARY (HIP), PRIMARY (BACK), SECONDARY, SUPPORT, and the item arm.</summary>
	public enum Categories { PrimaryHip, PrimaryBack, Secondary, Support, Item }

	/// <summary>The damage tag the menu shows: none, DMG (lethal), STN (stun), ZZZ (sleep).</summary>
	public enum DamageTags { None, Lethal, Stun, Sleep }

	/// <summary>
	/// Which slot the game equips it in: handguns and SMGs secondary; assault rifles, shotguns and grenade launchers the
	/// hip; sniper rifles, machine guns, missiles and shields the back; thrown and placed weapons support; items the item arm.
	/// </summary>
	[Property] public Categories Category { get; set; }

	/// <summary>The game's equip id ("EQP_WP_30001", "EQP_SWP_Grenade_G02", "EQP_IT_Nvg"); a Ground Zeroes gun's .parts path.</summary>
	[Property] public string EquipId { get; set; }

	/// <summary>Its R&amp;D grade (1 to 12: the E-RB WH GEN.'s last is 12); 0 where the game gives none (Ground Zeroes, shields).</summary>
	[Property] public int Grade { get; set; }

	/// <summary>Its name in English without the " grade N" that keeps R&amp;D grades apart ("AM MRS-4").</summary>
	[Property] public string BaseName { get; set; }

	[Property] public DamageTags DamageTag { get; set; }

	/// <summary>Fitted with a suppressor.</summary>
	[Property] public bool Suppressed { get; set; }

	/// <summary>How many shots its suppressor lasts: -1 never wears out (built in, or not known), 0 none.</summary>
	[Property] public int SuppressorShots { get; set; }

	/// <summary>The lang id of the name the game shows ("name_wp_1000"), or null.</summary>
	[Property] public string NameId { get; set; }

	/// <summary>The lang id of its description ("info_wp_1000"), or null (a few have none in the game's text).</summary>
	[Property] public string DescriptionId { get; set; }

	/// <summary>The lang id of the menu's label for its slot ("eqp_cross_primary_H" PRIMARY WEAPON (HIP) ...).</summary>
	public string CategoryLabelId => Category switch
	{
		Categories.PrimaryHip => "eqp_cross_primary_H",
		Categories.PrimaryBack => "eqp_cross_primary_B",
		Categories.Secondary => "eqp_cross_secondary",
		Categories.Support => "eqp_cross_support",
		_ => "eqp_cross_item",
	};

	/// <summary>
	/// How the player holds it: one of the player graph's "weapon" values (rifle, handgun, smg, shotgun, machinegun,
	/// missile, throw, shield; <see cref="FoxEngine.Formats.PlayerHolds"/>), or empty (an item: none of them). The sniper
	/// rifles, the grenade launchers and the smg family sm02 are held as the rifle; thrown and placed support weapons are
	/// thrown; the shield is the shield.
	/// </summary>
	[Property] public string Hold { get; set; }

	/// <summary>The lang id of its damage tag's label ("damage_type_dmg" DMG, "_stn" STN, "_zzz" ZZZ), or null for none.</summary>
	public string DamageLabelId => EquipRules.LabelOf( (EquipDamage)(int)DamageTag );

	/// <summary>The equip info of the weapon on <paramref name="weapon"/> (its own object), or null.</summary>
	public static MgsvEquipInfo Find( GameObject weapon ) =>
		weapon.IsValid() ? weapon.Components.Get<MgsvEquipInfo>( FindMode.EverythingInSelf ) : null;

	/// <summary>Adds the info to a weapon prefab being built.</summary>
	internal static MgsvEquipInfo Give( GameObject go, EquipCategory category, string equipId, int grade, string name, EquipDamage damage, int suppressorShots,
		string nameId, string descriptionId, string hold = null )
	{
		var info = go.AddComponent<MgsvEquipInfo>();
		info.Category = (Categories)(int)category;
		info.EquipId = equipId;
		info.Grade = grade;
		info.BaseName = EquipRules.BaseName( name );
		info.DamageTag = (DamageTags)(int)damage;
		info.Suppressed = suppressorShots != 0;
		info.SuppressorShots = suppressorShots;
		info.NameId = nameId;
		info.DescriptionId = descriptionId;
		info.Hold = hold ?? "";
		return info;
	}
}
