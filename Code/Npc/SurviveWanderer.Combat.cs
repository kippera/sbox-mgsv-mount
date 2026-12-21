using FoxEngine.Effects;
using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Attacks (stage 3c). Each kind has its own, from its <see cref="WandererProfile"/>: a clip the game made for it, played
/// once, with the blow landing at the clip's own hit frame. An attack starts when its target is in its range and it is
/// ready (each has its own cooldown); the body turns to the target through the windup and is committed after it, so a
/// step aside makes it miss. A lunge's root travel (the baker leaves it out) is covered by the mover, stopping short of
/// the target. A grab that lands holds on (the hold loop), pinning you in front of it (the Hold part), and bites until
/// you struggle free or it lets go; the buried
/// Mimic's grab from under the floor runs here too, started by its Burrow part. A burst fires
/// hitscan rounds (the Gecko's gatling from its barrel, the Siren camera's shots); missiles fly from their tubes (the
/// Gecko's pod) and home in (<see cref="SurviveMissile"/>). Only the host decides and deals damage; every client
/// plays the clip from the synced action. mgsv_ai_attack 0 turns all of it off.
/// </summary>
public sealed partial class SurviveWanderer
{
	/// <summary>The one-shot playing (a <see cref="MotionRoles"/> attack role), and a counter bumped each time one starts. Synced.</summary>
	[Sync( SyncFlags.FromHost )] public string Action { get; set; }
	[Sync( SyncFlags.FromHost )] public int ActionSerial { get; set; }

	/// <summary>Holding on to whoever its grab caught (the hold loop plays). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public bool Holding { get; set; }

	/// <summary>A sentinel watching whoever it has seen (it hovers). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public bool Watching { get; set; }

	/// <summary>Whoever a watching sentinel watches (its sight line aims at them on every machine). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject WatchTarget { get; set; }

	/// <summary>How close it comes before standing to swing, inches (the profile's <see cref="WandererProfile.Approach"/>).</summary>
	[Property, Group( "Movement" )] public float AttackDistance { get; set; } = 47f;

	SurviveAttack attack;
	GameObject attackTarget;
	TimeSince sinceAttack;
	int nextHit;
	bool travelStarted, travelEnded;
	int roundsFired;
	TimeUntil nextRound;
	GameObject held;
	TimeSince sinceHold;
	TimeUntil nextBite;
	TimeUntil nextAnyAttack;
	readonly Dictionary<SurviveAttack, TimeUntil> readyAt = new();
	readonly HashSet<GameObject> struck = new();
	readonly List<GameObject> victims = new();
	readonly List<SurviveAttack> choices = new();
	string lastAttack;
	bool exploded;

	/// <summary>True while an attack (or a grab's hold) is under way (host).</summary>
	internal bool Attacking => attack is not null;

	/// <summary>Starts an attack on <paramref name="target"/> if one is ready and in range (host); true when one started.</summary>
	internal bool TryAttack( GameObject target )
	{
		if ( !WandererSettings.Attack || attack is not null || nextAnyAttack > 0 || !target.IsValid() || Profile.Attacks.Count == 0 ) return false;
		// Nobody to hurt (a dead player that stays in the world): it keeps facing them until it loses them
		if ( !IsLiveTarget( target ) ) return false;
		float metres = WorldPosition.WithZ( 0 ).Distance( target.WorldPosition.WithZ( 0 ) ) / SoldierSettings.Metre;
		bool level = MathF.Abs( target.WorldPosition.z - WorldPosition.z ) <= 2f * SoldierSettings.Metre;
		float angle = SurviveDamage.AngleTo( WorldPosition, WorldRotation.Forward, target.WorldPosition );

		choices.Clear();
		float total = 0;
		foreach ( var candidate in Profile.Attacks )
		{
			// The ground grab is made only from under the floor (the Burrow part)
			if ( candidate.FromBelow ) continue;
			if ( metres < candidate.MinRange || metres > candidate.MaxRange ) continue;
			if ( readyAt.TryGetValue( candidate, out var ready ) && ready > 0 ) continue;
			// Blows only at someone about level with it; rounds and missiles at anyone
			if ( !level && !candidate.Ranged ) continue;
			// Roughly facing: the windup turns it the rest of the way
			if ( angle > ( candidate.Ranged ? 30f : 60f ) ) continue;
			if ( candidate.Role is not null && !HasSequence( candidate.Role ) ) continue;
			if ( ( candidate.Ranged || candidate.Kind == AttackKind.Lunge ) && !SurviveDamage.Clear( Scene, EyePosition, SurviveDamage.Middle( target ), GameObject, target ) ) continue;
			choices.Add( candidate );
			total += candidate.Weight;
		}
		if ( choices.Count == 0 )
		{
			// Checked again a moment later, not every frame (a lunge or a burst traces its line)
			nextAnyAttack = 0.1f;
			return false;
		}

		float roll = Game.Random.Float( 0, total );
		var pick = choices[^1];
		foreach ( var choice in choices )
		{
			roll -= choice.Weight;
			if ( roll <= 0 ) { pick = choice; break; }
		}
		StartAttack( pick, target );
		return true;
	}

