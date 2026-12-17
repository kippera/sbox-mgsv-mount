// The fox2/.parts header and string table layout follow Atvaark/FoxTool (MIT), FoxTool/Fox/FoxFile.cs and
// FoxStringLookupLiteral.cs. Only the string table is read here.
using System;
using System.Collections.Generic;
using System.Text;

namespace FoxEngine.Formats
{
	public static partial class SoldierTables
	{
		/// <summary>
		/// The file paths a .parts (or .fox2) file names, in the order of its string table: the model (.fmdl), rig
		/// (.frdv, .frig), connection points (.fcnp), physics, sounds and so on. A .parts is a binary DataSet whose
		/// "modelFile", "gameRigFile" and similar properties point into a table of hashed strings; this reads that table
		/// (header: magic 0x786f62f2, 0x35, entity count, string table offset; then entries of u64 hash, i32 length,
		/// bytes, ended by a zero hash) and keeps the entries that look like paths ("/Assets/..." with an extension).
		/// Returns an empty list for anything that isn't a DataSet.
		/// </summary>
		public static List<string> ReadPartsPaths( ReadOnlySpan<byte> data )
		{
			var paths = new List<string>();
			if ( data.Length < 32 || BitConverter.ToUInt32( data.Slice( 0, 4 ) ) != 0x786f62f2 ) return paths;
			int at = BitConverter.ToInt32( data.Slice( 12, 4 ) );
			while ( at >= 0 && at + 8 <= data.Length )
			{
				ulong hash = BitConverter.ToUInt64( data.Slice( at, 8 ) );
				if ( hash == 0 || at + 12 > data.Length ) break;
				int length = BitConverter.ToInt32( data.Slice( at + 8, 4 ) );
				at += 12;
				if ( length < 0 || at + length > data.Length ) break;
				var text = Encoding.UTF8.GetString( data.Slice( at, length ) );
				at += length;
				if ( text.StartsWith( "/Assets/", StringComparison.Ordinal ) && text.IndexOf( '.' ) > 0 ) paths.Add( text );
			}
			return paths;
		}
	}
}
