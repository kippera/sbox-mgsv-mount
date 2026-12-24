using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	/// <summary>How a gun's trigger works (receiverParamSetsSystem's TRIGGER_*).</summary>
	public enum GunTrigger { SemiAuto, FullAuto, Burst, Cocking }

	/// <summary>What a gun's rounds are (the bullet row's BULLET_TYPE_*): a bullet, a shotgun's spread, or a shell that bursts.</summary>
	public enum GunRound { Bullet, Spread, Shell }

	/// <summary>What a launcher's round does where it lands.</summary>
	public enum RoundKind { Blast, Smoke, Stun, Sleep, Fulton }

	/// <summary>
	/// A Phantom Pain gun's numbers as the game's tables give them (stage 5c), read from <see cref="WeaponTables"/> by
	/// weapon id: the receiver row and its pool rows (base, wobbling, system, sound), the magazine, its bullet and the
	/// receiver's attack row in DamageParameterTables. Units are the game's (metres, degrees, rounds a minute, the
	/// game's damage points). Engine-neutral.
	/// </summary>
	public sealed class GunStats
	{
		public string WeaponId;

		/// <summary>"EQP_TYPE_Assault" ...</summary>
		public string EquipType;

		/// <summary>The fire sound root ("ar00", "hg08"; suppressed "ar00_sup").</summary>
		public string SoundRoot;

		public GunTrigger Trigger;
		public GunRound Round;

		/// <summary>Rounds a minute (receiverParamSetsBase column 0; a bolt or pump gun's cycle).</summary>
		public float Rpm;

		/// <summary>Effective range, metres (base column 3).</summary>
		public float Range;

		/// <summary>Reload speed multiplier (base column 7; 1 is the animation's own pace).</summary>
		public float ReloadSpeed = 1f;

		/// <summary>Spread, degrees: added per shot, its recovery a second, the settled least and the most (receiverParamSetsWobbling 0, 2, 3, 4).</summary>
		public float SpreadPerShot, SpreadRecovery, SpreadMin, SpreadMax;

		/// <summary>Rounds in a magazine, and carried besides (magazine row).</summary>
		public int Clip, Reserve;

		/// <summary>The bullet id ("BL_Rf556x45mm"), its speed in metres a second.</summary>
		public string Bullet;
		public float BulletSpeed;

		/// <summary>A launcher round's fall (m/s², the bullet row's fourth number: 9.8 for grenades and rockets, 4.9 for guided missiles).</summary>
		public float BulletGravity;

		/// <summary>The farthest the round flies (m; the receiver's base row's fifth number: a rocket's 200, the Honey Bee's 250).</summary>
		public float MaxRange;

		/// <summary>A guided missile launcher (locks on: CGM 25, the Honey Bee): a missile with no "straight flight" flag in its system row.</summary>
		public bool Guided;

		/// <summary>Its crosshair type (the system row's second value: "RETICLE_UI_ASSAULT" ...).</summary>
		public string Reticle;

		/// <summary>A launcher round's blast radius (m; its BlastParameter row's third number: 7 for a 40 mm grenade, 11 for a rocket), 0 when unknown.</summary>
		public float BlastRadius;

		/// <summary>What a launcher's round does where it lands (by its bullet's name: smoke, stun, sleep gas, Fulton, else a blast).</summary>
		public RoundKind Kind;

		/// <summary>The attack row: life taken, stamina taken, impact (columns 1, 2, 3), and a dart's sleep (column 4, when it takes no life).</summary>
		public float Lethal, Stamina, Impact, Sleep;

		/// <summary>The scope's zoom (the first sight's column 1; 0 without one).</summary>
		public float ScopeZoom;

		/// <summary>The first sight's view type: "SCOPE_UI_DEFAULT" (a scope, through its lens), "SCOPE_UI_DOT" and "SCOPE_UI_HOLO" (a dot over the gun), "SCOPE_UI_NONE".</summary>
		public string ScopeUi;

		/// <summary>All the scope's zooms, in the order the game steps through them (R3).</summary>
		public float[] ScopeZooms = Array.Empty<float>();

		/// <summary>A dot or holographic sight: its dot drawn over the raised gun.</summary>
		public bool DotSight => ScopeUi is { } ui && ( ui.EndsWith( "_DOT", StringComparison.Ordinal ) || ui.EndsWith( "_HOLO", StringComparison.Ordinal ) );

		/// <summary>Kills (some life taken) rather than only putting to sleep or knocking out.</summary>
		public bool IsLethal => Lethal > 0f;

		/// <summary>The equip menu's damage tag (its attack's row: lethal, sleep or stun; <see cref="EquipRules.DamageOf"/>).</summary>
		public EquipDamage Damage;

		/// <summary>Its R&amp;D grade (gunBasic's, 1 to 11), 0 when the table gives none.</summary>
		public int Grade;

		/// <summary>Fitted with a suppressor, and how many shots it lasts (-1: it never wears out; 0 without one).</summary>
		public bool Suppressed;
		public int SuppressorShots;

		/// <summary>The stats of <paramref name="weaponId"/>, or null when it has no gunBasic or receiver row.</summary>
		public static GunStats For( WeaponTables tables, string weaponId )
		{
			var gun = tables?.Gun( weaponId );
			var receiver = tables?.Row( "receiver", gun?.Receiver );
			if ( receiver == null || receiver.Length < 6 ) return null;
			var stats = new GunStats { WeaponId = weaponId, SoundRoot = tables.FireSound( weaponId ) };

			var basic = Pool( tables, "receiverParamSetsBase", receiver, 2 );
			stats.Rpm = Number( basic, 0 );
			stats.Range = Number( basic, 3 );
			stats.MaxRange = Number( basic, 4 );
			if ( Number( basic, 7 ) is float speed && speed > 0f ) stats.ReloadSpeed = speed;

			var wobble = Pool( tables, "receiverParamSetsWobbling", receiver, 3 );
			stats.SpreadPerShot = Number( wobble, 0 );
			stats.SpreadRecovery = Number( wobble, 2 );
			stats.SpreadMin = Number( wobble, 3 );
			stats.SpreadMax = Math.Max( Number( wobble, 4 ), stats.SpreadMin );

			var system = Pool( tables, "receiverParamSetsSystem", receiver, 4 );
			stats.EquipType = Text( system, 0 );
			stats.Trigger = Text( system, 2 ) switch
			{
				"TRIGGER_FULLAUTO" => GunTrigger.FullAuto,
				"TRIGGER_3PBURST" => GunTrigger.Burst,
				"TRIGGER_COCKING" => GunTrigger.Cocking,
				_ => GunTrigger.SemiAuto,
			};

			stats.Guided = stats.EquipType == "EQP_TYPE_Missile" && Number( system, 3 ) == 0f;
			stats.Reticle = Text( system, 1 );
			var magazine = tables.Row( "magazine", gun.Magazine );
			// A standalone grenade launcher has no magazine of its own: its rounds are its under-barrel part's (the
			// underBarrel row: id, receiver, magazine)
			if ( magazine == null && tables.Row( "underBarrel", gun.UnderBarrel ) is { } under && Text( under, 2 ) is { } underMagazine )
				magazine = tables.Row( "magazine", underMagazine );
			stats.Clip = (int)Number( magazine, 2 );
			stats.Reserve = (int)Number( magazine, 3 );
			stats.UseBullet( tables, Text( magazine, 4 ) );

			if ( receiver[1] is string attack && tables.Damage.TryGetValue( attack, out var damage ) )
			{
				stats.Lethal = Number( damage, 1 );
				stats.Stamina = Number( damage, 2 );
				stats.Impact = Number( damage, 3 );
				// Column 4 is the tranquiliser's sleep on darts (and something else on blasts, which have life to take)
				if ( stats.Lethal <= 0f ) stats.Sleep = Number( damage, 4 );
				stats.Damage = EquipRules.DamageOf( damage );
			}
			stats.Grade = gun.Grade;
			stats.SuppressorShots = tables.SuppressorShots( weaponId );
			stats.Suppressed = stats.SuppressorShots != 0;

			// Launchers without a magazine row (their rounds come from the grenade tables): one in the tube, a few carried,
			// and they burst
			if ( stats.Clip <= 0 && stats.EquipType is "EQP_TYPE_GrenadeLauncher" or "EQP_TYPE_Missile" )
			{
				stats.Clip = 1;
				if ( stats.Reserve <= 0 ) stats.Reserve = 8;
				stats.Round = GunRound.Shell;
			}

			var sight = tables.Row( "sight", gun.Sight1 );
			// Its zooms (columns 1 to 3: 1 and 4 for a scope that also sees unmagnified), the first that magnifies
			stats.ScopeZoom = new[] { Number( sight, 1 ), Number( sight, 2 ), Number( sight, 3 ) }.FirstOrDefault( z => z > 1f, Number( sight, 1 ) );
			stats.ScopeUi = Text( sight, 4 );
			stats.ScopeZooms = new[] { Number( sight, 1 ), Number( sight, 2 ), Number( sight, 3 ) }.Where( z => z >= 1f ).Distinct().ToArray();
			// A launcher's own attack row is its blast's; a sleep or stun round (the NLSP rockets, the grenade launchers'
			// non-lethal shells) puts its target down its own way, so it is that round's tag the menu shows
			if ( stats.Kind == RoundKind.Sleep ) stats.Damage = EquipDamage.Sleep;
			else if ( stats.Kind == RoundKind.Stun ) stats.Damage = EquipDamage.Stun;
			return stats;
		}

		static object[] Pool( WeaponTables tables, string list, object[] row, int column )
		{
			if ( row == null || column >= row.Length || !( LuaData.Int( row[column] ) is int index ) ) return null;
			return tables.PartLists.TryGetValue( list, out var rows ) && index >= 0 && index < rows.Count ? rows[index] : null;
		}

		static float Number( object[] row, int column )
		{
			if ( row == null || column >= row.Length ) return 0f;
			return row[column] switch
			{
				double d => (float)d,
				float f => f,
				int i => i,
				long l => l,
				_ => 0f,
			};
		}

		static string Text( object[] row, int column ) => row != null && column < row.Length && row[column] is string text && text.Length > 0 ? text : null;

		public override string ToString() =>
			$"{WeaponId}: {EquipType} {Trigger} {Rpm:0} rpm, {Clip}+{Reserve} {Bullet} ({Round}, {BulletSpeed:0} m/s), range {Range:0} m, "
			+ $"spread {SpreadMin:0.##}-{SpreadMax:0.##} (+{SpreadPerShot:0.##}/shot, -{SpreadRecovery:0.##}/s), damage {Lethal:0} lethal {Stamina:0} stamina {Sleep:0} sleep {Impact:0} impact"
			+ ( ScopeZoom > 0 ? $", scope x{ScopeZoom:0.#}" : "" ) + ( ScopeUi != null ? $" {ScopeUi}" : "" ) + ( Reticle != null ? $", {Reticle}" : "" ) + $", sound {SoundRoot ?? "-"}"
			+ ( Round == GunRound.Shell ? $", round falls {BulletGravity:0.#} m/s2, flies at most {MaxRange:0} m{( Guided ? ", guided" : "" )}, {Kind} {BlastRadius:0.#} m" : "" );

		/// <summary>Takes <paramref name="bulletId"/>'s row: its speed, fall, kind of round and blast.</summary>
		public void UseBullet( WeaponTables tables, string bulletId )
		{
			Bullet = bulletId;
			var bullet = tables.Row( "bullet", bulletId );
			BulletSpeed = Number( bullet, 1 );
			BulletGravity = Number( bullet, 3 );
			BlastRadius = Text( bullet, 10 ) is { } blastId && tables.Blasts.TryGetValue( blastId, out var blastRow ) ? Number( blastRow, 2 ) : 0f;
			Kind = KindOf( bulletId );
			Round = Text( bullet, 9 ) switch
			{
				"BULLET_TYPE_SPREAD" => GunRound.Spread,
				"BULLET_TYPE_SHELL" or "BULLET_TYPE_BLAST" => GunRound.Shell,
				_ => GunRound.Bullet,
			};
		}

		/// <summary>A round's kind by its bullet id ("BL_20mmSmoke", "BL_ms02Sleep", "BL_ms02Fulton"; the rest burst).</summary>
		public static RoundKind KindOf( string bullet )
		{
			if ( bullet is null ) return RoundKind.Blast;
			if ( bullet.Contains( "Smoke", StringComparison.OrdinalIgnoreCase ) ) return RoundKind.Smoke;
			if ( bullet.Contains( "Stun", StringComparison.OrdinalIgnoreCase ) ) return RoundKind.Stun;
			if ( bullet.Contains( "Sleep", StringComparison.OrdinalIgnoreCase ) ) return RoundKind.Sleep;
			if ( bullet.Contains( "Fulton", StringComparison.OrdinalIgnoreCase ) ) return RoundKind.Fulton;
			return RoundKind.Blast;
		}
	}
}
