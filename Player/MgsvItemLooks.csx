//
// What the items (MgsvItems.csx) look and sound like, on every machine: the cardboard box stood over him, the game's
// sounds and effects by their names, through the Fox Engine mount.
//

/// <summary>
/// Where the cardboard box is on a man who has the game's moves for it, from his feet and turned with him. The game's own box
/// clips carry the box along with him (a track of its own beside his bones, which the mount doesn't read); these are that
/// track's numbers, read from the clips offline, for The Phantom Pain's Snake:
///   - standing it is tipped a quarter turn over his head and back, held up in his hands, open behind him; crouched and lying
///     it stands on the ground around him; sliding it is upside down and he lies in it;
///   - the moves (on, off, the leap, getting up, up and down between standing and crouched) as keys along their time;
///   - walking, running and crawling it bobs and sways with his steps: each number is a mean and what his stride adds, by
///     where his two feet are to each other, so the box keeps step with the body drawn here whatever its graph blends
///     (within half an inch and a degree or so of the clips').
/// </summary>
public sealed class MgsvBoxPose
{
	/// <summary>How far ahead of his feet the box stands, crouched and lying (a box he leaves stands there).</summary>
	public const float Ahead = 11.8f;
	/// <summary>Coming off, it is seen this long: to the top of his throw (the clip lets it sink again, then takes it away).</summary>
	public const float OutShown = 0.3f;

	/// <summary>The model's origin from his feet, and its turn, both turned with him.</summary>
	public Vector3 Position;
	public Rotation Turn = Rotation.Identity;

	// Times, then ahead, left, up (inches) and the tip forward (degrees)
	static readonly float[] InT = { 0f, 0.067f, 0.267f, 0.367f, 0.55f };
	static readonly float[] InX = { 8.6f, 8.6f, 10f, 10.8f, 11.8f };
	static readonly float[] InZ = { 28.3f, 25.2f, 1.5f, 4.5f, 0f };
	static readonly float[] InP = { 0f, 0f, 0f, -7.1f, 0f };
	static readonly float[] OutT = { 0f, 0.083f, 0.183f, 0.233f, 0.3f, 0.5f, 0.55f };
	static readonly float[] OutX = { 11.8f, 12.5f, 13.6f, 13.5f, 12.8f, 11.2f, 12.1f };
	static readonly float[] OutZ = { 0f, 15.8f, 39.1f, 46.4f, 47.3f, 35.7f, 35.8f };
	static readonly float[] OutP = { 0f, -1.1f, -2.8f, -2.8f, -1.5f, 0.9f, -0.5f };
	static readonly float[] DiveT = { 0f, 0.067f, 0.117f, 0.15f, 0.2f, 0.25f, 0.3f, 0.433f, 0.533f, 0.667f };
	static readonly float[] DiveX = { -11.8f, -9.3f, -1.1f, 4.4f, 8.9f, 12.9f, 15.4f, 17.1f, 13.3f, 11.8f };
	static readonly float[] DiveZ = { 48.7f, 50.5f, 50.3f, 47.7f, 41.8f, 36.7f, 35.4f, 35.4f, 35.4f, 35.4f };
	static readonly float[] DiveP = { 88.7f, 109.2f, 137.6f, 154.2f, 170.7f, 178.7f, 180f, 180f, 180f, 180f };
	static readonly float[] LandT = { 0f, 0.067f, 0.2f, 0.267f, 0.3f, 0.333f, 0.367f, 0.383f, 0.4f, 0.417f, 0.433f, 0.483f, 0.533f, 0.6f, 0.717f, 0.817f, 0.933f, 1.083f };
	static readonly float[] LandX = { 11.8f, 8.5f, -7f, -12.2f, -8.9f, -2.5f, 5.9f, 8.7f, 11.5f, 13.8f, 15.7f, 17.9f, 13.7f, 5.1f, -1.2f, -5.8f, -9.7f, -11.8f };
	static readonly float[] LandZ = { 35.4f, 35.4f, 35.3f, 35.6f, 37.1f, 39.2f, 40.8f, 36.1f, 28.8f, 24.5f, 22.6f, 20f, 19.7f, 23.2f, 33.7f, 43.4f, 50.2f, 48.7f };
	static readonly float[] LandP = { 180f, 180f, 180f, 182.7f, 190.1f, 201.2f, 225.6f, 239.5f, 253.5f, 267.4f, 280.5f, 313.4f, 344.9f, 382.6f, 423.3f, 448.6f, 458.4f, 448.7f };
	static readonly float[] DownT = { 0f, 0.133f, 0.217f, 0.25f, 0.333f, 0.383f, 0.417f, 0.5f, 0.6f };
	static readonly float[] DownX = { -11.8f, -6.5f, 0.1f, 2.8f, 9f, 11.2f, 11.6f, 11.4f, 11.8f };
	static readonly float[] DownZ = { 48.7f, 46f, 39.5f, 32.8f, 11f, 3.4f, 1.8f, 5.1f, 0f };
	static readonly float[] DownP = { 88.7f, 79.3f, 58.4f, 45.7f, 12.9f, -0.8f, -5.8f, 1.7f, 0f };
	static readonly float[] UpT = { 0f, 0.067f, 0.133f, 0.167f, 0.217f, 0.283f, 0.333f, 0.383f, 0.5f };
	static readonly float[] UpX = { 11.8f, 11.4f, 10.2f, 9.3f, 6.2f, -2f, -7.6f, -10.3f, -11.8f };
	static readonly float[] UpZ = { 0f, 3.5f, 11.6f, 16.6f, 28.1f, 40.9f, 47.1f, 49.8f, 48.7f };
	static readonly float[] UpP = { 0f, 4.8f, 15.5f, 22.8f, 43.5f, 68.2f, 81.1f, 88.3f, 88.7f };
	static readonly float[] LieT = { 0f, 0.133f, 0.217f, 0.3f, 0.4f, 0.667f };
	static readonly float[] LieX = { 11.8f, 12.6f, 11.8f, 11f, 11.4f, 11.8f };
	static readonly float[] LieZ = { 0f, 5.9f, 5.2f, 1.9f, 0f, 0f };
	static readonly float[] LieP = { 0f, 12f, 1.9f, -8f, 2.2f, 0f };
	static readonly float[] SitT = { 0f, 0.133f, 0.25f, 0.417f, 0.517f, 0.667f };
	static readonly float[] SitX = { 11.8f, 11.8f, 12.6f, 11f, 11.4f, 11.8f };
	static readonly float[] SitZ = { 0f, 0.2f, 4.7f, 3.1f, 1.3f, 0f };
	static readonly float[] SitP = { 0f, 0.5f, 12f, -8f, 2.2f, 0f };

