using FoxEngine.Effects;
using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// One of Survive's huge characters (Gluttony, Aerial, Lord of Dust, REX, Shagohod), attacking (stage 3c): from where it
/// stands, or as its mover, flyer or chain takes it. Its attacks are its set's <see cref="BossProfiles"/>: when someone on the player's side is where
/// an attack reaches (in front for a bite or a breath, behind for a tail sweep, close to any segment for a stamp) and it
/// is ready, it plays its clip (one-part statues) or warns and blows (Lord of Dust's chain, whose segments must keep
/// playing one idle to stay joined). Guns and launchers (<see cref="AttackKind.Burst"/>, <see cref="AttackKind.Missile"/>)
/// fire from their muzzle points on the head part's bones (<see cref="SurviveGuns"/>), taking turns, after a windup in
/// which a faint line marks whom they aim at; with no muzzle points, from the front of the head. A beam (REX's laser)
/// burns along its muzzle's way as the clip sweeps it (<see cref="UpdateBeam"/>). A one-part statue turns slowly toward whoever is nearest between attacks. It looks
/// with a facing range and a line-of-sight trace, not the wanderers' cones (those need an NPC, and a statue isn't one).
/// It sits on the prefab root with no collider or body, so the parts' own ragdoll switches still drop them one by one;
/// it stops when its first part (the head of a chain) is gone. mgsv_ai_attack 0 turns it off.
/// One that moves by itself has a <see cref="SurviveMover"/> beside it: the mover turns it and picks its loop (idle, or
/// its drive, walk or run). The Shagohod keeps driving through a burst, stands for a taunt (<see cref="AttackKind.Taunt"/>),
/// and its mover runs the ram (<see cref="AttackKind.Ram"/>); Gluttony and the Lord of Dust walk, stand for each attack
/// and are carried by a lunge's root travel; the Lord of Dust's other segments follow its head (<see cref="SurviveChain"/>).
/// Parked (no open ground), it is a statue like the others, without the ram.
/// One that flies (Aerial) has a <see cref="SurviveFlyer"/>: it flies and turns it, and swoops it in for its pierce.
/// Gluttony and Aerial have the game's life and die when it runs out; the others can't be hurt (the Damage part).
/// </summary>
[Title( "Survive Boss" ), Category( "Metal Gear Survive" ), Icon( "warning" )]
public sealed partial class SurviveBoss : Component
{
	/// <summary>The motion set whose <see cref="BossProfiles"/> attacks it uses ("ssd_gluttony" ...).</summary>
	[Property] public string ProfileSet { get; set; }

	/// <summary>Its standing models: one, or a chain's segments head first.</summary>
	[Property] public List<SkinnedModelRenderer> Parts { get; set; } = new();

	/// <summary>Which of a level's creatures it is (<see cref="MgsvMapCreatures"/>); -1 for any other.</summary>
	[Sync( SyncFlags.FromHost )] public int MapPlace { get; set; } = -1;

	/// <summary>Degrees per second a one-part statue turns toward its target between attacks.</summary>
	[Property] public float TurnRate { get; set; } = 25f;

	/// <summary>The one-shot playing on its parts, and a counter bumped each time one starts. Synced.</summary>
	[Sync( SyncFlags.FromHost )] public string Action { get; set; }
	[Sync( SyncFlags.FromHost )] public int ActionSerial { get; set; }

	IReadOnlyList<SurviveAttack> attacks;
	readonly Dictionary<SurviveAttack, TimeUntil> readyAt = new();
	readonly List<GameObject> targets = new();
	readonly HashSet<GameObject> struck = new();
	readonly List<(SurviveAttack Attack, GameObject Target)> choices = new();
	SurviveAttack attack;
	GameObject attackTarget;
	TimeSince sinceAttack;
	int nextHit, roundsFired;
	TimeUntil nextRound;
	TimeUntil nextTick, nextLook, nextAny;
	GameObject facing;

	SkinnedModelRenderer Head => Parts is { Count: > 0 } ? Parts[0] : null;

	/// <summary>The attack under way (null between attacks), whom at, a count bumped each time one starts, and its seconds so far.</summary>
	public SurviveAttack Current => attack;
	public GameObject CurrentTarget => attackTarget;
	public int AttackSerial { get; private set; }
	public float AttackTime => sinceAttack;

