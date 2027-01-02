namespace FoxEngine.Npc;

/// <summary>A soldier who is dead, knocked out or held up, for his comrades to find.</summary>
internal sealed class Casualty
{
	/// <summary>Him, while he lives; or what he left.</summary>
	public MgsvSoldier Soldier;
	public GameObject Body;
	Rigidbody trunk;

	public string Side;

	/// <summary>His comrades know of him already: nobody comes to look.</summary>
	public bool Known;

	/// <summary>His comrade has got to him (and found him held up, not knocked out): that is reported even if he is up again first.</summary>
	public bool Reached, WasHeld;

	/// <summary>Who is seeing to him, how often he set out to, and when somebody may try again.</summary>
	public MgsvSoldier Handler;
	public int Tries;
	public float NotBefore;

	public bool Dead => Soldier is null;
	public bool Valid => Dead ? Body.IsValid() : Soldier.IsValid() && Soldier.Health > 0 && ( Soldier.KnockedOut || Soldier.HeldUp );
	public GameObject Object => Dead ? Body : Soldier.GameObject;
	public bool Busy => Handler.IsValid() && Handler.Health > 0 && !Handler.KnockedOut && !Handler.HeldUp && Handler.Casualty == this;

	/// <summary>Where he is now: a body can be dragged off and hidden.</summary>
	public Vector3 Position
	{
		get
		{
			if ( !Dead ) return Soldier.WorldPosition;
			if ( !trunk.IsValid() ) trunk = Body.GetComponentsInChildren<Rigidbody>().FirstOrDefault( b => b.IsValid() );
			return trunk.IsValid() ? trunk.WorldPosition : Body.WorldPosition;
		}
	}
}

/// <summary>The scene's fallen soldiers (host): bodies as they are left, the knocked out and the held up while they are so.</summary>
internal sealed class SoldierCasualties : GameObjectSystem<SoldierCasualties>
{
	internal readonly List<Casualty> All = new();
	TimeUntil nextTick;

	public SoldierCasualties( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 2, Tick, "MGSV soldiers down" );
	}

	internal static SoldierCasualties For( Scene scene ) => scene?.GetSystem<SoldierCasualties>();

	internal static void Fell( MgsvSoldier soldier, GameObject body, bool known )
	{
		if ( body.IsValid() ) For( soldier.Scene )?.All.Add( new Casualty { Body = body, Side = soldier.Faction, Known = known } );
	}

	void Tick()
	{
		if ( Scene.IsEditor || !Networking.IsHost || nextTick > 0 ) return;
		nextTick = 0.25f;
		All.RemoveAll( c => !c.Valid );
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
			if ( soldier.Health > 0 && ( soldier.KnockedOut || soldier.HeldUp ) && !soldier.IsSeated && !All.Any( c => c.Soldier == soldier ) )
				All.Add( new Casualty { Soldier = soldier, Side = soldier.Faction } );
	}
}
