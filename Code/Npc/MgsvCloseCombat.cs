using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// The player's half of close combat (<see cref="MgsvSoldier.CqcBegin"/>), on their own machine only: which move they are at and
/// which way their body faces in it, for whatever draws that body (the clips are the player graph's actions of the same
/// names, <see cref="Resource.PlayerGraphLoader"/>). It is the controller's move mode meanwhile, and moves them as the move
/// goes, or at the hold's slow walk. <see cref="SoldierCqc"/> puts it on the player here and runs it.
/// </summary>
public sealed class MgsvCloseCombat : Sandbox.Movement.MoveModeWalk
{
	/// <summary>The move (<see cref="CqcMoves"/>' role, cqc_*), or null; and a count that changes as each starts.</summary>
	public string Role { get; private set; }
	public int Serial { get; private set; }

	/// <summary>Which way their body faces in it, degrees.</summary>
	public float Yaw { get; private set; }

	public bool Busy => Role is not null;

	internal MgsvSoldier Soldier { get; private set; }

	/// <summary>Which way the body faces outside it, told each frame by who draws one that doesn't face where the player looks.</summary>
	public void Faces( float yaw )
	{
		body = yaw;
		sinceBody = 0;
	}

	float body;
	RealTimeSince sinceBody = 10f;
	internal float Facing => sinceBody < 0.5f ? body : Controller.IsValid() ? Controller.EyeAngles.yaw : WorldRotation.Yaw();

	CqcMove move;
	int seen = -1;
	TimeSince since;
	Vector3 anchor, slip, push;
	float anchorYaw, slipYaw, slipTime;
	bool groundZeroes;

	/// <summary>Each frame, first: takes up the move the host has started, and lets one run out.</summary>
	internal void Follow( MgsvSoldier soldier )
	{
		if ( soldier.IsValid() && ( soldier != Soldier || soldier.CqcSerial != seen ) ) Begin( soldier );
		else if ( !soldier.IsValid() )
		{
			// Let go of him, or he's gone (killed): what they were doing in the hold is over, a move that ends itself goes on
			Soldier = null;
			seen = -1;
			if ( move is { Held: true } or { Role: CqcMoves.Grab } ) End();
		}
		if ( move is null ) return;
		bool ends = !move.Held && move.Role != CqcMoves.Grab;
		if ( ends && since > move.Frames( true, groundZeroes ) / 60f ) { End(); return; }
		if ( move.Held ) return;
		Yaw = Angles.NormalizeAngle( anchorYaw + move.Of( true, Share ).Yaw + slipYaw * MgsvSoldier.SlipLeft( since, slipTime ) );
	}

	float Share => since * 60f / move.Frames( true, groundZeroes );

	void Begin( MgsvSoldier soldier )
	{
		float facing = Busy ? Yaw : Facing;
		Soldier = soldier;
		seen = soldier.CqcSerial;
		move = CqcMoves.Find( soldier.CqcRole );
		Role = move?.Role;
		if ( move is null ) return;
		Serial++;
		since = 0;
		push = Vector3.Zero;
		groundZeroes = !soldier.HasSequenceSafe( MotionRoles.SignalGoL );
		if ( move.Held ) { Yaw = facing; return; }
		anchor = soldier.CqcAnchor;
		anchorYaw = soldier.CqcYaw;
		var from = Path( 0f );
		slip = ( WorldPosition - from ).WithZ( 0 );
		slipYaw = Angles.NormalizeAngle( facing - anchorYaw - move.PlayerFrom.Yaw );
		slipTime = MgsvSoldier.SlipTime( slip.Length );
		Yaw = facing;
	}

	void End()
	{
		move = null;
		Role = null;
		push = Vector3.Zero;
	}

	Vector3 Path( float share )
	{
		var place = move.Of( true, share );
		return anchor + Rotation.FromYaw( anchorYaw ) * new Vector3( place.Ahead, place.Left, 0f );
	}

	/// <summary>Holding him: where the keys push them, and which way they turn.</summary>
	internal void Steer( Vector3 wish, bool thirdPerson )
	{
		bool free = Role is CqcMoves.Hold or CqcMoves.Drag;
		push = free ? wish * CqcMoves.DragSpeed : Vector3.Zero;
		if ( !free ) return;
		// He is dragged backwards: seen from outside they turn their back to where they go
		float want = !thirdPerson ? Controller.EyeAngles.yaw : wish.Length > 0.1f ? Rotation.LookAt( -wish.Normal ).Yaw() : Yaw;
		float rate = ( thirdPerson ? 150f : 300f ) * Time.Delta;
		Yaw = Angles.NormalizeAngle( Yaw + Math.Clamp( Angles.NormalizeAngle( want - Yaw ), -rate, rate ) );
	}

	internal bool Walking => push.Length > 5f;

	public override int Score( PlayerController controller ) => move is not null ? 6 : -1000;

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input ) => move is not null ? push : base.UpdateMove( eyes, input );

	public override void AddVelocity()
	{
		var body = Controller.Body;
		if ( move is null || !Controller.IsOnGround || !body.MotionEnabled )
		{
			base.AddVelocity();
			return;
		}
		var go = push;
		if ( !move.Held )
		{
			float dt = MathF.Max( Time.Delta, 0.005f ), then = since + dt;
			var want = Path( then * 60f / move.Frames( true, groundZeroes ) ) + slip * MgsvSoldier.SlipLeft( then, slipTime );
			go = ( ( want - WorldPosition ).WithZ( 0 ) / dt ).ClampLength( 300f );
		}
		// (walk has set the vertical part to the ground's: only what is beyond it is kept)
		body.Velocity = go + Vector3.Up * ( body.Velocity.z - Controller.GroundVelocity.z ) + Controller.GroundVelocity;
	}
}
