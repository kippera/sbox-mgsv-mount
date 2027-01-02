using FoxEngine.Effects;
using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>Whether a wanderer is on its feet, falling out of a wormhole, or landing from that.</summary>
public enum WandererFall { None, Falling, Landing }

/// <summary>
/// Coming out of a wormhole (<see cref="DropFrom"/>): it tumbles down through the air, lands on its feet and is then about
/// as any other. The host moves it, off the navigation mesh until it is down; it sees, hears and attacks nothing meanwhile.
/// A kind without the game's clips for it falls as it stands. A hit in the air counts, but doesn't stop the fall.
/// </summary>
public sealed partial class SurviveWanderer
{
	/// <summary>Falling or landing. Synced: every client picks its animation from it.</summary>
	[Sync( SyncFlags.FromHost )] public WandererFall Fall { get; set; }

	/// <summary>How long it falls before it starts to land, seconds: the tumble is begun so that it ends where the landing starts.</summary>
	[Sync( SyncFlags.FromHost )] public float TumbleSeconds { get; set; }

	/// <summary>Which of the two tumbles it does.</summary>
	[Sync( SyncFlags.FromHost )] public bool TumbleMirrored { get; set; }

	/// <summary>Metres per second, each second.</summary>
	const float Gravity = 9.81f;

	/// <summary>Seconds into the landing at which its feet are down, and at which it may do as it likes (the clip's 109 frames run on into the idle's stance).</summary>
	const float FeetDown = MotionRoles.LandFrame / 60f, LandSeconds = 1.6f;

	// Host: from where to where, since when, and for how long
	Vector3 fallFrom, fallTo;
	TimeSince sinceFall;
	float fallSeconds;

	/// <summary>
	/// Host, before it is enabled: it starts at <paramref name="from"/> and falls to <paramref name="ground"/>, a point of the
	/// navigation mesh, which is its home then. Nothing for one that flies or waits under the floor.
	/// </summary>
	internal bool DropFrom( Vector3 from, Vector3 ground )
	{
		if ( Profile.Buried || Profile.Kind == WandererKind.Sentinel || from.z <= ground.z ) return false;
		if ( GetComponent<NavMeshAgent>( true ) is not { } agent ) return false;
		agent.Enabled = false;
		(fallFrom, fallTo) = (from, ground);
		fallSeconds = MathF.Sqrt( 2f * ( from.z - ground.z ) / ( Gravity * SoldierSettings.Metre ) );
		TumbleSeconds = MathF.Max( 0f, fallSeconds - FeetDown );
		TumbleMirrored = Game.Random.Int( 0, 1 ) == 1;
		sinceFall = 0;
		Fall = WandererFall.Falling;
		WorldPosition = from;
		return true;
	}

	bool offMesh;

	/// <summary>Each frame (the host moves it): down it goes, and back onto the navigation mesh once it is there.</summary>
	void UpdateFall()
	{
		if ( Fall == WandererFall.None )
		{
			// Whether it is on isn't told the other machines, one of which may be the host later
			if ( offMesh && GetComponent<NavMeshAgent>( true ) is { } own ) own.Enabled = true;
			offMesh = false;
			return;
		}
		offMesh = true;
		if ( IsProxy ) return;
		// The host that dropped it has left: it falls on from where it is
		if ( fallSeconds <= 0f && !DropFrom( WorldPosition, Scene.NavMesh?.GetClosestPoint( WorldPosition, 30f * SoldierSettings.Metre ) ?? WorldPosition ) )
		{
			Fall = WandererFall.None;
			EndCurrentSchedule();
			return;
		}
		float t = sinceFall;
		float share = fallSeconds > 0f ? MathF.Min( t / fallSeconds, 1f ) : 1f;
		if ( GetComponent<NavMeshAgent>( true ) is { Enabled: false } agent )
		{
			WorldPosition = Vector3.Lerp( fallFrom, fallTo, share ).WithZ( MathX.Lerp( fallFrom.z, fallTo.z, share * share ) );
			if ( share >= 1f )
			{
				agent.Enabled = true;
				// The game's own dust for a wanderer that lands from a jump
				SurviveEffects.Broadcast( SurviveEffects.WandererLanding, fallTo, WorldRotation );
			}
		}
		if ( t >= TumbleSeconds ) Fall = WandererFall.Landing;
		if ( t < TumbleSeconds + LandSeconds ) return;
		Fall = WandererFall.None;
		EndCurrentSchedule();
	}

	WandererFall seenFall;

	/// <summary>Plays the tumble and the landing (every client); false when it isn't coming out of a wormhole.</summary>
	bool AnimateFall()
	{
		bool begun = Fall != seenFall;
		seenFall = Fall;
		if ( Fall == WandererFall.None ) return false;
		// No attack is played out of a fall
		playedSerial = ActionSerial;
		oneShot = null;
		if ( !begun ) return true;
		bool landing = Fall == WandererFall.Landing;
		string motion = landing ? ( TumbleMirrored ? MotionRoles.Tumble2Land : MotionRoles.TumbleLand ) : TumbleMirrored ? MotionRoles.Tumble2 : MotionRoles.Tumble;
		if ( !HasSequence( motion ) )
		{
			Play( MotionRoles.Idle, looping: true, restart: false );
			return true;
		}
		Play( motion, looping: !landing, restart: true );
		// Begun part way round, so that it comes round to its first pose, the landing's, in time
		if ( !landing && Renderer.Sequence.Duration is > 0f and var round ) Renderer.Sequence.Time = ( round - TumbleSeconds % round ) % round;
		return true;
	}
}
