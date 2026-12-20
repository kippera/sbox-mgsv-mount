using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// One <see cref="AnimationClip"/> applied to one built character (<see cref="CharacterGeometry"/>), engine-neutral:
	/// per frame, every bone's local transform in s&amp;box space (what a model's animation frame holds), the bones' model
	/// transforms, and the skin moved with them. Bones the clip doesn't animate keep their bind transform (their offset
	/// from the parent, no rotation), never another clip's pose. Matching is by bone name hash, so a clip made for one
	/// rig drives every character with those bones; tracks for bones the character lacks are ignored.
	/// </summary>
	public sealed class CharacterPose
	{
		/// <summary>What happens to travel across the ground in a clip's root bones.</summary>
		public enum RootMotion
		{
			/// <summary>Remove the steady horizontal travel from looping clips (a walk cycle walks on the spot); keep it in the rest.</summary>
			InPlaceWhenLooping,
			/// <summary>Always remove the steady horizontal travel.</summary>
			InPlace,
			/// <summary>Play the root exactly as stored.</summary>
			Keep,
		}

		public readonly CharacterGeometry Geometry;
		public readonly AnimationClip Clip;

		/// <summary>The clip's track for each merged bone (index as in <see cref="CharacterGeometry.Bones"/>), or null.</summary>
		readonly AnimationTrack[] tracks;

		/// <summary>Per root bone with a position track: the horizontal (s&amp;box X, Y) travel taken out per frame, else zero.</summary>
		readonly Vector3[] drift;

		/// <summary>How many of the character's bones the clip animates.</summary>
		public int MatchedBones { get; }

		/// <summary>Tracks for bones the character doesn't have (by name when known, else the hash in hex).</summary>
		public readonly List<string> UnmatchedTracks = new List<string>();

		/// <summary>Tracks whose sample count isn't <see cref="AnimationClip.FrameCount"/> (sampled clamped to their last value).</summary>
		public readonly List<string> ShortTracks = new List<string>();

		public int FrameCount => Math.Max( Clip.FrameCount, 1 );

		public CharacterPose( CharacterGeometry geometry, AnimationClip clip, RootMotion rootMotion = RootMotion.InPlaceWhenLooping )
		{
			Geometry = geometry ?? throw new ArgumentNullException( nameof( geometry ) );
			Clip = clip ?? throw new ArgumentNullException( nameof( clip ) );
			tracks = new AnimationTrack[geometry.Bones.Count];
			drift = new Vector3[geometry.Bones.Count];

			int matched = 0;
			foreach ( var pair in clip.Tracks )
			{
				var track = pair.Value;
				if ( track == null ) continue;
				int bone = geometry.FindBone( pair.Key );
				if ( bone < 0 )
				{
					UnmatchedTracks.Add( track.BoneName ?? pair.Key.ToString( "x16" ) );
					continue;
				}
				if ( tracks[bone] == null && ( track.Rotations != null || track.Positions != null ) ) matched++;
				tracks[bone] = track;
				if ( ( track.Rotations != null && track.Rotations.Length != clip.FrameCount ) || ( track.Positions != null && track.Positions.Length != clip.FrameCount ) )
					ShortTracks.Add( track.BoneName ?? geometry.Bones[bone].Name );
			}
			MatchedBones = matched;

			bool inPlace = rootMotion == RootMotion.InPlace || ( rootMotion == RootMotion.InPlaceWhenLooping && clip.Looping );
			if ( inPlace && clip.FrameCount > 1 )
				for ( int b = 0; b < tracks.Length; b++ )
				{
					var positions = tracks[b]?.Positions;
					if ( positions == null || positions.Length < 2 || geometry.Bones[b].Parent >= 0 ) continue;
					var travel = AnimationSpace.Position( positions[positions.Length - 1] ) - AnimationSpace.Position( positions[0] );
					drift[b] = new Vector3( travel.X, travel.Y, 0 ) / ( positions.Length - 1 );
				}
		}

		/// <summary>The clip's track driving this merged bone, or null when the bone keeps its bind transform.</summary>
		public AnimationTrack TrackOf( int bone ) => tracks[bone];

		/// <summary>True when the root's steady travel is removed (see <see cref="RootMotion"/>).</summary>
		public bool RemovesTravel( int bone ) => drift[bone] != Vector3.Zero;

		/// <summary>
		/// Every bone's local transform at a frame (clamped to the clip), s&amp;box space, parent-relative: the frame an
		/// s&amp;box animation stores. <paramref name="result"/> must hold one entry per bone.
		/// </summary>
		public void Local( int frame, BoneTransform[] result )
		{
			frame = Math.Max( 0, Math.Min( frame, FrameCount - 1 ) );
			for ( int b = 0; b < tracks.Length; b++ )
			{
				var track = tracks[b];
				if ( track == null ) { result[b] = AnimationSpace.BindLocal( Geometry, b ); continue; }
				Vector3? position = track.Positions != null && track.Positions.Length > 0 ? track.Positions[Math.Min( frame, track.Positions.Length - 1 )] : (Vector3?)null;
				Quaternion? rotation = track.Rotations != null && track.Rotations.Length > 0 ? track.Rotations[Math.Min( frame, track.Rotations.Length - 1 )] : (Quaternion?)null;
				result[b] = AnimationSpace.Local( Geometry, b, position, rotation );
				if ( position != null ) result[b].Position -= drift[b] * frame;
			}
		}

		/// <summary>Every bone's local transform at a frame, as a new array (see <see cref="Local(int, BoneTransform[])"/>).</summary>
		public BoneTransform[] Local( int frame )
		{
			var result = new BoneTransform[tracks.Length];
			Local( frame, result );
			return result;
		}

		/// <summary>Every bone's model transform at a frame (s&amp;box space, feet on the origin at rest).</summary>
		public BoneTransform[] Model( int frame ) => ToModel( Geometry, Local( frame ) );

		/// <summary>
		/// Raises <paramref name="clip"/> by one constant (its root position tracks, Fox +Y) when its first frame puts the
		/// skin more than <paramref name="tolerance"/> of the character's height below the floor (s&amp;box Z = 0). Never
		/// lowers. For creatures whose clips are not placed on the ground: Survive's Aerial hovers with its tentacles metres
		/// below its root, the Siren camera hangs from its mount point, the Mimic's lash starts from its buried pose. Played
		/// as stored, half the body would sit under the floor it was spawned on. The Mimic's buried clips themselves are
		/// not lifted (<see cref="MotionClipRef.AsAuthored"/>). Returns the lift in s&amp;box units (0 when none).
		/// </summary>
		public static float LiftAboveFloor( CharacterGeometry geometry, AnimationClip clip, float tolerance = 0.05f )
		{
			if ( geometry == null || clip == null || geometry.IsEmpty ) return 0;
			var (positions, _) = Skin( geometry, new CharacterPose( geometry, clip, RootMotion.Keep ).Model( 0 ) );
			float low = float.MaxValue;
			foreach ( var list in positions ) foreach ( var p in list ) low = Math.Min( low, p.Z );
			float height = Math.Max( geometry.Max.Z - geometry.Min.Z, 1 );
			if ( !( low < -tolerance * height ) ) return 0;
			float lift = -low / FmdlCoordinates.Scale;
			bool any = false;
			for ( int b = 0; b < geometry.Bones.Count; b++ )
			{
				if ( geometry.Bones[b].Parent >= 0 || !clip.Tracks.TryGetValue( geometry.Bones[b].NameHash, out var track ) ) continue;
				if ( track.Positions == null )
				{
					// A root the clip only turns: give it its bind place (Fox model space, unlifted, as decoded positions are) to raise
					var bind = geometry.Bones[b].FoxPosition;
					track.Positions = new Vector3[Math.Max( track.Rotations?.Length ?? 1, 1 )];
					for ( int f = 0; f < track.Positions.Length; f++ ) track.Positions[f] = bind;
				}
				for ( int f = 0; f < track.Positions.Length; f++ ) track.Positions[f].Y += lift;
				any = true;
			}
			return any ? -low : 0;
		}

		/// <summary>The bind pose's local transforms: what a clip that moves nothing gives.</summary>
		public static BoneTransform[] BindLocals( CharacterGeometry geometry )
		{
			var result = new BoneTransform[geometry.Bones.Count];
			for ( int b = 0; b < result.Length; b++ ) result[b] = AnimationSpace.BindLocal( geometry, b );
			return result;
		}

		/// <summary>
		/// Local transforms composed down the skeleton into model transforms (parents come before children in
		/// <see cref="CharacterGeometry.Bones"/>), as the engine does with an animation frame.
		/// </summary>
		public static BoneTransform[] ToModel( CharacterGeometry geometry, BoneTransform[] locals )
		{
			var result = new BoneTransform[locals.Length];
			for ( int b = 0; b < locals.Length; b++ )
			{
				int parent = geometry.Bones[b].Parent;
				result[b] = parent >= 0 && parent < b ? result[parent].Then( locals[b] ) : locals[b];
			}
			return result;
		}

		/// <summary>
		/// The skin in a pose: each batch's positions and normals moved by its four bone weights, linear blend skinning as
		/// the engine does it. A bone's bind transform is its model position with no rotation, so a vertex follows a bone as
		/// <c>model.Apply( vertex - bindPosition )</c>. Returns one list per batch, in <see cref="CharacterGeometry.Batches"/> order.
		/// </summary>
		public static (List<Vector3>[] Positions, List<Vector3>[] Normals) Skin( CharacterGeometry geometry, BoneTransform[] model )
		{
			var positions = new List<Vector3>[geometry.Batches.Count];
			var normals = new List<Vector3>[geometry.Batches.Count];
			for ( int i = 0; i < geometry.Batches.Count; i++ )
			{
				var batch = geometry.Batches[i];
				var source = batch.Mesh;
				var outPositions = new List<Vector3>( source.Positions.Count );
				var outNormals = new List<Vector3>( source.Positions.Count );
				for ( int v = 0; v < source.Positions.Count; v++ )
				{
					var p = source.Positions[v];
					var n = v < source.Normals.Count ? source.Normals[v] : Vector3.UnitZ;
					Vector3 sumP = Vector3.Zero, sumN = Vector3.Zero;
					float total = 0;
					for ( int k = 0; k < 4; k++ )
					{
						float w = batch.Weights[v * 4 + k];
						if ( w <= 0 ) continue;
						int bone = batch.Bones[v * 4 + k];
						if ( bone < 0 || bone >= model.Length ) continue;
						var t = model[bone];
						sumP += t.Apply( p - geometry.Bones[bone].Position ) * w;
						sumN += t.ApplyDirection( n ) * w;
						total += w;
					}
					if ( total <= 0 ) { outPositions.Add( p ); outNormals.Add( n ); continue; }
					outPositions.Add( sumP / total );
					outNormals.Add( sumN.LengthSquared() > 1e-12f ? Vector3.Normalize( sumN ) : n );
				}
				positions[i] = outPositions;
				normals[i] = outNormals;
			}
			return (positions, normals);
		}

		/// <summary>
		/// A clip that holds the bind pose, written as a decoder would: every bone of the character with an identity
		/// rotation and its bind offset as the position, in Fox space. Applying it must give back the bind pose exactly
		/// (up to float rounding): the check that the basis change and the ground lift agree with the built skeleton.
		/// </summary>
		public static AnimationClip BindClip( CharacterGeometry geometry, int frames = 1 )
		{
			var clip = new AnimationClip { Name = "bind", Source = "CharacterPose.BindClip", FrameCount = frames, Looping = true };
			for ( int b = 0; b < geometry.Bones.Count; b++ )
			{
				var bone = geometry.Bones[b];
				var track = new AnimationTrack { BoneHash = bone.NameHash, BoneName = bone.Name, Rotations = new Quaternion[frames], Positions = new Vector3[frames] };
				for ( int f = 0; f < frames; f++ )
				{
					track.Rotations[f] = Quaternion.Identity;
					track.Positions[f] = AnimationSpace.FoxBindLocal( geometry, b );
				}
				clip.Tracks[bone.NameHash] = track;
			}
			return clip;
		}

		/// <summary>
		/// How far a pose's bones and skin are from the bind pose, in s&amp;box inches: the largest bone position error, the
		/// largest bone rotation error (degrees) and the largest vertex error. All three are float rounding for the bind pose.
		/// </summary>
		public static (float Bone, float RotationDegrees, float Vertex) BindError( CharacterGeometry geometry, BoneTransform[] model )
		{
			float bone = 0, angle = 0, vertex = 0;
			for ( int b = 0; b < model.Length; b++ )
			{
				bone = Math.Max( bone, Vector3.Distance( model[b].Position, geometry.Bones[b].Position ) );
				angle = Math.Max( angle, Degrees( model[b].Rotation ) );
			}
			var (positions, _) = Skin( geometry, model );
			for ( int i = 0; i < positions.Length; i++ )
			{
				var source = geometry.Batches[i].Mesh.Positions;
				for ( int v = 0; v < source.Count; v++ ) vertex = Math.Max( vertex, Vector3.Distance( positions[i][v], source[v] ) );
			}
			return (bone, angle, vertex);
		}

		/// <summary>The angle of a rotation in degrees (0 for the identity).</summary>
		public static float Degrees( Quaternion q )
		{
			// atan2 of the axis part against w stays precise near zero, where acos( w ) loses it
			double axis = Math.Sqrt( (double)q.X * q.X + (double)q.Y * q.Y + (double)q.Z * q.Z );
			return (float)( 2 * Math.Atan2( axis, Math.Abs( (double)q.W ) ) * 180 / Math.PI );
		}
	}
}
