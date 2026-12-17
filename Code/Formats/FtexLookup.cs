using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Finds an .ftex's ".N.ftexs" side files. In both games the side files are separate archive entries with the same
	/// path as the .ftex and a different extension, so their archive hash is the .ftex's with the extension bits
	/// swapped: a QAR hash keeps its extension id from bit 51 up, a g0s hash its type index from bit 52 up. That works
	/// for unnamed entries too.
	/// </summary>
	public static class FtexLookup
	{
		const int MaxSideFiles = 6;

		static readonly ulong[] QarIds = new ulong[MaxSideFiles + 1];
		static readonly ulong[] G0sTypes = new ulong[MaxSideFiles + 1];

		static FtexLookup()
		{
			for ( int n = 1; n <= MaxSideFiles; n++ )
			{
				QarIds[n] = Hashing.HashFileNameWithExtension( "/a." + n + ".ftexs" ) >> Hashing.ExtensionShift;
				// Ground Zeroes knows 1..5.ftexs only; HashPath gives type 0 for the rest, which never matches.
				G0sTypes[n] = G0sArchive.HashPath( "/a." + n + ".ftexs" ) >> 52;
			}
		}

		/// <summary>The archive hash of side file <paramref name="number"/> (1..6) of the .ftex with hash <paramref name="ftexHash"/>.</summary>
		public static ulong SideFileHash( IFoxArchive archive, ulong ftexHash, int number )
		{
			if ( number < 1 || number > MaxSideFiles ) throw new ArgumentOutOfRangeException( nameof( number ) );
			if ( archive is G0sArchive )
				return (ftexHash & ((1UL << 52) - 1)) | (G0sTypes[number] << 52);
			return (ftexHash & ((1UL << Hashing.ExtensionShift) - 1)) | (QarIds[number] << Hashing.ExtensionShift);
		}

		/// <summary>
		/// A reader for <see cref="FtexFile.ToDds(Func{int, byte[]})"/>: side file N of the .ftex at
		/// <paramref name="ftex"/>, looked up by hash in <paramref name="index"/>, or null when the game has no such file.
		/// </summary>
		public static Func<int, byte[]> SideFiles( FileIndex index, FileLocation ftex )
		{
			return number =>
			{
				if ( number < 1 || number > MaxSideFiles ) return null;
				FileLocation location;
				return index.TryGet( SideFileHash( ftex.Archive, ftex.Entry.Hash, number ), out location ) ? location.Read() : null;
			};
		}

		/// <summary>
		/// A reader for an .ftex known only by path (e.g. one inside an fpk): side file N is "&lt;path without
		/// extension&gt;.N.ftexs", looked up first with <paramref name="local"/> (e.g. the same package; may be null),
		/// then by path in <paramref name="index"/>.
		/// </summary>
		public static Func<int, byte[]> SideFiles( FileIndex index, string ftexPath, Func<string, byte[]> local )
		{
			string stem = Hashing.StripExtension( ftexPath );
			return number =>
			{
				string path = stem + "." + number + ".ftexs";
				var bytes = local == null ? null : local( path );
				if ( bytes != null ) return bytes;
				FileLocation location;
				return index != null && index.TryGet( path, out location ) ? location.Read() : null;
			};
		}
	}
}
