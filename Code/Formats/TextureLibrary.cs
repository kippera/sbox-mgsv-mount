using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>Where one .ftex can be read from: an archive entry, a file inside an fpk, or a texture inside a .pftxs.</summary>
	public sealed class FtexSource
	{
		/// <summary>The .ftex path when known (always for archive files the dictionary names, and inside packages).</summary>
		public string Path;

		/// <summary>The archive hash of the .ftex (TPP: QAR hash; GZ: g0s hash), 0 when only the path is known.</summary>
		public ulong Hash;

		/// <summary>Exactly one of these is set.</summary>
		public FileLocation Location;
		public PackagedFile Packaged;
		public PftxsEntry Pftxs;

		/// <summary>Only this square of the texture, which is a sheet of 4 x 4, row by row; -1 for all of it.</summary>
		public int Square = -1;

		/// <summary>Where it came from, for messages.</summary>
		public string Origin;

		/// <summary>Identifies the texture across models (the same .ftex found twice gives the same key).</summary>
		public string Key => ( Hash != 0 ? Hash.ToString( "x16" ) : ( Path ?? "" ).ToLowerInvariant() ) + ( Square >= 0 ? $"#{Square}" : "" );

		public override string ToString() => Path ?? Hash.ToString( "x16" );
	}

	/// <summary>
	/// Finds the .ftex files models refer to and turns them into DDS files. A reference is looked up, in order:
	/// <list type="number">
	/// <item>in the archives (<see cref="FmdlTextureResolver"/>): about 97% of TPP's references and all of GZ's;</item>
	/// <item>inside the packages, by path (a few textures ship inside an fpk);</item>
	/// <item>in the .pftxs next to the model's package ("x.fpk" → "x.pftxs"): TPP keeps about 4,000 textures only in these
	/// preload bundles (the .ftex and its small levels; the large levels stay in the archives). Every unresolved TPP
	/// reference has such a sibling. Parsed bundles are kept in a small cache.</item>
	/// </list>
	/// Thread-safe. Engine-neutral.
	/// </summary>
	public sealed class TextureLibrary
	{
		readonly FileIndex index;
		readonly PackageIndex packages;
		readonly IFoxArchive qar;
		readonly object gate = new object();
		readonly LinkedList<(string Path, Dictionary<string, PftxsEntry> Entries)> bundles = new LinkedList<(string, Dictionary<string, PftxsEntry>)>();
		const int MaxBundles = 6;

		public TextureLibrary( FileIndex index, PackageIndex packages )
		{
			this.index = index;
			this.packages = packages;
			foreach ( var archive in index.Archives )
				if ( archive is QarArchive ) { qar = archive; break; }
		}

		/// <summary>The archive copy of an .ftex.</summary>
		public static FtexSource FromArchive( FileLocation location ) =>
			new FtexSource { Location = location, Hash = location.Entry.Hash, Path = location.Entry.Name, Origin = location.Archive.Name };

		/// <summary>An .ftex inside a package.</summary>
		public static FtexSource FromPackage( PackagedFile file ) =>
			new FtexSource { Packaged = file, Path = file.Path, Origin = file.Package.Label };

		/// <summary>
		/// The .ftex a model's texture reference means, or null when the game has none. <paramref name="modelPackage"/> is
		/// the package the model was read from (may be null).
		/// </summary>
		public FtexSource Find( FmdlTexture texture, PackageInfo modelPackage )
		{
			if ( texture == null ) return null;

			FileLocation location;
			if ( FmdlTextureResolver.TryResolve( texture, index, out location ) ) return FromArchive( location );

			PackagedFile packaged;
			if ( texture.FtexPath != null && packages != null && packages.TryGet( texture.FtexPath, out packaged ) ) return FromPackage( packaged );

			var bundle = Bundle( modelPackage );
			if ( bundle == null ) return null;
			PftxsEntry entry;
			ulong hash = FmdlTextureResolver.FtexHash( texture );
			if ( hash != 0 && bundle.TryGetValue( hash.ToString( "x16" ), out entry ) )
				return new FtexSource { Pftxs = entry, Hash = hash, Path = texture.FtexPath, Origin = BundleName( modelPackage ) };
			if ( texture.FtexPath != null && bundle.TryGetValue( Hashing.StripExtension( texture.FtexPath ).ToLowerInvariant(), out entry ) )
				return new FtexSource { Pftxs = entry, Path = texture.FtexPath, Origin = BundleName( modelPackage ) };
			return null;
		}

		/// <summary>
		/// The texture as a DDS file (header plus mip chain), its largest levels left out down to <paramref name="maxSize"/>
		/// pixels (0: all). A small 32-bit colour lookup volume (the NVG's) comes as a strip (<see cref="VolumeStrip"/>);
		/// null for cube maps and other volume textures, which props don't use. Throws
		/// <see cref="InvalidDataException"/> on damaged data.
		/// </summary>
		public byte[] ToDds( FtexSource source, int maxSize, out FtexFile ftex )
		{
			byte[] bytes;
			Func<int, byte[]> sides;
			if ( source.Location != null )
			{
				bytes = source.Location.Read();
				sides = FtexLookup.SideFiles( index, source.Location );
			}
			else if ( source.Packaged != null )
			{
				var file = source.Packaged;
				bytes = packages.Read( file );
				sides = FtexLookup.SideFiles( index, file.Path, path =>
				{
					PackagedFile side;
					return packages.TryGet( file.Package.Path ?? "", path, out side ) ? packages.Read( side ) : null;
				} );
			}
			else if ( source.Pftxs != null )
			{
				var entry = source.Pftxs;
				bytes = entry.Ftex;
				sides = number =>
				{
					byte[] side;
					if ( entry.SideFiles.TryGetValue( number, out side ) ) return side;
					FileLocation location;
					if ( entry.Hash != 0 && qar != null ) return index.TryGet( FtexLookup.SideFileHash( qar, entry.Hash, number ), out location ) ? location.Read() : null;
					if ( entry.Path != null ) return index.TryGet( entry.Path + "." + number + ".ftexs", out location ) ? location.Read() : null;
					return null;
				};
			}
			else throw new InvalidOperationException( "Texture source has nothing to read" );

			ftex = FtexFile.Read( bytes );
			int skipped;
			// A small colour lookup volume (the NVG's, 16 x 16 x 16) as the strip s&box's ColorGrading takes
			if ( ftex.TextureType == FtexTextureType.Volume && ftex.PixelFormat == FtexPixelFormat.B8G8R8A8 && ftex.MipCount <= 1 && ftex.Width * ftex.Depth <= 4096 )
				return VolumeStrip( ftex.ToDds( sides, 0, out skipped ) );
			if ( ftex.TextureType != FtexTextureType.Texture2D ) return null;
			if ( source.Square >= 0 ) return CutSquare( ftex.ToDds( sides, maxSize * 4, out skipped ), source.Square );
			return ftex.ToDds( sides, maxSize, out skipped );
		}

		/// <summary>
		/// An uncompressed 32-bit volume DDS as a 2D one with its slices side by side (width x depth wide, height high): the
		/// layout s&amp;box's colour grading reads a lookup table in (blue picks the cell, red runs across it, green down it).
		/// Null when it isn't such a volume.
		/// </summary>
		public static byte[] VolumeStrip( byte[] dds )
		{
			if ( dds is null || dds.Length < 128 ) return null;
			int Int( int at ) => BitConverter.ToInt32( dds, at );
			int height = Int( 12 ), width = Int( 16 ), depth = Int( 24 ), bits = Int( 88 );
			const int header = 128;
			if ( System.Text.Encoding.ASCII.GetString( dds, 84, 4 ) == "DX10" || bits != 32 || depth < 1 || dds.Length < header + width * height * depth * 4 ) return null;
			var strip = new byte[header + width * height * depth * 4];
			Array.Copy( dds, strip, header );
			void Put( int at, int value ) => BitConverter.GetBytes( value ).CopyTo( strip, at );
			Put( 8, Int( 8 ) & ~0x800000 & ~0x20000 ); // no depth, no mips
			Put( 16, width * depth );
			Put( 20, width * depth * 4 );
			Put( 24, 0 );
			Put( 28, 0 );
			Put( 108, 0x1000 ); // a plain texture
			Put( 112, 0 );
			for ( int z = 0; z < depth; z++ )
				for ( int y = 0; y < height; y++ )
					Array.Copy( dds, header + ( ( z * height + y ) * width ) * 4, strip, header + ( y * width * depth + z * width ) * 4, width * 4 );
			return strip;
		}

		/// <summary>One square of a 4 x 4 sheet in blocks of 4 x 4 pixels, at every size down to one block.</summary>
		public static byte[] CutSquare( byte[] dds, int square )
		{
			int Int( int at ) => BitConverter.ToInt32( dds, at );
			int height = Int( 12 ), width = Int( 16 ), levels = Math.Max( Int( 28 ), 1 );
			string kind = System.Text.Encoding.ASCII.GetString( dds, 84, 4 );
			int header = kind == "DX10" ? 148 : 128;
			// BC1 and BC4 (in the longer header by number) have 8 bytes a block, all others 16
			int format = kind == "DX10" ? Int( 128 ) : 0;
			int block = kind == "DXT1" || kind == "ATI1" || kind == "BC4U" || format is 70 or 71 or 72 or 79 or 80 or 81 ? 8 : 16;
			if ( width % 16 != 0 || height % 16 != 0 ) throw new InvalidDataException( $"a sheet of {width} x {height} can't be cut" );
			using var result = new MemoryStream();
			result.Write( dds, 0, header );
			int from = header, kept = 0;
			for ( int level = 0; level < levels; level++, kept++ )
			{
				int across = Math.Max( width >> level, 1 ), down = Math.Max( height >> level, 1 );
				if ( across < 16 || down < 16 ) break;
				int row = across / 4 * block, wide = across / 16, high = down / 16;
				if ( from + row * (down / 4) > dds.Length ) throw new InvalidDataException( "the sheet is cut short" );
				for ( int y = 0; y < high; y++ ) result.Write( dds, from + (square / 4 * high + y) * row + square % 4 * wide * block, wide * block );
				from += row * (down / 4);
			}
			var bytes = result.ToArray();
			BitConverter.GetBytes( height / 4 ).CopyTo( bytes, 12 );
			BitConverter.GetBytes( width / 4 ).CopyTo( bytes, 16 );
			BitConverter.GetBytes( width / 16 * (height / 16) * block ).CopyTo( bytes, 20 );
			BitConverter.GetBytes( kept ).CopyTo( bytes, 28 );
			return bytes;
		}

		static readonly ulong PftxsTypeBits = Hashing.HashFileNameWithExtension( "/a.pftxs" ) & ~( ( 1UL << Hashing.ExtensionShift ) - 1 );

		static string BundleName( PackageInfo package ) =>
			package.Path != null ? Hashing.StripExtension( package.Path ) + ".pftxs" : package.Label + ".pftxs";

		/// <summary>The textures in the .pftxs next to a package, by hash (hex) or by lower-case path without extension.</summary>
		Dictionary<string, PftxsEntry> Bundle( PackageInfo package )
		{
			if ( package?.Location == null ) return null;
			string packagePath = package.Path;
			// Unnamed packages (Survive's mission packs): the sibling bundle has the same path hash under the pftxs id
			ulong siblingHash = ( package.Location.Entry.Hash & ( ( 1UL << Hashing.ExtensionShift ) - 1 ) ) | PftxsTypeBits;
			string path = packagePath != null ? Hashing.StripExtension( packagePath ) + ".pftxs" : siblingHash.ToString( "x16" );

			lock ( gate )
			{
				for ( var node = bundles.First; node != null; node = node.Next )
				{
					if ( !string.Equals( node.Value.Path, path, StringComparison.OrdinalIgnoreCase ) ) continue;
					bundles.Remove( node );
					bundles.AddFirst( node );
					return node.Value.Entries;
				}
			}

			FileLocation location;
			if ( !( packagePath != null ? index.TryGet( path, out location ) : index.TryGet( siblingHash, out location ) ) ) return null;
			var file = PftxsFile.Read( location.Read() );
			var entries = new Dictionary<string, PftxsEntry>();
			foreach ( var entry in file.Entries )
			{
				if ( entry.Hash != 0 ) entries[entry.Hash.ToString( "x16" )] = entry;
				if ( entry.Path != null ) entries[entry.Path.ToLowerInvariant()] = entry;
			}

			lock ( gate )
			{
				bundles.AddFirst( (path, entries) );
				while ( bundles.Count > MaxBundles ) bundles.RemoveLast();
			}
			return entries;
		}
	}
}
