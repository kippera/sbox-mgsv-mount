using FoxEngine.Formats;
using FoxEngine.Mounts;
using Sandbox.Animation;

namespace FoxEngine.Resource;

/// <summary>
/// "soldier.ag" below an armed soldier's model: an animation graph built at run time from the same decoded clips the
/// model bakes, so soldiers blend between standing, walking and running, cross-fade between their relaxed, alert and
/// checking stances, and play one-shots (the start at a noise) over whatever they are doing. Baked sequences can't
/// feed a graph, so the loader makes a skeleton (the model's bones at their bind offsets, no rotation, as the model
/// has them) and one clip per role from the same per-frame bone transforms <see cref="AnimationBaker"/> uses.
/// <para>
/// Parameters, set each frame by <see cref="Npc.MgsvSoldier"/>: <c>moving</c> (he is walking or running: the walks fade
/// in over the standing loops; never in one blend space with them, which plays its clips in step: the 10.8 s idle was
/// rushed through at the 1.3 s walk's pace, and the walk dragged, until he had his full speed),
/// <c>speed</c> (inches per second over the ground; kept while he stops),
/// <c>move_x</c> and <c>move_y</c> (the same velocity in his own frame: forward, left), <c>stance</c> (relaxed, alert,
/// check, check_alt, crouch, cover), <c>aim</c> (0 to 1: the upper-body aim layer's weight), <c>aim_yaw</c> and
/// <c>aim_pitch</c> (degrees from his facing to the target, left and up positive), <c>aim_shield</c> and <c>aim_rocket</c>
/// (weights of the same layer behind a shield and with a launcher on his shoulder, over it), <c>look</c>, <c>look_yaw</c> and
/// <c>look_pitch</c> (the head turn: weight, and degrees from his facing, left and up positive),
/// <c>action</c> (the one-shot role) and <c>acting</c> (true while it plays; dropped for a frame to replay the same role),
/// <c>legs</c> and <c>whole</c> (weights, one less the other: a one-shot from the waist up over walking legs, or on all of him).
/// </para>
/// <para>
/// Layers, bottom to top: locomotion by stance (on the ready stances a 2D blend of the eight directional ready walks, so
/// he strafes and back-pedals facing his target); the game's aim sheet on the bones from the spine up (a 2D blend of its
/// eight held frames, each placed at the angle its hands point, measured against the ready idle), blended in model space
/// so the rifle points where the sheet says whatever the hips do; the head turned by a look-at chain; one-shots on top.
/// </para>
/// </summary>
internal sealed class SoldierGraphLoader( CharacterRecipe recipe ) : ResourceLoader<FoxMount>
{
	public const string ChildName = "soldier.ag";

	/// <summary>Speeds the blend spaces place their clips at, inches per second (as the soldier walks and runs).</summary>
	public const float WalkSpeed = 55f, CautionSpeed = 48f, RunSpeed = 180f;

	static readonly Dictionary<string, (CharacterGeometry Geometry, List<AnimationClip> Clips)> remembered = new();

	/// <summary>The model loader hands over what it built, so the graph doesn't build the character a second time.</summary>
	internal static void Remember( string id, CharacterGeometry geometry, List<AnimationClip> clips )
	{
		lock ( remembered ) remembered[id] = (geometry, clips);
	}

	/// <summary>The character the model loader built for <paramref name="id"/>, or null (then build it again).</summary>
	internal static CharacterGeometry RememberedGeometry( string id )
	{
		lock ( remembered ) return remembered.TryGetValue( id, out var known ) ? known.Geometry : null;
	}

