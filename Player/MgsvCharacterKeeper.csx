//
// The host's record of who chose which character, so a choice made while dead applies on respawn and every respawn
// keeps it, as the game would. It lives on a hidden object of the host's own that no client is sent, but that goes
// with the game when the host leaves (a host handoff carries the host's NetworkMode.Never objects, not NotNetworked ones).
//

/// <summary>On the host: who chose which body, by connection, put back on their player whenever it isn't on.</summary>
public sealed class MgsvCharacterKeeper : Component
{
	// By Steam account (a connection's id changes when they reconnect), else by connection
	readonly Dictionary<string, string> choices = new Dictionary<string, string>();

	/// <summary>The choices as saved in a host handoff: a "key\tbody path" line each. Kept in step with the dictionary.</summary>
	[Property] public string Saved { get; set; }

	// The Saved text the dictionary was last read from (or written to)
	string loaded;

	static string KeyOf( Connection who )
	{
		string steam = who.SteamId.ToString();
		return string.IsNullOrEmpty( steam ) || steam == "0" ? who.Id.ToString() : steam;
	}

	/// <summary>The scene's keeper, made the first time it is needed.</summary>
	public static MgsvCharacterKeeper For( Scene scene )
	{
		// The first by id, should there be two (one made here before a handoff brought the last host's)
		MgsvCharacterKeeper first = null;
		foreach ( var existing in scene.GetAllComponents<MgsvCharacterKeeper>() )
			if ( existing.IsValid() && !existing.GameObject.IsDestroyed && ( first == null || existing.Before( first ) ) ) first = existing;
		if ( first != null ) return first;
		var go = scene.CreateObject( true );
		go.Name = "MGSV characters";
		// Never networked, so no client gets it; but not NotNetworked, so a host handoff takes it to the next host.
		// Kept across scene changes (a save loaded), as the choices were
		go.Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden | GameObjectFlags.DontDestroyOnLoad;
		go.NetworkMode = NetworkMode.Never;
		return go.AddComponent<MgsvCharacterKeeper>();
	}

	/// <summary>This connection becomes the character with this body (now if alive, else when they respawn).</summary>
	public void Choose( Connection who, string bodyPath )
	{
		if ( who == null || !MgsvCharacter.IsBodyPath( bodyPath ) ) return;
		Load();
		choices[KeyOf( who )] = bodyPath;
		Save();
		var player = PlayerOf( who );
		if ( player.IsValid() && player.Health > 0 ) MgsvCharacter.Put( player, bodyPath );
	}

	/// <summary>This connection is their own Sandbox self again.</summary>
	public void Forget( Connection who )
	{
		if ( who == null ) return;
		Load();
		choices.Remove( KeyOf( who ) );
		Save();
		var player = PlayerOf( who );
		if ( player.IsValid() ) MgsvCharacter.TakeFrom( player );
	}

	/// <summary>
	/// On a new host: a player already wearing a body (seen on their synced MgsvCharacter) keeps it, if the handoff
	/// didn't bring this keeper's record of them. Never overrides a choice already here.
	/// </summary>
	public void Adopt( Connection who, string bodyPath )
	{
		if ( who == null || !MgsvCharacter.IsBodyPath( bodyPath ) ) return;
		Load();
		string key = KeyOf( who );
		if ( choices.ContainsKey( key ) ) return;
		choices[key] = bodyPath;
		Save();
	}

	bool Before( MgsvCharacterKeeper other )
	{
		return string.CompareOrdinal( GameObject.Id.ToString(), other.GameObject.Id.ToString() ) < 0;
	}

	/// <summary>Takes the choices of another keeper that it doesn't have, and removes it.</summary>
	void Absorb( MgsvCharacterKeeper other )
	{
		Load();
		other.Load();
		foreach ( var pair in other.choices )
			if ( !choices.ContainsKey( pair.Key ) ) choices[pair.Key] = pair.Value;
		Save();
		other.GameObject.Destroy();
	}

	void Save()
	{
		string text = "";
		foreach ( var pair in choices ) text = text + pair.Key + "\t" + pair.Value + "\n";
		Saved = text;
		loaded = text;
	}

	/// <summary>Reads the choices from Saved if it changed under us (this keeper was just rebuilt from a handoff).</summary>
	void Load()
	{
		string text = Saved == null ? "" : Saved;
		if ( text == ( loaded == null ? "" : loaded ) ) return;
		loaded = text;
		choices.Clear();
		foreach ( var line in text.Split( '\n' ) )
		{
			int tab = line.IndexOf( '\t' );
			if ( tab <= 0 ) continue;
			string body = line.Substring( tab + 1 );
			if ( MgsvCharacter.IsBodyPath( body ) ) choices[line.Substring( 0, tab )] = body;
		}
	}

	static Player PlayerOf( Connection connection )
	{
		var player = Player.FindForConnection( connection );
		if ( !player.IsValid() && connection == Connection.Local ) player = Player.FindLocalPlayer();
		return player;
	}

	protected override void OnUpdate()
	{
		// Every frame, so a respawned player shows as the Citizen for as little as can be
		if ( !Networking.IsHost ) return;
		// Only one keeper puts bodies on: the first takes the others' choices
		var keeper = For( Scene );
		if ( keeper != this )
		{
			if ( keeper.IsValid() ) keeper.Absorb( this );
			return;
		}
		// Whatever a handoff rebuilt it as: never sent to clients, never saved, and still carried to the next host
		if ( GameObject.NetworkMode != NetworkMode.Never ) GameObject.NetworkMode = NetworkMode.Never;
		var flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden | GameObjectFlags.DontDestroyOnLoad;
		if ( ( GameObject.Flags & flags ) != flags ) GameObject.Flags = GameObject.Flags | flags;
		// A keeper an earlier version made is NotNetworked, which keeps it out of a host handoff
		if ( GameObject.Flags.HasFlag( GameObjectFlags.NotNetworked ) ) GameObject.Flags = GameObject.Flags ^ GameObjectFlags.NotNetworked;
		Load();
		if ( choices.Count == 0 ) return;
		foreach ( var player in Scene.GetAllComponents<Player>() )
		{
			if ( !player.IsValid() || player.GameObject.IsDestroyed || player.Health <= 0 ) continue;
			Connection owner = player.Network.Owner;
			// Offline the player has no owner: it is ours if it is the local player
			if ( owner == null && player == Player.FindLocalPlayer() ) owner = Connection.Local;
			if ( owner == null ) continue;
			string chosen = null;
			if ( !choices.TryGetValue( KeyOf( owner ), out chosen ) ) continue;
			var character = player.GetComponent<MgsvCharacter>();
			if ( !character.IsValid() || character.BodyPath != chosen ) MgsvCharacter.Put( player, chosen );
		}
	}
}
