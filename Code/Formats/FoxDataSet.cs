// Ported from Atvaark/FoxTool (MIT): FoxTool/Fox/FoxFile.cs, FoxEntity.cs, FoxProperty.cs,
// FoxStringLookupLiteral.cs and FoxTool/Fox/Containers/*.cs (read side only). Offsets as named by
// kapuragu/FoxEngineTemplates (MIT) fox2.bt; container reading checked against youarebritish/FoxLib (MIT)
// FoxLib/DataSet/DataSetFile2.fs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// A binary Fox Engine DataSet file ("DataSetFile2": .fox2 scenes, .parts character setups, .fsd, .tgt, .vfxlf and other
	/// files starting with "\xf2box"), read side. Every entity is listed with its class, address and typed properties.
	/// <para>
	/// Layout: a 32-byte header (magic 0x786f62f2, 0x35, entity count, string table offset, entities offset), the entities
	/// (each a 64-byte header, then static and dynamic properties: a 32-byte header plus values, 16-byte aligned), then a
	/// string table of (StrCode hash, length, text) entries ending with a zero hash. Strings in properties are stored as
	/// hashes only and named from that table, else from <see cref="FoxDataNames"/>. As FoxTool does, a table entry whose
	/// text doesn't hash to its key (obfuscated text) is not used.
	/// </para>
	/// </summary>
	public sealed class FoxDataSet
	{
		/// <summary>First header word, "\xf2box".</summary>
		public const uint Magic = 0x786f62f2;

		/// <summary>Every entity, in stored order.</summary>
		public readonly List<FoxDataEntity> Entities = new List<FoxDataEntity>();

		/// <summary>Where the whole file is put; most lie where they say.</summary>
		public Matrix4x4? Root;

		/// <summary>The file's own string table, hash to text (obfuscated entries left out).</summary>
		public readonly Dictionary<ulong, string> StringTable = new Dictionary<ulong, string>();

		static readonly FoxDataString EmptyString = new FoxDataString( FoxDataNames.EmptyHash, "" );

		readonly Dictionary<ulong, FoxDataEntity> byAddress = new Dictionary<ulong, FoxDataEntity>();

		/// <summary>The second header word: 0x35 in every file seen.</summary>
		public uint FormatVersion { get; private set; }

		/// <summary>String-table entries whose text doesn't hash to their key (left out of <see cref="StringTable"/>).</summary>
		public int ObfuscatedStrings { get; private set; }

		/// <summary>Distinct non-zero string hashes (class names, property names, values, keys) that nothing named.</summary>
		public int UnresolvedStrings => unresolved.Count;

		/// <summary>
		/// Properties whose values, padded to 16 bytes, don't end exactly where the property's stored size says (0 in every
		/// file of both games): a check that every value type is read with the right size.
		/// </summary>
		public int LayoutMismatches { get; private set; }

		/// <summary>Strings named only by the global <see cref="FoxDataNames"/>, not by the file's own table.</summary>
		public int NamedGlobally { get; private set; }

		readonly HashSet<ulong> unresolved = new HashSet<ulong>();

		/// <summary>The hashes behind <see cref="UnresolvedStrings"/>.</summary>
		public IEnumerable<ulong> UnresolvedHashes => unresolved;

		/// <summary>True when data starts with the DataSet magic.</summary>
		public static bool IsDataSet( ReadOnlySpan<byte> data ) => data.Length >= 32 && BinaryPrimitives.ReadUInt32LittleEndian( data ) == Magic;

		/// <summary>Reads a whole file. <paramref name="names"/> (optional) names hashes the file's own string table lacks.</summary>
		public static FoxDataSet Read( ReadOnlySpan<byte> data, FoxDataNames names = null )
		{
			var set = new FoxDataSet();
			set.Parse( data, names );
			return set;
		}

		/// <summary>The entity at an address (what pointer and handle properties hold).</summary>
		public bool TryGetEntity( ulong address, out FoxDataEntity entity ) => byAddress.TryGetValue( address, out entity );

		/// <summary>Every entity of one class (exact name).</summary>
		public IEnumerable<FoxDataEntity> OfClass( string className )
		{
			foreach ( var entity in Entities )
				if ( entity.ClassName == className ) yield return entity;
		}

		/// <summary>The first entity of one class, or null.</summary>
		public FoxDataEntity FirstOfClass( string className )
		{
			foreach ( var entity in Entities )
				if ( entity.ClassName == className ) return entity;
			return null;
		}

		/// <summary>
		/// The root "DataSet" entity's named data: its "dataList" string map, name to entity. Empty when the file has no
		/// DataSet entity.
		/// </summary>
		public Dictionary<string, FoxDataEntity> DataList()
		{
			var map = new Dictionary<string, FoxDataEntity>( StringComparer.Ordinal );
			var root = FirstOfClass( "DataSet" );
			var list = root?.Get( "dataList" );
			if ( list == null || list.Keys == null ) return map;
			for ( int i = 0; i < list.Values.Length; i++ )
				if ( list.Values[i] is ulong address && byAddress.TryGetValue( address, out var entity ) && list.Keys[i].Text != null )
					map[list.Keys[i].Text] = entity;
			return map;
		}

		/// <summary>Every string, path and file value of every entity (string-map keys excluded), with where it was found.</summary>
		public IEnumerable<(FoxDataEntity Entity, FoxDataProperty Property, FoxDataString Value)> AllStrings()
		{
			foreach ( var entity in Entities )
				foreach ( var property in entity.Properties )
				{
					if ( property.IsString )
					{
						foreach ( FoxDataString value in property.Values ) yield return (entity, property, value);
					}
					else if ( property.Type == FoxDataType.EntityLink )
					{
						foreach ( FoxDataEntityLink link in property.Values )
						{
							yield return (entity, property, link.PackagePath);
							yield return (entity, property, link.ArchivePath);
							yield return (entity, property, link.NameInArchive);
						}
					}
				}
		}

		void Parse( ReadOnlySpan<byte> data, FoxDataNames names )
		{
			if ( !IsDataSet( data ) ) throw new InvalidDataException( "Not a DataSet file (no \\xf2box magic)" );
			FormatVersion = U32( data, 4 );
			int entityCount = I32( data, 8 );
			int stringTableOffset = I32( data, 12 );
			int entitiesOffset = I32( data, 16 );
			if ( entityCount < 0 || stringTableOffset < 0 || stringTableOffset > data.Length || entitiesOffset < 0 || entitiesOffset > data.Length )
				throw new InvalidDataException( $"Bad DataSet header: {entityCount} entities, strings at {stringTableOffset}, entities at {entitiesOffset}, {data.Length} bytes" );

			ReadStringTable( data, stringTableOffset );

			int at = entitiesOffset == 0 ? 32 : entitiesOffset;
			for ( int i = 0; i < entityCount; i++ )
			{
				var entity = ReadEntity( data, at, names, out int next );
				entity.DataSet = this;
				entity.Index = i;
				Entities.Add( entity );
				if ( !byAddress.ContainsKey( entity.Address ) ) byAddress.Add( entity.Address, entity );
				at = next;
			}
		}

		void ReadStringTable( ReadOnlySpan<byte> data, int at )
		{
			if ( at == 0 ) return;
			while ( at + 8 <= data.Length )
			{
				ulong hash = U64( data, at );
				if ( hash == 0 ) break;
				int length = I32( data, at + 8 );
				at += 12;
				if ( length < 0 || at + length > data.Length ) throw new InvalidDataException( $"String table entry runs past the end ({length} bytes at {at})" );
				string text = Encoding.UTF8.GetString( data.Slice( at, length ) );
				at += length;
				if ( FoxDataNames.StrCode( text ) != hash )
				{
					ObfuscatedStrings++;
					continue;
				}
				if ( !StringTable.ContainsKey( hash ) ) StringTable.Add( hash, text );
			}
		}

		FoxDataString Name( ulong hash, FoxDataNames names )
		{
			if ( hash == 0 ) return FoxDataString.Empty;
			if ( hash == FoxDataNames.EmptyHash ) return EmptyString;
			if ( StringTable.TryGetValue( hash, out var text ) ) return new FoxDataString( hash, text );
			if ( names != null && names.TryGet( hash, out text ) )
			{
				NamedGlobally++;
				return new FoxDataString( hash, text );
			}
			unresolved.Add( hash );
			return new FoxDataString( hash, null );
		}

		FoxDataEntity ReadEntity( ReadOnlySpan<byte> data, int at, FoxDataNames names, out int next )
		{
			Need( data, at, 64 );
			if ( U32( data, at + 6 ) != 0x746e65 ) throw new InvalidDataException( $"No entity at {at} (missing \"ent\" signature)" );

			// HeaderSize u16, ClassId u32 (unaligned), "ent\0", Address u64, Id u64, Version u16, ClassName u64,
			// static count u16, dynamic count u16, static offset u32, dynamic offset u32, next entity offset u32
			var entity = new FoxDataEntity
			{
				ClassId = U32( data, at + 2 ),
				Address = U64( data, at + 10 ),
				Id = U64( data, at + 18 ),
				Version = U16( data, at + 26 ),
				ClassNameHash = U64( data, at + 28 ),
			};
			entity.ClassName = Name( entity.ClassNameHash, names ).Text;
			int staticCount = U16( data, at + 36 );
			int dynamicCount = U16( data, at + 38 );
			int staticOffset = I32( data, at + 40 );
			int dynamicOffset = I32( data, at + 44 );
			int nextOffset = I32( data, at + 48 );
			if ( nextOffset <= 0 || at + nextOffset > data.Length ) throw new InvalidDataException( $"Entity at {at} has a bad size ({nextOffset})" );

			int p = at + staticOffset;
			for ( int i = 0; i < staticCount; i++ ) entity.StaticProperties.Add( ReadProperty( data, ref p, names ) );
			p = at + dynamicOffset;
			for ( int i = 0; i < dynamicCount; i++ ) entity.DynamicProperties.Add( ReadProperty( data, ref p, names ) );

			next = at + nextOffset;
			return entity;
		}

		FoxDataProperty ReadProperty( ReadOnlySpan<byte> data, ref int at, FoxDataNames names )
		{
			Need( data, at, 32 );
			// Name u64, DataType u8, ContainerType u8, ArraySize u16, PayloadOffset u16, NextPropertyOffset u16, 16 unused bytes
			var property = new FoxDataProperty
			{
				NameHash = U64( data, at ),
				Type = (FoxDataType)data[at + 8],
				Container = (FoxContainerType)data[at + 9],
			};
			property.Name = Name( property.NameHash, names ).Text;
			int count = U16( data, at + 10 );
			int payload = at + U16( data, at + 12 );
			int size = U16( data, at + 14 );
			if ( size < 32 ) throw new InvalidDataException( $"Property at {at} has a bad size ({size})" );
			if ( property.Type > FoxDataType.WideVector3 || property.Type == FoxDataType.PropertyInfo )
				throw new InvalidDataException( $"Property {property.Name ?? property.NameHash.ToString( "x" )} at {at} has unsupported type {(int)property.Type}" );
			if ( property.Container > FoxContainerType.List )
				throw new InvalidDataException( $"Property {property.Name ?? property.NameHash.ToString( "x" )} at {at} has unknown container {(int)property.Container}" );

			int end = at + size;
			property.Values = new object[count];
			int v = payload;
			if ( property.Container == FoxContainerType.StringMap )
			{
				// Each entry is a key hash and a value, padded to 16 bytes (file offsets are 16-aligned)
				property.Keys = new FoxDataString[count];
				for ( int i = 0; i < count; i++ )
				{
					Need( data, v, 8 );
					property.Keys[i] = Name( U64( data, v ), names );
					v += 8;
					property.Values[i] = ReadValue( data, ref v, property.Type, names );
					v = (v + 15) & ~15;
				}
			}
			else
			{
				for ( int i = 0; i < count; i++ ) property.Values[i] = ReadValue( data, ref v, property.Type, names );
			}

			if ( v > end ) throw new InvalidDataException( $"Property {property.Name ?? property.NameHash.ToString( "x" )} values run past its end ({v - at} > {size} bytes)" );
			if ( ((v + 15) & ~15) != end && !(count == 0 && end == at + 32) ) LayoutMismatches++;
			at = end;
			return property;
		}

		object ReadValue( ReadOnlySpan<byte> data, ref int at, FoxDataType type, FoxDataNames names )
		{
			int start = at;
			switch ( type )
			{
				case FoxDataType.Int8: Need( data, at, 1 ); at += 1; return (sbyte)data[start];
				case FoxDataType.UInt8: Need( data, at, 1 ); at += 1; return data[start];
				case FoxDataType.Bool: Need( data, at, 1 ); at += 1; return data[start] != 0;
				case FoxDataType.Int16: at += 2; return (short)U16( data, start );
				case FoxDataType.UInt16: at += 2; return (ushort)U16( data, start );
				case FoxDataType.Int32: at += 4; return I32( data, start );
				case FoxDataType.UInt32: at += 4; return U32( data, start );
				case FoxDataType.Int64: at += 8; return (long)U64( data, start );
				case FoxDataType.UInt64: at += 8; return U64( data, start );
				case FoxDataType.Float: at += 4; return F32( data, start );
				case FoxDataType.Double: Need( data, at, 8 ); at += 8; return BitConverter.Int64BitsToDouble( BinaryPrimitives.ReadInt64LittleEndian( data.Slice( start ) ) );
				case FoxDataType.String:
				case FoxDataType.Path:
				case FoxDataType.FilePtr:
					at += 8;
					return Name( U64( data, start ), names );
				case FoxDataType.EntityPtr:
				case FoxDataType.EntityHandle:
					at += 8;
					return U64( data, start );
				case FoxDataType.Vector3:
					at += 16;
					return new Vector3( F32( data, start ), F32( data, start + 4 ), F32( data, start + 8 ) );
				case FoxDataType.Vector4:
				case FoxDataType.Color:
					at += 16;
					return new Vector4( F32( data, start ), F32( data, start + 4 ), F32( data, start + 8 ), F32( data, start + 12 ) );
				case FoxDataType.Quat:
					at += 16;
					return new Quaternion( F32( data, start ), F32( data, start + 4 ), F32( data, start + 8 ), F32( data, start + 12 ) );
				case FoxDataType.Matrix3:
				case FoxDataType.Matrix4:
				{
					int n = type == FoxDataType.Matrix3 ? 9 : 16;
					var matrix = new float[n];
					for ( int i = 0; i < n; i++ ) matrix[i] = F32( data, start + i * 4 );
					at += n * 4;
					return matrix;
				}
				case FoxDataType.EntityLink:
					at += 32;
					return new FoxDataEntityLink
					{
						PackagePath = Name( U64( data, start ), names ),
						ArchivePath = Name( U64( data, start + 8 ), names ),
						NameInArchive = Name( U64( data, start + 16 ), names ),
						Handle = U64( data, start + 24 ),
					};
				case FoxDataType.WideVector3:
					at += 16;
					return new FoxDataWideVector3
					{
						Position = new Vector3( F32( data, start ), F32( data, start + 4 ), F32( data, start + 8 ) ),
						A = (ushort)U16( data, start + 12 ),
						B = (ushort)U16( data, start + 14 ),
					};
				default:
					throw new InvalidDataException( $"Unsupported property type {(int)type}" );
			}
		}

		static void Need( ReadOnlySpan<byte> data, int at, int count )
		{
			if ( at < 0 || at + count > data.Length ) throw new InvalidDataException( $"Read of {count} bytes at {at} runs past the end ({data.Length} bytes)" );
		}

		static int U16( ReadOnlySpan<byte> data, int at ) { Need( data, at, 2 ); return BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at ) ); }
		static int I32( ReadOnlySpan<byte> data, int at ) { Need( data, at, 4 ); return BinaryPrimitives.ReadInt32LittleEndian( data.Slice( at ) ); }
		static uint U32( ReadOnlySpan<byte> data, int at ) { Need( data, at, 4 ); return BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( at ) ); }
		static ulong U64( ReadOnlySpan<byte> data, int at ) { Need( data, at, 8 ); return BinaryPrimitives.ReadUInt64LittleEndian( data.Slice( at ) ); }
		static float F32( ReadOnlySpan<byte> data, int at ) => BitConverter.Int32BitsToSingle( I32( data, at ) );
	}
}
