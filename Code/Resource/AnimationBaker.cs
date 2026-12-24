using FoxEngine.Formats;

namespace FoxEngine.Resource;

/// <summary>
/// Bakes decoded <see cref="AnimationClip"/>s into a character's model, as the Fallout 3 mount bakes its creatures'
/// animations: one model animation per clip (<c>builder.AddAnimation( name, fps ).WithLooping( .. )</c>), one frame per
/// clip sample. Played without an animation graph: <c>renderer.UseAnimGraph = false</c>, then
/// <c>renderer.Sequence.Name = "&lt;clip name&gt;"</c>.
/// <para>
/// Spaces, as this s&amp;box build takes them (and the Fallout mount's working creatures, doors and view models use):
/// <list type="bullet">
/// <item><c>ModelBuilder.AddBone</c> takes each bone's bind transform in model space (<see cref="CharacterLoader"/> passes
/// <see cref="CharacterBone.Position"/> with no rotation), whatever its XML doc says about the parent;</item>
/// <item><c>AnimationBuilder.AddFrame</c> takes one transform per bone, in skeleton order, relative to the bone's parent
/// (a root's is in model space). The engine composes them down the skeleton and skins against the bind pose.</item>
/// </list>
/// So each frame is <see cref="CharacterPose.Local(int, BoneTransform[])"/>: the clip's local rotations and positions
/// converted from Fox space (<see cref="AnimationSpace"/>), the root raised by <see cref="CharacterGeometry.GroundOffset"/>,
/// and every bone the clip doesn't animate at its bind offset with no rotation (the skeleton's rest, never another
/// clip's pose). A clip that holds the bind pose gives back the model exactly (PoseProbe checks this offline).
/// </para>
/// Looping clips play in place: the steady travel across the ground in their root is taken out
/// (<see cref="CharacterPose.RootMotion"/>), so a walk cycle walks on the spot and the NPC moves itself.
/// </summary>
internal static class AnimationBaker
{
	/// <summary>
	/// An extra root bone on every person's model and graph skeleton (<see cref="HasFacing"/>): at the model's origin,
	/// unrotated and never animated, so it turns with the body's facing only. The graphs' head look-at measures its turn
	/// from it (the engine wants a reference bone, and the waist, the only other root, is twisted by the clips).
	/// </summary>
	internal const string FacingBone = "mgsv_facing";

	/// <summary>True when the skeleton has room for <see cref="FacingBone"/> (s&amp;box skins at most 256 bones).</summary>
	internal static bool HasFacing( CharacterGeometry geometry ) => geometry.Bones.Count > 0 && geometry.Bones.Count < CharacterBuilder.MaxBones;

	/// <summary>The facing bone's transform in every frame: the model's origin, unrotated.</summary>
	internal static readonly Transform Facing = new( Vector3.Zero, Rotation.Identity );

	/// <summary>
	/// Adds each clip that moves at least one of the character's bones. Clips that don't are listed in
	/// <paramref name="problems"/> and left out. Returns how many were added. Names are the clips' own, lower case;
	/// ModelBuilder suffixes duplicates.
	/// </summary>
	public static int Add( ModelBuilder builder, CharacterGeometry geometry, IEnumerable<AnimationClip> clips, List<string> problems,
		CharacterPose.RootMotion rootMotion = CharacterPose.RootMotion.InPlaceWhenLooping, bool facing = false )
	{
		if ( clips is null || geometry.Bones.Count == 0 ) return 0;
		var locals = new BoneTransform[geometry.Bones.Count];
		// (with the facing bone the builder has, last and still)
		var frame = new Transform[geometry.Bones.Count + ( facing ? 1 : 0 )];
		if ( facing ) frame[^1] = Facing;
		int added = 0;
		foreach ( var clip in clips )
		{
			if ( clip is null || clip.FrameCount <= 0 ) continue;
			var pose = new CharacterPose( geometry, clip, rootMotion );
			if ( pose.MatchedBones == 0 )
			{
				problems?.Add( $"animation {clip.Name} ({clip.Source}) moves none of the character's bones; left out" );
				continue;
			}
			if ( pose.ShortTracks.Count > 0 )
				problems?.Add( $"animation {clip.Name}: {pose.ShortTracks.Count} tracks have fewer samples than its {clip.FrameCount} frames (held at their last)" );

			var animation = builder.AddAnimation( Name( clip ), clip.FrameRate > 0 ? clip.FrameRate : 30 ).WithLooping( clip.Looping );
			// A one-frame clip is a held pose: given twice so it has a length to play over
			int frames = Math.Max( pose.FrameCount, 2 );
			for ( int f = 0; f < frames; f++ )
			{
				pose.Local( f, locals );
				for ( int b = 0; b < locals.Length; b++ ) frame[b] = ToEngine( locals[b] );
				animation.AddFrame( frame );
			}
			added++;
		}
		return added;
	}

	/// <summary>
	/// <paramref name="bind"/> grown to hold every bone of every clip at every fourth frame, plus a margin for the flesh
	/// around the bones (the skin is never more than about a hand's width outside them).
	/// </summary>
	public static BBox Bounds( CharacterGeometry geometry, IEnumerable<AnimationClip> clips, BBox bind, float margin = 8f )
	{
		var mins = bind.Mins;
		var maxs = bind.Maxs;
		foreach ( var clip in clips )
		{
			if ( clip is null || clip.FrameCount <= 0 ) continue;
			var pose = new CharacterPose( geometry, clip );
			for ( int f = 0; f < pose.FrameCount; f += 4 )
				foreach ( var bone in pose.Model( f ) )
				{
					var p = new Vector3( bone.Position.X, bone.Position.Y, bone.Position.Z );
					mins = Vector3.Min( mins, p - Vector3.One * margin );
					maxs = Vector3.Max( maxs, p + Vector3.One * margin );
				}
		}
		// Never below the floor the character stands on
		mins.z = Math.Max( mins.z, Math.Min( bind.Mins.z, 0f ) );
		return new BBox( mins, maxs );
	}

	static string Name( AnimationClip clip ) => string.IsNullOrWhiteSpace( clip.Name ) ? "clip" : clip.Name.Trim().ToLowerInvariant();

	internal static Transform ToEngine( BoneTransform t )
		=> new( new Vector3( t.Position.X, t.Position.Y, t.Position.Z ), new Rotation( t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W ) );
}
