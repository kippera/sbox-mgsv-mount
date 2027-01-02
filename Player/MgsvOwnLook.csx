//
// "Your own look": the player's own Sandbox Citizen, in the clothes Sandbox's Dresser put on it, moving with Snake's
// moves. MgsvCharacter builds Snake's body as for any MGSV character and animates it with the mount's graph, but
// hides it; every frame this copies its pose onto the Citizen's bones (a retarget):
//   - each Citizen bone turns as its Fox bone turns away from its rest, after the two rests are lined up once (Snake
//     stands in a T with straight fingers, the Citizen in an A with curled ones). Arms and legs are lined up along the
//     bone, keeping a model axis on the same side; the hands and fingers along the bone with the palm's normal on the
//     same side, so they keep their roll;
//   - lengths stay the Citizen's; the hips and the ankles go where Snake's go, moved from their rest by Snake's
//     motion scaled by the legs' length (the Citizen's legs are 0.79 of his), and the legs are bent to put the ankles
//     there (two-bone IK, the knee on the side Snake's is), so the feet stay on the ground. Lying low, the hips are
//     raised where the Citizen's hips, belly, chest, head, elbows or hands would go through the floor (its torso is
//     longer and deeper), by the body's depth on the side facing down (front, back or side);
//   - the hold bones (what he holds hangs from them) turn as Snake's hands do, with the grip the addon gives his
//     hands, so a gun points where Snake's would; using a gun without the aim sheet's pose, the right one turns to the
//     aim;
//   - Citizen bones with no Fox bone (the eyes, the knuckles) keep their rest place on their parent. The twist and
//     helper bones too, the upper arm's, forearm's, thigh's and calf's twist bones taking their share of the twist as
//     the Citizen's own constraints give it; or they are all left to the Citizen's constraints (HelpersByEngine).
// The values are in the Citizen's model space (SetBoneOverride's own; the renderer passes them on as they are). Set
// in OnUpdate, before the frame's animation, so the clothes (bone-merged), the hitboxes, the bone objects (what he
// holds), the first-person body and a ragdoll's first pose all follow, on every machine and on a dedicated host.
// The pose shown is the hidden body's last frame, one frame behind, read bone on bone in his model space (so where the
// body has moved since doesn't matter). The tables that match one body to the Citizen are worked out once per pair of
// models and shared by every player.
//
// Written for Breen (see docs/PLAYER.md): no tuples, no static properties, engine methods with ref/out avoided.
//

/// <summary>Poses a Citizen from a hidden Fox Engine body every frame (see the head of this file).</summary>
public sealed class MgsvRetarget
{
	// What each Citizen bone is: driven from a Fox bone, a blend of two driven bones, carried by its parent at its rest
	// place, a helper bone (carried too, or left to the Citizen's constraints), a twist bone (as a helper, with its
	// share of a bone's twist), a hold bone (turned as Snake's hand), or not touched (root_IK and its targets, which
	// skin nothing)
	public const int Driven = 0;
	public const int Blended = 1;
	public const int Carried = 2;
	public const int Helper = 3;
	public const int Untouched = 4;
	public const int Twist = 5;
	public const int Hold = 6;

	/// <summary>The bone mount 71ebc7b puts last in every person's skeleton (unanimated, the body's facing): no Citizen bone's.</summary>
	public const string FacingBone = "mgsv_facing";

	/// <summary>The tag the body is hidden by in the camera's way of hiding it (<see cref="Hide"/>).</summary>
	public const string HiddenTag = "mgsv_hidden";

	// The Citizen bone, its Fox bone, the joints along them to aim with ("" when not aimed), and how its rest is lined
	// up with the Fox bone's: "aim" along the bone to the next joint, "parent" as its parent is, "none" not at all (the
	// head looks ahead and the feet stand flat in both rests). The hands get their aim, and the fingers their rows, in
	// AddFingers ("palm": along the bone with the palm's normal; "tip": a fingertip, along its own rest direction)
	const string None = "";
	static readonly string[] Body = new string[]
	{
		"pelvis", "SKL_000_WAIST", "spine_2", "SKL_002_CHEST", "aim",
		"spine_0", "SKL_001_SPINE", "spine_2", "SKL_002_CHEST", "aim",
		"spine_2", "SKL_002_CHEST", "neck_0", "SKL_003_NECK", "aim",
		"neck_0", "SKL_003_NECK", "head", "SKL_004_HEAD", "aim",
		"head", "SKL_004_HEAD", None, None, "none",
		"clavicle_L", "SKL_010_LSHLD", "arm_upper_L", "SKL_011_LUARM", "aim",
		"arm_upper_L", "SKL_011_LUARM", "arm_lower_L", "SKL_012_LFARM", "aim",
		"arm_lower_L", "SKL_012_LFARM", "hand_L", "SKL_013_LHAND", "aim",
		"hand_L", "SKL_013_LHAND", None, None, "parent",
		"clavicle_R", "SKL_020_RSHLD", "arm_upper_R", "SKL_021_RUARM", "aim",
		"arm_upper_R", "SKL_021_RUARM", "arm_lower_R", "SKL_022_RFARM", "aim",
		"arm_lower_R", "SKL_022_RFARM", "hand_R", "SKL_023_RHAND", "aim",
		"hand_R", "SKL_023_RHAND", None, None, "parent",
		"leg_upper_L", "SKL_030_LTHIGH", "leg_lower_L", "SKL_031_LLEG", "aim",
		"leg_lower_L", "SKL_031_LLEG", "ankle_L", "SKL_032_LFOOT", "aim",
		"ankle_L", "SKL_032_LFOOT", None, None, "none",
		"ball_L", "SKL_033_LTOE", None, None, "none",
		"leg_upper_R", "SKL_040_RTHIGH", "leg_lower_R", "SKL_041_RLEG", "aim",
		"leg_lower_R", "SKL_041_RLEG", "ankle_R", "SKL_042_RFOOT", "aim",
		"ankle_R", "SKL_042_RFOOT", None, None, "none",
		"ball_R", "SKL_043_RTOE", None, None, "none",
	};

	// The Fox hands' fingers in The Phantom Pain, whose models name them by hash: thumb, index, middle, ring, pinky
	// (three bones each, from the knuckle), then the ring and pinky's shared carpal. Told apart by their rest places
	// (and the index and middle agree with the mount's own MgsvSoldier). Ground Zeroes' models name theirs in text:
	// found by their shape instead (FingersByShape)
	static readonly string[] LeftFingers = new string[]
	{
		"SKL_89cbb8bfcac4", "SKL_d54b9bfce3b5", "SKL_f97723d7e167",
		"SKL_36c516288b3b", "SKL_57a038fc8d2b", "SKL_a940d42c8c47",
		"SKL_e9030326d2a2", "SKL_15e4ba4bbe54", "SKL_7808e880c7ca",
		"SKL_fa7e922737fe", "SKL_07a59f2805d5", "SKL_621943f0c165",
		"SKL_7a7283c7c2bb", "SKL_64df5aac0a03", "SKL_caaa1104e6d8",
		"SKL_6261837de69e",
	};
	static readonly string[] RightFingers = new string[]
	{
		"SKL_62330bdf2f32", "SKL_108964eb3f52", "SKL_7aa0cb4fa75e",
		"SKL_ad9f82706889", "SKL_a540f9d56301", "SKL_e206c7731614",
		"SKL_1b821d070544", "SKL_831e2cb3425b", "SKL_c46389fb460b",
		"SKL_d93e266f93e6", "SKL_575dc12c95e7", "SKL_ae83556c4d5a",
		"SKL_c3ff37bbdc2c", "SKL_5f28b06a63c3", "SKL_fa6d3fdaf4bc",
		"SKL_8667616c5ca7",
	};

	// The Citizen's fingers in the same order (it has no pinky: the Fox pinky drives nothing)
	static readonly string[] CitizenFingers = new string[] { "thumb", "index", "middle", "ring" };

