using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// The bait bottle (the game: "will attract and fixate wild animals"): a grazer or predator within its smell
/// (<see cref="MgsvSupportItem.BaitReach"/>) leaves what it was doing (a chase or a threat too, not a bite under way),
/// walks to a spot round the bottle and feeds there (grazes, or sniffs and fidgets) for as long as the bait lasts. While it
/// feeds it pays nobody any mind: people walking up, being seen, footsteps don't move it, and a predator goes for no one.
/// A gunshot close by or a hit still does: it bolts (or turns on whoever hit it), and a hurt animal won't come back to
/// the bait for a while. Rats, birds, D-Dog and the puppy aren't drawn (the game: only the larger animals answer it). Host only.
/// </summary>
public sealed partial class MgsvAnimal
{
	MgsvSupportItem lure;
	MgsvSupportItem failedLure;
	Vector3 lureSpot, lureAt;
	int lureWalks;
	TimeSince sinceHurt = 1e6f;
	TimeUntil nextBaitCheck;
	TimeUntil calmAfterBait;

	/// <summary>Feeding at a bait still drawing.</summary>
	public bool Lured => lure.IsValid() && lure.BaitActive;

	// The game: only the larger animals answer it (goats, sheep, zebras, wolves, the bear...); rats and birds ignore it
	bool Lurable => Profile.Kind is AnimalKind.Grazer or AnimalKind.Predator && !Flies
		&& sinceHurt > 20f && Health > MaxHealth * 0.25f;

	/// <summary>Its pace to the bait, of its walk.</summary>
	const float BaitPace = 0.55f;

	/// <summary>How far from the bottle it stands to feed (inches).</summary>
	float StandOff => ProfileSet.Contains( "bear" ) ? 1.6f * Metre
		: ProfileSet.Contains( "zebra" ) || ProfileSet.Contains( "horse" ) || ProfileSet.Contains( "donkey" ) ? 1.2f * Metre : 0.9f * Metre;

	/// <summary>From its look round, once a second: a bait within smell draws it.</summary>
	void SeekBait()
	{
		if ( nextBaitCheck > 0 ) return;
		nextBaitCheck = 1f;
		if ( Lured || !Lurable ) return;
		if ( State == AnimalState.Hunting && phase is HuntPhase.Attack or HuntPhase.Maul ) return;
		// Running (from a shot, a fire, someone close): it comes to the bait once it has calmed
		if ( State == AnimalState.Fleeing ) return;
		var bait = MgsvSupportItem.BaitNear( Scene, WorldPosition, except: failedLure );
		if ( bait is null ) return;
		if ( State == AnimalState.Hunting ) { quarry = null; attack = null; attackName = null; }
		lure = bait;
		State = AnimalState.Calm;
		notice = 0;
		watched = null;
		interest = null;
		ClearRoutine();
		Movement?.Stop();
		lureWalks = 0;
		PickLureSpot();
		// The game's animals come to it very slowly
		routine.Enqueue( new Step( null, false, 60f, lureSpot, BaitPace ) );
	}

	/// <summary>A spot on a ring round the bottle, on the side it comes from, so a herd doesn't stand in one place.</summary>
	void PickLureSpot()
	{
		var bait = lure;
		lureAt = bait.WorldPosition;
		var from = ( WorldPosition - bait.WorldPosition ).WithZ( 0 );
		var dir = from.LengthSquared > 1f ? from.Normal : Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward;
		dir = Rotation.FromYaw( Game.Random.Float( -35f, 35f ) ) * dir;
		lureSpot = Movement?.ProjectPoint( bait.WorldPosition + dir * StandOff ) ?? bait.WorldPosition;
	}

	/// <summary>Calm while lured: on to the bait, then feeding there, facing it.</summary>
	void AtBait()
	{
		if ( RunStep() ) return;
		// The bottle rolled on: a new spot round it
		if ( lure.WorldPosition.Distance( lureAt ) > 1f * Metre ) PickLureSpot();
		if ( WorldPosition.WithZ( 0 ).Distance( lureSpot.WithZ( 0 ) ) > 1.5f * Metre )
		{
			// Walked for it and still not there (on a roof, over water, off its ground): it gives this bait up
			if ( ++lureWalks > 3 ) { failedLure = lure; lure = null; ClearRoutine(); Movement?.Stop(); return; }
			routine.Enqueue( new Step( null, false, 30f, lureSpot, BaitPace ) );
			return;
		}
		lureWalks = 0;
		if ( !TurnToward( lure.WorldPosition, 10f ) ) return;
		if ( HasClip( AnimalRoles.Graze ) )
		{
			if ( HasClip( AnimalRoles.GrazeStart ) ) routine.Enqueue( new Step( AnimalRoles.GrazeStart, false, 0f ) );
			routine.Enqueue( new Step( AnimalRoles.Graze, true, Game.Random.Float( 8f, 14f ) ) );
			if ( HasClip( AnimalRoles.GrazeEnd ) ) routine.Enqueue( new Step( AnimalRoles.GrazeEnd, false, 0f ) );
		}
		else if ( PickFidget() is { } fidget ) routine.Enqueue( new Step( fidget, false, 0f ) );
		routine.Enqueue( new Step( MotionRoles.Idle, true, Game.Random.Float( 1f, 3f ) ) );
	}

	/// <summary>Calm: true while it feeds at a bait (the routine is the bait's); when the bait runs out it calms back to its own.</summary>
	bool Feeding()
	{
		if ( Lured ) { AtBait(); return true; }
		if ( lure is not null )
		{
			lure = null;
			ClearRoutine();
			Movement?.Stop();
			notice = 0;
			calmAfterBait = 4f;
		}
		return false;
	}

	/// <summary>Not minding people: feeding, or just done.</summary>
	bool Fixated => Lured || calmAfterBait > 0;

	/// <summary>Hurt: off the bait, and it won't come back for a while.</summary>
	void Hurt()
	{
		sinceHurt = 0;
		lure = null;
	}
}
