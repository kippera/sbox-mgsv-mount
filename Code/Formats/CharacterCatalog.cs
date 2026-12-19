using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Every person and animal a game has, as <see cref="CharacterRecipe"/>s the mount registers as spawnable models.
	/// Two sources, in this order:
	/// <list type="number">
	/// <item><b>The soldier tables</b> (The Phantom Pain only): one recipe per outfit in Soldier2FaceAndBodyData.lua,
	/// dressed with a face and hair (see <see cref="SoldierTables.BuildRecipes"/>).</item>
	/// <item><b>Character .parts files</b> under /Assets/tpp/parts/chara/ whose name says they describe a whole person or
	/// animal ("..._main0_def_v00.parts", "_plym", "_enef"...): the main model, plus the models it draws over it (cover
	/// models such as a prisoner's head). A person whose models have no head (fewer than <see cref="HeadVertexMinimum"/>
	/// vertices on the head bone) gets one: the player's bodies Snake's face and bionic arm, anyone else a face from the
	/// soldier tables for their sex, picked by the .parts name (<see cref="SoldierTables.PickFaces"/>). A .parts whose
	/// body a table recipe already dresses is left out.</item>
	/// </list>
	/// Models a .parts or variation hangs at a connection point (glasses, eye patches, held items) aren't listed: the
	/// builder places them (<see cref="CharacterAttachments"/>, which reads the .parts path at the start of
	/// <see cref="CharacterRecipe.Source"/>). The avatar's body is dressed as the avatar editor's first look (its skin, face
	/// and hair variations, <see cref="TableDressing.RecipeVariationsFor"/>) rather than with Snake's face. Ground Zeroes
	/// has no soldier tables and no form variations the mount reads, so its list is its .parts files alone.
	/// <para>
	/// Building reads the tables, every character .parts and about 300 models (1 to 3 s), so the mounts keep the result
	/// with their saved index (<see cref="Save"/>, <see cref="Load"/>).
	/// </para>
	/// </summary>
	public sealed class CharacterCatalog
	{
		/// <summary>Bumped whenever the rules change, so saved catalogues are rebuilt.</summary>
		public const int Version = 8;

		/// <summary>A model with fewer vertices than this whose strongest weight is the head bone (or below) has no head of its own.</summary>
		public const int HeadVertexMinimum = SoldierTables.OwnHeadMinimum;

		/// <summary>The recipes, tables first, then .parts in path order. Ids are unique.</summary>
		public readonly List<CharacterRecipe> Recipes = new List<CharacterRecipe>();

		/// <summary>What couldn't be used, for the log.</summary>
		public readonly List<string> Problems = new List<string>();

		/// <summary>Counts for the log: recipes from each source, .parts left out because a table recipe has their body or another .parts the same models.</summary>
		public int FromTables, FromPartsFiles, PartsCovered, PartsDuplicated, PartsSkipped, HeadsAdded;

		/// <summary>How long <see cref="Build"/> took.</summary>
		public long Milliseconds;

		/// <summary>Character codes of animals (folder names under /Assets/tpp/chara/), from their .parts rigs (tpp_dog, tpp_horse ...) and names.</summary>
		static readonly HashSet<string> AnimalCodes = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
		{ "mbd", "san", "hgh", "vlt", "mte",
			"ber", "bor", "cns", "csm", "ddg", "dnk", "equ", "got", "hnb", "hrs", "jcl", "kkl", "lyc", "nbn", "okp", "rat", "rvn",
			"stk", "whl", "wlf", "zbr", "btf", "pgn", "vpr", "apk",
		};

		/// <summary>
		/// Names for single models where one character folder holds different animals, from how the game spawns them
		/// (Mother Base's animal platform data and the motion archives each uses).
		/// </summary>
		static readonly Dictionary<string, string> ModelNames = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["ddg1"] = "D-Dog (puppy)", ["mbd1"] = "Eagle", ["got1"] = "Nubian goat",
		};

		/// <summary>A model path's four-character prefix, e.g. "ddg1" for ".../ddg1_main0_def.fmdl".</summary>
		static string Prefix( string modelPath )
		{
			var file = System.IO.Path.GetFileName( modelPath ?? "" );
			return file.Length >= 4 ? file.Substring( 0, 4 ) : file;
		}

		/// <summary>Codes of the player's own bodies and outfits (Snake, the avatar, DLC suits worn by the player).</summary>
		static readonly HashSet<string> PlayerCodes = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
		{
			"sna", "avm", "nin", "rai", "dla", "dlb", "dlc", "dld", "dle",
		};

		/// <summary>Named characters (bosses, allies, story people).</summary>
		static readonly HashSet<string> MainCodes = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
		{
			"oce", "ooc", "kaz", "qui", "hyu", "cdt", "ish", "wsp", "lqd", "vol", "mnt", "paz", "chi", "wmu",
		};

		/// <summary>Groups for codes the soldier tables' outfit names don't cover (other models of the same folders).</summary>
		static readonly Dictionary<string, string> GroupsByCode = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["dds"] = "Mother Base staff", ["ddr"] = "Mother Base staff", ["prs"] = "Prisoners", ["psv"] = "Prisoners", ["pdd"] = "Prisoners",
			["plh"] = "Prisoners", ["svs"] = "Soldiers", ["sva"] = "Soldiers", ["pfs"] = "Soldiers", ["pfa"] = "Soldiers", ["wss"] = "Soldiers",
			["chd"] = "Soldiers", ["uss"] = "Soldiers", ["ptn"] = "Civilians", ["nrs"] = "Civilians", ["dct"] = "Civilians",
		};

		const string SnakeFace = "/Assets/tpp/chara/sna/Scenes/sna0_face0_cov.fmdl";
		const string SnakeArm = "/Assets/tpp/chara/sna/Scenes/sna0_arm0_cov.fmdl";

		/// <summary>
		/// Builds the catalogue. Never throws for missing or damaged game data: what can't be used goes to
		/// <see cref="Problems"/>. <paramref name="names"/> names the hashed strings Ground Zeroes' .parts store (see
		/// <see cref="FoxDataNames.AddKnownPaths"/>); null builds them from the index when needed. <paramref name="dressing"/>
		/// (The Phantom Pain) gives the avatar its own face and hair; without it the avatar wears Snake's face.
		/// </summary>
		public static CharacterCatalog Build( FileIndex index, PackageIndex packages, FoxDataNames names = null, TableDressing dressing = null )
		{
			var timer = Stopwatch.StartNew();
			var catalog = new CharacterCatalog();
			var resolver = new SoldierTables.Resolver( index, packages );
			var ids = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

			// The soldier tables
			SoldierTableSet tables = null;
			try
			{
				tables = SoldierTables.Read( index, catalog.Problems );
				if ( tables != null )
					foreach ( var recipe in SoldierTables.BuildRecipes( index, packages, catalog.Problems, 0, tables, resolver ) )
						if ( catalog.Add( recipe, ids ) ) catalog.FromTables++;
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is LuaDataException || e is ArgumentException || e is IndexOutOfRangeException || e is InvalidCastException )
			{
				catalog.Problems.Add( $"soldier tables: {e.Message}" );
			}
			var dressedBodies = new HashSet<string>( catalog.Recipes.Select( r => r.Models[0] ), StringComparer.OrdinalIgnoreCase );

			// The .parts files
			var partsFiles = packages.WithExtension( "parts" )
				.Where( f => f.Named && f.Path.StartsWith( "/Assets/tpp/parts/chara/", StringComparison.OrdinalIgnoreCase ) && DescribesCharacter( f.Path ) )
				.OrderBy( f => f.Path, StringComparer.OrdinalIgnoreCase ).ToList();
			if ( names == null && partsFiles.Count > 0 && packages.Unnamed > 0 )
			{
				names = new FoxDataNames();
				names.AddKnownPaths( index, packages );
			}
			var seenModels = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var file in partsFiles )
			{
				PartsFile parts;
				try
				{
					parts = PartsFile.Read( file.Path, packages.Read( file ), names );
				}
				catch ( Exception e ) when ( e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException )
				{
					catalog.Problems.Add( $"{file.Path}: {e.Message}" );
					catalog.PartsSkipped++;
					continue;
				}
				var recipe = catalog.FromParts( parts, tables, resolver, dressedBodies, seenModels, packages, dressing );
				if ( recipe != null && catalog.Add( recipe, ids ) ) catalog.FromPartsFiles++;
			}

			catalog.Milliseconds = timer.ElapsedMilliseconds;
			return catalog;
		}

		/// <summary>A .parts file named like a whole character: "..._main0_def_v00", the player's "_plym0"/"_plyf0", the staff versions "_enem0"/"_enef0".</summary>
		static bool DescribesCharacter( string path )
		{
			string stem = SoldierTables.Stem( path ).ToLowerInvariant();
			return stem.Contains( "_main" ) || stem.Contains( "_ply" ) || stem.Contains( "_ene" );
		}

		bool Add( CharacterRecipe recipe, HashSet<string> ids )
		{
			if ( recipe == null || recipe.Models.Count == 0 || string.IsNullOrEmpty( recipe.Id ) ) return false;
			string id = recipe.Id;
			for ( int n = 2; !ids.Add( id ); n++ ) id = recipe.Id + "_" + n;
			recipe.Id = id;
			Recipes.Add( recipe );
			return true;
		}

		/// <summary>A recipe from one .parts file, or null when it is left out (counted).</summary>
		CharacterRecipe FromParts( PartsFile parts, SoldierTableSet tables, SoldierTables.Resolver resolver, HashSet<string> dressedBodies,
			HashSet<string> seenModels, PackageIndex packages, TableDressing dressing )
		{
			var main = parts.MainModel;
			string body = main?.ModelFile;
			if ( body == null || !resolver.Exists( body ) )
			{
				Problems.Add( $"{parts.Path}: main model {( body ?? ( main != null && main.UnnamedModelHash != 0 ? "0x" + main.UnnamedModelHash.ToString( "x" ) : "(none)" ) )} not found" );
				PartsSkipped++;
				return null;
			}
			if ( dressedBodies.Contains( body ) )
			{
				PartsCovered++;
				return null;
			}

			var recipe = new CharacterRecipe { Rig = parts.Rig };
			recipe.Models.Add( body );
			var leftOut = new List<string>();
			foreach ( var model in parts.Models )
			{
				if ( model == main || model.ModelFile == null ) continue;
				if ( model.Kind == "CoverModelDescription" && resolver.Exists( model.ModelFile ) )
				{
					if ( !recipe.Models.Contains( model.ModelFile ) ) recipe.Models.Add( model.ModelFile );
				}
				// Hung at a connection point: the builder places it from the .parts (CharacterAttachments)
				else if ( model.Kind == "ConnectModelDescription" ) continue;
				else leftOut.Add( SoldierTables.Stem( model.ModelFile ) + ( model.ConnectDestination != null ? " at " + model.ConnectDestination : "" ) );
			}
			if ( !seenModels.Add( string.Join( ";", recipe.Models ).ToLowerInvariant() ) )
			{
				PartsDuplicated++;
				return null;
			}

			string code = SoldierTables.CharaFolder( body ) ?? SoldierTables.CharaFolder( parts.Path ) ?? "";
			string stem = SoldierTables.Stem( parts.Path );
			var kind = SoldierTables.Describe( new SoldierBody { Name = SoldierTables.Stem( body ), Variation = body } );
			bool animal = AnimalCodes.Contains( code ) || ( parts.Rig != null && parts.Rig.IndexOf( "human", StringComparison.OrdinalIgnoreCase ) < 0 );
			bool humanRig = parts.Rig != null && parts.Rig.IndexOf( "human", StringComparison.OrdinalIgnoreCase ) >= 0;
			bool player = !animal && ( PlayerCodes.Contains( code ) || stem.IndexOf( "_ply", StringComparison.OrdinalIgnoreCase ) >= 0 );
			bool female = kind.Female || stem.EndsWith( "_f_v00", StringComparison.OrdinalIgnoreCase ) || stem.IndexOf( "_f_", StringComparison.OrdinalIgnoreCase ) >= 0;

			// The avatar wears the avatar editor's first skin, face and hair (its body has no head); plus Snake's arm, as other player bodies
			string headNote = null;
			var avatar = dressing != null && !animal && packages.TryGet( body, out var bodyFile ) ? dressing.RecipeVariationsFor( body, bodyFile.Package ) : null;
			if ( avatar != null && avatar.Count > 0 )
			{
				recipe.Variations.AddRange( avatar );
				if ( resolver.Exists( SnakeArm ) ) recipe.Models.Add( SnakeArm );
				headNote = "the avatar editor's first skin, face and hair (TppDefine.lua) and Snake's arm";
				HeadsAdded++;
			}

			// A person with no head of their own gets one; only bodies on the human rig are people (san0, a small
			// Sahelanthropus model with no rig, once got a soldier's face)
			else if ( !animal && humanRig && recipe.Models.Sum( m => resolver.HeadVertices( m ) ) < HeadVertexMinimum )
			{
				if ( player && !female && resolver.Exists( SnakeFace ) )
				{
					recipe.Models.Add( SnakeFace );
					if ( resolver.Exists( SnakeArm ) ) recipe.Models.Add( SnakeArm );
					headNote = "Snake's face and arm added (the player's body has no head)";
				}
				else if ( tables != null )
				{
					var faceKind = new BodyKind { Title = kind.Title, Group = kind.Group, Female = female, NeedsHead = true, Region = kind.Region };
					var face = SoldierTables.PickFaces( tables, faceKind, 1, stem ).FirstOrDefault();
					if ( face != null && AddFace( recipe, face, resolver ) ) headNote = $"face {face.Id} from the soldier tables added (the model has no head)";
				}
				if ( headNote != null ) HeadsAdded++;
				else headNote = "no head found in the model and none added";
			}

			string name = ModelNames.TryGetValue( Prefix( body ), out var byModel ) ? byModel
				: SoldierTables.CharacterCodes.TryGetValue( code, out var known ) ? known : code;
			if ( player && female ) name = "Female player outfit";
			string group = animal ? "Animals"
				: player ? "Player outfits"
				: MainCodes.Contains( code ) ? "Main characters"
				: kind.Group != "Other people" ? kind.Group
				: GroupsByCode.TryGetValue( code, out var byCode ) ? byCode
				: "Other people";
			recipe.Title = $"{name} ({stem})";
			recipe.Group = group;
			recipe.Id = $"characters/{group.ToLowerInvariant().Replace( ' ', '_' )}/{stem.ToLowerInvariant()}";
			recipe.Source = parts.Path
				+ ( headNote != null ? "; " + headNote : "" )
				+ ( leftOut.Count > 0 ? "; left out: " + string.Join( ", ", leftOut ) : "" );
			return recipe;
		}

		/// <summary>Adds a soldier-table face: the head and hair models its variations attach, and the variations that do more than attach.</summary>
		static bool AddFace( CharacterRecipe recipe, SoldierFace face, SoldierTables.Resolver resolver )
		{
			bool any = false;
			foreach ( var path in new[] { face.FaceModel, face.FaceDeco, face.Hair, face.HairDeco } )
			{
				if ( path == null ) continue;
				var variation = resolver.Variation( path );
				if ( variation == null ) continue;
				foreach ( var model in resolver.Attachments( variation ) )
					if ( resolver.Exists( model ) && !recipe.Models.Contains( model ) ) { recipe.Models.Add( model ); any = true; }
				if ( SoldierTables.DoesMoreThanAttach( variation ) && !recipe.Variations.Contains( path ) ) recipe.Variations.Add( path );
			}
			return any;
		}

		/// <summary>
		/// Models that only make sense as part of a person: every head, face and hair model some recipe adds to a body
		/// ("_face", "_head", "_hair" in the name, or the shared cm_head / cm_hair folders). The mounts keep these off the
		/// Props page once the people that wear them are listed (they stay loadable by path).
		/// </summary>
		public HashSet<string> CoveredPieces()
		{
			var pieces = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var recipe in Recipes )
				for ( int i = 1; i < recipe.Models.Count; i++ )
				{
					string path = recipe.Models[i].ToLowerInvariant();
					string file = path.Substring( path.LastIndexOf( '/' ) + 1 );
					if ( file.Contains( "_face" ) || file.Contains( "_head" ) || file.Contains( "_hair" ) || path.Contains( "/cm_head/" ) || path.Contains( "/cm_hair/" ) )
						pieces.Add( recipe.Models[i] );
				}
			return pieces;
		}

		/// <summary>
		/// The catalogue as text: a header line with <see cref="Version"/> and <paramref name="stamp"/> (what it was built
		/// from), then per recipe an "R" line (id, title, group, rig, source) and its "M" (model), "V" (variation) and "C"
		/// (choice kind and option, <see cref="CharacterRecipe.Choices"/>) lines, tab separated.
		/// </summary>
		public byte[] Save( string stamp )
		{
			var text = new StringBuilder();
			text.Append( "FoxCharacterCatalog\t" ).Append( Version ).Append( '\t' ).Append( Clean( stamp ) ).Append( '\n' );
			foreach ( var recipe in Recipes )
			{
				text.Append( "R\t" ).Append( Clean( recipe.Id ) ).Append( '\t' ).Append( Clean( recipe.Title ) ).Append( '\t' ).Append( Clean( recipe.Group ) )
					.Append( '\t' ).Append( Clean( recipe.Rig ) ).Append( '\t' ).Append( Clean( recipe.Source ) ).Append( '\n' );
				foreach ( var model in recipe.Models ) text.Append( "M\t" ).Append( Clean( model ) ).Append( '\n' );
				foreach ( var variation in recipe.Variations ) text.Append( "V\t" ).Append( Clean( variation ) ).Append( '\n' );
				foreach ( var choice in recipe.Choices ) text.Append( "C\t" ).Append( choice.Key ).Append( '\t' ).Append( choice.Value ).Append( '\n' );
			}
			return Encoding.UTF8.GetBytes( text.ToString() );
		}

		/// <summary>Reads a saved catalogue; null when it is damaged, from another <see cref="Version"/> or another <paramref name="stamp"/>.</summary>
		public static CharacterCatalog Load( byte[] data, string stamp )
		{
			if ( data == null || data.Length == 0 ) return null;
			var lines = Encoding.UTF8.GetString( data ).Split( '\n' );
			var header = lines[0].Split( '\t' );
			if ( header.Length != 3 || header[0] != "FoxCharacterCatalog" || header[1] != Version.ToString() || header[2] != Clean( stamp ) ) return null;

			var catalog = new CharacterCatalog();
			CharacterRecipe current = null;
			for ( int i = 1; i < lines.Length; i++ )
			{
				if ( lines[i].Length == 0 ) continue;
				var fields = lines[i].Split( '\t' );
				switch ( fields[0] )
				{
					case "R" when fields.Length == 6:
						current = new CharacterRecipe { Id = fields[1], Title = Null( fields[2] ), Group = Null( fields[3] ), Rig = Null( fields[4] ), Source = Null( fields[5] ) };
						catalog.Recipes.Add( current );
						break;
					case "M" when fields.Length == 2 && current != null:
						current.Models.Add( fields[1] );
						break;
					case "V" when fields.Length == 2 && current != null:
						current.Variations.Add( fields[1] );
						break;
					case "C" when fields.Length == 3 && current != null && int.TryParse( fields[1], out int kind ) && int.TryParse( fields[2], out int option ):
						current.Choices[kind] = option;
						break;
					default:
						return null;
				}
			}
			return catalog.Recipes.All( r => r.Models.Count > 0 ) ? catalog : null;
		}

		static string Clean( string text ) => text == null ? "" : text.Replace( '\t', ' ' ).Replace( '\n', ' ' ).Replace( '\r', ' ' );

		static string Null( string text ) => text.Length == 0 ? null : text;

		public override string ToString()
		{
			var groups = Recipes.GroupBy( r => r.Group ?? "?" ).OrderBy( g => g.Key ).Select( g => $"{g.Key} {g.Count()}" );
			return $"{Recipes.Count} characters ({FromTables} from the soldier tables, {FromPartsFiles} from .parts; {HeadsAdded} heads added; "
				+ $"{PartsCovered} .parts already dressed by the tables, {PartsDuplicated} duplicates, {PartsSkipped} unusable): {string.Join( ", ", groups )}";
		}
	}
}
