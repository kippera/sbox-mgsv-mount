using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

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
	sealed record Kit( string Rifle, string MachineGun, string Sniper );

	static readonly Kit East = new( "EQP_WP_East_ar_010", "EQP_WP_East_mg_010", "EQP_WP_East_sr_011" );
	static readonly Kit West = new( "EQP_WP_West_ar_010", "EQP_WP_West_mg_010", "EQP_WP_West_sr_011" );
	static readonly Kit Skulls = new( "EQP_WP_West_ar_030", "EQP_WP_West_mg_020", "EQP_WP_West_sr_020" );
	static readonly Kit DiamondDogs = new( "EQP_WP_West_ar_040", "EQP_WP_West_mg_020", "EQP_WP_West_sr_020" );

	/// <summary>
	/// The equip id a soldier with this body model carries (host, when he spawns): <see cref="Override"/> when it isn't
	/// "auto", else by side and role.
	/// </summary>
	public static string Pick( string modelPath, bool diamondDogs )
	{
		string chosen = ( Override ?? "" ).Trim();
		if ( chosen.Length > 0 && !chosen.Equals( "auto", StringComparison.OrdinalIgnoreCase ) ) return chosen;
		string body = System.IO.Path.GetFileNameWithoutExtension( modelPath ?? "" ).ToLowerInvariant();
		var kit = diamondDogs || body.StartsWith( "dd" ) ? DiamondDogs
			: body.StartsWith( "pf" ) ? West
			: body.StartsWith( "ws" ) ? Skulls
			: East;
		if ( body.Contains( "_mcg" ) ) return kit.MachineGun;
		if ( body.Contains( "_snp" ) ) return kit.Sniper;
		return kit.Rifle;
	}

	/// <summary>The registered weapon of an equip id (TPP's mount), or null.</summary>
	internal static WeaponModels.Equipped Weapon( string equip ) =>
		string.IsNullOrEmpty( equip ) || equip == None ? null : WeaponModels.ForEquip( Effects.MgsvEffects.Mount?.Ident, equip );

	// Gunshots: the enemy's fire event of the gun's sound root, from TPP's banks

	const int MaxShots = 12;
	static readonly List<SoundHandle> shots = new();
	static readonly Dictionary<string, uint> events = new( StringComparer.Ordinal );

	/// <summary>
	/// The Wwise event of an enemy's shot for a sound root: "sfx_w_e_&lt;root&gt;_m_active" for the rifle family, plain
	/// "_active" for handguns and the like (whichever the bank has); 0 when neither.
	/// </summary>
	static uint FireEvent( CreatureSoundLoader.Bank bank, string root )
	{
		lock ( events )
		{
			if ( events.TryGetValue( root, out uint known ) ) return known;
			uint id = 0;
			foreach ( var name in new[] { $"sfx_w_e_{root}_m_active", $"sfx_w_e_{root}_active" } )
			{
				uint hash = WwiseBank.Fnv1Lower( name );
				if ( bank.Library.HasEvent( hash ) ) { id = hash; break; }
			}
			events[root] = id;
			return id;
		}
	}

	/// <summary>Starts decoding a gun's shot so the first isn't missed (every machine but a dedicated server).</summary>
	public static void Prepare( string root )
	{
		if ( root is null || Application.IsDedicatedServer || Effects.MgsvEffects.Mount is not { } mount ) return;
		if ( TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		uint id = FireEvent( bank, root );
		if ( id != 0 ) CreatureSoundLoader.Prepare( mount, bank, new[] { id } );
	}

	/// <summary>Plays a shot of the gun with this sound root at a point (this machine only).</summary>
	public static void PlayShot( string root, Vector3 position )
	{
		if ( root is null || Volume <= 0f || Application.IsDedicatedServer || Effects.MgsvEffects.Mount is not { } mount ) return;
		if ( TppSoundLoader.BankFor( mount ) is not { } bank ) return;
		uint id = FireEvent( bank, root );
		if ( id == 0 ) return;
		List<WwisePlay> plays;
		try { plays = bank.Player.Resolve( id, null, new Random( Game.Random.Int( 0, int.MaxValue - 1 ) ) ); }
		catch ( Exception ) { return; }
		shots.RemoveAll( h => h is null || !h.IsValid() || !h.IsPlaying );
		foreach ( var play in plays )
		{
			if ( shots.Count >= MaxShots ) return;
			var file = CreatureSoundLoader.Sound( mount.Ident, CreatureSoundLoader.Clip( mount, bank, play.Wem ) );
			if ( file is null ) continue;
			var handle = Sound.PlayFile( file, Math.Clamp( Volume, 0f, 1f ), 1f );
			if ( handle is null || !handle.IsValid() ) continue;
			handle.Position = position;
			handle.Distance = 200f * SoldierSettings.Metre;
			handle.MinDistance = 8f * SoldierSettings.Metre;
			shots.Add( handle );
		}
	}
}
