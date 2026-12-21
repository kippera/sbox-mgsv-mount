using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Where a burrowing creature (the Mimic) is: out, waiting buried as a lure, grabbing from under the floor, coming out,
/// or going back under.
/// </summary>
public enum BurrowState { Out, Buried, Emerging, Burying, Grabbing }

/// <summary>
/// The Mimic's burrow (a profile with <see cref="WandererProfile.Buried"/>). It starts buried, playing its lure loop: the
/// body under the floor, only the plant-like lure above it, and a box no bigger than the lure. Buried it sees nothing
/// and doesn't wander. Someone stepping within reach of its ground grab (<see cref="WandererProfile.GroundGrab"/>) is
/// grabbed from under the floor: it turns unseen to face them, a tendril shoots along the floor from the hole (the
/// clip baked as stored) and, if it catches them, holds on and bites until they pull away or it has held long enough;
/// then it comes out. Someone staying within <see cref="WandererProfile.WakeRange"/> out of reach for
/// <see cref="WandererProfile.LureWait"/>, a noise within <see cref="WandererProfile.WakeNoise"/> (gunshots; footsteps
/// too when it has no grab, or attacks are off) or a hit brings it out without grabbing, facing what woke it (a hit
/// doesn't drop it then, and cuts a grab short). Coming out plays its two emerge clips, then it goes for whoever woke
/// it, or to look at the noise. Back home and calm with nobody near, it burrows under again (two clips) and waits as
/// before. The ranges are ours: the game's rules are C++.
/// </summary>
public sealed partial class SurviveWanderer
{
	/// <summary>Out, buried, or on the way in or out. Synced: every client picks its animation (and its box) from it.</summary>
	[Sync( SyncFlags.FromHost )] public BurrowState Burrow { get; set; }

	/// <summary>Buried, grabbing from there, or going under: it only senses what comes close.</summary>
	internal bool Underground => Burrow is BurrowState.Buried or BurrowState.Burying or BurrowState.Grabbing;

	/// <summary>Buried and able to grab from there (host): it has a ground grab, its clip, and attacks are on.</summary>
	bool CanGroundGrab => Burrow == BurrowState.Buried && WandererSettings.Attack && Profile.GroundGrab is { } grab && HasSequence( grab.Role );

	// Host: since someone came within its wake range out of the grab's reach (the lure waits a moment for them)
	TimeSince sinceLured;
	bool lured;

	// Host: when coming out or going under is over
	TimeUntil burrowDone;

	/// <summary>The last stretch of going under: the body is below the floor, so a hit there brings it out as when buried.</summary>
	const float DeepUnder = 1.5f;

	/// <summary>At spawn (host): a burrowing creature starts buried, when its model has the lure.</summary>
	void StartBuried()
	{
		if ( IsProxy || !Profile.Buried || !HasSequence( MotionRoles.Lure ) ) return;
		Burrow = BurrowState.Buried;
	}

	/// <summary>Comes out, turned toward <paramref name="toward"/> (under the floor it turns unseen). Nothing when it is out.</summary>
	void Emerge( Vector3 toward )
	{
		if ( !Underground ) return;
		// A grab under way (a hit or an alarm cut it short) lets go
		if ( Burrow == BurrowState.Grabbing ) CancelAttack();
		var flat = ( toward - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared > 1f ) WorldRotation = Rotation.LookAt( flat.Normal, Vector3.Up );
		Burrow = BurrowState.Emerging;
		burrowDone = Profile.EmergeSeconds;
		Movement?.Stop();
		EndCurrentSchedule();
	}

	/// <summary>Goes back under where it stands (host); false when it can't (not a burrower, not out, someone near).</summary>
	internal bool StartBurying()
	{
		if ( Burrow != BurrowState.Out || !Profile.Buried || Mood != WandererMood.Calm || !HasSequence( MotionRoles.Lure ) ) return false;
		if ( AnyoneWithin( Profile.WakeRange * 1.5f ) ) return false;
		Burrow = BurrowState.Burying;
		burrowDone = Profile.BurySeconds;
		Movement?.Stop();
		return true;
	}

