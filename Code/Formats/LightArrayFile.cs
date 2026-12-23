// Layout checked against kapuragu/FoxEngineTemplates (MIT): grxla.bt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>One placed lamp of a level.</summary>
	public sealed class MapLight
	{
		public string Name;

		/// <summary>A cone; otherwise it shines all round.</summary>
		public bool Spot;

		public bool Enabled, CastsShadow;

		/// <summary>Fox world position (metres) and, for a spot, the direction it shines.</summary>
		public Vector3 Position, Direction;

		/// <summary>Metres it reaches, and metres within which it doesn't grow brighter.</summary>
		public float OuterRange, InnerRange;

		/// <summary>Full angles in degrees: the edge of the light, and the part at full strength.</summary>
		public float OuterAngle, InnerAngle;

		/// <summary>Linear red, green, blue.</summary>
		public Vector3 Color;

		/// <summary>Kelvin.</summary>
		public float Temperature;

		public float Lumen;
	}

	/// <summary>
	/// A level's baked light list (.grxla): "FGxL", then entries of a four-letter type and a size. Point ("PL02") and spot
	/// ("SL02") lights are read, light probes ("EP00") and the rest are stepped over.
	/// </summary>
	public static class LightArrayFile
	{
		public static List<MapLight> Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < 16 || U32( data, 0 ) != 0x4C784746 ) throw new InvalidDataException( "not a light array" );
			var lights = new List<MapLight>();
			for ( int at = checked( (int)U32( data, 8 ) ); at + 8 <= data.Length; )
			{
				uint type = U32( data, at );
				if ( type == 0 ) break;
				int size = checked( (int)U32( data, at + 4 ) );
				if ( size < 8 ) throw new InvalidDataException( "light array entry has no size" );
				FoxNodeFile.Check( data, at, size );
				var entry = data.Slice( at, size );
				if ( type is 0x32304C50 or 0x33304C50 ) lights.Add( Point( entry ) );
				else if ( type is 0x32304C53 or 0x33304C53 ) lights.Add( Spot( entry ) );
				at += size;
			}
			return lights;
		}

		static MapLight Point( ReadOnlySpan<byte> e ) => new MapLight
		{
			Name = Name( e ), Enabled = (U32( e, 0x18 ) & 1) != 0, CastsShadow = (U32( e, 0x18 ) & 2) != 0,
			Position = Vector( e, 0x24 ), OuterRange = Half( e, 0x30 ), InnerRange = Half( e, 0x32 ), Color = new Vector3( Half( e, 0x36 ), Half( e, 0x38 ), Half( e, 0x3A ) ),
			Temperature = Half( e, 0x3E ), Lumen = F32( e, 0x44 ),
		};

		static MapLight Spot( ReadOnlySpan<byte> e ) => new MapLight
		{
			Name = Name( e ), Spot = true, Enabled = (U32( e, 0x18 ) & 1) != 0, CastsShadow = (U32( e, 0x18 ) & 2) != 0,
			Position = Vector( e, 0x24 ), OuterRange = Half( e, 0x4C ), InnerRange = Half( e, 0x4E ),
			Direction = Vector3.Normalize( Vector3.Transform( -Vector3.UnitY, new Quaternion( F32( e, 0x3C ), F32( e, 0x40 ), F32( e, 0x44 ), F32( e, 0x48 ) ) ) ),
			OuterAngle = Half( e, 0x50 ), InnerAngle = Half( e, 0x52 ), Color = new Vector3( Half( e, 0x58 ), Half( e, 0x5A ), Half( e, 0x5C ) ),
			Temperature = Half( e, 0x60 ), Lumen = F32( e, 0x64 ),
		};

		static string Name( ReadOnlySpan<byte> e )
		{
			uint offset = U32( e, 0x10 );
			if ( offset == 0 || 0x10 + offset >= e.Length ) return null;
			var text = e.Slice( 0x10 + (int)offset );
			int length = text.IndexOf( (byte)0 );
			return Encoding.UTF8.GetString( length < 0 ? text : text.Slice( 0, length ) );
		}

		static Vector3 Vector( ReadOnlySpan<byte> e, int at ) => new Vector3( F32( e, at ), F32( e, at + 4 ), F32( e, at + 8 ) );
		static uint U32( ReadOnlySpan<byte> e, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( e.Slice( at ) );
		static float F32( ReadOnlySpan<byte> e, int at ) => BinaryPrimitives.ReadSingleLittleEndian( e.Slice( at ) );

		/// <summary>The game's half floats: the top exponent is an ordinary number, not infinity.</summary>
		static float Half( ReadOnlySpan<byte> e, int at )
		{
			int bits = BinaryPrimitives.ReadUInt16LittleEndian( e.Slice( at ) );
			int exponent = bits >> 10 & 31, fraction = bits & 1023;
			float value = exponent == 0 ? fraction * MathF.Pow( 2, -24 ) : (1 + fraction / 1024f) * MathF.Pow( 2, exponent - 15 );
			return (bits & 0x8000) != 0 ? -value : value;
		}
	}
}
