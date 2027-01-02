namespace FoxEngine.Npc;

/// <summary>
/// When soldiers may call out (stage 3c): each callout has a cooldown for the soldier and one for his squad, and a squad
/// never says two lines within <see cref="SoldierSettings.CalloutGap"/>. The radio keeps its own (<see cref="SoldierRadio"/>).
/// The cooldown starts on the attempt, whether or not the voice pipeline had a line (<see cref="SoldierVoice"/>).
/// </summary>
internal static class SquadCallouts
{
	/// <summary>Personal and squad cooldowns per callout, seconds.</summary>
	static readonly Dictionary<string, (float Own, float Squad)> cooldowns = new()
	{
		[Callouts.Notice] = (8f, 0f),
		[Callouts.Contact] = (10f, 4f),
		[Callouts.CoverMe] = (6f, 3f),
		[Callouts.Moving] = (5f, 3f),
		[Callouts.Flanking] = (20f, 20f),
		[Callouts.Suppressing] = (10f, 6f),
		[Callouts.Reloading] = (8f, 0f),
		[Callouts.GrenadeOut] = (0f, 10f),
		[Callouts.LostSight] = (8f, 8f),
		[Callouts.Searching] = (0f, 20f),
		[Callouts.AllClear] = (0f, 60f),
		[Callouts.ManDown] = (0f, 5f),
		[Callouts.OrderAdvance] = (0f, 8f),
		[Callouts.OrderHold] = (0f, 8f),
	};

	/// <summary>True if the callout was allowed (and so attempted); <paramref name="attempted"/> callers act on that, not on a line playing.</summary>
	internal static bool Say( MgsvSoldier soldier, string callout, bool attempted = false )
	{
		if ( !soldier.IsValid() || soldier.Health <= 0 ) return false;
		var (own, squadCooldown) = cooldowns.GetValueOrDefault( callout, (5f, 3f) );
		if ( own > 0 && soldier.CalloutTimes.TryGetValue( callout, out var mine ) && mine < own ) return false;

		var squad = soldier.Squad;
		if ( squad is not null )
		{
			if ( squad.SinceCallout < SoldierSettings.CalloutGap ) return false;
			if ( squadCooldown > 0 && squad.CalloutTimes.TryGetValue( callout, out var theirs ) && theirs < squadCooldown ) return false;
		}
		soldier.CalloutTimes[callout] = 0;
		soldier.LastCallout = callout;
		soldier.SinceCallout = 0;
		if ( squad is not null )
		{
			squad.CalloutTimes[callout] = 0;
			squad.SinceCallout = 0;
		}
		bool played = SoldierVoice.Say( soldier, callout );
		return attempted || played;
	}
}