	// The Citizen's own twist constraints (its citizen_animconstraintlist, AnimConstraintTiltTwist about the bones' X):
	// the twist bone, the bone whose twist it takes, and how much of it ("?" is the side)
	static readonly string[] TwistBones = new string[] { "arm_upper_?_twist0", "arm_upper_?_twist1", "arm_lower_?_twist1", "leg_upper_?_twist0", "leg_upper_?_twist1", "leg_lower_?_twist1" };
	static readonly string[] TwistInputs = new string[] { "arm_upper_?", "arm_upper_?", "hand_?", "leg_upper_?", "leg_upper_?", "ankle_?" };
	static readonly float[] TwistWeights = new float[] { -0.65f, -0.1f, 0.65f, -0.65f, -0.1f, 0.6f };

	// Lying low, the bones that mustn't go through the floor, and how deep the Citizen is about each joint (inches, in
	// its rest's model axes): ahead (+X), behind, to the side, and at least (any way). The joint stays above the floor
	// by the depth on its down side, so lying face down the chest stays its front's depth up and lying on the back its
	// back's. The torso's from citizen.fbx's mesh about each spine joint's height (the chest's side takes in the
	// shoulders); the head (a model of its own, not measured) and the arms' joints as round, by eye
	static readonly string[] ContactBones = new string[] { "pelvis", "spine_0", "spine_1", "spine_2", "head", "arm_lower_L", "arm_lower_R", "hand_L", "hand_R" };
	static readonly float[] ContactFront = new float[] { 6.05f, 6.7f, 6.8f, 7f, 5.5f, 0f, 0f, 0f, 0f };
	static readonly float[] ContactBack = new float[] { 6f, 6.3f, 6.4f, 6.5f, 4.5f, 0f, 0f, 0f, 0f };
	static readonly float[] ContactSide = new float[] { 7.3f, 7.3f, 7.05f, 8.5f, 5f, 0f, 0f, 0f, 0f };
	static readonly float[] ContactRound = new float[] { 0f, 0f, 0f, 0f, 3.5f, 1.5f, 1.5f, 1f, 1f };
	// What Sandbox's clothes add over the skin
	const float ClothDepth = 0.5f;
	// Only looked at with the hips this low (inches), and never raised more than this
	const float ContactBelow = 24f;
	const float MostLift = 14f;

	// Shared by every player: the tables for each pair of models, by their paths and bone counts
	static readonly Dictionary<string, MgsvRetargetTables> Shared = new Dictionary<string, MgsvRetargetTables>();

	// What every Drive costs, all players together (logged every 10 s while Timed)
	static readonly MgsvRetargetCost Cost = new MgsvRetargetCost();

	/// <summary>Leave the twist and helper bones to the Citizen's own constraints (else they are posed here, rigidly with their twist share).</summary>
	public bool HelpersByEngine;

	/// <summary>Don't override the bones that only ride their parents (eyes, lids, ears, knuckles), leaving them to follow: fewer calls.</summary>
	public bool SkipCarried;

	/// <summary>Pass world-space values instead of model space (a debug switch: the engine's code takes model space).</summary>
	public bool WorldSpace;

	/// <summary>Time every Drive and log the average every 10 s.</summary>
	public bool Timed;

	/// <summary>The grips the addon puts on Snake's hands (MgsvCharacter's): the hold bones turn as the hand times this.</summary>
	public global::Transform RightGrip = global::Transform.Zero;
	public global::Transform LeftGrip = global::Transform.Zero;

	/// <summary>Turn the right hold bone to <see cref="AimRotation"/> (model space): using a gun without the aim sheet's pose.</summary>
	public bool AimRight;
	public Rotation AimRotation = Rotation.Identity;

	/// <summary>The Citizen's legs over Snake's (about 0.79), once bound; 1 before.</summary>
	public float LegScale = 1f;

	/// <summary>Whether the last <see cref="Drive"/> posed the Citizen.</summary>
	public bool Posing;

	/// <summary>
	/// The hidden body isn't animated (it stands in its bind's T, or its feet don't move while its graph walks): don't
	/// pose from it. Not for good: <see cref="Recheck"/> clears it once the body animates again, or the way it is hidden
	/// (<see cref="HideByTag"/>) changes.
	/// </summary>
	public bool Stalled;

	/// <summary>How the body is hidden (MgsvCharacter's OwnLookHideByTag): a change re-tests a stalled body.</summary>
	public bool HideByTag;

	Model boundSource;
	Model boundCitizen;
	MgsvRetargetTables tables;

	// This player's own working arrays: the Fox bones read (his model space), and the Citizen bones posed
	global::Transform[] bones;
	Vector3[] pos;
	Rotation[] rot;
	Rotation[] delta;

	// Whether the hidden body is animated at all (a hidden SceneModel may not be): for how long (seconds of game time)
	// its ankle has been still while its graph walks, and its arm in the bind's T; and once stalled, for how long it
	// has looked alive again, how it was hidden then, and how many times it stalled and came back (logged the first)
	SkinnedModelRenderer watched;
	Vector3 lastProbe;
	double lastSignature;
	float stillTime;
	float restTime;
	float livelyTime;
	bool stalledByTag;
	int stalls;
	int revivals;

	// The first test's report: after this long posed (seconds), standing still; again for each new body and each time
	// a test switch changes (the switches as last posed)
	float posedTime;
	bool reported;
	bool lastHelpersByEngine;
	bool lastSkipCarried;

	/// <summary>
	/// Whether <paramref name="citizen"/> can be posed from <paramref name="body"/> now: both there, the body's scene
	/// model made, and the two skeletons matched (worked out the first time a pair is seen). Checked before the
	/// Citizen's own graph is touched, so a pair that can't be matched leaves it to animate itself.
	/// </summary>
	public bool CanFollow( SkinnedModelRenderer body, SkinnedModelRenderer citizen )
	{
		if ( !body.IsValid() || !citizen.IsValid() ) return false;
		if ( body != watched )
		{
			// A new body: watched afresh
			watched = body;
			Stalled = false;
			stillTime = 0f;
			restTime = 0f;
			livelyTime = 0f;
			stalls = 0;
			revivals = 0;
			posedTime = 0f;
			reported = false;
		}
		return body.SceneModel.IsValid() && Bind( body.Model, citizen.Model );
	}

	/// <summary>
	/// Poses <paramref name="citizen"/> from <paramref name="body"/>'s last frame. False (and nothing touched) when
	/// <see cref="CanFollow"/> is false. <paramref name="walking"/>: the body's graph was told to walk (its feet move).
	/// </summary>
	public bool Drive( SkinnedModelRenderer body, SkinnedModelRenderer citizen, bool walking )
	{
		Posing = false;
		if ( !CanFollow( body, citizen ) ) return false;
		var t = tables;
		// The engine's timers aren't scripts' to use: the clock's ticks (a tenth of a microsecond)
		long started = Timed ? DateTime.UtcNow.Ticks : 0;

		// A test switch changed: the bones it leaves alone keep the override last set on them (overrides stay until
		// cleared), so all are cleared and set again below; and the first report is made again for the new setting
		if ( HelpersByEngine != lastHelpersByEngine || SkipCarried != lastSkipCarried )
		{
			lastHelpersByEngine = HelpersByEngine;
			lastSkipCarried = SkipCarried;
			citizen.ClearPhysicsBones();
			reported = false;
			posedTime = 0f;
		}

		Read( body.SceneModel );

		for ( int i = 0; i < t.Count; i++ )
		{
			if ( t.Kind[i] != Driven ) continue;
			delta[i] = bones[t.Source[i]].Rotation * t.SourceRestInverse[i];
			rot[i] = delta[i] * t.AlignedRest[i];
		}
		for ( int i = 0; i < t.Count; i++ )
		{
			if ( t.Kind[i] != Blended ) continue;
			delta[i] = Rotation.Slerp( delta[t.BlendA[i]], delta[t.BlendB[i]], 0.5f, true );
			rot[i] = delta[i] * t.AlignedRest[i];
		}

		// The hips where Snake's are, his motion from rest scaled to the Citizen's legs
		var hips = ( bones[t.FoxLeftHip].Position + bones[t.FoxRightHip].Position ) * 0.5f;
		var hipTarget = t.CitizenHipRest + ( hips - t.FoxHipRest ) * t.LegScale;
		pos[t.Pelvis] = hipTarget - rot[t.Pelvis] * t.HipInPelvis;

		Legs();
		Tree();

		// Lying low: the hips up by as much as the lowest of the hips, belly, chest, head, elbows and hands is under the
		// body's depth on its down side, and the legs bent again to keep the feet where they were
		if ( pos[t.Pelvis].z < ContactBelow )
		{
			float lift = Lift();
			if ( lift > 0.01f )
			{
				pos[t.Pelvis] = pos[t.Pelvis] + Vector3.Up * lift;
				Legs();
				Tree();
			}
		}
		Watch( walking );

		var world = citizen.WorldTransform;
		for ( int i = 0; i < t.Count; i++ )
		{
			int k = t.Kind[i];
			if ( k == Untouched ) continue;
			if ( ( k == Helper || k == Twist ) && HelpersByEngine ) continue;
			if ( k == Carried && SkipCarried ) continue;
			var pose = new global::Transform( pos[i], rot[i], 1f );
			if ( WorldSpace ) pose = world.ToWorld( pose );
			citizen.TrySetBoneTransform( t.Token[i], pose );
		}
		Posing = true;

		posedTime += Time.Delta;
		if ( !reported && posedTime > 2f && !walking ) Report( citizen );
		if ( Timed ) Cost.Add( ( DateTime.UtcNow.Ticks - started ) * 0.1 );
		return true;
	}

