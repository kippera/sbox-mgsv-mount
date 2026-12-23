namespace FoxEngine.Formats
{
	using System;
	using System.Buffers.Binary;
	using System.Collections.Generic;
	using System.IO;
	using System.Numerics;

	/// <summary>One effect of a <see cref="FxLocatorFile"/>, in Fox's axes and metres.</summary>
	public struct FxPlace
	{
		/// <summary>The .vfx by <see cref="Hashing.HashFileNameWithExtension"/>.</summary>
		public ulong Effect;
		public Vector3 Position, Scale;
		public Quaternion Rotation;
	}

	/// <summary>
	/// The effects a level of The Phantom Pain places (.vfxlb, named by an FxLocatorArrayData). Each entry leaves out the
	/// scale or the turn it hasn't got. Groups follow the entries; scripts switch those with a name, the others only give their
	/// members settings (which aren't read).
	/// </summary>
	public static class FxLocatorFile
	{
		const uint NoScale = 0x100, NoTurn = 0x200, Named = 0x10;

		/// <param name="grouped">Gets the numbers of the entries that belong to a group with a name.</param>
		public static List<FxPlace> Read( ReadOnlySpan<byte> data, HashSet<int> grouped = null )
		{
			if ( data.Length < 10 || data[0] != 'V' || data[1] != 'F' || data[2] != 'X' || data[3] != 'L' || data[4] != 'B' ) throw new InvalidDataException( "not a list of effects" );
			int count = U16( data, 6 ), groups = U16( data, 8 ), start = 10 + (count + groups) * 4;
			var result = new List<FxPlace>( count );
			for ( int i = 0; i < count; i++ )
			{
				int at = checked( start + (int)U32( data, 10 + i * 4 ) );
				uint flags = U32( data, at + 8 );
				var place = new FxPlace { Effect = U32( data, at ) | (ulong)U32( data, at + 4 ) << 32, Scale = Vector3.One, Rotation = Quaternion.Identity };
				at += 16;
				if ( (flags & NoScale) == 0 )
				{
					place.Scale = Vector( data, at );
					at += 12;
				}
				if ( (flags & NoTurn) == 0 )
				{
					place.Rotation = Quaternion.Normalize( new Quaternion( Vector( data, at ), F32( data, at + 12 ) ) );
					at += 16;
				}
				place.Position = Vector( data, at );
				result.Add( place );
			}
			for ( int i = 0; grouped != null && i < groups; i++ )
			{
				// 28 bytes, the name's hash, then how many and which
				int at = checked( start + (int)U32( data, 10 + (count + i) * 4 ) );
				if ( (U32( data, at + 8 ) & Named) == 0 ) continue;
				at += 32;
				int members = U16( data, at );
				for ( int m = 0; m < members; m++ ) grouped.Add( U16( data, at + 2 + m * 2 ) );
			}
			return result;
		}

		static ushort U16( ReadOnlySpan<byte> data, int at ) => at >= 0 && at + 2 <= data.Length ? BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at ) ) : throw new InvalidDataException( "the list of effects is cut short" );
		static uint U32( ReadOnlySpan<byte> data, int at ) => at >= 0 && at + 4 <= data.Length ? BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( at ) ) : throw new InvalidDataException( "the list of effects is cut short" );
		static float F32( ReadOnlySpan<byte> data, int at ) => BitConverter.Int32BitsToSingle( (int)U32( data, at ) );
		static Vector3 Vector( ReadOnlySpan<byte> data, int at ) => new Vector3( F32( data, at ), F32( data, at + 4 ), F32( data, at + 8 ) );
	}
}
