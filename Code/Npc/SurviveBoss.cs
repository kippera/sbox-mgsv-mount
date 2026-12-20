using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// One of Survive's huge characters that stand as statues (Gluttony, Aerial, Lord of Dust), attacking from where it
/// stands (stage 3c). Its attacks are its set's <see cref="BossProfiles"/>: when someone on the player's side is where
/// an attack reaches (in front for a bite or a breath, behind for a tail sweep, close to any segment for a stamp) and it
/// is ready, it plays its clip (one-part statues) or warns and blows (Lord of Dust's chain, whose segments must keep
/// playing one idle to stay joined). A one-part statue turns slowly toward whoever is nearest between attacks. It looks
/// with a facing range and a line-of-sight trace, not the wanderers' cones (those need an NPC, and a statue isn't one).
/// It sits on the prefab root with no collider or body, so the parts' own ragdoll switches still drop them one by one;
/// it stops when its first part (the head of a chain) is gone. mgsv_ai_attack 0 turns it off.
/// </summary>
[Title( "Survive Boss" ), Category( "Metal Gear Survive" ), Icon( "warning" )]
public sealed class SurviveBoss : Component
{
	/// <summary>The motion set whose <see cref="BossProfiles"/> attacks it uses ("ssd_gluttony" ...).</summary>
	[Property] public string ProfileSet { get; set; }

	/// <summary>Its standing models: one, or a chain's segments head first.</summary>
	[Property] public List<SkinnedModelRenderer> Parts { get; set; } = new();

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
	int nextHit;
	TimeUntil nextTick, nextLook, nextAny;
	GameObject facing;

	SkinnedModelRenderer Head => Parts is { Count: > 0 } ? Parts[0] : null;

	protected override void OnStart()
	{
		// The parts as the prefab built them; if the references didn't come through, its renderers here and below,
		// head first (a chain's segments stand one behind the other, the head at the front)
		if ( Parts is { Count: > 0 } && Parts.TrueForAll( part => part.IsValid() ) ) return;
		var found = new List<SkinnedModelRenderer>( GetComponentsInChildren<SkinnedModelRenderer>( true, true ) );
		found.Sort( ( a, b ) => Front( b ).CompareTo( Front( a ) ) );
		Parts = found;
	}

	float Front( SkinnedModelRenderer part ) => part.GameObject == GameObject ? float.MaxValue : WorldTransform.PointToLocal( part.WorldPosition ).x;

	protected override void OnUpdate()
	{
		AnimateParts();
		if ( IsProxy ) return;
		var head = Head;
		if ( !head.IsValid() ) return;
		attacks ??= BossProfiles.Find( ProfileSet );
		if ( attacks is null ) return;

		if ( attack is not null ) { UpdateAttack( head ); return; }
		if ( !WandererSettings.Attack ) return;
		if ( Parts.Count == 1 && facing.IsValid() ) Turn( facing.WorldPosition );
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
		sinceAttack = 0;
		nextHit = 0;
		nextTick = 0;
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
		// A one-part statue keeps turning to its target through the windup
		if ( Parts.Count == 1 && attackTarget.IsValid() && t < a.FirstHit - 0.3f ) Turn( attackTarget.WorldPosition );

		switch ( a.Kind )
		{
			case AttackKind.Breath:
				if ( t < a.Windup ) { if ( nextTick <= 0 ) { nextTick = 0.25f; DrawCone( head, a, new Color( 1f, 0.9f, 0.3f, 0.35f ) ); } }
				else if ( t < a.Windup + a.Duration && nextTick <= 0 )
				{
					nextTick = 0.25f;
					DrawCone( head, a, ProfileSet == "ssd_aerial" ? new Color( 0.6f, 0.85f, 1f, 0.6f ) : new Color( 0.6f, 0.5f, 0.35f, 0.6f ) );
					HitAll( head, a, a.Damage * 0.25f, a.Reach );
				}
				break;
			case AttackKind.Shockwave:
				if ( t < a.Windup && nextTick <= 0 )
				{
					nextTick = 0.25f;
					foreach ( var part in Parts )
						if ( part.IsValid() ) DebugOverlay.Sphere( new Sphere( part.WorldPosition, a.Reach * SoldierSettings.Metre ), new Color( 1f, 0.9f, 0.3f, 0.15f ), 0.25f, default, false );
				}
				else if ( t >= a.Windup && nextHit == 0 )
				{
					nextHit = 1;
					foreach ( var part in Parts )
						if ( part.IsValid() ) DebugOverlay.Sphere( new Sphere( part.WorldPosition, a.Reach * SoldierSettings.Metre ), new Color( 0.7f, 0.55f, 0.35f, 0.5f ), 0.5f, default, false );
					HitAll( head, a, a.Damage, a.Reach );
				}
				break;
			default:
				while ( nextHit < a.HitFrames.Length && t >= a.HitFrames[nextHit] / 60f )
				{
					nextHit++;
					HitAll( head, a, a.Damage, a.Reach );
				}
				break;
		}

		if ( t >= a.Seconds )
		{
			readyAt[a] = a.Cooldown * Game.Random.Float( 0.85f, 1.15f );
			nextAny = 1f;
			attack = null;
			attackTarget = null;
		}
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

	/// <summary>Where it looks and breathes from: the front of its head part, at about its middle height.</summary>
	static Vector3 Eye( SkinnedModelRenderer head )
	{
		var bounds = head.Model?.Bounds ?? default;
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
			}
			return;
		}
		if ( oneShot is null ) return;
		foreach ( var part in Parts )
		{
			if ( !part.IsValid() || part.Sequence.Name != oneShot || !part.Sequence.IsFinished ) continue;
			part.Sequence.Name = MotionRoles.Idle;
			part.Sequence.Looping = true;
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
