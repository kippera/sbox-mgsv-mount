using FoxEngine.Mounts;

namespace FoxEngine.Effects;

/// <summary>
/// The Phantom Pain's own effects on the MGSV soldiers and the enemy UAV (stage 3e), played by the .vfx runtime
/// (<see cref="FoxEffect"/>) from the TPP mount, as <see cref="SurviveEffects"/> plays Survive's. A moment the host decides
/// (a round fired, a grenade going off, the UAV blowing up) is broadcast once with where it happened and every machine
/// but a dedicated server plays it locally; a state every machine has (the UAV's lamp, its smoke as it falls) drives its
/// effect on each machine directly. No effect object is ever networked. GZ soldiers use these too when TPP is mounted.
/// Which effect is which comes from the game's .parts EffectDescriptions (tools/verify.sh UAV=1 UAV_FX=/parts/):
/// <list type="bullet">
/// <item>the soldiers' rifles all name the generic flash <see cref="RifleFlash"/> (asr/aw parts, "MuzzleFlash");</item>
/// <item>the hand grenade (tr01) goes off with <see cref="GrenadeBlast"/>, the smoke grenade (tr00) pops with
/// <see cref="SmokePop"/>;</item>
/// <item>the UAV's (uav0_main0_def_v00.parts): its two muzzles, Lamp and Light on the camera, BrokenSmoke, and the
/// explosions (BreakExplosion's "Mch" variation isn't supported by the runtime: the base effect plays), and the
/// Ricochet off iron, which the soldiers' and the UAV's own rounds show on metal.</item>
/// </list>
/// The sounds these effects name post only for Survive's banks so far: TPP's play silently.
/// </summary>
public static class MgsvEffects
{
	[ConVar( "mgsv_effects", Help = "MGSV soldiers and the UAV show the game's own particle effects (1) or none (0)" )]
	public static bool Enabled { get; set; } = true;

	public const string RifleFlash = "fx_tpp_mzf00_s0";
	public const string GrenadeBlast = "fx_tpp_wepgreexp01_s2LG";
	public const string SmokePop = "fx_tpp_wepsmkbmb01_m2MLG";
	public const string Ricochet = "fx_tpp_rctirn01L_s0LG";
	public const string UavGunFlash = "fx_tpp_mzfasr10m_s0FG";
	public const string UavLauncherFlash = "fx_tpp_mzfgrl01_s0LG";
	public const string UavLamp = "fx_tpp_mchctvflrchf01_s0";
	public const string UavLight = "fx_tpp_gunlgt02_s5MG";
	public const string UavBrokenSmoke = "fx_tpp_smkmchbrk01_m1LG";
	public const string UavExplosion = "fx_tpp_expgrnd01_s2LG";
	public const string UavExplosionSmall = "fx_tpp_expuav01_s2";

	/// <summary>Every effect above: the only names the broadcast plays.</summary>
	static readonly HashSet<string> Known = new( StringComparer.Ordinal )
	{
		RifleFlash, GrenadeBlast, SmokePop, Ricochet, UavGunFlash, UavLauncherFlash, UavLamp, UavLight, UavBrokenSmoke,
		UavExplosion, UavExplosionSmall,
	};

	/// <summary>What a soldier may play.</summary>
	public static readonly string[] Soldier = { RifleFlash, GrenadeBlast, Ricochet };

	/// <summary>What the UAV may play.</summary>
	public static readonly string[] Uav = { UavGunFlash, UavLauncherFlash, UavLamp, UavLight, UavBrokenSmoke, UavExplosion, UavExplosionSmall, Ricochet, SmokePop };

	/// <summary>The TPP mount, or null when it isn't mounted.</summary>
	public static FoxMount Mount => Sandbox.Mounting.Directory.Get( "mgsvtpp" ) as FoxMount;

	static bool On => Enabled && FoxEffectSettings.Enabled && !Application.IsDedicatedServer;

	/// <summary>Starts loading effects so the first one isn't missed (every machine; nothing on a dedicated server).</summary>
	public static void Preload( IEnumerable<string> names )
	{
		if ( !On || Mount is not { } mount ) return;
		FoxEffectLibrary.Preload( mount, names );
	}

	/// <summary>Plays an effect here only (a state every machine has; or the broadcast arriving). Null when it isn't played.</summary>
	public static FoxEffect Play( string name, Vector3 position, Rotation rotation, bool looping = false, GameObject parent = null ) =>
		On ? FoxEffect.Play( Game.ActiveScene, Mount, name, new global::Transform( position, rotation ), looping, parent ) : null;

	/// <summary>
	/// Host: plays an effect on every machine (one unreliable message; a lost one is a missed flash).
	/// <paramref name="rotation"/>'s forward is the effect's forward (a muzzle's way). Only names of this class play.
	/// </summary>
	public static void Broadcast( string name, Vector3 position, Rotation rotation )
	{
		if ( name is null || !Known.Contains( name ) || !Enabled ) return;
		PlayEverywhere( name, position, rotation );
	}

	/// <summary>The broadcast's receiving end: only the host may send it, and only <see cref="Known"/> effects play.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	public static void PlayEverywhere( string name, Vector3 position, Rotation rotation )
	{
		if ( name is null || !Known.Contains( name ) ) return;
		Play( name, position, rotation );
	}

	/// <summary>Host: the iron ricochet where a soldier's or the UAV's round hit metal (a hitbox or a surface).</summary>
	public static void RicochetIfMetal( SceneTraceResult trace )
	{
		if ( !trace.Hit ) return;
		bool metal = trace.Hitbox?.Tags is { } tags && ( tags.Has( "armour" ) || tags.Has( "helmet" ) || tags.Has( "uav" ) )
			|| ( trace.Surface?.ResourceName?.Contains( "metal", StringComparison.OrdinalIgnoreCase ) ?? false );
		if ( metal ) Broadcast( Ricochet, trace.HitPosition, Rotation.LookAt( trace.Normal ) );
	}
}
