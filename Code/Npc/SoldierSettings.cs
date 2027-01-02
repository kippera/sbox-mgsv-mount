using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// What every MGSV soldier sees and hears by: the game's own tables (<see cref="SoldierSenses"/>, read from TPP when
/// a soldier is first made), and the world's light and weather, which s&amp;box maps don't carry, so they are set from
/// the console.
/// </summary>
public static class SoldierSettings
{
	/// <summary>Metres to engine units (inches).</summary>
	public const float Metre = FmdlCoordinates.Scale;

	/// <summary>Night: soldiers use the game's night sight (shorter, narrower, no far cone).</summary>
	[ConVar( "mgsv_ai_night", Help = "MGSV soldiers see by the game's night sight (1) or day sight (0)" )]
	public static bool Night { get; set; }

	/// <summary>The weather: clear, rain, fog or sandstorm. Fog and sandstorm shorten sight; rain and sandstorm mute quiet noises.</summary>
	[ConVar( "mgsv_ai_weather", Help = "Weather for MGSV soldiers' sight and hearing: clear, rain, fog, sandstorm" )]
	public static string Weather { get; set; } = "clear";

	/// <summary>Each soldier spawns in random gear (<see cref="FoxEngine.Formats.SoldierGear.Roll"/>) unless his body groups were already set.</summary>
	[ConVar( "mgsv_ai_random_gear", Help = "MGSV soldiers spawn in random gear: helmets, caps, goggles, gas masks, armour, clothes looks (1), or as built (0)" )]
	public static bool RandomGear { get; set; } = true;

	[ConVar( "mgsv_ai_gear_helmet", Help = "Chance (0-1) a spawning MGSV soldier wears a helmet" )]
	public static float GearHelmet { get; set; } = 0.45f;

	[ConVar( "mgsv_ai_gear_cap", Help = "Chance (0-1) a spawning MGSV soldier without a helmet wears a cap" )]
	public static float GearCap { get; set; } = 0.25f;

	[ConVar( "mgsv_ai_gear_nvg", Help = "Chance (0-1) a spawning MGSV soldier wears night-vision goggles" )]
	public static float GearGoggles { get; set; } = 0.1f;

	[ConVar( "mgsv_ai_gear_gasmask", Help = "Chance (0-1) a spawning MGSV soldier wears a gas mask" )]
	public static float GearGasMask { get; set; } = 0.1f;

	[ConVar( "mgsv_ai_gear_armour", Help = "Chance (0-1) a spawning MGSV soldier wears body armour" )]
	public static float GearArmour { get; set; } = 0.2f;

	/// <summary>Draws each soldier's state, notice meter and sight band above him, and the spot he is checking.</summary>
	[ConVar( "mgsv_ai_debug", Help = "Show MGSV soldiers' awareness above their heads" )]
	public static bool Debug { get; set; }

	/// <summary>Soldiers animate through their run-time graph (blended); 0 plays the baked clips by name, as in stage 3a.</summary>
	[ConVar( "mgsv_ai_animgraph", Help = "MGSV soldiers use their blended animation graph (1) or play clips by name (0)" )]
	public static bool AnimGraph { get; set; } = true;

	/// <summary>Soldiers fire (placeholder hitscan) at whoever they have spotted while alert.</summary>
	[ConVar( "mgsv_ai_aim", Help = "MGSV soldiers point the rifle at their target with the game's aim poses (upper-body layer)" )]
	public static bool Aim { get; set; } = true;

	[ConVar( "mgsv_ai_strafe", Help = "MGSV soldiers face their target while walking in a fight, strafing and back-pedalling with the game's directional walks" )]
	public static bool Strafe { get; set; } = true;

	[ConVar( "mgsv_ai_headlook", Help = "MGSV soldiers turn their head toward what they are watching" )]
	public static bool HeadLook { get; set; } = true;

	[ConVar( "mgsv_ai_shoot", Help = "MGSV soldiers open fire when alert (placeholder hitscan until Stage 5)" )]
	public static bool Shoot { get; set; } = true;

	/// <summary>Damage per round that hits.</summary>
	[ConVar( "mgsv_ai_damage", Help = "Damage per MGSV soldier round that hits" )]
	public static float Damage { get; set; } = 5f;

	/// <summary>How far a soldier's radio call reaches other soldiers of his side, metres.</summary>
	[ConVar( "mgsv_ai_radio", Help = "Metres an MGSV soldier's radio call (alert, last known position) reaches" )]
	public static float RadioRange { get; set; } = 120f;

