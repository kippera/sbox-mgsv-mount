using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Being hurt (stage 3d), by the game's soldier numbers (Soldier2ParameterTables lifeParameterTable: life 2600, stamina
/// 3000, helmet 500, faint 50 s). The sandbox's damage is scaled to the game's per-hit values
/// (<see cref="SoldierSettings.DamageTaken"/>) and by where the round lands (the model's hitboxes,
/// <see cref="SoldierHitboxes"/>): the head kills, arms and legs take about half.
/// <list type="bullet">
/// <item>A helmet stops rounds lighter than <see cref="SoldierSettings.ArmourPierce"/> (sparks off the metal hitbox)
/// until it has soaked up its 500, then it comes off. Armour plate (the armoured soldiers, and body armour over the
/// chest) stops them for good; heavier rounds get through for less, explosions as usual.</item>
/// <item>Melee (fists, crowbar) takes stamina, not life: at none he is knocked down and lies out cold for the faint
/// time, then gets up groggy with his stamina back. Explosions take both.</item>
/// <item>Every hit turns him on whoever fired, with a grunt; he flinches by where he was hit (crouched or standing,
/// from the front or behind), or is knocked off his feet by a hard one and gets back up.</item>
/// </list>
/// Death leaves his ragdoll, pushed by the killing hit.
/// </summary>
public sealed partial class MgsvSoldier : Component.IDamageable
{
	public const float MaxStamina = 3000f;

	/// <summary>Damage (the game's units, after scaling) that knocks him off his feet: more than half his life in one go.</summary>
	const float KnockdownDamage = 1400f;

	/// <summary>Stamina: melee and blasts drain it; at none he is knocked out. Synced for the debug overlay.</summary>
	[Sync( SyncFlags.FromHost )] public float Stamina { get; set; } = MaxStamina;

	/// <summary>Out cold (stamina gone) until he gets up again. Synced.</summary>
	[Sync( SyncFlags.FromHost )] public bool KnockedOut { get; set; }

	/// <summary>On the ground: knocked down or out, until he is back on his feet. Synced for the hull.</summary>
	[Sync( SyncFlags.FromHost )] public bool Lying { get; set; }

	int deflected;
	float pendingStamina;
	Vector3 lastHitPosition, lastHitImpulse;
	TimeSince sinceGrunt = 10f, sinceWinded;

	/// <summary>Stamina back per second, from a few seconds after the last blow (awake).</summary>
	const float StaminaRecovery = 150f, StaminaRecoveryDelay = 5f;

	/// <summary>The reaction still to play after the current one: each part, and how long (0: its clip's length).</summary>
	readonly Queue<(string Role, float Seconds)> reactions = new();
	string reactionPlaying;
	float reactionLength;
	TimeSince inReaction;

	/// <summary>True while a hit reaction plays or he is down (host): no orders, no moving.</summary>
	internal bool Reacting => reactionPlaying is not null;

	/// <summary>
	/// Each round of a sandbox gun, before the volley is added up (host): one that glances off a helmet or armour plate
	/// does nothing (the plate's metal hitbox gave the sparks). Any round on a helmet knocks it flying, as in the game
	/// (the helmet takes the first hit); <see cref="SoldierSettings.ArmourPierce"/> decides whether it went through too,
	/// and so killed him.
	/// </summary>
	bool IDamageable.OnTraceAttack( in DamageInfo hit )
	{
		var tags = hit.Tags;
		if ( tags is null || tags.Has( "melee" ) || tags.Has( "explosion" ) ) return false;
		if ( tags.Has( ShieldTag ) )
		{
			TakeOnShield( hit );
			return false;
		}
		bool helmet = tags.Has( "helmet" ), armour = tags.Has( "armour" );
		if ( !helmet && !armour ) return false;
		if ( helmet ) LoseHelmet( hit.Position, ( hit.Position - hit.Origin ).Normal );
		// Heavy enough to go through: a hit to the head (it kills), or plate (softened in OnDamaging)
		if ( hit.Damage >= SoldierSettings.ArmourPierce ) return false;
		deflected++;
		hit.Damage = 0;
		return false;
	}

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		var info = e.DamageInfo;
		var tags = info.Tags;
		bool explosion = tags is not null && tags.Has( "explosion" );
		bool melee = !explosion && tags is not null && tags.Has( "melee" );
		float raw = e.AcceptedDamage;