	/// <summary>Lets the Citizen animate itself again: its overrides cleared and its own graph back on.</summary>
	public void Release( SkinnedModelRenderer citizen )
	{
		Posing = false;
		if ( !citizen.IsValid() ) return;
		citizen.ClearPhysicsBones();
		citizen.UseAnimGraph = true;
	}

	/// <summary>
	/// Hides the body, which must stay enabled to be animated: no shadow and every bone animated, and either not drawn
	/// (its scene object's own switch, set every frame as the scene object may be remade) or, <paramref name="byTag"/>,
	/// drawn but left out by this machine's camera (in case a scene object not drawn isn't animated either; other
	/// cameras, such as render targets, would still show him).
	/// </summary>
	public static void Hide( SkinnedModelRenderer body, bool byTag )
	{
		if ( !body.IsValid() ) return;
		if ( body.RenderType != ModelRenderer.ShadowRenderType.Off ) body.RenderType = ModelRenderer.ShadowRenderType.Off;
		if ( body.LowDetailAnimation ) body.LowDetailAnimation = false;
		var scene = body.SceneModel;
		if ( !byTag )
		{
			if ( scene.IsValid() && scene.RenderingEnabled ) scene.RenderingEnabled = false;
			return;
		}
		if ( !body.GameObject.Tags.Has( HiddenTag ) ) body.GameObject.Tags.Add( HiddenTag );
		if ( scene.IsValid() && !scene.RenderingEnabled ) scene.RenderingEnabled = true;
		var camera = body.Scene.Camera;
		if ( camera != null && !camera.RenderExcludeTags.Has( HiddenTag ) ) camera.RenderExcludeTags.Add( HiddenTag );
	}

	/// <summary>
	/// Whether the hidden body animates: in his bind's T (his left upper arm as at rest) for a second, or his ankle
	/// still for 1.5 s while its graph walks, it doesn't; then <see cref="Stalled"/>, and the Citizen animates itself
	/// until <see cref="Recheck"/> sees it come alive. Seconds of game time, so a paused game (no time passing, the
	/// body not moving on) counts nothing.
	/// </summary>
	void Watch( bool walking )
	{
		var t = tables;
		var probe = t.Legs ? bones[t.FoxAnkle[0]].Position : Vector3.Zero;
		float dt = Time.Delta;
		bool moved = ( probe - lastProbe ).Length >= 0.001f;
		lastProbe = probe;
		if ( Stalled || dt <= 0f ) return;
		if ( t.Legs && walking && !moved ) stillTime += dt;
		else stillTime = 0f;
		if ( InT() ) restTime += dt;
		else restTime = 0f;
		if ( stillTime < 1.5f && restTime < 1f ) return;
		string why = restTime >= 1f ? "it stands in its T" : "its feet don't move";
		Stall();
		if ( stalls == 1 ) Log.Warning( "MGSV Player: your own look: the hidden body doesn't animate while hidden (" + why
			+ "); the Citizen moves by itself until it does. Try OwnLookHideByTag on the player's MgsvCharacter" );
	}

	void Stall()
	{
		Stalled = true;
		stalls++;
		stillTime = 0f;
		restTime = 0f;
		livelyTime = 0f;
		stalledByTag = HideByTag;
	}

	/// <summary>
	/// While <see cref="Stalled"/>, every frame: the hidden body read again (no pose set), and posing taken up again
	/// once it has looked alive for half a second (its bones changing as time passes, out of the T, its feet moving if
	/// its graph walks), or at once when the way it is hidden changes (OwnLookHideByTag ticked or unticked).
	/// </summary>
	public void Recheck( SkinnedModelRenderer body, bool walking )
	{
		if ( !Stalled || tables == null || tables.Failed != null || !body.IsValid() || !body.SceneModel.IsValid() ) return;
		if ( HideByTag != stalledByTag )
		{
			Revive( "it is hidden the other way now" );
			return;
		}
		double before = lastSignature;
		Read( body.SceneModel );
		var t = tables;
		var probe = t.Legs ? bones[t.FoxAnkle[0]].Position : Vector3.Zero;
		bool moved = ( probe - lastProbe ).Length >= 0.001f;
		lastProbe = probe;
		float dt = Time.Delta;
		if ( dt <= 0f ) return;
		bool changed = Math.Abs( lastSignature - before ) > 0.00001;
		if ( changed && !InT() && ( moved || !walking || !t.Legs ) ) livelyTime += dt;
		else livelyTime = 0f;
		if ( livelyTime >= 0.5f ) Revive( "it animates again" );
	}

	void Revive( string why )
	{
		Stalled = false;
		revivals++;
		stillTime = 0f;
		restTime = 0f;
		livelyTime = 0f;
		if ( revivals == 1 ) Log.Info( "MGSV Player: your own look: the hidden body is followed again (" + why + ")" );
	}

	/// <summary>His left upper arm as in his bind's T (within about 2 degrees, in his model space).</summary>
	bool InT()
	{
		var t = tables;
		if ( t.RestProbe < 0 ) return false;
		var turned = bones[t.Source[t.RestProbe]].Rotation * t.SourceRestInverse[t.RestProbe];
		return MathF.Abs( turned.w ) > 0.99985f;
	}

	/// <summary>
	/// His last frame's pose, each bone on its parent (the roots on the model), only the bones needed: put together in
	/// his model space, so where the body has moved or turned since doesn't matter. Also keeps a sum of the locals read,
	/// which changes from frame to frame exactly while the body animates.
	/// </summary>
	void Read( SceneModel scene )
	{
		var t = tables;
		double sum = 0;
		for ( int n = 0; n < t.SourceOrder.Length; n++ )
		{
			int i = t.SourceOrder[n];
			int p = t.SourceParent[i];
			var local = scene.GetBoneLocalTransform( i );
			bones[i] = p < 0 ? local : bones[p].ToWorld( local );
			var at = local.Position;
			var turn = local.Rotation;
			sum += at.x + 2.0 * at.y + 3.0 * at.z + 5.0 * turn.x + 7.0 * turn.y + 11.0 * turn.z + 13.0 * turn.w;
		}
		lastSignature = sum;
	}