	SurviveMover mover;
	SurviveFlyer flyer;
	SurviveChain chain;

	/// <summary>A machine's mover drives and turns it, a flyer's flyer flies it (else, a statue, it turns itself).</summary>
	bool Steered => mover.IsValid() && mover.Steers || flyer.IsValid() && flyer.Steers;

	protected override void OnStart()
	{
		// The parts as the prefab built them; if the references didn't come through, its renderers here and below,
		// head first (a chain's segments stand one behind the other, the head at the front)
		mover = GetComponent<SurviveMover>();
		flyer = GetComponent<SurviveFlyer>();
		SurviveEffects.Preload( ProfileSet );
		chain = GetComponent<SurviveChain>();
		if ( !( Parts is { Count: > 0 } && Parts.TrueForAll( part => part.IsValid() ) ) )
		{
			var found = new List<SkinnedModelRenderer>( GetComponentsInChildren<SkinnedModelRenderer>( true, true ) );
			found.Sort( ( a, b ) => Front( b ).CompareTo( Front( a ) ) );
			Parts = found;
		}
		StartDamage();
	}

	float Front( SkinnedModelRenderer part ) => part.GameObject == GameObject ? float.MaxValue : WorldTransform.PointToLocal( part.WorldPosition ).x;

	protected override void OnUpdate()
	{
		AnimateParts();
		if ( IsProxy ) return;
		if ( Dead ) { UpdateDead(); return; }
		var head = Head;
		if ( !head.IsValid() ) return;
		attacks ??= BossProfiles.Find( ProfileSet );
		if ( attacks is null ) return;

		if ( attack is not null ) { UpdateAttack( head ); return; }
		if ( !WandererSettings.Attack ) return;
		if ( Parts.Count == 1 && facing.IsValid() && !Steered ) Turn( facing.WorldPosition );
		if ( nextLook > 0 || nextAny > 0 ) return;
		nextLook = 0.25f;
		Pick( head );
	}

	/// <summary>Picks an attack that is ready and reaches someone, by weight; else faces the nearest one it can see.</summary>
	void Pick( SkinnedModelRenderer head )
	{
		SurviveDamage.Targets( Scene, null, targets );
		choices.Clear();
		facing = null;
		float nearest = float.MaxValue, total = 0;
		var eye = Eye( head );
		foreach ( var target in targets )
		{
			// The head must see them, except for a stamp, which any segment delivers
			bool visible = SurviveDamage.Clear( Scene, eye, SurviveDamage.Middle( target ), GameObject, target );
			float flat = head.WorldPosition.WithZ( 0 ).Distance( target.WorldPosition.WithZ( 0 ) );
			if ( visible && flat < nearest && flat < 40f * SoldierSettings.Metre ) { nearest = flat; facing = target; }
			foreach ( var candidate in attacks )
			{
				if ( !visible && candidate.Kind != AttackKind.Shockwave ) continue;
				// A ram needs a machine that drives (not parked)
				if ( candidate.Kind == AttackKind.Ram && !Steered ) continue;
				if ( readyAt.TryGetValue( candidate, out var ready ) && ready > 0 ) continue;
				if ( !Reaches( candidate, head, target, candidate.MaxRange ) || Distance( candidate, head, target ) < candidate.MinRange ) continue;
				choices.Add( (candidate, target) );
				total += candidate.Weight;
			}
		}
		if ( choices.Count == 0 ) return;
		float roll = Game.Random.Float( 0, total );
		var pick = choices[^1];
		foreach ( var choice in choices )
		{
			roll -= choice.Attack.Weight;
			if ( roll <= 0 ) { pick = choice; break; }
		}

		attack = pick.Attack;
		attackTarget = pick.Target;
		AttackSerial++;
		sinceAttack = 0;
		nextHit = 0;
		nextTick = 0;
		roundsFired = 0;
		nextRound = 0;
		struck.Clear();
		// Only a one-part statue plays its attack clip: a chain's segments must keep one idle to stay joined
		if ( attack.Role is not null && Parts.Count == 1 )
		{
			Action = attack.Role;
			ActionSerial++;
		}
	}