	/// <summary>Multiplies the alert, evasion and caution timers (0.1 to test the whole cycle in ~30 s).</summary>
	[ConVar( "mgsv_ai_phase_scale", Help = "Multiplier on MGSV alert/evasion/caution timers (1 = the game's)" )]
	public static float PhaseScale { get; set; } = 1f;

	// Squads (stage 3c): small local groups with a leader, cover, fire discipline, flanking, grenades, callouts, gestures

	/// <summary>Soldiers on evasion or alert form squads (1); 0 keeps every soldier on his own (stage 3c step 1).</summary>
	[ConVar( "mgsv_ai_squads", Help = "MGSV soldiers form squads with a leader, cover, flanking and fire discipline" )]
	public static bool Squads { get; set; } = true;

	[ConVar( "mgsv_ai_open_rethink", Help = "Seconds an MGSV soldier caught with no cover fights in the open before looking for cover again" )]
	public static float OpenRethink { get; set; } = 4f;

	[ConVar( "mgsv_ai_spread", Help = "Metres MGSV soldiers keep between them when checking, hunting or searching one place (0: no spreading)" )]
	public static float SpreadGap { get; set; } = 4f;

	[ConVar( "mgsv_ai_watch_distance", Help = "Metres short of a checked spot that MGSV soldiers covering the one checking it stop" )]
	public static float WatchDistance { get; set; } = 8f;

	[ConVar( "mgsv_ai_patrol_chance", Help = "Chance (0-1) a spawning MGSV soldier set to Auto duty patrols rather than stands guard" )]
	public static float PatrolChance { get; set; } = 0.6f;

	[ConVar( "mgsv_ai_patrol_radius", Help = "Metres round his post an MGSV soldier with no route wanders on patrol" )]
	public static float PatrolRadius { get; set; } = 20f;

	[ConVar( "mgsv_ai_patrol_pause", Help = "Average seconds an MGSV soldier stops at each patrol point" )]
	public static float PatrolPause { get; set; } = 6f;

	[ConVar( "mgsv_ai_bound_after", Help = "Seconds an MGSV soldier fights from cover before bounding to cover nearer the enemy" )]
	public static float BoundAfter { get; set; } = 6f;

	[ConVar( "mgsv_ai_bound_stop", Help = "Metres from the enemy at which MGSV soldiers stop pushing up" )]
	public static float BoundStop { get; set; } = 10f;

	[ConVar( "mgsv_ai_squad_range", Help = "Metres within which an MGSV soldier joins a squadmate's squad" )]
	public static float SquadRange { get; set; } = 40f;

	/// <summary>Members per squad: the game's moving groups cover four aim sectors (TppEnemyCooperationDefaultParameter).</summary>
	[ConVar( "mgsv_ai_squad_size", Help = "Most MGSV soldiers in one squad" )]
	public static int SquadSize { get; set; } = 4;

	[ConVar( "mgsv_ai_fire_tokens", Help = "Most MGSV soldiers firing at one target at a time" )]
	public static int FireTokens { get; set; } = 2;

	[ConVar( "mgsv_ai_fire_hold", Help = "Seconds an MGSV soldier may keep firing before a waiting squadmate gets the turn" )]
	public static float FireHold { get; set; } = 3.5f;

	[ConVar( "mgsv_ai_magazine", Help = "Rounds per MGSV soldier magazine before he reloads" )]
	public static int Magazine { get; set; } = 30;

	[ConVar( "mgsv_ai_cover_radius", Help = "Metres around himself an MGSV soldier looks for cover" )]
	public static float CoverRadius { get; set; } = 14f;

	[ConVar( "mgsv_ai_cover_max_move", Help = "Furthest an MGSV soldier runs to cover, metres" )]
	public static float CoverMaxMove { get; set; } = 15f;

	[ConVar( "mgsv_ai_cover_min_enemy", Help = "MGSV soldiers never take cover closer than this to the enemy, metres" )]
	public static float CoverMinEnemy { get; set; } = 6f;

	/// <summary>The game's threat rise / down times (TppEnemyCombatDefaultParameter threatRizeTime, threatDownTime), read as the pop-up rhythm.</summary>
	[ConVar( "mgsv_ai_cover_up", Help = "Seconds an MGSV soldier stays up firing from cover" )]
	public static float CoverUp { get; set; } = 2f;

	[ConVar( "mgsv_ai_cover_down", Help = "Seconds an MGSV soldier stays down in cover between pop-ups" )]
	public static float CoverDown { get; set; } = 4f;

