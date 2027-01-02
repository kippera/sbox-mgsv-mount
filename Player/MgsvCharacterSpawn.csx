//
// What the "MGSV Character" spawn-menu entry spawns: nothing you see. On the machine of whoever spawned it, it opens
// the character chooser, and the chooser's choice goes to the host through it (it is the networked object the player
// asked for, so its RPCs reach the host). The host removes it once the chooser is closed.
//

/// <summary>
/// On the spawn menu's entity (the mount's Code/Resource/PlayerPrefab.cs): opens <see cref="MgsvChooser"/> for the player who spawned it,
/// whom Sandbox's spawner marks with an <see cref="Ownable"/>, and carries their choice to the host.
/// </summary>
public sealed class MgsvCharacterSpawn : Component
{
	// The host takes it away if nobody closes the chooser (they left, or it never opened)
	const float Lifetime = 600f;

	TimeSince sinceStart;
	bool opened;

	protected override void OnStart()
	{
		sinceStart = 0;
	}

	protected override void OnUpdate()
	{
		if ( !opened )
		{
			var ownable = GetComponent<Ownable>();
			Connection owner = ownable != null ? ownable.Owner : null;
			if ( owner != null )
			{
				opened = true;
				if ( owner == Connection.Local ) MgsvChooser.Open( GameObject );
			}
			// Placed some other way (in the editor, or by a tool): whoever is playing here gets the chooser. One with an
			// owner who has left opens for nobody
			else if ( ownable == null && sinceStart > 0.5f && Networking.IsHost )
			{
				opened = true;
				MgsvChooser.Open( GameObject );
			}
		}
		if ( Networking.IsHost && sinceStart > Lifetime ) GameObject.Destroy();
	}

	/// <summary>Asks the host to make whoever calls this the character with this body.</summary>
	[Rpc.Host]
	public void RequestBecome( string bodyPath )
	{
		if ( !Networking.IsHost || !MayUse( Caller() ) ) return;
		MgsvCharacterKeeper.For( Scene ).Choose( Caller(), bodyPath );
	}

	/// <summary>Asks the host to make whoever calls this their own Sandbox self again.</summary>
	[Rpc.Host]
	public void RequestNormal()
	{
		if ( !Networking.IsHost || !MayUse( Caller() ) ) return;
		MgsvCharacterKeeper.For( Scene ).Forget( Caller() );
	}

	/// <summary>The chooser is closed: the host takes this away.</summary>
	[Rpc.Host]
	public void Finished()
	{
		if ( Networking.IsHost && MayUse( Caller() ) ) GameObject.Destroy();
	}

	/// <summary>Only whoever spawned it uses it (the host too, for one placed without an owner).</summary>
	bool MayUse( Connection caller )
	{
		if ( caller == null ) return false;
		var ownable = GetComponent<Ownable>();
		Connection owner = ownable != null ? ownable.Owner : null;
		if ( owner != null ) return caller == owner;
		return caller == Connection.Local;
	}

	// Inside an RPC, Rpc.Caller is the sender (Connection.Local when the call ran here, as offline)
	static Connection Caller()
	{
		Connection caller = Rpc.Caller;
		return caller != null ? caller : Connection.Local;
	}
}