	void UpdateAttack( SkinnedModelRenderer head )
	{
		var a = attack;
		float t = sinceAttack;
		// A one-part statue keeps turning to its target through the windup (a gun or a launcher until its last round)
		bool targetValid = attackTarget.IsValid() && BaseNpc.IsLiveTarget( attackTarget );
		if ( Parts.Count == 1 && !Steered && attackTarget.IsValid() && ( t < a.FirstHit - 0.3f || a.Ranged && targetValid && roundsFired < a.Rounds ) ) Turn( attackTarget.WorldPosition );
		bool over = false;

		switch ( a.Kind )
		{
			case AttackKind.Breath:
				if ( t < a.Windup ) { if ( nextTick <= 0 ) { nextTick = 0.25f; if ( ShowCones ) DrawCone( head, a, new Color( 1f, 0.9f, 0.3f, 0.35f ) ); } }
				else if ( t < a.Windup + a.Duration && nextTick <= 0 )
				{
					nextTick = 0.25f;
					// The Lord of Dust's breath: the game's black smoke from its mouth for as long as it breathes, every machine
					if ( nextHit == 0 && ProfileSet == "ssd_kaiju" )
					{
						// 2 m under the joint, as the game's (its parts file)
						var mouth = Muzzle( head, a, 0, out _ ) + Vector3.Down * 2f * SoldierSettings.Metre;
						SurviveEffects.Broadcast( SurviveEffects.DustBreath, mouth, BreathWay( head, a, mouth ), a.Duration, head.GameObject );
					}
					nextHit = 1;
					if ( ShowCones || ProfileSet != "ssd_kaiju" ) DrawCone( head, a, ProfileSet == "ssd_aerial" ? new Color( 0.6f, 0.85f, 1f, 0.6f ) : new Color( 0.6f, 0.5f, 0.35f, 0.6f ) );
					HitAll( head, a, a.Damage * 0.25f, a.Reach );
				}
				break;
			case AttackKind.Shockwave:
				if ( t < a.Windup && nextTick <= 0 )
				{
					nextTick = 0.25f;
					if ( ShowCones )
						foreach ( var part in Parts )
							if ( part.IsValid() ) DebugOverlay.Sphere( new Sphere( part.WorldPosition, a.Reach * SoldierSettings.Metre ), new Color( 1f, 0.9f, 0.3f, 0.15f ), 0.25f, default, false );
				}
				else if ( t >= a.Windup && nextHit == 0 )
				{
					nextHit = 1;
					foreach ( var part in Parts )
					{
						if ( !part.IsValid() ) continue;
						if ( ShowCones || ProfileSet != "ssd_kaiju" ) DebugOverlay.Sphere( new Sphere( part.WorldPosition, a.Reach * SoldierSettings.Metre ), new Color( 0.7f, 0.55f, 0.35f, 0.5f ), 0.5f, default, false );
						// The Lord of Dust's stamp: the game's dust burst where it comes down
						if ( ProfileSet == "ssd_kaiju" ) SurviveEffects.Broadcast( SurviveEffects.DustStamp, part.WorldPosition, Rotation.FromYaw( part.WorldRotation.Yaw() ) );
					}
					HitAll( head, a, a.Damage, a.Reach );
				}
				break;
			case AttackKind.Beam:
				UpdateBeam( head, a, t );
				break;
			case AttackKind.Ram:
				// The mover runs it; it is over when the mover says so (or it can't drive)
				over = !Steered || mover.RamFinished( AttackSerial );
				break;
			case AttackKind.Taunt:
				break;
			case AttackKind.Burst:
			case AttackKind.Missile:
				if ( !targetValid ) break;
				if ( t < a.Windup )
				{
					if ( nextTick <= 0 )
					{
						nextTick = 0.25f;
						var from = Muzzle( head, a, roundsFired, out _ );
						DebugOverlay.Line( from, SurviveDamage.Middle( attackTarget ), new Color( 1f, 0.3f, 0.2f, 0.3f ), 0.25f, default, false );
					}
				}
				else if ( roundsFired < a.Rounds && nextRound <= 0 )
				{
					Fire( head, a, attackTarget );
					roundsFired++;
					nextRound = a.Interval;
				}
				break;
			default:
				while ( nextHit < a.HitFrames.Length && t >= a.HitFrames[nextHit] / 60f )
				{
					nextHit++;
					HitAll( head, a, a.Damage, a.Reach );
					// Gluttony's bite (dust off the ground under its jaws) and its tail sweep (dust where it swings)
					if ( ProfileSet == "ssd_gluttony" )
					{
						bool bite = a.Name == "bite";
						SurviveEffects.Broadcast( bite ? SurviveEffects.GluttonyBite : SurviveEffects.GluttonySweep, bite ? Eye( head ).WithZ( head.WorldPosition.z ) : head.WorldPosition,
							Rotation.FromYaw( head.WorldRotation.Yaw() ) );
					}
				}
				break;
		}

		if ( over || t >= a.Seconds && ( !a.Ranged || roundsFired >= a.Rounds || !targetValid ) )
		{
			readyAt[a] = a.Cooldown * Game.Random.Float( 0.85f, 1.15f );
			nextAny = 1f;
			attack = null;
			attackTarget = null;
		}
	}

