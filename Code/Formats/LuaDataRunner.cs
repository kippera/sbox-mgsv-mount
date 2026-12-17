using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FoxEngine.Formats
{
	public static partial class LuaData
	{
		/// <summary>A function the script defined. Called by running its body's tokens again in a fresh scope.</summary>
		sealed class LuaFunction
		{
			public List<string> Params;
			public bool Vararg;
			public int Body;
			public Scope Closure;
			public string Name;
			public Runner Owner;

			public override string ToString() => "function " + ( Name ?? "?" );
		}

		/// <summary>A library function.</summary>
		sealed class NativeFunction
		{
			public string Name;
			public Func<List<object>, object[]> Body;

			public override string ToString() => "function " + Name;
		}

		/// <summary>What pairs/ipairs hand to a generic for: the key/value pairs to visit.</summary>
		sealed class Iteration
		{
			public List<KeyValuePair<object, object>> Items;
		}

		sealed class Box { public object Value; }

		sealed class Scope
		{
			readonly Dictionary<string, Box> vars = new Dictionary<string, Box>( StringComparer.Ordinal );
			public readonly Scope Parent;

			public Scope( Scope parent ) { Parent = parent; }

			public void Declare( string name, object value ) => vars[name] = new Box { Value = value };

			public Box Find( string name )
			{
				for ( var scope = this; scope != null; scope = scope.Parent )
					if ( scope.vars.TryGetValue( name, out var box ) ) return box;
				return null;
			}
		}

		enum Flow { Normal, Return, Break }

		/// <summary>Where an assignment goes: a name, or a key of a table.</summary>
		struct Target
		{
			public string Name;
			public object Table;
			public object Key;
			public bool IsIndex;
		}

		/// <summary>
		/// Runs a token list directly (no syntax tree). Every parse method takes <c>exec</c>: when false it only steps over
		/// the code (to skip an untaken branch or find a function's end) and has no effect.
		/// </summary>
		sealed class Runner
		{
			static readonly object[] None = new object[0];

			readonly List<Token> tokens;
			readonly LuaChunk chunk;
			readonly int stepLimit;
			int pos, steps, depth;
			object[] returned = None;

			// Set when the expression just parsed was a bare call (its extra results are kept in an expression list)
			object[] lastCall;

			public Runner( List<Token> tokens, LuaChunk chunk, int stepLimit )
			{
				this.tokens = tokens;
				this.chunk = chunk;
				this.stepLimit = stepLimit;
			}

			public object RunChunk()
			{
				var flow = Block( true, new Scope( null ) );
				if ( Peek.Kind != TokenKind.End ) throw Error( $"'{Peek}' unexpected" );
				return flow == Flow.Return && returned.Length > 0 ? returned[0] : null;
			}

			// ---- tokens

			Token Peek => tokens[pos];

			bool Is( string text ) => ( Peek.Kind == TokenKind.Symbol || Peek.Kind == TokenKind.Keyword ) && Peek.Text == text;

			bool Accept( string text )
			{
				if ( !Is( text ) ) return false;
				pos++;
				return true;
			}

			void Expect( string text )
			{
				if ( !Accept( text ) ) throw Error( $"'{text}' expected near '{Peek}'" );
			}

			string ExpectName()
			{
				if ( Peek.Kind != TokenKind.Name ) throw Error( $"name expected near '{Peek}'" );
				return tokens[pos++].Text;
			}

			LuaDataException Error( string message ) => new LuaDataException( $"line {Peek.Line}: {message}" );

			// ---- statements

			Flow Block( bool exec, Scope scope )
			{
				var result = Flow.Normal;
				while ( true )
				{
					if ( Is( "end" ) || Is( "else" ) || Is( "elseif" ) || Is( "until" ) || Peek.Kind == TokenKind.End ) return result;
					if ( Is( "return" ) )
					{
						pos++;
						object[] values = None;
						if ( !( Is( "end" ) || Is( "else" ) || Is( "elseif" ) || Is( "until" ) || Is( ";" ) || Peek.Kind == TokenKind.End ) )
							values = ExprList( exec, scope ).ToArray();
						Accept( ";" );
						if ( exec && result == Flow.Normal )
						{
							returned = values;
							result = Flow.Return;
						}
						continue;
					}
					var flow = Statement( exec && result == Flow.Normal, scope );
					if ( exec && result == Flow.Normal && flow != Flow.Normal ) result = flow;
				}
			}

			Flow Statement( bool exec, Scope scope )
			{
				if ( exec && ++steps > stepLimit ) throw Error( "step limit reached (endless loop?)" );
				var token = Peek;
				if ( Accept( ";" ) ) return Flow.Normal;
				if ( token.Kind == TokenKind.Keyword )
				{
					switch ( token.Text )
					{
						case "if": return If( exec, scope );
						case "while": return While( exec, scope );
						case "repeat": return Repeat( exec, scope );
						case "for": return For( exec, scope );
						case "do":
						{
							pos++;
							var flow = Block( exec, new Scope( scope ) );
							Expect( "end" );
							return flow;
						}
						case "break":
							pos++;
							return exec ? Flow.Break : Flow.Normal;
						case "function":
						{
							pos++;
							var name = ExpectName();
							object table = null;
							string key = name;
							bool method = false;
							if ( Is( "." ) || Is( ":" ) )
							{
								table = exec ? Lookup( name, scope ) : null;
								while ( Is( "." ) || Is( ":" ) )
								{
									method = Peek.Text == ":";
									pos++;
									key = ExpectName();
									if ( method ) break;
									if ( Is( "." ) || Is( ":" ) ) table = exec ? Index( table, key ) : null;
								}
							}
							var function = FunctionBody( scope, method, name + ( table != null ? "." + key : "" ) );
							if ( exec )
							{
								if ( table == null ) Assign( new Target { Name = name }, function, scope );
								else Assign( new Target { IsIndex = true, Table = table, Key = key }, function, scope );
							}
							return Flow.Normal;
						}
						case "local":
						{
							pos++;
							if ( Accept( "function" ) )
							{
								var name = ExpectName();
								if ( exec ) scope.Declare( name, null );
								var function = FunctionBody( scope, false, name );
								if ( exec ) scope.Find( name ).Value = function;
								return Flow.Normal;
							}
							var names = new List<string> { ExpectName() };
							while ( Accept( "," ) ) names.Add( ExpectName() );
							var values = Accept( "=" ) ? ExprList( exec, scope ) : new List<object>();
							if ( exec )
								for ( int i = 0; i < names.Count; i++ ) scope.Declare( names[i], i < values.Count ? values[i] : null );
							return Flow.Normal;
						}
					}
				}

				// An assignment or a call
				var targets = new List<Target>();
				var first = Suffixed( exec, scope, out var target, out bool wasCall );
				if ( !Is( "=" ) && !Is( "," ) )
				{
					if ( !wasCall ) throw Error( $"syntax error near '{Peek}'" );
					return Flow.Normal;
				}
				targets.Add( target );
				while ( Accept( "," ) )
				{
					Suffixed( exec, scope, out var more, out _ );
					targets.Add( more );
				}
				Expect( "=" );
				var assigned = ExprList( exec, scope );
				if ( exec )
					for ( int i = 0; i < targets.Count; i++ ) Assign( targets[i], i < assigned.Count ? assigned[i] : null, scope );
				return Flow.Normal;
			}

			Flow If( bool exec, Scope scope )
			{
				pos++;
				bool taken = false;
				var result = Flow.Normal;
				while ( true )
				{
					var condition = Expr( exec && !taken, scope );
					Expect( "then" );
					bool run = exec && !taken && Truthy( condition );
					var flow = Block( run, new Scope( scope ) );
					if ( run ) { taken = true; result = flow; }
					if ( Accept( "elseif" ) ) continue;
					if ( Accept( "else" ) )
					{
						bool runElse = exec && !taken;
						var elseFlow = Block( runElse, new Scope( scope ) );
						if ( runElse ) result = elseFlow;
					}
					Expect( "end" );
					return result;
				}
			}

			Flow While( bool exec, Scope scope )
			{
				pos++;
				int condition = pos;
				while ( true )
				{
					pos = condition;
					var value = Expr( exec, scope );
					Expect( "do" );
					bool run = exec && Truthy( value );
					var flow = Block( run, new Scope( scope ) );
					Expect( "end" );
					if ( !run || flow == Flow.Break ) return Flow.Normal;
					if ( flow == Flow.Return ) return flow;
				}
			}

			Flow Repeat( bool exec, Scope scope )
			{
				pos++;
				int body = pos;
				while ( true )
				{
					pos = body;
					var inner = new Scope( scope );
					var flow = Block( exec, inner );
					Expect( "until" );
					var value = Expr( exec && flow == Flow.Normal, inner );
					if ( !exec || flow == Flow.Break ) return Flow.Normal;
					if ( flow == Flow.Return ) return flow;
					if ( Truthy( value ) ) return Flow.Normal;
				}
			}

			Flow For( bool exec, Scope scope )
			{
				pos++;
				var names = new List<string> { ExpectName() };
				var items = new List<object[]>();
				if ( Accept( "=" ) )
				{
					var start = Expr( exec, scope );
					Expect( "," );
					var limit = Expr( exec, scope );
					var step = Accept( "," ) ? Expr( exec, scope ) : 1.0;
					if ( exec )
					{
						double from = ToNumber( start, "for start" ), to = ToNumber( limit, "for limit" ), by = ToNumber( step, "for step" );
						if ( by == 0 ) throw Error( "for step is zero" );
						for ( double v = from; by > 0 ? v <= to : v >= to; v += by )
						{
							items.Add( new object[] { v } );
							if ( items.Count > stepLimit ) throw Error( "step limit reached in for" );
						}
					}
				}
				else
				{
					while ( Accept( "," ) ) names.Add( ExpectName() );
					Expect( "in" );
					var values = ExprList( exec, scope );
					if ( exec ) items = Iterate( values );
				}
				Expect( "do" );
				int body = pos;
				if ( items.Count == 0 )
				{
					Block( false, scope );
					Expect( "end" );
					return Flow.Normal;
				}
				foreach ( var item in items )
				{
					pos = body;
					var inner = new Scope( scope );
					for ( int i = 0; i < names.Count; i++ ) inner.Declare( names[i], i < item.Length ? item[i] : null );
					var flow = Block( true, inner );
					Expect( "end" );
					if ( flow == Flow.Break ) break;
					if ( flow == Flow.Return ) return flow;
				}
				return Flow.Normal;
			}

			/// <summary>The steps of a generic for: pairs/ipairs results, or a Lua iterator function called until it returns nil.</summary>
			List<object[]> Iterate( List<object> values )
			{
				var items = new List<object[]>();
				var first = values.Count > 0 ? values[0] : null;
				if ( first is Iteration iteration )
				{
					foreach ( var pair in iteration.Items ) items.Add( new[] { pair.Key, pair.Value } );
					return items;
				}
				if ( first is LuaFunction || first is NativeFunction )
				{
					object state = values.Count > 1 ? values[1] : null, control = values.Count > 2 ? values[2] : null;
					while ( true )
					{
						var results = Call( first, new List<object> { state, control }, "iterator" );
						if ( results.Length == 0 || results[0] == null ) return items;
						control = results[0];
						items.Add( results );
						if ( items.Count > stepLimit ) throw Error( "step limit reached in for" );
					}
				}
				throw Error( $"cannot iterate over {TypeName( first )}" );
			}

			LuaFunction FunctionBody( Scope scope, bool method, string name )
			{
				var function = new LuaFunction { Params = new List<string>(), Closure = scope, Name = name, Owner = this };
				if ( method ) function.Params.Add( "self" );
				Expect( "(" );
				if ( !Is( ")" ) )
				{
					do
					{
						if ( Accept( "..." ) ) { function.Vararg = true; break; }
						function.Params.Add( ExpectName() );
					}
					while ( Accept( "," ) );
				}
				Expect( ")" );
				function.Body = pos;
				Block( false, scope );
				Expect( "end" );
				return function;
			}

			// ---- expressions

			List<object> ExprList( bool exec, Scope scope )
			{
				var values = new List<object>();
				while ( true )
				{
					var value = Expr( exec, scope );
					var call = lastCall;
					if ( Accept( "," ) ) { values.Add( value ); continue; }
					if ( call != null ) values.AddRange( call ); // a trailing call keeps all its results
					else values.Add( value );
					return values;
				}
			}

			object Expr( bool exec, Scope scope ) => SubExpr( exec, scope, 0 );

			static int LeftPriority( string op )
			{
				switch ( op )
				{
					case "or": return 1;
					case "and": return 2;
					case "<": case ">": case "<=": case ">=": case "~=": case "==": return 3;
					case "..": return 5;
					case "+": case "-": return 6;
					case "*": case "/": case "%": return 7;
					case "^": return 10;
					default: return -1;
				}
			}

			static int RightPriority( string op ) => op == ".." ? 4 : op == "^" ? 9 : LeftPriority( op );

			const int UnaryPriority = 8;

			object SubExpr( bool exec, Scope scope, int limit )
			{
				object value;
				if ( Peek.Kind != TokenKind.String && ( Is( "not" ) || Is( "-" ) || Is( "#" ) ) )
				{
					string op = tokens[pos++].Text;
					var operand = SubExpr( exec, scope, UnaryPriority );
					value = exec ? Unary( op, operand ) : null;
					lastCall = null;
				}
				else value = Simple( exec, scope );

				while ( ( Peek.Kind == TokenKind.Symbol || Peek.Kind == TokenKind.Keyword ) && LeftPriority( Peek.Text ) > limit )
				{
					string op = tokens[pos++].Text;
					if ( op == "and" )
					{
						var right = SubExpr( exec && Truthy( value ), scope, RightPriority( op ) );
						if ( exec ) value = Truthy( value ) ? right : value;
					}
					else if ( op == "or" )
					{
						var right = SubExpr( exec && !Truthy( value ), scope, RightPriority( op ) );
						if ( exec ) value = Truthy( value ) ? value : right;
					}
					else
					{
						var right = SubExpr( exec, scope, RightPriority( op ) );
						if ( exec ) value = Binary( op, value, right );
					}
					lastCall = null;
				}
				return value;
			}

			object Simple( bool exec, Scope scope )
			{
				lastCall = null;
				var token = Peek;
				switch ( token.Kind )
				{
					case TokenKind.Number: pos++; return token.Number;
					case TokenKind.String: pos++; return token.Text;
					case TokenKind.Keyword:
						switch ( token.Text )
						{
							case "nil": pos++; return null;
							case "true": pos++; return true;
							case "false": pos++; return false;
							case "function": pos++; return FunctionBody( scope, false, null );
						}
						break;
					case TokenKind.Symbol:
						if ( token.Text == "{" ) return Constructor( exec, scope );
						if ( token.Text == "..." )
						{
							pos++;
							var varargs = exec ? scope.Find( "..." )?.Value as object[] : null;
							lastCall = varargs;
							return varargs != null && varargs.Length > 0 ? varargs[0] : null;
						}
						break;
				}
				return Suffixed( exec, scope, out _, out _ );
			}

			object Constructor( bool exec, Scope scope )
			{
				Expect( "{" );
				var table = exec ? new LuaTable() : null;
				double next = 1;
				while ( !Is( "}" ) )
				{
					if ( Accept( "[" ) )
					{
						var key = Expr( exec, scope );
						Expect( "]" );
						Expect( "=" );
						var value = Expr( exec, scope );
						if ( exec ) table.Set( key, value );
					}
					else if ( Peek.Kind == TokenKind.Name && tokens[pos + 1].Kind == TokenKind.Symbol && tokens[pos + 1].Text == "=" )
					{
						var key = tokens[pos].Text;
						pos += 2;
						var value = Expr( exec, scope );
						if ( exec ) table.Set( key, value );
					}
					else
					{
						var value = Expr( exec, scope );
						var call = lastCall;
						bool last = Is( "}" ) || ( ( Is( "," ) || Is( ";" ) ) && tokens[pos + 1].Text == "}" && tokens[pos + 1].Kind == TokenKind.Symbol );
						if ( exec )
						{
							if ( last && call != null ) foreach ( var item in call ) table.Set( next++, item );
							else table.Set( next++, value );
						}
					}
					if ( !Accept( "," ) && !Accept( ";" ) ) break;
				}
				Expect( "}" );
				lastCall = null;
				return table;
			}

			/// <summary>A name or parenthesised expression followed by any number of .name, [key], :method(args) and (args).</summary>
			object Suffixed( bool exec, Scope scope, out Target target, out bool wasCall )
			{
				target = default;
				wasCall = false;
				object value;
				if ( Accept( "(" ) )
				{
					value = Expr( exec, scope );
					Expect( ")" );
					lastCall = null;
				}
				else
				{
					var name = ExpectName();
					value = exec ? Lookup( name, scope ) : null;
					target = new Target { Name = name };
				}

				while ( true )
				{
					if ( Accept( "." ) )
					{
						var key = ExpectName();
						target = new Target { IsIndex = true, Table = value, Key = key };
						value = exec ? Index( value, key ) : null;
					}
					else if ( Accept( "[" ) )
					{
						var key = Expr( exec, scope );
						Expect( "]" );
						target = new Target { IsIndex = true, Table = value, Key = key };
						value = exec ? Index( value, key ) : null;
					}
					else if ( Accept( ":" ) )
					{
						var method = ExpectName();
						var function = exec ? Index( value, method ) : null;
						var args = Args( exec, scope );
						args.Insert( 0, value );
						value = Finish( exec ? Call( function, args, method ) : None );
						wasCall = true;
						target = default;
						continue;
					}
					else if ( Is( "(" ) || Is( "{" ) || Peek.Kind == TokenKind.String )
					{
						var args = Args( exec, scope );
						value = Finish( exec ? Call( value, args, null ) : None );
						wasCall = true;
						target = default;
						continue;
					}
					else
					{
						if ( !wasCall || target.IsIndex ) lastCall = null;
						return value;
					}
					wasCall = false;
				}
			}

			object Finish( object[] results )
			{
				lastCall = results;
				return results.Length > 0 ? results[0] : null;
			}

			List<object> Args( bool exec, Scope scope )
			{
				if ( Peek.Kind == TokenKind.String ) return new List<object> { tokens[pos++].Text };
				if ( Is( "{" ) ) return new List<object> { Constructor( exec, scope ) };
				Expect( "(" );
				var args = Is( ")" ) ? new List<object>() : ExprList( exec, scope );
				Expect( ")" );
				return args;
			}

			// ---- values

			object Lookup( string name, Scope scope )
			{
				var box = scope.Find( name );
				if ( box != null ) return box.Value;
				return chunk.Globals.TryGetValue( name, out var value ) ? value : new LuaExternal( name );
			}

			void Assign( Target target, object value, Scope scope )
			{
				if ( !target.IsIndex )
				{
					var box = scope.Find( target.Name );
					if ( box != null ) box.Value = value;
					else if ( value == null ) chunk.Globals.Remove( target.Name );
					else chunk.Globals[target.Name] = value;
					return;
				}
				switch ( target.Table )
				{
					case LuaTable table: table.Set( target.Key, value ); return;
					case LuaExternal _: return; // writing into an engine table: nothing to keep
					default: throw Error( $"attempt to index a {TypeName( target.Table )} value" );
				}
			}

			object Index( object value, object key )
			{
				switch ( value )
				{
					case LuaTable table: return table.Get( key );
					case LuaExternal external: return new LuaExternal( external.Name + ( key is string s ? "." + s : "[" + ToText( key ) + "]" ) );
					case string _: return null; // no string methods
					default: throw Error( $"attempt to index a {TypeName( value )} value (key '{ToText( key )}')" );
				}
			}

			/// <summary>Calls a function from outside the script, after it ran (see <see cref="LuaData.Call"/>).</summary>
			public object[] CallFromHost( object function, List<object> args ) => Call( function, args, null );

			object[] Call( object function, List<object> args, string method )
			{
				switch ( function )
				{
					case NativeFunction native: return native.Body( args );
					case LuaExternal external:
					{
						var call = new LuaCall { Function = method != null && external.Name.EndsWith( "." + method, StringComparison.Ordinal ) ? external.Name.Substring( 0, external.Name.Length - method.Length - 1 ) + ":" + method : external.Name };
						call.Args.AddRange( method != null ? args.GetRange( 1, args.Count - 1 ) : args );
						chunk.Calls.Add( call );
						return new object[] { new LuaExternal( call.Function + "()" ) };
					}
					case LuaFunction lua:
					{
						if ( ++depth > 200 ) throw Error( "calls nested too deeply" );
						int saved = pos;
						var savedReturn = returned;
						var scope = new Scope( lua.Closure );
						for ( int i = 0; i < lua.Params.Count; i++ ) scope.Declare( lua.Params[i], i < args.Count ? args[i] : null );
						if ( lua.Vararg ) scope.Declare( "...", args.Count > lua.Params.Count ? args.GetRange( lua.Params.Count, args.Count - lua.Params.Count ).ToArray() : None );
						pos = lua.Body;
						returned = None;
						var flow = Block( true, scope );
						Expect( "end" );
						var results = flow == Flow.Return ? returned : None;
						pos = saved;
						returned = savedReturn;
						depth--;
						return results;
					}
					default: throw Error( $"attempt to call a {TypeName( function )} value" );
				}
			}

			object Unary( string op, object value )
			{
				switch ( op )
				{
					case "not": return !Truthy( value );
					case "-":
						if ( value is LuaExternal ) return value;
						return -ToNumber( value, "unary minus" );
					default: // #
						switch ( value )
						{
							case LuaTable table: return (double)table.Length;
							case string s: return (double)s.Length;
							case LuaExternal external: return external;
							default: throw Error( $"attempt to get length of a {TypeName( value )} value" );
						}
				}
			}

			object Binary( string op, object a, object b )
			{
				switch ( op )
				{
					case "==": return RawEquals( a, b );
					case "~=": return !RawEquals( a, b );
					case "<": case ">": case "<=": case ">=":
					{
						int? order = null;
						if ( a is double x && b is double y ) order = x.CompareTo( y );
						else if ( a is string s && b is string t ) order = string.CompareOrdinal( s, t );
						else if ( a is LuaExternal || b is LuaExternal ) return false; // unknown engine value: treat as not ordered
						if ( order == null ) throw Error( $"attempt to compare {TypeName( a )} with {TypeName( b )}" );
						return op == "<" ? order < 0 : op == ">" ? order > 0 : op == "<=" ? order <= 0 : order >= 0;
					}
					case "..":
						if ( a is LuaExternal || b is LuaExternal ) return new LuaExternal( ToText( a ) + ".." + ToText( b ) );
						if ( !( a is string || a is double ) || !( b is string || b is double ) ) throw Error( $"attempt to concatenate a {TypeName( a is string || a is double ? b : a )} value" );
						return ToText( a ) + ToText( b );
				}
				if ( a is LuaExternal || b is LuaExternal ) return a is LuaExternal ? a : b;
				double l = ToNumber( a, op ), r = ToNumber( b, op );
				switch ( op )
				{
					case "+": return l + r;
					case "-": return l - r;
					case "*": return l * r;
					case "/": return l / r;
					case "%": return l - Math.Floor( l / r ) * r;
					default: return Math.Pow( l, r );
				}
			}

			double ToNumber( object value, string what )
			{
				if ( value is double d ) return d;
				if ( value is string s && double.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out d ) ) return d;
				throw Error( $"number expected for {what}, got {TypeName( value )}" );
			}
		}

		static bool RawEquals( object a, object b )
		{
			if ( a == null || b == null ) return a == null && b == null;
			if ( a is double x && b is double y ) return x == y;
			if ( a is string s && b is string t ) return s == t;
			if ( a is bool p && b is bool q ) return p == q;
			if ( a is LuaExternal || b is LuaExternal ) return a.Equals( b );
			return ReferenceEquals( a, b );
		}

		static string TypeName( object value )
		{
			switch ( value )
			{
				case null: return "nil";
				case bool _: return "boolean";
				case double _: return "number";
				case string _: return "string";
				case LuaTable _: return "table";
				case LuaFunction _: case NativeFunction _: return "function";
				case LuaExternal _: return "userdata";
				default: return "userdata";
			}
		}
	}
}
