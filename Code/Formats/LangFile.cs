using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A Fox Engine language table (.lng / .lng2, magic "LANG"): the game's display text, keyed by the StrCode32 of a lang
	/// id ("name_wp_1000" → "AM D114"). Layout as Atvaark's FoxEngine translation tool (MIT) reads it: magic, version,
	/// "BE" or "LE" (the byte order of every number after it), entry count, values offset, keys offset; at the values
	/// offset each entry is a 16-bit colour then a zero-terminated UTF-8 string; at the keys offset each key is the id's
	/// hash and its value's position relative to the values offset. Engine-neutral.
	/// </summary>
	public sealed class LangFile
	{
		readonly Dictionary<uint, string> byHash = new Dictionary<uint, string>();

		/// <summary>How many entries the table holds.</summary>
		public int Count => byHash.Count;

		/// <summary>The text for a lang id ("name_wp_1000"), or null.</summary>
		public string Get( string langId ) => langId != null && byHash.TryGetValue( StrCode32( langId ), out var text ) ? text : null;

		/// <summary>The text for a lang id's hash, or null.</summary>
		public string Get( uint hash ) => byHash.TryGetValue( hash, out var text ) ? text : null;

		/// <summary>Every entry: its id's hash and its text.</summary>
		public IEnumerable<KeyValuePair<uint, string>> Entries => byHash;

		/// <summary>The hash lang ids are keyed by: the low 32 bits of StrCode64.</summary>
		public static uint StrCode32( string langId ) => (uint)FmdlNames.Hash( langId );

		public static LangFile Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < 24 || data[0] != 'L' || data[1] != 'A' || data[2] != 'N' || data[3] != 'G' )
				throw new InvalidDataException( "Not a LANG file" );
			bool big = data[8] == 'B' && data[9] == 'E';
			if ( !big && !( data[8] == 'L' && data[9] == 'E' ) ) throw new InvalidDataException( "LANG file without a byte order mark" );

			uint U32( ReadOnlySpan<byte> d, int at ) => big
				? (uint)( d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3] )
				: (uint)( d[at] | d[at + 1] << 8 | d[at + 2] << 16 | d[at + 3] << 24 );

			int count = (int)U32( data, 12 );
			int values = (int)U32( data, 16 );
			int keys = (int)U32( data, 20 );
			if ( count < 0 || values < 24 || keys < 24 || (long)keys + (long)count * 8 > data.Length )
				throw new InvalidDataException( "LANG file tables out of range" );

			var file = new LangFile();
			for ( int i = 0; i < count; i++ )
			{
				uint hash = U32( data, keys + i * 8 );
				int at = values + (int)U32( data, keys + i * 8 + 4 ) + 2;
				if ( at < 0 || at >= data.Length ) continue;
				int end = at;
				while ( end < data.Length && data[end] != 0 ) end++;
				file.byHash[hash] = Encoding.UTF8.GetString( data.Slice( at, end - at ) );
			}
			return file;
		}
	}
}
