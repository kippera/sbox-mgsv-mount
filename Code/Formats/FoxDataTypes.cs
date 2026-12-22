// Type ids and value layouts ported from Atvaark/FoxTool (MIT): FoxTool/Fox/Types/FoxDataType.cs,
// FoxTool/Fox/Containers/FoxContainerType.cs and FoxTool/Fox/Types/Structs/*.cs (read side only), checked against
// kapuragu/FoxEngineTemplates (MIT) fox2.bt and youarebritish/FoxLib (MIT) FoxLib/DataSet/DataSetFile2.fs.
using System;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>The type of every value in a property (the game's fox::PropertyInfo::Type).</summary>
	public enum FoxDataType : byte
	{
		Int8 = 0,
		UInt8 = 1,
		Int16 = 2,
		UInt16 = 3,
		Int32 = 4,
		UInt32 = 5,
		Int64 = 6,
		UInt64 = 7,
		Float = 8,
		Double = 9,
		Bool = 10,
		/// <summary>A <see cref="FoxDataString"/>.</summary>
		String = 11,
		/// <summary>A <see cref="FoxDataString"/> holding a path.</summary>
		Path = 12,
		/// <summary>A ulong: the <see cref="FoxDataEntity.Address"/> of an entity the property owns (0 = none).</summary>
		EntityPtr = 13,
		/// <summary>A <see cref="Vector3"/> (stored with a fourth, unused float).</summary>
		Vector3 = 14,
		/// <summary>A <see cref="Vector4"/>.</summary>
		Vector4 = 15,
		/// <summary>A <see cref="Quaternion"/> (x, y, z, w).</summary>
		Quat = 16,
		/// <summary>A float[9], row by row.</summary>
		Matrix3 = 17,
		/// <summary>A float[16], row by row.</summary>
		Matrix4 = 18,
		/// <summary>A <see cref="Vector4"/> holding red, green, blue, alpha.</summary>
		Color = 19,
		/// <summary>A <see cref="FoxDataString"/> holding a file path (a file the game loads with the entity).</summary>
		FilePtr = 20,
		/// <summary>A ulong: the <see cref="FoxDataEntity.Address"/> of an entity referred to but not owned (0 = none).</summary>
		EntityHandle = 21,
		/// <summary>A <see cref="FoxDataEntityLink"/>.</summary>
		EntityLink = 22,
		/// <summary>Never seen in the games' files; reading one fails.</summary>
		PropertyInfo = 23,
		/// <summary>A <see cref="FoxDataWideVector3"/>.</summary>
		WideVector3 = 24,
	}

	/// <summary>How a property holds its values.</summary>
	public enum FoxContainerType : byte
	{
		/// <summary>A fixed number of values (one for a plain property).</summary>
		StaticArray = 0,
		DynamicArray = 1,
		/// <summary>Values keyed by a string (<see cref="FoxDataProperty.Keys"/>).</summary>
		StringMap = 2,
		List = 3,
	}

	/// <summary>
	/// A string as a DataSet stores it: a 48-bit StrCode hash (<see cref="FoxDataNames.StrCode"/>), with the text when the
	/// file's own string table or the global name list knows it. Hash 0 is the empty string.
	/// </summary>
	public sealed class FoxDataString
	{
		/// <summary>The empty string (hash 0).</summary>
		public static readonly FoxDataString Empty = new FoxDataString( 0, "" );

		/// <summary>The stored hash.</summary>
		public readonly ulong Hash;

		/// <summary>The text, or null when nothing names the hash.</summary>
		public readonly string Text;

		public FoxDataString( ulong hash, string text )
		{
			Hash = hash;
			Text = text;
		}

		/// <summary>True when the text is known.</summary>
		public bool Resolved => Text != null;

		/// <summary>The text, or the hash as "0x0000123456789abc" when it is unknown.</summary>
		public override string ToString() => Text ?? "0x" + Hash.ToString( "x16" );
	}

	/// <summary>
	/// A reference to an entity, possibly in another file: <see cref="PackagePath"/> (an .fpk), <see cref="ArchivePath"/>
	/// (a .fox2 inside it) and <see cref="NameInArchive"/> (the entity's name there), plus a handle used when the target
	/// is in the same file.
	/// </summary>
	public sealed class FoxDataEntityLink
	{
		public FoxDataString PackagePath;
		public FoxDataString ArchivePath;
		public FoxDataString NameInArchive;

		/// <summary>Address of the target entity when it is in the same file, else 0.</summary>
		public ulong Handle;

		public override string ToString() => $"{PackagePath}|{ArchivePath}|{NameInArchive}|0x{Handle:x}";
	}

	/// <summary>A position plus two 16-bit numbers (used by a few navigation and route entities).</summary>
	public struct FoxDataWideVector3
	{
		public Vector3 Position;
		public ushort A;
		public ushort B;

		public override string ToString() => $"{Position} {A} {B}";
	}
}
