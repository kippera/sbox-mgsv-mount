using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// Close combat on this machine: the player's keys, told to the host, which decides
/// (<see cref="MgsvSoldier.CqcBegin"/>, <see cref="MgsvSoldier.CqcAsk"/>); and every soldier in somebody's hands put in his
/// place late in the frame. Use lays hands on a soldier within reach (the one looked at says so; else the nearest). Holding
/// him: use held chokes him, a press of it puts the knife to him (again: away), attack throws him down the way they push, or
/// with the knife out kills him, jump lets him go. Those keys do nothing else meanwhile.
/// </summary>
internal sealed class SoldierCqc : GameObjectSystem<SoldierCqc>
{
	/// <summary>Use held this long is a hold, not a press, seconds.</summary>
	const float HoldTime = 0.3f;

	static readonly string[] Taken = { "use", "attack1", "attack2", "jump", "duck", "run", "reload", "SlotNext", "SlotPrev" };

	MgsvCloseCombat combat;
	PlayerController player;
	TimeSince sinceUse, sinceBusy = 10f;
	bool useHeld, useSpent;
	TimeUntil nextAsk, nextSteer, nextPlayerLook;
	bool steered;

	internal static SoldierCqc Of( Scene scene ) => scene?.GetSystem<SoldierCqc>();

	// Whoever has been given away under interrogation, marked on this player's screen for as long as he lives
	readonly HashSet<MgsvSoldier> marked = new();

	internal void Mark( MgsvSoldier soldier ) => marked.Add( soldier );

	void DrawMarks()
	{
		if ( marked.Count == 0 ) return;
		marked.RemoveWhere( s => !s.IsValid() || s.Health <= 0 );
		if ( marked.Count == 0 || SoldierSettings.MarkReach <= 0f || Scene.Camera is not { } camera || !camera.IsValid() ) return;
		using var painter = camera.BeginHud();
		float unit = Screen.Height / 1080f;
		foreach ( var soldier in marked )
		{
			var over = soldier.WorldPosition + Vector3.Up * ( soldier.EyeHeight + 20f );
			var to = over - camera.WorldPosition;
			if ( Vector3.Dot( to, camera.WorldRotation.Forward ) <= 0f ) continue;
			var at = camera.PointToScreenNormal( over ) * new Vector2( Screen.Width, Screen.Height );
			float metres = to.Length / SoldierSettings.Metre;
			// A triangle on its point, a little smaller far off
			float size = MathX.Lerp( 15f, 9f, Math.Clamp( metres / 80f, 0f, 1f ) ) * unit;
			painter.Fill = new Color( 0.95f, 0.22f, 0.12f, 0.85f );
			const int Rows = 8;
			for ( int i = 0; i < Rows; i++ )
			{
				float half = size * 0.6f * ( Rows - i ) / Rows;
				painter.Rect( new Rect( at.x - half, at.y - size + size * i / Rows, half * 2f, size / Rows + 0.5f ), default );
			}
			if ( ( at - new Vector2( Screen.Width, Screen.Height ) * 0.5f ).Length > Screen.Height * 0.12f ) continue;
			painter.TextStyle = new TextStyle( "Roboto", 15f * unit, Color.White.WithAlpha( 0.85f ) ) { Alignment = TextFlag.Center };
			painter.Text( $"{metres:0} m", new Rect( at.x - 60f * unit, at.y - size - 22f * unit, 120f * unit, 20f * unit ) );
		}
	}

