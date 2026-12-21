using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	/// <summary>What a Survive player weapon is (its EQP_TYPE_*).</summary>
	public enum SurviveWeaponClass
	{
		/// <summary>One-handed (EQP_TYPE_Slash): machetes, the crowbar, the shovel, batons.</summary>
		OneHanded,
		/// <summary>Two-handed (EQP_TYPE_Slash_Two): bats, axes, the skull machetes.</summary>
		TwoHanded,
		/// <summary>Spears and glaives (EQP_TYPE_Thrust_Two).</summary>
		Spear,
		/// <summary>Sledgehammers and the jet hammers (EQP_TYPE_Hammer).</summary>
		Hammer,
		Bow,
		Handgun,
		Assault,
		Shotgun,
		Sniper,
		Submachinegun,
		GrenadeLauncher,
		Missile,
		/// <summary>Thrown support weapons (EQP_TYPE_Throwing).</summary>
		Throwing,
		/// <summary>Placed support weapons (EQP_TYPE_Placed).</summary>
		Placed,
	}

	/// <summary>A gun's trigger (TRIGGER_*).</summary>
	public enum SurviveTrigger { SemiAuto, FullAuto, Burst, Cocking }

	/// <summary>What a round is (BULLET_TYPE_*): a bullet, a shotgun's spread, a flying shell (arrows, grenades, missiles), the slingshot's stone, a bursting bullet.</summary>
	public enum SurviveRound { Bullet, Spread, Shell, Sling, Blast }

	/// <summary>The element a hit carries.</summary>
	public enum SurviveElement { None, Flame, Ice, Shock }

	/// <summary>
	/// One row of the game's SsdDamageParameter table, only what the mount uses: the damage by kind (slash, strike, thrust,
	/// bullet, the three elements, blast), the knock (impact) and stagger (stop) values, and the flags that change how it is
	/// read. With <see cref="OfMain"/> the numbers are per mille of the weapon's own attack (an arrow or a crafted round).
	/// </summary>
	public sealed class SurviveHitDamage
	{
		public float Slash, Strike, Thrust, Bullet, Flame, Ice, Shock, Blast, Impact, Stop;

		/// <summary>is_percentage_with_main: the damage is per mille of the main (the bow's, the gun's) attack.</summary>
		public bool OfMain;

		public bool Penetrate, Sniper, Shotgun, Thrown, Arrow, BlastRound;

		/// <summary>All the damage of the hit, every kind together (the mount's creatures have one defence per body part).</summary>
		public float Total => Slash + Strike + Thrust + Bullet + Flame + Ice + Shock + Blast;

		/// <summary>The element of the hit, by its largest elemental part.</summary>
		public SurviveElement Element => Flame > 0 && Flame >= Ice && Flame >= Shock ? SurviveElement.Flame
			: Ice > 0 && Ice >= Shock ? SurviveElement.Ice
			: Shock > 0 ? SurviveElement.Shock : SurviveElement.None;

		/// <summary>The main kind of the hit as a damage tag: "slash", "strike", "thrust", "bullet", "flame", "ice", "shock" or "blast".</summary>
		public string Kind
		{
			get
			{
				var parts = new (string Name, float Value)[] { ("slash", Slash), ("strike", Strike), ("thrust", Thrust), ("bullet", Bullet), ("flame", Flame), ("ice", Ice), ("shock", Shock), ("blast", Blast) };
				var best = parts.OrderByDescending( p => p.Value ).First();
				return best.Value > 0 ? best.Name : "strike";
			}
		}

		/// <summary>This (a per-mille row) applied to <paramref name="main"/>'s damage: the hit an arrow or crafted round does.</summary>
		public float Of( SurviveHitDamage main ) => OfMain ? ( main?.Total ?? 0f ) * Total / 1000f : Total;

		public override string ToString()
		{
			var parts = new List<string>();
			void Add( string name, float value ) { if ( value != 0 ) parts.Add( $"{name} {value:0.##}" ); }
			Add( "slash", Slash ); Add( "strike", Strike ); Add( "thrust", Thrust ); Add( "bullet", Bullet );
			Add( "flame", Flame ); Add( "ice", Ice ); Add( "shock", Shock ); Add( "blast", Blast );
			string text = string.Join( " ", parts ) + ( OfMain ? " ‰ of main" : "" );
			return $"{text} (impact {Impact:0}, stop {Stop:0})";
		}
	}

	/// <summary>One round of an ammunition category (a bullet row): its damage (per mille of the gun's or bow's), flight and falloff.</summary>
	public sealed class SurviveAmmo
	{
		/// <summary>The bullet row's name where known ("BL_ARW_Normal"), else its id.</summary>
		public string Id;

		public SurviveHitDamage Damage;

		/// <summary>Bullet speed and fall (metres a second, a second squared), and the falloff: full damage up to <see cref="FalloffStart"/> metres, down to <see cref="FalloffRate"/> of it at <see cref="FalloffEnd"/>.</summary>
		public float Speed, Gravity, FalloffStart, FalloffEnd, FalloffRate = 1f;

		public SurviveRound Round;

		/// <summary>An arrow's number in the game's arrow list (21-28), 0 for other rounds.</summary>
		public int ArrowNumber;

		/// <summary>A shell's model (.parts), its flight (metres a second, a second squared) and its blast (metres; 0 when it doesn't burst).</summary>
		public string ShellParts;
		public float ShellSpeed, ShellGravity, BlastNear, BlastFar;

		/// <summary>Damage at <paramref name="metres"/>, as a fraction of the full damage.</summary>
		public float FalloffAt( float metres )
		{
			if ( FalloffEnd <= FalloffStart || metres <= FalloffStart ) return 1f;
			if ( metres >= FalloffEnd ) return FalloffRate;
			float t = ( metres - FalloffStart ) / ( FalloffEnd - FalloffStart );
			return 1f + ( FalloffRate - 1f ) * t;
		}
	}

	/// <summary>
	/// One melee move of a move set (SsdWeaponParameters.meleeAttack): its damage on top of the weapon's (damage × (1 +
	/// <see cref="DamageRate"/>)), the hit capsule (metres), the lunge, and the phase speed offsets. The phase offsets'
	/// meaning is inferred (see docs/SURVIVE_RESEARCH.md); the mount reads them as playback speed added to 1.
	/// </summary>
	public sealed class SurviveMeleeMove
	{
		/// <summary>COMBO_1 ... FALL_3 (MELEE_WP_ATK_*).</summary>
		public string Kind;

		/// <summary>The move uses the weapon's second attack row (a spear's slash moves).</summary>
		public bool SecondAttack;

		public float DamageRate, Radius, Length, Under, Step;
		public int HitStop;
		public float BaseSpeed, BackswingSpeed, SwingSpeed, RigorSpeed, AfterswingSpeed;
	}

	/// <summary>
	/// A Metal Gear Survive player weapon: an equip table row (or, for the DLC weapons the shipped table lacks, one built by
	/// the game's naming), with the numbers of its weapon, gun or support weapon row (<see cref="SurviveWeapons"/>).
	/// Engine-neutral.
	/// </summary>
	public sealed class SurviveWeapon
	{
		/// <summary>The equip id ("EQP_WP_Machete_A"); ours for the few the game's names aren't known for ("EQP_WP_bl28").</summary>
		public string Id;

		public SurviveWeaponClass Class;

		/// <summary>The model code ("bl08", "hg00", "tr01").</summary>
		public string Code;

		/// <summary>Its .parts (or .fmdl), the package the game loads it from and its form variation (.fv2) where it has one.</summary>
		public string Parts, Package, Fova;

		/// <summary>The weapon row's name ("WP_Machete_A") for melee weapons and bows.</summary>
		public string WeaponRow;

		/// <summary>The lang entry its name is taken from when its own isn't known (inferred), else 0 (the name is name_PRD_&lt;Id&gt;).</summary>
		public uint LangHash;

		/// <summary>True for a DLC weapon the shipped equip table lacks.</summary>
		public bool FromDlc;

		/// <summary>Its attack rows: a melee weapon's main and second (a spear's slash), a bow's per arrow, a gun's per round, a support weapon's burst and lasting fire.</summary>
		public SurviveHitDamage Attack, Attack2;

		/// <summary>Melee: the move set (0 one-handed, 1 two-handed, 2 spear, 3 hammer); -1 for the rest.</summary>
		public int MeleeSet = -1;

		/// <summary>Melee: Wwise events for readying it, putting it away, bouncing off a wall and scraping; the hit material switch value.</summary>
		public uint SfxHoldStart, SfxHoldEnd, SfxRecoil, SfxScrape;
		public string Material;
		public float SwingAccel;

		/// <summary>Guns and bows: their ammunition category (<see cref="SurviveWeapons.AmmoByCategory"/>); guns: the fire sound code ("hg00", "bw00").</summary>
		public uint AmmoCategory;
		public string SoundCode;

		/// <summary>Guns: trigger, rounds a minute, magazine, effective range (metres), spread and wobble (degrees), reload speed, reticle, magazine model.</summary>
		public SurviveTrigger Trigger;
		public float Rpm, Effective, Spread, WobbleMin, WobbleMax, WobbleGrow, WobbleRecover, ReloadRate = 1f;
		public int Capacity;
		public string Reticle, MagazineModel;

		/// <summary>Support weapons: their SWP_TYPE ("Grenade", "MolotovCocktail", "C4" ...), type values (fuse, burn time ...), blast (metres) and throw physics.</summary>
		public string SupportType;
		public float Value1, Value2, Value3, Recast, BlastNear, BlastFar, Restitution, Friction, RollFriction;

		/// <summary>
		/// Support weapons that set things alight: the burning their hit starts (its bad condition's slip damage × cure time ÷
		/// interval: 8 every 0.5 s for 10 s for the Molotov), all of it, as the mount deals it in one go. Inferred.
		/// </summary>
		public float BurnDamage;

		public bool IsMelee => Class <= SurviveWeaponClass.Hammer;
		public bool IsGun => Class >= SurviveWeaponClass.Handgun && Class <= SurviveWeaponClass.Missile;
		public bool IsSupport => Class == SurviveWeaponClass.Throwing || Class == SurviveWeaponClass.Placed;

		/// <summary>The lang id of its name ("name_PRD_EQP_WP_Machete_A").</summary>
		public string NameKey => "name_PRD_" + Id;

		/// <summary>A name from the id when the game's isn't found: "EQP_WP_Machete_A" → "Machete A".</summary>
		public string FallbackTitle
		{
			get
			{
				string name = Id;
				foreach ( var prefix in new[] { "EQP_WP_", "EQP_SWP_" } )
					if ( name.StartsWith( prefix, StringComparison.Ordinal ) ) name = name.Substring( prefix.Length );
				var text = new System.Text.StringBuilder();
				for ( int i = 0; i < name.Length; i++ )
				{
					char c = name[i];
					if ( c == '_' ) { text.Append( ' ' ); continue; }
					if ( i > 0 && char.IsUpper( c ) && char.IsLower( name[i - 1] ) ) text.Append( ' ' );
					text.Append( c );
				}
				return text.ToString();
			}
		}

		/// <summary>The move set's moves, or null.</summary>
		public SurviveMeleeMove[] Moves => MeleeSet >= 0 && MeleeSet < SurviveWeapons.MeleeSets.Length ? SurviveWeapons.MeleeSets[MeleeSet] : null;

		/// <summary>A move by kind ("COMBO_1"), or null.</summary>
		public SurviveMeleeMove Move( string kind ) => Moves?.FirstOrDefault( m => m.Kind == kind );

		/// <summary>The damage of a move: its attack row's (main or second) times 1 + its damage rate.</summary>
		public float MoveDamage( SurviveMeleeMove move )
		{
			var row = move != null && move.SecondAttack && Attack2 != null ? Attack2 : Attack;
			return ( row?.Total ?? 0f ) * ( 1f + ( move?.DamageRate ?? 0f ) );
		}

		/// <summary>The rounds it fires (bullet rows of its category), the plain one first; empty when none.</summary>
		public SurviveAmmo[] Ammo => SurviveWeapons.AmmoByCategory.TryGetValue( AmmoCategory, out var ammo ) ? ammo : Array.Empty<SurviveAmmo>();

		/// <summary>The damage of one round of <paramref name="ammo"/> (the plain round by default).</summary>
		public float RoundDamage( SurviveAmmo ammo = null )
		{
			ammo ??= Ammo.FirstOrDefault();
			if ( ammo?.Damage == null ) return Attack?.Total ?? 0f;
			if ( ammo.Damage.OfMain ) return ammo.Damage.Of( Attack );
			return ammo.Damage.Total > 0 ? ammo.Damage.Total : Attack?.Total ?? 0f;
		}

		public override string ToString() => $"{Id} ({Class}, {Code})";
	}

	/// <summary>
	/// The Wwise events a Survive weapon plays, by name (looked up by FNV hash in Survive's banks; the first one a list
	/// names that the banks hold is played). The melee rows' own hold, recoil and scrape events are ids in the table; the
	/// swing and hit events are picked here by class and material (our choice: the table names no swing or hit event, only
	/// the switch values sfx_sw_swing and sfx_material_name the game feeds them).
	/// </summary>
	public static class SurviveWeaponSoundNames
	{
		/// <summary>The swing (whoosh) of a melee attack.</summary>
		public static string[] Swing( SurviveWeapon weapon ) => weapon.Class == SurviveWeaponClass.TwoHanded || weapon.Class == SurviveWeaponClass.Hammer
			? new[] { "sfx_p_arm_swing_l", "sfx_p_arm_swing_m" }
			: new[] { "sfx_p_arm_swing_m", "sfx_p_arm_swing_l" };

		/// <summary>A melee blow landing on a body: by its main damage kind and the weapon's material.</summary>
		public static string[] Hit( SurviveWeapon weapon )
		{
			string kind = weapon.Attack?.Kind ?? "strike";
			string sound;
			if ( weapon.Class == SurviveWeaponClass.Bow ) sound = "bow";
			else if ( kind == "slash" ) sound = weapon.Class == SurviveWeaponClass.OneHanded ? "blade" : "Axe";
			else if ( kind == "thrust" ) sound = weapon.Class == SurviveWeaponClass.Spear ? "rod" : "PIPE";
			else if ( kind == "shock" ) sound = "rod";
			else sound = weapon.Material == "wooden_c" ? "bat" : "bar";
			bool heavy = weapon.Class == SurviveWeaponClass.TwoHanded || weapon.Class == SurviveWeaponClass.Hammer;
			return new[] { $"sfx_p_dmg_hit_{sound}_A_{( heavy ? "l" : "m" )}", $"sfx_p_dmg_hit_{sound}", "sfx_p_dmg_hit_blow" };
		}

		/// <summary>The wind-up of a charged attack.</summary>
		public static string[] Charge( SurviveWeapon weapon ) => weapon.Class switch
		{
			SurviveWeaponClass.Hammer => new[] { "sfx_p_Charge_Attack_heavy", "sfx_p_Charge_Attack" },
			SurviveWeaponClass.Spear => new[] { "sfx_p_Charge_Attack_spear", "sfx_p_Charge_Attack" },
			_ => new[] { "sfx_p_Charge_Attack" },
		};

		/// <summary>A bow drawn, at full draw, an arrow loosed, an arrow striking a body, an arrow striking anything else.</summary>
		public static readonly string[] BowDraw = { "sfx_p_bow_DRAW" }, BowFull = { "sfx_p_bow_DRAW_max" }, BowFire = { "sfx_w_arrow_fire", "sfx_w_fire_arrow" },
			ArrowHit = { "sfx_p_dmg_hit_bow_A_m", "sfx_p_dmg_hit_bow" }, ArrowMiss = { "sfx_miss_hit_bow", "sfx_miss_hit_wall" };

		/// <summary>A gun's shot, the player's version first (as the Phantom Pain names them: sfx_w_p_&lt;code&gt;[_m]_active).</summary>
		public static string[] Fire( string code ) => code == null ? Array.Empty<string>() : new[]
		{
			$"sfx_w_p_{code}_m_active", $"sfx_w_p_{code}_active", $"sfx_w_e_{code}_m_active", $"sfx_w_e_{code}_active", $"sfx_w_{code}_fire",
		};

		/// <summary>A gun's reload.</summary>
		public static string[] Reload( string code ) => code == null ? Array.Empty<string>() : new[] { $"sfx_w_p_{code}_RELOAD", $"sfx_w_p_{code}_reload" };
	}

	/// <summary>The table of Survive's player weapons (the generated rows are in SurviveWeaponTable.cs).</summary>
	public static partial class SurviveWeapons
	{
		/// <summary>The weapon with this equip id, or null.</summary>
		public static SurviveWeapon Find( string id ) => All.FirstOrDefault( w => string.Equals( w.Id, id, StringComparison.Ordinal ) );

		/// <summary>The language tables with the weapons' and gadgets' names (inside the English lang package).</summary>
		public static readonly string[] NamePaths =
		{
			"/Assets/ssd/lang/ui/ssd_production_weapon.eng.lng2",
			"/Assets/ssd/lang/ui/ssd_production_gadget.eng.lng2",
		};

		/// <summary>The spawn menu group of a class.</summary>
		public static string GroupOf( SurviveWeaponClass type ) => type switch
		{
			SurviveWeaponClass.OneHanded => "One-handed weapons",
			SurviveWeaponClass.TwoHanded => "Two-handed weapons",
			SurviveWeaponClass.Spear => "Spears",
			SurviveWeaponClass.Hammer => "Hammers",
			SurviveWeaponClass.Bow => "Bows",
			SurviveWeaponClass.Handgun => "Handguns",
			SurviveWeaponClass.Assault => "Assault rifles",
			SurviveWeaponClass.Shotgun => "Shotguns",
			SurviveWeaponClass.Sniper => "Sniper rifles",
			SurviveWeaponClass.Submachinegun => "Submachine guns",
			SurviveWeaponClass.GrenadeLauncher => "Grenade launchers",
			SurviveWeaponClass.Missile => "Missiles",
			SurviveWeaponClass.Throwing => "Throwing",
			SurviveWeaponClass.Placed => "Placed",
			_ => "Other",
		};

		/// <summary>
		/// The weapon as a recipe for <see cref="WeaponAssembly"/>: one ready-made part (the .parts and its package, dressed in
		/// its form variation). <paramref name="id"/> is the resource path without extension.
		/// </summary>
		public static WeaponRecipe Recipe( SurviveWeapon weapon, string id, string title )
		{
			var recipe = new WeaponRecipe { Id = id, Title = title, Group = GroupOf( weapon.Class ), Source = weapon.Id, EquipType = "EQP_TYPE_" + weapon.Class };
			recipe.Parts.Add( new WeaponPartRef { Slot = WeaponSlot.Receiver, Parts = weapon.Parts, Package = weapon.Package, DefaultVariation = weapon.Fova } );
			return recipe;
		}
	}

	/// <summary>
	/// One of the player's clips in Survive's SsdPlayer_layers.mtar, by its stored path hash (most are unnamed): its length
	/// (frames, 60 a second) and, for an attack, its hit windows (first and last frame of each, the clip's own "Normal"
	/// event e237f203) and their cores (event 4165dde4).
	/// </summary>
	public sealed class SurviveClip
	{
		public readonly ulong Hash;
		public readonly int Frames;
		public readonly int[] Hits, Cores;

		public SurviveClip( ulong hash, int frames, int[] hits, int[] cores )
		{
			Hash = hash;
			Frames = frames;
			Hits = hits ?? Array.Empty<int>();
			Cores = cores ?? Array.Empty<int>();
		}

		public const float FramesPerSecond = 60f;

		public float Seconds => Frames / FramesPerSecond;

		/// <summary>The first hit window's start and end (frames), or -1 when the clip has none.</summary>
		public int HitStart => Hits.Length >= 2 ? Hits[0] : -1;
		public int HitEnd => Hits.Length >= 2 ? Hits[1] : -1;

		public override string ToString() => $"#{Hash:x16} {Frames} f" + ( Hits.Length > 0 ? $" hit {string.Join( ",", Enumerable.Range( 0, Hits.Length / 2 ).Select( i => $"{Hits[2 * i]}-{Hits[2 * i + 1]}" ) )}" : "" );
	}

	/// <summary>A melee class's clips: draw, put away, idle, the two combo chains (three steps each), the specials and the charged attack.</summary>
	public sealed class SurviveMeleeClips
	{
		public SurviveClip Draw, Holster, Idle, ChargeStart, ChargeLoop, ChargeHold, ChargeCancel;

		/// <summary>The combo chain taken for COMBO_1-3 (the notes' chain A; which chain is which is inferred).</summary>
		public SurviveClip[] Combo;

		/// <summary>The other chain (STEP_COMBO, inferred).</summary>
		public SurviveClip[] StepCombo;

		/// <summary>The five special attacks in the game's order; the fifth carries the Charge_Attack sound (the strike after a charge).</summary>
		public SurviveClip[] Specials;

		/// <summary>The strike after a full charge.</summary>
		public SurviveClip ChargedStrike => Specials != null && Specials.Length >= 5 ? Specials[4] : null;

		public IEnumerable<SurviveClip> All
		{
			get
			{
				foreach ( var clip in new[] { Draw, Holster, Idle, ChargeStart, ChargeLoop, ChargeHold, ChargeCancel } ) if ( clip != null ) yield return clip;
				foreach ( var list in new[] { Combo, StepCombo, Specials } ) if ( list != null ) foreach ( var clip in list ) yield return clip;
			}
		}
	}

	/// <summary>A bow's clips: ready, draw, the full-draw hold, the release and the recovery.</summary>
	public sealed class SurviveBowClips
	{
		public SurviveClip Ready, Draw, Hold, Release, Recover;

		public IEnumerable<SurviveClip> All => new[] { Ready, Draw, Hold, Release, Recover }.Where( c => c != null );
	}

	/// <summary>The player's weapon clips (the generated numbers are in SurviveWeaponClips.cs).</summary>
	public static partial class SurviveWeaponClips
	{
		/// <summary>The archive every player clip is in.</summary>
		public const string Archive = "/Assets/ssd/motion/mtar/player/SsdPlayer_layers.mtar";

		/// <summary>A melee class's clips, or null for the rest.</summary>
		public static SurviveMeleeClips For( SurviveWeaponClass type ) => type switch
		{
			SurviveWeaponClass.OneHanded => Slash,
			SurviveWeaponClass.TwoHanded => SlashTwo,
			SurviveWeaponClass.Hammer => Hammer,
			SurviveWeaponClass.Spear => ThrustTwo,
			_ => null,
		};
	}
}
