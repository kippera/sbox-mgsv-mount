namespace FoxEngine.Npc;

/// <summary>What a soldier's eyes and rifle are on: nothing, a look (his head turns to it), or an aim (rifle and head).</summary>
public enum SoldierGaze { None, Look, Aim }

/// <summary>
/// Where a soldier looks and aims (stage 3c animation polish). The host picks a point each frame: the target he has
/// seen (aim), where he last knew you were while on alert (aim), the spot he is checking or the noise that startled
/// him (look). Every client turns it into the graph's aim, head and directional-walk parameters. While he walks in a
/// fight he keeps facing his target, so his legs strafe and back-pedal under the raised rifle.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>What he is looking or aiming at (<see cref="GazePoint"/>). Synced for the animation.</summary>
	[Sync( SyncFlags.FromHost )] public SoldierGaze Gaze { get; set; }

	/// <summary>The world point he looks or aims at. Synced for the animation.</summary>
	[Sync( SyncFlags.FromHost )] public Vector3 GazePoint { get; set; }

	/// <summary>Fastest he walks facing his target rather than his way (a little over the ready walk), inches per second.</summary>
	float StrafeSpeed => CautionSpeed * 1.6f;

	/// <summary>Picks what he looks or aims at (host).</summary>
	void UpdateGaze()
	{
		if ( Scoping && !SpottedTarget.IsValid() )
		{
			Gaze = SoldierGaze.Aim;
			GazePoint = ScopePoint();
		}
		else if ( SpottedTarget.IsValid() )
		{
			Gaze = SoldierGaze.Aim;
			GazePoint = TargetPoint;
		}
		else if ( Phase == SoldierPhase.Alert && LastKnown is { } known )
		{
			Gaze = SoldierGaze.Aim;
			GazePoint = known + Vector3.Up * 40f;
		}
		else if ( CheckPoint is { } point )
		{
			Gaze = SoldierGaze.Look;
			GazePoint = point + Vector3.Up * 20f;
		}
		else Gaze = SoldierGaze.None;
	}

	float moverTurnSpeed = -1;

	/// <summary>
	/// In a fight, walking no faster than <see cref="StrafeSpeed"/>: he faces what he aims at and the mover stops turning
	/// him toward his way (host). Running, or with nothing to aim at, the mover turns him as before.
	/// </summary>
	void UpdateFacing()
	{
		if ( Movement is not { } mover ) return;
		float speed = Animation.IsValid() ? Animation.MoveVelocity.WithZ( 0 ).Length : 0f;
		// Crouched he walks forward only (the game has no crouched strafe), so he faces his way
		bool strafe = SoldierSettings.Strafe && Gaze == SoldierGaze.Aim && !Crouched && speed > 5f && speed <= StrafeSpeed
			&& ( GazePoint - WorldPosition ).WithZ( 0 ).Length > 2f * SoldierSettings.Metre;
		if ( strafe )
		{
			if ( moverTurnSpeed < 0 ) moverTurnSpeed = mover.TurnSpeed;
			mover.TurnSpeed = 0;
			TurnToward( GazePoint, 2f );
		}
		else if ( moverTurnSpeed >= 0 )
		{
			mover.TurnSpeed = moverTurnSpeed;
			moverTurnSpeed = -1;
		}
	}

	/// <summary>Debug line: what he gazes at and the aim/head parameters sent to the graph.</summary>
	string GazeDebug => $"{Gaze} aim {aimWeight:0.0} y{aimYaw:0} p{aimPitch:0}  head {lookWeight:0.0} y{lookYaw:0} p{lookPitch:0}{( SoldierSettings.AimTest ? " TEST" : "" )}";

	// Graph parameters, smoothed on each client
	Vector2 smoothedMove;
	float aimWeight, aimYaw, aimPitch, lookWeight, lookYaw, lookPitch, shieldWeight, rocketWeight;

	/// <summary>Sets the directional-walk, aim and head parameters (every client, with the graph on).</summary>
	void AnimateGaze( Sandbox.Animation.GraphParameters parameters, bool crouchedStill, bool acting, bool start )
	{
		float blend = MathF.Min( 1f, Time.Delta * 25f );
		var velocity = Animation.IsValid() ? Animation.MoveVelocity.WithZ( 0 ) : Vector3.Zero;
		velocity = velocity.Normal * stride.Pace( velocity.Length );
		var local = WorldRotation.Inverse * velocity;
		// Strafing off: the walk is always forward at his speed, as before
		var move = SoldierSettings.Strafe ? new Vector2( local.x, local.y ) : new Vector2( velocity.Length, 0 );
		// The walks lie on a ring of their own speed: slower than that he still walks one of them (inside the ring
		// opposite ways would mix), and while he stops the last one fades out
		if ( start ) smoothedMove = move;
		else if ( moving ) smoothedMove = Vector2.Lerp( smoothedMove, move, blend );
		float pace = smoothedMove.Length;
		if ( pace > 0.01f && pace < Resource.SoldierGraphLoader.CautionSpeed ) smoothedMove *= Resource.SoldierGraphLoader.CautionSpeed / pace;
		parameters.Set( "move_x", smoothedMove.x );
		parameters.Set( "move_y", smoothedMove.y );

		var (yaw, pitch) = Angles( WorldPosition + Vector3.Up * MathF.Max( EyeHeight - 8f, 30f ) );
		bool aiming = SoldierSettings.Aim && Gaze == SoldierGaze.Aim && !crouchedStill && !acting && MathF.Abs( yaw ) < 100f;
		float turn = MathF.Min( 1f, Time.Delta * 6f );
		aimWeight = aimWeight.LerpTo( aiming ? 1f : 0f, turn );
		if ( aiming )
		{
			aimYaw = aimYaw.LerpTo( Math.Clamp( yaw, -60f, 60f ), turn );
			aimPitch = aimPitch.LerpTo( Math.Clamp( pitch, -60f, 50f ), turn );
		}
		// A shield or a launcher is held up whether or not he aims
		shieldWeight = shieldWeight.LerpTo( ShieldInHand && !IsSeated ? 1f : 0f, turn );
		rocketWeight = rocketWeight.LerpTo( LauncherInHand && !IsSeated ? 1f : 0f, turn );
		if ( !aiming && ( ShieldInHand || LauncherInHand ) )
		{
			aimYaw = aimYaw.LerpTo( 0f, turn );
			aimPitch = aimPitch.LerpTo( 0f, turn );
		}
		if ( SoldierSettings.AimTest )
		{
			// Sweep both layers through their range, whatever he is doing, to see whether the graph applies them
			float t = Time.Now;
			aimWeight = 1f; aimYaw = MathF.Sin( t * 0.7f ) * 55f; aimPitch = MathF.Sin( t * 1.1f ) * 45f;
			lookWeight = 1f; lookYaw = MathF.Sin( t * 0.9f ) * 65f; lookPitch = MathF.Sin( t * 1.3f ) * 30f;
			parameters.Set( "look", lookWeight ); parameters.Set( "look_yaw", lookYaw ); parameters.Set( "look_pitch", lookPitch );
		}
		// At a mounted machine gun he bends and stretches with it
		if ( IsSeated && MgsvVehicle.Manned( Seat ) is { } manned ) aimPitch = -manned.ShownElevation;
		parameters.Set( "aim", aimWeight );
		parameters.Set( "aim_shield", shieldWeight );
		parameters.Set( "aim_rocket", rocketWeight );
		parameters.Set( "aim_yaw", aimYaw );
		parameters.Set( "aim_pitch", aimPitch );

		// The head: s&box's angles (pitch positive down), clamped to what a neck does
		var (headYaw, headPitch) = Angles( WorldPosition + Vector3.Up * EyeHeight );
		bool looking = SoldierSettings.HeadLook && Gaze != SoldierGaze.None && !acting && MathF.Abs( headYaw ) < 110f;
		lookWeight = lookWeight.LerpTo( looking ? 1f : 0f, turn );
		if ( looking )
		{
			lookYaw = lookYaw.LerpTo( Math.Clamp( headYaw, -70f, 70f ), turn );
			lookPitch = lookPitch.LerpTo( Math.Clamp( headPitch, -40f, 35f ), turn ); // up positive (the graph turns it round for its look-at node)
		}
		if ( SoldierSettings.AimTest ) return;
		parameters.Set( "look", lookWeight );
		parameters.Set( "look_yaw", lookYaw );
		parameters.Set( "look_pitch", lookPitch );
	}

	/// <summary>Degrees from his facing to <see cref="GazePoint"/> seen from <paramref name="from"/>: yaw left positive, pitch up positive.</summary>
	(float Yaw, float Pitch) Angles( Vector3 from )
	{
		var d = WorldRotation.Inverse * ( GazePoint - from );
		if ( d.LengthSquared < 1f ) return (0f, 0f);
		float yaw = MathF.Atan2( d.y, d.x ) * 180f / MathF.PI;
		float pitch = MathF.Atan2( d.z, MathF.Sqrt( d.x * d.x + d.y * d.y ) ) * 180f / MathF.PI;
		return (yaw, pitch);
	}
}
