using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// The sounds of Survive's player weapons (stage S5), from Survive's own Wwise banks (the creatures' bank,
/// <see cref="CreatureSoundLoader"/>): a swing, a blow landing, a bow drawn, a shot. Events are found by name (the first
/// of a list the banks hold) or by the id the weapon table names; their clips decode in the background, so the first
/// play of one may be silent. Plays here only (<see cref="Play"/>), or from the host on every machine
/// (<see cref="Broadcast"/>: an arrow landing, a round bursting).
/// </summary>
public static class SurviveWeaponSounds
{
	[ConVar( "survive_weapon_volume", Help = "Volume of the MGS Survive player weapons' sounds (0-1)" )]
	public static float Volume { get; set; } = 0.8f;

	/// <summary>How far a weapon is heard, and how near it is at full volume (metres).</summary>
	const float HearingMetres = 45f, FullVolumeMetres = 3f;

	/// <summary>The most weapon sounds playing at once (a full-auto burst stops adding voices past it).</summary>
	const int MaxVoices = 24;

	static readonly List<SoundHandle> playing = new();
	static readonly Dictionary<string, uint> found = new( StringComparer.Ordinal );

	/// <summary>The bank, or null while it loads (asking starts the load) or when Survive isn't mounted.</summary>
	static CreatureSoundLoader.Bank Bank => CreatureSoundLoader.BankFor( Effects.SurviveEffects.Mount );

	/// <summary>The first of <paramref name="names"/> the banks hold (its FNV id), or 0 (also while the banks load).</summary>
	public static uint Find( IEnumerable<string> names )
	{
		if ( names is null || Bank is not { Library: { } library } ) return 0;
		lock ( found )
		{
			foreach ( var name in names )
			{
				if ( name is null ) continue;
				if ( found.TryGetValue( name, out var known ) )
				{
					if ( known != 0 ) return known;
					continue;
				}
				uint id = WwiseBank.Fnv1Lower( name );
				bool held = library.HasEvent( id );
				found[name] = held ? id : 0u;
				if ( held ) return id;
			}
		}
		return 0;
	}

	/// <summary>Starts decoding these events' clips, so they're ready when played; false while the banks load (ask again).</summary>
	public static bool Prepare( IEnumerable<uint> events )
	{
		var mount = Effects.SurviveEffects.Mount;
		if ( Application.IsDedicatedServer || Bank is not { Library: not null } bank ) return false;
		CreatureSoundLoader.Prepare( mount, bank, events.Where( e => e != 0 && bank.Library.HasEvent( e ) ) );
		return true;
	}

	/// <summary>Plays event <paramref name="id"/> here at <paramref name="position"/> (following <paramref name="follow"/> when given).</summary>
	public static void Play( uint id, Vector3 position, float volume = 1f, GameObject follow = null )
	{
		if ( id == 0 || Application.IsDedicatedServer || Volume <= 0f ) return;
		var mount = Effects.SurviveEffects.Mount;
		if ( mount is null || Bank is not { Library: { } library } bank || !library.HasEvent( id ) ) return;
		List<WwisePlay> plays;
		try { plays = bank.Player.Resolve( id, null, new Random( Game.Random.Int( 0, int.MaxValue - 1 ) ) ); }
		catch ( Exception ) { return; }
		playing.RemoveAll( h => h is null || !h.IsValid() || !h.IsPlaying );
		foreach ( var play in plays )
		{
			if ( playing.Count >= MaxVoices ) break;
			var file = CreatureSoundLoader.Sound( mount.Ident, CreatureSoundLoader.Clip( mount, bank, play.Wem ) );
			if ( file is null ) continue;
			var handle = Sound.PlayFile( file, Math.Clamp( Volume * volume, 0f, 1f ), 1f );
			if ( handle is null || !handle.IsValid() ) continue;
			handle.Position = position;
			if ( follow.IsValid() )
			{
				handle.Parent = follow;
				handle.FollowParent = true;
				handle.LocalTransform = global::Transform.Zero;
			}
			handle.Distance = HearingMetres * SoldierSettings.Metre;
			handle.MinDistance = FullVolumeMetres * SoldierSettings.Metre;
			playing.Add( handle );
		}
	}

	/// <summary>Host: plays event <paramref name="id"/> at <paramref name="position"/> on every machine (one unreliable message).</summary>
	public static void Broadcast( uint id, Vector3 position, float volume = 1f )
	{
		if ( id == 0 ) return;
		PlayEverywhere( id, position, volume );
	}

	/// <summary>The broadcast's receiving end: only the host may send it.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	public static void PlayEverywhere( uint id, Vector3 position, float volume )
	{
		if ( !float.IsFinite( volume ) ) return;
		Play( id, position, Math.Clamp( volume, 0f, 1f ) );
	}
}
