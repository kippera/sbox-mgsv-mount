// Layout from kapuragu/FoxEngineTemplates (MIT) pftxs.bt, checked against both games' files (the Ground Zeroes
// version 1 header and "PSUB" blocks differ from the template and are described here as found).
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>One texture inside a .pftxs package: its .ftex and the side files packed with it.</summary>
	public sealed class PftxsEntry
	{
		/// <summary>The .ftex's QAR hash (The Phantom Pain); 0 in Ground Zeroes, which names entries by path.</summary>
		public ulong Hash;

		/// <summary>The texture's path without extension (Ground Zeroes); null in The Phantom Pain.</summary>
		public string Path;

		/// <summary>The .ftex bytes.</summary>
		public byte[] Ftex;

		/// <summary>Side files packed with it, by number (1 = ".1.ftexs"). Usually only the small levels; the rest stay in the archives.</summary>
		public Dictionary<int, byte[]> SideFiles = new Dictionary<int, byte[]>();
	}

	/// <summary>
	/// A .pftxs texture package ("PFTX"): a preload bundle of .ftex files, each with its first side file(s), so a
	/// level can show low-resolution textures before the rest streams in from the texture archives.
	/// <para>
	/// The Phantom Pain (version 2.0): a header (magic, version, list offset, list count) and "TEXL" lists of "FTEX"
	/// blocks. A block holds its size, the .ftex's QAR hash and a table of files (QAR hash, offset from the block,
	/// size): the .ftex and its .N.ftexs, named by the hash's extension bits.
	/// </para>
	/// <para>
	/// Ground Zeroes (version 1.0): magic, version, file size, count, data offset, then (name offset, .ftex size) per
	/// texture and a name table. A name starting with "@" is in the previous name's folder. At the data offset each
	/// texture's .ftex is followed by "PSUB", a side file count and (absolute offset, size) per side file, numbered
	/// from 1.
	/// </para>
	/// </summary>
	public sealed class PftxsFile
	{
		const uint Magic = 0x58544650; // "PFTX"
		const uint TexList = 0x4C584554; // "TEXL"
		const uint FtexMagic = 0x58455446; // "FTEX"
		const uint SubMagic = 0x42555350; // "PSUB"

		readonly List<PftxsEntry> entries = new List<PftxsEntry>();

		/// <summary>Format version: 2.0 in The Phantom Pain, 1.0 in Ground Zeroes.</summary>
		public float Version { get; private set; }

		/// <summary>The textures in the package.</summary>
		public IReadOnlyList<PftxsEntry> Entries => entries;

		/// <summary>True when the data starts with "PFTX".</summary>
		public static bool IsPftxs( ReadOnlySpan<byte> data )
		{
			return data.Length >= 16 && BinaryPrimitives.ReadUInt32LittleEndian( data ) == Magic;
		}

		/// <summary>Parses a package, copying each file out.</summary>
		public static PftxsFile Read( byte[] data )
		{
			if ( data == null || !IsPftxs( data ) ) throw new InvalidDataException( "Not a pftxs package" );
			var file = new PftxsFile { Version = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( 4 ) ) };
			if ( file.Version >= 2.0f ) file.ReadVersion2( data );
			else file.ReadVersion1( data );
			return file;
		}

		void ReadVersion2( byte[] data )
		{
			int listOffset = U32( data, 8 );
			int listCount = U32( data, 12 );
			for ( int l = 0, at = listOffset; l < listCount; l++ )
			{
				// List: type, size (including this 16-byte header), entry count, 0
				uint type = (uint)U32( data, at );
				int size = U32( data, at + 4 );
				int count = U32( data, at + 8 );
				if ( size < 16 || (long)at + size > data.Length ) throw new InvalidDataException( "Pftxs list runs past the end" );
				if ( type == TexList )
				{
					int block = at + 16;
					for ( int e = 0; e < count; e++ )
					{
						// Block: "FTEX", block size, .ftex hash (u64), file count, 12 zero bytes, then 16 bytes per file
						if ( (uint)U32( data, block ) != FtexMagic ) throw new InvalidDataException( "Pftxs block is not FTEX" );
						int blockSize = U32( data, block + 4 );
						var entry = new PftxsEntry { Hash = BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( block + 8 ) ) };
						int files = U32( data, block + 16 );
						for ( int f = 0; f < files; f++ )
						{
							int record = block + 32 + f * 16;
							ulong hash = BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( record ) );
							var bytes = Slice( data, block + U32( data, record + 8 ), U32( data, record + 12 ) );
							string extension;
							if ( hash == entry.Hash ) entry.Ftex = bytes;
							else if ( Hashing.TryGetExtension( hash, out extension ) && extension.EndsWith( ".ftexs", StringComparison.Ordinal ) )
								entry.SideFiles[extension[0] - '0'] = bytes;
							// One Metal Gear Survive block (mafr_factory.pftxs) heads itself with the right path but the wrong
							// extension id; its .ftex record carries the real hash, which then names the entry.
							else if ( extension == "ftex" && (hash & SamePath) == (entry.Hash & SamePath) && entry.Ftex == null )
							{
								entry.Ftex = bytes;
								entry.Hash = hash;
							}
						}
						if ( entry.Ftex == null ) throw new InvalidDataException( "Pftxs block has no .ftex" );
						entries.Add( entry );
						block += blockSize;
					}
				}
				at += size;
			}
		}

		/// <summary>The path part of a QAR hash: everything below the extension id, the meta flag included.</summary>
		const ulong SamePath = (1UL << Hashing.ExtensionShift) - 1;

		void ReadVersion1( byte[] data )
		{
			int count = U32( data, 12 );
			int dataOffset = U32( data, 16 );
			if ( count < 0 || 20L + count * 8L > data.Length ) throw new InvalidDataException( "Pftxs table runs past the end" );

			string folder = "";
			int at = dataOffset;
			for ( int i = 0; i < count; i++ )
			{
				string name = CString( data, U32( data, 20 + i * 8 ) );
				int ftexSize = U32( data, 24 + i * 8 );
				if ( name.StartsWith( "@", StringComparison.Ordinal ) ) name = folder + name.Substring( 1 );
				folder = name.Substring( 0, name.LastIndexOf( '/' ) + 1 );

				var entry = new PftxsEntry { Path = name, Ftex = Slice( data, at, ftexSize ) };
				at += ftexSize;
				if ( (uint)U32( data, at ) != SubMagic ) throw new InvalidDataException( "Pftxs texture is not followed by PSUB" );
				int subs = U32( data, at + 4 );
				int end = at + 8 + subs * 8;
				for ( int s = 0; s < subs; s++ )
				{
					int offset = U32( data, at + 8 + s * 8 ), size = U32( data, at + 12 + s * 8 );
					entry.SideFiles[s + 1] = Slice( data, offset, size );
					end = Math.Max( end, offset + size );
				}
				entries.Add( entry );
				at = (end + 15) & ~15;
			}
		}

		static int U32( byte[] data, int offset )
		{
			if ( offset < 0 || offset + 4 > data.Length ) throw new InvalidDataException( "Pftxs read past the end" );
			return BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( offset ) );
		}

		static byte[] Slice( byte[] data, int offset, int size )
		{
			if ( offset < 0 || size < 0 || (long)offset + size > data.Length ) throw new InvalidDataException( "Pftxs file lies outside the package" );
			return data.AsSpan( offset, size ).ToArray();
		}

		static string CString( byte[] data, int offset )
		{
			int end = Array.IndexOf( data, (byte)0, offset );
			if ( offset < 0 || end < 0 ) throw new InvalidDataException( "Pftxs name runs past the end" );
			return Encoding.ASCII.GetString( data, offset, end - offset );
		}
	}
}
