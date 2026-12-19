using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>One .fv2/.fova of a game, as listed by a <see cref="FormVariationLibrary"/>.</summary>
	public sealed class FormVariationRef
	{
		/// <summary>The variation's path, e.g. "/Assets/tpp/fova/weapon/hag/default/hg02_stck0_def.fv2".</summary>
		public string Path { get; internal set; }

		/// <summary>The file name without folder and extension, e.g. "hg02_stck0_def".</summary>
		public string Stem { get; internal set; }

		/// <summary>The copy that is read: the one in the smallest package (mission packs often carry copies).</summary>
		public PackagedFile File { get; internal set; }

		/// <summary>Set instead of <see cref="File"/> for a variation stored straight in an archive.</summary>
		public FileLocation Location { get; internal set; }

		/// <summary>Every package copy, in priority order. The textures a variation swaps in usually live in the .pftxs next to one of these packages.</summary>
		public IReadOnlyList<PackagedFile> Copies { get; internal set; } = Array.Empty<PackagedFile>();

		/// <summary>The parsed file, or null when it failed (<see cref="Error"/>).</summary>
		public FormVariationFile Data { get; internal set; }

		public string Error { get; internal set; }

		public override string ToString() => Path;
	}

	/// <summary>A texture a form variation puts into one slot of one of a model's materials.</summary>
	public sealed class FovaTexture
	{
		/// <summary>Index into <see cref="FmdlFile.Materials"/>.</summary>
		public int Material;

		/// <summary>The texture role, e.g. "Base_Tex_SRGB", "Layer_Tex_SRGB", "LayerMask_Tex_LIN"; the StrCode32 in hex when not a known role.</summary>
		public string Role;

		/// <summary>The texture's PathCode64 (TPP, the same value an fmdl stores), or 0 (GZ).</summary>
		public ulong Hash;

		/// <summary>The .ftex path when known (GZ stores it; TPP's comes from the archives or the name dictionary).</summary>
		public string Path;

		/// <summary>Where to read it, for <see cref="TextureLibrary.ToDds"/>; null when the game has no such file where we looked.</summary>
		public FtexSource Source;

		public override string ToString() => $"material {Material} {Role} = {( Path ?? Hash.ToString( "x16" ) )}";
	}

	/// <summary>The variation a model wears by default and what it changes on that model.</summary>
	public sealed class FovaDefault
	{
		/// <summary>The variation.</summary>
		public FormVariationRef Variation;

		/// <summary>Why this one was picked: "default folder", "same name", "same prefix" or "same family", plus ", alternative finish" for a "_cam"/"_clv" one (see <see cref="FormVariationLibrary.FindDefault"/>).</summary>
		public string Rule;

		/// <summary>Every texture swap aimed at one of the model's materials (the fixed part plus the option worn of each choice, see <see cref="FovaOutfit.Pick"/>), in file order.</summary>
		public readonly List<FovaTexture> Textures = new List<FovaTexture>();

		/// <summary>Vector parameters the variation sets: material index, parameter role (e.g. "MatParamIndex_0", or the StrCode32 in hex), value.</summary>
		public readonly List<(int Material, string Role, System.Numerics.Vector4 Value)> Parameters = new List<(int, string, System.Numerics.Vector4)>();

		/// <summary>StrCode32s of mesh groups the variation hides or shows (compare with the low 32 bits of <see cref="FmdlMeshGroup.NameHash"/>).</summary>
		public readonly List<uint> HideMeshGroups = new List<uint>();
		public readonly List<uint> ShowMeshGroups = new List<uint>();

		/// <summary>Models the variation attaches (a soldier's head, hair or gear), in file order: bound to bones or at a connection point.</summary>
		public readonly List<FovaAttachment> Attachments = new List<FovaAttachment>();

		/// <summary>The equipment worn and any looks picked, e.g. "helmet none, chest rig 0" (<see cref="FovaOutfit.Describe"/>); empty when the variation has no such choice.</summary>
		public string Outfit = "";

		public override string ToString() => $"{Variation} ({Rule}, {Textures.Count} textures)";
	}

	/// <summary>
	/// Every form variation of a game, and which one the game puts on a model by default.
	/// <para>
	/// A model never names its variations; the game pairs them from outside, by tables of paths:
	/// <list type="bullet">
	/// <item>weapon parts: /Tpp/Scripts/Equip/ChimeraPartsPackageTable.lua lists, per .parts, its camo ("_cam"), clean
	/// ("_clv") and default variations; the default is "/Assets/tpp/fova/weapon/&lt;kind&gt;/default/&lt;model&gt;.fv2" in
	/// "/Assets/tpp/pack/collectible/fova/&lt;slot&gt;/&lt;model&gt;.fpk";</item>
	/// <item>animals, buddies, vehicles: the locator in a mission's .fox2 or the model's .parts lists its "fovaFiles"
	/// (e.g. every free-roam bear locator lists /Assets/tpp/fova/chara/ber/ber0_c00.fv2);</item>
	/// <item>soldiers, faces and hair: tables in Lua (Soldier2FaceAndBodyData.lua) of (fv2, package) pairs;</item>
	/// <item>some (the horses' coats, mech camo) are chosen by the executable.</item>
	/// </list>
	/// Reading every table at mount time would mean unpacking thousands of packages, so <see cref="FindDefault"/> uses
	/// the naming those tables follow (the variation sits in the model's folder under "/Assets/tpp/fova/", and the
	/// default is named after the model or its prefix and sorts first); the verify tool's FOVA probe checks the rule
	/// against the tables.
	/// </para>
	/// Engine-neutral. Thread-safe; the first lookup lists and parses every variation (about 0.6 s for TPP's 1,827).
	/// </summary>
	public sealed class FormVariationLibrary
	{
		readonly FileIndex index;
		readonly PackageIndex packages;
		readonly NameDictionary names;
		readonly object gate = new object();
		readonly List<FormVariationRef> variations = new List<FormVariationRef>();
		readonly Dictionary<uint, List<(FormVariationRef Variation, FovaTextureSwap Swap)>> byMaterial = new Dictionary<uint, List<(FormVariationRef, FovaTextureSwap)>>();
		readonly Dictionary<string, List<FormVariationRef>> byFolder = new Dictionary<string, List<FormVariationRef>>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, FormVariationRef> byPath = new Dictionary<string, FormVariationRef>( StringComparer.OrdinalIgnoreCase );
		readonly LinkedList<(string Path, PftxsFile Bundle)> bundles = new LinkedList<(string, PftxsFile)>();
		const int MaxBundles = 8;
		bool loaded;

		static readonly Dictionary<uint, string> RoleNames = new Dictionary<uint, string>();

		static FormVariationLibrary()
		{
			foreach ( var role in FmdlNames.TextureRoles ) RoleNames[FormVariationFile.StrCode32( role )] = role;
			foreach ( var role in FmdlNames.ParameterRoles ) RoleNames[FormVariationFile.StrCode32( role )] = role;
		}

		/// <summary>
		/// Built from a game's file and package indices. <paramref name="names"/> (optional) names textures that only
		/// live in .pftxs bundles (for <see cref="FovaTexture.Path"/>; lookups work by hash without it).
		/// </summary>
		public FormVariationLibrary( FileIndex index, PackageIndex packages, NameDictionary names = null )
		{
			this.index = index ?? throw new ArgumentNullException( nameof( index ) );
			this.packages = packages;
			this.names = names;
		}

		/// <summary>Every variation, parsed (see <see cref="FormVariationRef.Error"/> for any that failed).</summary>
		public IReadOnlyList<FormVariationRef> Variations
		{
			get { EnsureLoaded(); return variations; }
		}

		/// <summary>The texture or parameter role name for a StrCode32, or the code in hex.</summary>
		public static string RoleName( uint code ) => RoleNames.TryGetValue( code, out var name ) ? name : code.ToString( "x8" );

		/// <summary>Lists and parses every variation (once; later calls return at once).</summary>
		public void EnsureLoaded()
		{
			lock ( gate )
			{
				if ( loaded ) return;
				loaded = true;
				foreach ( var extension in new[] { "fv2", "fova" } )
				{
					if ( packages != null )
						foreach ( var first in packages.WithExtension( extension ) )
						{
							var copies = packages.GetCopies( first.Path );
							var smallest = first;
							foreach ( var copy in copies )
								if ( copy.Package.Size < smallest.Package.Size ) smallest = copy;
							variations.Add( new FormVariationRef { Path = first.Path, File = smallest, Copies = copies } );
						}
					foreach ( var location in index.Files )
						if ( location.Entry.Extension == extension && location.Entry.Name != null )
							variations.Add( new FormVariationRef { Path = location.Entry.Name, Location = location } );
				}

				foreach ( var variation in variations )
				{
					variation.Stem = StemOf( variation.Path );
					if ( !byPath.ContainsKey( variation.Path ) ) byPath.Add( variation.Path, variation );
					try
					{
						var bytes = variation.File != null ? packages.ReadMemory( variation.File ) : variation.Location.Read();
						variation.Data = FormVariationFile.Read( bytes.Span );
					}
					catch ( Exception e ) when ( e is InvalidDataException || e is IOException || e is ArgumentException )
					{
						variation.Error = e.Message;
						continue;
					}

					foreach ( var change in variation.Data.AllChanges )
						foreach ( var swap in change.Textures )
						{
							if ( !byMaterial.TryGetValue( swap.Material, out var list ) )
								byMaterial.Add( swap.Material, list = new List<(FormVariationRef, FovaTextureSwap)>() );
							list.Add( (variation, swap) );
						}

					// Index by every folder above the file up to "/fova/", so a model's folder finds its subfolders' files too
					string folder = FolderOf( variation.Path );
					while ( folder != null && folder.IndexOf( "/fova/", StringComparison.OrdinalIgnoreCase ) >= 0 )
					{
						if ( !byFolder.TryGetValue( folder, out var list ) ) byFolder.Add( folder, list = new List<FormVariationRef>() );
						list.Add( variation );
						folder = FolderOf( folder.TrimEnd( '/' ) );
					}
				}
				foreach ( var list in byFolder.Values ) list.Sort( ( a, b ) => string.CompareOrdinal( a.Path, b.Path ) );
			}
		}

		/// <summary>Every texture swap, in any variation, aimed at a material instance with this StrCode32 name.</summary>
		public IReadOnlyList<(FormVariationRef Variation, FovaTextureSwap Swap)> SwapsFor( uint material )
		{
			EnsureLoaded();
			return byMaterial.TryGetValue( material, out var list ) ? list : (IReadOnlyList<(FormVariationRef, FovaTextureSwap)>)Array.Empty<(FormVariationRef, FovaTextureSwap)>();
		}

		/// <summary>
		/// The folder a model's variations live in: "/Assets/tpp/weapon/hag/Scenes/hg02_stck0_def.fmdl" →
		/// "/Assets/tpp/fova/weapon/hag/". Null when the path doesn't have that shape.
		/// </summary>
		public static string VariationFolder( string fmdlPath )
		{
			if ( fmdlPath == null ) return null;
			int scenes = fmdlPath.LastIndexOf( "/Scenes/", StringComparison.OrdinalIgnoreCase );
			int assets = fmdlPath.IndexOf( '/', "/Assets/".Length );
			if ( scenes < 0 || !fmdlPath.StartsWith( "/Assets/", StringComparison.OrdinalIgnoreCase ) || assets < 0 || assets > scenes ) return null;
			// "/Assets/tpp" + "/fova" + "/weapon/hag" + "/"
			return fmdlPath.Substring( 0, assets ) + "/fova" + fmdlPath.Substring( assets, scenes - assets ) + "/";
		}

		/// <summary>
		/// The variation the game puts on a model by default, or null when it has none (most models). Candidates are the
		/// variations in the model's <see cref="VariationFolder"/> (and below) that swap a texture of one of its
		/// materials. They are ranked, best first:
		/// <list type="number">
		/// <item>"default folder": ".../default/&lt;model name&gt;.fv2" (weapon parts);</item>
		/// <item>"same name": named after the model, or the model's name minus its last part ("cm_hair_c100" for
		/// "cm_hair_c100_cov"), or the model's name plus a suffix ("ddg1_main0_def_v00");</item>
		/// <item>"same prefix": shares the model's first name part ("ber0_c00" for "ber0_main0_def");</item>
		/// <item>"same family": any other candidate.</item>
		/// </list>
		/// Alternative finishes ("_cam", "_clv") rank below every other candidate. Above all of that, when the model has
		/// flat-white placeholder colours (Base_Tex_SRGB = cm_flat_white), a candidate that paints at least one of them
		/// beats any that paints none (the game never shows the placeholder); among equal ranks the one painting more
		/// wins; remaining ties go to the first path in ordinal order (c00 before c01, v00 before v01).
		/// </summary>
		public FovaDefault FindDefault( string fmdlPath, FmdlFile model, PackageInfo modelPackage = null )
		{
			if ( model == null ) throw new ArgumentNullException( nameof( model ) );
			EnsureLoaded();
			string folder = VariationFolder( fmdlPath );
			if ( folder == null || !byFolder.TryGetValue( folder, out var inFolder ) ) return null;

			var materials = new HashSet<uint>();
			var placeholders = new HashSet<uint>();
			foreach ( var material in model.Materials )
			{
				materials.Add( (uint)material.NameHash );
				var slot = material.FindTexture( "Base_Tex_SRGB" );
				if ( slot != null && slot.Texture < model.Textures.Count && IsPlaceholder( model.Textures[slot.Texture] ) ) placeholders.Add( (uint)material.NameHash );
			}

			string stem = StemOf( fmdlPath );
			string prefix = FirstPart( stem );
			FormVariationRef best = null;
			int bestRank = int.MaxValue, bestCover = -1;
			foreach ( var variation in inFolder )
			{
				if ( variation.Data == null || !Targets( variation.Data, materials ) ) continue;
				int rank = Rank( variation, stem, prefix );
				int cover = placeholders.Count == 0 ? 0 : Covers( variation.Data, placeholders );
				// A variation that paints over the model's white placeholders beats one that doesn't, whatever its name
				bool better;
				if ( best == null ) better = true;
				else if ( ( cover > 0 ) != ( bestCover > 0 ) ) better = cover > 0;
				else better = rank < bestRank || ( rank == bestRank && cover > bestCover );
				if ( better )
				{
					best = variation;
					bestRank = rank;
					bestCover = cover;
				}
			}
			if ( best == null ) return null;

			var result = new FovaDefault { Variation = best, Rule = RuleNames[bestRank % RuleNames.Length] + ( bestRank >= RuleNames.Length ? ", alternative finish" : "" ) };
			foreach ( var change in FovaOutfit.Applied( best.Data, null ) ) Apply( best, change, model, modelPackage, result );
			result.Outfit = FovaOutfit.Describe( best.Data, null );
			return result;
		}

		/// <summary>The variation at a path ("/Assets/tpp/fova/chara/svs/svs0_rfl_v00_a.fv2", any case), or null when the game has none.</summary>
		public FormVariationRef Find( string path )
		{
			EnsureLoaded();
			return path != null && byPath.TryGetValue( path, out var variation ) ? variation : null;
		}

		/// <summary>
		/// What one specific variation does to a model, the way <see cref="FindDefault"/> describes a default: its fixed
		/// changes plus, of each choice, the option <see cref="FovaOutfit.Pick"/> gives for <paramref name="picks"/> (by
		/// choice kind; null for the defaults: the first look, the plain soldier's equipment). That is texture swaps aimed
		/// at the model's materials, mesh groups to hide and show, attached models. Null when the variation isn't found or
		/// didn't parse. The mesh group and attachment lists are the variation's whatever the model holds; callers match
		/// the groups by name.
		/// </summary>
		public FovaDefault Describe( string variationPath, FmdlFile model, PackageInfo modelPackage = null, IReadOnlyDictionary<int, int> picks = null )
		{
			if ( model == null ) throw new ArgumentNullException( nameof( model ) );
			var variation = Find( variationPath );
			if ( variation == null || variation.Data == null ) return null;
			var result = new FovaDefault { Variation = variation, Rule = "named" };
			foreach ( var change in FovaOutfit.Applied( variation.Data, picks ) ) Apply( variation, change, model, modelPackage, result );
			result.Outfit = FovaOutfit.Describe( variation.Data, picks );
			return result;
		}

		/// <summary>
		/// What one change of a variation (its fixed part, or one option of a choice) does to a model, as
		/// <see cref="Describe"/> reports a whole variation: for the alternatives a character's material groups offer.
		/// </summary>
		public FovaDefault DescribeChange( FormVariationRef variation, FovaChange change, FmdlFile model, PackageInfo modelPackage = null )
		{
			if ( variation == null || change == null || model == null ) return null;
			var result = new FovaDefault { Variation = variation, Rule = "option" };
			Apply( variation, change, model, modelPackage, result );
			return result;
		}

		/// <summary>
		/// The other variations that could dress a model the way <paramref name="current"/> (its default) does, by swapping
		/// textures only: in the model's variation folder, aimed at its materials, named after the model or its prefix (an
		/// animal's coats: ber0_c00 and ber0_c01), not an alternative finish, and changing no mesh group and attaching no
		/// model. In path order, each described with its default picks; at most <paramref name="limit"/>. Empty for a model
		/// without such siblings.
		/// </summary>
		public List<FovaDefault> TextureAlternatives( string fmdlPath, FmdlFile model, FormVariationRef current, PackageInfo modelPackage = null, int limit = 16 )
		{
			var result = new List<FovaDefault>();
			if ( model == null || current?.Data == null || !TexturesOnly( current.Data ) ) return result;
			EnsureLoaded();
			string folder = VariationFolder( fmdlPath );
			if ( folder == null || !byFolder.TryGetValue( folder, out var inFolder ) ) return result;
			var materials = new HashSet<uint>();
			foreach ( var material in model.Materials ) materials.Add( (uint)material.NameHash );
			string stem = StemOf( fmdlPath );
			string prefix = FirstPart( stem );
			foreach ( var variation in inFolder )
			{
				if ( result.Count >= limit ) break;
				if ( variation == current || variation.Data == null || !Targets( variation.Data, materials ) || !TexturesOnly( variation.Data ) ) continue;
				if ( Rank( variation, stem, prefix ) > 2 ) continue;
				var described = new FovaDefault { Variation = variation, Rule = "alternative" };
				foreach ( var change in FovaOutfit.Applied( variation.Data, null ) ) Apply( variation, change, model, modelPackage, described );
				if ( described.Textures.Count > 0 ) result.Add( described );
			}
			return result;
		}

		/// <summary>True when no part of a variation switches a mesh group or attaches a model.</summary>
		static bool TexturesOnly( FormVariationFile data )
		{
			foreach ( var change in data.AllChanges )
				if ( change.HideMeshGroups.Count > 0 || change.ShowMeshGroups.Count > 0 || change.Attachments.Count > 0 ) return false;
			return true;
		}

		/// <summary>
		/// <see cref="FindDefault"/> for a model in the package index, read by path. False when the model isn't found or
		/// has no default variation.
		/// </summary>
		public bool TryGetDefault( string fmdlPath, out FovaDefault result )
		{
			result = null;
			if ( packages == null || !packages.TryGet( fmdlPath, out var file ) ) return false;
			FmdlFile model;
			try { model = FmdlFile.Read( packages.ReadMemory( file ).Span, FmdlNames.CreateDefault() ); }
			catch ( InvalidDataException ) { return false; }
			result = FindDefault( fmdlPath, model, file.Package );
			return result != null;
		}

		/// <summary>The textures <see cref="FindDefault"/>'s variation puts on the model; false (and an empty list) when there is none.</summary>
		public bool TryGetDefaultTextures( string fmdlPath, FmdlFile model, PackageInfo modelPackage, out IReadOnlyList<FovaTexture> textures )
		{
			var result = FindDefault( fmdlPath, model, modelPackage );
			textures = result != null ? result.Textures : (IReadOnlyList<FovaTexture>)Array.Empty<FovaTexture>();
			return textures.Count > 0;
		}

		static readonly string[] RuleNames = { "default folder", "same name", "same prefix", "same family" };

		/// <summary>Lower is better: the rule's index, plus 4 for alternative finishes.</summary>
		static int Rank( FormVariationRef variation, string stem, string prefix )
		{
			string name = variation.Stem;
			int rank;
			if ( string.Equals( name, stem, StringComparison.OrdinalIgnoreCase ) && variation.Path.IndexOf( "/default/", StringComparison.OrdinalIgnoreCase ) >= 0 ) rank = 0;
			else if ( string.Equals( name, stem, StringComparison.OrdinalIgnoreCase )
				|| stem.StartsWith( name + "_", StringComparison.OrdinalIgnoreCase )
				|| name.StartsWith( stem + "_", StringComparison.OrdinalIgnoreCase ) ) rank = 1;
			else if ( string.Equals( FirstPart( name ), prefix, StringComparison.OrdinalIgnoreCase ) ) rank = 2;
			else rank = 3;

			if ( name.EndsWith( "_cam", StringComparison.OrdinalIgnoreCase ) || name.EndsWith( "_clv", StringComparison.OrdinalIgnoreCase ) ) rank += RuleNames.Length;
			return rank;
		}

		/// <summary>True when a texture is the flat-white stand-in (cm_flat_white) a model carries until a variation paints it.</summary>
		bool IsPlaceholder( FmdlTexture texture )
		{
			string path = texture.FtexPath ?? NameOf( texture.PathHash );
			return path != null && path.IndexOf( "/flat/", StringComparison.OrdinalIgnoreCase ) >= 0 && path.IndexOf( "_white", StringComparison.OrdinalIgnoreCase ) >= 0;
		}

		/// <summary>How many of the placeholder materials get a real (not flat) Base_Tex_SRGB from the applied part (fixed plus the options worn by default).</summary>
		int Covers( FormVariationFile data, HashSet<uint> placeholders )
		{
			var covered = new HashSet<uint>();
			void Check( FovaChange change )
			{
				foreach ( var swap in change.Textures )
				{
					if ( swap.Role != BaseRole || !placeholders.Contains( swap.Material ) ) continue;
					string path = swap.TexturePath ?? NameOf( swap.TextureHash );
					if ( path == null || path.IndexOf( "/flat/", StringComparison.OrdinalIgnoreCase ) < 0 ) covered.Add( swap.Material );
				}
			}
			foreach ( var change in FovaOutfit.Applied( data, null ) ) Check( change );
			return covered.Count;
		}

		static readonly uint BaseRole = FormVariationFile.StrCode32( "Base_Tex_SRGB" );

		static bool Targets( FormVariationFile data, HashSet<uint> materials )
		{
			foreach ( var change in data.AllChanges )
				foreach ( var swap in change.Textures )
					if ( materials.Contains( swap.Material ) ) return true;
			return false;
		}

		void Apply( FormVariationRef variation, FovaChange change, FmdlFile model, PackageInfo modelPackage, FovaDefault result )
		{
			result.HideMeshGroups.AddRange( change.HideMeshGroups );
			result.ShowMeshGroups.AddRange( change.ShowMeshGroups );
			result.Attachments.AddRange( change.Attachments );
			foreach ( var swap in change.Textures )
			{
				if ( swap.IsParameter )
				{
					for ( int m = 0; m < model.Materials.Count; m++ )
						if ( (uint)model.Materials[m].NameHash == swap.Material )
							result.Parameters.Add( (m, RoleName( swap.Role ), variation.Data.MaterialParameters[swap.Parameter]) );
					continue;
				}
				FtexSource source = null;
				bool looked = false;
				for ( int m = 0; m < model.Materials.Count; m++ )
				{
					if ( (uint)model.Materials[m].NameHash != swap.Material ) continue;
					if ( !looked ) { source = FindTexture( swap, variation, modelPackage ); looked = true; }
					result.Textures.Add( new FovaTexture
					{
						Material = m,
						Role = RoleName( swap.Role ),
						Hash = swap.TextureHash,
						Path = swap.TexturePath ?? NameOf( swap.TextureHash ) ?? source?.Path,
						Source = source,
					} );
				}
			}
		}

		/// <summary>The path for a PathCode64, from the archive index or the name dictionary, or null.</summary>
		public string NameOf( ulong hash )
		{
			if ( hash == 0 ) return null;
			if ( index.TryGet( hash, out var location ) && location.Entry.Name != null ) return location.Entry.Name;
			return names != null && names.TryGetQarName( hash, out var path ) ? path : null;
		}

		/// <summary>
		/// Where a swapped-in texture can be read: the archives (by hash or path), the packages (by path), the .pftxs next
		/// to any package holding the variation (where TPP keeps most of them), then the .pftxs next to
		/// <paramref name="modelPackage"/> (may be null). Null when none has it.
		/// </summary>
		public FtexSource FindTexture( FovaTextureSwap swap, FormVariationRef variation, PackageInfo modelPackage )
		{
			FileLocation location;
			string path = swap.TexturePath ?? NameOf( swap.TextureHash );
			if ( swap.TextureHash != 0 && index.TryGet( swap.TextureHash, out location ) ) return TextureLibrary.FromArchive( location );
			if ( path != null )
			{
				if ( index.TryGet( path, out location ) ) return TextureLibrary.FromArchive( location );
				if ( swap.TextureHash == 0 && index.TryGet( G0sArchive.HashPath( path ), out location ) ) return TextureLibrary.FromArchive( location );
				if ( packages != null && packages.TryGet( path, out var packaged ) ) return TextureLibrary.FromPackage( packaged );
			}
			if ( swap.TextureHash == 0 && path == null ) return null;

			if ( variation != null )
				foreach ( var copy in variation.Copies )
				{
					var found = FromBundle( copy.Package.Path, swap.TextureHash, path );
					if ( found != null ) return found;
				}
			return modelPackage == null ? null : FromBundle( modelPackage.Path, swap.TextureHash, path );
		}

		FtexSource FromBundle( string packagePath, ulong hash, string path )
		{
			var bundle = Bundle( packagePath, out string bundlePath );
			if ( bundle == null ) return null;
			string stem = path == null ? null : Hashing.StripExtension( path );
			foreach ( var entry in bundle.Entries )
			{
				if ( ( hash != 0 && entry.Hash == hash ) || ( stem != null && entry.Path != null && string.Equals( entry.Path, stem, StringComparison.OrdinalIgnoreCase ) ) )
					return new FtexSource { Pftxs = entry, Hash = entry.Hash != 0 ? entry.Hash : hash, Path = path, Origin = bundlePath };
			}
			return null;
		}

		/// <summary>The parsed .pftxs next to a package ("x.fpk" → "x.pftxs"), from a small cache; null when there is none.</summary>
		PftxsFile Bundle( string packagePath, out string bundlePath )
		{
			bundlePath = null;
			if ( packagePath == null ) return null;
			bundlePath = Hashing.StripExtension( packagePath ) + ".pftxs";
			lock ( gate )
			{
				for ( var node = bundles.First; node != null; node = node.Next )
				{
					if ( !string.Equals( node.Value.Path, bundlePath, StringComparison.OrdinalIgnoreCase ) ) continue;
					bundles.Remove( node );
					bundles.AddFirst( node );
					return node.Value.Bundle;
				}
			}

			PftxsFile bundle = null;
			if ( index.TryGet( bundlePath, out var location ) )
			{
				try { bundle = PftxsFile.Read( location.Read() ); }
				catch ( InvalidDataException ) { bundle = null; }
			}
			lock ( gate )
			{
				bundles.AddFirst( (bundlePath, bundle) );
				while ( bundles.Count > MaxBundles ) bundles.RemoveLast();
			}
			return bundle;
		}

		static string StemOf( string path )
		{
			int slash = path.LastIndexOf( '/' );
			string name = path.Substring( slash + 1 );
			int dot = name.IndexOf( '.' );
			return dot < 0 ? name : name.Substring( 0, dot );
		}

		static string FolderOf( string path )
		{
			int slash = path.LastIndexOf( '/' );
			return slash < 0 ? null : path.Substring( 0, slash + 1 );
		}

		static string FirstPart( string stem )
		{
			int underscore = stem.IndexOf( '_' );
			return underscore < 0 ? stem : stem.Substring( 0, underscore );
		}
	}
}