	// Moving. Six numbers a row: ahead, left, up, the tip forward, and leaning to the left turn and to the right (degrees).
	// The first row is the mean; the others go with s, t, s*s - t*t and 2*s*t, where s is how far the left foot is ahead of
	// the right and t how far above it, over the stride's own (the two numbers in front)
	static readonly float[] Walk = { 27.6f, 6.7f,
		-11.6f, -0.35f, 51.78f, 92.15f, 0.15f, 0.29f,
		0f, -0.37f, -0.18f, -0.65f, -1.11f, -0.94f,
		0f, -2.4f, -0.03f, -0.09f, -3.14f, -6.11f,
		0f, -0.02f, 0.31f, 1.23f, 0f, -0.04f,
		0f, -0.06f, 1.52f, 5.65f, -0.1f, -0.17f };
	static readonly float[] Run = { 40.3f, 16.7f,
		-5.18f, -0.08f, 49.78f, 97.95f, 0.07f, 0.42f,
		0f, 0.43f, -0.7f, -0.28f, 0.73f, 5.19f,
		0f, 0.11f, -1.14f, -0.91f, -5.51f, 0f,
		0f, 0f, 2.26f, 2.9f, 0f, -0.07f,
		0f, -0.1f, -1.34f, 1.06f, 0f, 0f };
	static readonly float[] LowWalk = { 21.4f, 4.8f,
		7.65f, -1.92f, 9.88f, -1.2f, -0.28f, -0.47f,
		-0.03f, 1.74f, 0.08f, -0.31f, 5.73f, 8.81f,
		-0.09f, 3.38f, 0.06f, 0.64f, 10.88f, 9.91f,
		1.67f, 0.13f, -0.11f, -4.24f, 1.16f, 0f,
		-0.34f, -0.08f, 1.31f, 3.11f, -0.34f, -0.35f };
	static readonly float[] LowRun = { 33.7f, 8.4f,
		7.93f, -1.66f, 16.83f, 8.07f, -3.6f, 0.09f,
		0.98f, 1.43f, -0.89f, -3.45f, 8.15f, 2.03f,
		0.67f, -0.67f, -1.09f, -1.63f, 9.63f, -2f,
		-0.47f, 0.33f, 0.44f, 0.09f, 0.16f, 0.14f,
		-0.04f, -0.01f, -1.37f, 1.6f, -0.25f, -0.29f };
	static readonly float[] Crawl = { 21.2f, 2.5f,
		10.13f, 0.61f, 0.59f, -0.56f, 0f, 0f,
		2.05f, -0.86f, -0.02f, -0.08f, 0.5f, -0.04f,
		-1.37f, 0.82f, -0.08f, 0.24f, -1.43f, 0.82f,
		3.25f, -0.3f, 0.75f, -0.85f, 0.41f, -0.1f,
		-0.47f, 0.11f, 1.04f, -1.05f, -0.24f, 0.03f };
	// The paces the clips walk and run at
	const float WalkPace = 49f, RunPace = 190f, LowWalkPace = 29f, LowRunPace = 129f;
	// The Citizen sits taller than Snake: the box this much up on it, crouched still
	const float OwnLookUp = 3f;