	protected override object Load()
	{
		CharacterGeometry geometry;
		List<AnimationClip> clips;
		lock ( remembered )
		{
			if ( remembered.TryGetValue( recipe.Id, out var known ) ) (geometry, clips) = known;
			else (geometry, clips) = (null, null);
		}
		if ( geometry is null )
		{
			geometry = CharacterLoader.Builders.For( Host ).Build( recipe );
			clips = Host.Motions.ClipsFor( recipe, geometry );
		}
		if ( geometry.IsEmpty || clips is not { Count: > 0 } ) return null;

		string model = Path.Substring( 0, Path.Length - ChildName.Length - 1 );
		var skeleton = BuildSkeleton( geometry, $"{model}/soldier.skel" );
		var byRole = new Dictionary<string, Clip>( StringComparer.OrdinalIgnoreCase );
		AnimationClip sheet = null, aimIdle = null, shieldSheet = null, rocketSheet = null;
		foreach ( var clip in clips )
		{
			if ( clip is not { FrameCount: > 0 } ) continue;
			if ( clip.Name == MotionRoles.AimSheet ) { sheet ??= clip; continue; }
			if ( clip.Name == MotionRoles.ShieldSheet ) { shieldSheet ??= clip; continue; }
			if ( clip.Name == MotionRoles.RocketSheet ) { rocketSheet ??= clip; continue; }
			if ( clip.Name == MotionRoles.AimIdle ) aimIdle ??= clip;
			if ( !byRole.ContainsKey( clip.Name ) )
				byRole[clip.Name] = BuildClip( skeleton, geometry, clip, $"{model}/{clip.Name}.anim" );
		}

		if ( !byRole.ContainsKey( MotionRoles.Idle ) ) return null;
		var aimPoses = sheet is not null && aimIdle is not null && skeleton.MaskCount > 0 ? AimPoses( skeleton, geometry, sheet, aimIdle, model ) : null;
		// Behind a shield and with a launcher up, where the right hand points its weapon
		List<(Vector2 Angles, Clip Pose)> Held( AnimationClip of ) => aimPoses is null || of is null ? null : AimPoses( skeleton, geometry, of, aimIdle, model, of.Name, byHand: true );
		var shieldPoses = Held( shieldSheet );
		var rocketPoses = Held( rocketSheet );
		int headIndex = HeadBones.Select( b => BoneIndex( geometry, b ) ).FirstOrDefault( i => i > 0, -1 );
		Log.Info( $"FoxEngine: soldier graph for {model}: aim sheet {( sheet is null ? "missing" : "found" )}, aim idle {( aimIdle is null ? "missing" : "found" )}, "
			+ $"masks {skeleton.MaskCount}, aim poses {aimPoses?.Count ?? 0} (shield {shieldPoses?.Count ?? 0}, rocket {rocketPoses?.Count ?? 0}), head bone {( headIndex > 0 ? geometry.Bones[headIndex].Name : "none" )}, {CheckCues( byRole )}" );
		return BuildGraph( skeleton, geometry, byRole, aimPoses, shieldPoses, rocketPoses, Fades( geometry, clips ) );
	}

