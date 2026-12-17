using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FoxEngine.Formats
{
	public static partial class LuaData
	{
		/// <summary>The small standard library the data scripts use. "print" and friends do nothing.</summary>
		static void Builtins( Dictionary<string, object> globals )
		{
			void Add( LuaTable table, string name, Func<List<object>, object[]> body ) => table.Set( name, new NativeFunction { Name = name, Body = body } );
			void Global( string name, Func<List<object>, object[]> body ) => globals[name] = new NativeFunction { Name = name, Body = body };
			object Arg( List<object> args, int i ) => i < args.Count ? args[i] : null;
			object[] One( object value ) => new[] { value };

			Global( "pairs", args => One( new Iteration { Items = new List<KeyValuePair<object, object>>( TableArg( args, 0, "pairs" ).Pairs() ) } ) );
			Global( "ipairs", args =>
			{
				var items = new List<KeyValuePair<object, object>>();
				var table = TableArg( args, 0, "ipairs" );
				for ( int i = 0; i < table.Length; i++ ) items.Add( new KeyValuePair<object, object>( (double)(i + 1), table.Array[i] ) );
				return One( new Iteration { Items = items } );
			} );
			Global( "next", args =>
			{
				var table = TableArg( args, 0, "next" );
				var key = Arg( args, 1 );
				bool found = key == null;
				foreach ( var pair in table.Pairs() )
				{
					if ( found ) return new[] { pair.Key, pair.Value };
					found = RawEquals( pair.Key, key );
				}
				return One( null );
			} );
			Global( "type", args => One( TypeName( Arg( args, 0 ) ) ) );
			Global( "tostring", args => One( ToText( Arg( args, 0 ) ) ) );
			Global( "tonumber", args =>
			{
				var value = Arg( args, 0 );
				if ( value is double ) return One( value );
				if ( value is string s )
				{
					s = s.Trim();
					if ( s.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) && ulong.TryParse( s.Substring( 2 ), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex ) ) return One( (double)hex );
					if ( double.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d ) ) return One( d );
				}
				return One( null );
			} );
			Global( "select", args =>
			{
				var which = Arg( args, 0 );
				if ( which is string s && s == "#" ) return One( (double)( args.Count - 1 ) );
				int n = Int( which ) ?? 1;
				return n >= 1 && n < args.Count ? args.GetRange( n, args.Count - n ).ToArray() : new object[0];
			} );
			Global( "unpack", args => Unpack( TableArg( args, 0, "unpack" ) ) );
			foreach ( var name in new[] { "print", "assert", "collectgarbage", "setmetatable", "require", "error", "pcall" } )
			{
				string captured = name;
				Global( name, args => captured == "assert" || captured == "setmetatable" ? One( Arg( args, 0 ) ) : new object[0] );
			}

			var table = new LuaTable();
			Add( table, "insert", args =>
			{
				var target = TableArg( args, 0, "table.insert" );
				if ( args.Count >= 3 )
				{
					int at = Int( args[1] ) ?? target.Length + 1;
					for ( int i = target.Length; i >= at; i-- ) target.Set( (double)(i + 1), target.Get( (double)i ) );
					target.Set( (double)at, args[2] );
				}
				else target.Add( Arg( args, 1 ) );
				return new object[0];
			} );
			Add( table, "remove", args =>
			{
				var target = TableArg( args, 0, "table.remove" );
				int n = target.Length;
				if ( n == 0 ) return One( null );
				int at = Int( Arg( args, 1 ) ) ?? n;
				var removed = target.Get( (double)at );
				for ( int i = at; i < n; i++ ) target.Set( (double)i, target.Get( (double)(i + 1) ) );
				target.Set( (double)n, null );
				return One( removed );
			} );
			Add( table, "concat", args =>
			{
				var target = TableArg( args, 0, "table.concat" );
				var separator = Arg( args, 1 ) as string ?? "";
				var text = new StringBuilder();
				for ( int i = 0; i < target.Length; i++ )
				{
					if ( i > 0 ) text.Append( separator );
					text.Append( ToText( target.Array[i] ) );
				}
				return One( text.ToString() );
			} );
			Add( table, "getn", args => One( (double)TableArg( args, 0, "table.getn" ).Length ) );
			globals["table"] = table;

			var math = new LuaTable();
			Add( math, "floor", args => One( Math.Floor( Number( Arg( args, 0 ) ) ?? 0 ) ) );
			Add( math, "ceil", args => One( Math.Ceiling( Number( Arg( args, 0 ) ) ?? 0 ) ) );
			Add( math, "abs", args => One( Math.Abs( Number( Arg( args, 0 ) ) ?? 0 ) ) );
			Add( math, "fmod", args => One( Math.IEEERemainder( Number( Arg( args, 0 ) ) ?? 0, Number( Arg( args, 1 ) ) ?? 1 ) ) );
			Add( math, "min", args => { double m = double.MaxValue; foreach ( var a in args ) m = Math.Min( m, Number( a ) ?? m ); return One( m ); } );
			Add( math, "max", args => { double m = double.MinValue; foreach ( var a in args ) m = Math.Max( m, Number( a ) ?? m ); return One( m ); } );
			math.Set( "huge", double.PositiveInfinity );
			math.Set( "pi", Math.PI );
			globals["math"] = math;

			var stringLib = new LuaTable();
			Add( stringLib, "format", args => One( Format( Arg( args, 0 ) as string ?? "", args ) ) );
			Add( stringLib, "len", args => One( (double)( ( Arg( args, 0 ) as string ) ?? "" ).Length ) );
			Add( stringLib, "lower", args => One( ( Arg( args, 0 ) as string )?.ToLowerInvariant() ) );
			Add( stringLib, "upper", args => One( ( Arg( args, 0 ) as string )?.ToUpperInvariant() ) );
			globals["string"] = stringLib;
		}

		static LuaTable TableArg( List<object> args, int i, string function )
		{
			if ( i < args.Count && args[i] is LuaTable table ) return table;
			throw new LuaDataException( $"{function}: table expected" );
		}

		static object[] Unpack( LuaTable table )
		{
			var values = new object[table.Length];
			for ( int i = 0; i < values.Length; i++ ) values[i] = table.Array[i];
			return values;
		}

		/// <summary>string.format with %d, %i, %s, %x, %X, %f and %%; enough for building names and paths.</summary>
		static string Format( string format, List<object> args )
		{
			var text = new StringBuilder();
			int next = 1;
			for ( int i = 0; i < format.Length; i++ )
			{
				char c = format[i];
				if ( c != '%' || i + 1 >= format.Length ) { text.Append( c ); continue; }
				int start = ++i;
				while ( i < format.Length && "-+ #0123456789.".IndexOf( format[i] ) >= 0 ) i++;
				if ( i >= format.Length ) break;
				string flags = format.Substring( start, i - start );
				char kind = format[i];
				if ( kind == '%' ) { text.Append( '%' ); continue; }
				object value = next < args.Count ? args[next] : null;
				next++;
				int width = 0;
				bool zero = flags.StartsWith( "0", StringComparison.Ordinal );
				int.TryParse( flags.TrimStart( '-', '0' ).Split( '.' )[0], out width );
				string piece;
				switch ( kind )
				{
					case 'd': case 'i': piece = ( (long)( Number( value ) ?? 0 ) ).ToString( CultureInfo.InvariantCulture ); break;
					case 'x': piece = ( (long)( Number( value ) ?? 0 ) ).ToString( "x", CultureInfo.InvariantCulture ); break;
					case 'X': piece = ( (long)( Number( value ) ?? 0 ) ).ToString( "X", CultureInfo.InvariantCulture ); break;
					case 'f': piece = ( Number( value ) ?? 0 ).ToString( "F6", CultureInfo.InvariantCulture ); break;
					default: piece = ToText( value ); break;
				}
				if ( piece.Length < width ) piece = flags.StartsWith( "-", StringComparison.Ordinal ) ? piece.PadRight( width ) : piece.PadLeft( width, zero ? '0' : ' ' );
				text.Append( piece );
			}
			return text.ToString();
		}
	}
}