	/// <summary>Host, each think: coming out or going under ends on time.</summary>
	void UpdateBurrow()
	{
		if ( Burrow == BurrowState.Emerging && burrowDone <= 0 )
		{
			Burrow = BurrowState.Out;
			EndCurrentSchedule();
		}
		else if ( Burrow == BurrowState.Burying && burrowDone <= 0 ) Burrow = BurrowState.Buried;
	}

	/// <summary>
	/// Buried: no looking. Whoever comes within its wake range (across the ground, about level) is grabbed when within
	/// reach, else brings it out, at once or (with a grab ready) after they have lingered out of reach.
	/// </summary>
	void SenseBuried( float dt )
	{
		LastBand = "-";
		NoticeMeter = MathF.Max( 0, NoticeMeter - DrainRate * dt );
		float range = Profile.WakeRange * SoldierSettings.Metre;
		GameObject nearest = null;
		float best = float.MaxValue;
		foreach ( var player in players )
		{
			var target = player.GameObject;
			float distance = WorldPosition.WithZ( 0 ).Distance( target.WorldPosition.WithZ( 0 ) );
			if ( distance > range || distance >= best ) continue;
			if ( MathF.Abs( target.WorldPosition.z - WorldPosition.z ) > 2f * SoldierSettings.Metre ) continue;
			nearest = target;
			best = distance;
		}
		if ( nearest is null ) { lured = false; return; }
		sinceQuarrySensed = 0;
		lastKnownPosition = nearest.WorldPosition;
		NoticeMeter = 1;
		if ( CanGroundGrab )
		{
			var grab = Profile.GroundGrab;
			bool ready = !readyAt.TryGetValue( grab, out var at ) || at <= 0;
			if ( ready && best <= grab.MaxRange * SoldierSettings.Metre && IsLiveTarget( nearest ) )
			{
				lured = false;
				StartGroundGrab( grab, nearest );
				return;
			}
			if ( !lured ) { lured = true; sinceLured = 0; }
			if ( ready && sinceLured < Profile.LureWait ) return;
		}
		lured = false;
		Hunt( nearest );
	}

	/// <summary>Grabs from under the floor (host): faces <paramref name="target"/> unseen and lashes the tendril at them.</summary>
	void StartGroundGrab( SurviveAttack grab, GameObject target )
	{
		var flat = ( target.WorldPosition - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared > 1f ) WorldRotation = Rotation.LookAt( flat.Normal, Vector3.Up );
		Mood = WandererMood.Hunting;
		Quarry = target;
		InterestPoint = null;
		Burrow = BurrowState.Grabbing;
		StartAttack( grab, target );
	}

	/// <summary>
	/// Host, every frame while it grabs from under the floor: runs the grab (the tendril's blow, then the hold), and
	/// once it is over (missed, let go, or they got away) comes out facing whoever it went for.
	/// </summary>
	internal void UpdateGroundGrab()
	{
		if ( Burrow != BurrowState.Grabbing ) return;
		if ( Attacking ) UpdateAttack();
		if ( Attacking ) return;
		Emerge( Quarry.IsValid() ? Quarry.WorldPosition : lastKnownPosition );
	}

	/// <summary>Anyone it is hostile to within <paramref name="metres"/> (host; the last scan's players).</summary>
	bool AnyoneWithin( float metres )
	{
		float range = metres * SoldierSettings.Metre;
		foreach ( var player in players )
			if ( player.IsValid() && player.GameObject.WorldPosition.Distance( WorldPosition ) <= range ) return true;
		return false;
	}

