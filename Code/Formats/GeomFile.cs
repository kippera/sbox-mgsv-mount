// Layout checked against kapuragu/FoxEngineTemplates (MIT): geom.bt, and every .geom of Ground Zeroes' gntn location.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>What a collision shape takes part in (the tag bits this mount uses).</summary>
	[Flags]
	public enum GeomTags : ulong
	{
		None = 0,

		/// <summary>Stops people and vehicles.</summary>
		Character = 1UL << 2,

		/// <summary>Stops the player (invisible walls carry this without anything drawn).</summary>
		Player = 1UL << 4,

		Bullet = 1UL << 6,

		/// <summary>Stairs, as a smooth ramp.</summary>
		Stairway = 1UL << 12,

		/// <summary>Chain link, wire and cloth that shots pass through.</summary>
		ThroughLineOfFire = 1UL << 57,
	}

	/// <summary>One collision shape: triangles in Fox space (metres), counter-clockwise seen from outside.</summary>
	public sealed class GeomShape
	{
		public GeomTags Tags;
		public Vector3[] Points;

		/// <summary>Three point indices per triangle.</summary>
		public int[] Indices;

		/// <summary>Per triangle, the hash of its surface ("MTR_IRON_A", see <see cref="GeomFile.MaterialHash"/>); 0 when it names none.</summary>
		public uint[] Materials;
	}

	/// <summary>
	/// Collision of one model (.geom, in the model's space) or of a level's own shapes (in world space): a FoxData tree
	/// (<see cref="FoxNodeFile"/>) whose group node holds blocks of shapes. A model has a light mesh for movement and an
	/// exact one for bullets, told apart by each shape's tags; the exact one borrows the render model's vertices, which
	/// this reader takes from the .fmdl when it is given.
	/// </summary>
	public sealed class GeomFile
	{
		/// <summary>The older one is only known from files that hold nothing.</summary>
		const uint KnownVersion = 0x0BFE3516, PhantomPainVersion = 0x0C013644, EmptyVersion = 0x0BF9AC94, GridHash = 0x10AF9A0C;

		public readonly List<GeomShape> Shapes = new List<GeomShape>();

		/// <summary>Shapes left out because they use the render model's vertices and it wasn't given.</summary>
		public int NeedModel;

		/// <summary>
		/// Reads the shapes with any of the tags in <paramref name="wanted"/> (<see cref="GeomTags.None"/>: all). Shapes that
		/// borrow the model's vertices are read only when <paramref name="modelVertices"/> gives the start of the .fmdl's
		/// vertex buffer data.
		/// </summary>
		public static GeomFile Read( ReadOnlySpan<byte> data, GeomTags wanted = GeomTags.None, ReadOnlySpan<byte> modelVertices = default )
		{
			var tree = FoxNodeFile.Read( data );
			if ( tree.Version == EmptyVersion && !tree.Nodes.Exists( n => n.Flags == 6 && n.DataOffset != 0 && n.DataSize > 0 ) ) return new GeomFile();
			if ( tree.Version != KnownVersion && tree.Version != PhantomPainVersion ) throw new InvalidDataException( $"geom version 0x{tree.Version:x8} isn't known" );
			var file = new GeomFile();
			foreach ( var node in tree.Nodes )
				if ( node.Flags == 6 && node.DataOffset != 0 && node.DataSize > 0 ) file.ReadGroup( data, node.DataOffset, wanted, modelVertices );
				else if ( node.NameHash == GridHash && node.DataOffset != 0 && node.DataSize >= 32 )
				{
					// The Phantom Pain sorts the blocks of large things into a grid, which stands before them
					FoxNodeFile.Check( data, node.DataOffset, 32 );
					file.ReadGroup( data, checked( node.DataOffset + (int)U32( data, node.DataOffset + 0x1C ) ), wanted, modelVertices );
				}
			return file;
		}

		/// <summary>The hash collision files store a surface name by.</summary>
		public static uint MaterialHash( string name )
		{
			uint hash = (uint)name.Length;
			for ( int i = name.Length - 1; i >= 0; i-- ) hash ^= unchecked( name[i] + hash * 32 + (hash >> 2) );
			return hash;
		}

		/// <summary>The .fmdl's vertex data, which <see cref="Read"/> takes as modelVertices; empty when it has none.</summary>
		public static ReadOnlySpan<byte> ModelVertices( ReadOnlySpan<byte> fmdl )
		{
			// Header: table offset at 8, counts of features and buffers at 0x20 and 0x24, start of the buffers at 0x30.
			// Buffer entries (type, offset, size) follow the 8-byte features; type 2 is the vertices.
			if ( !FmdlFile.IsFmdl( fmdl ) || fmdl.Length < 0x34 ) return default;
			int table = I32( fmdl, 8 ) + I32( fmdl, 0x20 ) * 8, count = I32( fmdl, 0x24 ), buffers = I32( fmdl, 0x30 );
			for ( int i = 0; i < count; i++ )
			{
				FoxNodeFile.Check( fmdl, table + i * 12, 12 );
				if ( I32( fmdl, table + i * 12 ) != 2 ) continue;
				long start = (long)buffers + I32( fmdl, table + i * 12 + 4 ), size = I32( fmdl, table + i * 12 + 8 );
				FoxNodeFile.Check( fmdl, start, size );
				return fmdl.Slice( (int)start, (int)size );
			}
			return default;
		}

		void ReadGroup( ReadOnlySpan<byte> data, int group, GeomTags wanted, ReadOnlySpan<byte> modelVertices )
		{
			// 32-byte block headers until one whose first byte is set, then the surface list
			int blocks = 0;
			for ( ; ; blocks++ )
			{
				FoxNodeFile.Check( data, group + blocks * 32, 32 );
				if ( data[group + blocks * 32] != 0 ) break;
			}
			int list = group + (blocks + 1) * 32;
			FoxNodeFile.Check( data, list, 4 );
			var materials = new List<uint>();
			for ( int at = list + 4 + data[list] * 12; at + 4 <= data.Length && U32( data, at ) != 0; at += 12 ) materials.Add( U32( data, at ) );

			for ( int b = 0; b < blocks; b++ )
			{
				int block = group + b * 32;
				int vertices = checked( block + (int)U32( data, block + 12 ) ), first = checked( block + (int)U32( data, block + 16 ) );
				var waiting = new Stack<int>();
				var seen = new HashSet<int>();
				waiting.Push( first );
				while ( waiting.Count > 0 )
				{
					int shape = waiting.Pop();
					if ( !seen.Add( shape ) ) continue;
					FoxNodeFile.Check( data, shape, 32 );
					int next = I32( data, shape + 4 ), child = I32( data, shape + 12 );
					if ( next != 0 ) waiting.Push( shape + next * 16 );
					if ( child != 0 ) waiting.Push( shape + child * 16 );
					uint info = U32( data, shape );
					// Type 4 is the box around its child; 2 holds the faces
					if ( (info & 15) == 2 ) ReadFaces( data, shape, info, vertices, materials, wanted, modelVertices );
					else if ( (info & 15) != 4 ) throw new InvalidDataException( $"geom shape type {info & 15} isn't known" );
				}
			}
		}

		void ReadFaces( ReadOnlySpan<byte> data, int shape, uint info, int vertices, List<uint> materials, GeomTags wanted, ReadOnlySpan<byte> modelVertices )
		{
			var tags = (GeomTags)BinaryPrimitives.ReadUInt64LittleEndian( data.Slice( shape + 16 ) );
			if ( wanted != GeomTags.None && (tags & wanted) == 0 ) return;
			FoxNodeFile.Check( data, vertices, 32 );
			int count = (int)(info >> 24);
			bool borrowed = (info >> 4 & 0x800) != 0;
			if ( borrowed && modelVertices.IsEmpty )
			{
				NeedModel++;
				return;
			}
			FoxNodeFile.Check( data, shape + 32, count * 10 );
			int firstVertex = I32( data, vertices + 4 ), originIndex = I32( data, vertices + 12 );
			long own = vertices + BinaryPrimitives.ReadInt64LittleEndian( data.Slice( vertices + 16 ) );
			long offset = U32( data, vertices + 24 );

			var points = new List<Vector3>();
			var indices = new List<int>();
			var surfaces = new List<uint>();
			var known = new Dictionary<int, int>();
			var origin = Vector3.Zero;
			if ( !borrowed ) origin = Point( data, own + originIndex * 16L );

			for ( int i = 0; i < count; i++ )
			{
				int face = shape + 32 + i * 10;
				int info2 = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( face + 8 ) );
				int material = info2 >> 2 & 127;
				uint surface = (info2 & 1) == 0 && material < materials.Count ? materials[material] : 0;
				int a = Corner( data, face, modelVertices ), b = Corner( data, face + 2, modelVertices ), c = Corner( data, face + 4, modelVertices ), d = Corner( data, face + 6, modelVertices );
				indices.Add( a ); indices.Add( b ); indices.Add( c );
				surfaces.Add( surface );
				// A triangle repeats its first corner
				if ( d == a ) continue;
				indices.Add( a ); indices.Add( c ); indices.Add( d );
				surfaces.Add( surface );
			}
			if ( indices.Count > 0 ) Shapes.Add( new GeomShape { Tags = tags, Points = points.ToArray(), Indices = indices.ToArray(), Materials = surfaces.ToArray() } );

			int Corner( ReadOnlySpan<byte> bytes, int at, ReadOnlySpan<byte> model )
			{
				int index = borrowed ? BinaryPrimitives.ReadUInt16LittleEndian( bytes.Slice( at ) ) : BinaryPrimitives.ReadInt16LittleEndian( bytes.Slice( at ) );
				if ( known.TryGetValue( index, out int corner ) ) return corner;
				var point = borrowed ? Point( model, offset + index * 12L ) : Point( bytes, own + (firstVertex + index) * 16L ) + origin;
				if ( !float.IsFinite( point.X + point.Y + point.Z ) ) throw new InvalidDataException( "geom holds a corner that isn't a number" );
				known.Add( index, corner = points.Count );
				points.Add( point );
				return corner;
			}
		}

		static Vector3 Point( ReadOnlySpan<byte> data, long at )
		{
			FoxNodeFile.Check( data, at, 12 );
			var bytes = data.Slice( (int)at );
			return new Vector3( BinaryPrimitives.ReadSingleLittleEndian( bytes ), BinaryPrimitives.ReadSingleLittleEndian( bytes.Slice( 4 ) ), BinaryPrimitives.ReadSingleLittleEndian( bytes.Slice( 8 ) ) );
		}

		static uint U32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( at ) );
		static int I32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.Slice( at ) );
	}
}
