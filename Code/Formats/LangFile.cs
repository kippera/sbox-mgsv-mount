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
	/// hash and its value's position relative to the values offset. Ground Zeroes' .lng (version 2) keys its entries by name
	/// instead; they're stored by the same hash. Engine-neutral.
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
			var file = new LangFile();
			// Version 2 (Ground Zeroes' .lng): string keys. After the count, the pairs' offset, the keys' and the values';
			// each pair the key's position among the keys (a zero-terminated name) and the value's among the values
			if ( U32( data, 4 ) == 2 && data.Length >= 28 )
			{
				int pairs = (int)U32( data, 16 ), names = (int)U32( data, 20 ), texts = (int)U32( data, 24 );
				if ( count < 0 || pairs < 28 || names < 28 || texts < 28 || (long)pairs + (long)count * 8 > data.Length )
					throw new InvalidDataException( "LANG file tables out of range" );
				for ( int i = 0; i < count; i++ )
				{
					int key = names + (int)U32( data, pairs + i * 8 ), at = texts + (int)U32( data, pairs + i * 8 + 4 ) + 2;
					if ( key < 0 || key >= data.Length || at < 0 || at >= data.Length ) continue;
					int keyEnd = key;
					while ( keyEnd < data.Length && data[keyEnd] != 0 ) keyEnd++;
					int end = at;
					while ( end < data.Length && data[end] != 0 ) end++;
					file.byHash[StrCode32( Encoding.ASCII.GetString( data.Slice( key, keyEnd - key ) ) )] = Encoding.UTF8.GetString( data.Slice( at, end - at ) );
				}
				return file;
			}
			int values = (int)U32( data, 16 );
			int keys = (int)U32( data, 20 );
			if ( count < 0 || values < 24 || keys < 24 || (long)keys + (long)count * 8 > data.Length )
				throw new InvalidDataException( "LANG file tables out of range" );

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
