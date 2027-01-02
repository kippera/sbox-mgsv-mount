using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// A grab's hold pins whoever it caught (as the sandbox's barnacles do). The host keeps who is held
/// (<see cref="HeldTarget"/>), how far in front (<see cref="HoldDistance"/>) and for how long at most
/// (<see cref="HoldLimit"/>), all synced; it decides nothing else here. A held player's movement is simulated on their own
/// machine, so that machine pins them: each physics tick, while this wanderer holds them, their walking, jumping and
/// falling are stopped and they are pulled to the grab point, the given distance in front of the grabber at the height
/// they were caught. Their look and their weapon are left alone: they can still shoot the grabber, and any hurt makes
/// it let go (<see cref="CancelAttack"/>). Nothing needs undoing: the pin is only ever applied while the synced hold
/// says so, so it ends with the hold, when the grabber is removed (its updates stop, and the host lets go), and, as a
/// last resort, on the held machine once the hold has run a second past its longest. An NPC victim is carried
/// (<see cref="BaseNpc.StartCarry"/>: its mover lets go) and pulled to the same point by the host, through its body's
/// velocity. A held player
/// struggles free by pressing Jump, Use or Attack <see cref="GrabSettings.EscapePresses"/> times (counted on their
/// machine, reported to the host); the grabber then staggers and can't grab again for a while.
/// </summary>
public sealed partial class SurviveWanderer
{
	/// <summary>Whoever its grab holds (null when nobody). Synced: the held player's machine pins them.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject HeldTarget { get; set; }

	/// <summary>How far in front of it the held one is kept, inches. Synced.</summary>
	[Sync( SyncFlags.FromHost )] public float HoldDistance { get; set; }

	/// <summary>The longest the hold may last, seconds (the attack's <see cref="SurviveAttack.HoldMax"/>). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public float HoldLimit { get; set; }

	/// <summary>
	/// Bumped by every hold the host starts. Synced: a machine starts its pin's clock and the struggle count again on a
	/// new hold, also when the same one is caught again before the end of the last hold reached it.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int HoldSerial { get; set; }

	// Every machine: who this machine is pinning for this wanderer, since when, at what height, and the presses so far
	GameObject pinned;
	int pinnedSerial;
	TimeSince pinnedFor;
	float pinHeight;
	int presses;
	bool escapeSent;

	/// <summary>Past this the held machine stops pinning on its own, whatever the host says (a lost update).</summary>
	float PinLimit => ( HoldLimit > 0 ? HoldLimit : 5f ) + 1f;

	/// <summary>The grab lands on <paramref name="victim"/> (host): the hold starts.</summary>
	void BeginHold( GameObject victim, SurviveAttack a )
	{
		float metre = SoldierSettings.Metre;
		float distance = WorldPosition.WithZ( 0 ).Distance( victim.WorldPosition.WithZ( 0 ) );
		float least = 0.8f * metre;
		held = victim;
		sinceHold = 0;
		nextBite = a.Tick;
		Holding = true;
		HoldSerial++;
		HeldTarget = victim;
		HoldDistance = Math.Clamp( distance, least, MathF.Max( a.Reach * metre, least ) );
		HoldLimit = a.HoldMax;
		Movement?.Stop();
		if ( victim.GetComponent<BaseNpc>() is { } npc && npc != this ) npc.StartCarry( GameObject );
		if ( SoldierSettings.Debug ) Log.Info( $"{GameObject.Name}: {a.Name} holds {victim.Name} ({HoldDistance / metre:0.0} m in front, up to {a.HoldMax:0.#} s)" );
	}

	/// <summary>
	/// Lets go of whoever it holds (host; nothing when it holds nobody). Every way a hold ends comes here: held long
	/// enough, they got away or fell, struggled free, it was hurt (<see cref="CancelAttack"/>), removed or disabled.
	/// </summary>
	internal void ReleaseHold( string why )
	{
		if ( IsProxy ) return;
		var victim = held ?? HeldTarget;
		held = null;
		Holding = false;
		HeldTarget = null;
		if ( !victim.IsValid() ) return;
		if ( victim.GetComponent<BaseNpc>() is { } npc && npc != this ) npc.StopCarry( GameObject );
		if ( SoldierSettings.Debug ) Log.Info( $"{GameObject.Name}: lets go of {victim.Name} ({why})" );
	}

	/// <summary>The held player struggled free (their machine counted the presses): it lets go and staggers.</summary>
	[Rpc.Host]
	void BreakFree()
	{
		if ( held is null || !HeldTarget.IsValid() || GrabSettings.EscapePresses <= 0 ) return;
		// Only the held player's own machine may say so
		var owner = HeldTarget.Network.Owner;
		var caller = Rpc.Caller;
		if ( owner is not null ? caller != owner : caller is not null && !caller.IsHost ) return;
		ReleaseHold( "struggled free" );
		FinishAttack();
		Movement?.Stop();
		nextAnyAttack = MathF.Max( GrabSettings.StaggerSeconds, 0f );
		foreach ( var candidate in Profile.Attacks )
		{
			if ( candidate.Kind != AttackKind.Grab ) continue;
			if ( readyAt.TryGetValue( candidate, out var ready ) && ready > GrabSettings.RegrabSeconds ) continue;
			readyAt[candidate] = GrabSettings.RegrabSeconds;
		}
	}

