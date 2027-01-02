namespace FoxEngine.Npc;

/// <summary>
/// The things a soldier can call out (stage 3c squads). The squad code says what to call; <see cref="SoldierVoice"/>
/// finds the game's own line for it, in the soldier's language, and plays it from him.
/// </summary>
public static class Callouts
{
	/// <summary>"Huh?" / "What was that?": the start at something (notice).</summary>
	public const string Notice = "notice";
	/// <summary>Spotted the enemy: "Contact!" / "Enemy spotted!".</summary>
	public const string Contact = "contact";
	/// <summary>"Cover me!".</summary>
	public const string CoverMe = "cover_me";
	/// <summary>"Moving!" / advancing.</summary>
	public const string Moving = "moving";
	/// <summary>Going round the side.</summary>
	public const string Flanking = "flanking";
	/// <summary>Laying down suppressing fire.</summary>
	public const string Suppressing = "suppressing";
	/// <summary>"Reloading!".</summary>
	public const string Reloading = "reloading";
	/// <summary>Throwing a grenade: "Grenade!".</summary>
	public const string GrenadeOut = "grenade_out";
	/// <summary>Lost sight of the enemy.</summary>
	public const string LostSight = "lost_sight";
	/// <summary>Searching ("Check over there").</summary>
	public const string Searching = "searching";
	/// <summary>Search over, standing down ("All clear").</summary>
	public const string AllClear = "all_clear";
	/// <summary>A squadmate went down.</summary>
	public const string ManDown = "man_down";
	/// <summary>The leader's order to the squad to advance / follow.</summary>
	public const string OrderAdvance = "order_advance";
	/// <summary>The leader's order to hold / take cover.</summary>
	public const string OrderHold = "order_hold";
	/// <summary>"Hey, wake up!", to a comrade knocked out.</summary>
	public const string WakeUp = "wake_up";
	/// <summary>He finds a comrade dead.</summary>
	public const string BodyFound = "body_found";
	/// <summary>To a comrade he finds held up.</summary>
	public const string WhatHappened = "what_happened";
	/// <summary>Coming to.</summary>
	public const string CameTo = "came_to";
	/// <summary>"Don't shoot!": held up.</summary>
	public const string GiveUp = "give_up";
	/// <summary>"Sniper!": shot at from far off.</summary>
	public const string Sniper = "sniper";
	/// <summary>Strangled; what he tells with a knife at his throat; and a comrade's "let him go!".</summary>
	public const string Choked = "choked", Talks = "talks", LetHimGo = "let_him_go";
	/// <summary>A grunt at being hit (stage 3d).</summary>
	public const string Hurt = "hurt";
	/// <summary>A cry at a hard hit: knocked down, a limb shot out from under him (stage 3d).</summary>
	public const string HurtBad = "hurt_bad";
}

/// <summary>
/// Plays a soldier's callout in his own language from the game's voice data. Until the voice pipeline exists this
/// does nothing; callers never depend on it playing (no line, no cooldown done, no error).
/// </summary>
public static partial class SoldierVoice
{
	/// <summary>Says <paramref name="callout"/> (a <see cref="Callouts"/> name) from <paramref name="soldier"/>, host side; true if a line played.</summary>
	public static bool Say( MgsvSoldier soldier, string callout ) => SayLine( soldier, callout );

	static partial void Play( MgsvSoldier soldier, string callout, ref bool played );

	static bool SayLine( MgsvSoldier soldier, string callout )
	{
		bool played = false;
		if ( soldier.IsValid() && !string.IsNullOrEmpty( callout ) ) Play( soldier, callout, ref played );
		return played;
	}
}
