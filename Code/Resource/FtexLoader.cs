using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// An .ftex texture (with its .ftexs side files) as an s&amp;box texture: converted to a DDS in memory and handed to the
/// engine's DDS reader, which takes the games' BC1/BC3, BGRA and greyscale formats as they are. Levels larger than
/// <see cref="FoxMount.MaxTextureSize"/> are left out. A small colour-grading volume (the NVG's 16 x 16 x 16 lookup)
/// loads as the 2D strip s&amp;box's ColorGrading takes as its LookupTexture (256 x 16, the slices side by side; see
/// <see cref="Formats.TextureLibrary.VolumeStrip"/>). Cube maps and other volumes load as a plain grey stand-in.
/// </summary>
internal sealed class FtexLoader( FtexSource source ) : ResourceLoader<FoxMount>
{
	internal FtexSource Source => source;

	protected override object Load()
	{
		try
		{
			var texture = Host.CreateTexture( source );
			if ( texture is not null ) return texture;
			Log.Info( $"{Host.LogName}: {source} is a cube map or volume texture, which only 2D textures are loaded as; showing grey" );
			return PropMaterials.Flat( "grey", new Color32( 128, 128, 128, 255 ) );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: couldn't read texture {source} from {source.Origin}" );
			throw;
		}
	}
}
