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
/// Parameters, set each frame by <see cref="Npc.MgsvSoldier"/>: <c>speed</c> (inches per second over the ground),
/// <c>stance</c> (relaxed, alert, check, check_alt, crouch, cover), <c>action</c> (the one-shot role) and <c>acting</c> (true while
/// it plays; dropped for a frame to replay the same role).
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
		foreach ( var clip in clips )
			if ( clip is { FrameCount: > 0 } && !byRole.ContainsKey( clip.Name ) )
				byRole[clip.Name] = BuildClip( skeleton, geometry, clip, $"{model}/{clip.Name}.anim" );

		if ( !byRole.ContainsKey( MotionRoles.Idle ) ) return null;
		return BuildGraph( skeleton, byRole );
	}

	/// <summary>The bones as the model has them: each at its bind position relative to its parent, unrotated.</summary>
	static Skeleton BuildSkeleton( CharacterGeometry geometry, string path )
	{
		var builder = new SkeletonBuilder();
		for ( int i = 0; i < geometry.Bones.Count; i++ )
		{
			var bone = geometry.Bones[i];
			var parent = bone.Parent >= 0 ? geometry.Bones[bone.Parent] : null;
			var local = new Transform( parent is null ? bone.Position : bone.Position - parent.Position );
			builder.AddBone( bone.Name, local, parent?.Name );
		}
		return builder.Create( path );
	}

	/// <summary>One clip from the decoded frames, played in place (the mover carries the soldier).</summary>
	static Clip BuildClip( Skeleton skeleton, CharacterGeometry geometry, AnimationClip clip, string path )
	{
		var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = clip.FrameRate > 0 ? clip.FrameRate : 30 };
		var locals = new BoneTransform[geometry.Bones.Count];
		var frame = new Transform[geometry.Bones.Count];
		// A one-frame clip is a held pose: given twice so it has a length
		int frames = Math.Max( pose.FrameCount, 2 );
		for ( int f = 0; f < frames; f++ )
		{
			pose.Local( Math.Min( f, pose.FrameCount - 1 ), locals );
			for ( int b = 0; b < locals.Length; b++ ) frame[b] = AnimationBaker.ToEngine( locals[b] );
			builder.AddFrame( frame );
		}
		return builder.Create( path );
	}

	/// <summary>
	/// Locomotion by stance (a speed blend per stance, cross-faded when the stance changes), with one-shots on a
	/// full-body layer above it that blends in when they start and out when they end.
	/// </summary>
	Graph BuildGraph( Skeleton skeleton, Dictionary<string, Clip> clips )
	{
		var builder = new GraphBuilder().WithSkeleton( skeleton );
		var speed = builder.FloatParameter( "speed", 0, 400 );
		var stance = builder.IdParameter( "stance", "relaxed", "alert", "check", "check_alt", "crouch", "cover" );
		
		GraphBuilder.Node Loop( string role, string fallback = null ) =>
			builder.Clip( clips.GetValueOrDefault( role ) ?? clips.GetValueOrDefault( fallback ?? MotionRoles.Idle ) ?? clips[MotionRoles.Idle],
				new() { Looping = true, SampleRootMotion = false } );

		GraphBuilder.Node Gait( GraphBuilder.Node standing, string walk, float walkSpeed ) => builder.BlendSpace( speed )
			.Add( 0, standing ).Add( walkSpeed, Loop( walk, MotionRoles.Walk ) ).Add( RunSpeed, Loop( MotionRoles.Run, walk ) );

		var stances = builder.StateMachine();
		var relaxed = stances.AddState( Gait( Loop( MotionRoles.Idle ), MotionRoles.Walk, WalkSpeed ) );
		var alert = stances.AddState( Gait( Loop( MotionRoles.AimIdle ), MotionRoles.CautionWalk, CautionSpeed ) );
		var check = stances.AddState( Gait( Loop( MotionRoles.Check, MotionRoles.AimIdle ), MotionRoles.CautionWalk, CautionSpeed ) );
		var checkAlt = stances.AddState( Gait( Loop( MotionRoles.CheckAlt, MotionRoles.Check ), MotionRoles.CautionWalk, CautionSpeed ) );
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.4f };
		// Squads: crouched (in the open, or behind cover); he stands to move
		var crouch = stances.AddState( Gait( Loop( MotionRoles.CrouchIdle, MotionRoles.AimIdle ), MotionRoles.CautionWalk, CautionSpeed ) );
		var cover = stances.AddState( Gait( Loop( MotionRoles.CoverIdle, MotionRoles.CrouchIdle ), MotionRoles.CautionWalk, CautionSpeed ) );
		var named = new[] { (relaxed, "relaxed"), (alert, "alert"), (check, "check"), (checkAlt, "check_alt"), (crouch, "crouch"), (cover, "cover") };
		foreach ( var (from, _) in named )
			foreach ( var (to, id) in named )
				if ( from != to ) stances.AddTransition( from, to, builder.IdCompare( stance, id ), fade );

			GraphBuilder.Node output = stances;
		// One-shots (the start at a noise, reload, radio, grenade throws, hand signals): one state per role the model
		// has, entered while "acting" with "action" set to its role, left when it completes or the soldier drops "acting"
		var roles = MotionRoles.OneShots.Where( clips.ContainsKey ).ToArray();
		if ( roles.Length > 0 )
		{
			var action = builder.IdParameter( "action", new[] { "none" }.Concat( roles ).ToArray() );
			var acting = builder.BoolParameter( "acting" );
			var oneShots = builder.StateMachine();
			var off = oneShots.AddOffState();
			var blend = new GraphBuilder.TransitionSettings { Duration = 0.25f };
			foreach ( var role in roles )
			{
				var playing = oneShots.AddState( builder.Clip( clips[role], new() { Looping = false, SampleRootMotion = false } ) );
				var chosen = builder.IdCompare( action, role );
				oneShots.AddTransition( off, playing, builder.And( acting, chosen ), blend );
				oneShots.AddTransition( playing, off, builder.Or( builder.Not( acting ), builder.Not( chosen ), oneShots.Completed( playing, 0.25f ) ), blend );
			}
			output = builder.Layers( stances ).AddLayer( oneShots, new() { Weight = builder.Constant( 1f ), IgnoreEvents = true } );
		}

		return builder.Create( output, Path );
	}
}