	// What places it now: a move (its number), a change of stance (10 on), or his stance (20 on)
	int from = -1;
	int stance;
	int change;
	TimeSince sinceChange;
	// Moving rather than still, 0 to 1
	float going;
	// From one to the next: where it was, how long that takes and how much is left
	Vector3 lastPosition;
	Rotation lastTurn = Rotation.Identity;
	float blend, blendLeft;
	RealTimeSince sinceMoved = 100f;

	/// <summary>
	/// Every frame it is drawn: his stance (0 to 2), pace, action and how long that has run, and his left foot from his right
	/// (turned with him).
	/// </summary>
	public void Move( int posture, float speed, string action, float time, Vector3 feet, bool ownLook )
	{
		// Not drawn for a while: nothing to go on from
		bool fresh = sinceMoved > 0.1f;
		sinceMoved = 0;
		float delta = Time.Delta;
		bool moving = speed > 10f;
		going = fresh ? ( moving ? 1f : 0f ) : Math.Clamp( going + ( moving ? delta : 0f - delta ) / 0.3f, 0f, 1f );

		// The graph's clips from one stance to the next are for standing still; moving it only blends
		if ( posture != stance )
		{
			change = 0;
			if ( !moving && !fresh )
			{
				if ( stance == 0 && posture == 1 ) change = 1;
				else if ( stance == 1 && posture == 0 ) change = 2;
				else if ( stance == 1 && posture == 2 ) change = 3;
				else if ( stance == 2 && posture == 1 ) change = 4;
			}
			stance = posture;
			sinceChange = 0;
		}
		if ( moving || fresh ) change = 0;

		int now = 20 + posture;
		var at = Vector3.Zero;
		var turn = Rotation.Identity;
		if ( action == "box_dive_slide" )
		{
			now = 3;
			at = new Vector3( Ahead, 0f, 35.4f );
			turn = Rotation.FromAxis( Vector3.Left, 180f );
		}
		else if ( action == "box_in" && time <= InT[InT.Length - 1] ) now = 1;
		else if ( action == "box_dive" ) now = 2;
		else if ( action == "box_dive_land" && time <= LandT[LandT.Length - 1] ) now = 4;
		else if ( action == "box_out" ) now = 5;
		else if ( change > 0 && sinceChange < LastOf( change ) ) now = 10 + change;
		// (a move takes the place of a change under way)
		if ( now < 10 ) change = 0;

		if ( now >= 20 ) AtRest( posture, speed, feet, ownLook );
		else if ( now != 3 )
		{
			if ( now == 1 ) Keyed( InT, InX, InZ, InP, time );
			else if ( now == 2 ) Keyed( DiveT, DiveX, DiveZ, DiveP, time );
			else if ( now == 4 ) Keyed( LandT, LandX, LandZ, LandP, time );
			else if ( now == 5 ) Keyed( OutT, OutX, OutZ, OutP, time );
			else if ( now == 11 ) Keyed( DownT, DownX, DownZ, DownP, sinceChange );
			else if ( now == 12 ) Keyed( UpT, UpX, UpZ, UpP, sinceChange );
			else if ( now == 13 ) Keyed( LieT, LieX, LieZ, LieP, sinceChange );
			else Keyed( SitT, SitX, SitZ, SitP, sinceChange );
		}
		if ( now != 3 )
		{
			at = wanted;
			turn = wantedTurn;
		}

		if ( now != from )
		{
			blend = 0f;
			if ( !fresh )
			{
				// As the graph fades: into a move at once, out of one and between stances slower
				if ( now < 20 ) blend = 0.1f;
				else blend = from < 20 ? 0.2f : 0.4f;
			}
			from = now;
			blendLeft = blend;
			lastPosition = Position;
			lastTurn = Turn;
		}
		if ( blendLeft > 0f )
		{
			blendLeft = MathF.Max( 0f, blendLeft - delta );
			float gone = 1f - blendLeft / blend;
			gone = gone * gone * ( 3f - 2f * gone );
			at = Vector3.Lerp( lastPosition, at, gone );
			turn = Rotation.Slerp( lastTurn, turn, gone, true );
		}
		Position = at;
		Turn = turn;
	}

