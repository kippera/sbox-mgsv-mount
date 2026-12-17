// Name lookup modelled on Atvaark/GzsTool (MIT): GzsTool.Core/Utility/Hashing.cs (ReadDictionary, ReadMd5Dictionary,
// TryGetFileNameFromHash, TryGetFileNameFromMd5Hash).

using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Turns file hashes back into paths using community name lists. Archives only store hashes, so a file is named only
	/// when its path is on a list.
	/// <para>
	/// QAR lists (e.g. GzsTool's or the MGSV QAR Dictionary Project's qar_dictionary.txt) hold one path per line, usually
	/// without an extension; the extension comes from the hash itself. Fpk lists hold full paths, matched by MD5.
	/// </para>
	/// Fill it once, then look names up from any thread (lookups don't change it).
	/// </summary>
	public sealed class NameDictionary
	{
		// Path hash (low 50 bits) -> path as listed, without extension.
		readonly Dictionary<ulong, string> qarNames = new Dictionary<ulong, string>();

		// MD5 of the path text -> path.
		readonly Dictionary<Md5Key, string> fpkNames = new Dictionary<Md5Key, string>();

		/// <summary>Number of distinct QAR path hashes known.</summary>
		public int QarNameCount => qarNames.Count;

		/// <summary>Number of distinct fpk names known.</summary>
		public int FpkNameCount => fpkNames.Count;

		/// <summary>Reads a QAR name list: one path per line, e.g. "/Assets/tpp/chara/sna/Scenes/sna0_main0_def". Blank lines are skipped; the first spelling of a hash wins.</summary>
		public void LoadQarNames( TextReader reader )
		{
			string line;
			while ( (line = reader.ReadLine()) != null )
			{
				line = line.Trim();
				if ( line.Length == 0 )
					continue;

				string path = Hashing.StripExtension( line );
				ulong key = Hashing.HashFileName( path, false ) & Hashing.PathMask;
				if ( !qarNames.ContainsKey( key ) )
					qarNames.Add( key, path );
			}
		}

		/// <summary>Reads an fpk name list: one full path per line, e.g. "/Assets/tpp/chara/sna/Scenes/sna0_main0_def.fmdl".</summary>
		public void LoadFpkNames( TextReader reader )
		{
			string line;
			while ( (line = reader.ReadLine()) != null )
			{
				line = line.Trim();
				if ( line.Length == 0 )
					continue;

				AddFpkName( line );
			}
		}

		/// <summary>Adds one full fpk entry path by hand.</summary>
		public void AddFpkName( string path )
		{
			var key = new Md5Key( Hashing.Md5Text( path ) );
			if ( !fpkNames.ContainsKey( key ) )
				fpkNames.Add( key, path );
		}

		/// <summary>Adds one QAR path (with or without extension) by hand.</summary>
		public void AddQarName( string path )
		{
			path = Hashing.StripExtension( path );
			ulong key = Hashing.HashFileName( path, false ) & Hashing.PathMask;
			if ( !qarNames.ContainsKey( key ) )
				qarNames.Add( key, path );
		}

		/// <summary>
		/// The full path, with extension, of a QAR entry hash, e.g. "/Assets/tpp/pack/mission2/init/init.fpk". False when
		/// the path isn't listed. When the hash's extension id is unknown the path comes back without an extension.
		/// </summary>
		public bool TryGetQarName( ulong hash, out string path )
		{
			if ( !qarNames.TryGetValue( hash & Hashing.PathMask, out string basePath ) )
			{
				path = null;
				return false;
			}

			path = Hashing.TryGetExtension( hash, out string extension ) ? basePath + "." + extension : basePath;
			return true;
		}

		/// <summary>
		/// The path of an fpk entry from the MD5 stored with it. Fpk entries also store their name as text, which is often
		/// already right: when <paramref name="entryNameHint"/> hashes to <paramref name="md5"/> it is returned as is.
		/// On failure <paramref name="path"/> is the MD5 in hex plus the hint's extension, as GzsTool names such files.
		/// </summary>
		public bool TryGetFpkName( byte[] md5, string entryNameHint, out string path )
		{
			if ( md5 == null || md5.Length != 16 )
				throw new ArgumentException( "An fpk name hash is 16 bytes", nameof( md5 ) );

			if ( !string.IsNullOrEmpty( entryNameHint ) && new Md5Key( Hashing.Md5Text( entryNameHint ) ).Equals( new Md5Key( md5 ) ) )
			{
				path = entryNameHint;
				return true;
			}

			if ( fpkNames.TryGetValue( new Md5Key( md5 ), out path ) )
				return true;

			string extension = "";
			if ( entryNameHint != null )
			{
				int dot = entryNameHint.LastIndexOf( '.' );
				if ( dot != -1 )
					extension = entryNameHint.Substring( dot );
			}

			path = BitConverter.ToString( md5 ).Replace( "-", "" ) + extension;
			return false;
		}

		// A 16-byte MD5 as two numbers, so it can key a dictionary by value.
		readonly struct Md5Key : IEquatable<Md5Key>
		{
			readonly ulong low;
			readonly ulong high;

			public Md5Key( byte[] md5 )
			{
				low = BitConverter.ToUInt64( md5, 0 );
				high = BitConverter.ToUInt64( md5, 8 );
			}

			public bool Equals( Md5Key other ) => low == other.low && high == other.high;

			public override bool Equals( object obj ) => obj is Md5Key other && Equals( other );

			public override int GetHashCode() => low.GetHashCode() ^ high.GetHashCode();
		}
	}
}
