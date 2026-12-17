// Ported from Atvaark/FoxTool (MIT): FoxTool/Fox/FoxEntity.cs (read side only); header field names from
// kapuragu/FoxEngineTemplates (MIT) fox2.bt.
using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// One entity of a DataSet file: an instance of a game class (e.g. "ModelDescription", "TppSkeletonDescription",
	/// "TransformData") with its properties. Other entities point at it by its <see cref="Address"/>.
	/// </summary>
	public sealed class FoxDataEntity
	{
		/// <summary>The file this entity belongs to.</summary>
		public FoxDataSet DataSet;

		/// <summary>Position in <see cref="FoxDataSet.Entities"/>.</summary>
		public int Index;

		/// <summary>The class name, e.g. "ModelDescription"; null when its hash is unknown.</summary>
		public string ClassName;

		public ulong ClassNameHash;

		/// <summary>Stored class id (FoxTool's "unknown1"); the same for every entity of a class within a game.</summary>
		public uint ClassId;

		/// <summary>Class version.</summary>
		public int Version;

		/// <summary>The entity's address when the file was written: what <see cref="FoxDataType.EntityPtr"/> and <see cref="FoxDataType.EntityHandle"/> values hold.</summary>
		public ulong Address;

		/// <summary>The stored entity id (FoxTool's "unknown2").</summary>
		public ulong Id;

		/// <summary>Properties every entity of the class has.</summary>
		public readonly List<FoxDataProperty> StaticProperties = new List<FoxDataProperty>();

		/// <summary>Properties added to this entity only.</summary>
		public readonly List<FoxDataProperty> DynamicProperties = new List<FoxDataProperty>();

		/// <summary>Every property, static then dynamic.</summary>
		public IEnumerable<FoxDataProperty> Properties
		{
			get
			{
				foreach ( var property in StaticProperties ) yield return property;
				foreach ( var property in DynamicProperties ) yield return property;
			}
		}

		/// <summary>A property by name (static first), or null.</summary>
		public FoxDataProperty Get( string name )
		{
			foreach ( var property in StaticProperties )
				if ( property.Name == name ) return property;
			foreach ( var property in DynamicProperties )
				if ( property.Name == name ) return property;
			return null;
		}

		/// <summary>The "name" property (every Data entity has one), or null.</summary>
		public string Name => GetString( "name" );

		/// <summary>The first value of a string, path or file property as text; null when absent, empty or unresolved.</summary>
		public string GetString( string name )
		{
			var property = Get( name );
			if ( property == null || !property.IsString || property.Count == 0 ) return null;
			var text = ((FoxDataString)property.Values[0]).Text;
			return string.IsNullOrEmpty( text ) ? null : text;
		}

		/// <summary>Every non-empty, resolved text of a string, path or file property (all values, string-map values included).</summary>
		public List<string> GetStrings( string name )
		{
			var list = new List<string>();
			var property = Get( name );
			if ( property == null || !property.IsString ) return list;
			foreach ( FoxDataString value in property.Values )
				if ( !string.IsNullOrEmpty( value.Text ) ) list.Add( value.Text );
			return list;
		}

		/// <summary>The first value of a property when it has type <typeparamref name="T"/>, else <paramref name="fallback"/>.</summary>
		public T GetValue<T>( string name, T fallback = default )
		{
			var property = Get( name );
			return property != null && property.Count > 0 && property.Values[0] is T value ? value : fallback;
		}

		/// <summary>The entities a pointer, handle or same-file link property refers to, in order (references the file doesn't hold are skipped).</summary>
		public List<FoxDataEntity> GetEntities( string name )
		{
			var list = new List<FoxDataEntity>();
			var property = Get( name );
			if ( property == null ) return list;
			foreach ( var address in property.Addresses() )
				if ( DataSet != null && DataSet.TryGetEntity( address, out var entity ) ) list.Add( entity );
			return list;
		}

		/// <summary>The first entity a pointer, handle or link property refers to, or null.</summary>
		public FoxDataEntity GetEntity( string name )
		{
			var list = GetEntities( name );
			return list.Count > 0 ? list[0] : null;
		}

		public override string ToString() => $"{ClassName ?? "0x" + ClassNameHash.ToString( "x" )} {Name ?? ""} @0x{Address:x}";
	}
}
