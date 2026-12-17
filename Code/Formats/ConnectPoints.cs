// Layout from the game files, checked against kapuragu/FoxEngineTemplates (MIT): fcnp.bt and common/FoxData_common.bt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// One named connection point ("CNP_EYE", "CNP_RIGHT_HAND"): a spot on a model that other models (glasses, a held
	/// item), effects and sounds hang from. It rides on a parent bone, offset and turned from it.
	/// </summary>
	public sealed class ConnectPoint
	{
		/// <summary>The point's name ("CNP_EYE"), or "CNP_" plus its StrCode32 in hex when the file stores only the hash.</summary>
		public string Name;

		/// <summary>
		/// StrCode32 of the name (the low 32 bits of the StrCode64 models name bones and mesh groups with): what form
		/// variations attach by. When the file stores only a hash, that hash.
		/// </summary>
		public uint NameHash;

		/// <summary>
		/// The 32-bit hash the file itself stores for the name. FoxData files use another string hash than models and form
		/// variations (not identified: "Parent" is 0x92142324), so it only matches other FoxData hashes.
		/// </summary>
		public uint StoredHash;

		/// <summary>The bone (or another connection point) it rides on, e.g. "SKL_004_HEAD"; null when only the hash is stored.</summary>
		public string Parent;

		/// <summary>
		/// StrCode32 of <see cref="Parent"/> (compare with the low 32 bits of <see cref="FmdlBone.NameHash"/>), or the stored
		/// FoxData hash when only that is known; 0 when the point names no parent (it then rides on the model's root).
		/// </summary>
		public uint ParentHash;

		/// <summary>The FoxData hash the file stores for the parent's name.</summary>
		public uint ParentStoredHash;

		/// <summary>Offset from the parent, in the parent's frame (Fox space: metres, Y up, +Z forward).</summary>
		public Vector3 Translation;

		/// <summary>Turn from the parent's frame (Fox space; identity for most points).</summary>
		public Quaternion Rotation = Quaternion.Identity;

		/// <summary>Scale as stored (1, 1, 1 in every file seen).</summary>
		public Vector3 Scale = Vector3.One;

		public override string ToString() => $"{Name} on {Parent ?? ParentHash.ToString( "x8" )} at {Translation}";
	}

	/// <summary>
	/// A .fcnp file: a model's connection points. It is a "FoxData" node file (the binary layout .frdv, .fsd and others
	/// share), little-endian in both games:
	/// <list type="bullet">
	/// <item>Header (32 bytes): version, offset of the first node, file size, the file's name as a (StrCode32, string
	/// offset) pair, flags.</item>
	/// <item>Nodes (48 bytes each, one per connection point): name pair, flags, then offsets relative to the node's own
	/// start: payload, payload size, parent, first child, previous, next and first parameter (0 when none). Siblings chain
	/// through "next"; children are followed too, though no file seen has any.</item>
	/// <item>Payload (48 bytes): translation, rotation (quaternion x, y, z, w) and scale, each four floats.</item>
	/// <item>Parameters: type (0 uint, 1 string, 2 float), offset of the next (relative), name pair, value (a uint, a
	/// float, or a name pair). Connection points carry one, "Parent", naming the bone.</item>
	/// </list>
	/// A name pair's string offset counts from the pair itself; 0 means only the hash is stored. The stored hashes are not
	/// the StrCode32 models and variations use, so points are matched by the StrCode32 of their names.
	/// </summary>
	public sealed class ConnectPointFile
	{
		/// <summary>The file's own name, usually the model's stem ("kaz0_main0_def"); null when only hashed.</summary>
		public string Name;

		/// <summary>The FoxData version field (0 in every .fcnp seen).</summary>
		public uint Version;

		/// <summary>The points, in stored order.</summary>
		public readonly List<ConnectPoint> Points = new List<ConnectPoint>();

		readonly Dictionary<uint, ConnectPoint> byHash = new Dictionary<uint, ConnectPoint>();
		readonly Dictionary<uint, ConnectPoint> byStoredHash = new Dictionary<uint, ConnectPoint>();

		/// <summary>The point with this StrCode32 (or, failing that, this stored FoxData hash), or null.</summary>
		public ConnectPoint Find( uint hash ) => byHash.TryGetValue( hash, out var point ) || byStoredHash.TryGetValue( hash, out point ) ? point : null;

		/// <summary>The point with this name ("CNP_EYE"), or null.</summary>
		public ConnectPoint Find( string name ) => name == null ? null : Find( StrCode32( name ) );

		/// <summary>StrCode32 of a name, as connection points, their parents and form variations store it.</summary>
		public static uint StrCode32( string text ) => (uint)FmdlNames.Hash( text );

		const int HeaderSize = 32, NodeSize = 48, PayloadSize = 48;
		/// <summary>The stored FoxData hash of "Parent" (in every TPP .fcnp), for files that keep no strings.</summary>
		const uint ParentStoredKey = 0x92142324;

		/// <summary>Reads a .fcnp. Throws <see cref="InvalidDataException"/> when the layout doesn't hold.</summary>
		public static ConnectPointFile Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < HeaderSize ) throw new InvalidDataException( "fcnp header is truncated" );
			var file = new ConnectPointFile { Version = U32( data, 0 ) };
			uint first = U32( data, 4 ), size = U32( data, 8 );
			if ( size != data.Length ) throw new InvalidDataException( $"fcnp says it is {size} bytes, but is {data.Length}" );
			file.Name = NameAt( data, 12, out _ );
			if ( first == 0 ) return file;
			file.ReadNodes( data, (int)first, 0 );
			return file;
		}

		/// <summary>Reads a chain of sibling nodes starting at <paramref name="node"/>, and their children.</summary>
		void ReadNodes( ReadOnlySpan<byte> data, int node, int depth )
		{
			if ( depth > 16 ) throw new InvalidDataException( "fcnp nodes nest too deep" );
			for ( int count = 0; ; count++ )
			{
				if ( count > 4096 ) throw new InvalidDataException( "fcnp node chain doesn't end" );
				Check( data, node, NodeSize );
				var point = new ConnectPoint { Name = NameAt( data, node, out uint hash ), StoredHash = hash };
				point.NameHash = point.Name != null ? StrCode32( point.Name ) : hash;
				int dataOffset = I32( data, node + 12 ), dataSize = I32( data, node + 16 );
				int child = I32( data, node + 24 ), next = I32( data, node + 32 ), parameters = I32( data, node + 36 );

				if ( dataOffset != 0 && dataSize >= PayloadSize )
				{
					int at = node + dataOffset;
					Check( data, at, PayloadSize );
					point.Translation = new Vector3( F32( data, at ), F32( data, at + 4 ), F32( data, at + 8 ) );
					var rotation = new Quaternion( F32( data, at + 16 ), F32( data, at + 20 ), F32( data, at + 24 ), F32( data, at + 28 ) );
					float length = rotation.Length();
					point.Rotation = length > 1e-6f && float.IsFinite( length ) ? Quaternion.Normalize( rotation ) : Quaternion.Identity;
					point.Scale = new Vector3( F32( data, at + 32 ), F32( data, at + 36 ), F32( data, at + 40 ) );
				}

				// Parameters: the parent bone
				for ( int at = parameters != 0 ? node + parameters : -1, n = 0; at >= 0; n++ )
				{
					if ( n > 256 ) throw new InvalidDataException( "fcnp parameter chain doesn't end" );
					Check( data, at, 12 );
					int type = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at ) );
					int step = BinaryPrimitives.ReadInt16LittleEndian( data.Slice( at + 2 ) );
					string key = NameAt( data, at + 4, out uint keyHash );
					if ( type == 1 && ( key != null ? key == "Parent" : keyHash == ParentStoredKey ) )
					{
						Check( data, at + 12, 8 );
						point.Parent = NameAt( data, at + 12, out point.ParentStoredHash );
						point.ParentHash = point.Parent != null ? StrCode32( point.Parent ) : point.ParentStoredHash;
						if ( point.Parent == "" ) { point.Parent = null; point.ParentHash = 0; }
					}
					at = step != 0 ? at + step : -1;
				}

				if ( point.Name == null ) point.Name = "CNP_" + point.NameHash.ToString( "x8" );
				Points.Add( point );
				if ( !byHash.ContainsKey( point.NameHash ) ) byHash.Add( point.NameHash, point );
				if ( !byStoredHash.ContainsKey( point.StoredHash ) ) byStoredHash.Add( point.StoredHash, point );

				if ( child != 0 ) ReadNodes( data, node + child, depth + 1 );
				if ( next == 0 ) break;
				node += next;
			}
		}

		/// <summary>A (StrCode32, relative string offset) pair: the text when stored (and its hash checked), else null.</summary>
		static string NameAt( ReadOnlySpan<byte> data, int at, out uint hash )
		{
			Check( data, at, 8 );
			hash = U32( data, at );
			int offset = I32( data, at + 4 );
			if ( offset == 0 ) return null;
			int start = at + offset;
			if ( start < 0 || start >= data.Length ) throw new InvalidDataException( $"fcnp string at {start:x} is outside the file" );
			int end = start;
			while ( end < data.Length && data[end] != 0 ) end++;
			return Encoding.ASCII.GetString( data.Slice( start, end - start ) );
		}

		static void Check( ReadOnlySpan<byte> data, int at, int size )
		{
			if ( at < 0 || at + size > data.Length ) throw new InvalidDataException( $"fcnp read of {size} bytes at {at:x} is outside the {data.Length}-byte file" );
		}

		static uint U32( ReadOnlySpan<byte> data, int at ) { Check( data, at, 4 ); return BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( at ) ); }
		static int I32( ReadOnlySpan<byte> data, int at ) { Check( data, at, 4 ); return BinaryPrimitives.ReadInt32LittleEndian( data.Slice( at ) ); }
		static float F32( ReadOnlySpan<byte> data, int at ) => BitConverter.Int32BitsToSingle( I32( data, at ) );

		public override string ToString() => $"{Name ?? "(unnamed)"}: {Points.Count} connection points";
	}
}