	/// <summary>
	/// The first test's report, two seconds into posing a body standing still and again two seconds after each change
	/// of a test switch: what the Citizen's bones do that we leave to it (OPEN questions of the design).
	/// The local of a helper we don't pose against its bind (unchanged: its constraints don't run under overrides), and
	/// how far a carried bone we don't pose is from where its parent should carry it.
	/// </summary>
	void Report( SkinnedModelRenderer citizen )
	{
		reported = true;
		var t = tables;
		string text = "MGSV Player: your own look, first report: legs x" + t.LegScale.ToString( "0.00" );
		if ( HelpersByEngine && t.HelperProbe >= 0 )
		{
			global::Transform local = global::Transform.Zero;
			if ( citizen.TryGetBoneTransformLocal( t.Token[t.HelperProbe], out local ) )
			{
				float moved = ( local.Position - t.RestOffset[t.HelperProbe] ).Length;
				float turned = Angle( t.RestTurn[t.HelperProbe].Inverse * local.Rotation );
				text = text + "; helper " + t.HelperName + " is " + moved.ToString( "0.00" ) + " in and " + turned.ToString( "0.0" )
					+ " deg off its bind (near 0 while an arm is bent: the Citizen's constraints don't run, turn OwnLookHelpersByEngine off)";
			}
		}
		if ( SkipCarried && t.CarriedProbe >= 0 )
		{
			global::Transform at = global::Transform.Zero;
			if ( citizen.TryGetBoneTransform( t.CarriedName, out at ) )
			{
				var wanted = citizen.WorldTransform.PointToWorld( pos[t.CarriedProbe] );
				text = text + "; carried " + t.CarriedName + " is " + ( at.Position - wanted ).Length.ToString( "0.00" )
					+ " in from where its parent carries it (over an inch: unposed bones don't follow, turn OwnLookSkipCarried off)";
			}
		}
		Log.Info( text );
	}

	// ---- Each frame's steps ----

	/// <summary>The legs bent to put the ankles where his are, scaled from his rest as the hips are.</summary>
	void Legs()
	{
		var t = tables;
		if ( !t.Legs ) return;
		var kneeAhead = rot[t.Pelvis] * t.ForwardInPelvis;
		for ( int side = 0; side < 2; side++ )
		{
			var foot = bones[t.FoxAnkle[side]].Position;
			Leg( side, t.CitizenAnkleRest[side] + ( foot - t.FoxAnkleRest[side] ) * t.LegScale, kneeAhead );
		}
	}

	/// <summary>Down the tree from the hips: every bone at its rest offset on its parent; the undriven ones turned with it.</summary>
	void Tree()
	{
		var t = tables;
		for ( int n = 0; n < t.Count; n++ )
		{
			int i = t.Order[n];
			int p = t.Parent[i];
			int k = t.Kind[i];
			if ( k == Untouched || p < 0 ) continue;
			pos[i] = pos[p] + rot[p] * t.RestOffset[i];
			if ( k == Carried || k == Helper ) rot[i] = rot[p] * t.RestTurn[i];
			else if ( k == Twist ) rot[i] = Twisted( i, p );
			else if ( k == Hold ) rot[i] = Held( i );
		}
	}

	/// <summary>
	/// A twist bone: carried by its parent, and turned about its own X (its length) by its share of its input bone's
	/// twist from rest (on the input's own parent, about the input's X), as the Citizen's TiltTwist constraints do
	/// (input_axis and slave_axis both X). For the upper arm's and thigh's twist bones the input is the parent and
	/// the two axes are one; the forearm's and calf's take the hand's and ankle's twist, whose X lies off the bone's
	/// (6 and 42 degrees at rest, more with the wrist bent), so it is put on about the twist bone's own X.
	/// </summary>
	Rotation Twisted( int i, int p )
	{
		var t = tables;
		var carried = rot[p] * t.RestTurn[i];
		int input = t.TwistInput[i];
		int above = t.Parent[input];
		if ( above < 0 ) return carried;
		// The input's turn from its rest, in its own rest frame (X along the bone)
		var rel = t.RestTurn[input].Inverse * ( rot[above].Inverse * rot[input] );
		if ( MathF.Abs( rel.x ) < 0.00001f && MathF.Abs( rel.w ) < 0.00001f ) return carried;
		var twist = new Rotation( rel.x, 0f, 0f, rel.w ).Normal;
		float weight = t.TwistWeight[i];
		var share = Rotation.Slerp( Rotation.Identity, twist, MathF.Abs( weight ), true );
		if ( weight < 0f ) share = share.Inverse;
		// About the twist bone's own X (a turn in its own frame: applied first)
		return carried * share;
	}

	/// <summary>A hold bone: at its rest place on the Citizen's hand, turned as Snake's hand is with the addon's grip (or to the aim).</summary>
	Rotation Held( int i )
	{
		var t = tables;
		if ( !t.HoldLeft[i] && AimRight ) return AimRotation;
		var grip = t.HoldLeft[i] ? LeftGrip : RightGrip;
		return bones[t.HoldHand[i]].Rotation * grip.Rotation;
	}

	/// <summary>How far the hips must rise so no contact bone is under its depth above the floor (model z 0).</summary>
	float Lift()
	{
		var t = tables;
		float lift = 0f;
		for ( int c = 0; c < t.Contact.Length; c++ )
		{
			int i = t.Contact[c];
			if ( i < 0 ) continue;
			float under = Depth( c, i ) - pos[i].z;
			if ( under > lift ) lift = under;
		}
		return MathF.Min( lift, MostLift );
	}

	/// <summary>
	/// How deep the Citizen is below contact bone <paramref name="i"/> as it lies now: straight down (model -Z) taken
	/// back to the bone's rest, then the depth that way across the body (ahead or behind, and to the side; along the
	/// spine the next joint answers), at least its round depth, plus the clothes.
	/// </summary>
	float Depth( int c, int i )
	{
		var t = tables;
		var turned = rot[i] * t.RestRotation[i].Inverse;
		var down = turned.Inverse * ( Vector3.Up * -1f );
		float ahead = down.x * ( down.x > 0f ? t.ContactFront[c] : t.ContactBack[c] );
		float aside = down.y * t.ContactSide[c];
		float across = MathF.Sqrt( ahead * ahead + aside * aside );
		return MathF.Max( across, t.ContactRound[c] ) + ClothDepth;
	}

	// ---- Two-bone leg ----

	void Leg( int side, Vector3 target, Vector3 kneeAhead )
	{
		var t2 = tables;
		int t = t2.Thigh[side];
		int c = t2.Calf[side];
		int a = t2.Ankle[side];
		var hip = pos[t2.Pelvis] + rot[t2.Pelvis] * t2.RestOffset[t];
		var knee = hip + rot[t] * t2.RestOffset[c];
		var foot = knee + rot[c] * t2.RestOffset[a];
		float upper = t2.RestOffset[c].Length;
		float lower = t2.RestOffset[a].Length;
		var reach = target - hip;
		float d = reach.Length;
		if ( d < 0.01f || upper < 0.01f || lower < 0.01f ) return;
		var along = reach / d;
		d = Math.Clamp( d, MathF.Abs( upper - lower ) + 0.01f, ( upper + lower ) * 0.9995f );
		// The knee goes the side of the hip-to-ankle line Snake's is on (ahead, if his leg is straight)
		var bend = ( knee - hip ) - along * Dot( knee - hip, along );
		if ( bend.Length < 0.05f ) bend = kneeAhead - along * Dot( kneeAhead, along );
		if ( bend.Length < 0.001f ) return;
		bend = bend.Normal;
		float cos = Math.Clamp( ( upper * upper + d * d - lower * lower ) / ( 2f * upper * d ), -1f, 1f );
		float sin = MathF.Sqrt( MathF.Max( 0f, 1f - cos * cos ) );
		var newKnee = hip + along * ( upper * cos ) + bend * ( upper * sin );
		var newFoot = hip + along * d;
		rot[t] = Turn( knee - hip, newKnee - hip ) * rot[t];
		rot[c] = Turn( foot - knee, newFoot - newKnee ) * rot[c];
	}

	// ---- Binding the two skeletons (once per pair of models, shared) ----

