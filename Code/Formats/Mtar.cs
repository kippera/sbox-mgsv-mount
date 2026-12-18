// Layout ported from kapuragu/FoxEngineTemplates (MIT): mtar.bt (MtarHeader, MtarTableList, MtarTableList2,
// MtarMiniDataNode) and mtard.bt.

using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>One clip listed by an .mtar.</summary>
	public sealed class MtarEntry
	{
		/// <summary>PathCode64 of the clip's .gani path (top 13 bits: the extension id).</summary>
		public ulong PathHash;

		/// <summary>Absolute offset of the clip (GANI2: its unit tracks; GANI1: its FoxData header).</summary>
		public int Offset;

		/// <summary>Size in bytes of the clip's unit tracks (as stored: multiples of 16).</summary>
		public int Size;

		/// <summary>GANI2: offset of the motion-point tracks, relative to the clip, or 0.</summary>
		public int MotionPointOffset;

		/// <summary>GANI2: absolute offset of the motion events, or 0.</summary>
		public int EventsOffset;
	}

	/// <summary>
	/// A motion archive (.mtar): many animation clips for one rig. TPP's archives ("MTAR2", flag 0x1000) share one track
	/// layout in a common block and store compact GANI2 clips; Ground Zeroes' (and TPP's facial ones) store FoxData GANI1
	/// clips that each carry their own layout. Read side only: <see cref="ReadClip"/> decodes the rig unit curves; motion
	/// points, events and shader tracks are left alone.
	/// </summary>
	public sealed class MtarFile
	{
		public const ushort FlagCompact = 0x1000;
		public const ushort FlagSkeletonList = 0x4000;

		const uint LayoutNode = 1337830127;
		const uint SkeletonListNode = 2447659851;
		const uint MotionPointListNode = 999978884;

		/// <summary>The file read (kept for decoding clips on demand).</summary>
		public byte[] Data;

		public uint Version;
		public ushort Flags;

		/// <summary>Rig units and segments the clips are written for (as the rig's .frig counts them, or close: see MotionDecoder).</summary>
		public int UnitCount, SegmentCount;

		public int ShaderNodeCount, ShaderUnitCount, MotionPointUnitCount;

		public readonly List<MtarEntry> Entries = new List<MtarEntry>();

		/// <summary>The shared track layout of compact archives (no data), else null.</summary>
		public GaniTrackHeader Layout;

		/// <summary>StrCode32s of the skeletons listed in the common block (flag 0x4000), else empty.</summary>
		public readonly List<uint> Skeletons = new List<uint>();

		/// <summary>Motion points (name, parent) StrCode32s from the common block.</summary>
		public readonly List<KeyValuePair<uint, uint>> MotionPoints = new List<KeyValuePair<uint, uint>>();

		public bool IsCompact => (Flags & FlagCompact) != 0;

		public static MtarFile Read( byte[] data )
		{
			if ( data.Length < 32 ) throw new InvalidDataException( "too short for an mtar" );
			var span = (ReadOnlySpan<byte>)data;
			var file = new MtarFile
			{
				Data = data,
				Version = (uint)GaniTrackHeader.I32( span, 0 ),
				UnitCount = GaniTrackHeader.U16( span, 8 ),
				SegmentCount = GaniTrackHeader.U16( span, 10 ),
				ShaderNodeCount = GaniTrackHeader.U16( span, 12 ),
				ShaderUnitCount = GaniTrackHeader.U16( span, 14 ),
				MotionPointUnitCount = GaniTrackHeader.U16( span, 16 ),
				Flags = (ushort)GaniTrackHeader.U16( span, 18 ),
			};
			int count = GaniTrackHeader.I32( span, 4 );
			int common = GaniTrackHeader.I32( span, 20 );
			int stride = file.IsCompact ? 32 : 16;
			if ( count < 0 || 32 + (long)count * stride > data.Length ) throw new InvalidDataException( $"mtar lists {count} clips" );

			for ( int i = 0; i < count; i++ )
			{
				int at = 32 + i * stride;
				var entry = new MtarEntry
				{
					PathHash = BitConverter.ToUInt64( span.Slice( at, 8 ) ),
					Offset = GaniTrackHeader.I32( span, at + 8 ),
					Size = GaniTrackHeader.U16( span, at + 12 ) << 4,
				};
				if ( file.IsCompact )
				{
					entry.MotionPointOffset = GaniTrackHeader.U16( span, at + 14 ) << 4;
					entry.EventsOffset = GaniTrackHeader.I32( span, at + 24 );
				}
				if ( entry.Offset <= 0 || entry.Offset >= data.Length ) throw new InvalidDataException( $"clip {i} at {entry.Offset}" );
				file.Entries.Add( entry );
			}

			// Common block: a chain of (name, size, next, pad) nodes
			for ( int node = common, guard = 0; node > 0 && node + 16 <= data.Length && guard < 16; guard++ )
			{
				uint name = (uint)GaniTrackHeader.I32( span, node );
				int next = GaniTrackHeader.I32( span, node + 8 );
				int body = node + 16;
				if ( name == LayoutNode ) file.Layout = GaniTrackHeader.Read( span, body, false );
				else if ( name == SkeletonListNode )
				{
					int n = GaniTrackHeader.I32( span, body );
					for ( int i = 0; i < n; i++ ) file.Skeletons.Add( (uint)GaniTrackHeader.I32( span, body + 4 + 4 * i ) );
				}
				else if ( name == MotionPointListNode )
				{
					int n = GaniTrackHeader.I32( span, body );
					for ( int i = 0; i < n; i++ )
						file.MotionPoints.Add( new KeyValuePair<uint, uint>( (uint)GaniTrackHeader.I32( span, body + 4 + 8 * i ), (uint)GaniTrackHeader.I32( span, body + 8 + 8 * i ) ) );
				}
				if ( next == 0 ) break;
				node += next;
			}

			if ( file.IsCompact && file.Layout == null ) throw new InvalidDataException( "compact mtar without a track layout" );
			return file;
		}

		/// <summary>Decodes clip <paramref name="index"/>'s rig unit curves.</summary>
		public GaniClip ReadClip( int index )
		{
			var entry = Entries[index];
			return IsCompact
				? GaniClip.ReadGani2( Data, entry.Offset, Layout, entry.PathHash )
				: GaniClip.ReadGani1( Data, entry.Offset, entry.PathHash );
		}

		/// <summary>The index of the clip with this <see cref="ClipKey"/>, or -1.</summary>
		public int IndexOf( ulong clipKey, bool groundZeroes )
		{
			for ( int i = 0; i < Entries.Count; i++ )
				if ( ClipKey( Entries[i].PathHash, groundZeroes ) == clipKey ) return i;
			return -1;
		}

		/// <summary>The bits of a TPP clip's path hash that come from the path (the rest is the extension id).</summary>
		public const ulong PathMask = Hashing.PathMask | Hashing.MetaFlag;

		/// <summary>Ground Zeroes names clips by the older 48-bit hash; the top 16 bits hold a type id.</summary>
		public const ulong LegacyPathMask = 0xFFFFFFFFFFFF;

		/// <summary>
		/// The part of a stored clip hash that a path hashes to (see <see cref="HashClipPath"/>): TPP stores PathCode64 with
		/// the .gani extension id on top, Ground Zeroes the legacy 48-bit hash with a type id on top.
		/// </summary>
		public static ulong ClipKey( ulong storedHash, bool groundZeroes ) => storedHash & (groundZeroes ? LegacyPathMask : PathMask);

		/// <summary>The <see cref="ClipKey"/> of a clip path such as "/Assets/tpp/motion/SI_game/fani/bodies/enet/enetasr/enetasr_s_rdy_idl" (".gani" optional).</summary>
		public static ulong HashClipPath( string path, bool groundZeroes ) => groundZeroes
			? Hashing.HashFileNameLegacy( path ) & LegacyPathMask
			: Hashing.HashFileName( path ) & PathMask;

		/// <summary>
		/// Reads an .mtard: a 32-byte stub beside a player .mtar holding the archive's version, its size, the PathCode64 of
		/// its own path and its clip count (what the game streams). Returns false when the data isn't one.
		/// </summary>
		public static bool TryReadMtard( byte[] data, out uint version, out int mtarSize, out ulong mtarPath, out int clipCount )
		{
			version = 0; mtarSize = 0; mtarPath = 0; clipCount = 0;
			if ( data == null || data.Length != 32 ) return false;
			version = (uint)GaniTrackHeader.I32( data, 0 );
			mtarSize = GaniTrackHeader.I32( data, 4 );
			mtarPath = BitConverter.ToUInt64( data, 8 );
			clipCount = GaniTrackHeader.I32( data, 16 );
			return mtarSize > 32 && clipCount >= 0;
		}
	}
}
