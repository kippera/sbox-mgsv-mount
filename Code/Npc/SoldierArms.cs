using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// The guns the inspector offers a soldier (<see cref="MgsvSoldier.GunChoice"/>): by side and role, none, or one of
/// these. Listed by id, with the kind of gun as the tooltip: the game's names are read from its files, never typed here.
/// </summary>
public enum SoldierGun
{
	[Title( "Auto (his side and role)" )] Auto,
	[Title( "None" )] None,
	[Description( "Assault rifle" )] Svg76,
	[Description( "Assault rifle" )] Svg67,
	[Description( "Assault rifle" )] AmMrs4,
	[Description( "Assault rifle" )] AmMrs4R,
	[Description( "Assault rifle" )] UnArc,
	[Description( "Submachine gun" )] Sz336,
	[Description( "Submachine gun" )] ZeEv,
	[Description( "Submachine gun" )] Macht37,
	[Description( "Machine gun" )] Lpg61,
	[Description( "Machine gun" )] UnAam,
	[Description( "Machine gun" )] Alm48,
	[Description( "Sniper rifle" )] RenovIckx,
	[Description( "Sniper rifle" )] BambetovSv,
	[Description( "Sniper rifle" )] M2000D,
	[Description( "Sniper rifle" )] AmMrs71,
	[Description( "Shotgun" )] S1000,
	[Description( "Shotgun" )] Kabarga83,
	[Description( "Handgun" )] Burkov,
	[Description( "Handgun" )] AmD114,
	[Description( "Missile" )] Grom11,
	[Description( "Missile" )] FbMrRLauncher,
}

/// <summary>
/// Which gun an MGSV soldier carries (stage 5b), and its fire sound. The Phantom Pain picks a soldier's weapon by his
/// side and his role (TppEnemy.lua's tables, the normal tier): the Soviets in Afghanistan carry Eastern guns, the PF in
/// Africa Western ones, the Skulls and Diamond Dogs their own. His role shows in his body's name ("_rfl" rifleman,
/// "_mcg" machine gunner, "_snp" sniper); every other body (radio men, armour, uniques) carries the side's rifle.
/// The equip ids name the ready-assembled weapons the mount registers (<see cref="WeaponModels.ForEquip"/>), always from
/// TPP's mount, so Ground Zeroes' soldiers are armed too when TPP is mounted.
/// </summary>
public static class SoldierArms
{
	[ConVar( "mgsv_soldier_guns", Help = "MGSV soldiers carry their game's gun in the right hand (1) or nothing (0)" )]
	public static bool Show { get; set; } = true;

	[ConVar( "mgsv_soldier_gun", Help = "The gun newly spawned MGSV soldiers carry: auto (by side and role), none, or an equip id (EQP_WP_East_ar_010)" )]
	public static string Override { get; set; } = "auto";

	[ConVar( "mgsv_soldier_gun_volume", Help = "Volume of MGSV soldiers' gunshots (0-1)" )]
	public static float Volume { get; set; } = 1f;

	/// <summary>The gun's value for an unarmed soldier.</summary>
	public const string None = "none";

	/// <summary>The bone the gun rides on, and CNP_RIGHT_HAND's place on it (every soldier body's .fcnp: 0.08 m along the bone, toward the palm), in s&amp;box space.</summary>
	public const string HandBone = "SKL_023_RHAND";
	public static readonly Vector3 HandOffset = new( 0f, -0.08f * 39.3701f, 0f );

	/// <summary>
	/// How the gun lies in the hand (s&amp;box space, the hand bone's frame): barrel along the hand's -Y (the fingers' way,
	/// Fox -X), top along +X (Fox +Z), left along -Z. Measured from the game's rifle ready pose (enetasr_s_rdy_idl:
	/// the hand's Fox -X points forward, +Z up, -Y to his left; tools/verify.sh MOTION_DUMP prints the axes), since the
	/// game turns the weapon in code rather than by CNP_RIGHT_HAND, which has none.
	/// </summary>
	public static readonly Rotation HandRotation = Rotation.LookAt( new Vector3( 0f, -1f, 0f ), new Vector3( 1f, 0f, 0f ) );

	/// <summary>The weapons a side's riflemen, machine gunners and snipers carry.</summary>
	internal sealed record Kit( string Rifle, string MachineGun, string Sniper, string Smg, string Launcher, string Shield );