	[ConVar( "mgsv_ai_suppress_time", Help = "Seconds after losing sight that MGSV soldiers keep firing at the last known position" )]
	public static float SuppressTime { get; set; } = 6f;

	/// <summary>The game's behind-around (execBehindAroundImmobileTime, behindAroundSurroundRadius, execBehindAroundDistanceMax).</summary>
	[ConVar( "mgsv_ai_flank_after", Help = "Seconds the enemy stays in one place before an MGSV squad sends a flanker" )]
	public static float FlankAfter { get; set; } = 20f;

	[ConVar( "mgsv_ai_flank_radius", Help = "Metres from the enemy an MGSV flanker swings round at" )]
	public static float FlankRadius { get; set; } = 20f;

	[ConVar( "mgsv_ai_flank_max", Help = "An MGSV soldier flanks only if within this many metres of the enemy" )]
	public static float FlankMax { get; set; } = 30f;

	[ConVar( "mgsv_ai_grenades", Help = "MGSV soldiers throw grenades (placeholder blast)" )]
	public static bool Grenades { get; set; } = true;

	/// <summary>The game's probThrowGrenade.</summary>
	[ConVar( "mgsv_ai_grenade_chance", Help = "Odds an MGSV squad throws a grenade when one is allowed" )]
	public static float GrenadeChance { get; set; } = 0.5f;

	/// <summary>The game's dictateGrenadeWaitMin / Max: the squad's odds rise from 0.3 at the first to 1 at the second.</summary>
	[ConVar( "mgsv_ai_grenade_wait_min", Help = "Seconds between an MGSV squad's grenades, at least" )]
	public static float GrenadeWaitMin { get; set; } = 15f;

	[ConVar( "mgsv_ai_grenade_wait_max", Help = "Seconds after which an MGSV squad's next grenade is certain (if allowed)" )]
	public static float GrenadeWaitMax { get; set; } = 60f;

	[ConVar( "mgsv_ai_grenade_range", Help = "Furthest an MGSV soldier throws a grenade, metres" )]
	public static float GrenadeRange { get; set; } = 30f;

	[ConVar( "mgsv_ai_grenade_radius", Help = "MGSV grenade blast radius, metres" )]
	public static float GrenadeRadius { get; set; } = 6f;

	[ConVar( "mgsv_ai_grenade_damage", Help = "MGSV grenade blast damage at its centre" )]
	public static float GrenadeDamage { get; set; } = 100f;

	[ConVar( "mgsv_ai_gestures", Help = "MGSV squad leaders use the game's hand signals while searching quietly" )]
	public static bool Gestures { get; set; } = true;

	[ConVar( "mgsv_ai_callout_gap", Help = "Least seconds between two callouts in one MGSV squad" )]
	public static float CalloutGap { get; set; } = 1.5f;

	[ConVar( "mgsv_ai_debug_squad", Help = "Show MGSV squads: id, leader, role, fire token, cover, last callout" )]
	public static bool DebugSquad { get; set; }

	static SoldierSenses senses;

	/// <summary>The game's sight and hearing tables, or TPP's values when no TPP install has been read.</summary>
	public static SoldierSenses Senses => senses ??= SoldierSenses.Defaults();

	/// <summary>Called when a mount makes its soldiers: TPP's own table replaces the defaults once read.</summary>
	internal static void Offer( SoldierSenses read )
	{
		if ( read is null || senses?.Source == SoldierSenses.Script ) return;
		senses = read;
	}

	/// <summary>The game's name for the weather's sight multipliers ("foggy", "sandstorm" ...), or null for clear.</summary>
	internal static string SightWeather => Weather?.Trim().ToLowerInvariant() switch
	{
		"fog" or "foggy" => "foggy",
		"sandstorm" or "sand" => "sandstorm",
		"rain" or "rainy" => "rain",
		_ => null,
	};

	/// <summary>The game's name for the weather's hearing ranges ("normal", "rain", "sandstorm").</summary>
	internal static string HearingWeather => Weather?.Trim().ToLowerInvariant() switch
	{
		"sandstorm" or "sand" => "sandstorm",
		"rain" or "rainy" => "rain",
		_ => "normal",
	};

	/// <summary>Metres around a speaking soldier at full volume; beyond it the voice halves per doubling of distance.</summary>
	[ConVar( "mgsv_ai_voice_reach", Help = "Metres a soldier's callout stays at full volume (default 8)" )]
	public static float VoiceReach { get; set; } = 8f;

	/// <summary>Volume scale for soldier callouts.</summary>
	[ConVar( "mgsv_ai_voice_volume", Help = "Volume scale for soldier callouts (default 1.5)" )]
	public static float VoiceVolume { get; set; } = 1.5f;