	/// <summary>
	/// A beam (<see cref="AttackKind.Beam"/>): before each pair of hit frames a faint line shows where it will fall; from
	/// the first of the pair to the second it burns along its muzzle's way as the clip swings it, dipped to reach the
	/// ground (or the target's middle) at the target's distance, and everyone within its width takes its damage per
	/// second, a tick at a time. REX's laser has one pair.
	/// </summary>
	void UpdateBeam( SkinnedModelRenderer head, SurviveAttack a, float t )
	{
		if ( nextTick > 0 || a.HitFrames.Length < 2 ) return;
		// The pair under way, or the next one
		int pair = 0;
		while ( pair + 1 < a.HitFrames.Length && t >= a.HitFrames[pair + 1] / 60f ) pair += 2;
		if ( pair + 1 >= a.HitFrames.Length ) return;
		bool on = t >= a.HitFrames[pair] / 60f;
		float tick = on ? 0.1f : 0.25f;
		nextTick = tick;

		var from = Muzzle( head, a, 0, out var way );
		var beam = BeamWay( head, a, from, way );
		float metre = SoldierSettings.Metre;
		var stop = from + beam * a.Reach * metre;
		var trace = Scene.Trace.Ray( from, stop ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "debris" ).Run();
		if ( trace.Hit ) stop = trace.HitPosition;
		bool rex = ProfileSet == "ssd_rex";
		if ( !on )
		{
			if ( ShowCones || !rex ) DebugOverlay.Line( from, stop, new Color( 1f, 0.2f, 0.2f, 0.25f ), tick, default, false );
			return;
		}
		// REX's laser: the game's scan effect from the muzzle along the beam for the pair, swept with the head
		if ( rex && beamPair != pair + 1 + AttackSerial * 64 )
		{
			beamPair = pair + 1 + AttackSerial * 64;
			SurviveEffects.Broadcast( SurviveEffects.RexLaser, from, Rotation.LookAt( beam ), ( a.HitFrames[pair + 1] - a.HitFrames[pair] ) / 60f, head.GameObject, true );
		}
		if ( ShowCones || !rex ) DebugOverlay.Line( from, stop, new Color( 1f, 0.15f, 0.1f, 0.95f ), tick, default, false );
		if ( trace.Hit && ( ShowCones || !rex ) ) DebugOverlay.Sphere( new Sphere( stop, a.Radius * metre ), new Color( 1f, 0.5f, 0.2f, 0.6f ), tick, default, false );

		// Everyone the beam passes within its width of (their middle or their feet), who it can see
		SurviveDamage.Targets( Scene, null, targets );
		float width = a.Radius * metre + 16f;
		foreach ( var target in targets )
		{
			var middle = SurviveDamage.Middle( target );
			if ( Distance( from, stop, middle ) > width && Distance( from, stop, target.WorldPosition ) > width ) continue;
			if ( !SurviveDamage.Clear( Scene, from, middle, GameObject, target ) ) continue;
			SurviveDamage.Deal( GameObject, target, a.Damage * tick, from, middle, false );
		}
	}