	public SoldierCqc( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 4, Tick, "MGSV close combat" );
		Listen( Stage.StartFixedUpdate, 4, TakeKeys, "MGSV close combat keys" );
		Listen( Stage.UpdateBones, -1000, Place, "MGSV close combat places" );
	}

	/// <summary>A soldier was pressed (or is the nearest): the host is asked to start.</summary>
	internal void Begin( MgsvSoldier soldier, PlayerController by )
	{
		if ( !by.IsValid() || by.IsProxy || nextAsk > 0 || combat.IsValid() && combat.Busy ) return;
		nextAsk = 0.3f;
		// The press that got hold of him isn't one of the hold's
		useSpent = true;
		soldier.CqcBegin( by.GameObject, combat.IsValid() ? combat.Facing : by.EyeAngles.yaw );
	}

	void Tick()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( !player.IsValid() || player.IsProxy )
		{
			combat = null;
			if ( nextPlayerLook > 0 ) return;
			nextPlayerLook = 0.5f;
			player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
			if ( !player.IsValid() ) return;
		}
		DrawMarks();
		if ( !combat.IsValid() )
		{
			// Only where there is somebody to use it on
			if ( !Scene.GetAllComponents<MgsvSoldier>().Any() ) return;
			combat = AddTo( player );
		}

		MgsvSoldier held = null, near = null;
		float nearest = float.MaxValue;
		bool pressed = Input.Pressed( "use" ), down = Input.Down( "use" );
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( soldier.Grabbed && soldier.CqcPlayer == player.GameObject ) held = soldier;
			if ( !pressed || !soldier.CqcWithin( player ) ) continue;
			float far = soldier.WorldPosition.Distance( player.WorldPosition );
			if ( far < nearest ) (nearest, near) = (far, soldier);
		}
		combat.Follow( held );
		if ( !combat.Busy )
		{
			if ( !down ) useSpent = false;
			useHeld = false;
			// Nothing else under their eyes to use: whoever is beside or behind them
			if ( near is not null && player.UseInputControls && !player.Hovered.IsValid() ) Begin( near, player );
			return;
		}
		sinceBusy = 0;

		bool attack = Input.Pressed( "attack1" ), jump = Input.Pressed( "jump" );
		TakeKeys();
		if ( !held.IsValid() ) return;
		var wish = player.UseInputControls ? ( Rotation.FromYaw( player.EyeAngles.yaw ) * Input.AnalogMove.ClampLength( 1f ) ).WithZ( 0f ) : Vector3.Zero;
		combat.Steer( wish, player.ThirdPerson );
		Hold( held, wish, pressed, down, attack, jump );
		Hints();
		if ( combat.Role is not null && CqcMoves.Find( combat.Role ).Held && ( nextSteer <= 0 || steered != combat.Walking ) )
		{
			nextSteer = 0.05f;
			steered = combat.Walking;
			held.CqcSteer( combat.Yaw, steered );
		}
	}

	void Hold( MgsvSoldier held, Vector3 wish, bool pressed, bool down, bool attack, bool jump )
	{
		if ( !down )
		{
			bool tapped = useHeld && !useSpent;
			useHeld = useSpent = false;
			if ( tapped && combat.Role is (CqcMoves.Hold or CqcMoves.Drag) ) Ask( held, CqcMoves.Knife );
			else if ( tapped && combat.Role is CqcMoves.Knife ) Ask( held, CqcMoves.Hold );
			else if ( combat.Role is (CqcMoves.Choke or CqcMoves.ChokeStart) && nextAsk <= 0 ) Ask( held, CqcMoves.Hold );
		}
		else
		{
			if ( pressed ) { useHeld = true; sinceUse = 0; }
			if ( useHeld && !useSpent && sinceUse > HoldTime && combat.Role is (CqcMoves.Hold or CqcMoves.Drag) )
			{
				useSpent = true;
				Ask( held, CqcMoves.Choke );
			}
		}
		if ( combat.Role is CqcMoves.Hold or CqcMoves.Drag )
		{
			if ( attack ) Ask( held, wish.Length > 0.1f && Vector3.Dot( wish, Rotation.FromYaw( combat.Yaw ).Forward ) < 0f ? CqcMoves.SlamBack : CqcMoves.SlamFront );
			else if ( jump ) Ask( held, CqcMoves.LetGo );
		}
		else if ( combat.Role is CqcMoves.Knife && attack ) Ask( held, CqcMoves.KnifeKill );
	}

	void Ask( MgsvSoldier held, string role )
	{
		nextAsk = 0.2f;
		held.CqcAsk( role, combat.Yaw );
	}

	/// <summary>The keys close combat uses are nobody else's (the gun in hand, a jump, something to press).</summary>
	void TakeKeys()
	{
		if ( Scene.IsEditor || sinceBusy > 0.15f ) return;
		foreach ( var key in Taken ) Input.Clear( key );
	}

	void Hints()
	{
		if ( !SoldierSettings.CqcHints || Scene.Camera is not { } camera || !camera.IsValid() ) return;
		string use = Key( "use" ), attack = Key( "attack1" );
		string text = combat.Role switch
		{
			CqcMoves.Hold or CqcMoves.Drag => $"[{use}] Interrogate    [Hold {use}] Choke    [{attack}] Throw Down    [{Key( "jump" )}] Let Go",
			CqcMoves.Knife => $"[{attack}] Kill    [{use}] Put Knife Away",
			_ => null,
		};
		if ( text is null ) return;
		using var painter = camera.BeginHud();
		float size = Screen.Height * 0.019f;
		var line = new Rect( 0f, Screen.Height * 0.86f, Screen.Width, size * 2f );
		painter.TextStyle = new TextStyle( "Roboto", size, Color.Black.WithAlpha( 0.7f ) ) { Alignment = TextFlag.Center };
		painter.Text( text, new Rect( line.Left + 1.5f, line.Top + 1.5f, line.Width, line.Height ) );
		painter.TextStyle = new TextStyle( "Roboto", size, Color.White.WithAlpha( 0.9f ) ) { Alignment = TextFlag.Center };
		painter.Text( text, line );
	}

	static string Key( string action ) => Input.GetButtonOrigin( action ) is { Length: > 0 } key ? key.ToUpperInvariant() : action.ToUpperInvariant();

	void Place()
	{
		if ( Scene.IsEditor ) return;
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() ) soldier.PlaceCqc( combat );
	}

	static MgsvCloseCombat AddTo( PlayerController player )
	{
		if ( player.GetComponent<MgsvCloseCombat>() is { } there ) return there;
		var walk = player.GetComponent<Sandbox.Movement.MoveModeWalk>();
		var mode = player.AddComponent<MgsvCloseCombat>();
		mode.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		if ( walk.IsValid() )
		{
			mode.GroundAngle = walk.GroundAngle;
			mode.StepUpHeight = walk.StepUpHeight;
			mode.StepDownHeight = walk.StepDownHeight;
		}
		return mode;
	}
}
