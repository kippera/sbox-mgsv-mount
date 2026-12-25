using System;

namespace FoxEngine.Formats
{
	/// <summary>How a support weapon is used.</summary>
	public enum SupportUse { Thrown, Placed }

	/// <summary>What a thrown or placed support weapon does.</summary>
	public enum SupportKind
	{
		/// <summary>Bursts after its fuse (the hand grenade).</summary>
		Grenade,
		/// <summary>Pours smoke that hides after its fuse (the smoke grenade).</summary>
		Smoke,
		/// <summary>A coloured smoke signal (the flare grenades: the game's heli and supply calls).</summary>
		Flare,
		/// <summary>A flash and bang that knocks out (the stun grenade).</summary>
		Stun,
		/// <summary>Sleep gas after its fuse.</summary>
		SleepGas,
		/// <summary>Bursts into flame where it lands (the petrol bomb).</summary>
		Fire,
		/// <summary>Makes a noise where it lands, drawing soldiers to look (the empty magazine, the bait bottle).</summary>
		Noise,
		/// <summary>Draws soldiers' eyes for a while (the decoys: the inflatable soldier, the FOM decoy).</summary>
		Decoy,
		/// <summary>Stuck where it's put, set off from afar (C-4, the dark matter generators).</summary>
		Remote,
		/// <summary>Goes off when someone comes near (the D-mine).</summary>
		Mine,
		/// <summary>Goes off under a vehicle (the anti-tank mine; the electromagnetic net mine).</summary>
		VehicleMine,
		/// <summary>Sleep gas when someone comes near (the LLG mine).</summary>
		SleepMine,
		/// <summary>Only put down (the capture cage, the wormhole generator).</summary>
		Prop,
		/// <summary>Draws wild animals in to feed where it lands, and holds them there (the bait bottle).</summary>
		Bait,
	}

	/// <summary>
	/// A Phantom Pain support weapon's numbers as the game's tables give them (EquipParameterTables.lua's
	/// SupportWeaponParameter and BlastParameter rows, DamageParameterTables' ATK_ row of the same name). Engine-neutral.
	/// </summary>
	public sealed class SupportWeaponStats
	{
		/// <summary>Its support weapon id ("SWP_Grenade").</summary>
		public string Id;

		public SupportUse Use;
		public SupportKind Kind;

		/// <summary>How many the game lets you carry (at least 1; the empty magazine's endless supply as 8).</summary>
		public int Carried;

		/// <summary>The game gives an endless supply (its count is -1: the empty magazine).</summary>
		public bool Endless;

		/// <summary>Seconds: a thrown one's fuse, a mine's arming time.</summary>
		public float Fuse;

		/// <summary>Seconds its smoke, gas or flame lasts (0 when the table doesn't say).</summary>
		public float Lasting;

		/// <summary>Its blast's radius, metres (0 when it has no blast row).</summary>
		public float BlastRadius;

		/// <summary>Its damage row's life, stamina and impact (the game's points).</summary>
		public float Lethal, Stamina, Impact;

		/// <summary>The fire an incendiary leaves (ATK_&lt;name&gt;Fire, the placed petrol bomb the thrown one's): game life per second inside it; 0 for none.</summary>
		public float FireLethal;

		/// <summary>The equip menu's damage tag (its ATK_ row; <see cref="EquipRules.DamageOf"/>); none for one without (smoke, decoys).</summary>
		public EquipDamage Damage;

		/// <summary>Its grade (the support weapon table's, 1 to 12: the R&amp;D menu's), 0 when not given.</summary>
		public int Grade;

		/// <summary>
		/// Which of its line it is: 0 for the first ("SWP_Grenade"), n for "SWP_Grenade_G0n". Each grade is an equip id of
		/// its own, the same weapon with other numbers.
		/// </summary>
		public int Step;

		/// <summary>The damage row its numbers come from ("ATK_Grenade_G2"), or null when it has none.</summary>
		public string AttackRow;

		/// <summary>The abilities that raise a support weapon's damage: Stopping Power Up, [1], [2] and [3].</summary>
		static readonly string[] PowerAbilities = { "ability_0010", "ability_1004", "ability_1005", "ability_1092" };

