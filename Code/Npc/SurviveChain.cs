using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// Keeps a chain character's segments joined as its head walks (stage 3c; the Lord of Dust, <see cref="CharacterChains"/>):
/// the head (the first part, moved with the prefab's root by its <see cref="SurviveMover"/>) leaves a trail behind it, and
/// each segment after it hangs its front joint on the back joint of the one before (both where the animation has them
/// now, so they meet whatever the walk does to them), turned so its own back joint lies on the trail, a segment's length
/// behind. So the body follows the head's path like a snake, through the gaps the head found, rather than cutting
/// corners. Each one stands on the ground the head walked over (level, half way between its two ends' heights there).
/// The trail is the path of the head's middle (its root, which the mover keeps on the ground and turns smoothly; its back
/// joint's path kinks wherever the turn changes side, and the walk's sway would zigzag it), a point a metre, kept as long
/// as the chain needs. Runs on every machine from the root's own movement
/// (the segments' places aren't synced). When a segment is gone (a hit turned it into its ragdoll), those behind it stay
/// where they are, playing their idle, taken off the moving root (destroyed with it); with the head gone, all of them stay.
/// </summary>
[Title( "Survive Chain" ), Category( "Metal Gear Survive" ), Icon( "timeline" )]
public sealed class SurviveChain : Component
{
	/// <summary>The segments, head first.</summary>
	[Property] public List<SkinnedModelRenderer> Parts { get; set; } = new();

	/// <summary>The character's recipe id, for its <see cref="CharacterChains"/> entry.</summary>
	[Property] public string Recipe { get; set; }

	const float Metre = SoldierSettings.Metre;

	/// <summary>Inches between the trail's points.</summary>
	const float Step = Metre;

	CharacterChains.Chain chain;
	bool ready;
	readonly List<Vector3> trail = new();
	Transform[] held;
	bool[] cut;
	readonly List<GameObject> stranded = new();
	string frontBone, backBone;

	/// <summary>Whether part <paramref name="part"/> moves with the head (false once a segment ahead of it, or the head, is gone).</summary>
	public bool Follows( int part ) => !ready || part <= 0 || part < cut.Length && !cut[part] && Parts[0].IsValid();

	protected override void OnStart()
	{
		// The parts as the prefab built them, else as the boss found them (head first)
		if ( Parts is not { Count: > 1 } || !Parts.TrueForAll( part => part.IsValid() ) )
		{
			var boss = GetComponent<SurviveBoss>();
			if ( boss.IsValid() && boss.Parts is { Count: > 1 } ) Parts = new List<SkinnedModelRenderer>( boss.Parts );
		}
		if ( CharacterChains.Find( Recipe ) is not { } found || Parts is not { Count: > 1 } || !Parts[0].IsValid() ) return;
		chain = found;
		ready = true;
		held = new Transform[Parts.Count];
		cut = new bool[Parts.Count];
		for ( int i = 0; i < Parts.Count; i++ ) held[i] = Parts[i].IsValid() ? Parts[i].WorldTransform : default;

		Seed( Parts[0] );
		Follow();
	}

	// Every frame, and every physics step (the root the segments hang from moves in the mover's step: their boxes go
	// where the segments really are, not where the root carried them)
	protected override void OnUpdate()
	{
		if ( ready ) Follow();
	}

	protected override void OnFixedUpdate()
	{
		if ( ready ) Follow();
	}

	/// <summary>Segments left behind (no longer children of the root) go with the character.</summary>
	protected override void OnDestroy()
	{
		foreach ( var left in stranded )
			if ( left.IsValid() ) left.Destroy();
	}

	/// <summary>The trail it came along: straight back from the head, as long as the chain.</summary>
	void Seed( SkinnedModelRenderer head )
	{
		trail.Clear();
		var start = head.WorldPosition;
		var way = head.WorldRotation.Forward.WithZ( 0 ).Normal;
		// On a rail it came along that
		var mover = GetComponent<SurviveMover>();
		var rail = mover.IsValid() ? mover.Rail : null;
		for ( float s = Length; s > 0f; s -= Step )
		{
			if ( rail is null ) trail.Add( start - way * s );
			else
			{
				var at = rail.At( mover.RailAlong - s ).Place;
				trail.Add( new Vector3( at.X, at.Y, at.Z ) );
			}
		}
		trail.Add( start );
	}

	/// <summary>Inches of trail to keep: the head's own back half, half as much again as the segments behind it need, and 40 m more.</summary>
	float Length => MathF.Abs( chain.BackRest ) + ( Parts.Count - 1 ) * MathF.Abs( chain.FrontRest - chain.BackRest ) * 1.5f + 40f * Metre;

