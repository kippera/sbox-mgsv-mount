using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The textures a .uif layout names, decoded for <see cref="UifRaster"/>: found by their path hash in the archives,
	/// the packages, or the .pftxs bundle of the package the layout came from (the scope reticles' blurred masks live only
	/// there). Decoded once each.
	/// </summary>
	public sealed class UifTextures
	{
		readonly TextureLibrary library;
		readonly Dictionary<ulong, RasterTexture> decoded = new Dictionary<ulong, RasterTexture>();

		/// <summary>Textures that couldn't be found or read, for the log.</summary>
		public readonly List<string> Problems = new List<string>();

		public UifTextures( TextureLibrary library ) => this.library = library;

		/// <summary>Texture <paramref name="hash"/> as a layout in <paramref name="package"/> names it, or null.</summary>
		public RasterTexture Get( ulong hash, PackageInfo package )
		{
			lock ( decoded )
			{
				if ( decoded.TryGetValue( hash, out var known ) ) return known;
				RasterTexture texture = null;
				try
				{
					var source = library?.Find( new FmdlTexture { PathHash = hash }, package );
					if ( source == null ) Problems.Add( $"texture {hash:x16} not found" );
					else
					{
						var dds = library.ToDds( source, 0, out _ );
						var rgba = DdsDecoder.Decode( dds, out int width, out int height );
						if ( rgba == null ) Problems.Add( $"texture {source}: a format not decoded" );
						else texture = new RasterTexture { Width = width, Height = height, Rgba = rgba };
					}
				}
				catch ( InvalidDataException e ) { Problems.Add( $"texture {hash:x16}: {e.Message}" ); }
				decoded[hash] = texture;
				return texture;
			}
		}
	}
}
