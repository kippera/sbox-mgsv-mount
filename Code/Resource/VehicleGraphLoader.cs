using FoxEngine.Formats;
using FoxEngine.Mounts;
using Sandbox.Animation;

namespace FoxEngine.Resource;

/// <summary>
/// "vehicle.ag" below a walker's or the D-Horse's model (<see cref="VehicleLoader"/>): an animation graph built at run
/// time from the same decoded clips the model bakes, so it cross-fades between its gaits instead of cutting from one
/// to the next. Baked sequences can't feed a graph, so (as <see cref="SoldierGraphLoader"/> does) it makes a skeleton
/// of the model's bones at their bind offsets, unrotated and named as the model names them, and one clip per role.
/// <para>
/// Every role is a state of one state machine, picked by the <c>gait</c> parameter (the role's name) and faded to over
/// <see cref="Fade"/> seconds. A role played once (the horse's rear, dung, jump, fall, idles) plays while <c>acting</c>
/// is true; dropping it for a frame plays the same role again. The renderer's playback rate scales it, as it did the
/// sequence (the feet keeping pace with the ground).
/// </para>
/// </summary>
internal sealed class VehicleGraphLoader( string model, Func<string, bool> once ) : ResourceLoader<FoxMount>
{
	public const string ChildName = "vehicle.ag";

	/// <summary>How long a change of gait takes to fade in, seconds.</summary>
	public const float Fade = 0.3f;

	static readonly Dictionary<string, (CharacterGeometry Geometry, List<AnimationClip> Clips, string[] Names)> remembered = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The model loader hands over what it built and baked, and the names it gave the bones.</summary>
	internal static void Remember( string model, CharacterGeometry geometry, List<AnimationClip> clips, string[] names )
	{
		lock ( remembered ) remembered[model] = (geometry, clips, names);
	}

	protected override object Load()
	{
		(CharacterGeometry Geometry, List<AnimationClip> Clips, string[] Names) known;
		lock ( remembered )
			if ( !remembered.TryGetValue( model, out known ) ) return null;
		var (geometry, clips, names) = known;
		if ( geometry is null || clips is not { Count: > 0 } || names is null || names.Length != geometry.Bones.Count ) return null;

		var skeleton = BuildSkeleton( geometry, names, $"{model}/vehicle.skel" );
		var byRole = new Dictionary<string, Clip>( StringComparer.OrdinalIgnoreCase );
		foreach ( var clip in clips )
			if ( clip is { FrameCount: > 0 } && !byRole.ContainsKey( clip.Name ) )
				byRole[clip.Name] = BuildClip( skeleton, geometry, clip, $"{model}/{clip.Name}.anim" );
		if ( !byRole.ContainsKey( MotionRoles.Idle ) ) return null;
		return BuildGraph( skeleton, byRole );
	}

	Graph BuildGraph( Skeleton skeleton, Dictionary<string, Clip> clips )
	{
		var builder = new GraphBuilder().WithSkeleton( skeleton );
		// Idle first: the state it starts in
		var roles = clips.Keys.OrderBy( r => r == MotionRoles.Idle ? 0 : 1 ).ThenBy( r => r, StringComparer.Ordinal ).ToArray();
		// Every parameter before the first node: the engine refuses the graph otherwise
		var gait = builder.IdParameter( "gait", roles );
		var acting = builder.BoolParameter( "acting" );

		var machine = builder.StateMachine();
		var states = new Dictionary<string, GraphBuilder.StateMachineBuilder.State>();
		foreach ( var role in roles )
			states[role] = machine.AddState( builder.Clip( clips[role], new() { Looping = !once( role ), SampleRootMotion = false } ) );
		var fade = new GraphBuilder.TransitionSettings { Duration = Fade };
		var chosen = roles.ToDictionary( r => r, r => builder.IdCompare( gait, r ) );
		// Into a role once it's asked for (a once-played one while acting, so dropping acting a frame plays it again);
		// out of a once-played one when acting drops too
		var enter = roles.ToDictionary( r => r, r => once( r ) ? builder.And( acting, chosen[r] ) : chosen[r] );
		foreach ( var from in roles )
			foreach ( var to in roles )
			{
				if ( from == to ) continue;
				machine.AddTransition( states[from], states[to], enter[to], fade );
			}
		// A once-played role asked again: through idle for a frame, quickly
		if ( states.TryGetValue( MotionRoles.Idle, out var idle ) )
			foreach ( var role in roles.Where( once ) )
				machine.AddTransition( states[role], idle, builder.Not( acting ), new GraphBuilder.TransitionSettings { Duration = 0.1f } );
		return builder.Create( machine, Path );
	}

	/// <summary>The bones as the model has them: each at its bind position relative to its parent, unrotated, named as the model names them.</summary>
	static Skeleton BuildSkeleton( CharacterGeometry geometry, string[] names, string path )
	{
		var builder = new SkeletonBuilder();
		for ( int i = 0; i < geometry.Bones.Count; i++ )
		{
			var bone = geometry.Bones[i];
			var parent = bone.Parent >= 0 ? geometry.Bones[bone.Parent] : null;
			var local = new global::Transform( parent is null ? bone.Position : bone.Position - parent.Position );
			builder.AddBone( names[i], local, bone.Parent >= 0 ? names[bone.Parent] : null );
		}
		return builder.Create( path );
	}

	/// <summary>One clip from the decoded frames, played in place (the body carries the machine).</summary>
	static Clip BuildClip( Skeleton skeleton, CharacterGeometry geometry, AnimationClip clip, string path )
	{
		var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = clip.FrameRate > 0 ? clip.FrameRate : 30 };
		var locals = new BoneTransform[geometry.Bones.Count];
		var frame = new global::Transform[geometry.Bones.Count];
		int frames = Math.Max( pose.FrameCount, 2 );
		for ( int f = 0; f < frames; f++ )
		{
			pose.Local( Math.Min( f, pose.FrameCount - 1 ), locals );
			for ( int b = 0; b < locals.Length; b++ ) frame[b] = AnimationBaker.ToEngine( locals[b] );
			builder.AddFrame( frame );
		}
		return builder.Create( path );
	}
}
