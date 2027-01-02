using FoxEngine.Formats;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>A soldier with another while nothing is up (<see cref="SoldierChatter"/>): he goes over, faces him, and his hands talk along; and the salute.</summary>
public sealed partial class MgsvSoldier
{
	/// <summary>Metres between two who talk.</summary>
	internal const float TalkingDistance = 1.7f;

	/// <summary>The talk or relief he is in, and the player he salutes (host).</summary>
	internal SoldierMeeting Meeting { get; set; }
	internal GameObject Greeting { get; set; }
	internal TimeUntil NextChat { get; set; } = Game.Random.Float( 8f, 40f );
	internal TimeUntil NextGreeting { get; set; }

	/// <summary>Host: nothing is up with him, and he has nothing to do that can't wait.</summary>
	internal bool AtEase => Health > 0 && Awareness == SoldierAwareness.Relaxed && Phase == SoldierPhase.Sneak && CheckPoint is null && Squad is null && !Reacting
		&& !KnockedOut && !HeldUp && !Grabbed && !Lying && !IsSeated && !Following && !WorksSearchlight && Renderer.IsValid();

	/// <summary>Host: he stands guard somewhere rather than walking about.</summary>
	internal bool KeepsStill => Route is { Count: > 0 } route ? route.Count == 1 || route[RouteIndex % route.Count].Stops.Any( s => s.Forever ) : !Patrols;

	bool WorksSearchlight => SoldierSettings.Night && Searchlight is not null;

	/// <summary>Host: on the move.</summary>
	internal bool Walks => Movement.IsValid() && Movement.Status == MovementLayer.MovementStatus.Moving;

	internal void Interrupt() => EndCurrentSchedule();

	BaseSchedule SelectMeeting()
	{
		if ( Greeting is null && Meeting is null ) return null;
		if ( AtEase ) return GetSchedule<SoldierMeetingSchedule>();
		Greeting = null;
		return null;
	}

	/// <summary>Host: a gesture to go with what he says, when it is long enough for one.</summary>
	internal void Gesture( float seconds )
	{
		if ( ActionPlaying || seconds < 0.8f || Game.Random.Float() > 0.75f ) return;
		string role = Game.Random.Float() switch
		{
			< 0.3f => MotionRoles.TalkLean, < 0.55f => MotionRoles.TalkAnswer, < 0.7f => MotionRoles.TalkShort, < 0.8f => MotionRoles.TalkHand,
			< 0.9f => MotionRoles.TalkPoint, < 0.95f => MotionRoles.TalkGlance, _ => MotionRoles.TalkWipe,
		};
		if ( HasSequenceSafe( role ) ) PlayAction( role );
	}

	/// <summary>Host: each takes over what the other had to do.</summary>
	internal void TradePosts( MgsvSoldier other )
	{
		(Post, other.Post) = (other.Post, Post);
		(PostRotation, other.PostRotation) = (other.PostRotation, PostRotation);
		(Patrols, other.Patrols) = (other.Patrols, Patrols);
		(PatrolRoute, other.PatrolRoute) = (other.PatrolRoute, PatrolRoute);
		(Route, other.Route) = (other.Route, Route);
		(RouteIndex, other.RouteIndex) = (other.RouteIndex, RouteIndex);
		(MapPost, other.MapPost) = (other.MapPost, MapPost);
	}

	// The salute ---------------------------------------------------------------------------------------------------------

	const float SaluteHeld = 1.3f;
	internal static float SaluteLength => 65f / 60f + SaluteHeld + 138f / 60f;

	/// <summary>Host: the part of the salute due this long into it; null when it is over.</summary>
	internal static string SalutePart( float at ) => at < 65f / 60f - 0.1f ? MotionRoles.SaluteStart : at < 65f / 60f + SaluteHeld - 0.1f ? MotionRoles.Salute : at < SaluteLength ? MotionRoles.SaluteEnd : null;

	internal void PlaySalute( string part ) => PlayAction( part, part == MotionRoles.Salute ? SaluteHeld + 0.5f : 0f );

	/// <summary>Where his gun hung from his chest as his hand let go of it.</summary>
	global::Transform? hung;

	/// <summary>
	/// Every machine: saluting takes the hand his gun is in, so till it is back the gun hangs on his chest where it was
	/// (the games' soldiers have it on a sling).
	/// </summary>
	global::Transform Slung( global::Transform inHand )
	{
		float let = !ActionPlaying ? 0f : oneShot == MotionRoles.SaluteStart || oneShot == MotionRoles.Salute ? 1f
			: oneShot == MotionRoles.SaluteEnd ? 1f - Math.Clamp( ( sinceAction * 60f - 35f ) / 25f, 0f, 1f ) : 0f;
		if ( let <= 0f || !Renderer.TryGetBoneTransform( ChestBone, out var chest ) ) { hung = null; return inHand; }
		chest = chest.WithScale( 1f );
		hung ??= chest.ToLocal( inHand );
		return global::Transform.Lerp( inHand, chest.ToWorld( hung.Value ), let, true );
	}
}

/// <summary>With a comrade, or saluting the Boss.</summary>
public sealed class SoldierMeetingSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart() => AddTask( new SoldierMeetingTask() );
}

public sealed class SoldierMeetingTask : BaseTask
{
	SoldierMeeting meeting;
	TimeSince started, sinceMove;
	string part;
	bool going;

	protected override void OnStart()
	{
		started = 0;
		sinceMove = 10f;
		part = null;
		going = false;
		meeting = ( Npc as MgsvSoldier )?.Meeting;
		Npc.Movement?.Stop();
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		if ( meeting is null ) return Greet( soldier );
		if ( soldier.Meeting != meeting || meeting.Other( soldier ) is not { } other || !other.IsValid() ) return TaskResult.Success;
		var way = soldier.WorldPosition - other.WorldPosition;
		if ( soldier == meeting.Comer && !meeting.Met && way.Length > MgsvSoldier.TalkingDistance * SoldierSettings.Metre * 1.15f )
		{
			if ( sinceMove < 1f ) return TaskResult.Running;
			sinceMove = 0;
			going = true;
			soldier.Movement?.MoveTo( other.WorldPosition, MgsvSoldier.TalkingDistance * SoldierSettings.Metre, soldier.WalkSpeed );
			return TaskResult.Running;
		}
		if ( going )
		{
			going = false;
			soldier.Movement?.Stop();
		}
		soldier.TurnToward( other.WorldPosition );
		if ( meeting.Saluting ) Salute( soldier, meeting.SinceSalute );
		return TaskResult.Running;
	}

	void Salute( MgsvSoldier soldier, float at )
	{
		if ( MgsvSoldier.SalutePart( at ) is not { } now || now == part ) return;
		part = now;
		soldier.PlaySalute( now );
	}

	/// <summary>He comes to face the Boss, salutes, and goes back to what he was at.</summary>
	TaskResult Greet( MgsvSoldier soldier )
	{
		if ( !soldier.Greeting.IsValid() ) return TaskResult.Success;
		soldier.TurnToward( soldier.Greeting.WorldPosition );
		if ( started < 0.35f ) return TaskResult.Running;
		Salute( soldier, started - 0.35f );
		return started - 0.35f < MgsvSoldier.SaluteLength ? TaskResult.Running : TaskResult.Success;
	}

	protected override void OnEnd()
	{
		Npc.Movement?.Stop();
		if ( Npc is not MgsvSoldier soldier ) return;
		if ( meeting is null ) soldier.Greeting = null;
		// Pulled out of it: his hands drop what they were doing
		if ( soldier.RoutinePlaying && !soldier.AtEase ) soldier.StopAction();
	}
}
