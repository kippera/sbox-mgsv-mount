using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>Choices for <see cref="MotionDecoder.Decode"/>.</summary>
	public sealed class MotionDecodeOptions
	{
		/// <summary>
		/// Frames per second of the result. The files store no usable rate (the track header's rate byte is 5 in every
		/// MGSV file). 60 fits the data: at 60, TPP's named locomotion loops come out as walks of 1.2 m/s at about
		/// 95 steps a minute, runs of 4.7 m/s at 190 and dashes of 5.6 m/s at 220; at 30 a "run" would take 95 steps a minute.
		/// </summary>
		public float FrameRate = 60;

		/// <summary>
		/// Add the root unit's translation to the skeleton's root bone. Off by default: the character animates in place,
		/// around its origin, as an NPC idle or a looping walk wants (the entity does the travelling).
		/// </summary>
		public bool ApplyRootTranslation;

		/// <summary>
		/// Add the root unit's rotation to the skeleton's root bone (on by default). Idles and cycles don't turn the root;
		/// clips that do (turns, some get-ups that swap the root's facing mid-clip) stay continuous with it.
		/// </summary>
		public bool ApplyRootRotation = true;

		/// <summary>
		/// How far the model's origin sits above the ground, in metres (Fox models put it at the hips: about 1.07 m on a
		/// soldier; <see cref="CharacterGeometry.GroundOffset"/> / 39.37). Clips place the root bone relative to the
		/// ground, so this is taken off its height to give model-space positions. The baker adds GroundOffset back when
		/// it stands the model on its origin.
		/// </summary>
		public float GroundHeight;

		/// <summary>
		/// Shift the root bone sideways and forwards (never up) by one constant so that at frame 0 it sits over its bind
		/// position. Off by default (the game's own placement). Matters for quadrupeds: TPP's bear, goat, jackal and dog
		/// clips put the waist 0.4 to 0.5 m behind the character's root (the root is nearer the chest), so played as
		/// stored the animal stands that far behind its model origin, its bounds and its ragdoll. Humans and horses
		/// already start within a centimetre or two of the bind, so this barely moves them.
		/// </summary>
		public bool RecentreRoot;

		/// <summary>
		/// Also sample frame <see cref="GaniClip.FrameCount"/> itself (the end key) for clips that don't loop. Off by default:
		/// a looping clip's end key repeats its first frame, and some one-frame poses store junk there (e.g. TPP's
		/// Patient_ld dead poses: waist at 1.8 km), so the result holds frames 0 to FrameCount - 1.
		/// </summary>
		public bool IncludeEndFrame;

		/// <summary>
		/// Scales everything the clip places in root space (the root motion, the waist's position, the hands' and feet's IK
		/// targets) about the floor under the root, as the game must for a character bigger or smaller than the one the
		/// clip was made for: the Skulls' armoured wmu3 plays the normal Skull's wmu0 clips, child soldiers the adult
		/// soldiers', Survive's Shell the normal wanderer's. Played at 1, such a clip puts the waist at the authored
		/// person's height and the IK legs bend (taller) or stretch and lift the feet off the floor (shorter).
		/// Rotations are untouched; 1 (the default) changes nothing. See <see cref="MotionLibrary.SizeScale"/>.
		/// </summary>
		public float Scale = 1;
	}

	/// <summary>What <see cref="MotionDecoder.Decode"/> did, for probes and logs.</summary>
	public sealed class MotionDecodeReport
	{
		/// <summary>Rig units by type that drove at least one bone.</summary>
		public readonly Dictionary<RigUnitType, int> UnitsUsed = new Dictionary<RigUnitType, int>();

		/// <summary>Rig units by type that were skipped (unsupported type, or their bones are missing from the skeleton).</summary>
		public readonly Dictionary<RigUnitType, int> UnitsSkipped = new Dictionary<RigUnitType, int>();

		/// <summary>Rig bones the skeleton doesn't have (StrCode32s).</summary>
		public readonly List<uint> MissingBones = new List<uint>();

		/// <summary>Curves that mapped to no rig track (segment id out of the rig's range).</summary>
		public int UnmappedCurves;

		/// <summary>Largest distance (metres) by which an IK chain fell short of its target over the clip.</summary>
		public float WorstIkMiss;

		/// <summary>Root motion over the whole clip (metres, Fox space), whether or not it was applied.</summary>
		public Vector3 RootTravel;

		/// <summary>The root's place at each frame and at the clip's end (FrameCount + 1 points) from where it starts (metres, Fox space), or null.</summary>
		public Vector3[] RootPath;

		public readonly List<string> Notes = new List<string>();

		internal void Count( Dictionary<RigUnitType, int> map, RigUnitType type ) => map[type] = map.TryGetValue( type, out int n ) ? n + 1 : 1;
	}

	/// <summary>
	/// Turns a decoded gani clip into an <see cref="AnimationClip"/> for one skeleton: evaluates the rig's units frame by
	/// frame into bone rotations and positions in the character's space, the way the game composes them, then makes them
	/// parent-relative. Needs the skeleton's bind positions: the rig names bones only, and IK needs the bone lengths.
	/// <para>
	/// How units drive bones (Fox space, metres; "root space" is the character's own space, feet on y = 0 when standing):
	/// <list type="bullet">
	/// <item>Root: root motion, as the root's rotation and position in the clip's own space (relative to its start, not
	/// per-frame steps). IK targets are stored in that clip space; everything else is relative to the root. The rotation
	/// is applied to the skeleton's root bone, the translation only with <see cref="MotionDecodeOptions.ApplyRootTranslation"/>.</item>
	/// <item>Transform (the waist): rotation and position in root space.</item>
	/// <item>Orientation (spine, chest, neck, head, shoulders, hands, feet, most animal bones): rotation in root space.
	/// Every Fox bind rotation is the identity, so the value is the bone's whole orientation.</item>
	/// <item>LocalOrientation, MultiLocalOrientation (toes, fingers, tails), LocalTransform (dog muzzle and eyelids):
	/// rotation relative to the parent bone; LocalTransform's position is an offset from the bone's bind position in the
	/// parent's space (its values stay within millimetres of zero; read as the whole position the dog's face collapses).</item>
	/// <item>TwoBone (legs) and Arm (shoulder rotation, then upper arm and forearm): two-bone IK. The position track is the
	/// effector's (ankle, wrist) position in root space; the pole rotation turns +X into the direction the knee or elbow
	/// points. The bones are turned so their bind direction follows the solved chain and their hinge axis
	/// (<see cref="RigUnit.ChainPlaneNormal"/>) follows the chain's plane.</item>
	/// <item>AnimalLeg (horse and zebra legs): the upper bone's rotation in root space, two-bone IK for the middle and
	/// lower bones (the position track is the hoof's sole, the pole turns +Y into the knee or hock direction), and the last
	/// bone's rotation in root space.</item>
	/// <item>Not supported (skipped, bones keep their rest pose): ThreeBoneLikeTwoBone, LocalTransformSrt, TwoBoneTrans
	/// (Sahelanthropus only); face shader tracks; motion points and events. Helper bones the rig doesn't list (twist
	/// bones, cloth) keep their rest pose relative to their parent: the game drives them from .frdv files.</item>
	/// </list>
	/// </para>
	/// </summary>
	public static class MotionDecoder
	{
		/// <summary>A unit's tracks: one sampled curve per track (null when the clip doesn't carry it).</summary>
		sealed class UnitTracks
		{
			public RigUnit Unit;
			public GaniCurve[] Curves;
			public int[] SkeletonBones;

			/// <summary>The skeleton bone of the unit's IK effector (hand, foot), or -1.</summary>
			public int EffectorBone = -1;
		}

		/// <summary>The root unit at one frame: where the clip's space puts the character's root.</summary>
		struct RootFrame
		{
			public Quaternion Rotation, Inverse;
			public Vector3 Position;

			public Vector3 ToRootSpace( Vector3 clipSpace ) => Vector3.Transform( clipSpace - Position, Inverse );
		}

		enum Drive { None, World, Local, LocalWithPosition, WorldWithPosition, IkUpper, IkLower }

		/// <summary>
		/// Decodes <paramref name="clip"/> for a built character: as <see cref="Decode(GaniClip, FoxRig, IReadOnlyList{CharacterBone}, string, MotionDecodeOptions, MotionDecodeReport)"/>
		/// with <see cref="MotionDecodeOptions.GroundHeight"/> taken from the character's
		/// <see cref="CharacterGeometry.GroundOffset"/>, so the root comes out relative to the model's own (unlifted) origin,
		/// as <see cref="AnimationClip"/> wants: the baker adds GroundOffset back. Prefer this over the skeleton overload.
		/// </summary>
		public static AnimationClip Decode( GaniClip clip, FoxRig rig, CharacterGeometry character, string source,
			MotionDecodeOptions options = null, MotionDecodeReport report = null )
		{
			var chosen = options ?? new MotionDecodeOptions();
			var withGround = new MotionDecodeOptions
			{
				FrameRate = chosen.FrameRate,
				ApplyRootTranslation = chosen.ApplyRootTranslation,
				ApplyRootRotation = chosen.ApplyRootRotation,
				RecentreRoot = chosen.RecentreRoot,
				IncludeEndFrame = chosen.IncludeEndFrame,
				Scale = chosen.Scale,
				GroundHeight = character.GroundOffset / FmdlCoordinates.Scale,
			};
			return Decode( clip, rig, character.Bones, source, withGround, report );
		}

		/// <summary>
		/// Decodes <paramref name="clip"/> against <paramref name="rig"/> for <paramref name="skeleton"/> (parents before
		/// children, Fox bind positions). Tracks are keyed by the skeleton's bone name hashes; bones the clip doesn't
		/// reach are left out. Returns null when no rig unit drives any bone of this skeleton.
		/// </summary>
		public static AnimationClip Decode( GaniClip clip, FoxRig rig, IReadOnlyList<CharacterBone> skeleton, string source,
			MotionDecodeOptions options = null, MotionDecodeReport report = null )
		{
			options ??= new MotionDecodeOptions();
			report ??= new MotionDecodeReport();
			int boneCount = skeleton.Count;

			// Skeleton bones by StrCode32 (the low 32 bits of their StrCode64)
			var byCode = new Dictionary<uint, int>();
			for ( int i = 0; i < boneCount; i++ ) byCode[(uint)skeleton[i].NameHash] = i;

			// Clip curves onto rig tracks by global segment index
			var units = new UnitTracks[rig.Units.Count];
			foreach ( var unit in rig.Units ) units[unit.Index] = new UnitTracks { Unit = unit, Curves = new GaniCurve[unit.TrackCount] };
			foreach ( var clipUnit in clip.Units )
			{
				for ( int s = 0; s < clipUnit.Curves.Length; s++ )
				{
					var curve = clipUnit.Curves[s];
					if ( curve == null ) continue;
					if ( !rig.TrackOfSegment( clipUnit.Layout.Segments[s].Id, out var unit, out int track ) ) { report.UnmappedCurves++; continue; }
					units[unit.Index].Curves[track] = curve;
				}
			}

			// Which skeleton bone each rig unit drives, and how
			var drive = new Drive[boneCount];
			var driver = new UnitTracks[boneCount];
			var driverTrack = new int[boneCount];
			foreach ( var tracks in units )
			{
				var unit = tracks.Unit;
				tracks.SkeletonBones = new int[unit.Bones.Length];
				bool missing = false;
				for ( int b = 0; b < unit.Bones.Length; b++ )
				{
					int rigBone = unit.Bones[b];
					uint code = rigBone >= 0 && rigBone < rig.Bones.Count ? rig.Bones[rigBone].NameHash : 0;
					if ( !byCode.TryGetValue( code, out int index ) ) { index = -1; missing = true; report.MissingBones.Add( code ); }
					tracks.SkeletonBones[b] = index;
				}
				if ( unit.Effector >= 0 && unit.Effector < rig.Bones.Count && byCode.TryGetValue( rig.Bones[unit.Effector].NameHash, out int effector ) )
					tracks.EffectorBone = effector;

				switch ( unit.Type )
				{
					case RigUnitType.Root:
						continue;
					case RigUnitType.Orientation:
						Assign( tracks, 0, Drive.World, 0 );
						break;
					case RigUnitType.LocalOrientation:
						Assign( tracks, 0, Drive.Local, 0 );
						break;
					case RigUnitType.MultiLocalOrientation:
						for ( int b = 0; b < unit.Bones.Length; b++ ) Assign( tracks, b, Drive.Local, b );
						break;
					case RigUnitType.Transform:
						Assign( tracks, 0, Drive.WorldWithPosition, 0 );
						break;
					case RigUnitType.LocalTransform:
						Assign( tracks, 0, Drive.LocalWithPosition, 0 );
						break;
					case RigUnitType.TwoBone:
						if ( missing || unit.Effector < 0 ) { report.Count( report.UnitsSkipped, unit.Type ); continue; }
						Assign( tracks, 0, Drive.IkUpper, 0 );
						Assign( tracks, 1, Drive.IkLower, 0 );
						break;
					case RigUnitType.Arm:
						if ( missing || unit.Effector < 0 ) { report.Count( report.UnitsSkipped, unit.Type ); continue; }
						Assign( tracks, 0, Drive.World, 0 );
						Assign( tracks, 1, Drive.IkUpper, 0 );
						Assign( tracks, 2, Drive.IkLower, 0 );
						break;
					case RigUnitType.AnimalLeg:
						if ( missing ) { report.Count( report.UnitsSkipped, unit.Type ); continue; }
						Assign( tracks, 0, Drive.World, 0 );
						Assign( tracks, 1, Drive.IkUpper, 0 );
						Assign( tracks, 2, Drive.IkLower, 0 );
						Assign( tracks, 3, Drive.World, 3 );
						break;
					default:
						report.Count( report.UnitsSkipped, unit.Type );
						continue;
				}
				report.Count( report.UnitsUsed, unit.Type );
			}

			void Assign( UnitTracks tracks, int bone, Drive how, int track )
			{
				int index = tracks.SkeletonBones[bone];
				if ( index < 0 ) return;
				drive[index] = how;
				driver[index] = tracks;
				driverTrack[index] = track;
			}

			bool anything = false;
			for ( int i = 0; i < boneCount; i++ ) anything |= drive[i] != Drive.None;
			if ( !anything ) return null;

			// Bind offsets from the parent (Fox space)
			var bindOffset = new Vector3[boneCount];
			for ( int i = 0; i < boneCount; i++ )
			{
				int parent = skeleton[i].Parent;
				bindOffset[i] = parent >= 0 ? skeleton[i].FoxPosition - skeleton[parent].FoxPosition : skeleton[i].FoxPosition;
			}

			bool looping = clip.Looping;
			int frames = Math.Max( 1, clip.FrameCount );
			if ( options.IncludeEndFrame && !looping && clip.FrameCount > 0 ) frames++;

			var result = new AnimationClip
			{
				Source = source,
				FrameRate = options.FrameRate,
				FrameCount = frames,
				Looping = looping,
			};

			// Which bones get tracks: the driven ones, and (once something above them moves) nothing else needs one
			var rotations = new Quaternion[boneCount][];
			var positions = new Vector3[boneCount][];
			for ( int i = 0; i < boneCount; i++ )
			{
				if ( drive[i] == Drive.None ) continue;
				rotations[i] = new Quaternion[frames];
				if ( drive[i] == Drive.WorldWithPosition || drive[i] == Drive.LocalWithPosition ) positions[i] = new Vector3[frames];
			}

			// Root motion: the root unit's first rotation and position curves
			GaniCurve rootRotation = null, rootPosition = null;
			foreach ( var tracks in units )
			{
				if ( tracks.Unit.Type != RigUnitType.Root ) continue;
				foreach ( var curve in tracks.Curves )
				{
					if ( curve == null ) continue;
					if ( curve.IsRotation ) rootRotation ??= curve; else rootPosition ??= curve;
				}
			}
			int rootBone = -1;
			for ( int i = 0; i < boneCount && rootBone < 0; i++ ) if ( skeleton[i].Parent < 0 ) rootBone = i;
			if ( rootPosition != null )
			{
				report.RootTravel = rootPosition.SampleVector( clip.FrameCount ) - rootPosition.SampleVector( 0 );
				var start = rootPosition.SampleVector( 0 );
				report.RootPath = new Vector3[clip.FrameCount + 1];
				for ( int f = 0; f <= clip.FrameCount; f++ ) report.RootPath[f] = rootPosition.SampleVector( f ) - start;
			}
			if ( rootBone >= 0 )
			{
				if ( options.ApplyRootRotation && rootRotation != null ) rotations[rootBone] ??= new Quaternion[frames];
				if ( options.ApplyRootTranslation || options.GroundHeight != 0 )
				{
					rotations[rootBone] ??= new Quaternion[frames];
					positions[rootBone] ??= new Vector3[frames];
				}
			}

			float scale = options.Scale > 0 && float.IsFinite( options.Scale ) ? options.Scale : 1;
			var worldRotation = new Quaternion[boneCount];
			var worldPosition = new Vector3[boneCount];
			var solved = new bool[boneCount];
			for ( int frame = 0; frame < frames; frame++ )
			{
				Array.Clear( solved, 0, boneCount );

				// Root motion: IK targets are stored in the clip's space; everything else relative to the root
				var root = new RootFrame
				{
					Rotation = rootRotation != null ? Rotation( rootRotation, frame ) : Quaternion.Identity,
					Position = rootPosition != null ? rootPosition.SampleVector( frame ) * scale : Vector3.Zero,
				};
				root.Inverse = Quaternion.Inverse( root.Rotation );
				for ( int i = 0; i < boneCount; i++ )
				{
					int parent = skeleton[i].Parent;
					var parentRotation = parent >= 0 ? worldRotation[parent] : Quaternion.Identity;
					var parentPosition = parent >= 0 ? worldPosition[parent] : Vector3.Zero;
					if ( !solved[i] )
					{
						worldRotation[i] = parentRotation;
						worldPosition[i] = parentPosition + Vector3.Transform( bindOffset[i], parentRotation );
					}

					var tracks = driver[i];
					GaniCurve Curve( int track ) => tracks.Curves.Length > track ? tracks.Curves[track] : null;
					switch ( drive[i] )
					{
						case Drive.World:
						{
							var curve = Curve( driverTrack[i] );
							if ( curve != null ) worldRotation[i] = Rotation( curve, frame );
							break;
						}
						case Drive.Local:
						{
							var curve = Curve( driverTrack[i] );
							if ( curve != null ) worldRotation[i] = Quaternion.Normalize( parentRotation * Rotation( curve, frame ) );
							break;
						}
						case Drive.WorldWithPosition:
						case Drive.LocalWithPosition:
						{
							bool local = drive[i] == Drive.LocalWithPosition;
							GaniCurve rotation = null, position = null;
							foreach ( var curve in tracks.Curves )
							{
								if ( curve == null ) continue;
								if ( curve.IsRotation ) rotation ??= curve; else position ??= curve;
							}
							if ( rotation != null ) worldRotation[i] = local ? Quaternion.Normalize( parentRotation * Rotation( rotation, frame ) ) : Rotation( rotation, frame );
							if ( position != null )
							{
								// A local position track is an offset from the bone's bind place (TPP's dog muzzles and eyelids
								// store values within a few millimetres of zero), a root-space one is the bone's whole position
								var value = position.SampleVector( frame );
								worldPosition[i] = local ? parentPosition + Vector3.Transform( bindOffset[i] + value, parentRotation ) : value * scale;
							}
							break;
						}
						case Drive.IkUpper:
							SolveTwoBone( skeleton, tracks, i, frame, root, scale, worldRotation, worldPosition, bindOffset, solved, report );
							break;
					}
				}

				// Root motion moves the whole character
				var rootTurn = options.ApplyRootRotation ? root.Rotation : Quaternion.Identity;
				var rootMove = options.ApplyRootTranslation ? root.Position : Vector3.Zero;
				rootMove.Y -= options.GroundHeight;

				// Parent-relative results
				for ( int i = 0; i < boneCount; i++ )
				{
					if ( rotations[i] == null ) continue;
					int parent = skeleton[i].Parent;
					if ( parent >= 0 )
					{
						var inverse = Quaternion.Inverse( worldRotation[parent] );
						rotations[i][frame] = Quaternion.Normalize( inverse * worldRotation[i] );
						if ( positions[i] != null ) positions[i][frame] = Vector3.Transform( worldPosition[i] - worldPosition[parent], inverse );
					}
					else
					{
						rotations[i][frame] = Quaternion.Normalize( rootTurn * worldRotation[i] );
						if ( positions[i] != null ) positions[i][frame] = rootMove + Vector3.Transform( worldPosition[i], rootTurn );
					}
				}
			}

			// Optional: keep the root over its bind position (one constant horizontal shift for the whole clip)
			if ( options.RecentreRoot && rootBone >= 0 && positions[rootBone] != null )
			{
				var shift = positions[rootBone][0] - bindOffset[rootBone];
				shift.Y = 0;
				for ( int frame = 0; frame < frames; frame++ ) positions[rootBone][frame] -= shift;
			}

			for ( int i = 0; i < boneCount; i++ )
			{
				if ( rotations[i] == null ) continue;
				MakeContinuous( rotations[i] );
				result.Tracks[skeleton[i].NameHash] = new AnimationTrack
				{
					BoneHash = skeleton[i].NameHash,
					BoneName = skeleton[i].Name,
					Rotations = rotations[i],
					Positions = positions[i],
				};
			}
			return result;
		}

		static Quaternion Rotation( GaniCurve curve, int frame ) => curve.IsRotation ? curve.SampleRotation( frame ) : Quaternion.Identity;

		/// <summary>
		/// Two-bone IK, run when the chain's upper bone is reached (its joint position is known from its parent by then):
		/// places the middle joint in the plane through the upper joint, the goal and the pole direction, then turns the upper
		/// and lower bones so their bind directions follow the chain and their hinge (the rig's chain plane normal) stays
		/// square to that plane.
		/// <list type="bullet">
		/// <item>TwoBone (thigh, shin; tracks: target, pole) and Arm (shoulder, upper arm, forearm; tracks: shoulder rotation,
		/// target, pole): the target is the effector's joint (ankle, wrist); the pole turns +X into the knee or elbow direction.</item>
		/// <item>AnimalLeg (upper, middle, lower, last; tracks: upper rotation, target, pole, last rotation): the target is the
		/// tip of the last bone (the hoof's sole); the chain is the middle and lower bones, reaching the last bone's joint
		/// (target minus the last bone's turned tip offset); the pole turns +Y into the knee or hock direction.</item>
		/// </list>
		/// </summary>
		static void SolveTwoBone( IReadOnlyList<CharacterBone> skeleton, UnitTracks tracks, int upper, int frame, RootFrame root, float scale,
			Quaternion[] worldRotation, Vector3[] worldPosition, Vector3[] bindOffset, bool[] solved, MotionDecodeReport report )
		{
			var unit = tracks.Unit;
			bool arm = unit.Type == RigUnitType.Arm;
			bool animal = unit.Type == RigUnitType.AnimalLeg;
			int lower = tracks.SkeletonBones[arm || animal ? 2 : 1];
			if ( lower < 0 ) return;
			int effector = animal ? tracks.SkeletonBones[3]
				: tracks.EffectorBone >= 0 && skeleton[tracks.EffectorBone].Parent == lower ? tracks.EffectorBone : FirstChild( skeleton, lower );
			if ( effector < 0 || skeleton[effector].Parent != lower ) return;

			// The position track, and the pole: the first rotation after it
			GaniCurve target = null, pole = null;
			for ( int t = 0; t < tracks.Curves.Length; t++ )
			{
				var curve = tracks.Curves[t];
				if ( curve == null ) continue;
				if ( !curve.IsRotation ) target ??= curve;
				else if ( target != null ) pole ??= curve;
			}
			if ( target == null ) return;

			var a = worldPosition[upper];
			var goal = root.ToRootSpace( target.SampleVector( frame ) * scale );
			if ( animal )
			{
				// The target is the last bone's tip: step back to its joint along the last bone's own rotation
				var last = tracks.Curves.Length > 3 ? tracks.Curves[3] : null;
				int tip = FirstChild( skeleton, effector );
				if ( tip >= 0 ) goal -= Vector3.Transform( bindOffset[tip], last != null ? Rotation( last, frame ) : worldRotation[upper] );
			}
			float l1 = bindOffset[lower].Length();
			float l2 = bindOffset[effector].Length();
			if ( l1 < 1e-5f || l2 < 1e-5f ) return;

			var toGoal = goal - a;
			float reach = toGoal.Length();
			var axis = reach > 1e-6f ? toGoal / reach : -Vector3.UnitY;
			float clamped = Math.Clamp( reach, Math.Abs( l1 - l2 ) + 1e-4f, l1 + l2 - 1e-4f );
			report.WorstIkMiss = Math.Max( report.WorstIkMiss, Math.Abs( reach - clamped ) );

			// Bend direction: the pole's axis with its component along the chain removed
			var poleAxis = animal ? Vector3.UnitY : Vector3.UnitX;
			var poleDirection = pole != null ? Vector3.Transform( poleAxis, Rotation( pole, frame ) ) : Vector3.UnitZ;
			var bend = poleDirection - axis * Vector3.Dot( poleDirection, axis );
			if ( bend.LengthSquared() < 1e-8f ) bend = Perpendicular( axis );
			bend = Vector3.Normalize( bend );

			float along = (l1 * l1 - l2 * l2 + clamped * clamped) / (2 * clamped);
			float height = MathF.Sqrt( Math.Max( 0, l1 * l1 - along * along ) );
			var middle = a + axis * along + bend * height;
			var end = a + axis * clamped;

			// Hinge axis of the solved chain (the bind hinge is the rig's chain plane normal)
			var hinge = Vector3.Normalize( Vector3.Cross( bend, axis ) );
			var bindHinge = unit.ChainPlaneNormal.LengthSquared() > 1e-8f ? Vector3.Normalize( unit.ChainPlaneNormal ) : Vector3.UnitX;

			worldRotation[upper] = FromFrames( bindOffset[lower], bindHinge, middle - a, hinge );
			worldRotation[lower] = FromFrames( bindOffset[effector], bindHinge, end - middle, hinge );
			worldPosition[lower] = middle;
			solved[lower] = true;
		}

		/// <summary>The first bone whose parent is <paramref name="bone"/>, or -1.</summary>
		static int FirstChild( IReadOnlyList<CharacterBone> skeleton, int bone )
		{
			for ( int i = 0; i < skeleton.Count; i++ )
				if ( skeleton[i].Parent == bone ) return i;
			return -1;
		}

		/// <summary>The rotation taking direction <paramref name="fromDirection"/> to <paramref name="toDirection"/> and the
		/// (orthogonalised) <paramref name="fromUp"/> to <paramref name="toUp"/>.</summary>
		internal static Quaternion FromFrames( Vector3 fromDirection, Vector3 fromUp, Vector3 toDirection, Vector3 toUp )
		{
			var from = Basis( fromDirection, fromUp );
			var to = Basis( toDirection, toUp );
			// Row vectors: v * Transpose(from) expresses v in the from-frame, * to maps it out again
			var matrix = Matrix4x4.Transpose( from ) * to;
			return Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( matrix ) );
		}

		static Matrix4x4 Basis( Vector3 direction, Vector3 up )
		{
			var x = Vector3.Normalize( direction );
			var y = up - x * Vector3.Dot( up, x );
			y = y.LengthSquared() > 1e-10f ? Vector3.Normalize( y ) : Perpendicular( x );
			var z = Vector3.Cross( x, y );
			return new Matrix4x4( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1 );
		}

		static Vector3 Perpendicular( Vector3 v )
		{
			var other = Math.Abs( v.X ) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
			return Vector3.Normalize( Vector3.Cross( v, other ) );
		}

		/// <summary>Flips quaternions into the previous one's hemisphere so blends between frames take the short way.</summary>
		static void MakeContinuous( Quaternion[] values )
		{
			for ( int i = 1; i < values.Length; i++ )
				if ( Quaternion.Dot( values[i - 1], values[i] ) < 0 ) values[i] = -values[i];
		}
	}
}
