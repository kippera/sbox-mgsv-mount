using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>What a squad member has been told to do (<see cref="SoldierSquad"/>).</summary>
public enum SquadRole { None, Hold, Suppress, Advance, Flank, Grenade, Search, Follow }

/// <summary>
/// A soldier's part in his squad (stage 3c): his role and its point, his cover, crouching, his magazine, the hand
/// signals he is about to give, and the squad debug overlay.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>Leads his squad when it forms (otherwise the member furthest back leads).</summary>
	[Property, Group( "Squad" )] public bool SquadLeader { get; set; }

	/// <summary>Behind cover (not just crouched in the open). Synced for the animation.</summary>
	[Sync( SyncFlags.FromHost )] public bool InCover { get; set; }

	/// <summary>Crouched: lower eye, lower hull. Synced for the animation and the hull.</summary>
	[Sync( SyncFlags.FromHost )] public bool Crouched { get; set; }

	/// <summary>His squad, host only (null when on his own).</summary>
	internal SoldierSquad Squad { get; set; }

	internal SquadRole Role { get; private set; }

	/// <summary>Where his role takes him (cover point near, search point, flank point), if anywhere.</summary>
	internal Vector3? OrderPoint { get; set; }

	/// <summary>His pair partner (the one who covers or follows).</summary>
	internal MgsvSoldier Partner { get; set; }

	/// <summary>He waits for the leader's hand signal until then (<see cref="Time.Now"/>).</summary>
	internal float ReleaseAt { get; set; }

	internal TimeSince SinceRole { get; private set; }

	/// <summary>Following a partner: how far off the partner's facing he covers, degrees (the game's group aim angles).</summary>
	internal float AimYaw { get; set; }

	/// <summary>The cover spot he is using, if any.</summary>
	internal CoverSpot? Cover { get; set; }

	/// <summary>Rounds left before he must reload.</summary>
	internal int Magazine { get; set; } = -1;

	/// <summary>The grenade throw he was told to make.</summary>
	internal GrenadePlan Grenade { get; set; }

	/// <summary>Hand signals the leader is about to give: the signal role and where it points.</summary>
	internal readonly Queue<(string Role, Vector3 At)> Gestures = new();

	/// <summary>The gesture playing now, for the debug overlay.</summary>
	internal string GestureNow { get; set; }

	/// <summary>Callout cooldowns of his own, and the last one he tried.</summary>
	internal readonly Dictionary<string, TimeSince> CalloutTimes = new();
	internal string LastCallout { get; set; }
	internal TimeSince SinceCallout { get; set; }

	/// <summary>Gives him a role (host); a change re-plans him.</summary>
	internal void SetRole( SquadRole role, Vector3? point = null, MgsvSoldier partner = null )
	{
		bool moved = point is { } p && ( OrderPoint is not { } o || o.Distance( p ) > 3f * SoldierSettings.Metre );
		Partner = partner;
		if ( role == Role && !moved ) return;
		Role = role;
		OrderPoint = point;
		SinceRole = 0;
		EndCurrentSchedule();
	}

	/// <summary>Ends what he is doing so he picks again (the leader's queued signals).</summary>
	internal void Replan() => EndCurrentSchedule();

	/// <summary>Settles into a role on his own (a bound or flank done) without re-planning: his schedule is ending anyway.</summary>
	internal void SettleRole( SquadRole role )
	{
		Role = role;
		OrderPoint = null;
		SinceRole = 0;
	}

	/// <summary>Out of his squad: <paramref name="down"/> when he was hit or is gone (a squadmate calls it).</summary>
	internal void LeaveSquad( bool down = false )
	{
		SquadFire.Release( this );
		SquadSystem.ReleaseClaim( this );
		Squad?.Remove( this, down );
		Squad = null;
		Role = SquadRole.None;
		OrderPoint = null;
		Partner = null;
		Gestures.Clear();
		Grenade = null;
		Cover = null;
		InCover = false;
		Crouched = false;
	}

	internal int FullMagazine => Style.Magazine > 0 ? Style.Magazine : Math.Max( 1, SoldierSettings.Magazine );

	/// <summary>His gun's reload: a sniper rifle has its own (TPP).</summary>
	string ReloadRole => IsSniper && HasSequenceSafe( MotionRoles.ReloadSniper ) ? MotionRoles.ReloadSniper : MotionRoles.Reload;

	/// <summary>Fires off his gun's last round: reload (the clip, a callout, his token handed on).</summary>
	internal void StartReload()
	{
		SquadFire.Release( this );
		SquadCallouts.Say( this, Callouts.Reloading );
		Magazine = FullMagazine;
		// Behind a shield there is no clip of it: he keeps down for as long
		if ( ShieldInHand ) nextRound = ActionLength( MotionRoles.Reload );
		else PlayAction( ReloadRole );
	}

	// Crouching ---------------------------------------------------------------------------------------------------

	float standingEye = -1;
	BoxCollider hull;
	Vector3 hullScale, hullCenter;
	int hullStance;

	/// <summary>Lowers his eye (host) and hull (every client, so shots pass over him) while crouched.</summary>
	void UpdateCrouch()
	{
		if ( standingEye < 0 ) standingEye = EyeHeight;
		if ( !IsProxy )
		{
			float want = IsSeated && !StandsManning ? ( SeatFiring ? 40f : SeatedEye ) : Crouched ? MathF.Min( standingEye, 36f ) : standingEye;
			if ( EyeHeight != want ) EyeHeight = want;
		}

		if ( hull is null )
		{
			hull = GetComponentInChildren<BoxCollider>();
			if ( hull is null ) return;
			hullScale = hull.Scale;
			hullCenter = hull.Center;
		}
		// Lying (knocked down or out) lower still
		int stance = Lying ? 2 : Crouched ? 1 : 0;
		if ( !hull.IsValid() || hullStance == stance ) return;
		hullStance = stance;
		float height = stance == 2 ? MathF.Min( hullScale.z, 16f ) : stance == 1 ? MathF.Min( hullScale.z, 40f ) : hullScale.z;
		hull.Scale = hullScale.WithZ( height );
		hull.Center = hullCenter.WithZ( stance > 0 ? height * 0.5f : hullCenter.z );
	}

	// Debug -------------------------------------------------------------------------------------------------------

	void DrawSquadDebug()
	{
		if ( Squad is not { } squad )
		{
			if ( SquadFire.Holds( this ) ) DebugOverlay.Text( WorldPosition + Vector3.Up * 100f, "FIRE", 14f, TextFlag.Center, Color.Red, 0f, false );
			return;
		}
		bool leader = squad.Leader == this;
		var text = $"sq{squad.Id}{( leader ? " ★" : "" )} {Role.ToString().ToLowerInvariant()}{( SquadFire.Holds( this ) ? " FIRE" : "" )} mag {Magazine}";
		if ( LastCallout is not null && SinceCallout < 2f ) text += $"\n» {LastCallout}";
		if ( GestureNow is not null ) text += $"\n✋ {GestureNow}";
		DebugOverlay.Text( WorldPosition + Vector3.Up * 100f, text, 14f, TextFlag.Center, leader ? Color.Yellow : Color.Cyan, 0f, false );

		if ( SquadFire.Holds( this ) ) DebugOverlay.Sphere( new Sphere( WorldPosition + Vector3.Up * 70f, 20f ), Color.Red, 0f, default, false );
		if ( Cover is { } cover )
		{
			DebugOverlay.Sphere( new Sphere( cover.Position, 8f ), cover.Low ? Color.Green : Color.Cyan, 0f, default, false );
			if ( cover.Peek is { } peek ) DebugOverlay.Line( cover.Position, peek, Color.Cyan, 0f, default, false );
		}
		if ( !leader && squad.Leader.IsValid() )
			DebugOverlay.Line( WorldPosition + Vector3.Up * 70f, squad.Leader.WorldPosition + Vector3.Up * 70f, new Color( 1f, 1f, 0.3f, 0.4f ), 0f, default, false );
		if ( Role == SquadRole.Flank && OrderPoint is { } flank )
			DebugOverlay.Sphere( new Sphere( flank, 14f ), Color.Magenta, 0f, default, false );
		if ( Grenade is { } plan ) plan.Draw( DebugOverlay );

		if ( leader && squad.LastKnown is { } known )
		{
			DebugOverlay.Line( known - Vector3.Left * 16f, known + Vector3.Left * 16f, Color.White, 0f, default, false );
			DebugOverlay.Line( known - Vector3.Forward * 16f, known + Vector3.Forward * 16f, Color.White, 0f, default, false );
			DebugOverlay.Text( known + Vector3.Up * 20f, $"still {squad.SinceAnchor.Relative:0}s, seen {squad.SinceSeen.Relative:0}s ago", 12f, TextFlag.Center, Color.White, 0f, false );
			foreach ( var claim in SquadSystem.Claims( Scene ) )
				DebugOverlay.Sphere( new Sphere( claim, 4f ), Color.Gray, 0f, default, false );
		}
	}
}
