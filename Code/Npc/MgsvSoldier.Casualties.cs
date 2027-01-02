using FoxEngine.Formats;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>
/// Comrades down (<see cref="SoldierCasualties"/>). Whoever sees one goes to him: prods a man who was knocked out till he
/// gets up, gets one who was held up going again, and finds one dead. Then he radios it, and those near him search while
/// the rest of his side keep their eyes open.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>The comrade he is seeing to (host).</summary>
	internal Casualty Casualty { get; private set; }

	/// <summary>Seen to, to be reported at his next thought.</summary>
	Casualty found;
	TimeUntil nextBodyLook;

	void MindCasualties()
	{
		if ( found is { } report )
		{
			found = null;
			Report( report );
		}
		if ( Casualty is { } mine && ( !mine.Valid || mine.Handler != this || Awareness == SoldierAwareness.Spotted || Reacting || Following || IsSeated ) ) LetGo();
		if ( Casualty is not null || nextBodyLook > 0 ) return;
		nextBodyLook = Game.Random.Float( 0.3f, 0.5f );
		if ( SoldierSettings.BodySight <= 0 || Following || IsSeated || Reacting || Awareness == SoldierAwareness.Spotted || KeepsSearchlight() ) return;
		if ( SoldierCasualties.For( Scene ) is not { } down ) return;

		bool fighting = Phase == SoldierPhase.Alert && ( SinceShotAt < 12f || Squad is { } squad && squad.SinceSeen < 12f );
		foreach ( var casualty in down.All )
		{
			if ( casualty.Known || casualty.Soldier == this || casualty.Side != Faction || casualty.NotBefore > Time.Now || casualty.Busy || !casualty.Valid ) continue;
			if ( fighting && !casualty.Dead || !Sees( casualty ) ) continue;
			// While they hunt somebody, one dead is no news
			if ( casualty.Dead && Phase >= SoldierPhase.Evasion ) { casualty.Known = true; continue; }

			casualty.Handler = this;
			casualty.Tries = 0;
			Casualty = casualty;
			CheckPoint = null;
			CheckStartle = Awareness == SoldierAwareness.Relaxed;
			Awareness = SoldierAwareness.Suspicious;
			EndCurrentSchedule();
			return;
		}
	}

	bool Sees( Casualty casualty )
	{
		var eye = EyePosition;
		var at = casualty.Position + Vector3.Up * ( casualty.Dead || casualty.Soldier.Lying ? 10f : 45f );
		float metres = at.Distance( eye ) / SoldierSettings.Metre;
		if ( metres > SoldierSettings.BodySight * ( SoldierSettings.Night ? 0.5f : 1f ) ) return false;
		if ( metres > 2f && Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), ( at - eye ).WithZ( 0 ) ) > 55f ) return false;
		return FoxPerception.CanSee( this, eye, at, casualty.Object );
	}

	void LetGo()
	{
		if ( Casualty is { Reached: true } done && done.Handler == this && Awareness != SoldierAwareness.Spotted ) { SeenTo( done ); return; }
		if ( Casualty is { } casualty && casualty.Handler == this ) { casualty.Handler = null; casualty.NotBefore = Time.Now + 3f; }
		Casualty = null;
		if ( Awareness == SoldierAwareness.Suspicious && CheckPoint is null ) Awareness = SoldierAwareness.Relaxed;
	}

	/// <summary>Going to a comrade who is down; null when there is none, or no way to him.</summary>
	BaseSchedule SelectCasualty()
	{
		if ( Casualty is not { } casualty ) return null;
		if ( !casualty.Valid || casualty.Handler != this || Awareness == SoldierAwareness.Spotted ) { LetGo(); return null; }
		if ( ++casualty.Tries > 5 )
		{
			// He can't get there: a dead man is reported from where he is
			if ( casualty.Dead ) SeenTo( casualty );
			else
			{
				LetGo();
				casualty.NotBefore = Time.Now + 30f;
			}
			return null;
		}
		var tend = GetSchedule<SoldierCasualtySchedule>();
		tend.Startle = CheckStartle;
		CheckStartle = false;
		return tend;
	}

	/// <summary>Where he stands to reach him: beside one lying, before one standing.</summary>
	internal Vector3 BesideCasualty( Casualty casualty )
	{
		const float reach = 36f;
		var at = casualty.Position;
		var side = ( WorldPosition - at ).WithZ( 0 ).Normal;
		if ( !casualty.Dead )
		{
			var right = casualty.Soldier.WorldRotation.Right.WithZ( 0 ).Normal;
			side = !casualty.Soldier.Lying ? casualty.Soldier.WorldRotation.Forward.WithZ( 0 ).Normal : Vector3.Dot( side, right ) >= 0 ? right : -right;
		}
		var spot = at + side * reach;
		return Scene.NavMesh.GetClosestPoint( spot ) ?? spot;
	}

	internal void SeenTo( Casualty casualty )
	{
		casualty.Known = true;
		casualty.Handler = null;
		Casualty = null;
		found = casualty;
	}

	void Report( Casualty casualty )
	{
		if ( Awareness == SoldierAwareness.Suspicious && CheckPoint is null ) Awareness = SoldierAwareness.Relaxed;
		if ( Awareness == SoldierAwareness.Spotted || KnockedOut || HeldUp ) return;
		bool asleep = !casualty.Dead && !casualty.WasHeld;
		if ( casualty.Dead ) SoldierVoice.Say( this, Callouts.BodyFound );
		SoldierRadio.Report( this, casualty.Dead ? RadioLines.BodyFound : asleep ? RadioLines.Unconscious : RadioLines.HeldUp );

		// Someone did this: whoever is near hunts him, the rest of the side are told to watch out
		var where = casualty.Valid ? casualty.Position : WorldPosition;
		var near = asleep ? SoldierPhase.Caution : SoldierPhase.Evasion;
		float hunt = SoldierSettings.SquadRange * SoldierSettings.Metre, told = SoldierSettings.RadioRange * SoldierSettings.Metre;
		foreach ( var other in Scene.GetAllComponents<MgsvSoldier>().ToList() )
		{
			if ( other == this || !other.IsValid() || other.Faction != Faction || other.Health <= 0 ) continue;
			float distance = other.WorldPosition.Distance( WorldPosition );
			if ( distance <= told ) other.RaisePhase( distance <= hunt ? near : SoldierPhase.Caution, where, radio: false );
		}
		RaisePhase( near, where, radio: false );
	}

	/// <summary>A comrade's foot in his side (host): he stirs and gets up.</summary>
	internal void Wake()
	{
		if ( !KnockedOut || reactionPlaying is not (MotionRoles.Down or MotionRoles.DownBack) ) return;
		bool back = reactionPlaying == MotionRoles.DownBack;
		if ( !HasSequenceSafe( back ? MotionRoles.WokenUpBack : MotionRoles.WokenUp ) ) Start( (back ? MotionRoles.GetUpBack : MotionRoles.GetUp, 0f) );
		else if ( back ) Start( (MotionRoles.NudgedBack, 0f), (MotionRoles.WokenUpBack, 0f) );
		else Start( (MotionRoles.Nudged, 0f), (MotionRoles.WokenUp, 0f) );
	}
}

