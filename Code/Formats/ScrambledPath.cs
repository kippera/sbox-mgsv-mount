using System;
using System.Buffers.Binary;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The texture paths Ground Zeroes' PC release has instead of the real ones in its effects and form variations:
	/// "/as/", a control character, 22 characters, filler up to the real path's length, and the extension. The 22 are
	/// base64 (with '\v' for A, a tab for K, '-' for '/' and '_' for '+') of two numbers, low byte first: the hash the
	/// archives know the file by (<see cref="G0sArchive.HashPath"/>, extension and all), then the name hash of the whole
	/// path with its extension. 164 of the 174 in the effects decode to names in the archives.
	/// </summary>
	public static class ScrambledPath
	{
		const string Start = "/as/";

		public static bool Is( string path ) => path != null && path.Length > Start.Length + 23 && path.StartsWith( Start, StringComparison.Ordinal ) && path[Start.Length] < ' ';

		/// <summary>The archives' hash of the file a scrambled path stands for; false for any other path.</summary>
		public static bool TryRead( string path, out ulong hash )
		{
			hash = 0;
			if ( !Is( path ) ) return false;
			Span<byte> bytes = stackalloc byte[18];
			for ( int i = 0; i < 24; i += 4 )
			{
				int bits = 0;
				for ( int k = 0; k < 4; k++ )
				{
					int value = i + k < 22 ? Value( path[Start.Length + 1 + i + k] ) : 0;
					if ( value < 0 ) return false;
					bits = bits << 6 | value;
				}
				bytes[i / 4 * 3] = (byte)( bits >> 16 );
				bytes[i / 4 * 3 + 1] = (byte)( bits >> 8 );
				bytes[i / 4 * 3 + 2] = (byte)bits;
			}
			hash = BinaryPrimitives.ReadUInt64LittleEndian( bytes );
			return true;
		}

		static int Value( char c )
		{
			if ( c == '\v' ) return 0;
			if ( c == '\t' ) return 10;
			if ( c >= 'A' && c <= 'Z' ) return c - 'A';
			if ( c >= 'a' && c <= 'z' ) return c - 'a' + 26;
			if ( c >= '0' && c <= '9' ) return c - '0' + 52;
			return c == '_' ? 62 : c == '-' ? 63 : -1;
		}
	}
}
