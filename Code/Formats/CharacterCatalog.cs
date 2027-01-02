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
	/// <item><b>Character .parts files</b> under /Assets/tpp/parts/chara/ (and Survive's /Assets/ssd/parts/chara/ plus its four
	/// whole machines under /Assets/ssd/parts/mecha/) whose name says they describe a whole person or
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
	/// has no soldier tables and no form variations the mount reads, so its list is its .parts files alone. Survive's face
	/// table (SsdNpcFaceAndBodyData.lua) has faces but no outfits, and its player is built from parts
	/// (<see cref="AddSurvivors"/>).
	/// <para>
	/// Building reads the tables, every character .parts and about 300 models (1 to 3 s), so the mounts keep the result
	/// with their saved index (<see cref="Save"/>, <see cref="Load"/>).
	/// </para>
	/// </summary>
	public sealed class CharacterCatalog
	{
		/// <summary>Bumped whenever the rules change, so saved catalogues are rebuilt.</summary>
		public const int Version = 10;

		/// <summary>A model with fewer vertices than this whose strongest weight is the head bone (or below) has no head of its own.</summary>
		public const int HeadVertexMinimum = SoldierTables.OwnHeadMinimum;

		/// <summary>The recipes, tables first, then .parts in path order. Ids are unique.</summary>
		public readonly List<CharacterRecipe> Recipes = new List<CharacterRecipe>();

		/// <summary>What couldn't be used, for the log.</summary>
		public readonly List<string> Problems = new List<string>();

		/// <summary>Counts for the log: recipes from each source, .parts left out because a table recipe has their body or another .parts the same models.</summary>
		public int FromTables, FromPartsFiles, PartsCovered, PartsDuplicated, PartsSkipped, HeadsAdded;

		/// <summary>Survive only: the player's outfits built from its parts (<see cref="AddSurvivors"/>), the Wanderers' other outfits (<see cref="AddOutfits"/>), and .parts that are props or bare base bodies.</summary>
		public int FromAvatar, FromOutfits, PartsNotPeople;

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

		/// <summary>
		/// A model path's code and number, e.g. "ddg1" for ".../ddg1_main0_def.fmdl", "zmb10" for Survive's
		/// ".../zmb10_main0_def.fmdl" (four characters would make it "zmb1"); the first four characters when there is no "_".
		/// </summary>
		static string Prefix( string modelPath )
		{
			var file = System.IO.Path.GetFileName( modelPath ?? "" );
			int end = file.IndexOf( '_' );
			return end > 0 ? file.Substring( 0, end ) : file.Length >= 4 ? file.Substring( 0, 4 ) : file;
		}

		// ---- Metal Gear Survive ----

		/// <summary>
		/// Survive's people and creatures by model stem, model code and number (<see cref="Prefix"/> of the main model) or
		/// .parts code: title and group. Names come from the packages that load them (npc_parts_zombiebom_normal.fpk,
		/// npc_parts_gluttony_normal.fpk, npc_parts_kaiju_normal.fpk ...), from SsdCrewGeneratorTable.json's unique crew
		/// (uniq_mlt, uniq_boy, uniq_nrs, uniq_plc, uniq_eng, uniq_seth) and from how they look. Base staff get ", male" or
		/// ", female".
		/// </summary>
		static readonly Dictionary<string, (string Title, string Group)> SurvivePeople = new Dictionary<string, (string, string)>( StringComparer.OrdinalIgnoreCase )
		{
			["npc0"] = ("Crew member, shirt", BaseStaff), ["npc1"] = ("Crew member, shirt", BaseStaff),
			["npc2"] = ("Crew member, vest", BaseStaff), ["npc3"] = ("Crew member, vest", BaseStaff),
			["npc4"] = ("Crew member, coveralls", BaseStaff), ["npc5"] = ("Crew member, coveralls", BaseStaff),
			["npc6"] = ("Crew member, lab coat", BaseStaff), ["npc7"] = ("Crew member, lab coat", BaseStaff),
			["npc10"] = ("Crew member, jacket", BaseStaff), ["npc12"] = ("Crew member, hoodie", BaseStaff),
			["npc14"] = ("Crew member, fatigues", BaseStaff), ["npc15"] = ("Crew member, fatigues", BaseStaff),
			["npc18"] = ("Crew member, combat gear", BaseStaff), ["npc18_bkpk0_def"] = ("Crew member, combat gear and backpack", BaseStaff),
			["npc16"] = ("Masked soldier", "Story characters"),
			["mlt0"] = ("Masked officer", "Story characters"), ["mlt1"] = ("Officer", "Story characters"),
			["boy0"] = ("Boy", "Story characters"), ["nrs0"] = ("Nurse", "Story characters"), ["plc0"] = ("Police officer", "Story characters"),
			["eng0"] = ("Engineer", "Story characters"), ["mbs0"] = ("Seth", "Story characters"),
			["zmb4"] = ("Wanderer", "Wanderers"), ["zmb2"] = ("Bomber", "Wanderers"), ["zmb5"] = ("Dasher", "Wanderers"),
			["zmb1"] = ("Shell wanderer", "Wanderers"), ["zmb7"] = ("Armored wanderer", "Wanderers"), ["zmb7_main1_def"] = ("Armored gunner", "Wanderers"),
			["zmb10"] = ("Pack wanderer", "Wanderers"), ["zmb11"] = ("WCS wanderer", "Wanderers"), ["zmb12"] = ("XOF wanderer", "Wanderers"),
			["mbs2"] = ("Seth, infected", "Wanderers"), ["mbs3"] = ("Seth, infected (Mk II)", "Wanderers"),
			["isc0"] = ("Mimic", "Creatures"), ["isc2"] = ("Spider", "Creatures"), ["isc3"] = ("Siren camera", "Creatures"),
			["gec0"] = ("Gecko", "Creatures"),
			["bss0"] = ("Gluttony", "Bosses"), ["bss1"] = ("Aerial", "Bosses"), ["kij0"] = ("Lord of Dust", "Bosses"),
			["rex0"] = ("Metal Gear REX", "Machines"), ["ray0"] = ("Metal Gear RAY", "Machines"), ["shh0"] = ("Shagohod", "Machines"),
		};

		const string BaseStaff = "Base staff";

		/// <summary>
		/// Survive .parts left out: the player's base bodies (no mesh; the player is built from its parts instead, see
		/// <see cref="AddSurvivors"/>) and the emote mannequins (ssd_emotion.fpk, untextured).
		/// </summary>
		static readonly HashSet<string> SurviveLeftOut = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { "bsm0", "bsf0", "emm0", "emf0" };

		/// <summary>Survive .parts folders whose characters bring their own heads (the infected, creatures, machines): never given a table face.</summary>
		static readonly HashSet<string> SurviveCreatureFolders = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { "zmb", "boss", "insect", "kaiju", "mecha" };

		/// <summary>Survive's machines folder: only the four whole machines' .parts are characters (their weapons and cockpits have .parts of their own).</summary>
		const string SurviveMechaParts = "/Assets/ssd/parts/mecha/";
		static readonly string[] SurviveMachines = { "rex0_main", "ray0_main", "shh0_main", "gec0_main" };

		/// <summary>The folder a Survive .parts is in under /parts/chara/ ("npc", "zmb", "boss"), "mecha" under /parts/mecha/, lower case; "" otherwise.</summary>
		static string PartsFolder( string path )
		{
			if ( path.StartsWith( SurviveMechaParts, StringComparison.OrdinalIgnoreCase ) ) return "mecha";
			int at = path.IndexOf( "/parts/chara/", StringComparison.OrdinalIgnoreCase );
			if ( at < 0 ) return "";
			at += "/parts/chara/".Length;
			int end = path.IndexOf( '/', at );
			return end > at ? path.Substring( at, end - at ).ToLowerInvariant() : "";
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

		/// <summary>The main characters who are women (their bodies bring their own heads, so no table face says so).</summary>
		static readonly HashSet<string> MainWomen = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { "qui", "paz" };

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
		/// <paramref name="content"/> is the game's (null: The Phantom Pain's roots); Survive adds its own .parts under
		/// /Assets/ssd/, its face table and its player (<see cref="AddSurvivors"/>).
		/// </summary>
		public static CharacterCatalog Build( FileIndex index, PackageIndex packages, FoxDataNames names = null, TableDressing dressing = null, FoxContent content = null )
		{
			content ??= FoxContent.Tpp;
			var timer = Stopwatch.StartNew();
			var catalog = new CharacterCatalog();
			var resolver = new SoldierTables.Resolver( index, packages, content );
			var ids = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

			// The soldier tables
			SoldierTableSet tables = null;
			try
			{
				tables = SoldierTables.Read( index, catalog.Problems, content );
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
				.Where( f => f.Named && ( content.Under( f.Path, "/Assets/tpp/parts/chara/" ) || content.IsSurvive && IsSurviveMachine( f.Path ) ) && DescribesCharacter( f.Path ) )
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
				var recipe = catalog.FromParts( parts, tables, resolver, dressedBodies, seenModels, packages, dressing, content );
				if ( recipe != null && catalog.Add( recipe, ids ) )
				{
					catalog.FromPartsFiles++;
					if ( content.IsOwn( parts.Path ) && recipe.Group == "Wanderers" ) catalog.AddOutfits( recipe, packages, ids );
				}
			}

			// Survive's player: built from its parts, as the game does
			if ( content.IsSurvive ) catalog.AddSurvivors( resolver, dressing, ids );

			catalog.Milliseconds = timer.ElapsedMilliseconds;
			return catalog;
		}

		static bool IsSurviveMachine( string path ) =>
			path.StartsWith( SurviveMechaParts, StringComparison.OrdinalIgnoreCase ) && Array.Exists( SurviveMachines, m => SoldierTables.Stem( path ).StartsWith( m, StringComparison.OrdinalIgnoreCase ) );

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
			HashSet<string> seenModels, PackageIndex packages, TableDressing dressing, FoxContent content )
		{
			// Survive's own .parts folders also hold props a creature throws or leaves behind (rubble, crystals, a boss's
			// hand, the kaiju's shell pieces), which have no rig, and the player's bare base bodies
			bool survive = content.IsOwn( parts.Path );
			var main = parts.MainModel;
			string body = main?.ModelFile;
			if ( survive && ( parts.Rig == null || SurviveLeftOut.Contains( Prefix( body ) ) ) )
			{
				PartsNotPeople++;
				return null;
			}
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
			// Survive's creatures and machines aren't animals (their rigs aren't human either) and have their own heads
			bool creature = survive && SurviveCreatureFolders.Contains( PartsFolder( parts.Path ) );
			bool animal = !survive && ( AnimalCodes.Contains( code ) || ( parts.Rig != null && parts.Rig.IndexOf( "human", StringComparison.OrdinalIgnoreCase ) < 0 ) );
			bool humanRig = parts.Rig != null && parts.Rig.IndexOf( "human", StringComparison.OrdinalIgnoreCase ) >= 0;
			bool player = !animal && !survive && ( PlayerCodes.Contains( code ) || stem.IndexOf( "_ply", StringComparison.OrdinalIgnoreCase ) >= 0 );
			bool female = kind.Female || stem.EndsWith( "_f_v00", StringComparison.OrdinalIgnoreCase ) || stem.IndexOf( "_f_", StringComparison.OrdinalIgnoreCase ) >= 0
				// The female avatar body (avf0, which only Survive ships); Survive's women carry the woman's hit target
				// (npc1, 3, 5, 7, 15, the nurse)
				|| Prefix( body ).StartsWith( "avf", StringComparison.OrdinalIgnoreCase )
				|| survive && parts.References.Exists( r => r.Path != null && r.Path.EndsWith( "/NpcWomanTargetDefense.tgt", StringComparison.OrdinalIgnoreCase ) );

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
			else if ( !animal && !creature && humanRig && recipe.Models.Sum( m => resolver.HeadVertices( m ) ) < HeadVertexMinimum )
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
					if ( face != null && AddFace( recipe, face, resolver ) )
					{
						headNote = $"face {face.Id} from the soldier tables added (the model has no head)";
						recipe.Portrait = face.UiTexture;
					}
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
			if ( survive )
			{
				bool listed = SurvivePeople.TryGetValue( SoldierTables.Stem( body ), out var person ) || SurvivePeople.TryGetValue( Prefix( body ), out person )
					|| SurvivePeople.TryGetValue( Prefix( parts.Path ), out person );
				name = listed ? person.Title + ( person.Group == BaseStaff ? female ? ", female" : ", male" : "" ) : code.Length > 0 ? code : Prefix( body );
				group = listed ? person.Group : creature ? "Creatures" : "Other people";
			}
			recipe.Title = $"{name} ({stem})";
			recipe.Group = group;
			recipe.Female = female || MainWomen.Contains( code );
			recipe.Id = $"characters/{group.ToLowerInvariant().Replace( ' ', '_' )}/{stem.ToLowerInvariant()}";
			recipe.Source = parts.Path
				+ ( headNote != null ? "; " + headNote : "" )
				+ ( leftOut.Count > 0 ? "; left out: " + string.Join( ", ", leftOut ) : "" );
			return recipe;
		}

		/// <summary>
		/// The other outfits of a Survive Wanderer body: its numbered variations in its variation folder
		/// (/Assets/ssd/fova/chara/zmb/zmb4_main0_def_v01.fv2 ... _v37; the game picks one per Wanderer it spawns). Each
		/// swaps clothes by hiding and showing mesh groups as well as textures, which neither a material group nor one body
		/// group can carry, so each is a recipe of its own wearing that variation (the builder then skips the body's
		/// default, v00, which the .parts recipe wears). The damaged versions (_dmg_vNN) are left out.
		/// </summary>
		void AddOutfits( CharacterRecipe recipe, PackageIndex packages, HashSet<string> ids )
		{
			string body = recipe.Models[0];
			int scenes = body.IndexOf( "/Scenes/", StringComparison.OrdinalIgnoreCase );
			int chara = body.IndexOf( "/chara/", StringComparison.OrdinalIgnoreCase );
			if ( scenes < 0 || chara < 0 || scenes < chara ) return;
			string folder = body.Substring( 0, chara ) + "/fova" + body.Substring( chara, scenes - chara + 1 );
			string prefix = folder + SoldierTables.Stem( body ) + "_v";
			var outfits = new SortedDictionary<int, string>();
			foreach ( var file in packages.WithExtension( "fv2" ) )
			{
				if ( !file.Named || !file.Path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) || !file.Path.EndsWith( ".fv2", StringComparison.OrdinalIgnoreCase ) ) continue;
				string number = file.Path.Substring( prefix.Length, file.Path.Length - prefix.Length - ".fv2".Length );
				if ( int.TryParse( number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n ) && n > 0 && !outfits.ContainsKey( n ) )
					outfits.Add( n, file.Path );
			}
			string name = recipe.Title;
			int paren = name.LastIndexOf( " (", StringComparison.Ordinal );
			if ( paren > 0 ) name = name.Substring( 0, paren );
			foreach ( var outfit in outfits )
			{
				var copy = new CharacterRecipe { Rig = recipe.Rig, Group = recipe.Group, Female = recipe.Female, Portrait = recipe.Portrait };
				copy.Models.AddRange( recipe.Models );
				copy.Variations.AddRange( recipe.Variations );
				copy.Variations.Add( outfit.Value );
				string stem = SoldierTables.Stem( outfit.Value );
				copy.Title = $"{name}, outfit {outfit.Key} ({stem})";
				copy.Id = $"characters/{recipe.Group.ToLowerInvariant().Replace( ' ', '_' )}/{stem.ToLowerInvariant()}";
				copy.Source = recipe.Source + "; outfit " + outfit.Value;
				if ( Add( copy, ids ) ) FromOutfits++;
			}
		}

		// ---- Survive's player ----

		/// <summary>Survive's male and female base bodies (plparts_base_male/female.fpk): a skeleton with no mesh.</summary>
		static readonly string[] SurvivorBase = { "/Assets/ssd/chara/base/Scenes/bsm0_main0_def.fmdl", "/Assets/ssd/chara/base/Scenes/bsf0_main0_def.fmdl" };

		/// <summary>The player's own (infected) left arm, which the base packages load with the body.</summary>
		static readonly string[] SurvivorArm = { "/Assets/ssd/chara/arm/Scenes/arm90_main0_def.fmdl", "/Assets/ssd/chara/arm/Scenes/arf90_main0_def.fmdl" };

		/// <summary>The avatar editor's first face type and hair style for each sex (TppDefine.lua AVATAR_ASSET_LIST / _FEMALE in /Assets/ssd/script/lib).</summary>
		static readonly string[] SurvivorFace = { "/Assets/tpp/chara/avm/Scenes/avm0_type0_def.fmdl", "/Assets/ssd/chara/avm/Scenes/avf0_type0_def.fmdl" };
		static readonly string[] SurvivorHair = { "/Assets/tpp/chara/avm/Scenes/avm_hair_a0_v0_cov.fmdl", "/Assets/ssd/chara/avm/Scenes/avf_hair_a0_v0_cov.fmdl" };

		const string SurvivorRig = "/Assets/ssd/rig/frig/human_finger.frig";

		/// <summary>Highest outfit number looked for in the player's clothing slots.</summary>
		const int SurvivorOutfits = 60;

		/// <summary>
		/// Survive's player: a base body (<see cref="SurvivorBase"/>, a skeleton with no mesh) with the player's left arm,
		/// dressed in clothes from four slots, each a model its own package attaches (/Assets/ssd/pack/player/fova/
		/// body/bdm3_main0_v00.fpk holds bdm3_main0_def.fmdl and an .fv2 that binds it to the body's bones): body (bdm/bdf),
		/// legs (lgm/lgf), right arm (arm/arf) and head gear (hdm/hdf); plus the avatar editor's first face and hair, the
		/// hair coloured by its .fv2 when <paramref name="dressing"/> can read the avatar lists (<see cref="TableDressing.AvatarHair"/>).
		/// Each slot's default variation gives it its colours (bdm0_main0_skin0_c00.fv2 ...). Outfit n wears slot item n in
		/// every slot (the game's sets share their numbers); "Survivor" is outfit 0 without its gas mask and with hair.
		/// Hair is left off under head gear. Outfits missing any slot are skipped.
		/// </summary>
		void AddSurvivors( SoldierTables.Resolver resolver, TableDressing dressing, HashSet<string> ids )
		{
			for ( int sex = 0; sex < 2; sex++ )
			{
				string m = sex == 0 ? "m" : "f", sexName = sex == 0 ? "male" : "female";
				if ( !resolver.Exists( SurvivorBase[sex] ) || !resolver.Exists( SurvivorFace[sex] ) ) continue;
				string hairColour = dressing?.AvatarHair( sex == 1 );
				for ( int set = -1; set <= SurvivorOutfits; set++ )
				{
					int n = Math.Max( set, 0 );
					string Slot( string folder, string code ) => $"/Assets/ssd/chara/{folder}/Scenes/{code}{n}_main0_def.fmdl";
					var clothes = new List<string> { Slot( "body", "bd" + m ), Slot( "leg", "lg" + m ), Slot( "arm", "ar" + m ) };
					if ( set >= 0 ) clothes.Add( Slot( "head", "hd" + m ) );
					if ( !clothes.TrueForAll( resolver.Exists ) ) continue;

					var recipe = new CharacterRecipe { Rig = resolver.Exists( SurvivorRig ) ? SurvivorRig : null, Female = sex == 1 };
					recipe.Models.Add( SurvivorBase[sex] );
					if ( resolver.Exists( SurvivorArm[sex] ) ) recipe.Models.Add( SurvivorArm[sex] );
					recipe.Models.AddRange( clothes );
					recipe.Models.Add( SurvivorFace[sex] );
					bool hair = set < 0 && resolver.Exists( SurvivorHair[sex] );
					if ( hair ) recipe.Models.Add( SurvivorHair[sex] );
					if ( hair && hairColour != null ) recipe.Variations.Add( hairColour );
					recipe.Group = "Survivors";
					recipe.Title = set < 0 ? $"Survivor, {sexName}" : $"Survivor, {sexName}, outfit {n}";
					recipe.Id = set < 0 ? $"characters/survivors/survivor_{m}" : $"characters/survivors/survivor_{m}_outfit{n:00}";
					recipe.Source = $"{SurvivorBase[sex]} (plparts_base_{sexName}.fpk) dressed from /Assets/ssd/pack/player/fova/ slot item {n}; face and hair: the avatar editor's first (TppDefine.lua)";
					if ( Add( recipe, ids ) ) FromAvatar++;
				}
			}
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
		/// True for a Survive character The Phantom Pain also has: one whose body is a /Assets/tpp/ model (the animals, the
		/// TPP avatar bodies, Snake, Miller, the staff and soldier bodies Survive ships again). Survive's own people, creatures
		/// and player outfits have /Assets/ssd/ bodies. The female avatar body (avf0) is the exception: Survive keeps it under
		/// /Assets/tpp/ but The Phantom Pain never shipped it, so its mount doesn't list it.
		/// </summary>
		public static bool IsSharedWithTpp( CharacterRecipe recipe ) =>
			recipe != null && recipe.Models.Count > 0 && recipe.Models[0].StartsWith( FoxContent.TppRoot, StringComparison.OrdinalIgnoreCase )
			&& !Prefix( recipe.Models[0] ).StartsWith( "avf", StringComparison.OrdinalIgnoreCase );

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
		/// from), then per recipe an "R" line (id, title, group, rig, source, portrait, female 1 or 0) and its "M" (model), "V" (variation) and "C"
		/// (choice kind and option, <see cref="CharacterRecipe.Choices"/>) lines, tab separated.
		/// </summary>
		public byte[] Save( string stamp )
		{
			var text = new StringBuilder();
			text.Append( "FoxCharacterCatalog\t" ).Append( Version ).Append( '\t' ).Append( Clean( stamp ) ).Append( '\n' );
			foreach ( var recipe in Recipes )
			{
				text.Append( "R\t" ).Append( Clean( recipe.Id ) ).Append( '\t' ).Append( Clean( recipe.Title ) ).Append( '\t' ).Append( Clean( recipe.Group ) )
					.Append( '\t' ).Append( Clean( recipe.Rig ) ).Append( '\t' ).Append( Clean( recipe.Source ) )
					.Append( '\t' ).Append( Clean( recipe.Portrait ) ).Append( '\t' ).Append( recipe.Female ? '1' : '0' ).Append( '\n' );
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
					case "R" when fields.Length == 8:
						current = new CharacterRecipe
						{
							Id = fields[1], Title = Null( fields[2] ), Group = Null( fields[3] ), Rig = Null( fields[4] ), Source = Null( fields[5] ),
							Portrait = Null( fields[6] ), Female = fields[7] == "1",
						};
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
			return $"{Recipes.Count} characters ({FromTables} from the soldier tables, {FromPartsFiles} from .parts{( FromAvatar > 0 ? $", {FromAvatar} player outfits from parts" : "" )}{( FromOutfits > 0 ? $", {FromOutfits} Wanderer outfits" : "" )}; {HeadsAdded} heads added; "
				+ $"{PartsCovered} .parts already dressed by the tables, {PartsDuplicated} duplicates, {PartsSkipped} unusable{( PartsNotPeople > 0 ? $", {PartsNotPeople} props or base bodies" : "" )}): {string.Join( ", ", groups )}";
		}
	}
}
