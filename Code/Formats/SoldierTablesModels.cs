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

		/// <summary>The textures its materials have as stored (their path hashes): what tells a woman's body from a man's of the same names.</summary>
		public readonly HashSet<ulong> Textures = new HashSet<ulong>();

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
			readonly FoxContent content;
			readonly Dictionary<string, SoldierModelInfo> models = new Dictionary<string, SoldierModelInfo>( StringComparer.OrdinalIgnoreCase );
			readonly Dictionary<string, FormVariationFile> variations = new Dictionary<string, FormVariationFile>( StringComparer.OrdinalIgnoreCase );
			Dictionary<ulong, string> modelsByHash;
			Dictionary<string, List<string>> modelsByFolder;
			Dictionary<string, SoldierParts> partsByModel;

			/// <param name="content">Where the game keeps its .parts (null: The Phantom Pain's roots).</param>
			public Resolver( FileIndex index, PackageIndex packages, FoxContent content = null )
			{
				this.index = index;
				this.packages = packages;
				this.content = content ?? FoxContent.Tpp;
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
					foreach ( var texture in model.Textures ) if ( texture.PathHash != 0 ) info.Textures.Add( texture.PathHash );
					info.MeshCount = model.Meshes.Count;
				}
				catch ( Exception e ) when ( e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException )
				{
					info.Error = e.Message;
				}
				return info;
			}

			static uint Code32( string name, ulong hash ) => hash != 0 ? (uint)hash : name != null ? FormVariationFile.StrCode32( name ) : 0;

			readonly Dictionary<string, int> headVertices = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );

			/// <summary>
			/// How many vertices of a model's drawn meshes are mostly weighted to the head bone (SKL_004_HEAD) or a bone below
			/// it, leaving out headgear and the mouth interior (see <see cref="IsHeadgear"/>): a few hundred or more means the
			/// model has a head of its own (a child soldier's body, an infected prisoner, an XOF soldier's masked head, a named
			/// character). With <paramref name="variationPath"/>, that variation's mesh groups are switched first, as the
			/// builder does (fixed changes, then the first option of each choice). 0 when the model can't be read. Cached.
			/// </summary>
			public int HeadVertices( string modelPath, string variationPath = null )
			{
				string key = modelPath + "|" + variationPath;
				if ( headVertices.TryGetValue( key, out int known ) ) return known;
				int count = 0;
				try
				{
					var data = Read( modelPath );
					if ( data != null ) count = CountHeadVertices( FmdlFile.Read( data, HeadNames ), Variation( variationPath ) );
				}
				catch ( Exception e ) when ( e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException )
				{
					count = 0;
				}
				headVertices[key] = count;
				return count;
			}

			int CountHeadVertices( FmdlFile model, FormVariationFile variation )
			{
				var visible = new bool[model.MeshGroups.Count];
				for ( int g = 0; g < visible.Length; g++ ) visible[g] = !model.MeshGroups[g].Invisible;
				if ( variation != null )
				{
					var changes = new List<FovaChange> { variation.Fixed };
					foreach ( var choice in variation.Choices )
						if ( choice.Options.Count > 0 ) changes.Add( choice.Options[0] );
					foreach ( var change in changes )
						for ( int g = 0; g < visible.Length; g++ )
						{
							uint code = (uint)model.MeshGroups[g].NameHash;
							if ( change.HideMeshGroups.Contains( code ) ) visible[g] = false;
							if ( change.ShowMeshGroups.Contains( code ) ) visible[g] = true;
						}
				}

				var head = new bool[model.Bones.Count];
				for ( int i = 0; i < model.Bones.Count; i++ )
				{
					int parent = model.Bones[i].Parent;
					head[i] = model.Bones[i].NameHash == HeadBone || ( parent >= 0 && parent < i && head[parent] );
				}
				int count = 0;
				foreach ( var mesh in model.Meshes )
				{
					if ( !Drawn( model, mesh, visible ) || mesh.BoneIndices == null || mesh.BoneWeights == null ) continue;
					if ( mesh.BoneGroup < 0 || mesh.BoneGroup >= model.BoneGroups.Count || mesh.VertexCount == 0 ) continue;
					if ( IsHeadgear( BaseTexture( model, mesh ) ) ) continue;
					var group = model.BoneGroups[mesh.BoneGroup];
					int per = mesh.BoneIndices.Length / mesh.VertexCount;
					for ( int v = 0; v < mesh.VertexCount; v++ )
					{
						int best = 0;
						for ( int k = 1; k < per; k++ ) if ( mesh.BoneWeights[v * per + k] > mesh.BoneWeights[v * per + best] ) best = k;
						int local = mesh.BoneIndices[v * per + best];
						if ( local < group.Length && group[local] < head.Length && head[group[local]] ) count++;
					}
				}
				return count;
			}

			/// <summary>The file name of a mesh's colour texture (Base_Tex_SRGB), lower case, or null when it can't be told.</summary>
			string BaseTexture( FmdlFile model, FmdlMesh mesh )
			{
				if ( mesh.Material < 0 || mesh.Material >= model.Materials.Count ) return null;
				var slot = model.Materials[mesh.Material].FindTexture( "Base_Tex_SRGB" );
				if ( slot == null || slot.Texture < 0 || slot.Texture >= model.Textures.Count ) return null;
				var texture = model.Textures[slot.Texture];
				string name = texture.FtexPath ?? texture.FileName;
				if ( name == null && FmdlTextureResolver.TryResolve( texture, index, out var location ) ) name = location.Entry.Name;
				return name == null ? null : Stem( name ).ToLowerInvariant();
			}

			/// <summary>
			/// True for colour textures that dress a head rather than being one, by the game's own naming: helmets and head
			/// equipment ("_helm", "_eqhd"), caps and items ("_item", "_eqit"), the soldier hoods and straps ("_bdst",
			/// "_eqst"), hair, the mouth interior every body model carries ("cm_mout") and flat placeholder colours
			/// ("cm_flat_"). Checked against the table bodies: without these, a cap or hood made a headless Soviet officer
			/// (svs0_unq) and a helmet a PF soldier count as having their own head.
			/// </summary>
			static bool IsHeadgear( string texture )
			{
				if ( texture == null ) return false;
				foreach ( var part in HeadgearNames )
					if ( texture.Contains( part ) ) return true;
				return false;
			}

			static readonly string[] HeadgearNames = { "_helm", "_eqhd", "_item", "_eqit", "_bdst", "_eqst", "hair", "cm_mout", "cm_flat_" };

			/// <summary>A mesh is drawn when it isn't a shadow caster and its group and every group above it are visible.</summary>
			static bool Drawn( FmdlFile model, FmdlMesh mesh, bool[] visible )
			{
				if ( mesh.Has( FmdlMeshFlags.ShadowOnly ) ) return false;
				int group = mesh.MeshGroup;
				for ( int depth = 0; group >= 0 && group < visible.Length && depth < 64; depth++ )
				{
					if ( !visible[group] ) return false;
					group = model.MeshGroups[group].Parent;
				}
				return true;
			}

			static readonly ulong HeadBone = FmdlNames.Hash( "SKL_004_HEAD" );
			static readonly FmdlNames HeadNames = FmdlNames.CreateDefault();

			/// <summary>The .parts whose main model is this .fmdl, or null. Reads every .parts under /Assets/tpp/parts/chara/ (and Survive's /Assets/ssd/parts/chara/) once.</summary>
			public SoldierParts PartsFor( string modelPath )
			{
				if ( partsByModel == null )
				{
					partsByModel = new Dictionary<string, SoldierParts>( StringComparer.OrdinalIgnoreCase );
					foreach ( var file in packages.WithExtension( "parts" ) )
					{
						if ( !file.Named || !content.Under( file.Path, "/Assets/tpp/parts/chara/" ) ) continue;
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

		/// <summary>The folders a character code names: The Phantom Pain's, Survive's own, and Survive's machines (REX, RAY ...).</summary>
		static readonly string[] CharaRoots = { "/Assets/tpp/chara/", "/Assets/tpp/fova/chara/", "/Assets/ssd/chara/", "/Assets/ssd/fova/chara/", "/Assets/ssd/mecha/" };

		/// <summary>
		/// The character code of a path under /Assets/tpp/chara/ or /Assets/tpp/fova/chara/ (e.g. "svs"), or Survive's
		/// /Assets/ssd/chara/, /Assets/ssd/fova/chara/ and /Assets/ssd/mecha/ ("zmb", "rex"); null otherwise. Only the
		/// path's shape is read, so every game uses every root (The Phantom Pain and Ground Zeroes have no /Assets/ssd/ path).
		/// </summary>
		public static string CharaFolder( string path )
		{
			if ( path == null ) return null;
			foreach ( var root in CharaRoots )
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