	Vector3 wanted;
	Rotation wantedTurn = Rotation.Identity;

	static float LastOf( int change )
	{
		if ( change == 1 ) return DownT[DownT.Length - 1];
		if ( change == 2 ) return UpT[UpT.Length - 1];
		return LieT[LieT.Length - 1];
	}

	void Keyed( float[] times, float[] ahead, float[] up, float[] tip, float time )
	{
		wanted = new Vector3( Along( times, ahead, time ), 0f, Along( times, up, time ) );
		wantedTurn = Rotation.FromAxis( Vector3.Left, Along( times, tip, time ) );
	}

	static float Along( float[] times, float[] values, float time )
	{
		if ( time <= times[0] ) return values[0];
		for ( int i = 1; i < times.Length; i++ )
			if ( time < times[i] ) return MathX.Lerp( values[i - 1], values[i], ( time - times[i - 1] ) / ( times[i] - times[i - 1] ) );
		return values[values.Length - 1];
	}

	/// <summary>His stance, still or moving.</summary>
	void AtRest( int posture, float speed, Vector3 feet, bool ownLook )
	{
		var slow = Walk;
		var fast = Run;
		float quick = Math.Clamp( ( speed - WalkPace ) / ( RunPace - WalkPace ), 0f, 1f );
		var still = new Vector3( -11.8f, -2.8f, 48.8f );
		float tip = 88.7f;
		if ( posture != 0 )
		{
			still = new Vector3( Ahead, 0f, ownLook && posture == 1 ? OwnLookUp : 0f );
			tip = 0f;
			slow = posture == 2 ? Crawl : LowWalk;
			fast = posture == 2 ? Crawl : LowRun;
			quick = Math.Clamp( ( speed - LowWalkPace ) / ( LowRunPace - LowWalkPace ), 0f, 1f );
		}
		var gait = new Vector3( Step( slow, fast, 0, quick, feet ), Step( slow, fast, 1, quick, feet ), Step( slow, fast, 2, quick, feet ) );
		float soft = going * going * ( 3f - 2f * going );
		wanted = Vector3.Lerp( still, gait, soft );
		tip = MathX.Lerp( tip, Step( slow, fast, 3, quick, feet ), soft );
		wantedTurn = Rotation.FromAxis( Vector3.Up, Step( slow, fast, 4, quick, feet ) * soft )
			* Rotation.FromAxis( Vector3.Forward, Step( slow, fast, 5, quick, feet ) * soft )
			* Rotation.FromAxis( Vector3.Left, tip );
	}

	static float Step( float[] slow, float[] fast, int number, float quick, Vector3 feet )
	{
		return MathX.Lerp( Gait( slow, number, feet ), Gait( fast, number, feet ), quick );
	}

	static float Gait( float[] gait, int number, Vector3 feet )
	{
		float s = Math.Clamp( feet.x / gait[0], -1.2f, 1.2f );
		float t = Math.Clamp( feet.z / gait[1], -1.2f, 1.2f );
		int at = 2 + number;
		return gait[at] + gait[at + 6] * s + gait[at + 12] * t + gait[at + 18] * ( s * s - t * t ) + gait[at + 24] * 2f * s * t;
	}
}

