using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FoxEngine.Formats
{
	public static partial class LuaData
	{
		enum TokenKind { Name, Keyword, Number, String, Symbol, End }

		sealed class Token
		{
			public TokenKind Kind;
			public string Text;
			public double Number;
			public int Line;

			public override string ToString() => Kind == TokenKind.End ? "<end of script>" : Text;
		}

		/// <summary>Splits Lua source into tokens, dropping whitespace and comments.</summary>
		static class Lexer
		{
			static readonly HashSet<string> Keywords = new HashSet<string>( StringComparer.Ordinal )
			{
				"and", "break", "do", "else", "elseif", "end", "false", "for", "function", "if", "in", "local", "nil", "not",
				"or", "repeat", "return", "then", "true", "until", "while",
			};

			static readonly string[] Symbols = { "...", "..", "==", "~=", "<=", ">=", "+", "-", "*", "/", "%", "^", "#", "<", ">", "=", "(", ")", "{", "}", "[", "]", ";", ":", ",", "." };

			public static List<Token> Tokenize( string s )
			{
				var tokens = new List<Token>();
				int i = 0, line = 1;
				while ( true )
				{
					// Whitespace and comments
					while ( i < s.Length )
					{
						char c = s[i];
						if ( c == '\n' ) { line++; i++; }
						else if ( char.IsWhiteSpace( c ) ) i++;
						else if ( c == '-' && i + 1 < s.Length && s[i + 1] == '-' )
						{
							i += 2;
							if ( LongBracketLevel( s, i ) is int level ) i = SkipLong( s, i, level, ref line, null );
							else while ( i < s.Length && s[i] != '\n' ) i++;
						}
						else break;
					}
					if ( i >= s.Length ) break;

					char ch = s[i];
					var token = new Token { Line = line };
					if ( char.IsLetter( ch ) || ch == '_' )
					{
						int start = i;
						while ( i < s.Length && ( char.IsLetterOrDigit( s[i] ) || s[i] == '_' ) ) i++;
						token.Text = s.Substring( start, i - start );
						token.Kind = Keywords.Contains( token.Text ) ? TokenKind.Keyword : TokenKind.Name;
					}
					else if ( char.IsDigit( ch ) || ( ch == '.' && i + 1 < s.Length && char.IsDigit( s[i + 1] ) ) )
					{
						int start = i;
						token.Kind = TokenKind.Number;
						if ( ch == '0' && i + 1 < s.Length && ( s[i + 1] == 'x' || s[i + 1] == 'X' ) )
						{
							i += 2;
							while ( i < s.Length && IsHex( s[i] ) ) i++;
							token.Number = ulong.Parse( s.Substring( start + 2, i - start - 2 ), NumberStyles.HexNumber, CultureInfo.InvariantCulture );
						}
						else
						{
							while ( i < s.Length && ( char.IsDigit( s[i] ) || s[i] == '.' ) ) i++;
							if ( i < s.Length && ( s[i] == 'e' || s[i] == 'E' ) )
							{
								i++;
								if ( i < s.Length && ( s[i] == '+' || s[i] == '-' ) ) i++;
								while ( i < s.Length && char.IsDigit( s[i] ) ) i++;
							}
							if ( !double.TryParse( s.Substring( start, i - start ), NumberStyles.Float, CultureInfo.InvariantCulture, out token.Number ) )
								throw new LuaDataException( $"line {line}: bad number '{s.Substring( start, i - start )}'" );
						}
						token.Text = s.Substring( start, i - start );
					}
					else if ( ch == '"' || ch == '\'' )
					{
						token.Kind = TokenKind.String;
						token.Text = ReadQuoted( s, ref i, ref line );
					}
					else if ( ch == '[' && LongBracketLevel( s, i ) is int level )
					{
						token.Kind = TokenKind.String;
						var text = new StringBuilder();
						i = SkipLong( s, i, level, ref line, text );
						token.Text = text.ToString();
					}
					else
					{
						token.Kind = TokenKind.Symbol;
						foreach ( var symbol in Symbols )
						{
							if ( string.CompareOrdinal( s, i, symbol, 0, symbol.Length ) == 0 )
							{
								token.Text = symbol;
								break;
							}
						}
						if ( token.Text == null ) throw new LuaDataException( $"line {line}: unexpected character '{ch}'" );
						i += token.Text.Length;
					}
					tokens.Add( token );
				}
				tokens.Add( new Token { Kind = TokenKind.End, Text = "", Line = line } );
				return tokens;
			}

			/// <summary>The level of a long bracket ("[[" is 0, "[==[" is 2) starting at <paramref name="i"/>, or null.</summary>
			static int? LongBracketLevel( string s, int i )
			{
				if ( i >= s.Length || s[i] != '[' ) return null;
				int j = i + 1, level = 0;
				while ( j < s.Length && s[j] == '=' ) { level++; j++; }
				return j < s.Length && s[j] == '[' ? level : (int?)null;
			}

			/// <summary>Skips a long bracket (comment or string) starting at its "["; returns the index after it.</summary>
			static int SkipLong( string s, int i, int level, ref int line, StringBuilder text )
			{
				i += level + 2;
				if ( i < s.Length && s[i] == '\r' ) i++;
				if ( i < s.Length && s[i] == '\n' ) { line++; i++; } // a first newline is dropped
				string close = "]" + new string( '=', level ) + "]";
				int end = s.IndexOf( close, i, StringComparison.Ordinal );
				if ( end < 0 ) throw new LuaDataException( $"line {line}: unfinished long string or comment" );
				for ( int k = i; k < end; k++ ) if ( s[k] == '\n' ) line++;
				text?.Append( s, i, end - i );
				return end + close.Length;
			}

			static bool IsHex( char c ) => ( c >= '0' && c <= '9' ) || ( c >= 'a' && c <= 'f' ) || ( c >= 'A' && c <= 'F' );

			static string ReadQuoted( string s, ref int i, ref int line )
			{
				char quote = s[i++];
				var text = new StringBuilder();
				while ( true )
				{
					if ( i >= s.Length || s[i] == '\n' ) throw new LuaDataException( $"line {line}: unfinished string" );
					char c = s[i++];
					if ( c == quote ) break;
					if ( c != '\\' ) { text.Append( c ); continue; }
					if ( i >= s.Length ) throw new LuaDataException( $"line {line}: unfinished string" );
					char e = s[i++];
					switch ( e )
					{
						case 'n': text.Append( '\n' ); break;
						case 't': text.Append( '\t' ); break;
						case 'r': text.Append( '\r' ); break;
						case 'a': text.Append( '\a' ); break;
						case 'b': text.Append( '\b' ); break;
						case 'f': text.Append( '\f' ); break;
						case 'v': text.Append( '\v' ); break;
						case '\n': text.Append( '\n' ); line++; break;
						case 'x':
						{
							int start = i;
							while ( i < s.Length && i < start + 2 && IsHex( s[i] ) ) i++;
							text.Append( (char)int.Parse( s.Substring( start, i - start ), NumberStyles.HexNumber, CultureInfo.InvariantCulture ) );
							break;
						}
						default:
							if ( char.IsDigit( e ) )
							{
								int start = i - 1;
								while ( i < s.Length && i < start + 3 && char.IsDigit( s[i] ) ) i++;
								text.Append( (char)int.Parse( s.Substring( start, i - start ), CultureInfo.InvariantCulture ) );
							}
							else text.Append( e ); // \\ \" \' and anything else stand for themselves
							break;
					}
				}
				return text.ToString();
			}
		}
	}
}