	/// <summary>The guns with a light soldiers use (TppEnemy's gunLightWeaponIds).</summary>
	static readonly string[] lit = { "EQP_WP_Com_sg_011", "EQP_WP_Com_sg_020", "EQP_WP_West_ar_010", "EQP_WP_West_ar_020", "EQP_WP_East_ar_010", "EQP_WP_East_ar_030" };

	internal static bool HasLight( string equip ) => Array.IndexOf( lit, equip ) >= 0;

	/// <summary>Everybody's shotgun.</summary>
	internal const string Shotgun = "EQP_WP_Com_sg_011";

	/// <summary>Diamond Dogs' shield is the player's.</summary>
	const string DiamondDogsShield = "EQP_WP_SP_SLD_010";

	static readonly Kit East = new( "EQP_WP_East_ar_010", "EQP_WP_East_mg_010", "EQP_WP_East_sr_011", "EQP_WP_East_sm_010", "EQP_WP_East_ms_010", WeaponCatalog.SovietShield );
	static readonly Kit West = new( "EQP_WP_West_ar_010", "EQP_WP_West_mg_010", "EQP_WP_West_sr_011", "EQP_WP_West_sm_010", "EQP_WP_West_ms_010", WeaponCatalog.PrivateForceShield );
	static readonly Kit Skulls = new( "EQP_WP_West_ar_030", "EQP_WP_West_mg_020", "EQP_WP_West_sr_020", "EQP_WP_West_sm_010", "EQP_WP_West_ms_010", WeaponCatalog.PrivateForceShield );
	static readonly Kit DiamondDogs = new( "EQP_WP_West_ar_040", "EQP_WP_West_mg_020", "EQP_WP_West_sr_020", "EQP_WP_West_sm_010", "EQP_WP_West_ms_010", DiamondDogsShield );

	/// <summary>
	/// The equip id a soldier with this body model carries (host, when he spawns): <see cref="Override"/> when it isn't
	/// "auto", else by side and role.
	/// </summary>
	public static string Pick( string modelPath, bool diamondDogs )
	{
		string chosen = ( Override ?? "" ).Trim();
		if ( chosen.Length > 0 && !chosen.Equals( "auto", StringComparison.OrdinalIgnoreCase ) ) return chosen;
		string body = Body( modelPath );
		var kit = KitOf( modelPath, diamondDogs );
		if ( body.Contains( "_mcg" ) ) return kit.MachineGun;
		if ( body.Contains( "_snp" ) ) return kit.Sniper;
		return kit.Rifle;
	}

	static string Body( string modelPath ) => System.IO.Path.GetFileNameWithoutExtension( modelPath ?? "" ).ToLowerInvariant();

	/// <summary>What his side carries.</summary>
	internal static Kit KitOf( string modelPath, bool diamondDogs )
	{
		string body = Body( modelPath );
		return diamondDogs || body.StartsWith( "dd" ) ? DiamondDogs
			: body.StartsWith( "pf" ) ? West
			: body.StartsWith( "ws" ) ? Skulls
			: East;
	}

	/// <summary>A private force's or XOF's, not the Soviets'.</summary>
	internal static bool IsWestern( string modelPath ) => KitOf( modelPath, false ) != East;

	/// <summary>Whether a body is a plain rifleman's: who may come with a launcher or a shield instead.</summary>
	internal static bool IsRifleman( string modelPath ) => Body( modelPath ).Contains( "_rfl" );

	/// <summary>The handgun he draws when his own gun is gone.</summary>
	internal static string Sidearm( string modelPath, bool diamondDogs ) =>
		Pick( modelPath, diamondDogs ).StartsWith( "EQP_WP_West", StringComparison.Ordinal ) ? "EQP_WP_West_hg_010" : "EQP_WP_East_hg_010";

