using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// Two people's clips made for each other (close combat: Snake's snapcqc and the soldier's enemasr halves), posed in one
/// space as the clips place them: each about its own root's stored place. Called by <see cref="PoseProbe"/>:
///   POSE_PAIR=a=b,...     pairs of clips, the first on POSE_RECIPE, the second on POSE_PAIR_WITH (a recipe id); with
///                         POSE_ROOTMOVE=1 each at its root's stored place and along its travel. Prints, per frame, where
///                         each waist, head and right hand is (inches, s&amp;box: ahead, left, up) and how near the first's hands
///                         come to the second's neck (catalogue roles cqc_* are put where the move has each of the two); POSE_OUT=dir writes both as one OBJ ("pair_&lt;n&gt;_f&lt;frame&gt;.obj", objects a and b)
/// </summary>
static class PairProbe
{
	public static int Run( string list, CharacterGeometry one, CharacterGeometry other, Func<string, CharacterGeometry, AnimationClip> load, Func<AnimationClip, IEnumerable<int>> frames, string outDir )
	{
		int failures = 0, n = 0;
		foreach ( var pair in list.Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var names = pair.Split( '=' );
			AnimationClip a = null, b = null;
			try { a = load( names[0], one ); b = load( names[1], other ); } catch ( Exception e ) { Console.WriteLine( $"pair: ! {pair}: {e.Message}" ); }
			if ( a is null || b is null ) { failures++; continue; }
			Console.WriteLine( $"pair: {n} {a.Name ?? names[0]} {a.FrameCount} f, travel {a.RootTravel * 39.37f:0.0}; {b.Name ?? names[1]} {b.FrameCount} f, travel {b.RootTravel * 39.37f:0.0}" );
			var poseA = new CharacterPose( one, a );
			var poseB = new CharacterPose( other, b );
			// Where each starts and ends: over the ground (inches ahead, left) and which way the hips face (degrees, left positive)
			Console.WriteLine( $"pair:   a {Stand( one, poseA.Model( 0 ) )} -> {Stand( one, poseA.Model( a.FrameCount - 1 ) )}; b {Stand( other, poseB.Model( 0 ) )} -> {Stand( other, poseB.Model( b.FrameCount - 1 ) )}" );
			foreach ( var role in ( Environment.GetEnvironmentVariable( "POSE_PAIR_FIT_A" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
				if ( load( role, one ) is { } rest )
				{
					var still = new CharacterPose( one, rest ).Model( 0 );
					Console.WriteLine( $"pair:   a against {role}: start {Fit( one, poseA.Model( 0 ), still )}; end {Fit( one, poseA.Model( a.FrameCount - 1 ), still )}" );
				}
			foreach ( var role in ( Environment.GetEnvironmentVariable( "POSE_PAIR_FIT" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
				if ( load( role, other ) is { } rest ) Console.WriteLine( $"pair:   b against {role}: start {Fit( other, poseB.Model( 0 ), new CharacterPose( other, rest ).Model( 0 ) )}; end {Fit( other, poseB.Model( b.FrameCount - 1 ), new CharacterPose( other, rest ).Model( 0 ) )}" );
			foreach ( int f in frames( a ) )
			{
				var ma = Placed( names[0], true, f, a.FrameCount, poseA.Model( Math.Min( f, a.FrameCount - 1 ) ) );
				var mb = Placed( names[1], false, f, b.FrameCount, poseB.Model( Math.Min( f, b.FrameCount - 1 ) ) );
				Vector3 At( CharacterGeometry g, BoneTransform[] m, string bone ) => m[Enumerable.Range( 0, g.Bones.Count ).First( i => g.Bones[i].Name == bone )].Position;
				var neck = At( other, mb, "SKL_003_NECK" );
				Console.WriteLine( $"pair:   f{f}: a waist {At( one, ma, "SKL_000_WAIST" ):0.0} head {At( one, ma, "SKL_004_HEAD" ):0.0}; b waist {At( other, mb, "SKL_000_WAIST" ):0.0} head {At( other, mb, "SKL_004_HEAD" ):0.0}; "
					+ $"hands to neck L {Vector3.Distance( neck, At( one, ma, "SKL_013_LHAND" ) ):0.0} R {Vector3.Distance( neck, At( one, ma, "SKL_023_RHAND" ) ):0.0}" );
				if ( outDir is null ) continue;
				using var obj = new StreamWriter( Path.Combine( outDir, $"pair_{n}_f{f}.obj" ) );
				int first = 1;
				foreach ( var (g, m, o) in new[] { (one, ma, "a"), (other, mb, "b") } )
				{
					obj.WriteLine( "o " + o );
					var (positions, _) = CharacterPose.Skin( g, m );
					for ( int s = 0; s < positions.Length; s++ )
					{
						foreach ( var p in positions[s] ) obj.WriteLine( string.Format( CultureInfo.InvariantCulture, "v {0:0.##} {1:0.##} {2:0.##}", p.X, p.Y, p.Z ) );
						var indices = g.Batches[s].Mesh.Indices;
						for ( int i = 0; i + 2 < indices.Count; i += 3 ) obj.WriteLine( $"f {indices[i] + first} {indices[i + 1] + first} {indices[i + 2] + first}" );
						first += positions[s].Count;
					}
				}
			}
			n++;
		}
		return failures;
	}

	/// <summary>A move of close combat is baked in place: put back where who plays it stands at that frame (MgsvSoldier.PlaceCqc).</summary>
	static BoneTransform[] Placed( string name, bool player, int frame, int count, BoneTransform[] model )
	{
		if ( CqcMoves.Find( name.Substring( name.IndexOf( '#' ) + 1 ) ) is not { } move ) return model;
		var place = move.Of( player, frame / (float)count );
		var turn = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, place.Yaw * MathF.PI / 180f );
		return model.Select( b => new BoneTransform( Vector3.Transform( b.Position, turn ) + new Vector3( place.Ahead, place.Left, 0 ), Quaternion.Normalize( turn * b.Rotation ) ) ).ToArray();
	}

	static Vector3 Bone( CharacterGeometry g, BoneTransform[] m, string bone ) => m[Enumerable.Range( 0, g.Bones.Count ).First( i => g.Bones[i].Name == bone )].Position;

	static string Stand( CharacterGeometry g, BoneTransform[] m )
	{
		var waist = Bone( g, m, "SKL_000_WAIST" );
		var across = Bone( g, m, "SKL_030_LTHIGH" ) - Bone( g, m, "SKL_040_RTHIGH" );
		var feet = ( Bone( g, m, "SKL_032_LFOOT" ) + Bone( g, m, "SKL_042_RFOOT" ) ) / 2;
		return $"{waist.X:0.0}/{waist.Y:0.0} up {waist.Z:0.0} feet {feet.X:0.0}/{feet.Y:0.0} facing {MathF.Atan2( -across.X, across.Y ) * 180 / MathF.PI:0}";
	}

	/// <summary>The turn and shift over the ground that lays <paramref name="from"/> best over <paramref name="onto"/>, and how far apart the bones still are.</summary>
	static string Fit( CharacterGeometry g, BoneTransform[] onto, BoneTransform[] from )
	{
		var use = Enumerable.Range( 0, g.Bones.Count ).Where( i => g.Bones[i].Name?.StartsWith( "SKL_0" ) == true ).ToArray();
		Vector3 ma = Vector3.Zero, mb = Vector3.Zero;
		foreach ( int i in use ) { ma += onto[i].Position; mb += from[i].Position; }
		ma /= use.Length; mb /= use.Length;
		float dot = 0, cross = 0;
		foreach ( int i in use )
		{
			var p = from[i].Position - mb; var q = onto[i].Position - ma;
			dot += p.X * q.X + p.Y * q.Y; cross += p.X * q.Y - p.Y * q.X;
		}
		float yaw = MathF.Atan2( cross, dot ), c = MathF.Cos( yaw ), n = MathF.Sin( yaw );
		Vector3 Turn( Vector3 v ) => new( v.X * c - v.Y * n, v.X * n + v.Y * c, v.Z );
		var shift = ma - Turn( mb );
		float worst = 0, sum = 0;
		foreach ( int i in use ) { float d = Vector3.Distance( Turn( from[i].Position ) + new Vector3( shift.X, shift.Y, 0 ), onto[i].Position ); worst = MathF.Max( worst, d ); sum += d; }
		return $"ahead {shift.X:0.0} left {shift.Y:0.0} turned {yaw * 180 / MathF.PI:0} (bones {sum / use.Length:0.0} in apart, worst {worst:0.0})";
	}
}