	/// <summary>Diagnostic: sweeps the aim and head-look layers through their range on every soldier.</summary>
	/// <summary>Cover closer than this a soldier moves to crouched (the crouched walk), metres; further he runs.</summary>
	[ConVar( "mgsv_ai_crouch_move", Help = "Metres within which an MGSV soldier moves to cover crouched instead of running (0 = never)" )]
	public static float CrouchMove { get; set; } = 5f;

	/// <summary>Idle routines at his post (smoking, stretching, wiping his brow...) while relaxed.</summary>
	[ConVar( "mgsv_ai_routines", Help = "Relaxed MGSV soldiers play the game's idle routines at their post now and then (smoking, stretching...)" )]
	public static bool Routines { get; set; } = true;

	/// <summary>Average seconds between a relaxed soldier's idle routines.</summary>
	[ConVar( "mgsv_ai_routine_gap", Help = "Average seconds between a relaxed MGSV soldier's idle routines (default 40)" )]
	public static float RoutineGap { get; set; } = 40f;

	// Damage (stage 3d): the game's life and stamina, the sandbox's damage scaled to the game's per-hit values

	/// <summary>
	/// Sandbox damage to the game's: a sandbox M4 round (16) lands as 480, near the game's assault rifles (550-680 at
	/// the game's impact falloff), so a soldier's 2600 life takes about five body hits, as in the game.
	/// </summary>
	[ConVar( "mgsv_ai_damage_taken", Help = "Multiplier from sandbox damage to MGSV damage on soldiers (default 30: about 5 rifle body hits kill)" )]
	public static float DamageTaken { get; set; } = 30f;

	/// <summary>Head hits: the game kills with a lethal headshot.</summary>
	[ConVar( "mgsv_ai_headshot", Help = "Damage multiplier for a hit to an MGSV soldier's head (default 10: one shot)" )]
	public static float Headshot { get; set; } = 10f;

	/// <summary>Sandbox damage per round needed to go through a helmet or armour plate (the sniper's 100; everything lighter glances off).</summary>
	[ConVar( "mgsv_ai_armour_pierce", Help = "Sandbox damage per round needed to get through an MGSV helmet or armour (default 60: only the sniper)" )]
	public static float ArmourPierce { get; set; } = 60f;

	/// <summary>Stamina per point of melee damage (fists, crowbar): the game's CQC knocks out rather than kills.</summary>
	[ConVar( "mgsv_ai_melee_stamina", Help = "MGSV soldier stamina lost per point of sandbox melee damage (default 100: three punches knock out)" )]
	public static float MeleeStamina { get; set; } = 100f;

	/// <summary>How long a knocked-out soldier stays down (the game's faintRecoverSec).</summary>
	[ConVar( "mgsv_ai_faint_time", Help = "Seconds an MGSV soldier stays knocked out (default 50, the game's)" )]
	public static float FaintTime { get; set; } = 50f;

	/// <summary>How far off a soldier sees a comrade lying dead or knocked out, metres (by night half that).</summary>
	[ConVar( "mgsv_ai_body_sight", Help = "Metres from which an MGSV soldier sees a comrade dead, knocked out or held up (default 25, by night half; 0: they don't notice)" )]
	public static float BodySight { get; set; } = 25f;

	[ConVar( "mgsv_ai_holdup_range", Help = "Metres within which aiming a gun at an MGSV soldier who hasn't spotted you makes him give up (default 6; 0: never)" )]
	public static float HoldUpRange { get; set; } = 6f;

	[ConVar( "mgsv_ai_cqc", Help = "Close combat with MGSV soldiers, on the use key: grabs from behind, throws from anywhere else (default 1)" )]
	public static bool Cqc { get; set; } = true;

	[ConVar( "mgsv_cqc_hints", Help = "Show the keys while you hold an MGSV soldier (default 1)" )]
	public static bool CqcHints { get; set; } = true;

	[ConVar( "mgsv_ai_holdup_resist", Help = "Chance (0-1) that an MGSV soldier you hold up goes for his knife when you look away (default 0.25)" )]
	public static float HoldUpResist { get; set; } = 0.25f;

	[ConVar( "mgsv_ai_knife_damage", Help = "Damage of an MGSV soldier's knife (default 40)" )]
	public static float KnifeDamage { get; set; } = 40f;

	[ConVar( "mgsv_ai_sniper_range", Help = "How far an MGSV sniper sees through his scope and shoots, metres (default 200)" )]
	public static float SniperRange { get; set; } = 200f;

