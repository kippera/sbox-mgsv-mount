using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Held up: a player who aims a gun at him from close by, before he has spotted them, makes him lay his gun down and raise
/// his hands. Told to (the use key) he lies on his face and stays there till a comrade finds him or the alarm is raised;
/// standing, he keeps his hands up only while somebody watches him. Left alone he lowers them and takes up his gun again, or
/// goes for his knife, as some do. The player's own machine says whom they aim at (<see cref="SoldierHoldUps"/>).
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>He has given up, until he is on his feet and armed again. Synced, with whether he lies down for it.</summary>
	[Sync( SyncFlags.FromHost )] public bool HeldUp { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HeldLying { get; set; }

	/// <summary>As long as it takes.</summary>
	const float Forever = 1e6f;

	/// <summary>How long unwatched before he lowers his hands, seconds: one who will fight, and one who won't.</summary>
	const float BraveWaits = 0.8f, MeekWaits = 4f;

	GameObject captor;
	Vector3 captorSeen;
	TimeSince sinceWatched;
	bool brave, stabbed;

	/// <summary>The gun he laid down, and its equip id while he is without it.</summary>
	GameObject laidGun;
	string laidEquip;

	/// <summary>Somebody aims at him (<see cref="SoldierHoldUps"/>), or keeps a gun on him once he has given up.</summary>
	[Rpc.Host( NetFlags.Unreliable )]
	internal void PointedAt( GameObject player )
	{
		if ( Grabbed || !player.IsValid() || player.GetComponent<PlayerController>() is not { } controller ) return;
		if ( Rpc.Caller is not null && controller.Network.Owner is not null && controller.Network.Owner != Rpc.Caller ) return;
		float metres = player.WorldPosition.Distance( WorldPosition ) / SoldierSettings.Metre;
		if ( HeldUp )
		{
			if ( metres > SoldierHoldUps.Watching * 1.2f ) return;
			captor = player;
			captorSeen = player.WorldPosition;
			sinceWatched = 0;
			if ( reactionPlaying == MotionRoles.HandsLower ) Start( (MotionRoles.HandsRaise, 0f), (MotionRoles.HandsUp, Forever) );
			return;
		}
		if ( metres > SoldierSettings.HoldUpRange * 1.2f || Health <= 0 || KnockedOut || Reacting || Following || IsSeated ) return;
		if ( Awareness == SoldierAwareness.Spotted || Phase >= SoldierPhase.Evasion || GetDisposition( player ) != Disposition.Hostile || !HasSequenceSafe( MotionRoles.HandsUp ) ) return;
		GiveUp( player );
	}

	void GiveUp( GameObject player )
	{
		if ( Casualty is not null ) LetGo();
		LeaveSquad();
		captor = player;
		captorSeen = player.WorldPosition;
		sinceWatched = 0;
		brave = HasSequenceSafe( MotionRoles.Knife ) && Game.Random.Float() < SoldierSettings.HoldUpResist * SoldierRevenge.Resists;
		SpottedTarget = null;
		Awareness = SoldierAwareness.Relaxed;
		CheckPoint = null;
		CheckUrgent = CheckStartle = Checking = CheckReported = false;
		NoticeMeter = 0;
		Crouched = false;
		HeldLying = false;
		HeldUp = true;
		SoldierVoice.Say( this, Callouts.GiveUp );
		Start( (MotionRoles.HoldUp, 0f), (MotionRoles.HoldUpRise, 0f), (MotionRoles.HandsUp, Forever) );
		EndCurrentSchedule();
	}

	internal bool CanOrderDown => HeldUp && !HeldLying && Health > 0;

	[Rpc.Host]
	void OrderDown( GameObject player )
	{
		if ( !CanOrderDown || !player.IsValid() || player.WorldPosition.Distance( WorldPosition ) > 5f * SoldierSettings.Metre ) return;
		if ( reactionPlaying is not (MotionRoles.HandsUp or MotionRoles.HandsRaise or MotionRoles.HandsLower) ) return;
		captor = player;
		captorSeen = player.WorldPosition;
		HeldLying = Lying = true;
		Start( (MotionRoles.LieDown, 0f), (MotionRoles.LieHeld, Forever) );
	}

	/// <summary>Host, each thought: his gun goes down, and he sees whether he is still watched; the knife; his gun back.</summary>
	void UpdateHoldUp()
	{
		if ( reactionPlaying == MotionRoles.Knife ) { Stab(); return; }
		if ( !HeldUp )
		{
			if ( laidEquip is not null && !Reacting ) TakeGun();
			return;
		}
		// Down by the end of the first part (Ground Zeroes' clip goes on to raise his hands)
		if ( laidEquip is null && Gun is { Length: > 0 } gun && gun != SoldierArms.None && ( reactionPlaying != MotionRoles.HoldUp || inReaction > 2.9f ) )
		{
			laidEquip = gun;
			laidGun = DropGun( gently: true );
			if ( ShieldInHand ) DropHeavy( gently: true );
		}
		if ( reactionPlaying == MotionRoles.HandsUp && sinceWatched > ( brave ? BraveWaits : MeekWaits ) ) Start( (MotionRoles.HandsLower, 0f) );
	}

	/// <summary>The alarm is raised: up, whoever is watching. False while he is only just giving up.</summary>
	bool BreakHoldUp()
	{
		switch ( reactionPlaying )
		{
			case MotionRoles.LieHeld: Start( (MotionRoles.LieUpFast, 0f) ); return true;
			case MotionRoles.HandsUp or MotionRoles.HandsLower or MotionRoles.HandsRaise: Start( (MotionRoles.HandsDownFast, 0f) ); return true;
			case MotionRoles.LieUpFast or MotionRoles.HandsDownFast: return true;
			default: return false;
		}
	}

	/// <summary>A comrade has found him so (host).</summary>
	internal void Freed()
	{
		if ( reactionPlaying == MotionRoles.LieHeld ) Start( (MotionRoles.LieUp, 0f) );
		else if ( reactionPlaying is MotionRoles.HandsUp or MotionRoles.HandsLower or MotionRoles.HandsRaise ) Start( (MotionRoles.HandsDown, 0f) );
	}

	/// <summary>Hurt while he gives up. True when he has gone straight to getting up; standing, he flinches as anyone does, and it is over.</summary>
	bool StopYielding( GameObject attacker )
	{
		if ( Culprit( attacker ) is { } hunter ) { captor = hunter; captorSeen = hunter.WorldPosition; }
		if ( HeldLying )
		{
			Grunt( false );
			if ( reactionPlaying != MotionRoles.LieUpFast ) Start( (MotionRoles.LieUpFast, 0f) );
			return true;
		}
		HeldUp = false;
		return false;
	}

	/// <summary>On his feet again, after <paramref name="last"/> (his reaction has just ended).</summary>
	void EndHoldUp( string last )
	{
		HeldUp = HeldLying = false;
		if ( last == MotionRoles.HandsLower && brave && captor.IsValid() && IsLiveTarget( captor ) && captor.WorldPosition.Distance( WorldPosition ) < 2.5f * SoldierSettings.Metre )
		{
			stabbed = false;
			Start( (MotionRoles.Knife, 0f) );
			return;
		}
		// Let go by a comrade he only knows that somebody was there; else he is after whoever it was
		if ( last is MotionRoles.LieUp or MotionRoles.HandsDown ) RaisePhase( SoldierPhase.Evasion, captorSeen, radio: false );
		else if ( last != MotionRoles.Knife ) RaisePhase( SoldierPhase.Alert, captorSeen, radio: true );
	}

	/// <summary>The lunge (host): round to whoever held him up, and the blow where his arm is out.</summary>
	void Stab()
	{
		if ( !captor.IsValid() ) return;
		var to = ( captor.WorldPosition - WorldPosition ).WithZ( 0 );
		if ( inReaction < 0.85f )
		{
			if ( to.Length > 1f ) WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( to.Normal ), MathF.Min( 1f, Time.Delta * 8f ) );
			return;
		}
		if ( stabbed ) return;
		stabbed = true;
		// He has his man before him now, whether or not he got him
		RaisePhase( SoldierPhase.Alert, captor.WorldPosition, radio: true );
		if ( to.Length > 2f * SoldierSettings.Metre || Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), to ) > 50f || !FoxPerception.CanSee( this, EyePosition, CalculateAimPoint( captor ), captor ) ) return;
		if ( captor.GetComponentInParent<Component.IDamageable>() is not { } victim ) return;
		var tags = new TagSet();
		tags.Add( "melee" );
		tags.Add( "slash" );
		victim.OnDamage( new DamageInfo( SoldierSettings.KnifeDamage, GameObject, null ) { Origin = EyePosition, Position = CalculateAimPoint( captor ), Tags = tags, Impulse = to.Normal * 3000f } );
	}

	/// <summary>His gun back in his hands, if it still lies where he put it; else he draws his handgun.</summary>
	void TakeGun()
	{
		bool there = laidGun.IsValid() && laidGun.Root == laidGun && laidGun.WorldPosition.Distance( WorldPosition ) < 3f * SoldierSettings.Metre;
		Gun = there ? laidEquip : SoldierArms.Sidearm( Renderer?.Model?.ResourcePath, Faction == Factions.Ally );
		if ( there ) laidGun.Destroy();
		laidGun = null;
		laidEquip = null;
	}
}