/// <summary>
/// The box over whoever wears it. The mount makes the held box's model on the body's (or the Citizen's) object; here it
/// is kept on the player's own object instead, turned the way he faces and placed by <see cref="MgsvBoxPose"/>, or, round a
/// body that has no moves for it, standing on the ground at his feet; and put back on the Citizen when the MGSV body comes
/// off. As he takes it off its model has gone with the hand's change already: a copy of it is drawn until it has left his
/// hands.
/// </summary>
public sealed class MgsvBoxStand
{
	const string ViewerTag = "viewer";

	GameObject model;
	Vector3 offset;
	float lift;
	float step;

	/// <summary>
	/// Every frame, after the bodies moved: <paramref name="held"/>'s model where <paramref name="pose"/> has it, shown while
	/// he is in it; without one at the player's feet, a little off the ground and rocking as he walks. <paramref name="inside"/>: this machine looks out of his eyes, so
	/// its camera doesn't draw it.
	/// </summary>
	public void Stand( GameObject player, GameObject held, bool shown, bool inside, float yaw, float speed, MgsvBoxPose pose )
	{
		if ( held != model )
		{
			model = held;
			offset = OffsetOf( held );
			lift = 0f;
		}
		if ( model == null || !model.IsValid() ) return;
		if ( model.Parent != player ) model.SetParent( player, false );
		if ( model.Enabled != shown ) model.Enabled = shown;
		if ( model.Tags.Has( ViewerTag ) != inside )
		{
			if ( inside ) model.Tags.Add( ViewerTag );
			else model.Tags.Remove( ViewerTag );
		}
		if ( pose != null )
		{
			lift = 0f;
			var facing = Rotation.FromYaw( yaw );
			model.WorldRotation = facing * pose.Turn;
			model.WorldPosition = player.WorldPosition + facing * pose.Position;
			if ( shown ) Remember();
			return;
		}
		bool walking = speed > 10f;
		lift = MathX.Lerp( lift, walking ? MgsvItemNumbers.BoxLift : 0f, MathF.Min( 1f, Time.Delta * 10f ) );
		// A step every 30 in: a rock to the side a step, back with the next
		if ( walking ) step += speed * Time.Delta / 30f * MathF.PI;
		if ( step > MathF.PI * 2f ) step -= MathF.PI * 2f;
		float rock = MgsvItemNumbers.BoxLift > 0f ? MathF.Sin( step ) * MgsvItemNumbers.BoxSway * lift / MgsvItemNumbers.BoxLift : 0f;
		var turn = Rotation.From( 0f, yaw, rock );
		model.WorldRotation = turn;
		model.WorldPosition = player.WorldPosition + turn * offset + Vector3.Up * lift;
	}

	// What it looked like when last seen on him, and the copy coming off him
	Model shape;
	string paint;
	GameObject copy;

	void Remember()
	{
		var drawn = model.GetComponentInChildren<ModelRenderer>( true );
		if ( !drawn.IsValid() || drawn.Model == null ) return;
		shape = drawn.Model;
		paint = drawn.MaterialGroup;
	}

	/// <summary>Every frame: the copy where <paramref name="pose"/> has the box coming off him, or gone (null).</summary>
	public void ComeOff( Scene scene, GameObject player, MgsvBoxPose pose, bool inside, float yaw )
	{
		if ( pose == null || shape == null )
		{
			if ( copy != null && copy.IsValid() ) copy.Destroy();
			copy = null;
			return;
		}
		if ( copy == null || !copy.IsValid() )
		{
			copy = MgsvLocalObject.Make( scene, CopyName( player ) );
			var drawn = copy.AddComponent<ModelRenderer>();
			drawn.Model = shape;
			if ( !string.IsNullOrEmpty( paint ) ) drawn.MaterialGroup = paint;
			if ( inside ) copy.Tags.Add( ViewerTag );
		}
		var facing = Rotation.FromYaw( yaw );
		copy.WorldRotation = facing * pose.Turn;
		copy.WorldPosition = player.WorldPosition + facing * pose.Position;
	}

	static string CopyName( GameObject player )
	{
		return "MGSV box off " + player.Id.ToString();
	}

	/// <summary>A copy an earlier copy of this script left.</summary>
	public static void ClearOld( Scene scene, GameObject player )
	{
		MgsvLocalObject.Clear( scene, CopyName( player ) );
	}

