using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>An effect a .parts file puts on a character: EffectDescription's part name, .vfx and where it sits.</summary>
	public sealed class PartsEffect
	{
		public string PartName;
		/// <summary>The .vfx path.</summary>
		public string Vfx;
		/// <summary>The bone or connection point it is attached to, when the entity names one (null otherwise).</summary>
		public string Attach;

		/// <summary>The effect's name (file name without extension).</summary>
		public string Name => VfxCatalog.NameOf( Vfx );

		/// <summary>Every EffectDescription of a .parts file.</summary>
		public static List<PartsEffect> From( PartsFile parts )
		{
			var list = new List<PartsEffect>();
			if ( parts?.Data == null ) return list;
			foreach ( var entity in parts.Data.OfClass( "EffectDescription" ) )
			{
				string vfx = null, attach = null;
				foreach ( var property in entity.Properties )
				{
					if ( !property.IsString ) continue;
					foreach ( var value in property.Values )
					{
						string text = value is FoxDataString s ? s.Text : value as string;
						if ( string.IsNullOrEmpty( text ) ) continue;
						if ( text.EndsWith( ".vfx", StringComparison.OrdinalIgnoreCase ) ) vfx ??= text;
						else if ( property.Name != null && ( property.Name.IndexOf( "bone", StringComparison.OrdinalIgnoreCase ) >= 0
							|| property.Name.IndexOf( "connect", StringComparison.OrdinalIgnoreCase ) >= 0
							|| property.Name.IndexOf( "cnp", StringComparison.OrdinalIgnoreCase ) >= 0 ) ) attach ??= text;
					}
				}
				if ( vfx != null ) list.Add( new PartsEffect { PartName = entity.GetString( "partName" ) ?? entity.Name, Vfx = vfx, Attach = attach } );
			}
			return list;
		}
	}

	/// <summary>
	/// Every effect of a game by name: the .vfx files in its packages (the games keep them in .fpk packages under
	/// /Assets/.../effect/), the first copy of each name winning. Names are the file names without ".vfx"
	/// ("fx_ssd_expbomzom01_s2").
	/// </summary>
	public sealed class VfxCatalog
	{
		readonly Dictionary<string, PackagedFile> byName = new Dictionary<string, PackagedFile>( StringComparer.OrdinalIgnoreCase );
		readonly PackageIndex packages;

		public int Count => byName.Count;
		public IEnumerable<string> Names => byName.Keys;

		public VfxCatalog( PackageIndex packages )
		{
			this.packages = packages;
			foreach ( var file in packages.WithExtension( "vfx" ) )
			{
				if ( file.Path == null ) continue;
				var name = NameOf( file.Path );
				if ( !byName.ContainsKey( name ) ) byName[name] = file;
			}
		}

		Dictionary<ulong, PackagedFile> models;

		/// <summary>
		/// The model an effect's model particles use (FxModelShapeNode, FxCloneShapeNode name it by the PathCode64 of its
		/// path with the extension's id on top, <see cref="Hashing.HashFileNameWithExtension"/>), or null. Effect models sit
		/// in the packages, mostly next to the effects.
		/// </summary>
		public PackagedFile FindModel( ulong hash )
		{
			if ( models == null )
			{
				var map = new Dictionary<ulong, PackagedFile>();
				foreach ( var file in packages.WithExtension( "fmdl" ) )
				{
					if ( file.Path == null ) continue;
					map.TryAdd( Hashing.HashFileNameWithExtension( file.Path ), file );
					// Ground Zeroes' effects have the older hash, of the path with its extension
					map.TryAdd( Hashing.HashFileNameLegacy( file.Path, false ), file );
				}
				lock ( byName ) models ??= map;
			}
			return models.TryGetValue( hash, out var found ) ? found : null;
		}

		/// <summary>Where an effect texture (an .ftex path from its material) is: the archives first, then the packages; null when nowhere.</summary>
		public static FtexSource FindTexture( FileIndex index, PackageIndex packages, string path )
		{
			if ( string.IsNullOrEmpty( path ) ) return null;
			if ( ScrambledPath.TryRead( path, out var hash ) ) return index != null && index.TryGet( hash, out var scrambled ) ? TextureLibrary.FromArchive( scrambled ) : null;
			if ( index != null && ( index.TryGet( path, out var location ) || index.TryGet( Hashing.HashFileNameWithExtension( path ), out location ) ) )
				return TextureLibrary.FromArchive( location );
			if ( packages != null && packages.TryGet( path, out var packaged ) ) return TextureLibrary.FromPackage( packaged );
			return null;
		}

		/// <summary>An effect's name from its path.</summary>
		public static string NameOf( string path )
		{
			if ( path == null ) return null;
			path = path.Replace( '\\', '/' );
			int slash = path.LastIndexOf( '/' );
			var name = slash >= 0 ? path.Substring( slash + 1 ) : path;
			return name.EndsWith( ".vfx", StringComparison.OrdinalIgnoreCase ) ? name.Substring( 0, name.Length - 4 ) : name;
		}

		public bool TryGet( string nameOrPath, out PackagedFile file ) => byName.TryGetValue( NameOf( nameOrPath ) ?? "", out file );

		/// <summary>The effect's bytes, or null when the game has none by that name.</summary>
		public byte[] Read( string nameOrPath ) => TryGet( nameOrPath, out var file ) ? packages.Read( file ) : null;

		/// <summary>Reads and prepares an effect; null when there is none by that name. Throws <see cref="InvalidDataException"/> on damaged data.</summary>
		public VfxEffect Load( string nameOrPath )
		{
			var bytes = Read( nameOrPath );
			return bytes == null ? null : VfxEffect.Build( VfxFile.Read( bytes ), NameOf( nameOrPath ) );
		}
	}
}
