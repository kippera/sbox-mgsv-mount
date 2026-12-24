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

		// Misses by texture and package: a texture only in one package's .pftxs bundle is found for that package's layouts
		readonly HashSet<(ulong, PackageInfo)> missing = new HashSet<(ulong, PackageInfo)>();

		/// <summary>Textures that couldn't be found or read, for the log.</summary>
		public readonly List<string> Problems = new List<string>();

		readonly Func<ulong, string> nameOf;

		/// <summary><paramref name="nameOf"/>: a texture's path from its hash when the library's find has none (the name dictionary), to tell "_clp" textures.</summary>
		public UifTextures( TextureLibrary library, Func<ulong, string> nameOf = null )
		{
			this.library = library;
			this.nameOf = nameOf;
		}

		/// <summary>Texture <paramref name="hash"/> as a layout in <paramref name="package"/> names it, or null.</summary>
		public RasterTexture Get( ulong hash, PackageInfo package )
		{
			lock ( decoded )
			{
				if ( decoded.TryGetValue( hash, out var known ) ) return known;
				if ( missing.Contains( (hash, package) ) ) return null;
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
						else
						{
							string path = source.Path ?? source.Pftxs?.Path ?? nameOf?.Invoke( hash );
							texture = new RasterTexture { Width = width, Height = height, Rgba = rgba, Clamp = path?.Contains( "_clp", StringComparison.OrdinalIgnoreCase ) == true };
						}
					}
				}
				catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException or IOException or NotSupportedException )
				{
					Problems.Add( $"texture {hash:x16}: {e.Message}" );
				}
				if ( texture == null ) missing.Add( (hash, package) );
				else decoded[hash] = texture;
				return texture;
			}
		}
	}
}
