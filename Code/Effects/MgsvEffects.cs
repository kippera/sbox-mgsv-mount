using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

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
/// The Wwise events an effect names (the grenade's blast, the smoke pop, the UAV's smoke and explosion) are posted here
/// where it plays, from TPP's own banks (<see cref="TppSoundLoader"/>); the flashes, lamp, light and ricochet name none.
/// </summary>
public static class MgsvEffects
{
	[ConVar( "mgsv_effects", Help = "MGSV soldiers and the UAV show the game's own particle effects (1) or none (0)" )]
	public static bool Enabled { get; set; } = true;

	[ConVar( "mgsv_effects_volume", Help = "Volume of the sounds the MGSV soldiers' and the UAV's effects play (0-1)" )]
	public static float Volume { get; set; } = 1f;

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
	public const string RocketTrail = "fx_tpp_rpgsmklin01lop_s0FG";
	public const string RocketBlast = "fx_tpp_wepexprpg01_s2LG";
	public const string StunBlast = "fx_tpp_wepstn01_s3";
	public const string SleepGas = "fx_tpp_wepsmkbmb02_m2MLG";
	public const string MolotovFire = "fx_tpp_firmtv01_s2";

	/// <summary>Every effect above: the only names the broadcast plays.</summary>
	static readonly HashSet<string> Known = new( StringComparer.Ordinal )
	{
		RifleFlash, GrenadeBlast, SmokePop, Ricochet, UavGunFlash, UavLauncherFlash, UavLamp, UavLight, UavBrokenSmoke,
		UavExplosion, UavExplosionSmall, RocketBlast, StunBlast, SleepGas, MolotovFire,
	};

	/// <summary>
	/// Lets the broadcast play these too (the player guns' rounds' blasts, from the weapon data every machine reads the
	/// same way).
	/// </summary>
	public static void AllowBroadcast( IEnumerable<string> names )
	{
		lock ( Known )
			foreach ( var name in names ) if ( !string.IsNullOrEmpty( name ) ) Known.Add( name );
	}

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
		lock ( warming )
			foreach ( var name in names ) if ( !warmed.Contains( name ) ) warming.Add( name );
		Warm( mount );
	}

	/// <summary>Plays an effect here only (a state every machine has; or the broadcast arriving). Null when it isn't played.</summary>
	public static FoxEffect Play( string name, Vector3 position, Rotation rotation, bool looping = false, GameObject parent = null )
	{
		if ( !On || Mount is not { } mount ) return null;
		var effect = FoxEffect.Play( Game.ActiveScene, mount, name, new global::Transform( position, rotation ), looping, parent );
		if ( effect.IsValid() ) PostSounds( mount, name, position );
		return effect;
	}

	// Effect sounds: the events an effect names, posted once where it starts (the runtime posts Survive's itself)

	/// <summary>Most effect sounds playing at once; past it a new one is skipped.</summary>
	const int MaxSounds = 16;

	static readonly List<SoundHandle> playing = new();
	static readonly HashSet<string> warming = new( StringComparer.Ordinal ), warmed = new( StringComparer.Ordinal );

	/// <summary>
	/// Starts decoding the sounds of the preloaded effects whose .vfx and banks are ready (checked on each preload and
	/// play, so a grenade's blast is decoded long before the first grenade; a sound not decoded yet is missed once).
	/// </summary>
	static void Warm( FoxMount mount )
	{
		if ( warming.Count == 0 || TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		lock ( warming )
		{
			foreach ( var name in warming.ToArray() )
			{
				var prepared = FoxEffectLibrary.Get( mount, name, out var problem );
				if ( prepared is null && problem is null ) continue;
				warming.Remove( name );
				warmed.Add( name );
				if ( prepared is null ) continue;
				var events = prepared.Effect.Sounds.Where( s => s.Event is not null ).Select( s => WwiseBank.Fnv1Lower( s.Event ) ).ToList();
				if ( events.Count > 0 ) CreatureSoundLoader.Prepare( mount, bank, events );
			}
		}
	}

	/// <summary>Posts the effect's Wwise events at a point (one-shots; nothing for an effect that names none).</summary>
	static void PostSounds( FoxMount mount, string name, Vector3 position )
	{
		Warm( mount );
		if ( Volume <= 0f || TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		var prepared = FoxEffectLibrary.Get( mount, name, out _ );
		if ( prepared is null || prepared.Effect.Sounds.Count == 0 ) return;
		playing.RemoveAll( h => h is null || !h.IsValid() || !h.IsPlaying );
		var random = new Random( Game.Random.Int( 0, int.MaxValue - 1 ) );
		foreach ( var sound in prepared.Effect.Sounds )
		{
			if ( sound.Event is null ) continue;
			List<WwisePlay> plays;
			try { plays = bank.Player.Resolve( WwiseBank.Fnv1Lower( sound.Event ), null, random ); }
			catch ( Exception ) { continue; }
			foreach ( var play in plays )
			{
				if ( playing.Count >= MaxSounds ) return;
				var file = CreatureSoundLoader.Sound( mount.Ident, CreatureSoundLoader.Clip( mount, bank, play.Wem ) );
				if ( file is null ) continue;
				var handle = Sound.PlayFile( file, Math.Clamp( Volume, 0f, 1f ), 1f );
				if ( handle is null || !handle.IsValid() ) continue;
				handle.Position = position;
				handle.Distance = 150f * Npc.SoldierSettings.Metre;
				handle.MinDistance = 6f * Npc.SoldierSettings.Metre;
				playing.Add( handle );
				if ( FoxEffectSettings.Debug ) Log.Info( $"mgsv effect {name}: {sound.Event} plays wem {play.Wem}" );
			}
		}
	}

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