	/// <summary>The equip id of an inspector choice; null for <see cref="SoldierGun.Auto"/>.</summary>
	public static string EquipOf( SoldierGun gun ) => gun switch
	{
		SoldierGun.Auto => null,
		SoldierGun.None => None,
		SoldierGun.Svg76 => "EQP_WP_East_ar_010",
		SoldierGun.Svg67 => "EQP_WP_East_ar_030",
		SoldierGun.AmMrs4 => "EQP_WP_West_ar_040",
		SoldierGun.AmMrs4R => "EQP_WP_West_ar_010",
		SoldierGun.UnArc => "EQP_WP_West_ar_020",
		SoldierGun.Sz336 => "EQP_WP_East_sm_010",
		SoldierGun.ZeEv => "EQP_WP_West_sm_010",
		SoldierGun.Macht37 => "EQP_WP_West_sm_020",
		SoldierGun.Lpg61 => "EQP_WP_East_mg_010",
		SoldierGun.UnAam => "EQP_WP_West_mg_010",
		SoldierGun.Alm48 => "EQP_WP_West_mg_020",
		SoldierGun.RenovIckx => "EQP_WP_East_sr_011",
		SoldierGun.BambetovSv => "EQP_WP_East_sr_020",
		SoldierGun.M2000D => "EQP_WP_West_sr_011",
		SoldierGun.AmMrs71 => "EQP_WP_West_sr_020",
		SoldierGun.S1000 => "EQP_WP_Com_sg_011",
		SoldierGun.Kabarga83 => "EQP_WP_Com_sg_020",
		SoldierGun.Burkov => "EQP_WP_East_hg_010",
		SoldierGun.AmD114 => "EQP_WP_West_hg_010",
		SoldierGun.Grom11 => "EQP_WP_East_ms_010",
		SoldierGun.FbMrRLauncher => "EQP_WP_West_ms_010",
		_ => null,
	};

	/// <summary>The registered weapon of an equip id (TPP's mount), or null.</summary>
	internal static WeaponModels.Equipped Weapon( string equip ) =>
		string.IsNullOrEmpty( equip ) || equip == None ? null : WeaponModels.ForEquip( Effects.MgsvEffects.Mount?.Ident, equip );

	// Gunshots: the enemy's fire event of the gun's sound root, from TPP's banks

	/// <summary>
	/// Gunshot sounds playing at once, every gun's together. A shot is several layers at once (the crack, the action, a
	/// tail of several seconds: the player's rifle shot is 7): past this the oldest fade out to make room, so a burst's
	/// every shot is heard whole, not only the first one's tail.
	/// </summary>
	const int MaxShots = 32;
	static readonly List<SoundHandle> shots = new();

	/// <summary>Fades out the oldest shot sounds until <paramref name="needed"/> more fit.</summary>
	static void MakeRoom( int needed )
	{
		shots.RemoveAll( h => h is null || !h.IsValid() || !h.IsPlaying );
		needed = Math.Min( needed, MaxShots );
		while ( shots.Count > 0 && shots.Count + needed > MaxShots )
		{
			shots[0].Stop( 0.1f );
			shots.RemoveAt( 0 );
		}
	}
	static readonly Dictionary<string, uint> events = new( StringComparer.Ordinal );

	/// <summary>
	/// The Wwise event of an enemy's shot for a sound root: "sfx_w_e_&lt;root&gt;_m_active" for the rifle family, plain
	/// "_active" for handguns and the like (whichever the bank has); 0 when neither. A suppressed gun's root ends in
	/// "_sup" ("sfx_w_e_ar01_sup_active"); where the banks have no such shot, the plain one.
	/// </summary>
	/// <summary>Whether a sound root is a suppressed gun's ("ar00_sup").</summary>
	internal static bool IsSuppressed( string root ) => root is not null && root.EndsWith( Formats.WeaponTables.SuppressedSound, StringComparison.Ordinal );

	/// <summary>How far a shot carries, metres (a guess: the banks' own distances aren't read).</summary>
	const float ShotCarries = 200f, SuppressedCarries = 60f;

	static uint FireEvent( CreatureSoundLoader.Bank bank, string root, bool player = false )
	{
		lock ( events )
		{
			string key = player ? "p:" + root : root;
			if ( events.TryGetValue( key, out uint known ) ) return known;
			uint id = 0;
			// The player's own shot (sfx_w_p_*, closer and fuller), else the enemy's
			var names = player
				? new[] { $"sfx_w_p_{root}_m_active", $"sfx_w_p_{root}_active", $"sfx_w_e_{root}_m_active", $"sfx_w_e_{root}_active" }
				: new[] { $"sfx_w_e_{root}_m_active", $"sfx_w_e_{root}_active" };
			foreach ( var name in names )
			{
				uint hash = WwiseBank.Fnv1Lower( name );
				if ( bank.Library.HasEvent( hash ) ) { id = hash; break; }
			}
			if ( id == 0 && IsSuppressed( root ) ) id = FireEvent( bank, root[..^Formats.WeaponTables.SuppressedSound.Length], player );
			events[key] = id;
			return id;
		}
	}

