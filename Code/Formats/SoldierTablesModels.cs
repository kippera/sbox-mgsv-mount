using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>What <see cref="SoldierTables"/> needs to know about one .fmdl: its names, as StrCode hashes.</summary>
	public sealed class SoldierModelInfo
	{
		public string Path;

		/// <summary>Bone name hashes (StrCode64 as stored), in bone order.</summary>
		public readonly List<ulong> Bones = new List<ulong>();

		/// <summary>Mesh group and material instance names as StrCode32 (what form variations name).</summary>
		public readonly HashSet<uint> Names = new HashSet<uint>();

		public int MeshCount;

		/// <summary>Set when the model couldn't be read.</summary>
		public string Error;
	}

	/// <summary>One .parts file: the paths its string table names.</summary>
	public sealed class SoldierParts
	{
		public string Path;
		public List<string> Files;

		/// <summary>The first .fmdl it names (the parts' main model), or null.</summary>
		public string Model;

		/// <summary>Its .frdv (the game rig the model is driven by), or null.</summary>
		public string GameRig;

		/// <summary>Its .frig files (helper rigs such as human_finger.frig).</summary>
		public readonly List<string> Rigs = new List<string>();
	}

	public static partial class SoldierTables
	{
		/// <summary>
		/// Reads models, variations and .parts on demand for recipe building, and caches them. Lookups by hash cover every
		/// .fmdl inside the packages (form variations name attached models by PathCode64, the QAR-style hash of the path
		/// with its extension). Not thread-safe: use one per build.
		/// </summary>
		public sealed class Resolver
		{
			readonly FileIndex index;
			readonly PackageIndex packages;
			readonly Dictionary<string, SoldierModelInfo> models = new Dictionary<string, SoldierModelInfo>( StringComparer.OrdinalIgnoreCase );
			readonly Dictionary<string, FormVariationFile> variations = new Dictionary<string, FormVariationFile>( StringComparer.OrdinalIgnoreCase );
			Dictionary<ulong, string> modelsByHash;
			Dictionary<string, List<string>> modelsByFolder;
			Dictionary<string, SoldierParts> partsByModel;

			public Resolver( FileIndex index, PackageIndex packages )
			{
				this.index = index;
				this.packages = packages;
			}

			/// <summary>True when a path names a file in the archives or the packages.</summary>
			public bool Exists( string path ) => path != null && ( index.TryGet( path, out _ ) || packages.TryGet( path, out _ ) );

			/// <summary>A file's bytes from the packages (first copy) or the archives, or null.</summary>
			public byte[] Read( string path )
			{
				if ( path == null ) return null;
				if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
				return index.TryGet( path, out var location ) ? location.Read() : null;
			}

			/// <summary>A parsed form variation, or null when missing or broken (cached).</summary>
			public FormVariationFile Variation( string path )
			{
				if ( path == null ) return null;
				if ( variations.TryGetValue( path, out var cached ) ) return cached;
				FormVariationFile file = null;
				try
				{
					var data = Read( path );
					if ( data != null ) file = FormVariationFile.Read( data );
				}
				catch ( Exception e ) when ( e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException ) { file = null; }
				variations[path] = file;
				return file;
			}

			/// <summary>The .fmdl path for a PathCode64 (with or without the extension bits), or null.</summary>
			public string ModelByHash( ulong hash )
			{
				if ( modelsByHash == null )
				{
					modelsByHash = new Dictionary<ulong, string>();
					modelsByFolder = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
					foreach ( var file in packages.WithExtension( "fmdl" ) )
					{
						if ( !file.Named ) continue;
						modelsByHash[Hashing.HashFileNameWithExtension( file.Path )] = file.Path;
						modelsByHash[Hashing.HashFileName( file.Path )] = file.Path;
						string folder = CharaFolder( file.Path );
						if ( folder == null ) continue;
						if ( !modelsByFolder.TryGetValue( folder, out var list ) ) modelsByFolder.Add( folder, list = new List<string>() );
						list.Add( file.Path );
					}
				}
				return modelsByHash.TryGetValue( hash, out var path ) ? path : null;
			}

			/// <summary>Every .fmdl under /Assets/tpp/chara/&lt;code&gt;/ (e.g. "svs").</summary>
			public IReadOnlyList<string> ModelsInFolder( string code )
			{
				ModelByHash( 0 );
				return code != null && modelsByFolder.TryGetValue( code, out var list ) ? list : (IReadOnlyList<string>)Array.Empty<string>();
			}

			/// <summary>
			/// The models a variation binds to the body's bones (fixed attachments with no connection point), resolved to
			/// paths; unresolved hashes go to <paramref name="missing"/>. With <paramref name="connectPoints"/>, the models
			/// it hangs at a connection point ("CNP_...": glasses, gear) instead.
			/// </summary>
			public List<string> Attachments( FormVariationFile variation, List<ulong> missing = null, bool connectPoints = false )
			{
				var result = new List<string>();
				if ( variation == null ) return result;
				foreach ( var attachment in variation.Fixed.Attachments )
				{
					if ( attachment.Model == 0 || ( attachment.ConnectPoint != 0 ) != connectPoints ) continue;
					var path = ModelByHash( attachment.Model );
					if ( path == null ) missing?.Add( attachment.Model );
					else if ( !result.Contains( path ) ) result.Add( path );
				}
				return result;
			}

			/// <summary>The character folder codes of the textures a variation swaps in ("dds" for /Assets/tpp/chara/dds/Pictures/...).</summary>
			public HashSet<string> TextureFolders( FormVariationFile variation )
			{
				var codes = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
				if ( variation == null ) return codes;
				foreach ( var change in variation.AllChanges )
					foreach ( var swap in change.Textures )
						if ( swap.TextureHash != 0 && index.TryGet( swap.TextureHash, out var location ) && CharaFolder( location.Entry.Name ) is string code ) codes.Add( code );
				return codes;
			}

			/// <summary>A model's names and bones (cached), or an info with <see cref="SoldierModelInfo.Error"/> set.</summary>
			public SoldierModelInfo Model( string path )
			{
				if ( models.TryGetValue( path, out var cached ) ) return cached;
				var info = new SoldierModelInfo { Path = path };
				models[path] = info;
				try
				{
					var data = Read( path );
					if ( data == null ) { info.Error = "not found"; return info; }
					var model = FmdlFile.Read( data );
					foreach ( var bone in model.Bones ) info.Bones.Add( bone.NameHash );
					foreach ( var group in model.MeshGroups ) info.Names.Add( Code32( group.Name, group.NameHash ) );
					foreach ( var material in model.Materials ) info.Names.Add( Code32( material.Name, material.NameHash ) );
					info.MeshCount = model.Meshes.Count;
				}
				catch ( Exception e ) when ( e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException )
				{
					info.Error = e.Message;
				}
				return info;
			}

			static uint Code32( string name, ulong hash ) => hash != 0 ? (uint)hash : name != null ? FormVariationFile.StrCode32( name ) : 0;

			/// <summary>The .parts whose main model is this .fmdl, or null. Reads every .parts under /Assets/tpp/parts/chara/ once.</summary>
			public SoldierParts PartsFor( string modelPath )
			{
				if ( partsByModel == null )
				{
					partsByModel = new Dictionary<string, SoldierParts>( StringComparer.OrdinalIgnoreCase );
					foreach ( var file in packages.WithExtension( "parts" ) )
					{
						if ( !file.Named || !file.Path.StartsWith( "/Assets/tpp/parts/chara/", StringComparison.OrdinalIgnoreCase ) ) continue;
						var parts = new SoldierParts { Path = file.Path, Files = ReadPartsPaths( packages.Read( file ) ) };
						foreach ( var path in parts.Files )
						{
							if ( path.EndsWith( ".fmdl", StringComparison.OrdinalIgnoreCase ) && parts.Model == null ) parts.Model = path;
							else if ( path.EndsWith( ".frdv", StringComparison.OrdinalIgnoreCase ) && parts.GameRig == null ) parts.GameRig = path;
							else if ( path.EndsWith( ".frig", StringComparison.OrdinalIgnoreCase ) ) parts.Rigs.Add( path );
						}
						// Several .parts can share a model ("_v00", "_v01" ...): keep the first in sorted order
						if ( parts.Model != null && ( !partsByModel.TryGetValue( parts.Model, out var earlier ) || string.CompareOrdinal( parts.Path, earlier.Path ) < 0 ) )
							partsByModel[parts.Model] = parts;
					}
				}
				return modelPath != null && partsByModel.TryGetValue( modelPath, out var found ) ? found : null;
			}
		}

		/// <summary>The character code of a path under /Assets/tpp/chara/ or /Assets/tpp/fova/chara/ (e.g. "svs"), or null.</summary>
		public static string CharaFolder( string path )
		{
			if ( path == null ) return null;
			foreach ( var root in new[] { "/Assets/tpp/chara/", "/Assets/tpp/fova/chara/" } )
			{
				if ( !path.StartsWith( root, StringComparison.OrdinalIgnoreCase ) ) continue;
				int end = path.IndexOf( '/', root.Length );
				return end > root.Length ? path.Substring( root.Length, end - root.Length ).ToLowerInvariant() : null;
			}
			return null;
		}

		/// <summary>A path's file name without folder or extension ("svs0_rfl_v00_a").</summary>
		public static string Stem( string path )
		{
			if ( path == null ) return null;
			int slash = path.LastIndexOf( '/' );
			string name = slash >= 0 ? path.Substring( slash + 1 ) : path;
			int dot = name.IndexOf( '.' );
			return dot >= 0 ? name.Substring( 0, dot ) : name;
		}
	}
}
