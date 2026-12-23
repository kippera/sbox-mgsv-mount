// Layouts checked against kapuragu/FoxEngineTemplates (MIT): obr.bt, lba.bt; and against the ground of Ground Zeroes' gntn.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>How a plant moves in the wind, and how far off it is still drawn (metres; 0 always).</summary>
	public sealed class MapSway
	{
		/// <summary>Metres its top goes to a side, and how often a second.</summary>
		public float Metres, Speed;

		public float Reach;

		public static MapSway Of( FoxDataEntity brush )
		{
			switch ( brush.ClassName )
			{
				// The game's own numbers for these; for the others, which it bends by other means, ours
				case "TppObjectBrushPluginFlutteringGrass": return new MapSway { Metres = brush.GetValue( "windAmplitude", 0.1f ), Speed = brush.GetValue( "baseCycleSpeedRate", 1f ), Reach = 90 };
				case "TppObjectBrushPluginBush":
				case "TppObjectBrushPluginBushComposite": return new MapSway { Metres = 0.05f, Speed = 0.6f };
				case "TppObjectBrushPluginSkeletonModel": return new MapSway { Metres = 0.3f, Speed = 0.25f };
				// Stones, mostly; the smallest are pebbles
				default: return new MapSway { Reach = brush.GetValue( "maxSize", 1f ) < 0.6f ? 50 : 0 };
			}
		}
	}

	/// <summary>
	/// What was painted over a level by the thousand (.obr): grass, bushes, trees and stones. Each names a "plugin" of the
	/// ObjectBrush entity, which has the model.
	/// </summary>
	public static class ObjectBrushFile
	{
		public struct Item
		{
			/// <summary>Fox metres.</summary>
			public Vector3 Position;
			public Quaternion Rotation;
			public int Plugin;

			/// <summary>From the plugin's smallest size (0) to its largest (1).</summary>
			public float Size;
		}

		const int Stride = 24;

		// height, x and z from the middle of the item's block in 1/255 m, a turn in halves, the block (row by row), the
		// plugin, the size, then a number of its own
		public static List<Item> Read( ReadOnlySpan<byte> data ) => Read( data, null );

		/// <param name="grid">For the plants of one square of an open world (.obrb), which doesn't say how the world is cut: columns, rows and the metres across a square.</param>
		public static List<Item> Read( ReadOnlySpan<byte> data, (int Columns, int Rows, float Size)? grid )
		{
			var file = FoxNodeFile.Read( data );
			var node = file.Nodes.Find( n => n.Parameters.ContainsKey( "numObjects" ) ) ?? throw new InvalidDataException( "no objects in the brush file" );
			int count = (int)node.Parameters["numObjects"], columns = grid?.Columns ?? (int)node.Parameters["numBlocksW"], rows = grid?.Rows ?? (int)node.Parameters["numBlocksH"];
			float width = grid?.Size ?? (float)node.Parameters["blockSizeW"], height = grid?.Size ?? (float)node.Parameters["blockSizeH"];
			if ( columns <= 0 || node.DataOffset + (long)count * Stride > data.Length ) throw new InvalidDataException( $"{count} brush objects don't fit the file" );
			var result = new List<Item>( count );
			for ( int i = 0; i < count; i++ )
			{
				var item = data.Slice( node.DataOffset + i * Stride, Stride );
				float Half( int at, ReadOnlySpan<byte> from ) => (float)BitConverter.UInt16BitsToHalf( BinaryPrimitives.ReadUInt16LittleEndian( from.Slice( at ) ) );
				int block = BinaryPrimitives.ReadUInt16LittleEndian( item.Slice( 16 ) );
				var turn = new Quaternion( Half( 8, item ), Half( 10, item ), Half( 12, item ), Half( 14, item ) );
				result.Add( new Item
				{
					Position = new Vector3(
						(block % columns - (columns - 1) / 2f) * width + BinaryPrimitives.ReadInt16LittleEndian( item.Slice( 4 ) ) / 255f,
						BinaryPrimitives.ReadSingleLittleEndian( item ),
						(block / columns - (rows - 1) / 2f) * height + BinaryPrimitives.ReadInt16LittleEndian( item.Slice( 6 ) ) / 255f ),
					Rotation = turn.LengthSquared() > 0.01f ? Quaternion.Normalize( turn ) : Quaternion.Identity,
					Plugin = item[18], Size = item[19] / 255f,
				} );
			}
			return result;
		}
	}

	/// <summary>A list of places (.lba) where one thing stands: barricades, agaves.</summary>
	public static class LocatorFile
	{
		// count, flags (1: a scale each, 2: a name each), 8 bytes, then place, turn and with 1 scale, 16 bytes each. What follows can be left
		// over from a longer list, so the count decides
		public static List<Matrix4x4> Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < 16 ) throw new InvalidDataException( "the list of places is cut short" );
			uint count = BinaryPrimitives.ReadUInt32LittleEndian( data ), flags = BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( 4 ) );
			int size = (flags & 1) != 0 ? 48 : 32;
			if ( 16 + (long)count * size > data.Length ) throw new InvalidDataException( $"{count} places don't fit the list" );
			var result = new List<Matrix4x4>( (int)count );
			for ( int i = 0; i < count; i++ )
			{
				var at = data.Slice( 16 + i * size, size );
				var turn = new Quaternion( Single( at, 16 ), Single( at, 20 ), Single( at, 24 ), Single( at, 28 ) );
				var scale = Vector3.One;
				if ( (flags & 1) != 0 ) scale = Vector( at.Slice( 32 ) );
				result.Add( Matrix4x4.CreateScale( scale ) * Matrix4x4.CreateFromQuaternion( Quaternion.Normalize( turn ) ) * Matrix4x4.CreateTranslation( Vector( at ) ) );
			}
			return result;
		}

		static float Single( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.Slice( at ) );
		static Vector3 Vector( ReadOnlySpan<byte> data ) => new Vector3( Single( data, 0 ), Single( data, 4 ), Single( data, 8 ) );
	}
}
