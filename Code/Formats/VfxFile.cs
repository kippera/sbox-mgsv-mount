using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>One property of a node: a list of values of one size (or strings).</summary>
	public sealed class VfxProperty
	{
		/// <summary>Bytes per value, or 0 for strings.</summary>
		public int ElementSize;

		/// <summary>The values' bytes, back to back (empty for strings).</summary>
		public byte[] Data = Array.Empty<byte>();

		/// <summary>The values, when they are strings.</summary>
		public string[] Strings = Array.Empty<string>();

		/// <summary>How many values it holds.</summary>
		public int Count => ElementSize == 0 ? Strings.Length : Data.Length / Math.Max( 1, ElementSize );
	}

	/// <summary>One node of an effect graph: its class and its properties (see <see cref="VfxNodeTypes"/>).</summary>
	public sealed class VfxNode
	{
		public int Index;
		public ulong TypeHash;
		public VfxNodeType Type;
		public VfxProperty[] Properties = Array.Empty<VfxProperty>();

		public string TypeName => Type?.Name ?? "0x" + TypeHash.ToString( "x12" );
		public VfxNodeRole Role => Type?.Role ?? VfxNodeRole.Unknown;

		/// <summary>How many values property <paramref name="property"/> holds (0 when it doesn't exist).</summary>
		public int Count( int property ) => property < Properties.Length ? Properties[property].Count : 0;

		ReadOnlySpan<byte> Value( int property, int index, int size )
		{
			if ( property >= Properties.Length ) return default;
			var p = Properties[property];
			if ( p.ElementSize < size || index >= p.Count ) return default;
			return p.Data.AsSpan( index * p.ElementSize, size );
		}

		public float Float( int property, int index = 0, float fallback = 0f )
		{
			var v = Value( property, index, 4 );
			return v.Length == 4 ? BinaryPrimitives.ReadSingleLittleEndian( v ) : fallback;
		}

		public int Int( int property, int index = 0, int fallback = 0 )
		{
			var v = Value( property, index, 4 );
			return v.Length == 4 ? BinaryPrimitives.ReadInt32LittleEndian( v ) : fallback;
		}

		public bool Bool( int property, int index = 0 )
		{
			var v = Value( property, index, 1 );
			return v.Length == 1 && v[0] != 0;
		}

		public ulong UInt64( int property, int index = 0 )
		{
			var v = Value( property, index, 8 );
			return v.Length == 8 ? BinaryPrimitives.ReadUInt64LittleEndian( v ) : 0;
		}

		public Vector4 Vector( int property, int index = 0 )
		{
			var v = Value( property, index, 16 );
			if ( v.Length != 16 ) return default;
			return new Vector4( BinaryPrimitives.ReadSingleLittleEndian( v ), BinaryPrimitives.ReadSingleLittleEndian( v.Slice( 4 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( v.Slice( 8 ) ), BinaryPrimitives.ReadSingleLittleEndian( v.Slice( 12 ) ) );
		}

		public string String( int property, int index = 0 )
		{
			if ( property >= Properties.Length ) return null;
			var p = Properties[property];
			return p.ElementSize == 0 && index < p.Strings.Length ? p.Strings[index] : null;
		}

		/// <summary>Every string the node holds (texture paths, sound events, receive names).</summary>
		public IEnumerable<string> AllStrings()
		{
			foreach ( var p in Properties )
				foreach ( var s in p.Strings )
					if ( !string.IsNullOrEmpty( s ) ) yield return s;
		}

		public override string ToString() => $"{Index} {TypeName}";
	}

	/// <summary>
	/// A link between two nodes: the output <see cref="FromPort"/> of <see cref="From"/> feeds input <see cref="ToPort"/> of
	/// <see cref="To"/>. The port type bytes are 2 throughout both games.
	/// </summary>
	public struct VfxEdge
	{
		public int From, To;
		public byte FromPortType, FromPort, ToPortType, ToPort;

		public override string ToString() => $"{From}.{FromPort} -> {To}.{ToPort}";
	}

	/// <summary>A named variation: pairs of 16-bit values (what they switch isn't worked out; kept for completeness).</summary>
	public sealed class VfxVariation
	{
		public uint NameHash;
		public (ushort, ushort)[] Pairs = Array.Empty<(ushort, ushort)>();
	}

	/// <summary>
	/// A Fox Engine particle effect (.vfx): a graph of nodes. Little-endian:
	/// <list type="bullet">
	/// <item>"vfx", u16 version (2; Ground Zeroes' are 0, see <see cref="VfxNodeType.Older"/>), u16 node count, u16 edge count, u16 variation count, u32 (unknown), then:</item>
	/// <item>each node: u64 class hash (low 48 bits of the class name's StrCode64), then its properties in the class's
	/// fixed order, each a u8 count and that many values of the class's size for it; a string is u16 length, the bytes and
	/// a 0 (see <see cref="VfxNodeTypes"/>)</item>
	/// <item>each edge: from and to node index (u8 each, u16 each when there are 255 nodes or more), then from-port type,
	/// from-port, to-port type, to-port (a byte each)</item>
	/// <item>each variation: u32 name hash, u32 pair count, pairs of u16</item>
	/// </list>
	/// Node 0 is the FxModuleGraph; its inputs are the shapes and program effects.
	/// </summary>
	public sealed class VfxFile
	{
		public int Version;
		public uint HeaderValue;
		public readonly List<VfxNode> Nodes = new List<VfxNode>();
		public readonly List<VfxEdge> Edges = new List<VfxEdge>();
		public readonly List<VfxVariation> Variations = new List<VfxVariation>();

		/// <summary>The FxModuleGraph (normally node 0), or null.</summary>
		public VfxNode Graph => Nodes.Find( n => n.TypeName == "FxModuleGraph" );

		/// <summary>Reads an effect. Throws <see cref="InvalidDataException"/> on a node class with no known layout or data that doesn't add up.</summary>
		public static VfxFile Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < 0x0F || data[0] != (byte)'v' || data[1] != (byte)'f' || data[2] != (byte)'x' )
				throw new InvalidDataException( "not a vfx file" );
			var file = new VfxFile
			{
				Version = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( 3 ) ),
				HeaderValue = BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( 0x0B ) ),
			};
			int nodeCount = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( 5 ) );
			int edgeCount = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( 7 ) );
			int variationCount = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( 9 ) );
			int o = 0x0F;
			try
			{
				for ( int i = 0; i < nodeCount; i++ )
				{
					ulong hash = BinaryPrimitives.ReadUInt64LittleEndian( data.Slice( o ) );
					o += 8;
					var type = VfxNodeTypes.Find( hash & 0xFFFFFFFFFFFFUL );
					if ( type == null ) throw new InvalidDataException( $"node {i}: unknown class 0x{hash:x12} at 0x{o - 8:x}" );
					var node = new VfxNode { Index = i, TypeHash = hash, Type = type, Properties = new VfxProperty[type.Layout.Length] };
					var older = file.Version == 0 ? type.Older : null;
					if ( older != null )
						for ( int p = 0; p < type.Layout.Length; p++ ) node.Properties[p] = new VfxProperty { ElementSize = type.Layout[p] };
					for ( int k0 = 0; k0 < ( older?.Length ?? type.Layout.Length ); k0++ )
					{
						int p = older != null ? older[k0].Property : k0;
						int count = data[o++];
						int size = older != null ? older[k0].Size : type.Layout[p];
						var property = new VfxProperty { ElementSize = size };
						if ( size == 0 )
						{
							property.Strings = new string[count];
							for ( int k = 0; k < count; k++ )
							{
								int length = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( o ) );
								property.Strings[k] = Encoding.UTF8.GetString( data.Slice( o + 2, length ) );
								o += length + 3;
							}
						}
						else
						{
							property.Data = data.Slice( o, count * size ).ToArray();
							o += count * size;
						}
						node.Properties[p] = property;
					}
					file.Nodes.Add( node );
				}

				bool wide = nodeCount >= 255;
				for ( int i = 0; i < edgeCount; i++ )
				{
					var edge = new VfxEdge();
					if ( wide )
					{
						edge.From = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( o ) );
						edge.To = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( o + 2 ) );
						o += 4;
					}
					else
					{
						edge.From = data[o];
						edge.To = data[o + 1];
						o += 2;
					}
					edge.FromPortType = data[o];
					edge.FromPort = data[o + 1];
					edge.ToPortType = data[o + 2];
					edge.ToPort = data[o + 3];
					o += 4;
					if ( edge.From >= nodeCount || edge.To >= nodeCount ) throw new InvalidDataException( $"edge {i} links a node that isn't there" );
					file.Edges.Add( edge );
				}

				for ( int i = 0; i < variationCount; i++ )
				{
					var variation = new VfxVariation { NameHash = BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( o ) ) };
					int pairs = (int)BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( o + 4 ) );
					o += 8;
					if ( pairs < 0 || pairs > ( data.Length - o ) / 4 ) throw new InvalidDataException( $"variation {i}: bad pair count {pairs}" );
					variation.Pairs = new (ushort, ushort)[pairs];
					for ( int k = 0; k < pairs; k++ )
					{
						variation.Pairs[k] = (BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( o ) ), BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( o + 2 ) ));
						o += 4;
					}
					file.Variations.Add( variation );
				}
			}
			catch ( ArgumentOutOfRangeException )
			{
				throw new InvalidDataException( $"vfx data ends early (at 0x{o:x} of 0x{data.Length:x})" );
			}
			catch ( IndexOutOfRangeException )
			{
				throw new InvalidDataException( $"vfx data ends early (at 0x{o:x} of 0x{data.Length:x})" );
			}
			if ( o != data.Length ) throw new InvalidDataException( $"vfx data has {data.Length - o} bytes left over" );
			return file;
		}
	}
}
