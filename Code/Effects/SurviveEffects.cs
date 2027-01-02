using FoxEngine.Mounts;

namespace FoxEngine.Effects;

/// <summary>
/// Metal Gear Survive's effects on its creatures: which .vfx goes with which moment, the console variables, and how an
/// effect reaches every machine. Effects are local visuals: a moment the host decides (a blow landing, a round fired,
/// a missile bursting, a Bomber going off) is broadcast once with where it happened (<see cref="Broadcast"/>), and every
/// machine but a dedicated server plays it itself; a state every machine already has (the Siren camera watching,
/// synced) drives its effect on each machine directly. No effect object is ever networked.
/// </summary>
public static class SurviveEffects
{
	[ConVar( "survive_effects", Help = "MG Survive creatures show the game's own particle effects (1) or none (0)" )]
	public static bool Enabled { get => FoxEffectSettings.Enabled; set => FoxEffectSettings.Enabled = value; }

	[ConVar( "survive_effects_debug", Help = "Log every MG Survive effect started, with what it leaves out" )]
	public static bool Debug { get => FoxEffectSettings.Debug; set => FoxEffectSettings.Debug = value; }

	[ConVar( "survive_effects_max", Help = "Most MG Survive effect particles alive at once, all effects together" )]
	public static int MaxParticles { get => FoxEffectSettings.MaxTotal; set => FoxEffectSettings.MaxTotal = Math.Clamp( value, 0, 20000 ); }

	[ConVar( "survive_effects_volume", Help = "Volume of the sounds MG Survive effects post (0-1)" )]
	public static float Volume { get; set; } = 0.8f;

	// The effects, by moment (names checked by tools/verify.sh VFX=1)
	public const string WandererHit = "fx_ssd_chrzomhit04_s0";
	public const string WandererDissolve = "fx_ssd_chrzomdst01_s0";
	public const string BomberExplosion = "fx_ssd_expbomzom02_s5";
	// As their .parts files name them: the Lord of Dust's "Breath" and "FootStamp", Gluttony's "BiteAttackSmoke" and "SwingDust"
	public const string DustBreath = "fx_ssd_smkchrkijbrt03_m1";
	public const string DustStamp = "fx_ssd_chrkijfotsmk02_m1";
	public const string GluttonyBite = "fx_ssd_chrbossmk05_s4";
	public const string GluttonySweep = "fx_ssd_chrbosatk02_s5";
	public const string GatlingFlash = "fx_ssd_mzfgg01_s0";
	public const string MissileLaunch = "fx_ssd_mzfmsl01_s1";
	public const string MissileExplosion = "fx_ssd_expmsl01_s4";
	public const string RexMissileExplosion = "fx_ssd_exprexmsl01_s2";
	public const string RexLaser = "fx_ssd_mchrexplscan01_l1";
	/// <summary>A wormhole in the sky over a map: the one wormhole each land's own effects list names ("afgh_common_effect" ...), and red as the game's are.</summary>
	public const string Wormhole = "fx_ssd_itmwrm11_m1";
	/// <summary>A wanderer landing from a height (by its name, "zombie jump ground").</summary>
	public const string WandererLanding = "fx_ssd_chrzomjmpgnd01_s2";
	public const string SightLine = "fx_tpp_weplgtlinred01_s0";

	/// <summary>Every effect above: the only names the broadcast plays.</summary>
	static readonly HashSet<string> Known = new( StringComparer.Ordinal )
	{
		WandererHit, WandererDissolve, BomberExplosion, DustBreath, DustStamp, GluttonyBite, GluttonySweep, GatlingFlash,
		MissileLaunch, MissileExplosion, RexMissileExplosion, RexLaser, SightLine, Wormhole, WandererLanding,
	};

	/// <summary>
	/// Lets the broadcast play more names: the player weapons' round bursts (stage S5), named by their models. Called
	/// as the weapons register, on every machine, so each one accepts the same names.
	/// </summary>
	public static void Allow( IEnumerable<string> names )
	{
		lock ( Known )
			foreach ( var name in names )
				if ( !string.IsNullOrEmpty( name ) ) Known.Add( name );
	}

	static bool IsKnown( string name )
	{
		lock ( Known ) return Known.Contains( name );
	}

	/// <summary>The longest a broadcast effect repeats, seconds (a breath, a beam).</summary>
	const float MaxSeconds = 10f;

