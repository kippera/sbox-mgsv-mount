using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A Lua table as the data scripts build it: an array part (keys 1..n, in order) and a hash part for everything
	/// else. Number keys are stored as <see cref="double"/>, like every Lua number here.
	/// </summary>
	public sealed class LuaTable
	{
		readonly List<object> array = new List<object>();
		readonly Dictionary<object, object> hash = new Dictionary<object, object>();
		readonly List<object> hashOrder = new List<object>();

		/// <summary>The array part: the values at keys 1, 2, 3 ... up to the first nil.</summary>
		public IReadOnlyList<object> Array => array;

		/// <summary>Number of array entries (Lua's # operator).</summary>
		public int Length => array.Count;

		/// <summary>The non-array keys in the order they were first set (strings, non-sequence numbers, tables ...).</summary>
		public IReadOnlyList<object> Keys => hashOrder;

		/// <summary>The value at a key, or null (nil). Number keys may be given as int or double.</summary>
		public object this[object key]
		{
			get => Get( key );
			set => Set( key, value );
		}

		/// <summary>The value of a string key, or null.</summary>
		public object Get( string key ) => key != null && hash.TryGetValue( key, out var value ) ? value : null;

		/// <summary>The value at a key, or null.</summary>
		public object Get( object key )
		{
			key = Normalise( key );
			if ( key == null ) return null;
			if ( key is double d && d >= 1 && d <= array.Count && d == Math.Floor( d ) ) return array[(int)d - 1];
			return hash.TryGetValue( key, out var value ) ? value : null;
		}

		/// <summary>Sets (or with null, removes) a key.</summary>
		public void Set( object key, object value )
		{
			key = Normalise( key );
			if ( key == null ) throw new LuaDataException( "table index is nil" );
			if ( key is double d && d == Math.Floor( d ) && d >= 1 && d <= array.Count + 1 )
			{
				int i = (int)d - 1;
				if ( i < array.Count )
				{
					if ( value != null ) { array[i] = value; return; }
					// A hole: move the tail into the hash part so the array stays a sequence
					for ( int j = array.Count - 1; j > i; j-- ) SetHash( (double)(j + 1), array[j] );
					array.RemoveRange( i, array.Count - i );
					return;
				}
				if ( value == null ) return;
				array.Add( value );
				hash.Remove( key );
				hashOrder.Remove( key );
				// Pull following keys out of the hash part
				while ( hash.TryGetValue( (double)(array.Count + 1), out var next ) )
				{
					object k = (double)(array.Count + 1);
					hash.Remove( k );
					hashOrder.Remove( k );
					array.Add( next );
				}
				return;
			}
			SetHash( key, value );
		}

		void SetHash( object key, object value )
		{
			if ( value == null )
			{
				if ( hash.Remove( key ) ) hashOrder.Remove( key );
				return;
			}
			if ( !hash.ContainsKey( key ) ) hashOrder.Add( key );
			hash[key] = value;
		}

		/// <summary>Appends at the end of the array part (table.insert).</summary>
		public void Add( object value ) => Set( (double)(array.Count + 1), value );

		/// <summary>Every key and value: the array part first, then the rest in insertion order.</summary>
		public IEnumerable<KeyValuePair<object, object>> Pairs()
		{
			for ( int i = 0; i < array.Count; i++ ) yield return new KeyValuePair<object, object>( (double)(i + 1), array[i] );
			foreach ( var key in hashOrder.ToArray() )
				if ( hash.TryGetValue( key, out var value ) ) yield return new KeyValuePair<object, object>( key, value );
		}

		static object Normalise( object key )
		{
			switch ( key )
			{
				case int i: return (double)i;
				case long l: return (double)l;
				case float f: return (double)f;
				default: return key;
			}
		}

		public override string ToString() => $"table ({array.Count} array, {hash.Count} hash)";
	}

	/// <summary>
	/// A value the script read from a global it didn't define, such as an engine API ("TppSoldierFace.SetFovaFileTable")
	/// or an engine constant ("EnemyFova.INVALID_FOVA_VALUE"). It is truthy, indexing it gives a longer name, and calling
	/// it is recorded in <see cref="LuaChunk.Calls"/>.
	/// </summary>
	public sealed class LuaExternal
	{
		/// <summary>The dotted name, e.g. "EnemyFova.INVALID_FOVA_VALUE".</summary>
		public readonly string Name;

		public LuaExternal( string name ) { Name = name; }

		public override bool Equals( object obj ) => obj is LuaExternal other && other.Name == Name;
		public override int GetHashCode() => Name.GetHashCode();
		public override string ToString() => Name;
	}

	/// <summary>A call the script made to a <see cref="LuaExternal"/> (an engine function), with its evaluated arguments.</summary>
	public sealed class LuaCall
	{
		/// <summary>The dotted name, e.g. "TppSoldierFace.SetFovaFileTable".</summary>
		public string Function;

		public readonly List<object> Args = new List<object>();

		/// <summary>The first argument as a table (the usual "Foo.Bar{ key = value }" form), or null.</summary>
		public LuaTable Table => Args.Count > 0 ? Args[0] as LuaTable : null;

		public override string ToString() => $"{Function}({Args.Count} args)";
	}

	/// <summary>What running a script left behind.</summary>
	public sealed class LuaChunk
	{
		/// <summary>The globals, including the ones passed in.</summary>
		public readonly Dictionary<string, object> Globals = new Dictionary<string, object>( StringComparer.Ordinal );

		/// <summary>Every call to an engine function, in order.</summary>
		public readonly List<LuaCall> Calls = new List<LuaCall>();

		/// <summary>The value of the chunk's top-level "return", or null.</summary>
		public object Returned;

		/// <summary>The returned value as a table (the usual "local this={} ... return this" module), or null.</summary>
		public LuaTable Module => Returned as LuaTable;

		/// <summary>Every call to the named engine function, in order.</summary>
		public IEnumerable<LuaCall> CallsTo( string function )
		{
			foreach ( var call in Calls )
				if ( call.Function == function ) yield return call;
		}
	}

	/// <summary>A script that couldn't be read or ran into something the reader doesn't support.</summary>
	public sealed class LuaDataException : Exception
	{
		public LuaDataException( string message ) : base( message ) { }
	}

	/// <summary>
	/// Reads the game's Lua data scripts (Soldier2FaceAndBodyData.lua, TppEnemyBodyId.lua and the like) by running them
	/// in a small sandbox: table constructors, strings, numbers, locals, functions, if/for/while and the arithmetic and
	/// comparison operators. Nothing reaches the host: globals the script doesn't define become <see cref="LuaExternal"/>
	/// placeholders, and calls to them are only recorded (<see cref="LuaChunk.Calls"/>), which is how a script's
	/// "TppSoldierFace.SetFovaFileTable{ ... }" hands its tables over. The minified style of the shipped scripts (one-letter
	/// locals, no whitespace, "f{...}" and "f\"...\"" calls) is ordinary Lua and reads fine.
	/// <para>
	/// Lua 5.1 subset, written for data: no metatables, coroutines, goto or string methods; the standard library is
	/// pairs, ipairs, next, type, tostring, tonumber, select, unpack, table.insert/remove/concat/getn, math.floor/ceil/
	/// min/max/abs/fmod and string.format with %d/%s/%x. A step limit stops runaway loops.
	/// </para>
	/// </summary>
	public static partial class LuaData
	{
		/// <summary>
		/// Runs a script and returns what it left behind. <paramref name="globals"/> (optional) predefines globals, e.g.
		/// another script's module ("TppEnemyBodyId" = its returned table), so names the script reads resolve.
		/// </summary>
		public static LuaChunk Run( string source, IDictionary<string, object> globals = null, int stepLimit = 5_000_000 )
		{
			var chunk = new LuaChunk();
			Builtins( chunk.Globals );
			if ( globals != null )
				foreach ( var pair in globals ) chunk.Globals[pair.Key] = pair.Value;
			var tokens = Lexer.Tokenize( source );
			var runner = new Runner( tokens, chunk, stepLimit );
			chunk.Returned = runner.RunChunk();
			return chunk;
		}

		/// <summary>Runs a script read from bytes (UTF-8 or Latin-1; a leading byte-order mark is skipped).</summary>
		public static LuaChunk Run( byte[] data, IDictionary<string, object> globals = null, int stepLimit = 5_000_000 )
		{
			if ( data.Length >= 1 && data[0] == 0x1B ) throw new LuaDataException( "precompiled Lua bytecode, not source" );
			int start = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
			return Run( Encoding.UTF8.GetString( data, start, data.Length - start ), globals, stepLimit );
		}

		/// <summary>
		/// Calls a function the script defined (a value found in its globals or module, e.g. a "GetFaceGroupTable") with
		/// host values (numbers as double, strings, tables) and returns its results. Calls it makes to engine functions are
		/// added to the chunk's <see cref="LuaChunk.Calls"/>.
		/// </summary>
		public static object[] Call( object function, params object[] args )
		{
			var list = new List<object>();
			foreach ( var arg in args ) list.Add( arg is int i ? (double)i : arg );
			if ( function is LuaFunction lua ) return lua.Owner.CallFromHost( lua, list );
			if ( function is NativeFunction native ) return native.Body( list );
			throw new LuaDataException( $"not a function: {ToText( function )}" );
		}

		/// <summary>True when the value is a function the script defined or a library function.</summary>
		public static bool IsFunction( object value ) => value is LuaFunction || value is NativeFunction;

		/// <summary>A number value as a double, or null when it isn't a number.</summary>
		public static double? Number( object value ) => value is double d ? d : (double?)null;

		/// <summary>A whole-number value as an int, or null.</summary>
		public static int? Int( object value ) => value is double d && d == Math.Floor( d ) && d >= int.MinValue && d <= int.MaxValue ? (int)d : (int?)null;

		/// <summary>A string value, or null.</summary>
		public static string String( object value ) => value as string;

		/// <summary>Lua truthiness: everything but nil and false.</summary>
		public static bool Truthy( object value ) => value != null && !( value is bool b && !b );

		/// <summary>Lua's tostring for data values.</summary>
		public static string ToText( object value )
		{
			switch ( value )
			{
				case null: return "nil";
				case bool b: return b ? "true" : "false";
				case double d:
					if ( d == Math.Floor( d ) && Math.Abs( d ) < 1e15 ) return ((long)d).ToString( CultureInfo.InvariantCulture );
					return d.ToString( "R", CultureInfo.InvariantCulture );
				case string s: return s;
				default: return value.ToString();
			}
		}
	}
}
