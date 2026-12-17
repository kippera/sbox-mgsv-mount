using System;

namespace FoxEngine.Formats
{
	/// <summary>
	/// What the mounts register, and under which name. A game file "/Assets/tpp/x/y.fmdl" becomes the resource
	/// "Assets/tpp/x/y" (s&amp;box adds "mount://&lt;ident&gt;/" and ".vmdl"); an .ftex becomes a texture the same way.
	/// </summary>
	public static class PropCatalog
	{
		/// <summary>The resource path for a game path: no leading slash, no extension. Unnamed files (GZ) go under "unnamed/".</summary>
		public static string ResourcePath( string gamePath, bool named = true )
		{
			string path = Hashing.StripExtension( gamePath.Replace( '\\', '/' ) ).TrimStart( '/' );
			return named ? path : "unnamed/" + path;
		}

		/// <summary>
		/// True for models that are obviously not props, kept out of the spawn menu (still loadable by path): the game's
		/// shadow casters and collision helpers, which have nothing to draw (checked on every model in both games), and
		/// GZ's one model whose path is unknown. Everything else is listed, including characters and weapons, which load
		/// as static meshes in their bind pose until later stages give them skeletons.
		/// </summary>
		public static bool IsHidden( string gamePath, bool named )
		{
			if ( !named || gamePath == null ) return true;
			string path = gamePath.Replace( '\\', '/' ).ToLowerInvariant();
			string file = path.Substring( path.LastIndexOf( '/' ) + 1 );
			return path.Contains( "/shadow/" ) || path.Contains( "/collision/" ) || file.Contains( "_shdw" ) || file.Contains( "_coll" );
		}
	}
}
