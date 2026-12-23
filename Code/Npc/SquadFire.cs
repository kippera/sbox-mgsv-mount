using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Fire discipline (stage 3c): no more than <see cref="SoldierSettings.FireTokens"/> soldiers fire at one target at a
/// time (scene-wide, whatever their squad), each for a turn of <see cref="SoldierSettings.FireHold"/> seconds that he
/// keeps while nobody waits; and nobody fires with a friend in the line of fire.
/// </summary>
internal static class SquadFire
{
	internal sealed class Lease
	{
		public MgsvSoldier Holder;
		public float Until;
	}

	static GameObject Key( GameObject target ) => target.IsValid() ? target.Root : null;

	/// <summary>A turn to fire at <paramref name="target"/>: true if he has one (kept or new).</summary>
	internal static bool TryTakeToken( MgsvSoldier soldier, GameObject target )
	{
		if ( Key( target ) is not { } key || SquadSystem.For( soldier.Scene ) is not { } system ) return true;
		float now = Time.Now;
		if ( !system.Tokens.TryGetValue( key, out var leases ) ) system.Tokens[key] = leases = new List<Lease>();
		leases.RemoveAll( l => !l.Holder.IsValid() || l.Holder.Health <= 0 || l.Until + 1f < now );
		bool someoneWaits = system.TokenWaiting.TryGetValue( key, out float waited ) && now - waited < 0.5f;

		foreach ( var lease in leases )
		{
			if ( lease.Holder != soldier ) continue;
			if ( now > lease.Until && someoneWaits )
			{
				// His turn is up and someone is waiting: hand it on, and let them take it
				leases.Remove( lease );
				system.TokenBan[soldier] = now + 1f;
				return false;
			}
			lease.Until = MathF.Max( lease.Until, now + 0.5f );
			return true;
		}

		bool banned = system.TokenBan.TryGetValue( soldier, out float until ) && now < until;
		if ( !banned && leases.Count < Math.Max( 1, SoldierSettings.FireTokens ) )
		{
			leases.Add( new Lease { Holder = soldier, Until = now + SoldierSettings.FireHold } );
			return true;
		}
		system.TokenWaiting[key] = now;
		return false;
	}

	/// <summary>Gives up his turn to fire (moving, ducking, reloading, gesturing, gone).</summary>
	internal static void Release( MgsvSoldier soldier )
	{
		if ( SquadSystem.For( soldier?.Scene ) is not { } system ) return;
		foreach ( var leases in system.Tokens.Values ) leases.RemoveAll( l => l.Holder == soldier || !l.Holder.IsValid() );
	}

	/// <summary>True while he holds a turn to fire at anyone.</summary>
	internal static bool Holds( MgsvSoldier soldier )
	{
		if ( SquadSystem.For( soldier?.Scene ) is not { } system ) return false;
		float now = Time.Now;
		foreach ( var leases in system.Tokens.Values )
			foreach ( var lease in leases )
				if ( lease.Holder == soldier && lease.Until + 1f >= now ) return true;
		return false;
	}

	/// <summary>
	/// True when a friendly NPC (or, for a friendly soldier, a player) stands in the line of fire from <paramref name="from"/> to <paramref name="to"/>: in front
	/// of the muzzle, closer than the target, and within 30" plus the spread cone of the line (tested at his waist and chest).
	/// </summary>
	internal static bool FriendInLine( MgsvSoldier soldier, Vector3 from, Vector3 to, float spreadDegrees )
	{
		var line = to - from;
		float length = line.Length;
		if ( length < 1f ) return false;
		var direction = line / length;
		float reach = length + 2f * SoldierSettings.Metre;
		float widen = MathF.Tan( spreadDegrees.DegreeToRadian() );
		var vehicle = soldier.IsSeated ? soldier.GameObject.Root : null;
		foreach ( var npc in soldier.Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc == soldier || !npc.IsValid() || npc.Health <= 0 ) continue;
			if ( soldier.GetDisposition( npc.GameObject ) != Disposition.Friendly ) continue;
			if ( InLine( npc.GameObject, 60f ) ) return true;
		}
		// Players are a friendly soldier's friends
		if ( soldier.Faction == Factions.Ally )
			foreach ( var player in soldier.Scene.GetAllComponents<PlayerController>() )
				if ( player.IsValid() && InLine( player.GameObject, player.IsDucking ? 42f : 60f ) ) return true;
		return false;

		bool InLine( GameObject friend, float chest )
		{
			// Those in the same vehicle his rounds pass by
			if ( vehicle.IsValid() && friend.Root == vehicle ) return false;
			if ( friend.WorldPosition.Distance( from ) > reach + 60f ) return false;
			for ( int i = 0; i < 2; i++ )
			{
				var offset = friend.WorldPosition + Vector3.Up * ( i == 0 ? 30f : chest ) - from;
				float t = Vector3.Dot( offset, direction );
				if ( t <= 0 || t > reach ) continue;
				float lateral = ( offset - direction * t ).Length;
				if ( lateral < 30f + widen * t ) return true;
			}
			return false;
		}
	}
}