	/// <summary>
	/// The beam's way: the muzzle's heading as the clip turns it (from its bone's level side axis when the muzzle says so,
	/// <see cref="MuzzlePoint.HeadingFromSide"/>), pitched to come down at the attack target's distance (its middle), so
	/// the sweep crosses where they stand; with no target, the muzzle's own way.
	/// </summary>
	Vector3 BeamWay( SkinnedModelRenderer head, SurviveAttack a, Vector3 from, Vector3 way )
	{
		var flat = way.WithZ( 0 );
		if ( a.Muzzles is { Length: > 0 } muzzles && muzzles[0].HeadingFromSide && SurviveGuns.Axis( head, muzzles[0], System.Numerics.Vector3.UnitX, out var side ) )
			flat = Vector3.Cross( side, Vector3.Up );
		if ( flat.LengthSquared < 0.0001f ) flat = head.WorldRotation.Forward.WithZ( 0 );
		flat = flat.Normal;
		if ( !attackTarget.IsValid() ) return way.Normal;
		var aim = SurviveDamage.Middle( attackTarget );
		float distance = MathF.Max( ( aim - from ).WithZ( 0 ).Length, 1f );
		return ( flat * distance + Vector3.Up * ( aim.z - from.z ) ).Normal;
	}

	/// <summary>
	/// Which way a breath blows from <paramref name="mouth"/>: ahead within the attack's arc, and down at whom it is for. A
	/// guess: the game's head has no clip here to aim it with, and level it would pass over everyone, the mouth being 12 m up.
	/// </summary>
	Rotation BreathWay( SkinnedModelRenderer head, SurviveAttack a, Vector3 mouth )
	{
		float ahead = head.WorldRotation.Yaw();
		if ( !attackTarget.IsValid() ) return Rotation.FromYaw( ahead );
		var way = Rotation.LookAt( SurviveDamage.Middle( attackTarget ) - mouth ).Angles();
		float aside = Math.Clamp( MathX.DeltaDegrees( ahead, way.yaw ), -a.Arc * 0.5f, a.Arc * 0.5f );
		return Rotation.From( Math.Clamp( way.pitch, -20f, 60f ), ahead + aside, 0f );
	}

	/// <summary>How far <paramref name="point"/> is from the segment <paramref name="a"/>-<paramref name="b"/>.</summary>
	static float Distance( Vector3 a, Vector3 b, Vector3 point )
	{
		var ab = b - a;
		float length = ab.LengthSquared;
		float along = length > 0.0001f ? Math.Clamp( Vector3.Dot( point - a, ab ) / length, 0f, 1f ) : 0f;
		return point.Distance( a + ab * along );
	}

	/// <summary>
	/// One round or missile at <paramref name="target"/> from the attack's next muzzle. A gun fixed to the body (a round
	/// from a muzzle point) holds its fire while the target is well outside its arc: a machine that drives may have
	/// turned away, and the round would otherwise leave sideways or backwards through its own hull.
	/// </summary>
	void Fire( SkinnedModelRenderer head, SurviveAttack a, GameObject target )
	{
		var muzzle = Muzzle( head, a, roundsFired, out var forward );
		if ( a.Kind == AttackKind.Burst && a.Muzzles.Length > 0 && a.Arc < 360f && SurviveDamage.AngleTo( muzzle, forward, target.WorldPosition ) > a.Arc ) return;
		SurviveEffects.Broadcast( a.Kind == AttackKind.Missile ? SurviveEffects.MissileFlash( ProfileSet ) : SurviveEffects.GatlingFlash, muzzle, Rotation.LookAt( forward ) );
		if ( a.Kind == AttackKind.Missile ) SurviveGuns.Missile( this, null, a, muzzle, forward, target );
		else SurviveGuns.Round( this, null, muzzle, SurviveDamage.Middle( target ), a.Spread > 0 ? a.Spread : 2f, ( a.MaxRange + 10f ) * SoldierSettings.Metre, a.Damage, new Color( 1f, 0.85f, 0.4f, 0.9f ) );
	}

	/// <summary>Where round <paramref name="round"/> leaves from and its way: the attack's muzzle in turn on the head part, else the front of the head.</summary>
	static Vector3 Muzzle( SkinnedModelRenderer head, SurviveAttack a, int round, out Vector3 forward )
	{
		if ( SurviveGuns.Muzzle( head, a, round, out var position, out forward ) ) return position;
		forward = head.WorldRotation.Forward.WithZ( 0 ).Normal;
		return Eye( head );
	}

