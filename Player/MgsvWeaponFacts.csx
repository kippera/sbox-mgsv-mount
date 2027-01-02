using System;
using System.Collections.Generic;
using Sandbox;

// What the game says of a weapon or item, for the weapon menu and the HUD: the mount's MgsvEquipInfo on its own
// object (mount b3d5743 and later), read once per weapon. Its words are the game's: lang ids, looked up through
// MgsvGameText. A weapon without it (Sandbox's own, a Ground Zeroes gun without The Phantom Pain, an older mount) has
// no facts, and the menu goes by its own rules.

/// <summary>The game's facts of one weapon (its menu category, damage tag, grade and words), or none.</summary>
public sealed class MgsvWeaponFacts
{
	// The game's menu categories, and damage tags (as the mount's MgsvEquipInfo names them)
	public const int NoCategory = -1, PrimaryHip = 0, PrimaryBack = 1, Secondary = 2, Support = 3, Item = 4;
	public const int Untagged = 0, Lethal = 1, Stun = 2, Sleep = 3;

	// The damage tag as the weapon box shows it (the game's tag picture, tinted; its word dark on it): the picture is
	// node e1d2a307 of UI_hud_eqp_body (named in each box's script: a const can't name another script's) at its group's
	// scale, about the box's middle; its word in cmn-mb-art-M. The tints are ours (red for lethal, cyan for the rest),
	// matched by eye to the game's captures
	public const string TagFont = "cmn-mb-art-M";
	public const float TagScale = 0.7784f, TagX = -7.271f * 0.7784f, TagY = 1.541f * 0.7784f, TagTextHigh = 0.95f;
	public const float TagAlpha = 0.8f, TagTextAlpha = 0.9f, TagTextGrey = 0.126f;

	public bool Known;
	public int Category = NoCategory;
	public int Damage = Untagged;
	public int Grade;
	public string NameId, DescriptionId, DamageLabelId;

	/// <summary>How it is held, once MgsvHold.Of has decided it.</summary>
	public MgsvHold Held;

	const string Part = "equip info";
	const int KeepMost = 256;
	static readonly MgsvWeaponFacts Nothing = new MgsvWeaponFacts();
	static readonly Dictionary<GameObject, MgsvWeaponFacts> known = new Dictionary<GameObject, MgsvWeaponFacts>();
	static readonly List<GameObject> gone = new List<GameObject>();

	/// <summary>The facts of the weapon on this object (never null: Known is false without them).</summary>
	public static MgsvWeaponFacts Of( GameObject weapon )
	{
		if ( weapon == null || !weapon.IsValid() ) return Nothing;
		MgsvWeaponFacts facts;
		if ( known.TryGetValue( weapon, out facts ) ) return facts;
		if ( known.Count >= KeepMost ) Forget();
		facts = new MgsvWeaponFacts();
		if ( MgsvMountTypes.Reachable( Part ) )
		{
			try
			{
				facts.Read( weapon );
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( Part, e );
				facts = new MgsvWeaponFacts();
			}
		}
		known[weapon] = facts;
		return facts;
	}

	/// <summary>The prefab a weapon was made from, in small letters with forward slashes, or null.</summary>
	public static string PathOf( GameObject weapon )
	{
		string path = weapon.PrefabInstanceSource;
		return string.IsNullOrEmpty( path ) ? null : path.Replace( '\\', '/' ).ToLowerInvariant();
	}

	/// <summary>The group a prefab's path (as PathOf gives it) puts one of the mount's weapons in: .../entities/weapons/&lt;group&gt;/&lt;name&gt;.prefab; null for others.</summary>
	public static string GroupOf( string path )
	{
		if ( path == null ) return null;
		int at = path.IndexOf( "/entities/weapons/", StringComparison.Ordinal );
		if ( at < 0 ) return null;
		string rest = path.Substring( at + 18 );
		int slash = rest.IndexOf( '/' );
		return slash > 0 ? rest.Substring( 0, slash ) : rest;
	}

	/// <summary>The game's name of the weapon in the player's language, or null (then Sandbox's name is shown).</summary>
	public string Name()
	{
		return Known ? MgsvGameText.Get( NameId ) : null;
	}

	/// <summary>The game's description in the player's language, or null.</summary>
	public string Description()
	{
		return Known ? MgsvGameText.Get( DescriptionId ) : null;
	}

	/// <summary>The damage tag's word (DMG, STN, ZZZ in English), or null for none.</summary>
	public string DamageLabel()
	{
		return Known && !string.IsNullOrEmpty( DamageLabelId ) ? MgsvGameText.Get( DamageLabelId ) : null;
	}

	/// <summary>The tag's tint for a damage kind: red for lethal, cyan for stun and sleep.</summary>
	public static Color TagTint( int damage )
	{
		if ( damage == Lethal ) return new Color( 0.95f, 0.3f, 0.25f );
		return new Color( 0.35f, 0.85f, 0.95f );
	}

	// The mount's names only here, so a mount without them turns only this part off
	void Read( GameObject weapon )
	{
		var info = weapon.GetComponent<FoxEngine.Npc.MgsvEquipInfo>( true );
		if ( info == null || !info.IsValid() ) return;
		Known = true;
		Category = CategoryOf( info.Category.ToString() );
		Damage = DamageOf( info.DamageTag.ToString() );
		Grade = info.Grade;
		NameId = info.NameId;
		DescriptionId = info.DescriptionId;
		DamageLabelId = info.DamageLabelId;
	}

	static int CategoryOf( string name )
	{
		if ( name == "PrimaryHip" ) return PrimaryHip;
		if ( name == "PrimaryBack" ) return PrimaryBack;
		if ( name == "Secondary" ) return Secondary;
		if ( name == "Support" ) return Support;
		if ( name == "Item" ) return Item;
		return NoCategory;
	}

	static int DamageOf( string name )
	{
		if ( name == "Lethal" ) return Lethal;
		if ( name == "Stun" ) return Stun;
		if ( name == "Sleep" ) return Sleep;
		return Untagged;
	}

	static void Forget()
	{
		gone.Clear();
		foreach ( var entry in known )
			if ( entry.Key == null || !entry.Key.IsValid() ) gone.Add( entry.Key );
		for ( int i = 0; i < gone.Count; i++ ) known.Remove( gone[i] );
		if ( known.Count >= KeepMost ) known.Clear();
	}
}
