using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The strings of an <see cref="IndexCache"/>: every distinct path once, each stored as a folder number plus the
	/// part after the last '/'. Game paths share few folders among many files, so this roughly halves the text before
	/// compression. Id 0 is null.
	/// </summary>
	internal sealed class PathTable
	{
		readonly Dictionary<string, int> ids = new Dictionary<string, int>( StringComparer.Ordinal );
		readonly List<string> paths = new List<string> { null };

		/// <summary>The id of a path (0 for null), adding it when new.</summary>
		public int Add( string path )
		{
			if ( path == null ) return 0;
			if ( ids.TryGetValue( path, out int id ) ) return id;
			id = paths.Count;
			paths.Add( path );
			ids.Add( path, id );
			return id;
		}

		/// <summary>The id of a path already added.</summary>
		public int this[string path] => path == null ? 0 : ids[path];

		public void Write( BinaryWriter writer )
		{
			var folders = new Dictionary<string, int>( StringComparer.Ordinal ) { { "", 0 } };
			var folderList = new List<string> { "" };
			var folderOf = new int[paths.Count];
			for ( int i = 1; i < paths.Count; i++ )
			{
				string folder = paths[i].Substring( 0, paths[i].LastIndexOf( '/' ) + 1 );
				if ( !folders.TryGetValue( folder, out int f ) )
				{
					f = folderList.Count;
					folderList.Add( folder );
					folders.Add( folder, f );
				}
				folderOf[i] = f;
			}

			writer.Write7BitEncodedInt( folderList.Count );
			foreach ( var folder in folderList ) writer.Write( folder );
			writer.Write7BitEncodedInt( paths.Count );
			for ( int i = 1; i < paths.Count; i++ )
			{
				writer.Write7BitEncodedInt( folderOf[i] );
				writer.Write( paths[i].Substring( folderList[folderOf[i]].Length ) );
			}
		}

		/// <summary>Reads a table written by <see cref="Write"/>; the result maps id to path.</summary>
		public static string[] Read( BinaryReader reader )
		{
			int folderCount = reader.Read7BitEncodedInt();
			if ( folderCount < 1 || folderCount > 10000000 ) throw new InvalidDataException( "bad folder count" );
			var folders = new string[folderCount];
			for ( int i = 0; i < folderCount; i++ ) folders[i] = reader.ReadString();

			int count = reader.Read7BitEncodedInt();
			if ( count < 1 || count > 50000000 ) throw new InvalidDataException( "bad path count" );
			var result = new string[count];

			// Each path is built in one allocation: the folder's characters, then the name's bytes as BinaryWriter wrote
			// them (length, then UTF-8; game paths are ASCII, anything else goes through the decoder).
			var bytes = new byte[256];
			var chars = new char[512];
			for ( int i = 1; i < count; i++ )
			{
				int folderId = reader.Read7BitEncodedInt();
				if ( (uint)folderId >= (uint)folderCount ) throw new InvalidDataException( "bad folder id" );
				string folder = folders[folderId];
				int length = reader.Read7BitEncodedInt();
				if ( length < 0 || length > 1 << 20 ) throw new InvalidDataException( "bad path length" );
				if ( bytes.Length < length ) bytes = new byte[length];
				for ( int got = 0; got < length; )
				{
					int n = reader.Read( bytes, got, length - got );
					if ( n <= 0 ) throw new EndOfStreamException();
					got += n;
				}

				if ( chars.Length < folder.Length + length ) chars = new char[folder.Length + length];
				folder.CopyTo( 0, chars, 0, folder.Length );
				bool ascii = true;
				for ( int b = 0; b < length && ascii; b++ ) ascii = bytes[b] < 0x80;
				int total;
				if ( ascii )
				{
					for ( int b = 0; b < length; b++ ) chars[folder.Length + b] = (char)bytes[b];
					total = folder.Length + length;
				}
				else
				{
					total = folder.Length + Encoding.UTF8.GetChars( bytes, 0, length, chars, folder.Length );
				}
				result[i] = new string( chars, 0, total );
			}
			return result;
		}
	}
}