	/// <summary>The Survive mount, or null when it isn't mounted.</summary>
	public static FoxMount Mount => Sandbox.Mounting.Directory.Get( "mgsurvive" ) as FoxMount;

	/// <summary>The name <see cref="For"/> knows a map's wormholes by.</summary>
	public const string WormholeSet = "ssd_wormhole";

	/// <summary>The effects a creature of this motion set may play, loaded when it spawns so the first one isn't missed.</summary>
	public static IEnumerable<string> For( string set )
	{
		switch ( set )
		{
			case "ssd_wanderer": case "ssd_dasher": case "ssd_shell": case "ssd_mimic": case "ssd_spider": return new[] { WandererHit, WandererDissolve };
			case "ssd_bomber": return new[] { WandererHit, BomberExplosion };
			case "ssd_gekkou": return new[] { GatlingFlash, MissileLaunch, MissileExplosion };
			case "ssd_kaiju": return new[] { DustBreath, DustStamp };
			case "ssd_gluttony": return new[] { GluttonyBite, GluttonySweep, WandererDissolve };
			case "ssd_aerial": return new[] { WandererDissolve };
			case "ssd_rex": return new[] { GatlingFlash, MissileLaunch, RexMissileExplosion, RexLaser };
			case "ssd_shagohod": return new[] { GatlingFlash };
			case WormholeSet: return new[] { Wormhole, WandererLanding };
			case "ssd_sirencamera": return new[] { SightLine, GatlingFlash };
			default: return Array.Empty<string>();
		}
	}

	/// <summary>Starts loading a creature's effects (every machine; nothing on a dedicated server).</summary>
	public static void Preload( string set )
	{
		if ( Application.IsDedicatedServer || !FoxEffectSettings.Enabled ) return;
		var mount = Mount;
		if ( mount is null ) return;
		FoxEffectLibrary.Preload( mount, For( set ) );
	}

	/// <summary>Plays an effect here only (a state every machine has; or the broadcast arriving). Null when it isn't played.</summary>
	public static FoxEffect Play( string name, Vector3 position, Rotation rotation, bool looping = false, GameObject parent = null ) =>
		FoxEffect.Play( Game.ActiveScene, Mount, name, new Transform( position, rotation ), looping, parent );

	/// <summary>
	/// Host: plays an effect on every machine (one unreliable message; each plays it locally: a lost one is a missed
	/// flash). <paramref name="rotation"/>'s forward is the effect's forward (a muzzle's way, a blow's direction). With
	/// <paramref name="seconds"/> above 0 it repeats that long (a breath, a beam); with a <paramref name="parent"/> (a
	/// networked object) it moves with it, and with <paramref name="follow"/> its particles move with it too (a beam
	/// swept by a turning head). Only names of this class are played; null plays nothing.
	/// </summary>
	public static void Broadcast( string name, Vector3 position, Rotation rotation, float seconds = 0f, GameObject parent = null, bool follow = false )
	{
		if ( name is null || !IsKnown( name ) ) return;
		PlayEverywhere( name, position, rotation, seconds, parent, follow );
	}

	/// <summary>The broadcast's receiving end: only the host may send it, and only <see cref="Known"/> effects play.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	public static void PlayEverywhere( string name, Vector3 position, Rotation rotation, float seconds, GameObject parent, bool follow )
	{
		if ( name is null || !IsKnown( name ) || !float.IsFinite( seconds ) ) return;
		seconds = Math.Min( seconds, MaxSeconds );
		var effect = Play( name, position, rotation, seconds > 0f, parent );
		if ( effect is null ) return;
		effect.FollowOrigin = follow;
		if ( seconds > 0f ) effect.StopAfter( seconds );
	}

	/// <summary>
	/// The effect a missile bursts with: REX's own or the Gecko's; null for anything else (the only other one firing
	/// missiles is the Aerial, whose "icicles" are ice, not explosives).
	/// </summary>
	public static string MissileBurst( string shooterSet ) => shooterSet switch
	{
		"ssd_rex" => RexMissileExplosion,
		"ssd_gekkou" => MissileExplosion,
		_ => null,
	};

	/// <summary>The flash a missile leaves the muzzle with: the missile launch flash for machines; null for the Aerial's icicles.</summary>
	public static string MissileFlash( string shooterSet ) => shooterSet == "ssd_aerial" ? null : MissileLaunch;
}