	void StartAttack( SurviveAttack chosen, GameObject target )
	{
		attack = chosen;
		attackTarget = target;
		lastAttack = chosen.Name;
		sinceAttack = 0;
		nextHit = 0;
		roundsFired = 0;
		nextRound = 0;
		travelStarted = travelEnded = false;
		struck.Clear();
		Movement?.Stop();
		if ( chosen.Role is not null )
		{
			Action = chosen.Role;
			ActionSerial++;
		}
	}

	/// <summary>Runs the attack under way (host, every frame); false once it is over.</summary>
	internal bool UpdateAttack()
	{
		if ( attack is null ) return false;
		var a = attack;
		float t = sinceAttack;
		bool targetValid = attackTarget.IsValid() && IsLiveTarget( attackTarget );

		// Tracks the target through the windup, then commits
		if ( targetValid && t < a.FirstHit - 0.15f && held is null ) TurnToward( attackTarget.WorldPosition, 3f );

		if ( a.Travel > 0 ) Travel( a, t );

		while ( nextHit < a.HitFrames.Length && t >= a.HitFrames[nextHit] / 60f )
		{
			nextHit++;
			Hit( a );
		}

		if ( a.Ranged && targetValid && t >= a.Windup && roundsFired < a.Rounds && nextRound <= 0 )
		{
			TurnToward( attackTarget.WorldPosition, 2f );
			if ( a.Kind == AttackKind.Missile ) LaunchMissile( a, attackTarget );
			else FireRound( a, attackTarget );
			roundsFired++;
			nextRound = a.Interval;
		}

		if ( held is not null )
		{
			HoldOn( a );
			return attack is not null;
		}

		bool done = t >= a.Seconds && ( !a.Ranged || roundsFired >= a.Rounds || !targetValid );
		if ( done ) FinishAttack();
		return attack is not null;
	}

	/// <summary>Covers the clip's root travel with the mover, toward the front, stopping short of the target.</summary>
	void Travel( SurviveAttack a, float t )
	{
		if ( !travelStarted && t >= a.TravelFrom / 60f )
		{
			travelStarted = true;
			float metre = SoldierSettings.Metre;
			float go = a.Travel * metre;
			// Toward where the target is now (the windup may not have turned it all the way yet), committed from here on
			var way = WorldRotation.Forward.WithZ( 0 ).Normal;
			if ( attackTarget.IsValid() )
			{
				var flat = ( attackTarget.WorldPosition - WorldPosition ).WithZ( 0 );
				float gap = flat.Length - 0.7f * metre;
				go = MathF.Min( go, MathF.Max( gap, 0f ) );
				if ( flat.LengthSquared > 1f ) way = flat.Normal;
			}
			if ( go > 0.2f * metre )
			{
				var point = WorldPosition + way * go;
				var destination = Movement?.ProjectPoint( point ) ?? point;
				Movement?.MoveTo( destination, 4f, a.TravelSpeed * metre );
			}
			else travelEnded = true;
		}
		if ( travelStarted && !travelEnded && t >= a.TravelTo / 60f )
		{
			travelEnded = true;
			Movement?.Stop();
		}
	}

