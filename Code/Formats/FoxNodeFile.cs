// Layout from the game files, checked against kapuragu/FoxEngineTemplates (MIT): common/FoxData_common.bt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>One node of a <see cref="FoxNodeFile"/>.</summary>
	public sealed class FoxNode
	{
		/// <summary>The node's name, or null when the file stores only its hash.</summary>
		public string Name;

		public uint NameHash;
		public uint Flags;

		/// <summary>Where the node's data starts in the file; 0 when it has none.</summary>
		public int DataOffset;

		/// <summary>The data's size as stored (too big on some version 3 terrain nodes).</summary>
		public int DataSize;

		/// <summary>Number parameters by name (unsigned ones as they are).</summary>
		public readonly Dictionary<string, double> Parameters = new Dictionary<string, double>();

		public override string ToString() => $"{Name ?? NameHash.ToString( "x8" )} @{DataOffset}+{DataSize}";
	}

	/// <summary>
	/// The node tree terrain (.htre, .tre2) and collision (.geom) files share, little-endian: a 32-byte header (version,
	/// offset of the first node, file size, name, flags), then 48-byte nodes whose offsets (data, parent, child, previous,
	/// next, parameters) count from the node itself, 0 for none. The links of version 3 terrain tiles are inconsistent, so
	/// nodes are listed flat, each once, by following "next" and "child".
	/// </summary>
	public sealed class FoxNodeFile
	{
		const int HeaderSize = 32, NodeSize = 48, MostNodes = 65536;

		public uint Version;

		/// <summary>Every node, in the order found.</summary>
		public readonly List<FoxNode> Nodes = new List<FoxNode>();

		public static FoxNodeFile Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < HeaderSize ) throw new InvalidDataException( "FoxData header is truncated" );
			var file = new FoxNodeFile { Version = U32( data, 0 ) };
			uint first = U32( data, 4 ), size = U32( data, 8 );
			if ( size != data.Length ) throw new InvalidDataException( $"FoxData says it is {size} bytes, but is {data.Length}" );
			if ( first == 0 ) return file;

			var waiting = new Stack<int>();
			var seen = new HashSet<int>();
			waiting.Push( checked( (int)first ) );
			while ( waiting.Count > 0 )
			{
				int at = waiting.Pop();
				if ( !seen.Add( at ) ) continue;
				if ( seen.Count > MostNodes ) throw new InvalidDataException( "FoxData has too many nodes" );
				Check( data, at, NodeSize );
				var node = new FoxNode { NameHash = U32( data, at ), Name = Text( data, at ), Flags = U32( data, at + 8 ), DataSize = I32( data, at + 16 ) };
				int offset = I32( data, at + 12 ), child = I32( data, at + 24 ), next = I32( data, at + 32 ), parameters = I32( data, at + 36 );
				if ( offset != 0 )
				{
					node.DataOffset = at + offset;
					Check( data, node.DataOffset, 0 );
				}
				if ( parameters != 0 ) ReadParameters( data, at + parameters, node );
				file.Nodes.Add( node );
				if ( child != 0 ) waiting.Push( at + child );
				if ( next != 0 ) waiting.Push( at + next );
			}
			return file;
		}

		/// <summary>The first node with this name, or null.</summary>
		public FoxNode Find( string name ) => Nodes.Find( n => n.Name == name );

		static void ReadParameters( ReadOnlySpan<byte> data, int at, FoxNode node )
		{
			for ( int count = 0; ; count++ )
			{
				if ( count > 256 ) throw new InvalidDataException( "FoxData parameter chain doesn't end" );
				Check( data, at, 16 );
				int type = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at ) ), step = BinaryPrimitives.ReadInt16LittleEndian( data.Slice( at + 2 ) );
				string name = Text( data, at + 4 );
				if ( name != null && type != 1 ) node.Parameters[name] = type == 2 ? BinaryPrimitives.ReadSingleLittleEndian( data.Slice( at + 12 ) ) : U32( data, at + 12 );
				if ( step == 0 ) return;
				at += step;
			}
		}

		/// <summary>The text of a (hash, string offset) pair, the offset counting from the pair; null when there is none.</summary>
		static string Text( ReadOnlySpan<byte> data, int pair )
		{
			int offset = I32( data, pair + 4 );
			if ( offset == 0 ) return null;
			int at = pair + offset;
			if ( at < 0 || at >= data.Length ) return null;
			int length = data.Slice( at ).IndexOf( (byte)0 );
			return length <= 0 ? null : Encoding.UTF8.GetString( data.Slice( at, length ) );
		}

		internal static void Check( ReadOnlySpan<byte> data, long at, long size )
		{
			if ( at < 0 || size < 0 || at + size > data.Length ) throw new InvalidDataException( $"offset {at} (+{size}) is outside the {data.Length}-byte file" );
		}

		static uint U32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( at ) );
		static int I32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.Slice( at ) );
	}
}
