using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// The game's alert phases, as each soldier holds them: sneak (all calm), caution (something was up: rifle ready,
/// quicker to notice), evasion (you got away: search around where you were last known) and alert (combat). A soldier who
/// spots you radios it: every soldier of his side within <see cref="SoldierSettings.RadioRange"/> goes to alert and
/// learns where you are. Phases step down on the community-measured timers (alert 90 s from the last sighting, evasion
/// 60 s, caution 120 s; <see cref="SoldierSettings.PhaseScale"/> shortens them for testing).
/// </summary>
public enum SoldierPhase { Sneak, Caution, Evasion, Alert }

public sealed partial class MgsvSoldier
{
	/// <summary>His alert phase. Synced: clients pick his stance from it.</summary>
	[Sync( SyncFlags.FromHost )] public SoldierPhase Phase { get; set; }

	/// <summary>Where the enemy was last known to be (seen, heard of over the radio, or heard), while alert or searching.</summary>
	internal Vector3? LastKnown { get; private set; }

	/// <summary>Host: he has come to join a fight there: on his feet, he goes to alert and for it.</summary>
	internal Vector3? Hastens { get; set; }

	void MindHaste()
	{
		if ( Hastens is not { } where || IsSeated ) return;
		Hastens = null;
		RaisePhase( SoldierPhase.Alert, where, radio: false );
		EndCurrentSchedule();
	}

	TimeUntil phaseEnds;

	/// <summary>The game's phase lengths, seconds.</summary>
	public const float AlertSeconds = 90f, EvasionSeconds = 60f, CautionSeconds = 120f;

	static float Seconds( SoldierPhase phase ) => SoldierSettings.PhaseScale * phase switch
	{
		SoldierPhase.Alert => AlertSeconds,
		SoldierPhase.Evasion => EvasionSeconds,
		SoldierPhase.Caution => CautionSeconds,
		_ => 0f,
	};

	/// <summary>How long he holds a phase: following somebody he soon calms down, to come along.</summary>
	float Holds( SoldierPhase phase ) => Following ? MathF.Min( Seconds( phase ), FollowerCalms ) : Seconds( phase );

	/// <summary>Seconds left in this phase, for the debug overlay.</summary>
	internal float PhaseLeft => MathF.Max( 0, phaseEnds );

	/// <summary>
	/// Raises him to <paramref name="phase"/> (or restarts its timer) with the enemy last known at
	/// <paramref name="where"/>, and radios it on when <paramref name="radio"/> is set (<paramref name="call"/>: what he tells the
	/// command post, a <see cref="RadioLines"/> name).
	/// </summary>
	internal void RaisePhase( SoldierPhase phase, Vector3 where, bool radio, string call = RadioLines.Alert )
	{
		if ( phase < Phase || KnockedOut || Grabbed ) return;
		// Held up, only the alarm gets him back on his feet
		if ( HeldUp && ( phase != SoldierPhase.Alert || !BreakHoldUp() ) ) return;
		bool changed = phase != Phase;
		bool moved = LastKnown is not { } old || old.Distance( where ) > 4f * SoldierSettings.Metre;
		Phase = phase;
		phaseEnds = Holds( phase );
		LastKnown = where;
		// Following somebody he is theirs: no squad, no radio, no hunt
		if ( Following ) return;
		if ( phase >= SoldierPhase.Evasion ) SquadSystem.Enlist( this );
		if ( radio )
		{
			// The one who takes his side to alert calls it in
			if ( changed && phase == SoldierPhase.Alert ) SoldierRadio.Report( this, call );
			Radio( phase, where );
		}
		Squad?.Know( where );
		// Re-plan unless he is already fighting someone he can see, or his squad is handling it (it re-orders him itself)
		bool squadHandles = !changed && ActiveSchedule is SquadSchedule;
		if ( ( changed || moved ) && Awareness != SoldierAwareness.Spotted && !squadHandles ) EndCurrentSchedule();
	}

	/// <summary>Tells every soldier of his side in radio range.</summary>
	void Radio( SoldierPhase phase, Vector3 where )
	{
		float range = SoldierSettings.RadioRange * SoldierSettings.Metre;
		foreach ( var other in Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( other == this || !other.IsValid() || other.Faction != Faction || other.Health <= 0 ) continue;
			if ( other.WorldPosition.Distance( WorldPosition ) > range ) continue;
			other.RaisePhase( phase, where, radio: false );
		}
	}

	/// <summary>Counts the phase down, one step at a time, while nobody is in sight.</summary>
	void UpdatePhase()
	{
		if ( Phase == SoldierPhase.Sneak ) return;
		if ( Awareness == SoldierAwareness.Spotted )
		{
			// Seen now: alert holds its full length from the last sighting
			phaseEnds = Holds( SoldierPhase.Alert );
			return;
		}
		if ( phaseEnds > 0 ) return;

		Phase = Phase - 1;
		phaseEnds = Holds( Phase );
		SoldierRadio.Report( this, Phase switch { SoldierPhase.Evasion => Shelled ? RadioLines.MortarDone : RadioLines.Lost, SoldierPhase.Caution => RadioLines.SearchOver, _ => RadioLines.StandDown } );
		if ( Phase < SoldierPhase.Evasion )
		{
			if ( Phase == SoldierPhase.Caution && Squad is { } squad && ( squad.Leader == this || squad.Members.Count == 1 ) )
				SquadCallouts.Say( this, Callouts.AllClear );
			LeaveSquad();
		}
		if ( Phase <= SoldierPhase.Caution )
		{
			LastKnown = null;
			CheckPoint = null;
			CheckUrgent = false;
			if ( Awareness == SoldierAwareness.Suspicious ) Awareness = SoldierAwareness.Relaxed;
		}
		EndCurrentSchedule();
	}
}