	/// <summary>
	/// Starts decoding a gun's shot so the first isn't missed (every machine but a dedicated server); <paramref name="player"/>
	/// for the player's version of it.
	/// </summary>
	public static void Prepare( string root, bool player = false )
	{
		if ( root is null || Application.IsDedicatedServer || Effects.MgsvEffects.Mount is not { } mount ) return;
		if ( TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		uint id = FireEvent( bank, root, player );
		if ( id != 0 ) CreatureSoundLoader.Prepare( mount, bank, new[] { id } );
	}

	/// <summary>Starts decoding these Wwise events' sounds (a gun's reload), so the first play isn't missed.</summary>
	public static void PrepareEvents( IEnumerable<uint> ids )
	{
		if ( ids is null || Application.IsDedicatedServer || Effects.MgsvEffects.Mount is not { } mount ) return;
		if ( TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		var list = ids.Where( id => id != 0 ).Distinct().ToArray();
		if ( list.Length > 0 ) CreatureSoundLoader.Prepare( mount, bank, list );
	}

	/// <summary>
	/// Plays one of the game's Wwise events at a point (this machine only): a sound an animation posts, as Snake's reload
	/// does (the magazine out, in, the slide let go).
	/// </summary>
	public static void PlayEvent( uint id, Vector3 position, float volume = 1f )
	{
		if ( id == 0 || volume <= 0f || Application.IsDedicatedServer || Effects.MgsvEffects.Mount is not { } mount ) return;
		if ( TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		List<WwisePlay> plays;
		try { plays = bank.Player.Resolve( id, null, new Random( Game.Random.Int( 0, int.MaxValue - 1 ) ) ); }
		catch ( Exception ) { return; }
		var envelopes = WwiseActions.Of( bank.Library, id );
		MakeRoom( plays.Count );
		foreach ( var play in plays )
		{
			if ( shots.Count >= MaxShots ) return;
			var file = CreatureSoundLoader.Sound( mount.Ident, CreatureSoundLoader.Clip( mount, bank, play.Wem ) );
			if ( file is null ) continue;
			// Shaped as the event's other actions shape it: a late start, its volume and pitch ramps, its stop
			MgsvSoundEnvelopes.Post( () =>
			{
				var handle = Sound.PlayFile( file, Math.Clamp( volume, 0f, 1f ), 1f );
				if ( handle is null || !handle.IsValid() ) return null;
				handle.Position = position;
				handle.Distance = 20f * SoldierSettings.Metre;
				handle.MinDistance = 1f * SoldierSettings.Metre;
				return handle;
			}, envelopes.TryGetValue( play.Sound, out var envelope ) ? envelope : null, Math.Clamp( volume, 0f, 1f ), shots.Add );
		}
	}

	/// <summary>
	/// Plays a shot of the gun with this sound root at a point (this machine only); <paramref name="player"/> plays the
	/// player's version, at <paramref name="volume"/>.
	/// </summary>
	public static void PlayShot( string root, Vector3 position, bool player = false, float volume = -1f )
	{
		if ( volume < 0f ) volume = Volume;
		if ( root is null || volume <= 0f || Application.IsDedicatedServer || Effects.MgsvEffects.Mount is not { } mount ) return;
		if ( TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		uint id = FireEvent( bank, root, player );
		if ( id == 0 ) return;
		List<WwisePlay> plays;
		try { plays = bank.Player.Resolve( id, null, new Random( Game.Random.Int( 0, int.MaxValue - 1 ) ) ); }
		catch ( Exception ) { return; }
		var envelopes = WwiseActions.Of( bank.Library, id );
		MakeRoom( plays.Count );
		foreach ( var play in plays )
		{
			if ( shots.Count >= MaxShots ) return;
			var file = CreatureSoundLoader.Sound( mount.Ident, CreatureSoundLoader.Clip( mount, bank, play.Wem ) );
			if ( file is null ) continue;
			// Shaped as the event's other actions shape it: a late start, its volume and pitch ramps, its stop
			MgsvSoundEnvelopes.Post( () =>
			{
				var handle = Sound.PlayFile( file, Math.Clamp( volume, 0f, 1f ), 1f );
				if ( handle is null || !handle.IsValid() ) return null;
				handle.Position = position;
				handle.Distance = ( IsSuppressed( root ) ? SuppressedCarries : ShotCarries ) * SoldierSettings.Metre;
				handle.MinDistance = ( IsSuppressed( root ) ? 3f : 8f ) * SoldierSettings.Metre;
				return handle;
			}, envelopes.TryGetValue( play.Sound, out var envelope ) ? envelope : null, Math.Clamp( volume, 0f, 1f ), shots.Add );
		}
	}
}