		/// <summary>"SWP_Grenade_G02" → ("Grenade", 2); "SWP_Grenade" → ("Grenade", 0); null when not a support weapon id.</summary>
		public static (string Name, int Step)? Split( string id )
		{
			if ( id == null || !id.StartsWith( "SWP_", StringComparison.Ordinal ) ) return null;
			string name = id.Substring( "SWP_".Length );
			int at = name.LastIndexOf( "_G", StringComparison.Ordinal );
			if ( at > 0 && name.Length - at == 4 && char.IsDigit( name[at + 2] ) && char.IsDigit( name[at + 3] ) )
				return (name.Substring( 0, at ), ( name[at + 2] - '0' ) * 10 + name[at + 3] - '0');
			return (name, 0);
		}

		/// <summary>The stats of support weapon <paramref name="id"/>, or null when it isn't one this mount knows how to use.</summary>
		public static SupportWeaponStats For( WeaponTables tables, string id, string equipType )
		{
			if ( !( Split( id ) is var (name, step) ) ) return null;
			var kind = KindOf( name );
			if ( kind == null ) return null;
			var stats = new SupportWeaponStats
			{
				Id = id,
				Kind = kind.Value,
				Step = step,
				Use = equipType == "EQP_TYPE_Placed" || kind is SupportKind.Remote or SupportKind.Mine or SupportKind.VehicleMine or SupportKind.SleepMine or SupportKind.Prop
					|| name is "Decoy" or "MolotovCocktailPlaced" ? SupportUse.Placed : SupportUse.Thrown,
			};
			// A grade's count, fuse, lasting and grade are its own row's
			if ( tables != null && tables.SupportWeapons.TryGetValue( id, out var row ) )
			{
				stats.Carried = (int)Number( row, 1 );
				stats.Fuse = Number( row, 2 );
				stats.Lasting = Number( row, 3 );
				stats.Grade = (int)Number( row, 4 );
			}
			if ( stats.Carried <= 0 ) { stats.Carried = 8; stats.Endless = tables != null && tables.SupportWeapons.ContainsKey( id ); }
			if ( tables != null && tables.Blasts.TryGetValue( "BLA_" + name, out var blast ) ) stats.BlastRadius = Number( blast, 2 );
			// Its damage row: the grade's (AttackOf); the placed petrol bomb has none of its own and takes the thrown one's
			string attack = tables == null ? null : AttackOf( tables, name, step )
				?? ( name.EndsWith( "Placed", StringComparison.Ordinal ) ? AttackOf( tables, name.Substring( 0, name.Length - 6 ), 0 ) : null );
			if ( attack != null && tables.Damage.TryGetValue( attack, out var damage ) )
			{
				stats.AttackRow = attack;
				stats.Lethal = Number( damage, 1 );
				stats.Stamina = Number( damage, 2 );
				stats.Impact = Number( damage, 3 );
				stats.Damage = EquipRules.DamageOf( damage );
			}
			// The fire it leaves: the row of its grade's fire (ATK_MolotovCocktailFire_G1 with ATK_MolotovCocktail_G1), else the first
			if ( stats.Kind == SupportKind.Fire && tables != null )
			{
				string fireName = name.EndsWith( "Placed", StringComparison.Ordinal ) ? name.Substring( 0, name.Length - 6 ) : name;
				string suffix = attack != null && attack.StartsWith( "ATK_" + fireName, StringComparison.Ordinal ) ? attack.Substring( ( "ATK_" + fireName ).Length ) : "";
				stats.FireLethal = tables.Damage.TryGetValue( "ATK_" + fireName + "Fire" + suffix, out var fire ) || tables.Damage.TryGetValue( "ATK_" + fireName + "Fire", out fire )
					|| tables.Damage.TryGetValue( "ATK_MolotovCocktailFire", out fire ) ? Number( fire, 1 ) : 1000f;
			}
			// The bait bottle draws animals in, it hurts nobody (its attack row's few points are the bottle's knock)
			if ( name == "Kibidango" ) { stats.Lethal = stats.Stamina = stats.Impact = 0f; stats.Damage = EquipDamage.None; }
			return stats;
		}