	/// <summary>The box back where the mount makes it: on the Citizen, or left at his feet where there is none.</summary>
	public void PutBack( GameObject player, GameObject citizen )
	{
		if ( model == null || !model.IsValid() ) return;
		model.Tags.Remove( ViewerTag );
		model.Enabled = true;
		model.SetParent( citizen != null && citizen.IsValid() ? citizen : player, false );
		model.LocalRotation = Rotation.Identity;
		model.LocalPosition = offset;
		model = null;
	}

	/// <summary>How long, wide and high a box is (inches).</summary>
	public static Vector3 SizeOf( GameObject box )
	{
		if ( box == null || !box.IsValid() ) return Vector3.Zero;
		var drawn = box.GetComponentInChildren<ModelRenderer>( true );
		return !drawn.IsValid() || drawn.Model == null ? Vector3.Zero : drawn.Model.Bounds.Size;
	}

	/// <summary>From a box's origin to where it stands: its middle over the point, its underside on it (as the mount places it).</summary>
	public static Vector3 OffsetOf( GameObject box )
	{
		if ( box == null || !box.IsValid() ) return Vector3.Zero;
		var drawn = box.GetComponentInChildren<ModelRenderer>( true );
		if ( !drawn.IsValid() || drawn.Model == null ) return Vector3.Zero;
		var bounds = drawn.Model.Bounds;
		var centre = bounds.Center;
		return new Vector3( 0f - centre.x, 0f - centre.y, 0f - bounds.Mins.z );
	}
}

/// <summary>
/// The game's sounds of the items, by the names (or the bare numbers) of its sound bank's events, played on this machine
/// alone: whoever plays one is told of what happened by the synced state.
/// </summary>
public static class MgsvItemSounds
{
	public const string BoxIn = "2125636375", BoxOut = "2453064107", BoxDive = "sfx_p_cbox_dive", BoxBreak = "sfx_p_cbox_break";
	public const string BoxWalk = "sfx_p_cbox_shake_s", BoxStep = "sfx_p_cbox_fs";
	public const string NightOn = "sfx_s_nvg_on", CamoOn = "sfx_p_stealth_on", CamoOff = "sfx_p_stealth_off";
	public const string SmokePop = "Play_sfx_m_smoke_candle_on";
	// The cigar's (what each is, is our guess from where in the clips it comes: the bank has only numbers for all but one)
	public const string LighterOut = "1238795999", LighterOpen = "1238795993", LighterLit = "1238795998";
	public const string CigarDraw = "2530548328", CigarLeave = "sfx_p_cigar_leave";

	const string Part = "sounds";
	const float Loud = 0.8f, Quiet = 0.4f, Metres = 20f, StepMetres = 10f;

	// The mount decodes a sound when it is first asked for, and that posting is missed: each is asked for once, all but
	// silent, as soon as someone near carries an item
	static readonly string[] Wanted = { BoxIn, BoxOut, BoxWalk, BoxStep, BoxDive, BoxBreak, NightOn, CamoOn, CamoOff, SmokePop,
		LighterOut, LighterOpen, LighterLit, CigarDraw, CigarLeave };
	static readonly HashSet<string> warmed = new HashSet<string>();

	/// <summary>A sound at a point, heard within 20 m.</summary>
	public static void Play( string name, Vector3 at )
	{
		Post( name, at, Loud, Metres );
	}

	/// <summary>A small sound of the hands or the mouth, heard within 10 m.</summary>
	public static void PlayNear( string name, Vector3 at )
	{
		Post( name, at, Loud, StepMetres );
	}

	/// <summary>The cardboard rubbing and the step under it, quieter.</summary>
	public static void PlayStep( Vector3 at )
	{
		Post( BoxWalk, at, Quiet, StepMetres );
		Post( BoxStep, at, Quiet, StepMetres );
	}

	/// <summary>Asks for one more of the sounds not asked for yet (called now and then while an item is about).</summary>
	public static void Warm( Vector3 at )
	{
		for ( int i = 0; i < Wanted.Length; i++ )
		{
			if ( !warmed.Add( Wanted[i] ) ) continue;
			Post( Wanted[i], at, 0.001f, 1f );
			return;
		}
	}

