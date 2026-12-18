// Layout ported from kapuragu/FoxEngineTemplates (MIT): frig.bt (RigFileHeader, RigUnitDef, MaskUnitDef, Bone).

using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>What a rig unit does with its tracks (RIG_UNIT_TYPE).</summary>
	public enum RigUnitType
	{
		/// <summary>Root motion: rotation and translation of the whole character (no bone).</summary>
		Root = 1,
		/// <summary>One bone's rotation in the character's (root) space.</summary>
		Orientation = 2,
		/// <summary>Two-bone IK (legs): effector position and a pole rotation.</summary>
		TwoBone = 3,
		/// <summary>One bone's rotation relative to its parent.</summary>
		LocalOrientation = 4,
		/// <summary>One bone's rotation and position relative to its parent.</summary>
		LocalTransform = 5,
		ThreeBoneLikeTwoBone = 6,
		/// <summary>One bone's rotation and position in root space (the waist).</summary>
		Transform = 7,
		/// <summary>Shoulder rotation plus two-bone IK for upper arm and forearm (hand position and pole rotation).</summary>
		Arm = 8,
		LocalTransformSrt = 9,
		/// <summary>Four-bone animal leg (horse, zebra).</summary>
		AnimalLeg = 10,
		/// <summary>A run of bones, each rotated relative to its parent (fingers).</summary>
		MultiLocalOrientation = 11,
		TwoBoneTrans = 12,
	}

	/// <summary>One rig unit: a group of tracks driving one or more skeleton bones.</summary>
	public sealed class RigUnit
	{
		public int Index;
		public RigUnitType Type;

		/// <summary>How many segments (curves) the unit takes, in order from <see cref="FirstSegment"/>.</summary>
		public int TrackCount;

		/// <summary>Indices into <see cref="FoxRig.Bones"/>, chain order (shoulder, upper arm, forearm; thigh, shin; ...).</summary>
		public int[] Bones = Array.Empty<int>();

		/// <summary>The bone an IK chain reaches for (the hand or foot), as an index into <see cref="FoxRig.Bones"/>, or -1.</summary>
		public int Effector = -1;

		/// <summary>Segment indices as stored (TPP's files store them for most unit types; <see cref="FirstSegment"/> is derived).</summary>
		public int[] StoredSegments = Array.Empty<int>();

		/// <summary>The unit's first global segment index: the sum of the earlier units' track counts.</summary>
		public int FirstSegment;

		/// <summary>The parent unit, or -1.</summary>
		public int ParentUnit = -1;

		/// <summary>IK units: the chain's hinge axis in the bind frame (Fox space), e.g. +X for legs, -Y / +Y for the left / right arm.</summary>
		public Vector3 ChainPlaneNormal;

		/// <summary>Unknown floats IK and animal-leg units carry before their indices.</summary>
		public float[] Extra = Array.Empty<float>();

		public override string ToString() => $"{Type} ({TrackCount} tracks, {Bones.Length} bones)";
	}

	/// <summary>A bone the rig knows: the unit that drives it and the StrCode32 of its name (the low 32 bits of the model's StrCode64).</summary>
	public struct RigBone
	{
		public int Unit;
		public uint NameHash;
	}

	/// <summary>A blend mask layer: a weight per rig unit (upper body, face, ...).</summary>
	public sealed class RigMask
	{
		public uint NameHash;
		public string Name;
		public float[] Weights;
	}

	/// <summary>
	/// A Fox Engine animation rig (.frig): the units clips are written against, and the bones they drive. A clip's segment
	/// <c>i</c> is track <c>i - FirstSegment</c> of the unit whose range holds it. Bones are named by StrCode32 only; their
	/// bind positions come from the model's skeleton.
	/// </summary>
	public sealed class FoxRig
	{
		public uint NameHash;
		public int Version;
		public int SegmentCount;
		public readonly List<RigUnit> Units = new List<RigUnit>();
		public readonly List<RigBone> Bones = new List<RigBone>();
		public readonly List<RigMask> Masks = new List<RigMask>();

		/// <summary>Total tracks over all units (normally equal to <see cref="SegmentCount"/>).</summary>
		public int TrackTotal { get; private set; }

		/// <summary>The unit and track a global segment index belongs to, or false when it is out of range.</summary>
		public bool TrackOfSegment( int segment, out RigUnit unit, out int track )
		{
			foreach ( var candidate in Units )
			{
				if ( segment >= candidate.FirstSegment && segment < candidate.FirstSegment + candidate.TrackCount )
				{
					unit = candidate;
					track = segment - candidate.FirstSegment;
					return true;
				}
			}
			unit = null;
			track = -1;
			return false;
		}

		public static FoxRig Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < 32 ) throw new InvalidDataException( "too short for a frig" );
			var rig = new FoxRig
			{
				NameHash = (uint)GaniTrackHeader.I32( data, 0 ),
				Version = GaniTrackHeader.I32( data, 8 ),
				SegmentCount = GaniTrackHeader.I32( data, 16 ),
			};
			int unitCount = GaniTrackHeader.I32( data, 12 );
			int boneList = GaniTrackHeader.I32( data, 24 );
			int masks = GaniTrackHeader.I32( data, 28 );
			if ( rig.Version != 102 ) throw new InvalidDataException( $"frig version {rig.Version}" );
			if ( unitCount < 0 || 32 + 4L * unitCount > data.Length ) throw new InvalidDataException( $"frig with {unitCount} units" );

			int segment = 0;
			for ( int u = 0; u < unitCount; u++ )
			{
				int at = GaniTrackHeader.I32( data, 32 + 4 * u );
				var unit = ReadUnit( data, at );
				unit.Index = u;
				unit.FirstSegment = segment;
				segment += unit.TrackCount;
				rig.Units.Add( unit );
			}
			rig.TrackTotal = segment;

			if ( boneList > 0 && boneList + 4 <= data.Length )
			{
				int count = GaniTrackHeader.I32( data, boneList );
				for ( int i = 0; i < count && boneList + 12 + 8 * i <= data.Length; i++ )
					rig.Bones.Add( new RigBone { Unit = GaniTrackHeader.I32( data, boneList + 4 + 8 * i ), NameHash = (uint)GaniTrackHeader.I32( data, boneList + 8 + 8 * i ) } );
			}

			if ( masks > 0 && masks + 8 <= data.Length )
			{
				int layers = GaniTrackHeader.I32( data, masks + 4 );
				for ( int l = 0; l < layers && l < 64; l++ )
				{
					int at = masks + GaniTrackHeader.I32( data, masks + 8 + 4 * l );
					if ( at + 16 + 4 * unitCount > data.Length ) break;
					var mask = new RigMask { NameHash = (uint)GaniTrackHeader.I32( data, at ), Weights = new float[unitCount] };
					var name = new System.Text.StringBuilder();
					for ( int c = 0; c < 12 && data[at + 4 + c] != 0; c++ ) name.Append( (char)data[at + 4 + c] );
					mask.Name = name.ToString();
					for ( int i = 0; i < unitCount; i++ ) mask.Weights[i] = BitConverter.ToSingle( data.Slice( at + 16 + 4 * i, 4 ) );
					rig.Masks.Add( mask );
				}
			}
			return rig;
		}

		// Unit: type (4), track count, bone count, parent bone (unused), parent unit (2 each), padding (4), then by type.
		static RigUnit ReadUnit( ReadOnlySpan<byte> data, int at )
		{
			var unit = new RigUnit
			{
				Type = (RigUnitType)GaniTrackHeader.I32( data, at ),
				TrackCount = S( data, at + 4 ),
				ParentUnit = S( data, at + 10 ),
			};
			int boneCount = S( data, at + 6 );
			const int body = 16;
			switch ( unit.Type )
			{
				case RigUnitType.Root:
					unit.StoredSegments = new int[] { S( data, at + body ), S( data, at + body + 2 ) };
					break;
				case RigUnitType.Orientation:
				case RigUnitType.LocalOrientation:
					unit.Bones = new int[] { S( data, at + body ) };
					unit.StoredSegments = new int[] { S( data, at + body + 2 ) };
					break;
				case RigUnitType.Transform:
				case RigUnitType.LocalTransform:
					unit.Bones = new int[] { S( data, at + body ) };
					unit.StoredSegments = new int[] { S( data, at + body + 2 ), S( data, at + body + 4 ) };
					break;
				case RigUnitType.LocalTransformSrt:
					unit.Bones = new int[] { S( data, at + body ) };
					break;
				case RigUnitType.TwoBone:
					unit.Extra = new[] { F( data, at + body ), F( data, at + body + 4 ), F( data, at + body + 8 ), F( data, at + body + 12 ) };
					unit.ChainPlaneNormal = new Vector3( F( data, at + body + 16 ), F( data, at + body + 20 ), F( data, at + body + 24 ) );
					unit.Bones = new int[] { S( data, at + body + 32 ), S( data, at + body + 34 ) };
					unit.StoredSegments = new int[] { S( data, at + body + 36 ), S( data, at + body + 38 ) };
					unit.Effector = S( data, at + body + 40 );
					break;
				case RigUnitType.ThreeBoneLikeTwoBone:
					unit.Extra = new[] { F( data, at + body ), F( data, at + body + 4 ), F( data, at + body + 8 ), F( data, at + body + 12 ) };
					unit.ChainPlaneNormal = new Vector3( F( data, at + body + 16 ), F( data, at + body + 20 ), F( data, at + body + 24 ) );
					unit.Bones = new int[] { S( data, at + body + 32 ), S( data, at + body + 34 ), S( data, at + body + 36 ) };
					unit.StoredSegments = new int[] { S( data, at + body + 38 ), S( data, at + body + 40 ) };
					break;
				case RigUnitType.Arm:
					unit.Extra = new[] { F( data, at + body ), F( data, at + body + 4 ), F( data, at + body + 8 ), F( data, at + body + 12 ) };
					unit.ChainPlaneNormal = new Vector3( F( data, at + body + 16 ), F( data, at + body + 20 ), F( data, at + body + 24 ) );
					unit.Bones = new int[] { S( data, at + body + 32 ), S( data, at + body + 34 ), S( data, at + body + 36 ) };
					unit.StoredSegments = new int[] { S( data, at + body + 38 ), S( data, at + body + 40 ), S( data, at + body + 42 ) };
					unit.Effector = S( data, at + body + 44 );
					break;
				case RigUnitType.AnimalLeg:
					// 24 bytes: a hinge axis (x, y, z, w) and two unknown floats (0.6, 1.5 on horses and zebras)
					unit.Extra = new[] { F( data, at + body + 16 ), F( data, at + body + 20 ) };
					unit.ChainPlaneNormal = new Vector3( F( data, at + body ), F( data, at + body + 4 ), F( data, at + body + 8 ) );
					unit.Bones = new int[] { S( data, at + body + 24 ), S( data, at + body + 26 ), S( data, at + body + 28 ), S( data, at + body + 30 ) };
					break;
				case RigUnitType.MultiLocalOrientation:
				{
					int first = S( data, at + body );
					unit.Bones = new int[boneCount];
					for ( int i = 0; i < boneCount; i++ ) unit.Bones[i] = first + i;
					int firstSegment = S( data, at + body + 2 );
					unit.StoredSegments = new int[unit.TrackCount];
					for ( int i = 0; i < unit.TrackCount; i++ ) unit.StoredSegments[i] = firstSegment + i;
					break;
				}
				case RigUnitType.TwoBoneTrans:
					unit.Extra = new[] { F( data, at + body ), F( data, at + body + 4 ), F( data, at + body + 8 ), F( data, at + body + 12 ) };
					unit.Bones = new int[] { S( data, at + body + 16 ), S( data, at + body + 18 ) };
					break;
				default:
					throw new InvalidDataException( $"rig unit type {(int)unit.Type}" );
			}
			return unit;
		}

		static short S( ReadOnlySpan<byte> data, int offset ) => (short)GaniTrackHeader.U16( data, offset );
		static float F( ReadOnlySpan<byte> data, int offset ) => BitConverter.ToSingle( data.Slice( offset, 4 ) );
	}
}
