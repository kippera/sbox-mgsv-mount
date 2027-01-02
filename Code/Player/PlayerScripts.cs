using System.IO.Compression;
using System.Text;

namespace FoxEngine.Player;

/// <summary>
/// Gives Sandbox the scripts that let you play as an MGSV character (Player/*.csx, packed into the assembly at build
/// time). They are scripts rather than part of this assembly because they use Sandbox's own types (its Player, inventory
/// and HUD), which a mount can't. Loaded once a game, on the host, which sends them to whoever joins. As the scene is made
/// if the mount is ready by then, else as soon as it is.
/// </summary>
internal sealed class PlayerScripts : GameObjectSystem<PlayerScripts>
{
	/// <summary>The component the spawn menu's entry carries (Player/MgsvCharacterSpawn.csx).</summary>
	internal const string Entry = "MgsvCharacterSpawn";

	const string FileName = "mgsv_player.csx";

	// The game's scripting they were given to (or refused by): a new game has a new one
	static ScriptSystem given;
	// How often that one threw: each try costs a compile, so not for ever
	static ScriptSystem threw;
	static int throws;

	RealTimeUntil nextLook;
	bool settled;

	public PlayerScripts( Scene scene ) : base( scene )
	{
		if ( scene.IsEditor ) return;
		settled = Ensure();
		Listen( Stage.StartUpdate, -1000, Look, "MGSV player scripts" );
	}

	void Look()
	{
		if ( settled || Scene.IsEditor || nextLook > 0 ) return;
		nextLook = 1f;
		settled = Ensure();
	}

	/// <summary>Loads them if they can be and aren't yet. False: not yet, ask again later.</summary>
	internal static bool Ensure()
	{
		try
		{
			if ( !Game.IsPlaying ) return false;
			var scripting = Game.Scripting;
			if ( scripting is null ) return false;
			if ( given == scripting ) return true;
			if ( TypeLibrary.GetType( Entry ) is not null )
			{
				// The host's, or the separate MGSV Player addon they came from: two copies can't be loaded together
				if ( !Networking.IsActive || Networking.IsHost )
					Log.Warning( "Fox Engine mount: an MGSV Player addon is loaded, so its characters are used instead of the mount's own. They come with the mount now: remove the addon to get updates" );
				given = scripting;
				return true;
			}
			// Another game than Sandbox hasn't the player they are for
			if ( TypeLibrary.GetType( "PlayerInventory" ) is null ) return true;
			// Somebody else's game: the scripts are theirs to send (it may become ours, if they leave)
			if ( Networking.IsActive && !Networking.IsHost ) return false;
			if ( !Mounted( "mgsvtpp" ) && !Mounted( "mgsvgz" ) ) return false;

			var timer = System.Diagnostics.Stopwatch.StartNew();
			var script = new PlayerScript( EmbeddedScripts.Packed.Select( x => (x.Key, Unpack( x.Value )) ) );
			given = scripting;
			var result = scripting.LoadFile( FileName, script.Source );
			if ( result.Success )
			{
				Log.Info( $"Fox Engine mount: MGSV characters ready to play as in {timer.ElapsedMilliseconds} ms" );
				return true;
			}
			Log.Warning( "Fox Engine mount: the MGSV character scripts didn't load, so you can't play as one (is s&box newer than the mount?)" );
			foreach ( var problem in result.Diagnostics.Take( 8 ) )
				Log.Warning( $"Fox Engine mount: {( problem.FilePath == FileName ? script.Where( problem.Line ) : problem.FilePath )}: {problem.Message}" );
			return true;
		}
		catch ( Exception e )
		{
			// Joining a game, scripts are refused before the network says we aren't the host: worth a few more tries
			if ( threw != Game.Scripting ) ( threw, throws ) = ( Game.Scripting, 0 );
			if ( ++throws == 1 ) Log.Info( $"Fox Engine mount: MGSV character scripts not loaded yet ({e.Message})" );
			if ( throws >= 5 )
			{
				Log.Warning( $"Fox Engine mount: the MGSV character scripts can't be loaded, so you can't play as one ({e.Message})" );
				return true;
			}
			given = null;
			return false;
		}
	}

	static bool Mounted( string ident ) => Sandbox.Mounting.Directory.Get( ident )?.IsMounted == true;

	static string Unpack( string packed )
	{
		using var source = new MemoryStream( Convert.FromBase64String( packed ) );
		using var inflate = new DeflateStream( source, CompressionMode.Decompress );
		using var output = new MemoryStream();
		inflate.CopyTo( output );
		return Encoding.UTF8.GetString( output.ToArray() );
	}
}