		// The knife; otherwise whoever holds him does him no harm but by what they do to him
		if ( cqcKill ) return;
		if ( Grabbed && CqcPlayer.IsValid() && ( info.Attacker.IsValid() && info.Attacker.Root == CqcPlayer.Root || e.Instigator.IsValid() && e.Instigator.Root == CqcPlayer.Root ) )
		{
			e.AcceptedDamage = 0f;
			return;
		}

		if ( melee )
		{
			// The game's CQC: stamina, not life (unless he is already down)
			// (one blow is enough for a man with his hands up)
			pendingStamina += HeldUp ? MaxStamina : raw * SoldierSettings.MeleeStamina * ( tags.Has( "head" ) ? 1.5f : 1f );
			e.AcceptedDamage = KnockedOut ? raw * SoldierSettings.DamageTaken : 0f;
			return;
		}

		float scale = SoldierSettings.DamageTaken;
		if ( !explosion && tags is not null )
		{
			// A round that got through a helmet or plate: the head still kills, plate takes the edge off
			if ( tags.Has( "head" ) ) scale *= SoldierSettings.Headshot;
			else if ( tags.Has( "arm" ) ) scale *= 0.5f;
			else if ( tags.Has( "leg" ) ) scale *= 0.6f;
			if ( tags.Has( "armour" ) && !tags.Has( "head" ) ) scale *= 0.4f;
		}
		// Most of a blast in front of him is the shield's
		if ( explosion && ShieldFaces( info.Origin ) )
		{
			scale *= 0.3f;
			shieldStrain += SoldierSettings.ShieldBreak;
		}
		if ( explosion ) pendingStamina += raw * scale;
		e.AcceptedDamage = raw * scale;
	}

	/// <summary>Since a round or blast last reached him (host): under fire, he gets out of the open.</summary>
	internal TimeSince SinceShotAt { get; private set; } = 1e6f;

	/// <summary>Since a burn tick last reached him (host): ticks closer together than that are one fire.</summary>
	TimeSince sinceBurnHit = 1e6f;

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		SinceShotAt = 0;
		var info = damage.DamageInfo;
		lastHitPosition = info.Position;
		lastHitImpulse = info.Impulse ?? Vector3.Zero;
		lastHitHead = info.Tags is not null && info.Tags.Has( "head" );
		var hitter = damage.Instigator ?? info.Attacker;
		byPlayer = Culprit( hitter ) is { } culprit && culprit.IsValid() && culprit.GetComponentInParent<PlayerController>().IsValid();
		byVehicle = byPlayer && ( hitter.Root.GetComponent<MgsvVehicleDrive>().IsValid() || hitter.Root.GetComponent<MgsvVehicle>().IsValid() );
		float stamina = pendingStamina;
		int glanced = deflected;
		pendingStamina = 0;
		deflected = 0;
		if ( Health < 1f ) return; // dying: OnDeath leaves the ragdoll

		var tags = info.Tags;
		bool explosion = tags is not null && tags.Has( "explosion" );
		float hurt = damage.AcceptedDamage;
		if ( stamina > 0 )
		{
			Stamina = MathF.Max( 0f, Stamina - stamina );
			sinceWinded = 0;
		}
		if ( KnockedOut ) return; // out cold: he feels nothing more till he wakes
		// In somebody's hands he can only cry out
		if ( Grabbed )
		{
			if ( damage.AcceptedDamage > 0 ) Grunt( false );
			return;
		}
		// Shot at while he gives up: it's off (lying down he just gets up)
		if ( HeldUp && Stamina > 0 && StopYielding( damage.Instigator ?? info.Attacker ) ) return;

		bool front = Vector3.Dot( WorldRotation.Forward.WithZ( 0 ), ( info.Origin - WorldPosition ).WithZ( 0 ) ) >= 0f;
		if ( Stamina <= 0 )
		{
			KnockOut( front );
			return;
		}
		// Burning (a fire pool's or being alight, a tick at a time): only the first tick makes him react, the rest just take health,
		// or the flinch restarting each tick would pin him in the fire
		bool burn = tags is not null && tags.Has( "burn" );
		if ( burn )
		{
			bool burning = sinceBurnHit < 2f;
			sinceBurnHit = 0;
			if ( burning ) return;
		}
		// He knows where that came from: up, and on whoever did it
		Attacked( damage.Instigator ?? info.Attacker, info.Origin );
		bool hard = hurt >= KnockdownDamage || explosion && hurt + stamina >= 600f;
		if ( hurt > 0 || stamina > 0 ) Grunt( hard );
		if ( !Lying && ShieldInHand && MindShield( hurt > 0 || stamina > 0 ) ) return;
		if ( Lying ) return; // already knocked down: he gets up as he was going to
		React( tags, front, hard, glancedOnly: hurt <= 0 && stamina <= 0 && glanced > 0 );
	}

	/// <summary>Shot at from further than this, it's a sniper to him, metres.</summary>
	const float SniperDistance = 70f;

	/// <summary>Hit by <paramref name="attacker"/> from <paramref name="origin"/>: alert, and on them if they are an enemy.</summary>
	internal void Attacked( GameObject attacker, Vector3 origin )
	{
		var who = Culprit( attacker );
		if ( who.IsValid() && who != GameObject && who.WorldPosition.Distance( WorldPosition ) > SniperDistance * SoldierSettings.Metre && GetDisposition( who ) == Disposition.Hostile )
		{
			SquadCallouts.Say( this, Callouts.Sniper );
			SoldierRadio.Report( this, RadioLines.Sniped );
			if ( Faction != Factions.Ally && who.GetComponentInParent<PlayerController>().IsValid() ) SoldierRevenge.Sniped();
		}
		if ( who.IsValid() && who != GameObject && IsLiveTarget( who ) && GetDisposition( who ) == Disposition.Hostile )
			Spot( who );
		// A friend's stray round is no reason to raise the alarm
		else if ( Faction != Factions.Ally || !who.IsValid() || GetDisposition( who ) != Disposition.Friendly )
			RaisePhase( SoldierPhase.Alert, origin, radio: true, RadioLines.Attacked );
	}

	/// <summary>The person behind an attack: whoever is at a vehicle's guns, or at its wheel, when it was the vehicle.</summary>
	static GameObject Culprit( GameObject attacker )
	{
		if ( !attacker.IsValid() ) return null;
		if ( attacker.GetComponentInParent<PlayerController>() is { } player ) return player.GameObject;
		if ( attacker.GetComponentInParent<BaseNpc>() is { } npc ) return npc.GameObject;
		return attacker.Root.GetComponent<MgsvVehicleDrive>()?.Shooter ?? attacker.Root;
	}

	void Grunt( bool hard )
	{
		if ( sinceGrunt < 0.7f ) return;
		sinceGrunt = 0;
		SoldierVoice.Say( this, hard ? Callouts.HurtBad : Callouts.Hurt );
	}

	/// <summary>The flinch (or knock-down) for a hit, by where it landed and which way it came from.</summary>
	void React( TagSet tags, bool front, bool hard, bool glancedOnly )
	{
		bool Has( string tag ) => tags is not null && tags.Has( tag );
		bool left = Game.Random.Int( 1 ) == 0;
		if ( hard && !Crouched )
		{
			Lying = true;
			KnockDown( front, Game.Random.Float( 0.5f, 1.5f ) );
			return;
		}
		string role;
		if ( Crouched )
			role = glancedOnly ? ( front ? MotionRoles.CrouchHitFront : MotionRoles.CrouchHitBack )
				: Has( "arm" ) ? ( left ? MotionRoles.CrouchHitArmL : MotionRoles.CrouchHitArmR )
				: Has( "leg" ) ? MotionRoles.CrouchHitLeg
				: front ? MotionRoles.CrouchHitFront : MotionRoles.CrouchHitBack;
		else if ( ShieldInHand )
			role = !Has( "leg" ) ? MotionRoles.ShieldHit : left ? MotionRoles.ShieldHitLegL : MotionRoles.ShieldHitLegR;
		else
			role = glancedOnly ? MotionRoles.HitSmall
				: Has( "arm" ) ? ( left ? MotionRoles.HitArmL : MotionRoles.HitArmR )
				: Has( "leg" ) ? ( left ? MotionRoles.HitLegL : MotionRoles.HitLegR )
				: front ? ( left ? MotionRoles.HitFrontL : MotionRoles.HitFrontR ) : ( left ? MotionRoles.HitBackL : MotionRoles.HitBackR );
		Start( (role, 0f) );
	}

	/// <summary>
	/// Stamina gone: knocked off his feet (or put down <paramref name="by"/> a move of close combat), out cold for the faint
	/// time, then the slow get-up.
	/// </summary>
	void KnockOut( bool front, bool asleep = false, string by = null )
	{
		if ( by is not null || byPlayer ) PutDown( by is null && lastHitHead );
		if ( by is null && Grabbed ) ReleaseCqc();
		KnockedOut = true;
		this.asleep = asleep;
		bool onHisFace = HeldUp && HeldLying;
		HeldUp = HeldLying = false;
		Lying = true;
		Grunt( true );
		// Out of the fight: his squad calls him down; awake again, he is drawn back in like anyone else
		LeaveSquad( down: true );
		SpottedTarget = null;
		Awareness = SoldierAwareness.Relaxed;
		CheckPoint = null;
		Checking = false;
		float seconds = MathF.Max( 1f, SoldierSettings.FaintTime );
		// Thrown, he lies as the throw leaves him
		if ( CqcMoves.Find( by ) is { Then: { } lies } ) Start( (by, 0f), (lies, seconds), (lies == MotionRoles.Down ? MotionRoles.GetUp : MotionRoles.GetUpBack, 0f) );
		else if ( onHisFace ) Start( (MotionRoles.DownBack, seconds), (MotionRoles.GetUpBack, 0f) );
		else KnockDown( front, seconds );
	}

	/// <summary>Put out by gas: he doesn't know that anything happened.</summary>
	bool asleep;

	/// <summary>
	/// Off his feet (a hit from the front throws him on his back, one from behind on his face), lying there for
	/// <paramref name="seconds"/>, then the game's slow get-up from just that pose.
	/// </summary>
	void KnockDown( bool front, float seconds )
	{
		if ( front ) Start( (MotionRoles.KnockdownFront, 0f), (MotionRoles.Down, seconds), (MotionRoles.GetUp, 0f) );
		else Start( (MotionRoles.KnockdownBack, 0f), (MotionRoles.DownBack, seconds), (MotionRoles.GetUpBack, 0f) );
	}

	/// <summary>Plays a reaction (parts in order) from now, over whatever he was doing.</summary>
	void Start( params (string Role, float Seconds)[] parts )
	{
		reactions.Clear();
		foreach ( var part in parts )
			if ( HasSequenceSafe( part.Role ) ) reactions.Enqueue( part );
		Movement?.Stop();
		Crouched = Crouched && !Lying;
		if ( Lying ) InCover = false;
		reactionPlaying = null;
		NextReaction();
	}

	void NextReaction()
	{
		if ( !reactions.TryDequeue( out var part ) )
		{
			// Back on his feet: whatever he was doing is stale
			string last = reactionPlaying;
			bool woken = last is MotionRoles.WokenUp or MotionRoles.WokenUpBack;
			bool wasDown = woken || last is MotionRoles.GetUp or MotionRoles.GetUpBack;
			reactionPlaying = null;
			Lying = false;
			if ( Grabbed ) ReleaseCqc();
			if ( wasDown && KnockedOut )
			{
				KnockedOut = false;
				Stamina = MaxStamina;
				// He wakes knowing something happened, and says so; whoever woke him has told them already
				if ( !asleep || woken ) RaisePhase( SoldierPhase.Caution, WorldPosition, radio: !woken );
				if ( !woken )
				{
					SoldierVoice.Say( this, Callouts.CameTo );
					if ( !asleep ) SoldierRadio.Report( this, RadioLines.CameTo );
				}
			}
			if ( HeldUp ) EndHoldUp( last );
			// Let go of: he is after them
			else if ( last == CqcMoves.LetGo ) Attacked( captor, captorSeen );
			EndCurrentSchedule();
			return;
		}
		reactionPlaying = part.Role;
		reactionLength = part.Seconds > 0 ? part.Seconds : ActionLength( part.Role );
		inReaction = 0;
		CqcPart( part.Role );
		PlayAction( part.Role, part.Seconds );
	}

	/// <summary>Runs the reaction (host, each think); true while it holds him (no looking, no orders, no moving).</summary>
	bool UpdateReaction()
	{
		if ( !KnockedOut && Stamina < MaxStamina && sinceWinded > StaminaRecoveryDelay )
			Stamina = MathF.Min( MaxStamina, Stamina + StaminaRecovery * Time.Delta );
		if ( reactionPlaying is null ) return false;
		Movement?.Stop();
		// The next part a moment before this one ends, so the graph moves straight on
		if ( inReaction >= reactionLength - 0.1f ) NextReaction();
		return reactionPlaying is not null;
	}

	/// <summary>His helmet has been knocked off (synced, so every machine takes it off him).</summary>
	[Sync( SyncFlags.FromHost )] public bool HelmetLost { get; set; }

	/// <summary>Knocks his helmet off (host): it flies from his head, pushed the way the round went.</summary>
	void LoseHelmet( Vector3 at, Vector3 direction )
	{
		if ( HelmetLost ) return;
		HelmetLost = true;
		nextHitboxCheck = 0;
		ThrowHelmet( at, direction );
	}

	/// <summary>The helmet as a loose prop ("helmet.vmdl" below his model, <see cref="SoldierHelmetLoader"/>) where he wore it, flying.</summary>
	void ThrowHelmet( Vector3 at, Vector3 direction )
	{
		var gear = SoldierHitboxes.For( Renderer?.Model?.ResourcePath );
		if ( gear?.HeadBone is null || !Renderer.TryGetBoneTransform( gear.HeadBone, out var head ) ) return;
		var model = Model.Load( $"{Renderer.Model.ResourcePath}/{SoldierHelmetLoader.ChildName}" );
		if ( model is null || model.IsError || model.Physics is null ) return;

		// A physics prop that doesn't collide with him (or any NPC), off the back of his head and up, tumbling
		var go = new GameObject( false, "mgsv_helmet" );
		go.WorldTransform = head.WithScale( 1f );
		go.AddComponent<ModelRenderer>().Model = model;
		var push = direction.WithZ( 0 ).Normal * Game.Random.Float( 90f, 150f ) + Vector3.Up * Game.Random.Float( 90f, 130f );
		LooseDebris.Throw( go, model, push, Vector3.Random * 4f, 1.5f, ccd: true, from: GameObject );
	}

	/// <summary>
	/// With <see cref="HelmetLost"/> (every machine): the helmet body group goes to bare-headed, so his head is flesh
	/// again. Put back on in the inspector, it stays on (and the helmet is as good as new).
	/// </summary>
	void ApplyHelmetLost()
	{
		if ( !HelmetLost )
		{
			helmetTakenOff = false;
			return;
		}
		if ( !Renderer.IsValid() ) return;
		if ( helmetTakenOff )
		{
			// Put back on in the inspector: a fresh helmet
			if ( !IsProxy && SoldierHitboxes.SetFor( Renderer ).StartsWith( "helmet" ) ) HelmetLost = false;
			return;
		}
		var gear = SoldierHitboxes.For( Renderer.Model?.ResourcePath );
		if ( gear?.HelmetGroup is null || gear.HelmetOn is null ) return;
		helmetTakenOff = true;
		int current = Renderer.GetBodyGroup( gear.HelmetGroup );
		if ( current < 0 || current >= gear.HelmetOn.Length || !gear.HelmetOn[current] ) return;
		int bare = Array.FindIndex( gear.HelmetOn, on => !on );
		if ( bare >= 0 ) Renderer.SetBodyGroup( gear.HelmetGroup, bare );
	}

	bool helmetTakenOff;

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		// In a fight his squad sees him fall; alone, he is there to be found
		fellInSight = Squad is { } squad && squad.Members.Count > 1;
		// (one already out is counted)
		if ( byPlayer && !KnockedOut || cqcKill ) PutDown( lastHitHead && !cqcKill );
		LeaveSquad( down: true );
		base.OnDeath( e );
	}

	/// <summary>His ragdoll, from the pose he is in, pushed by the hit that killed him.</summary>
	protected override GameObject CreateRagdoll()
	{
		// His gun falls where it was (while his bones still say where that is)
		DropGun();
		DropHeavy();
		var body = Ragdoll.IsValid() ? Ragdoll.Spawn( lastHitPosition, lastHitImpulse ) : null;
		body ??= base.CreateRagdoll();
		SoldierCasualties.Fell( this, body, known: fellInSight );
		return body;
	}

	bool fellInSight, byPlayer, byVehicle, lastHitHead;

	/// <summary>Host: a player has put him down: they learn from it.</summary>
	void PutDown( bool head )
	{
		if ( Faction != Factions.Ally ) SoldierRevenge.Down( head, fought: Phase >= SoldierPhase.Alert && !Grabbed, byVehicle );
	}
}