/// <summary>Over to a comrade who is down, and seeing to him.</summary>
public sealed class SoldierCasualtySchedule : BaseSchedule
{
	public bool Startle { get; set; }

	public override int Priority => SchedulePriorities.Alert;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not MgsvSoldier { Casualty: { Valid: true } casualty } soldier ) return;
		if ( Startle ) AddTask( new SoldierNoticeTask { Point = casualty.Position } );
		var spot = soldier.BesideCasualty( casualty );
		if ( soldier.WorldPosition.WithZ( 0 ).Distance( spot.WithZ( 0 ) ) > 16f )
			AddTask( new MoveToTask( spot, 10f ) { Speed = soldier.RunSpeed } );
		AddTask( new SoldierTendTask() );
	}

	protected override bool ShouldCancel() => Npc is not MgsvSoldier { Casualty: { Valid: true } };
}

/// <summary>Turns to him, and prods him (or gets him going); a dead man doesn't stir.</summary>
public sealed class SoldierTendTask : BaseTask
{
	TimeSince started;
	float length, contact;
	bool begun, touched;

	protected override void OnStart()
	{
		started = 0;
		begun = touched = false;
		Npc.Movement?.Stop();
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier { Casualty: { } casualty } soldier ) return TaskResult.Success;
		bool facing = soldier.TurnToward( casualty.Position );
		if ( !begun )
		{
			if ( !facing && started < 1.5f ) return TaskResult.Running;
			// He has been moved meanwhile: over to where he is now
			if ( soldier.WorldPosition.WithZ( 0 ).Distance( casualty.Position.WithZ( 0 ) ) > 80f ) return TaskResult.Failed;
			Begin( soldier, casualty );
			return TaskResult.Running;
		}
		if ( !touched && started >= contact )
		{
			touched = casualty.Reached = true;
			casualty.WasHeld = casualty.Soldier is { HeldUp: true };
			if ( casualty.Soldier is { HeldUp: true } held ) held.Freed();
			else if ( !casualty.Dead ) casualty.Soldier.Wake();
		}
		if ( started < length - 0.1f ) return TaskResult.Running;
		soldier.SeenTo( casualty );
		return TaskResult.Success;
	}

	void Begin( MgsvSoldier soldier, Casualty casualty )
	{
		begun = true;
		started = 0;
		bool held = casualty.Soldier is { HeldUp: true };
		string role = !held ? MotionRoles.WakeNudge : casualty.Soldier.Lying ? MotionRoles.HelpUpLying : MotionRoles.HelpUp;
		bool has = soldier.HasSequenceSafe( role );
		length = has ? soldier.ActionLength( role ) : 1.5f;
		// Ground Zeroes' sleeper stirs from the start of his comrade's clip
		contact = held || !has ? 1.2f : casualty.Dead || soldier.HasSequenceSafe( MotionRoles.Nudged ) ? MotionRoles.NudgeContact : 0f;
		if ( has ) soldier.PlayAction( role );
		// Over one who is dead he says nothing till he knows
		if ( !casualty.Dead ) SoldierVoice.Say( soldier, held ? Callouts.WhatHappened : Callouts.WakeUp );
	}
}