		/// <summary>
		/// The damage row grade <paramref name="step"/> of support weapon <paramref name="name"/> uses (null when it has none).
		/// The tables name the grades' rows but never say which grade takes which, and their numbering runs apart from the
		/// grades' where some grades change only the count: the hand grenade's _G01 to _G08 have ATK_Grenade, _G1, _G2 and
		/// _G5 to _G8. So, from the R&amp;D menu's ability lines of each grade [inferred]:
		/// <list type="number">
		/// <item>a row named for the grade itself is its own (ATK_DarkMatter_G01 for SWP_DarkMatter_G01);</item>
		/// <item>where the line has Stopping Power Up grades, only those move on, each to the row of its number (G05 to
		/// ATK_Grenade_G5), else of how many it has had (the grenade's G03, its second, to _G2); a grade that only adds
		/// carried ones (G02, Portable Ammo Up) keeps the one before's;</item>
		/// <item>in a line without (the E-Stun decoy's), every grade moves on, to the row of its number while there is one.</item>
		/// </list>
		/// </summary>
		static string AttackOf( WeaponTables tables, string name, int step )
		{
			string Row( string suffix ) => tables.Damage.ContainsKey( "ATK_" + name + suffix ) ? "ATK_" + name + suffix : null;
			string current = Row( "" );
			if ( step <= 0 ) return current;
			if ( Row( $"_G{step:00}" ) is { } own ) return own;
			bool Power( int grade ) => tables.Develop.TryGetValue( grade == 0 ? $"EQP_SWP_{name}" : $"EQP_SWP_{name}_G{grade:00}", out var develop )
				&& Array.Exists( develop.Abilities, a => Array.IndexOf( PowerAbilities, a ) >= 0 );
			// (the whole line's grades, not only those up to this one)
			bool powered = false;
			for ( int grade = 1; grade <= 99 && !powered && ( grade <= step || tables.Develop.ContainsKey( $"EQP_SWP_{name}_G{grade:00}" ) ); grade++ ) powered = Power( grade );
			int moves = 0;
			for ( int grade = 1; grade <= step; grade++ )
			{
				if ( powered && !Power( grade ) ) continue;
				moves++;
				current = Row( $"_G{grade}" ) ?? Row( $"_G{moves}" ) ?? current;
			}
			return current;
		}

		/// <summary>The kind by the support weapon's name, or null for one not handled.</summary>
		static SupportKind? KindOf( string name ) => name switch
		{
			"Grenade" => SupportKind.Grenade,
			"SmokeGrenade" => SupportKind.Smoke,
			"SupportHeliFlareGrenade" or "SupplyFlareGrenade" => SupportKind.Flare,
			"StunGrenade" => SupportKind.Stun,
			"SleepingGusGrenade" => SupportKind.SleepGas,
			"MolotovCocktail" or "MolotovCocktailPlaced" => SupportKind.Fire,
			"Magazine" => SupportKind.Noise,
			"Kibidango" => SupportKind.Bait,
			"Decoy" or "ActiveDecoy" or "ShockDecoy" or "FakeSign" => SupportKind.Decoy,
			"C4" or "DarkMatter" or "StunDarkMatter" => SupportKind.Remote,
			"DMine" => SupportKind.Mine,
			"AntitankMine" or "ElectromagneticNetMine" => SupportKind.VehicleMine,
			"SleepingGusMine" => SupportKind.SleepMine,
			"CaptureCage" or "WormholePortal" => SupportKind.Prop,
			_ => null,
		};

		/// <summary>Knocks out rather than kills (a stun grenade, a stun generator, the net mine).</summary>
		public bool NonLethal => Lethal <= 0f;

		static float Number( object[] row, int index ) => row == null || index >= row.Length ? 0f : row[index] switch
		{
			double d => (float)d,
			float f => f,
			int i => i,
			long l => l,
			_ => 0f,
		};

		public override string ToString() => $"{Id}: {Use} {Kind}, grade {Grade}, {Carried} carried, fuse {Fuse:0.#} s, lasts {Lasting:0} s, blast {BlastRadius:0.#} m, damage {Lethal:0} lethal {Stamina:0} stamina {Impact:0} impact ({AttackRow ?? "no row"})" + ( FireLethal > 0 ? $", fire {FireLethal:0} life a second" : "" );
	}
}