	/// <summary>
	/// How long each one-shot takes to fade in and out: the further its first and last frames are from the nearest of
	/// the standing loops, the longer, so that the fade doesn't move him much faster than the clips do. (At a flat
	/// quarter second, the ones that begin far off, the start at a noise or a grenade throw, seemed to play fast at both
	/// ends.) A hit stays sudden.
	/// </summary>
	static Dictionary<string, (float In, float Out)> Fades( CharacterGeometry geometry, List<AnimationClip> clips )
	{
		const float Pace = 0.9f, Least = 0.2f, Most = 0.45f; // metres a second, averaged over the bones; seconds
		BoneTransform[] Frame( AnimationClip clip, bool last )
		{
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
			return pose.Model( last ? pose.FrameCount - 1 : 0 );
		}
		var stances = clips.Where( c => c is { FrameCount: > 0 } && c.Name is MotionRoles.Idle or MotionRoles.AimIdle or MotionRoles.CrouchIdle ).Select( c => Frame( c, false ) ).ToArray();
		float Fade( BoneTransform[] frame, float seconds, float most )
		{
			float nearest = stances.Min( s =>
			{
				float sum = 0f;
				for ( int b = 0; b < frame.Length; b++ ) sum += ( frame[b].Position - s[b].Position ).Length();
				return sum / frame.Length;
			} );
			return MathF.Min( Math.Clamp( nearest * 0.0254f / Pace, Least, most ), MathF.Max( seconds * 0.35f, 0.1f ) );
		}
		var fades = new Dictionary<string, (float In, float Out)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var clip in clips )
			if ( clip is { FrameCount: > 1 } && MotionRoles.IsOneShot( clip.Name ) && !fades.ContainsKey( clip.Name ) )
				fades[clip.Name] = (Fade( Frame( clip, false ), clip.Duration, Array.IndexOf( MotionRoles.Reactions, clip.Name ) >= 0 ? Least : Most ), Fade( Frame( clip, true ), clip.Duration, Most ));
		return fades;
	}

	/// <summary>The mask the aim layer plays on: the spine and everything above it.</summary>
	internal const string UpperBody = "upper_body";

	/// <summary>Bones the measurements and the head turn need, by the human rig's names.</summary>
	internal const string SpineBone = "SKL_001_SPINE", NeckBone = "SKL_003_NECK", RightShoulder = "SKL_020_RSHLD", LeftHand = "SKL_013_LHAND";
	internal static readonly string[] HeadBones = { "SKL_004_HEAD", "SKL_005_HEAD" };

	/// <summary>The head look-at's reference bone: the facing bone, or the waist on a skeleton with no room for it.</summary>
	internal static string LookReference( CharacterGeometry geometry ) => AnimationBaker.HasFacing( geometry ) ? AnimationBaker.FacingBone : geometry.Bones[0].Name;

	internal static int BoneIndex( CharacterGeometry geometry, string name )
		=> geometry.Bones.FindIndex( b => string.Equals( b.Name, name, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>
	/// The aim sheet's frames as held poses, each with the way it points the rifle relative to the ready idle (yaw left
	/// positive, pitch up positive, degrees). The rifle's line is taken from the right shoulder (the stock) to the left
	/// hand (the fore-grip). TPP's sheet measures as up / level / down across left, centre and right, its level centre
	/// frame matching the ready idle to a tenth of a degree. <paramref name="byHand"/>: by the way the right hand points what
	/// it holds instead (<see cref="Npc.SoldierArms.HandRotation"/>), for the sheets whose left hand isn't on the gun.
	/// </summary>
	internal static List<(Vector2 Angles, Clip Pose)> AimPoses( Skeleton skeleton, CharacterGeometry geometry, AnimationClip sheet, AnimationClip aimIdle, string model, string name = MotionRoles.AimSheet, bool byHand = false )
	{
		int shoulder = BoneIndex( geometry, RightShoulder ), hand = BoneIndex( geometry, byHand ? Npc.SoldierArms.HandBone : LeftHand );
		if ( shoulder < 0 || hand < 0 ) return null;

		Vector2 Direction( BoneTransform[] bones, int from, int to )
		{
			var d = byHand ? System.Numerics.Vector3.Transform( -System.Numerics.Vector3.UnitY, bones[to].Rotation ) : bones[to].Position - bones[from].Position;
			float yaw = MathF.Atan2( d.Y, d.X ) * 180f / MathF.PI;
			float pitch = MathF.Atan2( d.Z, MathF.Sqrt( d.X * d.X + d.Y * d.Y ) ) * 180f / MathF.PI;
			return new Vector2( yaw, pitch );
		}

		var centre = Direction( new CharacterPose( geometry, aimIdle, CharacterPose.RootMotion.InPlace ).Model( 0 ), shoulder, hand );
		var pose = new CharacterPose( geometry, sheet, CharacterPose.RootMotion.InPlace );
		var result = new List<(Vector2, Clip)>();
		for ( int f = 0; f < pose.FrameCount; f++ )
		{
			var angles = Direction( pose.Model( f ), shoulder, hand ) - centre;
			// Two frames pointing the same way would make a flat triangle in the blend space
			if ( result.Any( r => ( r.Item1 - angles ).Length < 5f ) ) continue;
			result.Add( (angles, BuildHeld( skeleton, geometry, pose, f, $"{model}/{name}_{f}.anim" )) );
		}
		return result.Count >= 3 ? result : null;
	}

	/// <summary>One frame of a clip, held (given twice so it has a length).</summary>
	internal static Clip BuildHeld( Skeleton skeleton, CharacterGeometry geometry, CharacterPose pose, int frame, string path )
	{
		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = 30 };
		var locals = new BoneTransform[geometry.Bones.Count];
		var transforms = new Transform[geometry.Bones.Count + ( AnimationBaker.HasFacing( geometry ) ? 1 : 0 )];
		if ( transforms.Length > locals.Length ) transforms[^1] = AnimationBaker.Facing;
		pose.Local( frame, locals );
		for ( int b = 0; b < locals.Length; b++ ) transforms[b] = AnimationBaker.ToEngine( locals[b] );
		builder.AddFrame( transforms );
		builder.AddFrame( transforms );
		return builder.Create( path );
	}

	/// <summary>The bones as the model has them: each at its bind position relative to its parent, unrotated.</summary>
	internal static Skeleton BuildSkeleton( CharacterGeometry geometry, string path )
	{
		var builder = new SkeletonBuilder();
		for ( int i = 0; i < geometry.Bones.Count; i++ )
		{
			var bone = geometry.Bones[i];
			var parent = bone.Parent >= 0 ? geometry.Bones[bone.Parent] : null;
			var local = new Transform( parent is null ? bone.Position : bone.Position - parent.Position );
			builder.AddBone( bone.Name, local, parent?.Name );
		}
		// The model's facing bone, last: the head look-at's reference (AnimationBaker.FacingBone)
		if ( AnimationBaker.HasFacing( geometry ) ) builder.AddBone( AnimationBaker.FacingBone, AnimationBaker.Facing, null );
		// The aim layer's mask: the spine up (its children inherit), nothing from the waist down
		if ( geometry.Bones.Count > 0 && BoneIndex( geometry, SpineBone ) > 0 )
			builder.AddBoneMask( UpperBody, new Dictionary<string, float> { [geometry.Bones[0].Name] = 0f, [SpineBone] = 1f } );
		return builder.Create( path );
	}

	/// <summary>One clip from the decoded frames, played in place (the mover carries the soldier).</summary>
	internal static Clip BuildClip( Skeleton skeleton, CharacterGeometry geometry, AnimationClip clip, string path )
	{
		var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = clip.FrameRate > 0 ? clip.FrameRate : 30 };
		var locals = new BoneTransform[geometry.Bones.Count];
		var frame = new Transform[geometry.Bones.Count + ( AnimationBaker.HasFacing( geometry ) ? 1 : 0 )];
		if ( frame.Length > locals.Length ) frame[^1] = AnimationBaker.Facing;
		// A one-frame clip is a held pose: given twice so it has a length
		int frames = Math.Max( pose.FrameCount, 2 );
		for ( int f = 0; f < frames; f++ )
		{
			pose.Local( Math.Min( f, pose.FrameCount - 1 ), locals );
			for ( int b = 0; b < locals.Length; b++ ) frame[b] = AnimationBaker.ToEngine( locals[b] );
			builder.AddFrame( frame );
		}
		// The clip's sound events ride in it, so the graph fires them as it plays it (Npc.SoldierSoundCue)
		// (if the engine refuses them, the clip is built without them: the graph must not fail over its sounds)
		if ( clip.Sounds is { Count: > 0 } && cueProblem is null )
		{
			try
			{
				foreach ( var sound in clip.Sounds )
					builder.AddEvent( Math.Clamp( sound.Frame / (float)( frames - 1 ), 0f, 1f ),
						new Npc.SoldierSoundCue { Wwise = sound.WwiseEvent, Anim = sound.AnimEvent, Bone = sound.Bone, Role = clip.Name, Frame = sound.Frame }, 0f );
			}
			catch ( Exception e )
			{
				cueProblem = e.Message;
				return BuildClip( skeleton, geometry, clip, path );
			}
		}
		return builder.Create( path );
	}

	/// <summary>Why the engine refused the sound events, once it has (then no clip carries them).</summary>
	static string cueProblem;

	/// <summary>
	/// Whether a built clip gives back the sound events baked into it (logged once per graph: if the engine refuses the
	/// event type, soldiers stay silent under the graph and the log says why).
	/// </summary>
	static string CheckCues( Dictionary<string, Clip> clips )
	{
		if ( cueProblem is not null ) return $"sound events refused ({cueProblem})";
		int baked = 0;
		try
		{
			foreach ( var clip in clips.Values ) baked += clip.GetEvents<Npc.SoldierSoundCue>().Count();
			return $"{baked} sound events baked";
		}
		catch ( Exception e )
		{
			return $"sound events refused ({e.Message})";
		}
	}

	/// <summary>
	/// Locomotion by stance (a speed blend per stance, cross-faded when the stance changes), with one-shots on a
	/// full-body layer above it that blends in when they start and out when they end.
	/// </summary>
	Graph BuildGraph( Skeleton skeleton, CharacterGeometry geometry, Dictionary<string, Clip> clips, List<(Vector2 Angles, Clip Pose)> aimPoses,
		List<(Vector2 Angles, Clip Pose)> shieldPoses, List<(Vector2 Angles, Clip Pose)> rocketPoses, Dictionary<string, (float In, float Out)> fades )
	{
		var builder = new GraphBuilder().WithSkeleton( skeleton );
		var speed = builder.FloatParameter( "speed", 0, 400 );
		var moving = builder.BoolParameter( "moving" );
		var moveX = builder.FloatParameter( "move_x", -400, 400 );
		var moveY = builder.FloatParameter( "move_y", -400, 400 );
		var aimShield = builder.FloatParameter( "aim_shield", 0, 1 );
		var aimRocket = builder.FloatParameter( "aim_rocket", 0, 1 );
		// Every parameter is declared before the first node: the engine refuses the graph otherwise
		var aimYaw = builder.FloatParameter( "aim_yaw", -90, 90 );
		var aimPitch = builder.FloatParameter( "aim_pitch", -90, 90 );
		var aim = builder.FloatParameter( "aim", 0, 1 );
		var lookPitch = builder.FloatParameter( "look_pitch", -90, 90 );
		var lookYaw = builder.FloatParameter( "look_yaw", -180, 180 );
		var look = builder.FloatParameter( "look", 0, 1 );
		var roles = MotionRoles.OneShots.Concat( MotionRoles.ActionLoops ).Where( clips.ContainsKey ).ToArray();
		var action = builder.IdParameter( "action", new[] { "none" }.Concat( roles ).ToArray() );
		var acting = builder.BoolParameter( "acting" );
		var legs = builder.FloatParameter( "legs", 0, 1 );
		var whole = builder.FloatParameter( "whole", 0, 1 );
		// Sitting in a vehicle: a stance for each seated loop his set has
		var seated = MotionRoles.Seated.Where( clips.ContainsKey ).ToArray();
		var stance = builder.IdParameter( "stance", new[] { "relaxed", "alert", "check", "check_alt", "crouch", "cover" }.Concat( seated ).ToArray() );
		
		GraphBuilder.Node Loop( string role, string fallback = null ) =>
			builder.Clip( clips.GetValueOrDefault( role ) ?? clips.GetValueOrDefault( fallback ?? MotionRoles.Idle ) ?? clips[MotionRoles.Idle],
				new() { Looping = true, SampleRootMotion = false } );

		// Standing and moving are two states, each at its own pace, with a soft fade between them. A stance entered on
		// the move starts in the walk
		var ease = GraphBuilder.Easing.InOutSine;
		// Off in the time he takes for his first step (NpcStride); stopping is softer
		var step = new GraphBuilder.TransitionSettings { Duration = 0.12f, BlendEasing = ease };
		var halt = new GraphBuilder.TransitionSettings { Duration = 0.25f, BlendEasing = ease };
		var stopped = builder.Not( moving );
		GraphBuilder.Node Moves( GraphBuilder.Node standing, GraphBuilder.Node walking )
		{
			var machine = builder.StateMachine();
			var stand = machine.AddState( standing );
			var walk = machine.AddState( walking );
			machine.SetEntryCondition( walk, moving );
			machine.AddTransition( stand, walk, moving, step );
			machine.AddTransition( walk, stand, stopped, halt );
			return machine;
		}

		GraphBuilder.Node Gait( GraphBuilder.Node standing, string walk, float walkSpeed ) => Moves( standing, builder.BlendSpace( speed )
			.Add( walkSpeed, Loop( walk, MotionRoles.Walk ) ).Add( RunSpeed, Loop( MotionRoles.Run, walk ) ) );

		// The ready stances walk in eight directions facing forward (on local velocity), running forward beyond them;
		// a set without every direction keeps the speed blend
		bool directional = MotionRoles.CautionDirections.All( d => clips.ContainsKey( d.Role ) );
		GraphBuilder.Node Ready( GraphBuilder.Node standing )
		{
			if ( !directional ) return Gait( standing, MotionRoles.CautionWalk, CautionSpeed );
			var space = builder.BlendSpace2D( moveX, moveY );
			foreach ( var (role, forward, left) in MotionRoles.CautionDirections )
				space.Add( new Vector2( forward, left ) * CautionSpeed, Loop( role ) );
			return Moves( standing, space.Add( new Vector2( RunSpeed, 0 ), Loop( MotionRoles.Run, MotionRoles.CautionWalk ) ) );
		}

		var stances = builder.StateMachine();
		var relaxed = stances.AddState( Gait( Loop( MotionRoles.Idle ), MotionRoles.Walk, WalkSpeed ) );
		var alert = stances.AddState( Ready( Loop( MotionRoles.AimIdle ) ) );
		var check = stances.AddState( Ready( Loop( MotionRoles.Check, MotionRoles.AimIdle ) ) );
		var checkAlt = stances.AddState( Ready( Loop( MotionRoles.CheckAlt, MotionRoles.Check ) ) );
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.4f, BlendEasing = ease };
		// Squads: crouched (in the open, or behind cover). With the crouched walk he moves crouched (forward: the game
		// has no crouched strafe, so he faces his way); without it he stands to move
		GraphBuilder.Node Crouched( GraphBuilder.Node still ) => clips.ContainsKey( MotionRoles.CrouchWalk )
			? Moves( still, Loop( MotionRoles.CrouchWalk ) )
			: Ready( still );
		var crouch = stances.AddState( Crouched( Loop( MotionRoles.CrouchIdle, MotionRoles.AimIdle ) ) );
		var cover = stances.AddState( Crouched( Loop( MotionRoles.CoverIdle, MotionRoles.CrouchIdle ) ) );
		var named = new[] { (relaxed, "relaxed"), (alert, "alert"), (check, "check"), (checkAlt, "check_alt"), (crouch, "crouch"), (cover, "cover") };
		foreach ( var (from, _) in named )
			foreach ( var (to, id) in named )
				if ( from != to ) stances.AddTransition( from, to, builder.IdCompare( stance, id ), fade );
		// Into and out of a seat at once: he's moved there, not walking
		var snap = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		GraphBuilder.StateMachineBuilder.State atMortar = null;
		foreach ( var role in seated )
		{
			// At a mounted machine gun, by how far up or down it points (s&box's pitch: down is more)
			GraphBuilder.Node how = role == MotionRoles.ManGun && clips.ContainsKey( MotionRoles.ManGunUp ) && clips.ContainsKey( MotionRoles.ManGunDown )
				? builder.BlendSpace( aimPitch ).Add( -MotionRoles.ManGunTilt, Loop( MotionRoles.ManGunUp ) ).Add( 0, Loop( role ) ).Add( MotionRoles.ManGunTilt, Loop( MotionRoles.ManGunDown ) )
				: Loop( role );
			var sit = stances.AddState( how );
			var chosen = builder.IdCompare( stance, role );
			if ( role == MotionRoles.ManMortar ) atMortar = sit;
			// (one round after another, from the pose he waits in)
			else if ( role == MotionRoles.ManMortarFire && atMortar is not null )
			{
				stances.AddTransition( atMortar, sit, chosen, snap );
				stances.AddTransition( sit, atMortar, builder.IdCompare( stance, MotionRoles.ManMortar ), snap );
			}
			foreach ( var (standing, id) in named )
			{
				stances.AddTransition( standing, sit, chosen, snap );
				stances.AddTransition( sit, standing, builder.IdCompare( stance, id ), snap );
			}
		}

		GraphBuilder.Node output = stances;

		// Aim: the sheet's held frames on a 2D blend over where the target is, played from the spine up in model space
		// (with a shield or a launcher in his hands, theirs over it)
		foreach ( var (poses, weight) in new[] { (aimPoses, aim), (shieldPoses, aimShield), (rocketPoses, aimRocket) } )
		{
			if ( poses is null ) continue;
			var sheet = builder.BlendSpace2D( aimYaw, aimPitch );
			foreach ( var (angles, pose) in poses )
				sheet.Add( angles, builder.Clip( pose, new() { Looping = true, SampleRootMotion = false } ) );
			output = builder.Layers( output ).AddLayer( sheet, new()
			{
				Weight = weight, BoneMask = builder.BoneMask( UpperBody ), BlendMode = GraphBuilder.LayerBlendMode.Overlay, IgnoreEvents = true,
			} );
		}

		// Head: turned toward what he watches by a look-at chain (head, then neck), measured from his facing: the
		// reference is the still facing bone (the engine refuses a look-at without one). Not from the waist: the game's clips twist it, about 30 degrees in the rifle
		// stances (POSE_HEADING: Snake's idle -32, the soldiers' ready idle -27), so the head looked that far off to one side
		int head = HeadBones.Select( b => BoneIndex( geometry, b ) ).FirstOrDefault( i => i > 0, -1 );
		if ( head > 0 )
		{
			var chain = new List<GraphBuilder.LookAtBone> { new( geometry.Bones[head].Name, 1f ) };
			if ( BoneIndex( geometry, NeckBone ) > 0 ) chain.Add( new( NeckBone, 0.5f ) );
			// In model space the node takes pitch down positive; look_pitch stays up positive for every caller
			output = builder.LookAt( output, builder.Negate( lookPitch ), lookYaw, new()
			{
				ReferenceBone = LookReference( geometry ), Bones = chain, Weight = look, YawLimit = 75, PitchLimit = 45,
			} );
		}
		// One-shots (the start at a noise, reload, radio, grenade throws, hand signals): one state per role the model
		// has, entered while "acting" with "action" set to its role, left as its last frames play or when the soldier
		// drops "acting". A part another follows is held for it: leaving by itself, he had half gone back to standing
		// when the next one pulled him in again
		GraphBuilder.Node OneShots( string[] roles )
		{
			var oneShots = builder.StateMachine();
			var off = oneShots.AddOffState();
			GraphBuilder.TransitionSettings Over( float seconds ) => new() { Duration = seconds, BlendEasing = ease };
			var chain = Over( 0.2f );
			(float In, float Out) FadeOf( string role ) => fades.TryGetValue( role, out var known ) ? known : (0.25f, 0.25f);
			var states = new Dictionary<string, GraphBuilder.StateMachineBuilder.State>();
			foreach ( var role in roles )
			{
				bool loop = MotionRoles.IsActionLoop( role );
				states[role] = oneShots.AddState( builder.Clip( clips[role], new() { Looping = loop, SampleRootMotion = false } ) );
			}
			// One condition per role, shared by every transition into it
			var chosenBy = roles.ToDictionary( r => r, r => builder.IdCompare( action, r ) );
			var enter = roles.ToDictionary( r => r, r => builder.And( acting, chosenBy[r] ) );
			foreach ( var role in roles )
			{
				var playing = states[role];
				var chosen = chosenBy[role];
				oneShots.AddTransition( off, playing, enter[role], Over( FadeOf( role ).In ) );
				// An idle routine's parts and the hit reactions follow each other directly (start, loop, end; hit, down,
				// get up), not through the base layer
				foreach ( var next in roles )
					if ( MotionRoles.Chains( role, next ) )
						oneShots.AddTransition( playing, states[next], enter[next], chain );
				// A loop plays until the soldier changes or drops the action; a one-shot also ends when it completes
				float fadeOut = FadeOf( role ).Out;
				var leave = MotionRoles.IsActionLoop( role ) || MotionRoles.Continues( role ) ? builder.Or( builder.Not( acting ), builder.Not( chosen ) )
					: builder.Or( builder.Not( acting ), builder.Not( chosen ), oneShots.Completed( playing, fadeOut ) );
				oneShots.AddTransition( playing, off, leave, Over( fadeOut ) );
			}
			return oneShots;
		}
		var armed = aimPoses is null ? Array.Empty<string>() : roles.Where( MotionRoles.OverLegs ).ToArray();
		if ( roles.Length > 0 ) output = builder.Layers( output ).AddLayer( OneShots( roles ), new() { Weight = armed.Length > 0 ? whole : builder.Constant( 1f ), IgnoreEvents = true } );
		// What his arms do (a reload, the radio, a signal) again from the waist up, for when he walks meanwhile
		if ( armed.Length > 0 )
			output = builder.Layers( output ).AddLayer( OneShots( armed ), new()
			{
				Weight = legs, BoneMask = builder.BoneMask( UpperBody ), BlendMode = GraphBuilder.LayerBlendMode.Overlay, IgnoreEvents = true,
			} );

		return builder.Create( output, Path );
	}
}
