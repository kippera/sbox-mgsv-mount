using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// What Metal Gear Survive's wanderers and creatures see and hear by: Survive's own tables, kept apart from the MGSV
/// soldiers' (<see cref="SoldierSettings"/> holds The Phantom Pain's, and Survive changed its night and fog values).
/// Night, weather and the debug overlay follow the soldiers' console variables (mgsv_ai_night, mgsv_ai_weather,
/// mgsv_ai_debug); attacks (stage 3c) have their own.
/// </summary>
public static class WandererSettings
{
	/// <summary>Stage 3c: wanderers, creatures and bosses attack. Off, they go for you and stand facing you, as in stage 3b.</summary>
	[ConVar( "mgsv_ai_attack", Help = "Metal Gear Survive wanderers, creatures and bosses attack (0: they only go for you and face you)" )]
	public static bool Attack { get; set; } = true;

	/// <summary>A multiplier on the damage every Survive attack does.</summary>
	[ConVar( "mgsv_ai_attack_damage", Help = "Multiplier on the damage Metal Gear Survive wanderers, creatures and bosses do (1 = ours)" )]
	public static float DamageScale { get; set; } = 1f;

	/// <summary>How far a Siren camera's alarm reaches, metres.</summary>
	[ConVar( "mgsv_ai_alarm_range", Help = "Metres within which a Metal Gear Survive Siren camera's alarm sends wanderers and creatures after you" )]
	public static float AlarmRange { get; set; } = 40f;

	// Health and weak points: the game's life and defence (SurviveVitals), the sandbox's damage scaled to the game's

	/// <summary>The level Survive creatures spawn at: life grows 3% a level for wanderers, 5% for the rest (the game's table).</summary>
	[ConVar( "survive_npc_level", Help = "Level (1-99) MG Survive wanderers, creatures and bosses spawn at: their life grows with it as in the game" )]
	public static int Level { get => level; set => level = Math.Clamp( value, SurviveVitals.MinLevel, SurviveVitals.MaxLevel ); }
	static int level = 1;

	/// <summary>
	/// Sandbox damage to the game's on Survive creatures: a sandbox M4 round (16) lands as 96, so a level 1 wanderer
	/// (240) takes three body hits, or two on a crystal (×2) or the head (×1.5).
	/// </summary>
	[ConVar( "survive_damage_taken", Help = "Multiplier from sandbox damage to MG Survive damage on its creatures (default 6: a wanderer takes about 3 rifle body hits, 2 on a crystal)" )]
	public static float DamageTaken { get; set; } = 6f;

	/// <summary>
	/// On top of <see cref="DamageTaken"/>, for the bosses with life (Gluttony, Aerial): at 1 Gluttony takes about 625
	/// rifle rounds on the body, at the default 4 about 156 (Aerial about 78 on its weak points).
	/// </summary>
	[ConVar( "survive_boss_damage", Help = "Extra damage multiplier for MG Survive's Gluttony and Aerial, on top of survive_damage_taken (default 4: Gluttony takes about 156 rifle body hits)" )]
	public static float BossDamage { get; set; } = 4f;

	/// <summary>A hit on an ordinary head (the game's "weak" buff: +50%).</summary>
	[ConVar( "survive_weak_damage", Help = "Damage multiplier for a hit on an MG Survive creature's head (default 1.5)" )]
	public static float WeakDamage { get; set; } = 1.5f;

	/// <summary>A hit on a crystal, a sac or the Gecko's and Aerial's weak points (the game's "very weak" buff: +100%).</summary>
	[ConVar( "survive_very_weak_damage", Help = "Damage multiplier for a hit on an MG Survive creature's glowing crystal or sac, the Gecko's head or the Aerial's weak points (default 2)" )]
	public static float VeryWeakDamage { get; set; } = 2f;

	static SoldierSenses soldierTable, bossTable;
	static bool read;

	/// <summary>Survive's Soldier2ParameterTables.lua (its "zombie" sight set and the hearing ranges), or <see cref="Fallback"/> when unread.</summary>
	public static SoldierSenses SoldierTable => soldierTable ??= Fallback();

	/// <summary>TPP's defaults plus the zombie set as both games ship it (7, 14, 31.5 m; no far cone).</summary>
	static SoldierSenses Fallback()
	{
		var senses = SoldierSenses.Defaults();
		var zombie = new SightSet();
		zombie.Cones[0] = new SightCone( 7, 48, 36 );
		zombie.Cones[1] = new SightCone( 14, 80, 60 );
		zombie.Cones[2] = new SightCone( 31.5f, 80, 60 );
		senses.Sight["zombie"] = zombie;
		return senses;
	}

	/// <summary>Survive's BossParameterTables.lua, or the soldier table when unread.</summary>
	public static SoldierSenses BossTable => bossTable ?? SoldierTable;

	/// <summary>Called when the Survive mount makes its first wanderer: reads both tables once.</summary>
	internal static void Read( FileIndex files, FoxContent content, Action<string> warn )
	{
		if ( read ) return;
		read = true;
		var problems = new List<string>();
		soldierTable = SoldierSenses.Read( files, problems, content ) ?? soldierTable;
		bossTable = SoldierSenses.Read( files, problems, content, SoldierSenses.BossScript, SoldierSenses.BossFunction );
		foreach ( var problem in problems ) warn?.Invoke( problem );
	}

	/// <summary>The table a profile sees by.</summary>
	public static SoldierSenses TableFor( WandererProfile profile ) => profile.Table == WandererTable.Boss ? BossTable : SoldierTable;

	/// <summary>
	/// The cones a profile sees by now. At night (mgsv_ai_night) its set changed band by band as Survive's soldier
	/// table's night set differs from its base set (the zombie set has no night version; Survive shortened its night
	/// discovery cone to 7 m): wanderers see 4.9 / 10.5 / 28 m and narrower instead of 7 / 14 / 31.5 m. The boss table's
	/// own night set is The Phantom Pain's soldier night set unchanged (10 / 15 / 35 m), longer than its day set, so it
	/// isn't used.
	/// </summary>
	public static SightSet SightFor( WandererProfile profile )
	{
		var set = TableFor( profile ).SightFor( profile.Sight );
		if ( !SoldierSettings.Night ) return set;
		if ( nightSets.TryGetValue( set, out var night ) ) return night;
		var table = SoldierTable;
		return nightSets[set] = set.ScaledLike( table.SightFor( "base" ), table.SightFor( "night" ) );
	}

	static readonly Dictionary<SightSet, SightSet> nightSets = new();
}