	/// <summary>The blow lands: everyone hostile it reaches (each once per attack).</summary>
	void Hit( SurviveAttack a )
	{
		if ( a.Ranged ) return;
		float metre = SoldierSettings.Metre;
		SurviveDamage.Targets( Scene, this, victims );
		var forward = WorldRotation.Forward.WithZ( 0 ).Normal;
		var chest = WorldPosition + Vector3.Up * MathF.Max( EyeHeight * 0.7f, 10f );

		if ( a.Kind == AttackKind.Slam )
		{
			var centre = WorldPosition + forward * a.Reach * metre;
			if ( SoldierSettings.Debug ) DebugOverlay.Sphere( new Sphere( centre, a.Radius * metre ), new Color( 1f, 0.4f, 0.1f, 0.5f ), 0.5f, default, false );
			foreach ( var victim in victims )
			{
				if ( struck.Contains( victim ) ) continue;
				var middle = SurviveDamage.Middle( victim );
				if ( centre.WithZ( 0 ).Distance( victim.WorldPosition.WithZ( 0 ) ) > a.Radius * metre + 16f ) continue;
				if ( MathF.Abs( victim.WorldPosition.z - WorldPosition.z ) > 80f ) continue;
				if ( !SurviveDamage.Clear( Scene, chest, middle, GameObject, victim ) ) continue;
				struck.Add( victim );
				SurviveDamage.Deal( GameObject, victim, a.Damage, centre, middle, a.Knockback );
			}
			return;
		}

		if ( SoldierSettings.Debug ) DebugOverlay.Sphere( new Sphere( chest + forward * a.Reach * metre * 0.5f, a.Reach * metre * 0.5f ), new Color( 1f, 0.2f, 0.2f, 0.4f ), 0.3f, default, false );
		foreach ( var victim in victims )
		{
			if ( struck.Contains( victim ) ) continue;
			if ( WorldPosition.WithZ( 0 ).Distance( victim.WorldPosition.WithZ( 0 ) ) > a.Reach * metre + 16f ) continue;
			if ( MathF.Abs( victim.WorldPosition.z - WorldPosition.z ) > 60f + EyeHeight * 0.5f ) continue;
			if ( !SurviveDamage.InArc( a, SurviveDamage.AngleTo( WorldPosition, forward, victim.WorldPosition ) ) ) continue;
			var middle = SurviveDamage.Middle( victim );
			if ( !SurviveDamage.Clear( Scene, chest, middle, GameObject, victim ) ) continue;
			struck.Add( victim );
			SurviveDamage.Deal( GameObject, victim, a.Damage, chest, middle, a.Knockback );
			// A grab holds the first one it catches
			if ( a.Kind == AttackKind.Grab && held is null ) BeginHold( victim, a );
		}
	}

	/// <summary>A grab's hold: it faces them and bites every tick until they get away, it has held long enough, or they fall (the pin is the Hold part).</summary>
	void HoldOn( SurviveAttack a )
	{
		bool gone = !held.IsValid() || !IsLiveTarget( held ) || ( held.GetComponent<BaseNpc>() is { } npc && npc.Health <= 0 );
		bool away = gone || WorldPosition.WithZ( 0 ).Distance( held.WorldPosition.WithZ( 0 ) ) > ( a.Reach + 0.6f ) * SoldierSettings.Metre;
		if ( away || sinceHold > a.HoldMax )
		{
			ReleaseHold( gone ? "they fell" : away ? "they got away" : "held long enough" );
			FinishAttack();
			return;
		}
		TurnToward( held.WorldPosition, 3f );
		if ( nextBite <= 0 )
		{
			nextBite = a.Tick;
			SurviveDamage.Deal( GameObject, held, a.Damage, EyePosition, SurviveDamage.Middle( held ), false );
		}
	}

	/// <summary>
	/// One hitscan round at <paramref name="target"/>, spread a little, with a tracer; hurts only the player's side. It
	/// leaves from the attack's muzzle (the Gecko's gatling barrel), else from the front of the body about its eyes.
	/// </summary>
	void FireRound( SurviveAttack a, GameObject target )
	{
		var muzzle = Muzzle( a, out var way );
		var aim = CalculateAimPoint( target );
		SurviveEffects.Broadcast( SurviveEffects.GatlingFlash, muzzle, Rotation.LookAt( way ) );
		float spread = a.Spread > 0 ? a.Spread : Profile.Kind == WandererKind.Sentinel ? 3f : 2.5f;
		var colour = Profile.Kind == WandererKind.Sentinel ? new Color( 1f, 0.2f, 0.2f, 0.9f ) : new Color( 1f, 0.85f, 0.4f, 0.9f );
		SurviveGuns.Round( this, this, muzzle, aim, spread, ( a.MaxRange + 10f ) * SoldierSettings.Metre, a.Damage, colour );
		EmitStimulus( StimulusKinds.Gunshot, Profile.Kind == WandererKind.Sentinel ? 1200f : 3000f, 1f );
	}

