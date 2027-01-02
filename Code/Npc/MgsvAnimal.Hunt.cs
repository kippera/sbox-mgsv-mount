using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Going for someone (a predator for a player or the player's side, D-Dog for a soldier that hurt it): it threatens
/// first when it has the clips (a wolf's crouch and snarl, the bear rearing up), then runs them down and attacks within
/// its range: each attack's clip is played once, carrying it as far as its root motion goes (a wolf's lunge, the bear's
/// charge), and lands at its moment if the target is still in reach and in front. A wolf that lands its lunge holds on
/// and mauls; after an attack it backs off a moment and goes in again. Losing sight of them for long, it goes to look
/// where they were. And following: D-Dog and the puppy keep near the nearest player, and D-Dog barks at enemy soldiers
/// it sees.
/// </summary>
public sealed partial class MgsvAnimal
{
	enum HuntPhase { Threat, Chase, Attack, Maul, BackOff }

	GameObject quarry;
	HuntPhase phase;

	/// <summary>Host: in a blow, which may carry it forward at its clip's pace.</summary>
	bool Lunging => phase == HuntPhase.Attack && phaseEnds > 0;

	Vector3 lastSeen;
	TimeSince sinceSeen;
	TimeSince sinceRoute;
	TimeUntil phaseEnds;
	TimeUntil flinchEnds;

	// The attack under way: its clip, when its blow lands, whether that has happened
	AnimalAttack attack;
	string attackName;
	TimeUntil blowLands;
	bool blowDone;
	TimeUntil nextBite;

	/// <summary>Host: it goes for <paramref name="who"/>, threatening first when <paramref name="threaten"/> and it has the clips.</summary>
	internal void Hunt( GameObject who, bool threaten )
	{
		if ( !who.IsValid() ) return;
		if ( Profile.Attacks.Count == 0 ) { if ( Profile.Kind != AnimalKind.Companion ) Flee( who.WorldPosition ); return; }
		if ( State == AnimalState.Hunting && quarry == who ) return;
		lure = null;
		State = AnimalState.Hunting;
		quarry = who;
		lastSeen = who.WorldPosition;
		sinceSeen = 0;
		ClearRoutine();
		Movement?.Stop();
		attack = null;
		attackName = null;
		phase = HuntPhase.Chase;
		if ( threaten && Profile.ThreatTime > 0 && HasClip( AnimalRoles.Threat ) )
		{
			phase = HuntPhase.Threat;
			if ( HasClip( AnimalRoles.ThreatStart ) ) routine.Enqueue( new Step( AnimalRoles.ThreatStart, false, 0f ) );
			routine.Enqueue( new Step( AnimalRoles.Threat, true, Profile.ThreatTime ) );
			if ( HasClip( AnimalRoles.ThreatEnd ) ) routine.Enqueue( new Step( AnimalRoles.ThreatEnd, false, 0f ) );
		}
	}

	/// <summary>Host: it gives up on who it went for, and goes to look where they were.</summary>
	void EndHunt()
	{
		bool lost = quarry.IsValid() && IsLiveTarget( quarry );
		quarry = null;
		attack = null;
		attackName = null;
		ClearRoutine();
		Movement?.Stop();
		State = Profile.Kind == AnimalKind.Companion ? AnimalState.Following : AnimalState.Calm;
		notice = MathF.Min( notice, 0.25f );
		if ( lost && Profile.Kind == AnimalKind.Predator ) interest = lastSeen;
	}

	/// <summary>From its look round: whether it still sees (or hears, close by) who it goes for.</summary>
	void KeepTrack()
	{
		if ( !quarry.IsValid() || !IsLiveTarget( quarry ) || ( quarry.GetComponent<BaseNpc>() is { } npc && npc.Health <= 0 ) ) { EndHunt(); return; }
		float distance = quarry.WorldPosition.Distance( WorldPosition );
		if ( distance < Profile.Alarm * Metre || FoxPerception.CanSee( this, EyePosition, BaseNpc.CalculateEyePosition( quarry ), quarry ) )
		{
			sinceSeen = 0;
			lastSeen = quarry.WorldPosition;
		}
		// D-Dog doesn't stray far from the player for it
		bool tooFar = Profile.Kind == AnimalKind.Companion && Owner() is { } owner && owner.WorldPosition.Distance( WorldPosition ) > 35f * Metre;
		if ( sinceSeen > 6f || tooFar ) EndHunt();
	}

	void Hunting()
	{
		if ( !quarry.IsValid() ) { EndHunt(); return; }
		if ( flinchEnds > 0 ) { Movement?.Stop(); return; }
		var target = quarry.WorldPosition;
		float distance = target.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) );
		float range = Profile.AttackRange * Metre;

		switch ( phase )
		{
			case HuntPhase.Threat:
				Movement?.Stop();
				TurnToward( target );
				// Coming right up to it cuts the threat short
				if ( distance < range * 0.75f || !RunStep() ) { ClearRoutine(); phase = HuntPhase.Chase; }
				return;

			case HuntPhase.Chase:
				if ( distance > range || sinceSeen > 1f )
				{
					if ( sinceRoute > 0.4f )
					{
						sinceRoute = 0;
						var to = sinceSeen > 1f ? lastSeen : target;
						Movement?.MoveTo( Movement?.ProjectPoint( to ) ?? to, range * 0.5f, RunSpeed );
					}
					Hold( MotionRoles.Idle );
					return;
				}
				Movement?.Stop();
				if ( !TurnToward( target, 20f ) ) return;
				StartAttack( distance );
				return;

			case HuntPhase.Attack:
				if ( !blowDone && blowLands > 0 ) TurnToward( target, 4f );
				if ( !blowDone && blowLands <= 0 )
				{
					blowDone = true;
					if ( Lands( attack.Reach ) )
					{
						Strike( attack.Damage, knockback: Profile.Kind == AnimalKind.Predator && Profile.Life > 3000 );
						if ( attack.Mauls && Profile.MaulTime > 0 && HasClip( AnimalRoles.Maul ) )
						{
							phase = HuntPhase.Maul;
							phaseEnds = Profile.MaulTime;
							nextBite = 0.5f;
							Movement?.Stop();
							Hold( AnimalRoles.Maul );
							return;
						}
					}
				}
				if ( phaseEnds > 0 ) return;
				BackOff();
				return;

			case HuntPhase.Maul:
				Movement?.Stop();
				TurnToward( target, 4f );
				if ( !Lands( attack.Reach + 0.6f ) ) phaseEnds = 0;
				else if ( nextBite <= 0 ) { nextBite = 0.5f; Strike( Profile.MaulDamage, knockback: false ); }
				if ( phaseEnds > 0 ) return;
				// Letting go: its end when that is short (the jackal's is 5 s), else straight off
				if ( HasClip( AnimalRoles.MaulEnd ) && Length( AnimalRoles.MaulEnd ) < 2.5f ) { phaseEnds = PlayOnce( AnimalRoles.MaulEnd ); phase = HuntPhase.Attack; blowDone = true; return; }
				BackOff();
				return;

			case HuntPhase.BackOff:
				Hold( HasClip( AnimalRoles.Threat ) ? AnimalRoles.Threat : MotionRoles.Idle );
				if ( Speed < 5f ) TurnToward( target );
				if ( phaseEnds > 0 ) return;
				attack = null;
				attackName = null;
				phase = HuntPhase.Chase;
				return;
		}
	}

	/// <summary>Picks and starts an attack: a charging one when it comes in at a run and has one, else any of the others.</summary>
	void StartAttack( float distance )
	{
		var usable = Profile.Attacks.Where( a => HasClip( a.Role ) ).ToList();
		if ( usable.Count == 0 ) { BackOff(); return; }
		bool running = Speed > RunSpeed * 0.5f || sinceRoute < 0.5f && distance > Profile.AttackRange * Metre * 0.6f;
		var charges = usable.Where( a => a.Charging ).ToList();
		var others = usable.Where( a => !a.Charging ).ToList();
		attack = running && charges.Count > 0 && Game.Random.Float( 0f, 1f ) < 0.6f ? charges[0]
			: others.Count > 0 ? others[Game.Random.Int( 0, others.Count - 1 )] : usable[0];
		attackName = attack.Role;
		float length = PlayOnce( attack.Role );
		phase = HuntPhase.Attack;
		phaseEnds = length;
		blowLands = length * attack.At;
		blowDone = false;
		// A lunge or charge goes as far as the clip's root does, straight at them (stopping short of them)
		float travel = Travel( attack.Role );
		if ( travel > 0.5f * Metre && length > 0 )
		{
			var ahead = WorldPosition + ( quarry.WorldPosition - WorldPosition ).WithZ( 0 ).Normal * MathF.Min( travel, MathF.Max( distance - 0.8f * Metre, 0f ) );
			Movement?.MoveTo( Movement?.ProjectPoint( ahead ) ?? ahead, 8f, travel / length );
		}
	}

	void BackOff()
	{
		phase = HuntPhase.BackOff;
		phaseEnds = Game.Random.Float( 0.8f, 2.2f );
		// A dog darts back a few metres before it goes in again; the bear holds its ground
		if ( Profile.Life < 3000 && quarry.IsValid() )
		{
			var away = ( WorldPosition - quarry.WorldPosition ).WithZ( 0 ).Normal;
			var point = WorldPosition + away * 3f * Metre;
			Movement?.MoveTo( Movement?.ProjectPoint( point ) ?? point, 16f, WalkSpeed );
		}
		else Movement?.Stop();
	}

	/// <summary>True when who it goes for is within <paramref name="reach"/> metres ahead, in front, with nothing in between.</summary>
	bool Lands( float reach )
	{
		if ( !quarry.IsValid() ) return false;
		var middle = SurviveDamage.Middle( quarry );
		float distance = middle.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) );
		if ( distance > reach * Metre + 16f ) return false;
		if ( SurviveDamage.AngleTo( WorldPosition, WorldRotation.Forward, middle ) > 70f ) return false;
		return SurviveDamage.Clear( Scene, WorldPosition + Vector3.Up * MathF.Max( EyeHeight * 0.6f, 8f ), middle, GameObject, quarry );
	}

	void Strike( float damage, bool knockback )
	{
		var origin = WorldPosition + Vector3.Up * MathF.Max( EyeHeight * 0.6f, 8f );
		SurviveDamage.Deal( GameObject, quarry, damage, origin, SurviveDamage.Middle( quarry ), knockback );
	}

	// Following: D-Dog and the puppy

	TimeSince sinceFollowRoute;
	bool following;
	GameObject barkAt;
	TimeSince sinceBark = 10f;

	/// <summary>The player it keeps with: the nearest one alive.</summary>
	GameObject Owner()
	{
		GameObject best = null;
		float bestDistance = float.MaxValue;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.GameObject.IsValid() || !IsLiveTarget( player.GameObject ) ) continue;
			float d = player.WorldPosition.Distance( WorldPosition );
			if ( d < bestDistance ) { bestDistance = d; best = player.GameObject; }
		}
		return best;
	}

	void Follow()
	{
		State = AnimalState.Following;
		var owner = Owner();
		if ( !owner.IsValid() || NpcConVars.NoTarget ) { Calm(); return; }
		float distance = owner.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) );
		float far = 6f * Metre, close = 3f * Metre;
		if ( distance > far || following && distance > close )
		{
			if ( !following ) { following = true; ClearRoutine(); }
			if ( sinceFollowRoute > 0.5f )
			{
				sinceFollowRoute = 0;
				var beside = owner.WorldPosition + ( WorldPosition - owner.WorldPosition ).WithZ( 0 ).Normal * 2f * Metre;
				Movement?.MoveTo( Movement?.ProjectPoint( beside ) ?? beside, 24f, distance > 12f * Metre ? RunSpeed : MathF.Max( WalkSpeed, RunSpeed * 0.5f ) );
			}
			Hold( MotionRoles.Idle );
			return;
		}
		if ( following ) { following = false; Movement?.Stop(); }

		// An enemy in sight: it turns to them and barks (as D-Dog marks soldiers)
		if ( barkAt.IsValid() && HasClip( AnimalRoles.Bark ) && sinceBark > 5f )
		{
			if ( !TurnToward( barkAt.WorldPosition, 12f ) ) return;
			sinceBark = 0;
			ClearRoutine();
			routine.Enqueue( new Step( AnimalRoles.Bark, false, 0f ) );
		}
		if ( RunStep() ) return;
		PickRoutine( 0f );
		if ( Game.Random.Float( 0f, 1f ) < 0.4f ) TurnToward( owner.WorldPosition );
	}

	/// <summary>From its look round: an enemy soldier in sight within 25 m to bark at.</summary>
	void LookForEnemies()
	{
		barkAt = null;
		if ( State == AnimalState.Hunting ) { KeepTrack(); return; }
		if ( NpcConVars.NoTarget ) return;
		float best = 25f * Metre;
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc == this || npc.Health <= 0 || !npc.GameObject.IsValid() || GetDisposition( npc.GameObject ) != Disposition.Hostile ) continue;
			float d = npc.WorldPosition.Distance( WorldPosition );
			if ( d > best || !FoxPerception.CanSee( this, EyePosition, npc.EyePosition, npc.GameObject ) ) continue;
			best = d;
			barkAt = npc.GameObject;
		}
	}
}
