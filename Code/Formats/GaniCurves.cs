// Keyframe layout ported from kapuragu/FoxEngineTemplates (MIT): common/anim_common.bt (SEGMENT_TYPE, QuatAnim12/13/15,
// AnimHalf, TrackDataBlob, TRACK_UNIT_FLAGS). The axis-angle unpacking of the packed quaternions follows
// jhnzbdev/pes-gani (MIT, pes_gani/pesmtar.py: quat), checked against MGSV data (see MotionDecoder).

using System;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>What one gani segment (one curve) holds.</summary>
	public enum GaniSegmentType : byte
	{
		/// <summary>A rotation, packed as an axis and half-angle in 12, 13 or 15 bits per component.</summary>
		Quaternion = 0,
		Float = 1,
		Vector2 = 2,
		/// <summary>A position: half floats (16 bits) or floats (32 bits); bit size 0 means always zero.</summary>
		Vector3 = 3,
		Vector4 = 4,
		/// <summary>Root motion rotation (packed like <see cref="Quaternion"/>).</summary>
		QuaternionDiff = 5,
		/// <summary>Root motion translation.</summary>
		VectorDiff = 6,
	}

	/// <summary>Per-unit flags of a gani clip (TRACK_UNIT_FLAGS).</summary>
	[Flags]
	public enum GaniUnitFlags : byte
	{
		None = 0,
		/// <summary>The unit's curves loop (set on looping clips).</summary>
		Loop = 1,
		/// <summary>Vectors are meant to be interpolated as Hermite curves (read, but sampled linearly here).</summary>
		HermiteVectors = 2,
		/// <summary>Each curve holds one key and no frame steps.</summary>
		Static = 4,
	}

	/// <summary>
	/// One decoded curve: keys at absolute frames with 1 to 4 float components each (quaternions as x, y, z, w). Keys are
	/// sorted by frame; the first is at frame 0 and, for animated curves, the last at the clip's frame count.
	/// </summary>
	public sealed class GaniCurve
	{
		public GaniSegmentType Type;

		/// <summary>Bits per stored component (12, 13 or 15 for rotations; 0, 16 or 32 for floats and vectors).</summary>
		public int BitSize;

		/// <summary>Floats per key: 4 for rotations, else the vector's size.</summary>
		public int Components;

		/// <summary>Frame of each key.</summary>
		public int[] Frames;

		/// <summary><see cref="Components"/> floats per key.</summary>
		public float[] Values;

		public int KeyCount => Frames.Length;

		public bool IsRotation => Type == GaniSegmentType.Quaternion || Type == GaniSegmentType.QuaternionDiff;

		public Quaternion RotationKey( int key )
		{
			int i = key * 4;
			return new Quaternion( Values[i], Values[i + 1], Values[i + 2], Values[i + 3] );
		}

		public Vector3 VectorKey( int key )
		{
			int i = key * Components;
			return new Vector3( Values[i], Components > 1 ? Values[i + 1] : 0, Components > 2 ? Values[i + 2] : 0 );
		}

		/// <summary>The key at or before <paramref name="frame"/> and the blend towards the next one.</summary>
		void Locate( float frame, out int key, out float t )
		{
			key = 0;
			t = 0;
			if ( Frames.Length < 2 || frame <= Frames[0] ) return;
			int last = Frames.Length - 1;
			if ( frame >= Frames[last] ) { key = last; return; }

			int lo = 0, hi = last;
			while ( hi - lo > 1 )
			{
				int mid = (lo + hi) / 2;
				if ( Frames[mid] <= frame ) lo = mid; else hi = mid;
			}
			key = lo;
			int span = Frames[hi] - Frames[lo];
			t = span > 0 ? (frame - Frames[lo]) / span : 0;
		}

		/// <summary>The rotation at a frame: spherical blend between the surrounding keys (keys are stored in one hemisphere).</summary>
		public Quaternion SampleRotation( float frame )
		{
			Locate( frame, out int key, out float t );
			var a = RotationKey( key );
			if ( t <= 0 ) return a;
			return Quaternion.Normalize( Quaternion.Slerp( a, RotationKey( key + 1 ), t ) );
		}

		/// <summary>The vector at a frame: straight-line blend between the surrounding keys.</summary>
		public Vector3 SampleVector( float frame )
		{
			Locate( frame, out int key, out float t );
			var a = VectorKey( key );
			if ( t <= 0 ) return a;
			return Vector3.Lerp( a, VectorKey( key + 1 ), t );
		}

		public override string ToString() => $"{Type} {BitSize}-bit, {KeyCount} keys";
	}

	/// <summary>Reads gani keyframe data (one segment) into a <see cref="GaniCurve"/>.</summary>
	public static class GaniCurveReader
	{
		/// <summary>
		/// Decodes the segment at <paramref name="offset"/>. The first key is at frame 0; unless the unit is static, each
		/// further key is preceded by an 8-bit frame step, until the steps reach <paramref name="frameCount"/>. Rotations
		/// are bit-packed (no padding between keys, steps included), other types are byte-aligned.
		/// </summary>
		public static GaniCurve Read( ReadOnlySpan<byte> data, int offset, GaniSegmentType type, int bitSize, bool isStatic, int frameCount )
		{
			var curve = new GaniCurve { Type = type, BitSize = bitSize };
			var frames = new System.Collections.Generic.List<int>();
			var values = new System.Collections.Generic.List<float>();

			if ( type == GaniSegmentType.Quaternion || type == GaniSegmentType.QuaternionDiff )
			{
				if ( bitSize != 12 && bitSize != 13 && bitSize != 15 ) throw new InvalidDataException( $"rotation with {bitSize}-bit components" );
				curve.Components = 4;
				var bits = new BitReader( data, offset );
				AddRotation( values, ref bits, bitSize );
				frames.Add( 0 );
				int frame = 0;
				while ( !isStatic && frame < frameCount )
				{
					int step = (int)bits.Read( 8 );
					if ( step == 0 ) throw new InvalidDataException( "zero frame step" );
					frame += step;
					frames.Add( frame );
					AddRotation( values, ref bits, bitSize );
				}
			}
			else
			{
				int components = type switch
				{
					GaniSegmentType.Float => 1,
					GaniSegmentType.Vector2 => 2,
					GaniSegmentType.Vector4 => 4,
					_ => 3,
				};
				if ( bitSize != 0 && bitSize != 16 && bitSize != 32 ) throw new InvalidDataException( $"{type} with {bitSize}-bit components" );
				curve.Components = components;
				int position = offset;
				AddVector( data, ref position, components, bitSize, values );
				frames.Add( 0 );
				int frame = 0;
				while ( !isStatic && frame < frameCount )
				{
					if ( position >= data.Length ) throw new InvalidDataException( "curve runs past the data" );
					int step = data[position++];
					if ( step == 0 ) throw new InvalidDataException( "zero frame step" );
					frame += step;
					frames.Add( frame );
					AddVector( data, ref position, components, bitSize, values );
				}
			}

			curve.Frames = frames.ToArray();
			curve.Values = values.ToArray();
			return curve;
		}

		static void AddVector( ReadOnlySpan<byte> data, ref int position, int components, int bitSize, System.Collections.Generic.List<float> values )
		{
			for ( int c = 0; c < components; c++ )
			{
				if ( bitSize == 0 ) { values.Add( 0 ); continue; }
				if ( bitSize == 16 )
				{
					values.Add( AnimHalf( (ushort)(data[position] | data[position + 1] << 8) ) );
					position += 2;
				}
				else
				{
					values.Add( BitConverter.ToSingle( data.Slice( position, 4 ) ) );
					position += 4;
				}
			}
		}

		static void AddRotation( System.Collections.Generic.List<float> values, ref BitReader bits, int bitSize )
		{
			var q = UnpackRotation( bits.Read( bitSize ), bits.Read( bitSize ), bits.Read( bitSize ), bits.Read( 3 ), bitSize );
			values.Add( q.X );
			values.Add( q.Y );
			values.Add( q.Z );
			values.Add( q.W );
		}

		/// <summary>
		/// A packed rotation: the half-angle as a fraction of 90 degrees, then the axis' x and y as fractions with z = 1 - x - y
		/// (the axis' absolute values, normalised), then sign bits for x, y and z (bit 0 = x).
		/// </summary>
		public static Quaternion UnpackRotation( uint angle, uint x, uint y, uint signs, int bitSize )
		{
			float max = (1 << bitSize) - 1;
			float halfAngle = angle / max * (MathF.PI / 2);
			float ax = x / max, ay = y / max, az = 1 - ax - ay;
			float length = MathF.Sqrt( ax * ax + ay * ay + az * az );
			if ( length > 1e-12f ) { ax /= length; ay /= length; az /= length; }
			if ( (signs & 1) != 0 ) ax = -ax;
			if ( (signs & 2) != 0 ) ay = -ay;
			if ( (signs & 4) != 0 ) az = -az;
			float s = MathF.Sin( halfAngle );
			return new Quaternion( ax * s, ay * s, az * s, MathF.Cos( halfAngle ) );
		}

		/// <summary>Fox Engine's 16-bit float: IEEE half layout, but no infinities or NaNs, and denormals read as zero.</summary>
		public static float AnimHalf( ushort value )
		{
			uint bits = value & 0x7C00u;
			if ( bits != 0 ) bits = (bits + 0x1DC00u) << 13;
			bits |= ((value & 0x8000u) << 16) | ((value & 0x3FFu) << 13);
			return BitConverter.Int32BitsToSingle( (int)bits );
		}

		/// <summary>Reads little-endian bit fields, lowest bit first.</summary>
		ref struct BitReader
		{
			readonly ReadOnlySpan<byte> data;
			long position;

			public BitReader( ReadOnlySpan<byte> data, int byteOffset )
			{
				this.data = data;
				position = (long)byteOffset * 8;
			}

			public uint Read( int count )
			{
				uint value = 0;
				for ( int i = 0; i < count; )
				{
					int index = (int)(position >> 3);
					if ( index >= data.Length ) throw new InvalidDataException( "packed curve runs past the data" );
					int shift = (int)(position & 7);
					int take = Math.Min( 8 - shift, count - i );
					uint chunk = (uint)(data[index] >> shift) & ((1u << take) - 1);
					value |= chunk << i;
					i += take;
					position += take;
				}
				return value;
			}
		}
	}
}
