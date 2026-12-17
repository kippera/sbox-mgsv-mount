// Ported from Atvaark/FoxTool (MIT): FoxTool/Fox/FoxProperty.cs and FoxTool/Fox/Containers/*.cs (read side only).
using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// One named property of an entity: a container of values of one type. A plain property is a static array of one.
	/// Values are boxed as listed on <see cref="FoxDataType"/> (sbyte .. double, bool, <see cref="FoxDataString"/>,
	/// ulong addresses, System.Numerics vectors, float[] matrices, <see cref="FoxDataEntityLink"/>,
	/// <see cref="FoxDataWideVector3"/>).
	/// </summary>
	public sealed class FoxDataProperty
	{
		/// <summary>The property name, e.g. "modelFile"; null when neither the file nor the name list knows its hash.</summary>
		public string Name;

		public ulong NameHash;

		public FoxDataType Type;

		public FoxContainerType Container;

		/// <summary>The values, in stored order.</summary>
		public object[] Values = Array.Empty<object>();

		/// <summary>For a <see cref="FoxContainerType.StringMap"/>: the key of each value (same order); null otherwise.</summary>
		public FoxDataString[] Keys;

		/// <summary>Number of values.</summary>
		public int Count => Values.Length;

		/// <summary>The first value, or null when the property is empty.</summary>
		public object First => Values.Length > 0 ? Values[0] : null;

		/// <summary>True for types whose values are <see cref="FoxDataString"/>.</summary>
		public bool IsString => Type == FoxDataType.String || Type == FoxDataType.Path || Type == FoxDataType.FilePtr;

		/// <summary>True for entity references stored as addresses (<see cref="FoxDataType.EntityPtr"/>, <see cref="FoxDataType.EntityHandle"/>).</summary>
		public bool IsAddress => Type == FoxDataType.EntityPtr || Type == FoxDataType.EntityHandle;

		/// <summary>Each value's text for a string-typed property (unknown hashes as "0x..."; empty strings included); nothing for other types.</summary>
		public IEnumerable<string> Strings()
		{
			if ( !IsString ) yield break;
			foreach ( var value in Values ) yield return value.ToString();
		}

		/// <summary>Each non-zero address of an <see cref="FoxDataType.EntityPtr"/> / <see cref="FoxDataType.EntityHandle"/> property, plus same-file entity links' handles.</summary>
		public IEnumerable<ulong> Addresses()
		{
			foreach ( var value in Values )
			{
				if ( value is ulong address && IsAddress && address != 0 ) yield return address;
				else if ( value is FoxDataEntityLink link && link.Handle != 0 ) yield return link.Handle;
			}
		}

		/// <summary>The value for a string-map key, or null.</summary>
		public object Get( string key )
		{
			if ( Keys == null ) return null;
			for ( int i = 0; i < Keys.Length; i++ )
				if ( Keys[i].Text == key ) return Values[i];
			return null;
		}

		/// <summary>One value as text, for dumps.</summary>
		public static string Show( object value )
		{
			switch ( value )
			{
				case null: return "null";
				case ulong address: return "0x" + address.ToString( "x" );
				case float[] matrix: return "[" + string.Join( ", ", matrix ) + "]";
				case bool flag: return flag ? "true" : "false";
				case FoxDataString text: return text.Resolved ? "\"" + text.Text + "\"" : text.ToString();
				default: return value.ToString();
			}
		}

		public override string ToString()
		{
			var name = Name ?? "0x" + NameHash.ToString( "x" );
			if ( Container == FoxContainerType.StaticArray && Values.Length == 1 ) return $"{name} ({Type}) = {Show( Values[0] )}";
			var items = new List<string>();
			for ( int i = 0; i < Values.Length; i++ )
				items.Add( Keys != null ? Keys[i] + ": " + Show( Values[i] ) : Show( Values[i] ) );
			return $"{name} ({Type} {Container}[{Values.Length}]) = {{ {string.Join( ", ", items )} }}";
		}
	}
}
