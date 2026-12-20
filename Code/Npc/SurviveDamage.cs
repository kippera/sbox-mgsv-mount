using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// How Survive's wanderers, creatures and bosses hurt someone (stage 3c), as the MGSV soldier's rounds do: a
/// <see cref="DamageInfo"/> from the attacker to the target's <see cref="Component.IDamageable"/> (the sandbox player,
/// another NPC). Blows are tagged "melee"; one that throws you back is also tagged "explosion", the tag the sandbox
/// player is pushed away from <see cref="DamageInfo.Origin"/> by. The damage is scaled by mgsv_ai_attack_damage.
/// </summary>
internal static class SurviveDamage
{
	/// <summary>Hurts <paramref name="target"/> by <paramref name="amount"/> (before the scale), from <paramref name="origin"/>.</summary>
	public static void Deal( GameObject attacker, GameObject target, float amount, Vector3 origin, Vector3 position, bool knockback )
	{
		if ( !target.IsValid() || amount <= 0 ) return;
		var damageable = target.GetComponentInParent<Component.IDamageable>();
		if ( damageable is null ) return;
		float scaled = amount * WandererSettings.DamageScale;
		if ( scaled <= 0 ) return;
		var direction = ( position - origin ).WithZ( 0 ).Normal;
		// Normal stays zero: on an NPC the sandbox game reads a non-zero normal as a slam into something
		var hit = new DamageInfo( scaled, attacker, null )
		{
			Origin = origin,
			Position = position,
			Impulse = ( direction + Vector3.Up * 0.3f ) * scaled * ( knockback ? 600f : 200f ),
		};
		hit.Tags.Add( "melee" );
		if ( knockback ) hit.Tags.Add( "explosion" );
		damageable.OnDamage( hit );
	}

	/// <summary>
	/// Whoever a Survive monster may hurt: the players and the NPCs it is hostile to (the player's side: never another
	/// wanderer or creature), alive. <paramref name="npc"/> null (a boss, which is no NPC) takes the Monster faction's
	/// enemies: players and the Player and Ally factions.
	/// </summary>
	public static void Targets( Scene scene, BaseNpc npc, List<GameObject> into )
	{
		into.Clear();
		if ( NpcConVars.NoTarget ) return;
		foreach ( var player in scene.GetAllComponents<PlayerController>() )
		{
			var go = player.GameObject;
			if ( !go.IsValid() || !BaseNpc.IsLiveTarget( go ) ) continue;
			if ( npc is not null && npc.GetDisposition( go ) != Disposition.Hostile ) continue;
			into.Add( go );
		}
		foreach ( var other in scene.GetAllComponents<BaseNpc>() )
		{
			if ( other == npc || !other.GameObject.IsValid() || other.Health <= 0 || !BaseNpc.IsLiveTarget( other.GameObject ) ) continue;
			if ( npc is not null )
			{
				if ( npc.GetDisposition( other.GameObject ) != Disposition.Hostile ) continue;
			}
			else if ( other.Faction != Factions.Player && other.Faction != Factions.Ally ) continue;
			into.Add( other.GameObject );
		}
	}

	/// <summary>
	/// True when <paramref name="root"/> (a player's or an NPC's object) is one <paramref name="npc"/> may hurt: one it is
	/// hostile to, never itself; with no NPC (a boss), a player or an NPC of the Player or Ally faction, as <see cref="Targets"/>.
	/// </summary>
	public static bool IsFoe( BaseNpc npc, GameObject root )
	{
		if ( !root.IsValid() ) return false;
		if ( npc is not null ) return root != npc.GameObject && npc.GetDisposition( root ) == Disposition.Hostile;
		if ( root.GetComponent<PlayerController>() is not null ) return true;
		return root.GetComponent<BaseNpc>() is { } other && ( other.Faction == Factions.Player || other.Faction == Factions.Ally );
	}

	/// <summary>
	/// A blast at <paramref name="centre"/>: everyone <paramref name="npc"/> may hurt (<see cref="Targets"/>) within
	/// <paramref name="radius"/> inches and not shielded is hurt by <paramref name="damage"/> falling off to nothing at the
	/// edge, and thrown back (the Bomber, a missile).
	/// </summary>
	public static void Blast( Scene scene, GameObject attacker, BaseNpc npc, Vector3 centre, float radius, float damage, List<GameObject> victims )
	{
		Targets( scene, npc, victims );
		foreach ( var victim in victims )
		{
			var middle = Middle( victim );
			float distance = centre.Distance( middle );
			if ( distance > radius ) continue;
			if ( !Clear( scene, centre, middle, attacker, victim ) ) continue;
			Deal( attacker, victim, damage * ( 1f - distance / radius ), centre, middle, true );
		}
	}

	/// <summary>Nothing solid between the two points but the target itself (people, NPCs and debris don't block a blow).</summary>
	public static bool Clear( Scene scene, Vector3 from, Vector3 to, GameObject self, GameObject target )
	{
		var trace = scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( self.Root )
			.WithoutTags( "npc", "player", "playercontroller", "ragdoll", "trigger", "debris" ).Run();
		return !trace.Hit || ( trace.GameObject.IsValid() && trace.GameObject.Root == target.Root );
	}

	/// <summary>Where on <paramref name="target"/> to aim a blow: its middle (a player's or an NPC's eye, lowered).</summary>
	public static Vector3 Middle( GameObject target )
	{
		if ( target.GetComponent<BaseNpc>() is { } npc ) return npc.WorldPosition + Vector3.Up * MathF.Max( npc.EyeHeight * 0.6f, 12f );
		return target.WorldPosition + Vector3.Up * 40f;
	}

	/// <summary>A flat angle in degrees between <paramref name="forward"/> and the way to <paramref name="point"/>.</summary>
	public static float AngleTo( Vector3 from, Vector3 forward, Vector3 point )
	{
		var flat = ( point - from ).WithZ( 0 );
		if ( flat.LengthSquared < 1f ) return 0f;
		return Vector3.GetAngle( forward.WithZ( 0 ).Normal, flat.Normal );
	}

	/// <summary>True when a target at this angle off the attacker's front is inside the attack's arc (or, for one that hits behind, outside its front).</summary>
	public static bool InArc( SurviveAttack attack, float angle ) =>
		attack.Behind ? angle >= ( 360f - attack.Arc ) * 0.5f : attack.Arc >= 360f || angle <= attack.Arc * 0.5f;
}