	bool Bind( Model body, Model citizen )
	{
		if ( body == null || citizen == null ) return false;
		if ( body == boundSource && citizen == boundCitizen ) return tables != null && tables.Failed == null;
		boundSource = body;
		boundCitizen = citizen;
		tables = null;
		string key = body.ResourcePath + "#" + body.BoneCount + "|" + citizen.ResourcePath + "#" + citizen.BoneCount;
		bool share = !string.IsNullOrEmpty( body.ResourcePath ) && !string.IsNullOrEmpty( citizen.ResourcePath );
		MgsvRetargetTables found = null;
		if ( share && Shared.TryGetValue( key, out found ) ) tables = found;
		else
		{
			tables = new MgsvRetargetTables();
			tables.Failed = Build( tables, body, citizen );
			if ( tables.Failed != null ) Log.Warning( "MGSV Player: your own look can't follow " + body.ResourcePath + " on " + citizen.ResourcePath + ": " + tables.Failed + ". Showing the Citizen's own moves" );
			if ( share ) Shared[key] = tables;
		}
		if ( tables.Failed != null ) return false;
		LegScale = tables.LegScale;
		// This player's own arrays, from the rest
		bones = new global::Transform[tables.SourceCount];
		pos = new Vector3[tables.Count];
		rot = new Rotation[tables.Count];
		delta = new Rotation[tables.Count];
		for ( int i = 0; i < tables.Count; i++ )
		{
			pos[i] = tables.RestPosition[i];
			rot[i] = tables.RestRotation[i];
			delta[i] = Rotation.Identity;
		}
		return true;
	}

	/// <summary>Builds the bone tables; null when done, else why not.</summary>
	static string Build( MgsvRetargetTables t, Model body, Model citizen )
	{
		var foxNames = Names( body, FacingBone );
		var names = Names( citizen, null );
		int sourceCount = body.BoneCount;
		int count = citizen.BoneCount;
		t.SourceCount = sourceCount;
		t.Count = count;
		t.Parent = new int[count];
		t.Kind = new int[count];
		t.Token = new StringToken[count];
		t.RestOffset = new Vector3[count];
		t.RestTurn = new Rotation[count];
		t.RestPosition = new Vector3[count];
		t.RestRotation = new Rotation[count];
		t.Source = new int[count];
		t.SourceRestInverse = new Rotation[count];
		t.AlignedRest = new Rotation[count];
		t.BlendA = new int[count];
		t.BlendB = new int[count];
		t.TwistInput = new int[count];
		t.TwistWeight = new float[count];
		t.HoldHand = new int[count];
		t.HoldLeft = new bool[count];
		var align = new Rotation[count];

		var rest = new global::Transform[count];
		for ( int i = 0; i < count; i++ ) rest[i] = citizen.GetBoneTransform( i );
		var foxRest = new global::Transform[sourceCount];
		for ( int i = 0; i < sourceCount; i++ ) foxRest[i] = body.GetBoneTransform( i );
		t.SourceParent = new int[sourceCount];
		for ( int i = 0; i < sourceCount; i++ )
		{
			int p = body.GetBoneParent( i );
			t.SourceParent[i] = p >= 0 && p < sourceCount ? p : -1;
		}
		foreach ( var bone in citizen.Bones.AllBones )
			if ( bone.Index >= 0 && bone.Index < count ) t.Token[bone.Index] = bone.NameToken;

		for ( int i = 0; i < count; i++ )
		{
			int p = citizen.GetBoneParent( i );
			t.Parent[i] = p >= 0 && p < count ? p : -1;
			t.RestOffset[i] = Vector3.Zero;
			t.RestTurn[i] = Rotation.Identity;
			t.RestPosition[i] = rest[i].Position;
			t.RestRotation[i] = rest[i].Rotation;
			align[i] = Rotation.Identity;
			if ( t.Parent[i] >= 0 )
			{
				var up = rest[t.Parent[i]];
				t.RestOffset[i] = up.Rotation.Inverse * ( rest[i].Position - up.Position );
				t.RestTurn[i] = up.Rotation.Inverse * rest[i].Rotation;
			}
		}
		t.Order = Order( t.Parent, count );

		t.Pelvis = Find( names, "pelvis" );
		if ( t.Pelvis < 0 || t.Parent[t.Pelvis] >= 0 ) return "no pelvis at its root";

		// Only what hangs from the pelvis is posed; under it, every bone is carried until it is driven
		for ( int i = 0; i < count; i++ )
		{
			int top = i;
			int guard = 0;
			while ( t.Parent[top] >= 0 && guard++ < count ) top = t.Parent[top];
			t.Kind[i] = top == t.Pelvis ? Carried : Untouched;
			string name = citizen.GetBoneName( i );
			if ( name == null ) name = "";
			if ( t.Kind[i] == Carried && ( name.Contains( "_twist" ) || name.Contains( "_helper" ) || name == "neck_clothing" ) ) t.Kind[i] = Helper;
		}

		// The rows, then the fingers
		var rows = new List<string>( Body );
		AddFingers( rows, "L", Fingers( body, t, foxNames, foxRest, Find( foxNames, "SKL_013_LHAND" ), LeftFingers ) );
		AddFingers( rows, "R", Fingers( body, t, foxNames, foxRest, Find( foxNames, "SKL_023_RHAND" ), RightFingers ) );

		// The palms' normals, each side (worked out at the side's first palm row, once its forearm is lined up)
		var palmFox = new Vector3[2];
		var palmCitizen = new Vector3[2];
		var palmTried = new bool[2];

		int driven = 0;
		for ( int r = 0; r + 4 < rows.Count; r += 5 )
		{
			int i = Find( names, rows[r] );
			int f = Find( foxNames, rows[r + 1] );
			if ( i < 0 || f < 0 || t.Kind[i] == Untouched ) continue;
			string mode = rows[r + 4];
			var turn = Rotation.Identity;
			if ( mode == "palm" || mode == "tip" )
			{
				int side = rows[r].EndsWith( "_L" ) ? 0 : 1;
				if ( !palmTried[side] )
				{
					palmTried[side] = true;
					Palm( rows, side, names, foxNames, rest, foxRest, t.Parent, align, palmFox, palmCitizen );
				}
				// Without a palm (a finger missing), lined up along the bone the arms' way
				if ( palmFox[side].Length < 0.5f ) mode = mode == "tip" ? "parent" : "aim";
				else
				{
					Vector3 citizenAlong;
					Vector3 foxAlong;
					if ( mode == "tip" )
					{
						// A fingertip has no joint past it: along its own rest direction (its parent's way to it, turned as it is)
						int p = t.Parent[i];
						int fp = t.SourceParent[f];
						citizenAlong = p < 0 ? Vector3.Zero : rest[i].Rotation * ( rest[p].Rotation.Inverse * ( rest[i].Position - rest[p].Position ) );
						foxAlong = fp < 0 ? Vector3.Zero : foxRest[f].Rotation * ( foxRest[fp].Rotation.Inverse * ( foxRest[f].Position - foxRest[fp].Position ) );
					}
					else
					{
						int i2 = Find( names, rows[r + 2] );
						int f2 = Find( foxNames, rows[r + 3] );
						citizenAlong = i2 < 0 ? Vector3.Zero : rest[i2].Position - rest[i].Position;
						foxAlong = f2 < 0 ? Vector3.Zero : foxRest[f2].Position - foxRest[f].Position;
					}
					turn = AlignWith( citizenAlong, foxAlong, palmCitizen[side], palmFox[side] );
				}
			}
			if ( mode == "aim" )
			{
				int i2 = Find( names, rows[r + 2] );
				int f2 = Find( foxNames, rows[r + 3] );
				if ( i2 >= 0 && f2 >= 0 ) turn = Align( rest[i2].Position - rest[i].Position, foxRest[f2].Position - foxRest[f].Position );
			}
			else if ( mode == "parent" && t.Parent[i] >= 0 ) turn = align[t.Parent[i]];
			t.Kind[i] = Driven;
			t.Source[i] = f;
			align[i] = turn;
			t.SourceRestInverse[i] = foxRest[f].Rotation.Inverse;
			t.AlignedRest[i] = turn * rest[i].Rotation;
			driven++;
		}
		if ( t.Kind[t.Pelvis] != Driven ) return "no SKL_000_WAIST";

		// The Citizen's middle spine bone has no Fox bone: half way between the ones below and above
		int spine1 = Find( names, "spine_1" );
		int spine0 = Find( names, "spine_0" );
		int spine2 = Find( names, "spine_2" );
		if ( spine1 >= 0 && spine0 >= 0 && spine2 >= 0 && t.Kind[spine0] == Driven && t.Kind[spine2] == Driven )
		{
			t.Kind[spine1] = Blended;
			t.BlendA[spine1] = spine0;
			t.BlendB[spine1] = spine2;
			t.AlignedRest[spine1] = Rotation.Slerp( align[spine0], align[spine2], 0.5f, true ) * rest[spine1].Rotation;
		}

		// The hips: the middle of the thighs' heads, on both
		t.FoxLeftHip = Find( foxNames, "SKL_030_LTHIGH" );
		t.FoxRightHip = Find( foxNames, "SKL_040_RTHIGH" );
		int leftHip = Find( names, "leg_upper_L" );
		int rightHip = Find( names, "leg_upper_R" );
		if ( t.FoxLeftHip < 0 || t.FoxRightHip < 0 || leftHip < 0 || rightHip < 0 ) return "no thighs";
		t.FoxHipRest = ( foxRest[t.FoxLeftHip].Position + foxRest[t.FoxRightHip].Position ) * 0.5f;
		t.CitizenHipRest = ( rest[leftHip].Position + rest[rightHip].Position ) * 0.5f;
		t.HipInPelvis = rest[t.Pelvis].Rotation.Inverse * ( t.CitizenHipRest - rest[t.Pelvis].Position );
		t.ForwardInPelvis = rest[t.Pelvis].Rotation.Inverse * Vector3.Forward;

		// The legs, and how much shorter the Citizen's are
		t.Legs = LegOf( t, 0, names, foxNames, rest, foxRest, "leg_upper_L", "leg_lower_L", "ankle_L", "SKL_030_LTHIGH", "SKL_031_LLEG", "SKL_032_LFOOT" )
			&& LegOf( t, 1, names, foxNames, rest, foxRest, "leg_upper_R", "leg_lower_R", "ankle_R", "SKL_040_RTHIGH", "SKL_041_RLEG", "SKL_042_RFOOT" );
		t.LegScale = 1f;
		if ( t.Legs )
		{
			float citizenLeg = ( rest[t.Calf[0]].Position - rest[t.Thigh[0]].Position ).Length + ( rest[t.Ankle[0]].Position - rest[t.Calf[0]].Position ).Length;
			int foxKnee = Find( foxNames, "SKL_031_LLEG" );
			float foxLeg = ( foxRest[foxKnee].Position - foxRest[t.FoxLeftHip].Position ).Length + ( foxRest[t.FoxAnkle[0]].Position - foxRest[foxKnee].Position ).Length;
			if ( foxLeg > 1f ) t.LegScale = Math.Clamp( citizenLeg / foxLeg, 0.25f, 4f );
		}

		// The twist bones that take a share of a driven bone's twist (the Citizen's own TiltTwist constraints)
		string[] sides = new string[] { "L", "R" };
		foreach ( var side in sides )
		{
			for ( int k = 0; k < TwistBones.Length; k++ )
			{
				int s = Find( names, TwistBones[k].Replace( "?", side ) );
				int input = Find( names, TwistInputs[k].Replace( "?", side ) );
				if ( s < 0 || input < 0 || t.Kind[s] != Helper || t.Parent[s] < 0 ) continue;
				if ( t.Kind[input] != Driven || t.Parent[input] < 0 ) continue;
				t.Kind[s] = Twist;
				t.TwistInput[s] = input;
				t.TwistWeight[s] = TwistWeights[k];
			}
		}

		// The hold bones (what he holds hangs from them), turned as Snake's hands are
		int foxLeftHand = Find( foxNames, "SKL_013_LHAND" );
		int foxRightHand = Find( foxNames, "SKL_023_RHAND" );
		HoldOf( t, Find( names, "hold_L" ), Find( names, "hand_L" ), foxLeftHand, true );
		HoldOf( t, Find( names, "hold_R" ), Find( names, "hand_R" ), foxRightHand, false );

		// What mustn't go through the floor lying low
		int contacts = ContactBones.Length;
		t.Contact = new int[contacts];
		t.ContactFront = new float[contacts];
		t.ContactBack = new float[contacts];
		t.ContactSide = new float[contacts];
		t.ContactRound = new float[contacts];
		for ( int c = 0; c < contacts; c++ )
		{
			int i = Find( names, ContactBones[c] );
			t.Contact[c] = i >= 0 && t.Kind[i] != Untouched ? i : -1;
			t.ContactFront[c] = ContactFront[c];
			t.ContactBack[c] = ContactBack[c];
			t.ContactSide[c] = ContactSide[c];
			t.ContactRound[c] = ContactRound[c];
		}

		// For the watch (his left upper arm at rest is his T) and the first report
		t.RestProbe = Find( names, "arm_upper_L" );
		if ( t.RestProbe >= 0 && t.Kind[t.RestProbe] != Driven ) t.RestProbe = -1;
		t.HelperName = "arm_lower_L_twist1";
		t.HelperProbe = Find( names, t.HelperName );
		t.CarriedName = "finger_index_meta_L";
		t.CarriedProbe = Find( names, t.CarriedName );
		if ( t.CarriedProbe >= 0 && t.Kind[t.CarriedProbe] != Carried ) t.CarriedProbe = -1;

		// Which Fox bones to read: those driven, those the hips, ankles and hold bones are read from, with their parents
		var needed = new bool[sourceCount];
		for ( int i = 0; i < count; i++ )
		{
			if ( t.Kind[i] == Driven ) Need( t, needed, t.Source[i] );
			if ( t.Kind[i] == Hold ) Need( t, needed, t.HoldHand[i] );
		}
		Need( t, needed, t.FoxLeftHip );
		Need( t, needed, t.FoxRightHip );
		if ( t.Legs )
		{
			Need( t, needed, t.FoxAnkle[0] );
			Need( t, needed, t.FoxAnkle[1] );
		}
		var depth = new int[sourceCount];
		var read = new List<int>();
		for ( int i = 0; i < sourceCount; i++ )
		{
			if ( !needed[i] ) continue;
			int d = 0;
			for ( int p = t.SourceParent[i]; p >= 0 && d < sourceCount; p = t.SourceParent[p] ) d++;
			depth[i] = d;
			read.Add( i );
		}
		read.Sort( ( a, b ) => depth[a] != depth[b] ? depth[a].CompareTo( depth[b] ) : a.CompareTo( b ) );
		t.SourceOrder = read.ToArray();

		int set = 0;
		for ( int i = 0; i < count; i++ ) if ( t.Kind[i] != Untouched ) set++;
		Log.Info( "MGSV Player: your own look: " + driven + " of " + count + " Citizen bones follow " + body.ResourcePath + " (" + set + " posed, "
			+ t.SourceOrder.Length + " of his " + sourceCount + " bones read; legs x" + t.LegScale.ToString( "0.00" ) + ( t.Legs ? "" : ", no leg IK" ) + ")" );
		return null;
	}

