// Layout ported from kapuragu/FoxEngineTemplates (MIT): gani.bt, mtar.bt (Gani2File, TrackMiniHeader),
// common/anim_common.bt (TrackHeader, TrackUnit, TrackData) and common/anim_FoxData.bt (the gani node tree).

using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>One segment slot of a <see cref="GaniTrackUnit"/>: the curve's type, global segment id and storage.</summary>
	public sealed class GaniSegmentLayout
	{
		public GaniSegmentType Type;

		/// <summary>Global segment index: which rig track (see <see cref="FoxRig.TrackOfSegment"/>) the curve drives.</summary>
		public int Id;

		/// <summary>Bits per component as declared (GANI2 clips store their own per clip).</summary>
		public int BitSize;

		/// <summary>Absolute offset of the keyframe data in the file read (GANI1 only; 0 when none).</summary>
		public int DataOffset;
	}

	/// <summary>A unit of a track header: a named group of segments ("RIG_SKL_000_WAIST"; StrCode32 of the name).</summary>
	public sealed class GaniTrackUnit
	{
		/// <summary>StrCode32 of the unit's name: "RIG_" plus the rig unit's bone ("RIG_ROOT" for root motion).</summary>
		public uint NameHash;

		public GaniUnitFlags Flags;

		public readonly List<GaniSegmentLayout> Segments = new List<GaniSegmentLayout>();
	}

	/// <summary>
	/// A gani track header (TrackHeader): units, each with its segments, plus the frame count. In a GANI1 clip it carries
	/// the data offsets; an MTAR2 archive keeps one without data as the layout every GANI2 clip shares.
	/// </summary>
	public sealed class GaniTrackHeader
	{
		public int SegmentCount;
		public int Id;
		public int FrameCount;

		/// <summary>The stored frame-rate byte. Every MGSV file has 5; it is not a frame rate in frames per second.</summary>
		public int FrameRateCode;

		public readonly List<GaniTrackUnit> Units = new List<GaniTrackUnit>();

		/// <summary>Reads a TrackHeader at <paramref name="offset"/>; with <paramref name="withData"/> the segment data offsets are kept.</summary>
		public static GaniTrackHeader Read( ReadOnlySpan<byte> data, int offset, bool withData )
		{
			var header = new GaniTrackHeader();
			int unitCount = I32( data, offset );
			header.SegmentCount = I32( data, offset + 4 );
			header.Id = U16( data, offset + 8 );
			header.FrameCount = I32( data, offset + 12 );
			header.FrameRateCode = data[offset + 16];
			if ( unitCount < 0 || unitCount > 4096 ) throw new InvalidDataException( $"track header with {unitCount} units" );

			for ( int u = 0; u < unitCount; u++ )
			{
				int unitOffset = offset + I32( data, offset + 20 + 4 * u );
				var unit = new GaniTrackUnit
				{
					NameHash = (uint)I32( data, unitOffset ),
					Flags = (GaniUnitFlags)data[unitOffset + 5],
				};
				int segmentCount = data[unitOffset + 4];
				for ( int s = 0; s < segmentCount; s++ )
				{
					int at = unitOffset + 8 + 8 * s;
					int dataOffset = I32( data, at );
					byte typeAndNext = data[at + 6];
					unit.Segments.Add( new GaniSegmentLayout
					{
						DataOffset = withData && dataOffset != 0 ? at + dataOffset : 0,
						Id = (short)U16( data, at + 4 ),
						Type = (GaniSegmentType)(typeAndNext & 0xF),
						BitSize = data[at + 7],
					} );
				}
				header.Units.Add( unit );
			}
			return header;
		}

		internal static int I32( ReadOnlySpan<byte> data, int offset ) => BitConverter.ToInt32( data.Slice( offset, 4 ) );
		internal static int U16( ReadOnlySpan<byte> data, int offset ) => data[offset] | data[offset + 1] << 8;
	}

	/// <summary>One unit of a decoded clip: its layout and one curve per segment (null when the clip leaves it out).</summary>
	public sealed class GaniUnit
	{
		public GaniTrackUnit Layout;
		public GaniUnitFlags Flags;
		public GaniCurve[] Curves;

		public uint NameHash => Layout.NameHash;
	}

	/// <summary>
	/// One animation clip ("gani") from an .mtar: the rig units' curves over <see cref="FrameCount"/> frames. Animated
	/// curves have keys from frame 0 to <see cref="FrameCount"/> inclusive.
	/// </summary>
	public sealed class GaniClip
	{
		/// <summary>PathCode64 of the clip's path (with the .gani extension id in the top bits), as the archive lists it.</summary>
		public ulong PathHash;

		/// <summary>1 for the FoxData-based clips (Ground Zeroes, TPP facial archives), 2 for TPP's compact clips.</summary>
		public int Format;

		public int FrameCount;

		public readonly List<GaniUnit> Units = new List<GaniUnit>();

		/// <summary>GANI2 slope parameters (StrCode32 name, value): SLOPE_ANGLE, SLOPE_DIR.</summary>
		public readonly List<KeyValuePair<uint, float>> Parameters = new List<KeyValuePair<uint, float>>();

		/// <summary>True when every animated unit carries the loop flag.</summary>
		public bool Looping
		{
			get
			{
				bool any = false;
				foreach ( var unit in Units )
				{
					if ( (unit.Flags & GaniUnitFlags.Static) != 0 ) continue;
					if ( (unit.Flags & GaniUnitFlags.Loop) == 0 ) return false;
					any = true;
				}
				return any;
			}
		}

		public override string ToString() => $"gani{Format} {PathHash:x16}: {FrameCount} frames, {Units.Count} units";

		/// <summary>
		/// Reads a compact (GANI2) clip at <paramref name="offset"/>, laid out by the archive's shared
		/// <paramref name="layout"/>: frame count, parameters, a flags byte per unit, then one (bit size, data offset)
		/// word per segment, offsets relative to the word.
		/// </summary>
		public static GaniClip ReadGani2( ReadOnlySpan<byte> data, int offset, GaniTrackHeader layout, ulong pathHash )
		{
			var clip = new GaniClip { PathHash = pathHash, Format = 2, FrameCount = GaniTrackHeader.I32( data, offset ) };
			int parameterCount = data[offset + 5];
			int at = offset + 8;
			for ( int i = 0; i < parameterCount; i++, at += 8 )
				clip.Parameters.Add( new KeyValuePair<uint, float>( (uint)GaniTrackHeader.I32( data, at ), BitConverter.ToSingle( data.Slice( at + 4, 4 ) ) ) );

			int flagsAt = at;
			at = (at + layout.Units.Count + 3) & ~3;
			int segment = 0;
			for ( int u = 0; u < layout.Units.Count; u++ )
			{
				var unitLayout = layout.Units[u];
				var flags = (GaniUnitFlags)data[flagsAt + u];
				var unit = new GaniUnit { Layout = unitLayout, Flags = flags, Curves = new GaniCurve[unitLayout.Segments.Count] };
				for ( int s = 0; s < unitLayout.Segments.Count; s++, segment++ )
				{
					int wordAt = at + 4 * segment;
					uint word = (uint)GaniTrackHeader.I32( data, wordAt );
					int dataOffset = (int)(word >> 8);
					if ( dataOffset == 0 ) continue;
					unit.Curves[s] = GaniCurveReader.Read( data, wordAt + dataOffset, unitLayout.Segments[s].Type, (int)(word & 0xFF),
						(flags & GaniUnitFlags.Static) != 0, clip.FrameCount );
				}
				clip.Units.Add( unit );
			}
			return clip;
		}

		/// <summary>
		/// Reads a FoxData-based (GANI1) clip at <paramref name="offset"/>: a node tree (ROOT, MOTION, ...) whose "UNIT" node
		/// holds the rig units' track header with its data. Clips without one (facial-only, shader-only) come back with no units.
		/// </summary>
		public static GaniClip ReadGani1( ReadOnlySpan<byte> data, int offset, ulong pathHash )
		{
			var clip = new GaniClip { PathHash = pathHash, Format = 1 };
			int nodesOffset = GaniTrackHeader.I32( data, offset + 4 );
			var tracks = FindNode( data, offset + nodesOffset, UnitNode, 0 );
			if ( tracks < 0 ) return clip;

			var header = GaniTrackHeader.Read( data, tracks, true );
			clip.FrameCount = header.FrameCount;
			foreach ( var unitLayout in header.Units )
			{
				var unit = new GaniUnit { Layout = unitLayout, Flags = unitLayout.Flags, Curves = new GaniCurve[unitLayout.Segments.Count] };
				for ( int s = 0; s < unitLayout.Segments.Count; s++ )
				{
					var segment = unitLayout.Segments[s];
					if ( segment.DataOffset == 0 ) continue;
					unit.Curves[s] = GaniCurveReader.Read( data, segment.DataOffset, segment.Type, segment.BitSize,
						(unitLayout.Flags & GaniUnitFlags.Static) != 0, clip.FrameCount );
				}
				clip.Units.Add( unit );
			}
			return clip;
		}

		/// <summary>StrCode32 of "UNIT": the node holding a GANI1 clip's rig units.</summary>
		public const uint UnitNode = 3337172921;

		// FoxData node: name (hash, string offset), flags, data offset, data size, parent, child, previous, next, parameters.
		// Returns the absolute offset of the first node named nameHash's data (depth-first), or -1.
		static int FindNode( ReadOnlySpan<byte> data, int node, uint nameHash, int depth )
		{
			if ( depth > 16 ) return -1;
			for ( int guard = 0; guard < 4096 && node > 0 && node + 40 <= data.Length; guard++ )
			{
				uint name = (uint)GaniTrackHeader.I32( data, node );
				int dataOffset = GaniTrackHeader.I32( data, node + 12 );
				int child = GaniTrackHeader.I32( data, node + 24 );
				int next = GaniTrackHeader.I32( data, node + 32 );
				if ( name == nameHash && dataOffset != 0 ) return node + dataOffset;
				if ( child != 0 )
				{
					int found = FindNode( data, node + child, nameHash, depth + 1 );
					if ( found >= 0 ) return found;
				}
				if ( next == 0 ) break;
				node += next;
			}
			return -1;
		}
	}
}
