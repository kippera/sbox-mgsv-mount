using System;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Finds the .ftex file a model's texture reference means.
	/// <list type="bullet">
	/// <item>TPP stores the PathCode64 of the .ftex path, which is exactly the file's QAR entry hash
	/// (<see cref="Hashing.HashFileNameWithExtension"/> of "/Assets/.../name.ftex": path hash plus the ftex extension id
	/// 685 in the top 13 bits), so it is looked up by hash.</item>
	/// <item>GZ stores the folder and the source image name ("name.tga", "name.psd"); the game loads
	/// folder + name + ".ftex", which is looked up by path, then by its g0s hash.</item>
	/// </list>
	/// </summary>
	public static class FmdlTextureResolver
	{
		/// <summary>GZ: the .ftex path for a folder and a stored image name, e.g. "/Assets/gz/x/" + "y_bsm.tga" -> "/Assets/gz/x/y_bsm.ftex".</summary>
		public static string GzFtexPath( string folder, string fileName )
		{
			if ( string.IsNullOrEmpty( fileName ) ) return null;
			folder = (folder ?? "").Replace( '\\', '/' );
			if ( folder.Length > 0 && !folder.EndsWith( "/", StringComparison.Ordinal ) ) folder += "/";
			int dot = fileName.IndexOf( '.' );
			string stem = dot < 0 ? fileName : fileName.Substring( 0, dot );
			return folder + stem + ".ftex";
		}

		/// <summary>
		/// The archive hash the .ftex is stored under: TPP's QAR hash (as stored in the model) or GZ's g0s hash of the
		/// .ftex path. Use it to look the texture up in other containers (pftxs packages) when the file index lacks it.
		/// </summary>
		public static ulong FtexHash( FmdlTexture texture )
		{
			if ( texture.PathHash != 0 ) return texture.PathHash;
			return texture.FtexPath == null ? 0 : G0sArchive.HashPath( texture.FtexPath );
		}

		/// <summary>
		/// The .ftex's location in a game's file index, or false when the index doesn't hold it. On success, a TPP
		/// texture's <see cref="FmdlTexture.FtexPath"/> is filled from the entry's name when the dictionary knows it.
		/// </summary>
		public static bool TryResolve( FmdlTexture texture, FileIndex index, out FileLocation location )
		{
			location = null;
			if ( texture == null || index == null ) return false;

			if ( texture.PathHash != 0 )
			{
				if ( !index.TryGet( texture.PathHash, out location ) ) return false;
				if ( texture.FtexPath == null ) texture.FtexPath = location.Entry.Name;
				return true;
			}

			if ( texture.FtexPath == null ) return false;
			if ( index.TryGet( texture.FtexPath, out location ) ) return true;
			return index.TryGet( G0sArchive.HashPath( texture.FtexPath ), out location );
		}
	}
}