	static void HoldOf( MgsvRetargetTables t, int hold, int hand, int foxHand, bool left )
	{
		if ( hold < 0 || hand < 0 || foxHand < 0 ) return;
		if ( t.Parent[hold] != hand || t.Kind[hand] != Driven || t.Kind[hold] == Untouched ) return;
		t.Kind[hold] = Hold;
		t.HoldHand[hold] = foxHand;
		t.HoldLeft[hold] = left;
	}

	static void Need( MgsvRetargetTables t, bool[] needed, int bone )
	{
		for ( int b = bone; b >= 0 && !needed[b]; b = t.SourceParent[b] ) needed[b] = true;
	}

	static bool LegOf( MgsvRetargetTables t, int side, Dictionary<string, int> names, Dictionary<string, int> foxNames, global::Transform[] rest, global::Transform[] foxRest,
		string upper, string lower, string foot, string foxUpper, string foxLower, string foxFoot )
	{
		t.Thigh[side] = Find( names, upper );
		t.Calf[side] = Find( names, lower );
		t.Ankle[side] = Find( names, foot );
		t.FoxAnkle[side] = Find( foxNames, foxFoot );
		if ( t.Thigh[side] < 0 || t.Calf[side] < 0 || t.Ankle[side] < 0 || t.FoxAnkle[side] < 0 ) return false;
		if ( Find( foxNames, foxUpper ) < 0 || Find( foxNames, foxLower ) < 0 ) return false;
		// The chain the solver assumes: pelvis, thigh, calf, ankle, all driven
		if ( t.Parent[t.Thigh[side]] != t.Pelvis || t.Parent[t.Calf[side]] != t.Thigh[side] || t.Parent[t.Ankle[side]] != t.Calf[side] ) return false;
		if ( t.Kind[t.Thigh[side]] != Driven || t.Kind[t.Calf[side]] != Driven || t.Kind[t.Ankle[side]] != Driven ) return false;
		t.FoxAnkleRest[side] = foxRest[t.FoxAnkle[side]].Position;
		t.CitizenAnkleRest[side] = rest[t.Ankle[side]].Position;
		return true;
	}