	static void Post( string name, Vector3 at, float volume, float metres )
	{
		if ( !MgsvMountTypes.Reachable( Part ) ) return;
		try
		{
			PostMount( name, at, volume, metres );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
		}
	}

	static void PostMount( string name, Vector3 at, float volume, float metres )
	{
		FoxEngine.Npc.MgsvVehicleSounds.Play( name, at, volume, metres );
	}
}

/// <summary>The game's effects of the items by name, on this machine alone; and on the host, smoke that hides from its NPCs.</summary>
public static class MgsvItemEffects
{
	// The box's own puffs (hit; dived out of or broken; sliding in it), and the smoke grenade's pop for the smoke box
	public const string BoxHit = "fx_tpp_smkcbx02_s1", BoxDive = "fx_tpp_smkcbx03_s1", BoxSlide = "fx_tpp_smkcbx04_s1", SmokePop = "fx_tpp_wepsmkbmb01_m2MLG";
	// The cigar's lit end, the smoke of a cigarette (the Phantom Cigar's own files name none that draws anything), and Snake's
	// breath of it
	public const string CigarLit = "fx_tpp_lgtcig00_s0", CigarSmoke = "fx_tpp_smkcig01_s1FG", CigarBreath = "fx_tpp_smkcig04_s0";

	const string Part = "effects", SmokePart = "smoke";

	public static void Play( Scene scene, string name, Vector3 at )
	{
		Start( scene, name, new global::Transform( at ), false, null );
	}

	/// <summary>One turned some way (its +X is the effect's forward).</summary>
	public static void Play( Scene scene, string name, global::Transform at )
	{
		Start( scene, name, at, false, null );
	}

	/// <summary>
	/// One that goes on until it is destroyed or let go of, moving with <paramref name="parent"/> if there is one; its
	/// object, or null where it can't play.
	/// </summary>
	public static GameObject Keep( Scene scene, string name, global::Transform at, GameObject parent )
	{
		return Start( scene, name, at, true, parent );
	}

	/// <summary>A kept one stops, and goes once its last smoke has.</summary>
	public static void LetGo( GameObject effect )
	{
		if ( effect == null || !effect.IsValid() ) return;
		try
		{
			StopMount( effect );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
			effect.Destroy();
		}
	}

	static GameObject Start( Scene scene, string name, global::Transform at, bool looping, GameObject parent )
	{
		if ( !MgsvMountTypes.Reachable( Part ) ) return null;
		try
		{
			return PlayMount( scene, name, at, looping, parent );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
			return null;
		}
	}

	static GameObject PlayMount( Scene scene, string name, global::Transform at, bool looping, GameObject parent )
	{
		var mount = Sandbox.Mounting.Directory.Get( "mgsvtpp" ) as FoxEngine.Mounts.FoxMount;
		if ( mount == null || !mount.IsMounted ) return null;
		var effect = FoxEngine.Effects.FoxEffect.Play( scene, mount, name, at, looping, parent );
		if ( effect == null || !effect.IsValid() ) return null;
		if ( parent != null ) effect.FollowOrigin = true;
		return effect.GameObject;
	}

	static void StopMount( GameObject effect )
	{
		var playing = effect.GetComponent<FoxEngine.Effects.FoxEffect>();
		if ( playing != null && playing.IsValid() ) playing.Stop();
		else effect.Destroy();
	}

	/// <summary>On the host: a cloud of smoke left here for everyone, which no Fox Engine NPC sees through.</summary>
	public static void LeaveSmoke( Scene scene, Vector3 at, float radius, float seconds )
	{
		if ( !Networking.IsHost || !MgsvMountTypes.Reachable( SmokePart ) ) return;
		try
		{
			LeaveMountSmoke( scene, at, radius, seconds );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( SmokePart, e );
		}
	}

	/// <summary>The mount's UAV smoke cloud (its kind, at rest, is smoke: the enum isn't one a script may name).</summary>
	static void LeaveMountSmoke( Scene scene, Vector3 at, float radius, float seconds )
	{
		var go = scene.CreateObject( true );
		go.Name = "MGSV box smoke";
		go.NetworkMode = NetworkMode.Object;
		go.WorldPosition = at;
		var cloud = go.AddComponent<FoxEngine.Npc.UavCloud>();
		cloud.Radius = radius;
		cloud.Duration = seconds;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}
}