	/// <summary>Hurts everyone the attack reaches now (each once per attack, a breath every tick).</summary>
	void HitAll( SkinnedModelRenderer head, SurviveAttack a, float amount, float reach )
	{
		SurviveDamage.Targets( Scene, null, targets );
		var eye = Eye( head );
		foreach ( var target in targets )
		{
			if ( a.Kind != AttackKind.Breath && struck.Contains( target ) ) continue;
			if ( !Reaches( a, head, target, reach ) ) continue;
			var middle = SurviveDamage.Middle( target );
			var from = a.Kind == AttackKind.Shockwave ? NearestPart( target ) : eye;
			if ( a.Kind != AttackKind.Shockwave && !SurviveDamage.Clear( Scene, from, middle, GameObject, target ) ) continue;
			struck.Add( target );
			SurviveDamage.Deal( GameObject, target, amount, from, middle, a.Knockback );
		}
	}

	/// <summary>Whether the attack, from where the boss stands, reaches <paramref name="target"/> (within <paramref name="range"/> metres).</summary>
	bool Reaches( SurviveAttack a, SkinnedModelRenderer head, GameObject target, float range )
	{
		float metre = SoldierSettings.Metre;
		var forward = head.WorldRotation.Forward.WithZ( 0 ).Normal;
		var position = target.WorldPosition;
		switch ( a.Kind )
		{
			case AttackKind.Shockwave:
				return NearestPart( target ).WithZ( 0 ).Distance( position.WithZ( 0 ) ) <= range * metre && MathF.Abs( position.z - head.WorldPosition.z ) < 6f * metre;
			case AttackKind.Line:
			{
				var flat = ( position - head.WorldPosition ).WithZ( 0 );
				float along = Vector3.Dot( flat, forward );
				float across = MathF.Abs( Vector3.Dot( flat, Vector3.Cross( Vector3.Up, forward ) ) );
				return along > 0 && along <= range * metre && across <= a.Radius * metre + 16f;
			}
			case AttackKind.Burst:
			case AttackKind.Missile:
			case AttackKind.Beam:
			case AttackKind.Ram:
			case AttackKind.Taunt:
				// Anyone in its arc in front and in range, at any height (the line of sight is checked by the caller)
				return Distance( a, head, target ) <= range && SurviveDamage.InArc( a, SurviveDamage.AngleTo( head.WorldPosition, forward, position ) );
			case AttackKind.Breath:
			{
				var mouth = Eye( head );
				return mouth.Distance( SurviveDamage.Middle( target ) ) <= range * metre && SurviveDamage.AngleTo( mouth, forward, position ) <= a.Arc * 0.5f;
			}
			default:
				return Distance( a, head, target ) <= range
					&& SurviveDamage.InArc( a, SurviveDamage.AngleTo( head.WorldPosition, forward, position ) )
					&& MathF.Abs( position.z - head.WorldPosition.z ) < 6f * metre;
		}
	}

	/// <summary>Flat metres from the part the attack comes from (the nearest segment for a stamp, the head otherwise).</summary>
	float Distance( SurviveAttack a, SkinnedModelRenderer head, GameObject target )
	{
		var from = a.Kind == AttackKind.Shockwave ? NearestPart( target ) : head.WorldPosition;
		return from.WithZ( 0 ).Distance( target.WorldPosition.WithZ( 0 ) ) / SoldierSettings.Metre;
	}

	Vector3 NearestPart( GameObject target )
	{
		var best = Head.WorldPosition;
		float bestDistance = float.MaxValue;
		foreach ( var part in Parts )
		{
			if ( !part.IsValid() ) continue;
			float d = part.WorldPosition.Distance( target.WorldPosition );
			if ( d < bestDistance ) { bestDistance = d; best = part.WorldPosition; }
		}
		return best;
	}

	int beamPair;

	/// <summary>The attack debug shapes (cones, spheres, beam lines) show: with mgsv_ai_debug, or where no effect stands in for them (effects off).</summary>
	static bool ShowCones => SoldierSettings.Debug || !FoxEffectSettings.Enabled;