	/// <summary>
	/// One side's palm normals, Fox and Citizen: across the knuckles (index to pinky, the Citizen's to its ring) times
	/// along the hand (to the middle knuckle). The Citizen's is flipped if, turned as its forearm is lined up, it faces
	/// away from Snake's. Left zero when a finger is missing.
	/// </summary>
	static void Palm( List<string> rows, int side, Dictionary<string, int> names, Dictionary<string, int> foxNames,
		global::Transform[] rest, global::Transform[] foxRest, int[] parent, Rotation[] align, Vector3[] palmFox, Vector3[] palmCitizen )
	{
		string s = side == 0 ? "L" : "R";
		// The Fox finger names for this side are in the rows: the finger_<name>_0 rows' Fox bone
		string foxIndex = FoxOf( rows, "finger_index_0_" + s );
		string foxMiddle = FoxOf( rows, "finger_middle_0_" + s );
		string foxPinky = FoxOf( rows, "pinky_" + s );
		int fh = Find( foxNames, side == 0 ? "SKL_013_LHAND" : "SKL_023_RHAND" );
		int fi = Find( foxNames, foxIndex );
		int fm = Find( foxNames, foxMiddle );
		int fp = Find( foxNames, foxPinky );
		int ch = Find( names, "hand_" + s );
		int ci = Find( names, "finger_index_0_" + s );
		int cm = Find( names, "finger_middle_0_" + s );
		int cr = Find( names, "finger_ring_0_" + s );
		if ( fh < 0 || fi < 0 || fm < 0 || fp < 0 || ch < 0 || ci < 0 || cm < 0 || cr < 0 ) return;
		var nF = Cross( foxRest[fi].Position - foxRest[fp].Position, foxRest[fm].Position - foxRest[fh].Position );
		var nC = Cross( rest[ci].Position - rest[cr].Position, rest[cm].Position - rest[ch].Position );
		if ( nF.Length < 0.001f || nC.Length < 0.001f ) return;
		nF = nF.Normal;
		nC = nC.Normal;
		int forearm = parent[ch];
		var arm = forearm >= 0 ? align[forearm] : Rotation.Identity;
		if ( Dot( arm * nC, nF ) < 0f ) nC = nC * -1f;
		palmFox[side] = nF;
		palmCitizen[side] = nC;
	}

	/// <summary>The Fox bone a row gives a Citizen bone (the pinky's is kept under "pinky_&lt;side&gt;", a row of no Citizen bone).</summary>
	static string FoxOf( List<string> rows, string citizenBone )
	{
		for ( int r = 0; r + 4 < rows.Count; r += 5 )
			if ( rows[r] == citizenBone ) return rows[r + 1];
		return None;
	}

	/// <summary>
	/// The rows for one hand's fingers: thumb, index, middle and ring, three bones each, and the ring's carpal, lined
	/// up by the palm; the hand aims at the middle finger's knuckle with the palm too. The pinky's knuckle is kept in a
	/// row of no Citizen bone, for the palm's normal.
	/// </summary>
	static void AddFingers( List<string> rows, string side, string[] fox )
	{
		if ( fox == null ) return;
		for ( int f = 0; f < CitizenFingers.Length; f++ )
		{
			string stem = "finger_" + CitizenFingers[f] + "_";
			for ( int j = 0; j < 3; j++ )
			{
				rows.Add( stem + j + "_" + side );
				rows.Add( fox[f * 3 + j] );
				rows.Add( j < 2 ? stem + ( j + 1 ) + "_" + side : None );
				rows.Add( j < 2 ? fox[f * 3 + j + 1] : None );
				rows.Add( j < 2 ? "palm" : "tip" );
			}
		}
		if ( !string.IsNullOrEmpty( fox[15] ) )
		{
			rows.Add( "finger_ring_meta_" + side );
			rows.Add( fox[15] );
			rows.Add( "finger_ring_0_" + side );
			rows.Add( fox[9] );
			rows.Add( "palm" );
		}
		// The pinky's knuckle, for the palm (no Citizen bone of that name, so it drives nothing)
		rows.Add( "pinky_" + side );
		rows.Add( fox[12] );
		rows.Add( None );
		rows.Add( None );
		rows.Add( "none" );
		// The hand aims at the middle finger's knuckle (without fingers it is lined up as the forearm)
		if ( string.IsNullOrEmpty( fox[6] ) ) return;
		for ( int r = 0; r + 4 < rows.Count; r += 5 )
			if ( rows[r] == "hand_" + side )
			{
				rows[r + 2] = "finger_middle_0_" + side;
				rows[r + 3] = fox[6];
				rows[r + 4] = "palm";
			}
	}

	/// <summary>One Fox hand's fingers in <see cref="LeftFingers"/>' order: by The Phantom Pain's names, else by shape; null if neither.</summary>
	static string[] Fingers( Model body, MgsvRetargetTables t, Dictionary<string, int> foxNames, global::Transform[] foxRest, int hand, string[] known )
	{
		if ( hand < 0 ) return null;
		bool all = true;
		foreach ( var name in known ) if ( Find( foxNames, name ) < 0 ) all = false;
		if ( all ) return known;
		return FingersByShape( body, t, foxRest, hand );
	}

	/// <summary>
	/// The fingers by their shape: chains of three bones under the hand, or under a carpal that has two of them. The
	/// thumb's starts nearest the wrist; the others go from the most forward (index) back (in the rest's T, palms
	/// down, forward is +X). Longer chains (the extra hand pieces some arms add) are left out.
	/// </summary>
	static string[] FingersByShape( Model body, MgsvRetargetTables t, global::Transform[] foxRest, int hand )
	{
		int sourceCount = t.SourceCount;
		var children = new List<int>[sourceCount];
		for ( int i = 0; i < sourceCount; i++ ) children[i] = new List<int>();
		for ( int i = 0; i < sourceCount; i++ )
		{
			int p = t.SourceParent[i];
			if ( p >= 0 ) children[p].Add( i );
		}
		var starts = new List<int>();
		int carpal = -1;
		foreach ( int c in children[hand] )
		{
			if ( Chain( children, c ) == 3 ) starts.Add( c );
			else
			{
				var under = new List<int>();
				foreach ( int g in children[c] ) if ( Chain( children, g ) == 3 ) under.Add( g );
				if ( under.Count >= 2 && carpal < 0 )
				{
					carpal = c;
					starts.AddRange( under );
				}
			}
		}
		if ( starts.Count < 4 ) return null;
		var wrist = foxRest[hand].Position;
		int thumb = starts[0];
		foreach ( int s in starts )
			if ( ( foxRest[s].Position - wrist ).Length < ( foxRest[thumb].Position - wrist ).Length ) thumb = s;
		starts.Remove( thumb );
		starts.Sort( ( a, b ) => foxRest[b].Position.x.CompareTo( foxRest[a].Position.x ) );
		starts.Insert( 0, thumb );
		var result = new string[16];
		for ( int f = 0; f < 5; f++ )
		{
			int bone = f < starts.Count ? starts[f] : -1;
			for ( int j = 0; j < 3; j++ )
			{
				result[f * 3 + j] = bone >= 0 ? body.GetBoneName( bone ) : None;
				if ( bone >= 0 ) bone = children[bone].Count == 1 ? children[bone][0] : -1;
			}
		}
		result[15] = carpal >= 0 ? body.GetBoneName( carpal ) : None;
		return result;
	}

