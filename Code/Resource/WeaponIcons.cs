using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A weapon's menu icon (<see cref="WeaponRecipe.Icon"/>, the game's .ftex) as the texture resource the mount registered
/// for it (FoxMount registers every named .ftex), the way models' materials load theirs: decoded from the game files
/// when first drawn, never kept in the project.
/// </summary>
internal static class WeaponIcons
{
	/// <summary>The icon's texture resource path, or null when the game has none (or the mount didn't register it).</summary>
	internal static string ResourceOf( FoxMount host, string gamePath )
	{
		if ( host is null || string.IsNullOrEmpty( gamePath ) ) return null;
		FtexSource source = host.Files is { } files && files.TryGet( gamePath, out var location ) ? TextureLibrary.FromArchive( location )
			: host.Packages is { } packages && packages.TryGet( gamePath, out var packaged ) ? TextureLibrary.FromPackage( packaged ) : null;
		return source is null ? null : host.TextureLoaderFor( source )?.Path;
	}
}