	/// <summary>Where the held one is kept: in front of it at <see cref="HoldDistance"/>, at <paramref name="height"/>.</summary>
	Vector3 HoldPoint( float height ) => ( WorldPosition + WorldRotation.Forward.WithZ( 0 ).Normal * HoldDistance ).WithZ( height );

	/// <summary>
	/// Notes on this machine who the hold is on now (every machine; a new hold starts the count again). They are held at
	/// the height they were caught, or, caught in the air (a jump), no higher than the grabber's feet, so they aren't
	/// left hanging there.
	/// </summary>
	void TrackPin()
	{
		var target = Holding && HeldTarget.IsValid() ? HeldTarget : null;
		if ( target == pinned && ( target is null || pinnedSerial == HoldSerial ) ) return;
		pinned = target;
		pinnedSerial = HoldSerial;
		pinnedFor = 0;
		presses = 0;
		escapeSent = false;
		if ( target is null ) return;
		pinHeight = target.WorldPosition.z;
		if ( target.GetComponent<PlayerController>() is { IsProxy: false, IsOnGround: false } ) pinHeight = MathF.Min( pinHeight, WorldPosition.z );
	}

	/// <summary>The held player, when this machine simulates them and the pin is still in time; else null.</summary>
	PlayerController PinnedHere()
	{
		if ( !pinned.IsValid() || pinnedFor > PinLimit ) return null;
		var controller = pinned.GetComponent<PlayerController>();
		return controller.IsValid() && !controller.IsProxy ? controller : null;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		TrackPin();
		// A lunge goes at its clip's own pace
		if ( Networking.IsHost && attack is null && Fall == WandererFall.None ) stride.Step( this, MathF.Max( RunSpeed * 1.6f, 80f ), turns: true );

		if ( !IsProxy )
		{
			// A hold nothing runs any more (the attack was dropped without letting go) or long overdue
			if ( held is not null && ( attack is null || sinceHold > PinLimit ) )
			{
				ReleaseHold( "stale" );
				FinishAttack();
			}
			PullNpc();
		}

		var controller = PinnedHere();
		if ( controller is null || !controller.Body.IsValid() ) return;
		var offset = HoldPoint( pinHeight ) - pinned.WorldPosition;
		// Far from the grab point (teleported, respawned): not pulled across the map; the host lets go
		if ( offset.WithZ( 0 ).Length > HoldDistance + 1.5f * SoldierSettings.Metre ) return;
		controller.PreventGrounding( 0.1f );
		controller.WishVelocity = Vector3.Zero;
		controller.Body.Velocity = ( offset * GrabSettings.PullRate ).ClampLength( GrabSettings.PullSpeed );
	}

	/// <summary>
	/// An NPC it holds is pulled to the grab point (host: NPCs are the host's). Carried, it is a physics body, so it is
	/// pulled by its body's velocity as the sandbox's barnacles pull theirs (writing its position would be undone by
	/// physics), falling as it will; one with no body is moved.
	/// </summary>
	void PullNpc()
	{
		if ( !held.IsValid() || held.GetComponent<BaseNpc>() is not { } npc || npc == this ) return;
		var position = npc.WorldPosition;
		var offset = HoldPoint( position.z ) - position;
		if ( offset.Length > HoldDistance + 1.5f * SoldierSettings.Metre ) return;
		var pull = ( offset * GrabSettings.PullRate ).ClampLength( GrabSettings.PullSpeed );
		if ( npc.GetComponent<Rigidbody>() is { } body )
		{
			body.MotionEnabled = true;
			body.Velocity = pull.WithZ( body.Velocity.z );
		}
		else npc.WorldPosition = position + pull * Time.Delta;
	}

	/// <summary>The held player's machine, every frame: counts their struggling presses and tells the host when they are free.</summary>
	void UpdateStruggle()
	{
		TrackPin();
		if ( escapeSent || GrabSettings.EscapePresses <= 0 || PinnedHere() is null ) return;
		if ( Input.Pressed( "jump" ) || Input.Pressed( "use" ) || Input.Pressed( "attack1" ) ) presses++;
		if ( presses < GrabSettings.EscapePresses ) return;
		escapeSent = true;
		BreakFree();
	}

	protected override void OnDisabled()
	{
		ReleaseHold( "disabled" );
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		ReleaseHold( "removed" );
		base.OnDestroy();
	}
}