	/// <summary>Where it looks and breathes from: the front of its head part, at about its middle height.</summary>
	static Vector3 Eye( SkinnedModelRenderer head )
	{
		var bounds = Resource.CharacterStances.Of( head.Model );
		return head.WorldTransform.PointToWorld( new Vector3( bounds.Maxs.x * 0.8f, 0f, MathF.Max( bounds.Center.z, 20f ) ) );
	}

	void DrawCone( SkinnedModelRenderer head, SurviveAttack a, Color colour )
	{
		var mouth = Eye( head );
		var forward = head.WorldRotation.Forward.WithZ( 0 ).Normal;
		float length = a.Reach * SoldierSettings.Metre;
		foreach ( float yaw in new[] { -a.Arc * 0.5f, 0f, a.Arc * 0.5f } )
			DebugOverlay.Line( mouth, mouth + ( Rotation.FromYaw( yaw ) * forward ) * length + Vector3.Down * ( mouth.z - head.WorldPosition.z ), colour, 0.25f, default, false );
	}

	void Turn( Vector3 point )
	{
		if ( TurnRate <= 0 ) return;
		var flat = ( point - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared < 1f ) return;
		var want = Rotation.LookAt( flat.Normal, Vector3.Up );
		float angle = WorldRotation.Distance( want );
		if ( angle < 3f ) return;
		WorldRotation = Rotation.Slerp( WorldRotation, want, MathF.Min( 1f, TurnRate * Time.Delta / angle ) );
	}

	// The parts play the attack clip once, then their idle again (every client, from the synced action)
	int playedSerial;
	string oneShot;

	void AnimateParts()
	{
		if ( ActionSerial != playedSerial )
		{
			playedSerial = ActionSerial;
			oneShot = Action;
			foreach ( var part in Parts )
			{
				if ( !part.IsValid() || oneShot is null || !HasAnimation( part, oneShot ) ) continue;
				part.Sequence.Name = oneShot;
				part.Sequence.Looping = false;
				part.Sequence.Time = 0;
				part.Sequence.PlaybackRate = 1f;
			}
			return;
		}
		if ( mover.IsValid() || flyer.IsValid() ) { AnimateMachine(); return; }
		if ( oneShot is null ) return;
		foreach ( var part in Parts )
		{
			if ( !part.IsValid() || part.Sequence.Name != oneShot || !part.Sequence.IsFinished ) continue;
			part.Sequence.Name = MotionRoles.Idle;
			part.Sequence.Looping = true;
		}
	}

	/// <summary>
	/// A mover's loop between one-shots: its moving loop (<see cref="SurviveMover.Gait"/>: drive, walk or run) while the
	/// mover moves or pivots (at the mover's rate), else its idle; a chain's segments that no longer follow the head
	/// (<see cref="SurviveChain.Follows"/>) idle. A flyer's busier hover (<see cref="MotionRoles.Fly"/>) while it is after
	/// someone, else its calm one.
	/// </summary>
	void AnimateMachine()
	{
		bool drive = mover.IsValid() ? mover.Driving : flyer.IsValid() && flyer.Busy;
		var moving = mover.IsValid() ? mover.Gait ?? MotionRoles.Run : MotionRoles.Fly;
		for ( int i = 0; i < Parts.Count; i++ )
		{
			var part = Parts[i];
			if ( !part.IsValid() ) continue;
			if ( oneShot is not null && part.Sequence.Name == oneShot && !part.Sequence.IsFinished ) continue;
			bool on = drive && ( !chain.IsValid() || chain.Follows( i ) );
			var loop = on ? moving : MotionRoles.Idle;
			if ( part.Sequence.Name != loop && HasAnimation( part, loop ) )
			{
				part.Sequence.Name = loop;
				part.Sequence.Looping = true;
			}
			float rate = on && mover.IsValid() ? mover.DriveRate : 1f;
			if ( part.Sequence.PlaybackRate != rate ) part.Sequence.PlaybackRate = rate;
		}
	}

	static bool HasAnimation( SkinnedModelRenderer renderer, string name )
	{
		if ( renderer.Model is not { } model ) return false;
		for ( int i = 0; i < model.AnimationCount; i++ )
			if ( string.Equals( model.GetAnimationName( i ), name, StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}
}