	[ConVar( "mgsv_ai_sniper_aim", Help = "How long an MGSV sniper takes aim, his scope glinting, before he shoots, seconds (default 2)" )]
	public static float SniperAim { get; set; } = 2f;

	[ConVar( "mgsv_ai_sniper_damage", Help = "Damage of an MGSV sniper's shot (default 60)" )]
	public static float SniperDamage { get; set; } = 60f;

	[ConVar( "mgsv_ai_mark_reach", Help = "Metres within which an MGSV soldier you interrogate gives away his comrades, marked on your screen (default 100; 0: none)" )]
	public static float MarkReach { get; set; } = 100f;

	[ConVar( "mgsv_ai_reinforce", Help = "Four or more MGSV soldiers in a fight that drags on or goes badly radio for reinforcements, who come by vehicle (1), or don't (0)" )]
	public static bool Reinforce { get; set; } = true;

	[ConVar( "mgsv_ai_reinforce_delay", Help = "Seconds, about, from an MGSV soldier's call for reinforcements till they set out near you (default 15)" )]
	public static float ReinforceDelay { get; set; } = 15f;

	[ConVar( "mgsv_ai_chat", Help = "Seconds, about, before an MGSV soldier standing with a comrade gets talking again (default 60; 0: they never talk)" )]
	public static float ChatGap { get; set; } = 60f;

	[ConVar( "mgsv_ai_relief", Help = "Minutes, about, between MGSV soldiers of a side relieving each other at their posts (default 5; 0: never)" )]
	public static float ReliefGap { get; set; } = 5f;

	[ConVar( "mgsv_ai_mortar", Help = "MGSV soldiers man mortars that stand near a fight and shell where you were last seen (1), or leave them be (0)" )]
	public static bool Mortars { get; set; } = true;

	[ConVar( "mgsv_ai_salute", Help = "Diamond Dogs salute you as you come by (1), or don't (0)" )]
	public static bool Salutes { get; set; } = true;

	[ConVar( "mgsv_ai_gun_light", Help = "Chance (0-1) that an MGSV soldier who spawns by night has a light on his gun (default 0.25)" )]
	public static float GunLights { get; set; } = 0.25f;

	[ConVar( "mgsv_ai_adapt", Help = "MGSV soldiers who spawn adapt to how you have fought them, as the game's do: helmets, masks, goggles, armour, snipers, rockets (1), or don't (0)" )]
	public static bool Adapt { get; set; } = true;

	[ConVar( "mgsv_ai_adapt_rate", Help = "How many times as fast as in the game MGSV soldiers adapt to you (default 2)" )]
	public static float AdaptRate { get; set; } = 2f;

	[ConVar( "mgsv_ai_rocket_chance", Help = "Chance (0-1) that a spawning MGSV rifleman has a rocket launcher on his back (default 0.08)" )]
	public static float RocketChance { get; set; } = 0.08f;

	[ConVar( "mgsv_ai_rocket_damage", Help = "Blast damage of an MGSV soldier's rocket at its centre (default 90; 0: the launcher's own)" )]
	public static float RocketDamage { get; set; } = 90f;

	[ConVar( "mgsv_ai_rocket_gap", Help = "Seconds an MGSV soldier waits between two rockets, about (default 12)" )]
	public static float RocketGap { get; set; } = 12f;

	[ConVar( "mgsv_ai_shield_chance", Help = "Chance (0-1) that a spawning MGSV rifleman has a riot shield (default 0.08)" )]
	public static float ShieldChance { get; set; } = 0.08f;

	[ConVar( "mgsv_ai_shield_break", Help = "Sandbox damage in quick succession that knocks an MGSV soldier's shield aside (default 300; one heavy round or a blast always does)" )]
	public static float ShieldBreak { get; set; } = 300f;

	[ConVar( "mgsv_ai_shield_bash", Help = "Damage of an MGSV soldier's blow with his shield (default 20)" )]
	public static float ShieldBash { get; set; } = 20f;

	[ConVar( "mgsv_ai_aim_test", Help = "Sweep every soldier's aim and head look through their range (diagnostic)" )]
	public static bool AimTest { get; set; } = false;

	/// <summary>Degrees the arms aim off his facing before the body turns to follow.</summary>
	[ConVar( "mgsv_ai_aim_lead", Help = "Degrees a soldier's arms aim off his facing before his body turns to follow (default 40, 0 = body always faces)" )]
	public static float AimLead { get; set; } = 40f;
}