	/// <summary>One missile at <paramref name="target"/> from the attack's next tube (the Gecko's pod), heard as a shot.</summary>
	void LaunchMissile( SurviveAttack a, GameObject target )
	{
		var muzzle = Muzzle( a, out var forward );
		SurviveEffects.Broadcast( SurviveEffects.MissileLaunch, muzzle, Rotation.LookAt( forward ) );
		SurviveGuns.Missile( this, this, a, muzzle, forward, target );
		EmitStimulus( StimulusKinds.Gunshot, 3000f, 1f );
	}

	/// <summary>Where this round leaves from and its way: the attack's muzzle in turn, else the front of the body about its eyes.</summary>
	Vector3 Muzzle( SurviveAttack a, out Vector3 forward )
	{
		if ( SurviveGuns.Muzzle( Renderer, a, roundsFired, out var position, out forward ) ) return position;
		forward = WorldRotation.Forward.WithZ( 0 ).Normal;
		return WorldPosition + Vector3.Up * MathF.Max( EyeHeight * 0.9f, 10f ) + forward * 16f;
	}

	void FinishAttack()
	{
		if ( attack is null ) return;
		readyAt[attack] = attack.Cooldown * Game.Random.Float( 0.8f, 1.2f );
		nextAnyAttack = 0.3f;
		if ( travelStarted && !travelEnded ) Movement?.Stop();
		attack = null;
		attackTarget = null;
	}

	/// <summary>Drops the attack under way, letting go of whoever it holds (the schedule ended: it lost them, or was hurt).</summary>
	internal void CancelAttack()
	{
		if ( held is not null ) ReleaseHold( "cancelled" );
		FinishAttack();
	}

	/// <summary>The Bomber: blows up, hurting everyone hostile around it not shielded (falling off to nothing at the edge), heard far off.</summary>
	void Explode()
	{
		if ( exploded || Profile.BlastRadius <= 0 ) return;
		exploded = true;
		float radius = Profile.BlastRadius * SoldierSettings.Metre;
		// From the head sac, where the game plays its "EXP_Head" (SKL_050_NECK), which bursts; else about the chest
		var centre = SacPosition() ?? WorldPosition + Vector3.Up * 40f;
		BurstSac();
		if ( SoldierSettings.Debug ) DebugOverlay.Sphere( new Sphere( centre, radius ), new Color( 1f, 0.55f, 0.15f, 0.6f ), 0.6f, default, false );
		SurviveEffects.Broadcast( SurviveEffects.BomberExplosion, centre, Rotation.FromYaw( WorldRotation.Yaw() ) );
		EmitStimulus( StimulusKinds.Gunshot, 4000f, 2f );
		SurviveDamage.Blast( Scene, GameObject, this, centre, radius, Profile.BlastDamage, victims );
	}

	/// <summary>The sentinel unfolds as it spots someone (its alarm clip, when it has one).</summary>
	internal void PlayAlarm()
	{
		if ( !HasSequence( MotionRoles.Alarm ) ) return;
		Action = MotionRoles.Alarm;
		ActionSerial++;
	}

	/// <summary>The sentinel's red sight line on whoever it watches (the game's ViewLine effect at its neck).</summary>
	internal void DrawSightLine( GameObject target )
	{
		if ( SoldierSettings.Debug || !FoxEffectSettings.Enabled ) DebugOverlay.Line( EyePosition, CalculateAimPoint( target ), new Color( 1f, 0.1f, 0.1f, 0.8f ), 0f, default, false );
	}

	/// <summary>The sentinel's alarm: every wanderer and creature within reach goes for <paramref name="target"/>.</summary>
	internal void RaiseAlarm( GameObject target )
	{
		float range = WandererSettings.AlarmRange * SoldierSettings.Metre;
		foreach ( var other in Scene.GetAllComponents<SurviveWanderer>() )
		{
			if ( other == this || other.Health <= 0 || other.Profile.Kind == WandererKind.Sentinel ) continue;
			if ( other.WorldPosition.Distance( WorldPosition ) > range ) continue;
			other.HearAlarm( target );
		}
		if ( SoldierSettings.Debug ) DebugOverlay.Sphere( new Sphere( WorldPosition, range ), new Color( 1f, 0.1f, 0.1f, 0.15f ), 0.5f, default, false );
	}
}
