namespace FoxEngine.Npc;

/// <summary>
/// The scene's MGSV squads (host only): forms them as soldiers reach evasion or alert, ticks each a few times a second
/// (the leader's thinking, <see cref="SoldierSquad.Think"/>), and keeps what squads share across the scene: the fire
/// tokens (<see cref="SquadFire"/>), the cover spots taken, and the side-wide radio-call cooldown.
/// </summary>
internal sealed class SquadSystem : GameObjectSystem<SquadSystem>
{
	internal readonly List<SoldierSquad> Squads = new();
	internal readonly Dictionary<MgsvSoldier, Vector3> CoverClaims = new();
	internal readonly Dictionary<GameObject, List<SquadFire.Lease>> Tokens = new();
	internal readonly Dictionary<MgsvSoldier, float> TokenBan = new();
	internal readonly Dictionary<GameObject, float> TokenWaiting = new();
	internal readonly Dictionary<string, float> RadioCalls = new();

	/// <summary>Cover searches allowed this frame (a couple per frame across the scene).</summary>
	internal int CoverBudget;

	int nextId = 1;
	TimeUntil nextTick;

	public SquadSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 0, Tick, "MGSV squads" );
	}

	internal static SquadSystem For( Scene scene ) => scene?.GetSystem<SquadSystem>();

	void Tick()
	{
		CoverBudget = 2;
		if ( !Networking.IsHost || nextTick > 0 ) return;
		nextTick = 0.25f;
		foreach ( var squad in Squads.ToArray() ) squad.Think();
		Squads.RemoveAll( s => s.Members.Count == 0 );
		foreach ( var gone in CoverClaims.Keys.Where( s => !s.IsValid() ).ToList() ) CoverClaims.Remove( gone );
		foreach ( var gone in TokenBan.Keys.Where( s => !s.IsValid() ).ToList() ) TokenBan.Remove( gone );
		foreach ( var gone in Tokens.Where( t => !t.Key.IsValid() || t.Value.Count == 0 ).Select( t => t.Key ).ToList() ) Tokens.Remove( gone );
		foreach ( var gone in TokenWaiting.Keys.Where( k => !k.IsValid() ).ToList() ) TokenWaiting.Remove( gone );
	}

	/// <summary>
	/// Puts <paramref name="soldier"/> in a squad if he has none: the nearest of his side within
	/// <see cref="SoldierSettings.SquadRange"/> with room, or a new one of his own.
	/// </summary>
	internal static void Enlist( MgsvSoldier soldier )
	{
		if ( !SoldierSettings.Squads || soldier.Squad is not null || soldier.Health <= 0 || For( soldier.Scene ) is not { } system ) return;
		float range = SoldierSettings.SquadRange * SoldierSettings.Metre;
		SoldierSquad best = null;
		float bestDistance = float.MaxValue;
		foreach ( var squad in system.Squads )
		{
			if ( squad.Faction != soldier.Faction || squad.Members.Count >= Math.Max( 1, SoldierSettings.SquadSize ) ) continue;
			foreach ( var member in squad.Members )
			{
				if ( !member.IsValid() ) continue;
				float distance = member.WorldPosition.Distance( soldier.WorldPosition );
				if ( distance < range && distance < bestDistance ) { best = squad; bestDistance = distance; }
			}
		}
		if ( best is null )
		{
			best = new SoldierSquad( system, system.nextId++, soldier.Faction );
			system.Squads.Add( best );
		}
		best.Add( soldier );
	}

	internal static void ReleaseClaim( MgsvSoldier soldier ) => For( soldier.Scene )?.CoverClaims.Remove( soldier );

	internal static void Claim( MgsvSoldier soldier, Vector3 spot )
	{
		if ( For( soldier.Scene ) is { } system ) system.CoverClaims[soldier] = spot;
	}

	/// <summary>True when another soldier has taken a spot within 1.5 m of <paramref name="spot"/>.</summary>
	internal static bool Claimed( MgsvSoldier soldier, Vector3 spot )
	{
		if ( For( soldier.Scene ) is not { } system ) return false;
		foreach ( var (other, claimed) in system.CoverClaims )
			if ( other != soldier && other.IsValid() && claimed.Distance( spot ) < 1.5f * SoldierSettings.Metre ) return true;
		return false;
	}

	internal static IEnumerable<Vector3> Claims( Scene scene ) => For( scene )?.CoverClaims.Values ?? Enumerable.Empty<Vector3>();

	/// <summary>Takes one cover search from this frame's budget.</summary>
	internal static bool TakeCoverBudget( Scene scene )
	{
		if ( For( scene ) is not { } system || system.CoverBudget <= 0 ) return false;
		system.CoverBudget--;
		return true;
	}
}