	/// <summary>
	/// A hit while it is under the floor (host): it comes out rather than dropping, going for whoever hit it when it can
	/// tell (a player or NPC it is hostile to), else to look where the hit came from. False when it is out: the hit drops it.
	/// </summary>
	bool HitUnderground( in DamageInfo info )
	{
		bool deep = Burrow is BurrowState.Buried or BurrowState.Grabbing || ( Burrow == BurrowState.Burying && burrowDone <= DeepUnder );
		if ( !deep ) return false;
		var attacker = info.Attacker;
		var root = attacker.IsValid() ? attacker.GetComponentInParent<PlayerController>()?.GameObject ?? attacker.GetComponentInParent<BaseNpc>()?.GameObject : null;
		if ( root.IsValid() && root != GameObject && IsLiveTarget( root ) && GetDisposition( root ) == Disposition.Hostile )
		{
			sinceQuarrySensed = 0;
			lastKnownPosition = root.WorldPosition;
			NoticeMeter = 1;
			Hunt( root );
		}
		else Investigate( info.Origin.LengthSquared > 1f ? info.Origin : info.Position, urgent: true );
		return true;
	}

	// The box: only the lure's size while buried, the whole body otherwise (every client, from the synced state)
	BoxCollider hull;
	Vector3 hullCentre, hullScale;
	bool? hullLow;

	void UpdateHull()
	{
		bool low = Burrow is BurrowState.Buried or BurrowState.Grabbing;
		if ( hullLow == low ) return;
		if ( hull is null )
		{
			// On the root, or on the "Hull" child when the model has hitboxes (CharacterPrefab)
			hull = GetComponentInChildren<BoxCollider>();
			if ( !hull.IsValid() ) return;
			hullCentre = hull.Center;
			hullScale = hull.Scale;
		}
		if ( !hull.IsValid() ) return;
		hullLow = low;
		if ( low )
		{
			float height = Profile.LureHeight * SoldierSettings.Metre;
			hull.Center = new Vector3( 0f, 0f, height * 0.5f );
			hull.Scale = new Vector3( MathF.Min( hullScale.x, 20f ), MathF.Min( hullScale.y, 20f ), height );
		}
		else
		{
			hull.Center = hullCentre;
			hull.Scale = hullScale;
		}
	}

	// Animation: the lure loop while buried; coming out and going under each play their two clips in turn; the ground
	// grab plays its clip and holds its end (the tendril out along the floor) while it holds on
	static readonly string[] EmergeSteps = { MotionRoles.Emerge, MotionRoles.EmergeEnd }, BurySteps = { MotionRoles.Bury, MotionRoles.LureUp },
		GrabSteps = { MotionRoles.GroundGrab };
	BurrowState seenBurrow;
	int burrowStep;
	bool burrowStepStarted;

	/// <summary>Plays the burrow's clips; false when it is out (the usual animation picks).</summary>
	bool AnimateBurrow()
	{
		if ( Burrow != seenBurrow )
		{
			seenBurrow = Burrow;
			burrowStep = 0;
			burrowStepStarted = false;
		}
		if ( Burrow == BurrowState.Out ) return false;
		// No attack plays in or under the ground (the ground grab is a burrow step): one that was under way is dropped,
		// not played on coming out
		playedSerial = ActionSerial;
		oneShot = null;

		if ( Burrow == BurrowState.Buried )
		{
			// The lure coming up finishes first if the host's clock ran ahead
			if ( Renderer.Sequence.Name == MotionRoles.LureUp && !Renderer.Sequence.IsFinished ) return true;
			Play( MotionRoles.Lure, looping: true, restart: false );
			return true;
		}

		var steps = Burrow switch { BurrowState.Emerging => EmergeSteps, BurrowState.Grabbing => GrabSteps, _ => BurySteps };
		while ( burrowStep < steps.Length )
		{
			var step = steps[burrowStep];
			if ( !HasSequence( step ) ) { burrowStep++; burrowStepStarted = false; continue; }
			if ( !burrowStepStarted )
			{
				burrowStepStarted = true;
				Play( step, looping: false, restart: true );
				return true;
			}
			if ( Renderer.Sequence.Name == step && !Renderer.Sequence.IsFinished ) return true;
			burrowStep++;
			burrowStepStarted = false;
		}
		// Done before the host moves on: the last clip holds its end
		return true;
	}
}
