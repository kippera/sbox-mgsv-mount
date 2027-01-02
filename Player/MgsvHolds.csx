using System;
using Sandbox;

// How each kind of weapon is held: the player graph's "weapon" values (the mount's), which one a held thing is, and what
// goes with it. Nothing here is per player: MgsvCharacter asks once per held thing and graph, and plays it.
//
// Which one, in this order: the mount's own word for it (MgsvEquipInfo's Hold, on a mount new enough), else its category and
// the group its prefab lies in, else (Sandbox's own weapons, other addons') its HoldType. HoldType alone can't say it: the
// mount's grenades and shields say "pistol" and its machine guns "rifle".

/// <summary>One way of holding a weapon. A graph that hasn't its value plays the nearest it has.</summary>
public sealed class MgsvHold
{
	/// <summary>The player graph's "weapon" value.</summary>
	public string Value;

	/// <summary>What to play instead on a graph without this value (null: nothing nearer than the rifle).</summary>
	public MgsvHold Nearest;

	/// <summary>A gun. What isn't one never plays the rifle's ready stance: on a graph with nothing else he keeps his arms down.</summary>
	public bool Gun;

	/// <summary>Pointed where he looks as he uses it: by the aim sheet, or turned in his hand where no sheet plays.</summary>
	public bool Pointed;

	/// <summary>Thrown or put down: "aim" is the arm drawn back, and only its own clips have that.</summary>
	public bool Thrown;

	/// <summary>
	/// How the thing lies in the right hand while this plays, turned about its grip from the soldiers' (MgsvCharacter's
	/// RightGrip): from where Snake's hand is in the middle frame of each aim sheet, level and straight ahead.
	/// </summary>
	public Rotation Turn;

	public MgsvHold( string value, MgsvHold nearest, bool gun, bool pointed, bool thrown, Rotation turn )
	{
		Value = value;
		Nearest = nearest;
		Gun = gun;
		Pointed = pointed;
		Thrown = thrown;
		Turn = turn;
	}

	// (each after the one it names as nearest)
	public static readonly MgsvHold Rifle = new MgsvHold( "rifle", null, true, true, false, Rotation.From( 12.8f, 3f, 21.1f ) );
	public static readonly MgsvHold Handgun = new MgsvHold( "handgun", null, true, true, false, Rotation.From( 9.1f, -6.4f, 4.3f ) );
	public static readonly MgsvHold Smg = new MgsvHold( "smg", Rifle, true, true, false, Rotation.From( 9.5f, 7.1f, 16.7f ) );
	public static readonly MgsvHold Shotgun = new MgsvHold( "shotgun", Rifle, true, true, false, Rotation.From( 5.2f, -14.2f, 3.1f ) );
	public static readonly MgsvHold MachineGun = new MgsvHold( "machinegun", Rifle, true, true, false, Rotation.From( 5.4f, -7.5f, 11.3f ) );
	public static readonly MgsvHold Missile = new MgsvHold( "missile", Rifle, true, true, false, Rotation.From( 8.3f, 2.7f, 14.8f ) );
	public static readonly MgsvHold Throw = new MgsvHold( "throw", Handgun, false, false, true, Rotation.Identity );
	public static readonly MgsvHold Shield = new MgsvHold( "shield", Handgun, false, false, false, Rotation.Identity );
	// Sandbox's camera: the game has none held so. Held low and raised in both hands before the face, as a pistol is
	public static readonly MgsvHold Camera = new MgsvHold( "handgun", null, false, true, false, Rotation.From( 9.1f, -6.4f, 4.3f ) );

	const string Part = "weapon holds";

	/// <summary>How this weapon is held (never null: the rifle's for anything unknown). Decided once for each weapon.</summary>
	public static MgsvHold Of( BaseCombatWeapon weapon )
	{
		if ( weapon == null || !weapon.IsValid() ) return Rifle;
		var facts = MgsvWeaponFacts.Of( weapon.GameObject );
		if ( facts.Held == null ) facts.Held = Decide( weapon, facts );
		return facts.Held;
	}

	static MgsvHold Decide( BaseCombatWeapon weapon, MgsvWeaponFacts facts )
	{
		if ( facts.Known && MgsvMountTypes.Reachable( Part ) )
		{
			try
			{
				var said = Named( SaidBy( weapon.GameObject ) );
				if ( said != null ) return said;
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( Part, e );
			}
		}
		if ( facts.Category == MgsvWeaponFacts.Support ) return Throw;
		string group = MgsvWeaponFacts.GroupOf( MgsvWeaponFacts.PathOf( weapon.GameObject ) );
		if ( group == "throwing" || group == "placed" || group == "support" ) return Throw;
		if ( group == "shields" ) return Shield;
		if ( group == "machine_guns" ) return MachineGun;
		// (Survive's, which says "holditem")
		if ( group == "bows" ) return Rifle;

		string hold = weapon.HoldType;
		if ( string.IsNullOrEmpty( hold ) ) return Rifle;
		hold = hold.ToLowerInvariant();
		// The toolgun says "pistol"; the physgun "tool": a grip and no stock, so it goes with the pistols too
		if ( hold.StartsWith( "pistol", StringComparison.Ordinal ) || hold == "tool" ) return Handgun;
		if ( hold == "smg" ) return Smg;
		if ( hold == "shotgun" ) return Shotgun;
		if ( hold == "shoulder" || hold == "rpg" ) return Missile;
		if ( hold == "holditem" ) return Throw;
		if ( hold == "camera" ) return Camera;
		return Rifle;
	}

	/// <summary>
	/// The mount's word for it: its MgsvEquipInfo's Hold. Asked for by name, as naming a member an older mount hasn't would
	/// fail; null there.
	/// </summary>
	static string SaidBy( GameObject weapon )
	{
		var info = weapon.GetComponent<FoxEngine.Npc.MgsvEquipInfo>( true );
		if ( info == null || !info.IsValid() ) return null;
		return TypeLibrary.GetPropertyValue( info, "Hold" ) as string;
	}

	static MgsvHold Named( string value )
	{
		if ( string.IsNullOrEmpty( value ) ) return null;
		if ( value == Rifle.Value ) return Rifle;
		if ( value == Handgun.Value ) return Handgun;
		if ( value == Smg.Value ) return Smg;
		if ( value == Shotgun.Value ) return Shotgun;
		if ( value == MachineGun.Value ) return MachineGun;
		if ( value == Missile.Value ) return Missile;
		if ( value == Throw.Value ) return Throw;
		if ( value == Shield.Value ) return Shield;
		return null;
	}
}