	static int Chain( List<int>[] children, int bone )
	{
		int length = 1;
		while ( children[bone].Count == 1 && length < 8 )
		{
			bone = children[bone][0];
			length++;
		}
		return children[bone].Count == 0 ? length : -1;
	}

	/// <summary>Parents before children.</summary>
	static int[] Order( int[] parent, int count )
	{
		var depth = new int[count];
		var list = new List<int>();
		for ( int i = 0; i < count; i++ )
		{
			int d = 0;
			int p = parent[i];
			while ( p >= 0 && d < count )
			{
				d++;
				p = parent[p];
			}
			depth[i] = d;
			list.Add( i );
		}
		list.Sort( ( a, b ) => depth[a] != depth[b] ? depth[a].CompareTo( depth[b] ) : a.CompareTo( b ) );
		return list.ToArray();
	}

	/// <summary>A model's bones by name (any case), leaving one out (the Fox facing bone, which no Citizen bone takes).</summary>
	static Dictionary<string, int> Names( Model model, string skip )
	{
		var names = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < model.BoneCount; i++ )
		{
			string name = model.GetBoneName( i );
			if ( string.IsNullOrEmpty( name ) || names.ContainsKey( name ) ) continue;
			if ( skip != null && string.Equals( name, skip, StringComparison.OrdinalIgnoreCase ) ) continue;
			names[name] = i;
		}
		return names;
	}

	static int Find( Dictionary<string, int> names, string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return -1;
		int index = -1;
		return names.TryGetValue( name, out index ) ? index : -1;
	}

	// ---- Rotations ----

	/// <summary>
	/// The turn that lines the Citizen's rest bone up with the Fox one: its direction onto the Fox bone's, keeping the
	/// same model axis (the one least along either) on the same side, so an arm swings down from the T about the
	/// forward axis without twisting.
	/// </summary>
	static Rotation Align( Vector3 citizenAlong, Vector3 foxAlong )
	{
		if ( citizenAlong.Length < 0.001f || foxAlong.Length < 0.001f ) return Rotation.Identity;
		var c = citizenAlong.Normal;
		var f = foxAlong.Normal;
		var side = Vector3.Forward;
		float worst = Along( c, f, Vector3.Forward );
		float up = Along( c, f, Vector3.Up );
		if ( up < worst )
		{
			side = Vector3.Up;
			worst = up;
		}
		if ( Along( c, f, Vector3.Left ) < worst ) side = Vector3.Left;
		return Rotation.LookAt( f, side ) * Rotation.LookAt( c, side ).Inverse;
	}

	/// <summary>The turn that lines a Citizen hand or finger up with the Fox one: along the bone, the palm's normal kept on the same side.</summary>
	static Rotation AlignWith( Vector3 citizenAlong, Vector3 foxAlong, Vector3 citizenNormal, Vector3 foxNormal )
	{
		if ( citizenAlong.Length < 0.001f || foxAlong.Length < 0.001f ) return Rotation.Identity;
		var c = citizenAlong.Normal;
		var f = foxAlong.Normal;
		// A normal (nearly) along the bone gives no roll: the arms' way then
		if ( MathF.Abs( Dot( c, citizenNormal ) ) > 0.95f || MathF.Abs( Dot( f, foxNormal ) ) > 0.95f ) return Align( citizenAlong, foxAlong );
		return Rotation.LookAt( f, foxNormal ) * Rotation.LookAt( c, citizenNormal ).Inverse;
	}

	static float Along( Vector3 a, Vector3 b, Vector3 axis )
	{
		return MathF.Max( MathF.Abs( Dot( a, axis ) ), MathF.Abs( Dot( b, axis ) ) );
	}

	/// <summary>A rotation's angle in degrees.</summary>
	static float Angle( Rotation r )
	{
		float w = Math.Clamp( MathF.Abs( r.w ), 0f, 1f );
		return 2f * MathF.Acos( w ) * 57.29578f;
	}

	/// <summary>The shortest turn taking direction <paramref name="from"/> onto <paramref name="to"/>.</summary>
	static Rotation Turn( Vector3 from, Vector3 to )
	{
		if ( from.Length < 0.0001f || to.Length < 0.0001f ) return Rotation.Identity;
		var a = from.Normal;
		var b = to.Normal;
		float dot = Dot( a, b );
		if ( dot > 0.99999f ) return Rotation.Identity;
		if ( dot < -0.9999f )
		{
			// Half a turn about any axis square to it
			var axis = Cross( a, MathF.Abs( a.x ) < 0.9f ? Vector3.Forward : Vector3.Left ).Normal;
			return new Rotation( axis.x, axis.y, axis.z, 0f );
		}
		var cross = Cross( a, b );
		return new Rotation( cross.x, cross.y, cross.z, 1f + dot ).Normal;
	}

	static float Dot( Vector3 a, Vector3 b )
	{
		return a.x * b.x + a.y * b.y + a.z * b.z;
	}

	static Vector3 Cross( Vector3 a, Vector3 b )
	{
		return new Vector3( a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x );
	}
}

/// <summary>
/// What matches one Fox body to one Citizen model, worked out once (<see cref="MgsvRetarget"/>) and shared by every
/// player posed from that pair. Per Citizen bone by index unless said.
/// </summary>
public sealed class MgsvRetargetTables
{
	/// <summary>Why the pair can't be matched, or null.</summary>
	public string Failed;

	// The Fox bones: how many, each one's parent, and the ones read each frame (parents first)
	public int SourceCount;
	public int[] SourceParent;
	public int[] SourceOrder;

	public int Count;
	public int[] Parent;
	public int[] Order;
	public int[] Kind;
	public StringToken[] Token;
	public Vector3[] RestOffset;
	public Rotation[] RestTurn;
	public Vector3[] RestPosition;
	public Rotation[] RestRotation;
	public int[] Source;
	public Rotation[] SourceRestInverse;
	public Rotation[] AlignedRest;
	public int[] BlendA;
	public int[] BlendB;
	public int[] TwistInput;
	public float[] TwistWeight;
	public int[] HoldHand;
	public bool[] HoldLeft;

	// The hips, the legs and the feet
	public int Pelvis;
	public int FoxLeftHip;
	public int FoxRightHip;
	public Vector3 FoxHipRest;
	public Vector3 CitizenHipRest;
	public Vector3 HipInPelvis;
	public Vector3 ForwardInPelvis;
	public readonly int[] Thigh = new int[2];
	public readonly int[] Calf = new int[2];
	public readonly int[] Ankle = new int[2];
	public readonly int[] FoxAnkle = new int[2];
	public readonly Vector3[] FoxAnkleRest = new Vector3[2];
	public readonly Vector3[] CitizenAnkleRest = new Vector3[2];
	public bool Legs;
	public float LegScale = 1f;

	// Lying low: the bones kept above the floor, and how deep the body is about each (ahead, behind, aside, at least)
	public int[] Contact;
	public float[] ContactFront;
	public float[] ContactBack;
	public float[] ContactSide;
	public float[] ContactRound;

	// The watch's bone (its rest is his T), and the first report's
	public int RestProbe = -1;
	public int HelperProbe = -1;
	public string HelperName;
	public int CarriedProbe = -1;
	public string CarriedName;
}

/// <summary>What the retarget costs, every player's Drive together: logged as an average every 10 s.</summary>
public sealed class MgsvRetargetCost
{
	double total;
	int poses;
	RealTimeSince since;
	bool started;

	public void Add( double microseconds )
	{
		if ( !started )
		{
			started = true;
			since = 0;
		}
		total += microseconds;
		poses++;
		if ( since < 10f ) return;
		Log.Info( "MGSV Player: your own look cost " + ( total / poses ).ToString( "0" ) + " us a pose on average, " + poses + " poses in the last "
			+ ( (float)since ).ToString( "0" ) + " s (every player posed on this machine)" );
		total = 0;
		poses = 0;
		since = 0;
	}
}
