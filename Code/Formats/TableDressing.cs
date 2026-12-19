using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>What <see cref="TableDressing"/> concluded about a model's flat-white placeholder colours.</summary>
	public enum DressVerdict
	{
		/// <summary>Every placeholder that draws gets a real texture from the game's data.</summary>
		Fixed,

		/// <summary>The game makes the texture at run time (no file holds it); a texture of the same item stands in.</summary>
		StandIn,

		/// <summary>White is what the game draws: an emissive light panel, or a shiny metal or glass surface.</summary>
		IntendedPlain,

		/// <summary>The placeholders never show: their meshes are hidden by default, or are tiny material holders.</summary>
		NotDrawn,

		/// <summary>The data the mount reads doesn't say where the colour comes from.</summary>
		Unknown,
	}

	/// <summary>One flat-white colour slot of a model and what happened to it.</summary>
	public sealed class DressSlot
	{
		/// <summary>Index into <see cref="FmdlFile.Materials"/>.</summary>
		public int Material;

		/// <summary>The material's StrCode32 name (what variations and companion models match on).</summary>
		public uint Code;

		/// <summary>Triangles of default-visible meshes drawn with this material (after the applied variation).</summary>
		public int DrawnTriangles;

		/// <summary>Largest extent, in metres, of the drawn meshes; 0 when nothing draws.</summary>
		public float Size;

		public DressVerdict Verdict = DressVerdict.Unknown;

		/// <summary>The rule that decided it, e.g. "every option", "texture family", "companion model", "emissive".</summary>
		public string Rule;

		/// <summary>Plain-English evidence: which game file says so.</summary>
		public string Evidence;

		public override string ToString() => $"material {Material} ({Code:x8}): {Verdict}, {Rule}: {Evidence}";
	}

	/// <summary>The dressing for one model: texture swaps to apply, the evidence, and a verdict.</summary>
	public sealed class DressDecision
	{
		public string ModelPath;

		/// <summary>The overall verdict: the least certain of the slots that draw (all slots when none draws).</summary>
		public DressVerdict Verdict;

		/// <summary>The swaps, in the shape the prop and character builders already take (<see cref="PropBuilder.ApplyVariation"/>,
		/// CharacterBuilder's per-piece change list). Apply it after the model's default variation; its textures win. Null when
		/// there is nothing to swap.</summary>
		public FovaDefault Variation;

		/// <summary>Form variations a character recipe built on this model should add (the avatar's face, hair and skin), in
		/// order. Empty for everything else.</summary>
		public readonly List<string> RecipeVariations = new List<string>();

		public readonly List<DressSlot> Slots = new List<DressSlot>();

		/// <summary>Swaps whose texture the game doesn't have where we looked (left out of <see cref="Variation"/>).</summary>
		public int Unresolved;

		public string Summary
		{
			get
			{
				var rules = new List<string>();
				foreach ( var slot in Slots )
					if ( slot.Rule != null && !rules.Contains( slot.Rule ) ) rules.Add( slot.Rule );
				return $"{Verdict} ({string.Join( ", ", rules )})";
			}
		}

		public override string ToString() => $"{ModelPath}: {Summary}";
	}

	/// <summary>
	/// Dresses the models whose colour stays the flat-white placeholder (cm_flat_white) after their default form variation,
	/// from what the game's own data says (read at run time; nothing is copied into the mount). The game fills those slots
	/// from outside the model, in several ways, each a rule here, tried in this order per slot:
	/// <list type="number">
	/// <item><b>emissive</b>: "Constant" techniques draw their colour unlit; the white is the light's colour (Mother Base
	/// ceiling panels; SelfColor white).</item>
	/// <item><b>every option</b>: a variation in the model's fova folder paints the slot, but only in a choice option the
	/// default doesn't take (the chopper's photo wall picks one photo per frame at random). The variation that paints most
	/// slots wins (the soldier tables' body order breaks ties), and each slot takes the first option that paints it.</item>
	/// <item><b>texture family</b>: the material's other maps name a family ("avm_hair0_a0_srm") whose colour maps exist in
	/// several colours ("avm_hair0_a0_bk0_bsm_alp"); the executable picks one (the avatar editor). The colour another model
	/// of the same folder ships with wins, else the first by name.</item>
	/// <item><b>companion model</b>: a model of the same character folder has a material of the same name with real maps (an
	/// attached face's skin); its maps are copied, with the name part that tells the two models apart swapped in when the
	/// game has such a file (hair style "a0" → "c0").</item>
	/// <item><b>authored plain</b>: the artist made the material's other maps (a specular map in the model's own folder)
	/// but no colour map exists and nothing paints it: white by design (a mirror's glass, a glass board).</item>
	/// <item><b>hidden</b> (decided first, nothing applied) / <b>holder</b>: meshes hidden by default, or drawn but under 3 cm
	/// across (material holders the game keeps so an attached face can share materials by name).</item>
	/// <item><b>runtime texture</b> (before texture family): the avatar photo in the prologue, rendered by the game from the
	/// player's face; a photo of the same item stands in.</item>
	/// <item><b>effect</b>: models under /effect/ get their look from the effect that spawns them, which the mount doesn't read.</item>
	/// </list>
	/// The avatar's body also gets <see cref="DressDecision.RecipeVariations"/>: the first face type, hair style and skin colour
	/// of the pack list the game loads for the avatar editor (TppDefine.lua, AVATAR_ASSET_LIST).
	/// <para>Engine-neutral and thread-safe. Cheap for models without placeholders (most models).</para>
	/// </summary>
	public sealed class TableDressing
	{
		/// <summary>The script holding the avatar editor's pack list.</summary>
		public const string AvatarScript = "/Assets/tpp/script/lib/TppDefine.lua";

		/// <summary>Drawn meshes smaller than this (metres, largest extent) count as material holders.</summary>
		public const float HolderSize = 0.03f;

		/// <summary>The <see cref="FovaDefault.Rule"/> of a dressing's swaps, so builders can tell them from a default variation.</summary>
		public const string Rule = "table dressing";

		readonly FileIndex index;
		readonly PackageIndex packages;
		readonly FormVariationLibrary variations;
		readonly TextureLibrary textures;
		readonly SoldierTableSet tables;
		readonly FoxContent content;
		readonly FmdlNames fmdlNames = FmdlNames.CreateDefault();
		readonly object gate = new object();
		readonly Dictionary<string, List<(string Path, PackagedFile File, FmdlFile Model)>> folderModels = new Dictionary<string, List<(string, PackagedFile, FmdlFile)>>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, List<string>> folderFiles = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<ulong, Vector3> meanColours = new Dictionary<ulong, Vector3>();
		Dictionary<string, int> bodyOrder;
		readonly Dictionary<string, AvatarPacks> avatars = new Dictionary<string, AvatarPacks>( StringComparer.Ordinal );

		/// <summary>
		/// The runtime textures this can't read, with where the game says so. The prologue's photo of the player's face
		/// (pik7_main0_v01) is filled by the cutscene's AvatarPhotoTextureLoadParameter; pik7_body0_v01 is the photo of the
		/// same item family with the same number and stands in.
		/// </summary>
		static readonly (string Model, string StandIn, string Evidence)[] RuntimeTextures =
		{
			( "/Assets/tpp/item/pik/Scenes/pik7_main0_v01.fmdl", "/Assets/tpp/item/pik/Pictures/pik7_body0_v01_bsm.ftex",
				"the prologue cutscenes that place it (p21_010230/p21_010235 _demo.fox2) carry an AvatarPhotoTextureLoadParameter: the game renders the player's avatar photo into it" ),
		};

		sealed class AvatarPacks
		{
			public readonly List<string> Packs = new List<string>();
			public string Error;
		}

		/// <param name="index">The game's archives.</param>
		/// <param name="packages">Its packages (models, packaged textures).</param>
		/// <param name="variations">Its form variations (TPP).</param>
		/// <param name="textures">Finds a model's textures (companion copies).</param>
		/// <param name="tables">The soldier tables, for their body order (optional).</param>
		/// <param name="content">Where the game keeps its scripts (null: The Phantom Pain's roots).</param>
		public TableDressing( FileIndex index, PackageIndex packages, FormVariationLibrary variations, TextureLibrary textures, SoldierTableSet tables = null, FoxContent content = null )
		{
			this.content = content ?? FoxContent.Tpp;
			this.index = index ?? throw new ArgumentNullException( nameof( index ) );
			this.packages = packages ?? throw new ArgumentNullException( nameof( packages ) );
			this.variations = variations ?? throw new ArgumentNullException( nameof( variations ) );
			this.textures = textures ?? throw new ArgumentNullException( nameof( textures ) );
			this.tables = tables;
		}

		/// <summary>True when a texture path is the flat-white placeholder.</summary>
		public static bool IsPlaceholder( string path ) =>
			path != null && path.IndexOf( "/flat/", StringComparison.OrdinalIgnoreCase ) >= 0 && path.IndexOf( "_white", StringComparison.OrdinalIgnoreCase ) >= 0;

		static bool IsFlat( string path ) => path != null && path.IndexOf( "/flat/", StringComparison.OrdinalIgnoreCase ) >= 0;

		string PathOf( FmdlTexture texture ) => texture.FtexPath ?? variations.NameOf( texture.PathHash );

		/// <summary>
		/// The dressing for a model, or null when none of its colour slots is the placeholder once <paramref name="applied"/>
		/// (the default variation the caller already puts on it, may be null) has painted what it paints.
		/// </summary>
		public DressDecision Find( string fmdlPath, FmdlFile model, PackageInfo modelPackage, FovaDefault applied = null )
		{
			if ( model == null ) throw new ArgumentNullException( nameof( model ) );
			var decision = new DressDecision { ModelPath = fmdlPath };
			for ( int m = 0; m < model.Materials.Count; m++ )
			{
				var slot = model.Materials[m].FindTexture( "Base_Tex_SRGB" );
				if ( slot == null || slot.Texture >= model.Textures.Count || !IsPlaceholder( PathOf( model.Textures[slot.Texture] ) ) ) continue;
				if ( Paints( applied, m ) ) continue;
				decision.Slots.Add( new DressSlot { Material = m, Code = (uint)model.Materials[m].NameHash } );
			}
			AddRecipeVariations( decision, model, modelPackage );
			if ( decision.Slots.Count == 0 ) return decision.RecipeVariations.Count > 0 ? decision : null;

			Measure( model, applied, decision );
			var swaps = new FovaDefault { Rule = Rule };

			// A slot nothing draws needs nothing; dressing it could only change the look the default gave the rest
			foreach ( var slot in decision.Slots )
				if ( slot.DrawnTriangles == 0 ) Decide( slot, DressVerdict.NotDrawn, "hidden", "every mesh drawing it is in a mesh group hidden by default (after the default variation)" );
			Emissive( model, decision );
			EveryOption( fmdlPath, model, modelPackage, applied, decision, swaps );
			RuntimeTexture( fmdlPath, model, decision, swaps );
			TextureFamily( fmdlPath, model, decision, swaps );
			Companion( fmdlPath, model, decision, swaps );
			AuthoredPlain( fmdlPath, model, modelPackage, decision );
			foreach ( var slot in decision.Slots )
			{
				if ( slot.Rule != null ) continue;
				if ( slot.Size < HolderSize ) { Decide( slot, DressVerdict.NotDrawn, "holder", $"only a {slot.Size * 100:0.#} cm material holder draws it" ); continue; }
				if ( fmdlPath != null && fmdlPath.IndexOf( "/effect/", StringComparison.OrdinalIgnoreCase ) >= 0 )
					Decide( slot, DressVerdict.Unknown, "effect", "an effect model: its look comes from the effect (.vfx) that spawns it, which the mount doesn't read; nothing in the archives, packages or variations names a texture for it" );
				else Decide( slot, DressVerdict.Unknown, "none", "no variation, companion model or texture family paints it" + ( slot.Evidence != null ? "; " + slot.Evidence : "" ) );
			}

			if ( swaps.Textures.Count > 0 )
			{
				swaps.Variation ??= new FormVariationRef { Path = fmdlPath + ".dress", Stem = Path.GetFileNameWithoutExtension( fmdlPath ) + " (table dressing)" };
				decision.Variation = swaps;
			}
			decision.Verdict = Overall( decision );
			return decision;
		}

		/// <summary>The least certain verdict of the slots that draw (holders count only when fixed); <see cref="DressVerdict.NotDrawn"/> when none draws.</summary>
		static DressVerdict Overall( DressDecision decision )
		{
			DressVerdict worst = DressVerdict.NotDrawn;
			bool anyDrawn = false;
			foreach ( var slot in decision.Slots )
			{
				if ( slot.DrawnTriangles == 0 || slot.Size < HolderSize && slot.Verdict != DressVerdict.Fixed ) continue;
				anyDrawn = true;
				if ( Rank( slot.Verdict ) > Rank( worst ) || worst == DressVerdict.NotDrawn ) worst = slot.Verdict;
			}
			return anyDrawn ? worst : DressVerdict.NotDrawn;
		}

		static int Rank( DressVerdict verdict )
		{
			switch ( verdict )
			{
				case DressVerdict.Unknown: return 4;
				case DressVerdict.StandIn: return 3;
				case DressVerdict.Fixed: return 2;
				case DressVerdict.IntendedPlain: return 1;
				default: return 0;
			}
		}

		static void Decide( DressSlot slot, DressVerdict verdict, string rule, string evidence )
		{
			slot.Verdict = verdict;
			slot.Rule = rule;
			slot.Evidence = evidence;
		}

		/// <summary>True when the applied variation puts a real (not flat), found colour on the material.</summary>
		static bool Paints( FovaDefault applied, int material )
		{
			if ( applied == null ) return false;
			FovaTexture last = null;
			foreach ( var texture in applied.Textures )
				if ( texture.Material == material && texture.Role == "Base_Tex_SRGB" ) last = texture;
			return last != null && last.Source != null && !IsFlat( last.Path ?? last.Source.Path );
		}

		/// <summary>How much of each slot draws: mesh groups' flags, then the applied variation's hide and show lists.</summary>
		static void Measure( FmdlFile model, FovaDefault applied, DressDecision decision )
		{
			var visible = new bool[model.MeshGroups.Count];
			for ( int g = 0; g < visible.Length; g++ )
			{
				visible[g] = !model.MeshGroups[g].Invisible;
				uint code = (uint)model.MeshGroups[g].NameHash;
				if ( applied != null && applied.HideMeshGroups.Contains( code ) ) visible[g] = false;
				if ( applied != null && applied.ShowMeshGroups.Contains( code ) ) visible[g] = true;
			}
			foreach ( var slot in decision.Slots )
			{
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				foreach ( var mesh in model.Meshes )
				{
					if ( mesh.Material != slot.Material || mesh.Has( FmdlMeshFlags.ShadowOnly ) || mesh.Indices == null || mesh.Positions == null ) continue;
					bool drawn = true;
					int group = mesh.MeshGroup;
					for ( int depth = 0; group >= 0 && group < visible.Length && depth < 64; depth++ )
					{
						if ( !visible[group] ) { drawn = false; break; }
						group = model.MeshGroups[group].Parent;
					}
					if ( !drawn ) continue;
					slot.DrawnTriangles += mesh.Indices.Length / 3;
					foreach ( var p in mesh.Positions )
					{
						min = Vector3.Min( min, p );
						max = Vector3.Max( max, p );
					}
				}
				if ( slot.DrawnTriangles > 0 )
				{
					var size = max - min;
					slot.Size = Math.Max( size.X, Math.Max( size.Y, size.Z ) );
				}
			}
		}

		// ---- Rules ----

		void Emissive( FmdlFile model, DressDecision decision )
		{
			foreach ( var slot in decision.Slots )
			{
				var material = model.Materials[slot.Material];
				if ( slot.Rule != null || material.Technique == null || material.Technique.IndexOf( "Constant", StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
				var colour = material.FindParameter( "SelfColor" );
				var intensity = material.FindParameter( "SelfColorIntensity" );
				string light = colour == null ? "no SelfColor" : $"SelfColor ({colour.Value.X:0.##}, {colour.Value.Y:0.##}, {colour.Value.Z:0.##}){( intensity != null ? $" x {intensity.Value.X:0.#}" : "" )}";
				Decide( slot, DressVerdict.IntendedPlain, "emissive", $"{material.Technique} draws its colour unlit as a light: white base times {light}" );
			}
		}

		/// <summary>The best variation in the model's folder, counting every choice option; see the class summary.</summary>
		void EveryOption( string fmdlPath, FmdlFile model, PackageInfo modelPackage, FovaDefault applied, DressDecision decision, FovaDefault swaps )
		{
			string folder = FormVariationLibrary.VariationFolder( fmdlPath );
			if ( folder == null ) return;
			var open = new Dictionary<uint, DressSlot>();
			foreach ( var slot in decision.Slots )
				if ( slot.Rule == null && !open.ContainsKey( slot.Code ) ) open.Add( slot.Code, slot );
			if ( open.Count == 0 ) return;

			FormVariationRef best = null;
			int bestCover = 0, bestOrder = int.MaxValue;
			foreach ( var variation in variations.Variations )
			{
				if ( variation.Data == null || !variation.Path.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) ) continue;
				var covered = new HashSet<uint>();
				foreach ( var change in variation.Data.AllChanges )
					foreach ( var swap in change.Textures )
						if ( open.ContainsKey( swap.Material ) && IsRealColour( swap, variation ) ) covered.Add( swap.Material );
				if ( covered.Count == 0 ) continue;
				int order = Order( variation, applied );
				if ( covered.Count > bestCover || ( covered.Count == bestCover && ( order < bestOrder || ( order == bestOrder && string.CompareOrdinal( variation.Path, best.Path ) < 0 ) ) ) )
				{
					best = variation;
					bestCover = covered.Count;
					bestOrder = order;
				}
			}
			if ( best == null ) return;

			// The variation as the game applies it by default (fixed part, first option of each choice) ...
			var described = variations.Describe( best.Path, model, modelPackage );
			if ( described != null ) Add( swaps, described.Textures, decision );
			swaps.Variation = best;

			// ... then, per slot it leaves white, the first option that paints it
			var painted = new HashSet<uint>();
			foreach ( var change in StandardChanges( best.Data ) )
				foreach ( var swap in change.Textures )
					if ( open.ContainsKey( swap.Material ) && IsRealColour( swap, best ) ) painted.Add( swap.Material );
			int extraOptions = 0;
			foreach ( var choice in best.Data.Choices )
				foreach ( var option in choice.Options )
				{
					var newly = new List<uint>();
					foreach ( var swap in option.Textures )
						if ( open.ContainsKey( swap.Material ) && !painted.Contains( swap.Material ) && IsRealColour( swap, best ) && !newly.Contains( swap.Material ) ) newly.Add( swap.Material );
					if ( newly.Count == 0 ) continue;
					extraOptions++;
					foreach ( var swap in option.Textures )
						if ( newly.Contains( swap.Material ) ) Add( swaps, Resolve( swap, best, model, modelPackage ), decision );
					foreach ( var code in newly ) painted.Add( code );
				}

			string table = bodyOrder != null && bodyOrder.TryGetValue( best.Path, out int row ) ? $", body {row + 1} of the soldier tables' bodyFova list" : "";
			foreach ( var pair in open )
				if ( painted.Contains( pair.Key ) )
					Decide( pair.Value, DressVerdict.Fixed, "every option",
						$"{best.Path}{table} paints it{( extraOptions > 0 ? $" ({extraOptions} choice option(s) beyond the default first ones)" : "" )}" );
		}

		/// <summary>Lower is preferred among variations painting as many slots: soldier table body order, then the applied default, then the rest.</summary>
		int Order( FormVariationRef variation, FovaDefault applied )
		{
			if ( tables != null && bodyOrder == null )
			{
				var order = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
				if ( tables.Lists.TryGetValue( "bodyFova", out var bodies ) )
					for ( int i = 0; i < bodies.Count; i++ )
						if ( bodies[i].Variation != null && !order.ContainsKey( bodies[i].Variation ) ) order.Add( bodies[i].Variation, i );
				lock ( gate ) bodyOrder ??= order;
			}
			if ( bodyOrder != null && bodyOrder.TryGetValue( variation.Path, out int row ) ) return row;
			if ( applied?.Variation != null && string.Equals( applied.Variation.Path, variation.Path, StringComparison.OrdinalIgnoreCase ) ) return 100000;
			return 200000;
		}

		static IEnumerable<FovaChange> StandardChanges( FormVariationFile data )
		{
			yield return data.Fixed;
			foreach ( var choice in data.Choices )
				if ( choice.Options.Count > 0 ) yield return choice.Options[0];
		}

		static readonly uint BaseRole = FormVariationFile.StrCode32( "Base_Tex_SRGB" );

		bool IsRealColour( FovaTextureSwap swap, FormVariationRef variation )
		{
			if ( swap.IsParameter || swap.Role != BaseRole ) return false;
			string path = swap.TexturePath ?? variations.NameOf( swap.TextureHash );
			return !IsFlat( path ) && variations.FindTexture( swap, variation, null ) != null;
		}

		IEnumerable<FovaTexture> Resolve( FovaTextureSwap swap, FormVariationRef variation, FmdlFile model, PackageInfo modelPackage )
		{
			if ( swap.IsParameter ) yield break;
			FtexSource source = null;
			bool looked = false;
			for ( int m = 0; m < model.Materials.Count; m++ )
			{
				if ( (uint)model.Materials[m].NameHash != swap.Material ) continue;
				if ( !looked ) { source = variations.FindTexture( swap, variation, modelPackage ); looked = true; }
				yield return new FovaTexture
				{
					Material = m,
					Role = FormVariationLibrary.RoleName( swap.Role ),
					Hash = swap.TextureHash,
					Path = swap.TexturePath ?? variations.NameOf( swap.TextureHash ) ?? source?.Path,
					Source = source,
				};
			}
		}

		/// <summary>Adds found swaps; counts the rest as unresolved.</summary>
		static void Add( FovaDefault swaps, IEnumerable<FovaTexture> list, DressDecision decision )
		{
			foreach ( var texture in list )
			{
				if ( texture.Source == null ) { decision.Unresolved++; continue; }
				swaps.Textures.Add( texture );
			}
		}

		/// <summary>The colour of the family the material's other maps name; see the class summary.</summary>
		void TextureFamily( string fmdlPath, FmdlFile model, DressDecision decision, FovaDefault swaps )
		{
			foreach ( var slot in decision.Slots )
			{
				if ( slot.Rule != null ) continue;
				var material = model.Materials[slot.Material];
				string folder = null, family = null;
				foreach ( var t in material.Textures )
				{
					if ( t.Role == "Base_Tex_SRGB" || t.Texture >= model.Textures.Count ) continue;
					string path = PathOf( model.Textures[t.Texture] );
					if ( path == null || IsFlat( path ) || path.IndexOf( "/common_source/", StringComparison.OrdinalIgnoreCase ) >= 0 ) continue;
					string stem = Path.GetFileNameWithoutExtension( path );
					int cut = stem.LastIndexOf( '_' );
					if ( cut <= 0 ) continue;
					folder = path.Substring( 0, path.LastIndexOf( '/' ) + 1 );
					family = stem.Substring( 0, cut );
					break;
				}
				// Another item's shared maps ("pik0_body0_def_srm" on pik7) name another item's colours
				string code = FirstPart( Path.GetFileNameWithoutExtension( fmdlPath ) );
				if ( family == null || !string.Equals( FirstPart( family ), code, StringComparison.OrdinalIgnoreCase ) ) continue;

				var candidates = Candidates( folder, family );
				// Survive keeps the maps of its own copies under /Assets/ssd but the colours under the Phantom Pain folder
				if ( candidates.Count == 0 && folder.StartsWith( SurviveRoot, StringComparison.OrdinalIgnoreCase ) )
					candidates = Candidates( PhantomPainRoot + folder.Substring( SurviveRoot.Length ), family );
				if ( candidates.Count == 0 ) continue;
				candidates.Sort( StringComparer.Ordinal );

				// The colour another model of the folder ships with for the same material, e.g. "bk0" from "avm_hair0_a0_bk0_bsm_alp"
				string chosen = null, why = $"first of {candidates.Count} colours by name";
				foreach ( var other in ModelsIn( fmdlPath ) )
				{
					string used = BaseOf( other.Model, slot.Code );
					if ( used == null ) continue;
					string usedStem = Path.GetFileNameWithoutExtension( used );
					string colour = ColourToken( usedStem );
					if ( colour == null ) continue;
					foreach ( var candidate in candidates )
						if ( Path.GetFileName( candidate ).IndexOf( "_" + colour + "_", StringComparison.OrdinalIgnoreCase ) > 0 ) { chosen = candidate; break; }
					if ( chosen != null ) { why = $"colour \"{colour}\" as {Path.GetFileName( other.Path )} ships ({Path.GetFileName( used )})"; break; }
				}
				chosen ??= candidates[0];
				var source = Texture( chosen );
				if ( source == null ) { decision.Unresolved++; continue; }
				swaps.Textures.Add( new FovaTexture { Material = slot.Material, Role = "Base_Tex_SRGB", Path = chosen, Hash = source.Hash, Source = source } );
				Decide( slot, DressVerdict.Fixed, "texture family",
					$"its maps name the family {family}; {candidates.Count} colour maps exist ({string.Join( ", ", ShortNames( candidates, family ) )}); took {Path.GetFileName( chosen )}: {why}. No table names the colour; the executable picks it" );
			}
		}

		const string SurviveRoot = "/Assets/ssd/", PhantomPainRoot = "/Assets/tpp/";

		/// <summary>The colour maps ("family_..._bsm....ftex") of a texture family in a folder.</summary>
		List<string> Candidates( string folder, string family )
		{
			var candidates = new List<string>();
			foreach ( var file in FilesIn( folder ) )
			{
				string name = file.Substring( folder.Length );
				if ( name.StartsWith( family + "_", StringComparison.OrdinalIgnoreCase ) && name.IndexOf( "_bsm", StringComparison.OrdinalIgnoreCase ) > 0
					&& name.EndsWith( ".ftex", StringComparison.OrdinalIgnoreCase ) ) candidates.Add( file );
			}
			return candidates;
		}

		static string FirstPart( string stem )
		{
			int underscore = stem.IndexOf( '_' );
			return underscore < 0 ? stem : stem.Substring( 0, underscore );
		}

		static IEnumerable<string> ShortNames( List<string> paths, string family )
		{
			foreach ( var path in paths )
			{
				string name = Path.GetFileNameWithoutExtension( path );
				yield return name.Length > family.Length ? name.Substring( family.Length + 1 ) : name;
			}
		}

		/// <summary>The part of "family_xx0_bsm..." between the family and "_bsm": the second-last token before "_bsm".</summary>
		static string ColourToken( string stem )
		{
			int bsm = stem.IndexOf( "_bsm", StringComparison.OrdinalIgnoreCase );
			if ( bsm <= 0 ) return null;
			string head = stem.Substring( 0, bsm );
			int cut = head.LastIndexOf( '_' );
			return cut < 0 ? null : head.Substring( cut + 1 );
		}

		/// <summary>The real (not flat) colour map another model gives a material of this name, or null.</summary>
		string BaseOf( FmdlFile model, uint code )
		{
			foreach ( var material in model.Materials )
			{
				if ( (uint)material.NameHash != code ) continue;
				var slot = material.FindTexture( "Base_Tex_SRGB" );
				if ( slot == null || slot.Texture >= model.Textures.Count ) continue;
				string path = PathOf( model.Textures[slot.Texture] );
				if ( path != null && !IsFlat( path ) ) return path;
			}
			return null;
		}

		/// <summary>Copies the maps of a same-named material from another model of the folder; see the class summary.</summary>
		void Companion( string fmdlPath, FmdlFile model, DressDecision decision, FovaDefault swaps )
		{
			if ( fmdlPath == null || fmdlPath.IndexOf( "/chara/", StringComparison.OrdinalIgnoreCase ) < 0 ) return;
			var open = new List<DressSlot>();
			foreach ( var slot in decision.Slots ) if ( slot.Rule == null ) open.Add( slot );
			if ( open.Count == 0 ) return;

			// The companion holding most of the open slots' names with real colour maps; ties go to the first path
			(string Path, PackagedFile File, FmdlFile Model) best = default;
			int bestCount = 0, bestDistance = int.MaxValue;
			foreach ( var other in ModelsIn( fmdlPath ) )
			{
				if ( string.Equals( other.Path, fmdlPath, StringComparison.OrdinalIgnoreCase ) ) continue;
				int count = 0;
				foreach ( var slot in open ) if ( BaseOf( other.Model, slot.Code ) != null ) count++;
				if ( count == 0 ) continue;
				int distance = Differences( Path.GetFileNameWithoutExtension( other.Path ), Path.GetFileNameWithoutExtension( fmdlPath ) ).Count;
				if ( count > bestCount || ( count == bestCount && distance < bestDistance ) ) { best = other; bestCount = count; bestDistance = distance; }
			}
			if ( bestCount == 0 ) return;

			var renames = Differences( Path.GetFileNameWithoutExtension( best.Path ), Path.GetFileNameWithoutExtension( fmdlPath ) );
			foreach ( var slot in open )
			{
				FmdlMaterialInstance source = null;
				foreach ( var material in best.Model.Materials )
					if ( (uint)material.NameHash == slot.Code && BaseOf( best.Model, slot.Code ) != null ) { source = material; break; }
				if ( source == null ) continue;
				var mine = model.Materials[slot.Material];
				int copied = 0, renamed = 0;
				foreach ( var t in source.Textures )
				{
					if ( t.Role == null || mine.FindTexture( t.Role ) == null || t.Texture >= best.Model.Textures.Count ) continue;
					var texture = best.Model.Textures[t.Texture];
					string path = PathOf( texture );
					FtexSource found = null;
					// The same file for this model's name parts, when the game has one ("avm_hair0_a0_bk0" → "avm_hair0_c0_bk0")
					string swapped = path;
					foreach ( var (from, to) in renames )
						if ( from.Length > 0 && swapped != null && swapped.IndexOf( "_" + from + "_", StringComparison.OrdinalIgnoreCase ) >= 0 ) swapped = ReplaceToken( swapped, from, to );
					if ( swapped != path && ( found = Texture( swapped ) ) != null ) { path = swapped; renamed++; }
					found ??= textures.Find( texture, best.File.Package );
					if ( found == null ) { decision.Unresolved++; continue; }
					swaps.Textures.Add( new FovaTexture { Material = slot.Material, Role = t.Role, Path = path, Hash = found.Hash, Source = found } );
					copied++;
				}
				if ( copied == 0 ) continue;
				Decide( slot, DressVerdict.Fixed, "companion model",
					$"{best.Path} has a material of the same name ({slot.Code:x8}) with real maps; copied {copied}{( renamed > 0 ? $", {renamed} renamed for this model ({string.Join( ", ", renames.ConvertAll( r => r.From + " -> " + r.To ) )})" : "" )}" );
			}
		}

		/// <summary>The "_"-separated parts in which two names of the same shape differ, as (companion's, this model's) ("a0" → "c0");
		/// many when the shapes differ, so such companions rank last.</summary>
		static List<(string From, string To)> Differences( string companion, string mine )
		{
			var result = new List<(string From, string To)>();
			var x = companion.Split( '_' );
			var y = mine.Split( '_' );
			if ( x.Length != y.Length )
			{
				// Not comparable part by part: rank last, rename nothing
				for ( int i = 0; i < 99; i++ ) result.Add( ("", "") );
				return result;
			}
			for ( int i = 0; i < x.Length; i++ )
				if ( !string.Equals( x[i], y[i], StringComparison.OrdinalIgnoreCase ) ) result.Add( (x[i], y[i]) );
			return result;
		}

		static string ReplaceToken( string path, string from, string to )
		{
			int at = path.IndexOf( "_" + from + "_", StringComparison.OrdinalIgnoreCase );
			return path.Substring( 0, at + 1 ) + to + path.Substring( at + 1 + from.Length );
		}

		/// <summary>
		/// White on purpose: the material's other maps are found and none is a colour map, at least one comes from the model's
		/// own folder (the artist made a specular map for it but no colour map), and none of the rules above paints it. The
		/// look comes from the specular map (and, in the game, reflections). Its mean values go into the evidence.
		/// </summary>
		void AuthoredPlain( string fmdlPath, FmdlFile model, PackageInfo modelPackage, DressDecision decision )
		{
			string own = OwnFolder( fmdlPath );
			foreach ( var slot in decision.Slots )
			{
				if ( slot.Rule != null || slot.DrawnTriangles == 0 || slot.Size < HolderSize ) continue;
				if ( fmdlPath.IndexOf( "/effect/", StringComparison.OrdinalIgnoreCase ) >= 0 ) continue;
				var material = model.Materials[slot.Material];
				var authored = new List<string>();
				bool colourMap = false, missing = false;
				string measured = null;
				foreach ( var t in material.Textures )
				{
					if ( t.Role == "Base_Tex_SRGB" || t.Texture >= model.Textures.Count ) continue;
					var texture = model.Textures[t.Texture];
					string path = PathOf( texture );
					if ( path == null || IsFlat( path ) ) continue;
					var source = textures.Find( texture, modelPackage );
					if ( source == null ) { missing = true; continue; }
					if ( path.IndexOf( "_bsm", StringComparison.OrdinalIgnoreCase ) >= 0 || path.IndexOf( "_lym", StringComparison.OrdinalIgnoreCase ) >= 0 ) colourMap = true;
					if ( own != null && path.StartsWith( own, StringComparison.OrdinalIgnoreCase ) ) authored.Add( Path.GetFileName( path ) );
					if ( t.Role == "SpecularMap_Tex_LIN" )
					{
						var mean = MeanColour( source );
						if ( !float.IsNaN( mean.X ) ) measured = $"{Path.GetFileName( path )} averages specular {mean.X:0.00}, roughness {mean.Y:0.00}, metal {mean.Z:0.00}";
					}
				}
				if ( colourMap || missing || authored.Count == 0 ) continue;
				Decide( slot, DressVerdict.IntendedPlain, "authored plain",
					$"its own maps ({string.Join( ", ", authored )}) exist but no colour map does, and nothing in the game paints it; {measured ?? "no specular map"}" );
			}
		}

		/// <summary>The model's asset folder: the part of its path before "/scenes/" (any case), with a trailing slash.</summary>
		static string OwnFolder( string fmdlPath )
		{
			int scenes = fmdlPath.IndexOf( "/scenes/", StringComparison.OrdinalIgnoreCase );
			return scenes < 0 ? null : fmdlPath.Substring( 0, scenes + 1 );
		}

		void RuntimeTexture( string fmdlPath, FmdlFile model, DressDecision decision, FovaDefault swaps )
		{
			foreach ( var known in RuntimeTextures )
			{
				if ( !string.Equals( known.Model, fmdlPath, StringComparison.OrdinalIgnoreCase ) ) continue;
				var source = Texture( known.StandIn );
				foreach ( var slot in decision.Slots )
				{
					if ( slot.Rule != null ) continue;
					if ( source != null )
						swaps.Textures.Add( new FovaTexture { Material = slot.Material, Role = "Base_Tex_SRGB", Path = known.StandIn, Hash = source.Hash, Source = source } );
					else decision.Unresolved++;
					Decide( slot, DressVerdict.StandIn, "runtime texture", $"{known.Evidence}; {Path.GetFileName( known.StandIn )} stands in" );
				}
			}
		}

		// ---- The avatar ----

		/// <summary>
		/// For the avatar's body (the model in a pack the avatar editor's list loads, under /chara/avm/): the first face type,
		/// hair style and skin colour of that list, as their .fv2 paths.
		/// </summary>
		void AddRecipeVariations( DressDecision decision, FmdlFile model, PackageInfo modelPackage )
		{
			if ( modelPackage == null || decision.ModelPath == null || decision.ModelPath.IndexOf( "/chara/avm/", StringComparison.OrdinalIgnoreCase ) < 0 ) return;
			var packs = Avatar();
			// The body is the one in the list's parts pack ("/player/parts/plparts_avatar_man.fpk"); faces and hair have their own packs
			if ( !packs.Packs.Exists( p => p.IndexOf( "/player/parts/", StringComparison.OrdinalIgnoreCase ) >= 0 && string.Equals( p, modelPackage.Path, StringComparison.OrdinalIgnoreCase ) ) ) return;
			foreach ( var kind in new[] { "/avatar/body/", "/avatar/face/", "/avatar/hair/" } )
			{
				string pack = packs.Packs.Find( p => p.IndexOf( kind, StringComparison.OrdinalIgnoreCase ) >= 0 );
				string fv2 = pack == null ? null : VariationIn( pack );
				if ( fv2 != null ) decision.RecipeVariations.Add( fv2 );
			}
		}

		/// <summary>
		/// The form variations a character built on this body should wear when the game dresses it from the avatar editor's
		/// pack list (the first skin colour, face type and hair style; see <see cref="DressDecision.RecipeVariations"/>), in
		/// order. Empty for every other model. Needs only the model's path and package, not the model.
		/// </summary>
		public List<string> RecipeVariationsFor( string fmdlPath, PackageInfo modelPackage )
		{
			var decision = new DressDecision { ModelPath = fmdlPath };
			AddRecipeVariations( decision, null, modelPackage );
			return new List<string>( decision.RecipeVariations );
		}

		/// <summary>The avatar editor's pack list, read once from <see cref="AvatarScript"/>.</summary>
		AvatarPacks Avatar() => Avatar( "AVATAR_ASSET_LIST" );

		/// <summary>
		/// One of the avatar editor's pack lists ("AVATAR_ASSET_LIST", Survive's "AVATAR_ASSET_LIST_FEMALE"), read once from
		/// <see cref="AvatarScript"/> in the game's own root first (Survive's /Assets/ssd/script/lib/TppDefine.lua).
		/// </summary>
		AvatarPacks Avatar( string listName )
		{
			lock ( gate ) if ( avatars.TryGetValue( listName, out var cached ) ) return cached;
			var result = new AvatarPacks();
			string script = content.Locate( AvatarScript, index );
			try
			{
				if ( !index.TryGet( script, out var location ) ) result.Error = $"{script} not found";
				else
				{
					string text = System.Text.Encoding.UTF8.GetString( location.Read() );
					int start = text.IndexOf( listName, StringComparison.Ordinal );
					// The male list's name starts the female one's: skip that
					while ( start >= 0 && start + listName.Length < text.Length && ( char.IsLetterOrDigit( text[start + listName.Length] ) || text[start + listName.Length] == '_' ) )
						start = text.IndexOf( listName, start + listName.Length, StringComparison.Ordinal );
					int end = start < 0 ? -1 : text.IndexOf( '}', start );
					if ( start < 0 || end < 0 ) result.Error = $"no {listName} in {script}";
					else
					{
						int at = start;
						while ( true )
						{
							int open = text.IndexOf( '"', at );
							if ( open < 0 || open > end ) break;
							int close = text.IndexOf( '"', open + 1 );
							if ( close < 0 || close > end ) break;
							result.Packs.Add( text.Substring( open + 1, close - open - 1 ) );
							at = close + 1;
						}
					}
				}
			}
			catch ( Exception e ) when ( e is IOException || e is InvalidDataException )
			{
				result.Error = e.Message;
			}
			lock ( gate )
			{
				if ( !avatars.TryGetValue( listName, out var first ) ) avatars[listName] = first = result;
				return first;
			}
		}

		/// <summary>
		/// The .fv2 of the avatar editor's first hair style, from the male list or Survive's female one
		/// ("AVATAR_ASSET_LIST_FEMALE"); null when there is none. It colours the hair model, whose own texture is the
		/// flat-white placeholder. Survive's player models wear it over the hair (<see cref="CharacterCatalog"/>). The face
		/// type's .fv2 isn't for them: it hides the head of The Phantom Pain's avatar body, a mesh group the face model shares.
		/// </summary>
		public string AvatarHair( bool female )
		{
			var packs = Avatar( female ? "AVATAR_ASSET_LIST_FEMALE" : "AVATAR_ASSET_LIST" );
			string pack = packs.Packs.Find( p => p.IndexOf( "/avatar/hair/", StringComparison.OrdinalIgnoreCase ) >= 0 );
			return pack == null ? null : VariationIn( pack );
		}

		/// <summary>The avatar editor's pack list from <see cref="AvatarScript"/> (empty when unreadable; see <see cref="AvatarError"/>).</summary>
		public IReadOnlyList<string> AvatarPackList => Avatar().Packs;

		public string AvatarError => Avatar().Error;

		/// <summary>The .fv2 a package holds (the variation listed with that package as a copy), or null.</summary>
		string VariationIn( string packagePath )
		{
			string fpkd = Path.ChangeExtension( packagePath, ".fpkd" );
			foreach ( var variation in variations.Variations )
				foreach ( var copy in variation.Copies )
					if ( string.Equals( copy.Package.Path, packagePath, StringComparison.OrdinalIgnoreCase ) || string.Equals( copy.Package.Path, fpkd, StringComparison.OrdinalIgnoreCase ) )
						return variation.Path;
			return null;
		}

		// ---- Lookups ----

		/// <summary>A texture by path from the archives or packages, or null.</summary>
		FtexSource Texture( string path )
		{
			if ( path == null ) return null;
			if ( index.TryGet( path, out var location ) ) return TextureLibrary.FromArchive( location );
			if ( packages.TryGet( path, out var packaged ) ) return TextureLibrary.FromPackage( packaged );
			return null;
		}

		/// <summary>Every archive file and packaged file directly in a folder ("/Assets/.../Pictures/hair/"), sorted.</summary>
		IReadOnlyList<string> FilesIn( string folder )
		{
			lock ( gate ) if ( folderFiles.TryGetValue( folder, out var cached ) ) return cached;
			var list = new List<string>();
			foreach ( var location in index.Files )
			{
				string name = location.Entry.Name;
				if ( name != null && name.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) && name.IndexOf( '/', folder.Length ) < 0 ) list.Add( name );
			}
			foreach ( var file in packages.WithExtension( "ftex" ) )
				if ( file.Path.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) && file.Path.IndexOf( '/', folder.Length ) < 0 && !list.Contains( file.Path ) ) list.Add( file.Path );
			list.Sort( StringComparer.Ordinal );
			lock ( gate ) folderFiles[folder] = list;
			return list;
		}

		/// <summary>Every model in the same folder as a model (read once per folder), sorted by path.</summary>
		IReadOnlyList<(string Path, PackagedFile File, FmdlFile Model)> ModelsIn( string fmdlPath )
		{
			int slash = fmdlPath.LastIndexOf( '/' );
			string folder = fmdlPath.Substring( 0, slash + 1 );
			lock ( gate ) if ( folderModels.TryGetValue( folder, out var cached ) ) return cached;
			var list = new List<(string, PackagedFile, FmdlFile)>();
			foreach ( var file in packages.WithExtension( "fmdl" ) )
			{
				if ( !file.Path.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) || file.Path.IndexOf( '/', folder.Length ) >= 0 ) continue;
				try { list.Add( (file.Path, file, FmdlFile.Read( packages.ReadMemory( file ).Span, fmdlNames )) ); }
				catch ( Exception e ) when ( e is InvalidDataException || e is IOException || e is ArgumentException || e is IndexOutOfRangeException ) { }
			}
			list.Sort( ( a, b ) => string.CompareOrdinal( a.Item1, b.Item1 ) );
			lock ( gate ) folderModels[folder] = list;
			return list;
		}

		/// <summary>The mean of a texture's channels (0..1, red, green, blue) at a small mip; NaN when it can't be read.</summary>
		Vector3 MeanColour( FtexSource source )
		{
			ulong key = source.Hash != 0 ? source.Hash : Hashing.HashFileNameWithExtension( source.Path ?? "" );
			lock ( gate ) if ( meanColours.TryGetValue( key, out var cached ) ) return cached;
			var mean = new Vector3( float.NaN );
			try
			{
				var dds = textures.ToDds( source, 64, out _ );
				if ( dds != null ) mean = DdsMean( dds );
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is IOException || e is ArgumentException || e is IndexOutOfRangeException ) { }
			lock ( gate ) meanColours[key] = mean;
			return mean;
		}

		/// <summary>The mean colour of a DDS's top level: BGRA8, L8, BC1-BC5 (BC4 grey, BC5 red and green); NaN otherwise.</summary>
		static Vector3 DdsMean( byte[] dds )
		{
			if ( dds.Length < 128 || BitConverter.ToUInt32( dds, 0 ) != 0x20534444 ) return new Vector3( float.NaN );
			int height = BitConverter.ToInt32( dds, 12 ), width = BitConverter.ToInt32( dds, 16 );
			uint flags = BitConverter.ToUInt32( dds, 80 ), fourCc = BitConverter.ToUInt32( dds, 84 ), bits = BitConverter.ToUInt32( dds, 88 );
			int at = 128;
			var sum = Vector3.Zero;
			long count = 0;
			if ( ( flags & 4 ) == 0 )
			{
				int step = (int)Math.Max( 1, bits / 8 );
				for ( int i = 0; i < width * height && at + step <= dds.Length; i++, at += step, count++ )
					sum += step >= 3 ? new Vector3( dds[at + 2], dds[at + 1], dds[at] ) : new Vector3( dds[at] );
				return count == 0 ? new Vector3( float.NaN ) : sum / ( 255f * count );
			}
			int kind = fourCc == 0x31545844 ? 1 : fourCc == 0x33545844 ? 2 : fourCc == 0x35545844 ? 3 : fourCc == 0x31495441 ? 4 : fourCc == 0x32495441 ? 5 : 0;
			if ( kind == 0 ) return new Vector3( float.NaN );
			int blocks = ( ( width + 3 ) / 4 ) * ( ( height + 3 ) / 4 );
			int size = kind == 1 || kind == 4 ? 8 : 16;
			for ( int b = 0; b < blocks && at + size <= dds.Length; b++, at += size )
			{
				switch ( kind )
				{
					case 4: { float v = ChannelMean( dds, at ); sum += new Vector3( v ); break; }
					case 5: sum += new Vector3( ChannelMean( dds, at ), ChannelMean( dds, at + 8 ), 0 ); break;
					default: sum += ColourMean( dds, kind == 1 ? at : at + 8 ); break;
				}
				count++;
			}
			return count == 0 ? new Vector3( float.NaN ) : sum / ( 255f * count );
		}

		static Vector3 ColourMean( byte[] data, int at )
		{
			int c0 = data[at] | data[at + 1] << 8, c1 = data[at + 2] | data[at + 3] << 8;
			var a = new Vector3( ( c0 >> 11 & 31 ) * 255 / 31, ( c0 >> 5 & 63 ) * 255 / 63, ( c0 & 31 ) * 255 / 31 );
			var b = new Vector3( ( c1 >> 11 & 31 ) * 255 / 31, ( c1 >> 5 & 63 ) * 255 / 63, ( c1 & 31 ) * 255 / 31 );
			var palette = c0 > c1 ? new[] { a, b, ( 2 * a + b ) / 3, ( a + 2 * b ) / 3 } : new[] { a, b, ( a + b ) / 2, Vector3.Zero };
			uint indices = BitConverter.ToUInt32( data, at + 4 );
			var sum = Vector3.Zero;
			for ( int i = 0; i < 16; i++ ) sum += palette[( indices >> ( i * 2 ) ) & 3];
			return sum / 16;
		}

		static float ChannelMean( byte[] data, int at )
		{
			int a0 = data[at], a1 = data[at + 1];
			var values = new int[8];
			values[0] = a0;
			values[1] = a1;
			if ( a0 > a1 ) for ( int i = 1; i < 7; i++ ) values[i + 1] = ( ( 7 - i ) * a0 + i * a1 ) / 7;
			else
			{
				for ( int i = 1; i < 5; i++ ) values[i + 1] = ( ( 5 - i ) * a0 + i * a1 ) / 5;
				values[6] = 0;
				values[7] = 255;
			}
			ulong indices = 0;
			for ( int i = 0; i < 6; i++ ) indices |= (ulong)data[at + 2 + i] << ( i * 8 );
			float sum = 0;
			for ( int i = 0; i < 16; i++ ) sum += values[(int)( ( indices >> ( i * 3 ) ) & 7 )];
			return sum / 16;
		}
	}
}
