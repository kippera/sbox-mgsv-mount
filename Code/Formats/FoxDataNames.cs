// Name lookup modelled on Atvaark/FoxTool (MIT): FoxTool/Hashing.cs (HashString), FoxTool/Fox/FoxLookupTable.cs and
// FoxTool/Program.cs (ReadGlobalHashNameDictionary, which reads fox_dictionary.txt).
using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The global list of known DataSet strings (class names, property names, paths), keyed by their StrCode hash. A
	/// .fox2 or .parts file stores every string as a hash and usually carries the text in its own string table; this
	/// list names the hashes a file leaves out, as FoxTool's fox_dictionary.txt does. Fill it once, then read it from any
	/// thread.
	/// </summary>
	public sealed class FoxDataNames
	{
		readonly Dictionary<ulong, string> names = new Dictionary<ulong, string>();

		/// <summary>Number of distinct hashes known.</summary>
		public int Count => names.Count;

		/// <summary>
		/// The 48-bit StrCode hash DataSets use for every string: CityHash64 (v1.0) of the text plus a terminating zero,
		/// seeded with 0x9ae16a3b2f90404f and (first byte &lt;&lt; 16) + length. The same as GzsTool's legacy file name hash
		/// without stripping the extension.
		/// </summary>
		public static ulong StrCode( string text ) => Hashing.HashFileNameLegacy( text ?? "", false );

		/// <summary>StrCode of the empty string (0xb8a0bf169f98): how most files store an unset string. A stored 0 also means empty.</summary>
		public static readonly ulong EmptyHash = StrCode( "" );

		/// <summary>Adds one string; the first text seen for a hash wins.</summary>
		public void Add( string text )
		{
			if ( string.IsNullOrEmpty( text ) ) return;
			ulong hash = StrCode( text );
			if ( !names.ContainsKey( hash ) ) names.Add( hash, text );
		}

		/// <summary>Reads one string per line (blank lines skipped, surrounding white space and a UTF-8 byte order mark trimmed).</summary>
		public void Load( TextReader reader )
		{
			string line;
			while ( (line = reader.ReadLine()) != null )
			{
				line = line.Trim().TrimStart( '﻿' );
				if ( line.Length > 0 ) Add( line );
			}
		}

		/// <summary>
		/// Adds every file path the game is known to hold: the named archive files and the named files inside packages,
		/// with their extensions (how DataSets store file references). Ground Zeroes' files scramble most of their own
		/// path strings, so this is what names their references to real files. Returns how many new hashes were added.
		/// </summary>
		public int AddKnownPaths( FileIndex files, PackageIndex packages )
		{
			int before = names.Count;
			if ( files != null )
				foreach ( var path in files.Named.Keys ) Add( path );
			if ( packages != null )
				foreach ( var package in packages.Packages )
					foreach ( var file in package.Files )
						if ( file.Named ) Add( file.Path );
			return names.Count - before;
		}

		/// <summary>The text for a hash, or false.</summary>
		public bool TryGet( ulong hash, out string text ) => names.TryGetValue( hash, out text );
	}
}