	void Follow()
	{
		var head = Parts[0];
		if ( !head.IsValid() )
		{
			for ( int k = 1; k < Parts.Count; k++ ) Hold( k );
			return;
		}
		Record( head.WorldPosition );

		// Each segment's front joint on the back joint before it, its own back joint on the trail
		var front = Joint( head, chain.Back, chain.BackRest, ref backBone );
		float ground = trail[^1].z;
		int cursor = trail.Count - 1;
		for ( int k = 1; k < Parts.Count; k++ )
		{
			var part = Parts[k];
			if ( !part.IsValid() || cut[k] || !Parts[k - 1].IsValid() )
			{
				// Gone, or one ahead of it is: it and everyone behind it stay put
				for ( int j = k; j < Parts.Count; j++ ) Hold( j );
				return;
			}
			var now = part.WorldTransform;
			var f = now.PointToLocal( Joint( part, chain.Front, chain.FrontRest, ref frontBone ) ).WithZ( 0 );
			var b = now.PointToLocal( Joint( part, chain.Back, chain.BackRest, ref backBone ) ).WithZ( 0 );
			var axis = f - b;
			float length = MathF.Max( axis.Length, Metre );
			var behind = Behind( front, length, ref cursor );
			var way = ( front - behind ).WithZ( 0 );
			float yaw = way.LengthSquared > 1f ? Yaw( way ) : now.Rotation.Yaw();
			var rotation = Rotation.FromYaw( yaw - Yaw( axis ) );
			var position = ( front - rotation * f ).WithZ( ( ground + behind.z ) * 0.5f );
			var placed = new Transform( position, rotation );
			if ( now.Position.Distance( position ) > 0.01f || now.Rotation.Distance( rotation ) > 0.01f ) part.WorldTransform = placed;
			held[k] = placed;
			front = behind;
			ground = behind.z;
		}
	}

	/// <summary>
	/// Part <paramref name="k"/> stays where it was last placed: taken off the root (which may move on, and whose mover's
	/// traces skip its own children: the head would walk through it), kept to be destroyed with it.
	/// </summary>
	void Hold( int k )
	{
		var part = Parts[k];
		if ( !cut[k] && part.IsValid() && Parts[0].IsValid() && part.GameObject.Parent == GameObject )
		{
			part.GameObject.SetParent( null, true );
			stranded.Add( part.GameObject );
		}
		cut[k] = true;
		if ( !part.IsValid() ) return;
		var now = part.WorldTransform;
		if ( now.Position.Distance( held[k].Position ) > 0.01f || now.Rotation.Distance( held[k].Rotation ) > 0.01f ) part.WorldTransform = held[k];
	}

	/// <summary>Adds the head's place (on the ground) to the trail once it is a step from the last point, trimming the oldest.</summary>
	void Record( Vector3 point )
	{
		var last = trail[^1];
		float moved = ( point - last ).WithZ( 0 ).LengthSquared;
		if ( moved < Step * Step ) return;
		// Moved further at once than it can walk (put somewhere else, or its first network place): the trail starts again
		if ( moved > 10f * Metre * 10f * Metre ) { Seed( Parts[0] ); return; }
		trail.Add( point );
		// Older than the chain needs: dropped
		float total = 0;
		for ( int i = trail.Count - 1; i > 0; i-- )
		{
			total += ( trail[i] - trail[i - 1] ).WithZ( 0 ).Length;
			if ( total <= Length ) continue;
			trail.RemoveRange( 0, i - 1 );
			break;
		}
	}

	/// <summary>
	/// The point on the trail <paramref name="length"/> inches (flat, straight) behind <paramref name="front"/>, searching back
	/// from <paramref name="cursor"/> (where the front sits on the trail), which it moves to where the point was found. Past
	/// the trail's oldest end, straight on back from it.
	/// </summary>
	Vector3 Behind( Vector3 front, float length, ref int cursor )
	{
		float sq = length * length;
		for ( int i = Math.Min( cursor, trail.Count - 1 ); i > 0; i-- )
		{
			var newer = trail[i];
			var older = trail[i - 1];
			if ( FlatSq( older, front ) < sq ) continue;
			cursor = i;
			if ( FlatSq( newer, front ) >= sq ) return newer;
			// Between the two: halve the stretch until the distance is the length
			float near = 0f, far = 1f;
			for ( int n = 0; n < 12; n++ )
			{
				float mid = ( near + far ) * 0.5f;
				if ( FlatSq( Vector3.Lerp( newer, older, mid ), front ) < sq ) near = mid;
				else far = mid;
			}
			return Vector3.Lerp( newer, older, far );
		}
		cursor = 0;
		var end = trail[0];
		var away = ( end - front ).WithZ( 0 );
		var on = away.LengthSquared > 1f ? away.Normal : -WorldRotation.Forward.WithZ( 0 ).Normal;
		return ( front + on * length ).WithZ( end.z );
	}

	/// <summary>A joint where the animation has it now (its bone, by name or hashed name, found once), else where the idle holds it.</summary>
	static Vector3 Joint( SkinnedModelRenderer part, MuzzlePoint point, float rest, ref string bone )
	{
		bool found;
		Transform at;
		if ( bone is not null ) found = part.TryGetBoneTransform( bone, out at );
		else if ( part.TryGetBoneTransform( point.Bone, out at ) ) { bone = point.Bone; found = true; }
		else if ( part.TryGetBoneTransform( point.HashedBone, out at ) ) { bone = point.HashedBone; found = true; }
		else found = false;
		if ( !found ) return part.WorldTransform.PointToWorld( new Vector3( rest, 0f, 0f ) );
		var offset = point.EngineOffset;
		return at.PointToWorld( new Vector3( offset.X, offset.Y, offset.Z ) );
	}

	static float FlatSq( Vector3 a, Vector3 b ) => ( a - b ).WithZ( 0 ).LengthSquared;

	static float Yaw( Vector3 v ) => MathF.Atan2( v.y, v.x ) * 180f / MathF.PI;
}
