using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	/// <summary>How a body's model was found, for messages and the probe.</summary>
	public sealed class SoldierBodyModel
	{
		public string Model;

		/// <summary>"name" (the TppEnemyBodyId name is the model's name), "match" (variation names found in the model) or null.</summary>
		public string Rule;

		/// <summary>How many of the variation's mesh group and material names the model has, and how many it names.</summary>
		public int Matched, Wanted;

		public SoldierParts Parts;
	}

	public static partial class SoldierTables
	{
		/// <summary>
		/// One spawnable person per body (outfit) in the game's tables, dressed with a default face and hair for its region
		/// and sex, plus <paramref name="extraFaces"/> more faces per soldier body. Bodies that share a model and variation
		/// are built once. Recipes whose files can't all be found are left out and named in <paramref name="problems"/>.
		/// Returns an empty list for a game without the tables (Ground Zeroes).
		/// <para>
		/// Each recipe lists the body model first, then the models the body, face and hair variations attach (heads, hair),
		/// so a builder doesn't need to read attachments from the variations itself; and the variations to apply in order:
		/// body, face (when it does more than attach), face textures, hair, hair colour. Variations that only attach a
		/// model are not listed. Choice blocks in the body variation (random cap, gear, camouflage, hand skin and eye colour
		/// per soldier) are left to the builder, except the hands' skin, which follows the face (<see cref="HandTone"/>). Models a variation hangs at a
		/// connection point instead of binding to bones (Huey's and Ocelot's gear) are left out and named in
		/// <see cref="CharacterRecipe.Source"/>.
		/// </para>
		/// </summary>
		public static List<CharacterRecipe> BuildRecipes( FileIndex index, PackageIndex packages, List<string> problems, int extraFaces = 0, SoldierTableSet tables = null, Resolver resolver = null )
		{
			var recipes = new List<CharacterRecipe>();
			tables ??= Read( index, problems );
			if ( tables == null ) return recipes;
			resolver ??= new Resolver( index, packages );

			var done = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			var ids = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var body in tables.Bodies.Values )
			{
				var kind = Describe( body );
				if ( !resolver.Exists( body.Variation ) ) continue; // a few table rows name variations the game doesn't ship
				var found = FindBodyModel( body, resolver );
				if ( found.Model == null )
				{
					problems.Add( $"body {body.Id} {body.Name ?? Stem( body.Variation )}: no body model found for {body.Variation}" );
					continue;
				}
				if ( !done.Add( found.Model + "|" + body.Variation ) ) continue;

				// A body that brings its own head (the child soldiers: TppEneFova gives them their own .parts and body
				// variations, and the variation picks one of the heads in the body model) gets no table face on top
				string stem = body.Name ?? Stem( body.Variation );
				if ( kind.NeedsHead && resolver.HeadVertices( found.Model, body.Variation ) >= OwnHeadMinimum ) kind.NeedsHead = false;
				var faces = PickFaces( tables, kind, 1 + ( kind.Group == "Soldiers" ? extraFaces : 0 ), stem );
				for ( int i = 0; i < Math.Max( 1, faces.Count ); i++ )
				{
					var face = i < faces.Count ? faces[i] : null;
					var recipe = Assemble( body, kind, found, face, resolver, problems );
					if ( recipe == null ) continue;
					recipe.Id = $"characters/{Slug( kind.Group )}/{stem}" + ( i > 0 ? $"_face{face.Id}" : "" );
					if ( !ids.Add( recipe.Id ) ) recipe.Id += "_" + body.Id;
					recipe.Title = kind.Title + ( kind.Female ? ", female" : ", male" ) + ( i > 0 ? $" (face {face.Id})" : "" );
					recipe.Group = kind.Group;
					recipe.Female = kind.Female;
					if ( face != null && kind.NeedsHead ) recipe.Portrait = face.UiTexture;
					recipes.Add( recipe );
				}
			}
			return recipes;
		}

		static CharacterRecipe Assemble( SoldierBody body, BodyKind kind, SoldierBodyModel found, SoldierFace face, Resolver resolver, List<string> problems )
		{
			var recipe = new CharacterRecipe { Rig = found.Parts?.Rigs.FirstOrDefault() };
			recipe.Models.Add( found.Model );
			var missing = new List<ulong>();
			var gear = new List<string>();

			const int HelmetKind = 201;
			void AddVariation( string path )
			{
				if ( path == null ) return;
				var variation = resolver.Variation( path );
				if ( variation == null ) { problems.Add( $"{Stem( body.Variation )}: variation {path} not found or unreadable" ); return; }
				foreach ( var model in resolver.Attachments( variation, missing ) )
					if ( !recipe.Models.Contains( model ) ) recipe.Models.Add( model );
				gear.AddRange( resolver.Attachments( variation, missing, connectPoints: true ) );
				if ( DoesMoreThanAttach( variation ) && !recipe.Variations.Contains( path ) ) recipe.Variations.Add( path );
			}

			AddVariation( body.Variation );
			// XOF (wss) and the child soldiers (chd) wear their helmet: their bodies store it shown, unlike everyone else's
			// equipment, which is off unless picked. Still a choice, so the headgear body group can take it off
			string bodyCode = recipe.Models.Count > 0 ? ( SoldierTables.CharaFolder( recipe.Models[0] ) ?? "" ) : "";
			if ( ( bodyCode.Equals( "wss", StringComparison.OrdinalIgnoreCase ) || bodyCode.Equals( "chd", StringComparison.OrdinalIgnoreCase ) )
				&& resolver.Variation( body.Variation ) is { } helmetData
				&& helmetData.Choices.Exists( c => c.Kind == HelmetKind && c.Options.Count > 0 ) )
				recipe.Choices[HelmetKind] = 0;
			if ( face != null && kind.NeedsHead )
			{
				int tone = HandTone( face );
				var bodyData = resolver.Variation( body.Variation );
				if ( tone >= 0 && bodyData != null && bodyData.Choices.Exists( c => c.Kind == FovaOutfit.Skin && c.Options.Count > tone ) )
					recipe.Choices[FovaOutfit.Skin] = tone;
				AddVariation( face.FaceModel );
				AddVariation( face.FaceDeco );
				AddVariation( face.Hair );
				AddVariation( face.HairDeco );
			}
			foreach ( var hash in missing ) problems.Add( $"{Stem( body.Variation )}: an attached model (hash {hash:x16}) isn't in any package" );

			foreach ( var model in recipe.Models )
				if ( !resolver.Exists( model ) ) { problems.Add( $"{Stem( body.Variation )}: model {model} not found" ); return null; }

			recipe.Source = $"bodyFova {body.Variation} (body {body.Id}{( body.Name != null ? " " + body.Name : "" )}), model by {found.Rule}"
				+ ( found.Parts != null ? $" ({found.Parts.Path})" : "" )
				+ ( face != null && kind.NeedsHead ? $", face {face.Id}" : !kind.NeedsHead ? ", own head" : "" )
				+ ( gear.Count > 0 ? $"; left out, hung at connection points: {string.Join( ", ", gear )}" : "" );
			return recipe;
		}

		internal static bool DoesMoreThanAttach( FormVariationFile variation )
		{
			var fixedPart = variation.Fixed;
			return fixedPart.HideMeshGroups.Count > 0 || fixedPart.ShowMeshGroups.Count > 0 || fixedPart.Textures.Count > 0 || variation.Choices.Count > 0;
		}

		/// <summary>
		/// The body model a body variation dresses. The game names it in the mission's .parts, not in the tables, so:
		/// first a model named like the body id ("dla0_plym0_def"; for the "dds4/dds5" suits, the same name under the
		/// variation's own folder code, "sna4_enem0_def"), then the model in the variation's character folder or package
		/// that has the most of the mesh groups and materials the variation names, one that already wears a skin the variation
		/// puts on before any other.
		/// </summary>
		public static SoldierBodyModel FindBodyModel( SoldierBody body, Resolver resolver )
		{
			var result = new SoldierBodyModel();
			var variation = resolver.Variation( body.Variation );
			string code = CharaFolder( body.Variation );
			var wanted = new HashSet<uint>();
			var attached = new HashSet<string>( resolver.Attachments( variation ), StringComparer.OrdinalIgnoreCase );
			if ( variation != null )
				foreach ( var change in variation.AllChanges )
				{
					wanted.UnionWith( change.HideMeshGroups );
					wanted.UnionWith( change.ShowMeshGroups );
					foreach ( var swap in change.Textures ) wanted.Add( swap.Material );
				}
			result.Wanted = wanted.Count;

			int Score( string model )
			{
				var info = resolver.Model( model );
				if ( info.Error != null ) return -1;
				int score = 0;
				foreach ( var name in wanted ) if ( info.Names.Contains( name ) ) score++;
				return score;
			}

			// By name
			if ( body.Name != null )
			{
				var candidates = new List<string> { body.Name };
				int underscore = body.Name.IndexOf( '_' );
				if ( code != null && underscore > 3 ) candidates.Add( code + body.Name.Substring( 3 ) );
				foreach ( var name in candidates )
				{
					string folder = CharaFolder( "/Assets/tpp/chara/" + name.Substring( 0, Math.Min( 3, name.Length ) ) + "/" );
					foreach ( var model in resolver.ModelsInFolder( folder ).Concat( resolver.ModelsInFolder( code ) ) )
					{
						if ( !string.Equals( Stem( model ), name, StringComparison.OrdinalIgnoreCase ) ) continue;
						result.Model = model;
						result.Rule = "name";
						result.Matched = Score( model );
						result.Parts = resolver.PartsFor( model );
						return result;
					}
				}
			}

			// By the names the variation changes, in its own folder and the folders of the textures it swaps in. A model
			// named like the variation ("ddr1_...") wins over a slightly better match of another ("ddr0_..."), which
			// shares most material names.
			var pool = new List<string>( resolver.ModelsInFolder( code ) );
			foreach ( var folder in resolver.TextureFolders( variation ) )
				if ( folder != code ) pool.AddRange( resolver.ModelsInFolder( folder ) );
			string stem = Stem( body.Variation );
			string prefix = stem.IndexOf( '_' ) > 0 ? stem.Substring( 0, stem.IndexOf( '_' ) + 1 ) : stem;
			int best = 0, bestMeshes = 0, bestOwn = 0;
			string bestModel = null, ownModel = null;
			foreach ( var model in pool )
			{
				if ( attached.Contains( model ) ) continue;
				int score = Score( model );
				int meshes = resolver.Model( model ).MeshCount;
				if ( score > best || ( score == best && score > 0 && meshes > bestMeshes ) )
				{
					best = score;
					bestMeshes = meshes;
					bestModel = model;
				}
				if ( score > bestOwn && Stem( model ).StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
				{
					bestOwn = score;
					ownModel = model;
				}
			}
			if ( ownModel != null && bestOwn * 4 >= best * 3 ) { bestModel = ownModel; best = bestOwn; }
			// Two bodies of much the same names (the swimsuits' man and woman: "dlg1_main0_def" and "dlg0_main0_def_f", whose
			// women's variations are called "dlg1_enem0_f_v00"): the one that already wears a skin the variation puts on,
			// as that skin is unwrapped for it and no other
			var skins = new HashSet<ulong>();
			if ( variation != null )
				foreach ( var change in variation.AllChanges )
					foreach ( var swap in change.Textures ) if ( swap.Role == BaseRole && swap.TextureHash != 0 ) skins.Add( swap.TextureHash );
			int Worn( string model ) => skins.Count( resolver.Model( model ).Textures.Contains );
			if ( bestModel != null && skins.Count > 0 )
			{
				int worn = Worn( bestModel );
				foreach ( var model in pool )
				{
					if ( attached.Contains( model ) || Score( model ) is var score && score * 4 < best * 3 || Worn( model ) <= worn ) continue;
					// Not the loose pieces of one ("wsp0_gore0_dmg" wears the wounded Skull Face's skin)
					if ( Stem( model ).IndexOf( "_gore", StringComparison.OrdinalIgnoreCase ) >= 0 ) continue;
					worn = Worn( model );
					bestModel = model;
					best = score;
				}
			}
			if ( bestModel != null )
			{
				result.Model = bestModel;
				result.Rule = "match";
				result.Matched = best;
				result.Parts = resolver.PartsFor( bestModel );
				return result;
			}

			// A variation that names nothing (Ocelot's and Huey's only attach gear, or are empty): the folder's model
			// named after it, "oce0_main0_v00" -> "oce0_main0_def"
			string plain = VersionSuffix.Replace( stem, "" ) + "_def";
			foreach ( var model in resolver.ModelsInFolder( code ) )
			{
				if ( !string.Equals( Stem( model ), plain, StringComparison.OrdinalIgnoreCase ) ) continue;
				result.Model = model;
				result.Rule = "variation name";
				result.Parts = resolver.PartsFor( model );
				break;
			}
			return result;
		}

		static readonly uint BaseRole = (uint)FmdlNames.Hash( "Base_Tex_SRGB" );

		static readonly System.Text.RegularExpressions.Regex VersionSuffix = new System.Text.RegularExpressions.Regex( @"_v\d+$" );

		/// <summary>A body with at least this many vertices on its head bones (after its variation) has a head of its own and gets no table face.</summary>
		public const int OwnHeadMinimum = 200;

		/// <summary>
		/// Faces for a body: <paramref name="count"/> different faces from <see cref="FacePool"/>. The first is picked by a
		/// stable hash of <paramref name="key"/> (the recipe's name), so people of the same kind get different faces and the
		/// list comes out the same on every run; further faces are spread evenly through the pool after it. Without a key,
		/// the pool's first faces. Empty for a body that needs no head.
		/// </summary>
		internal static List<SoldierFace> PickFaces( SoldierTableSet tables, BodyKind kind, int count, string key = null )
		{
			var picked = new List<SoldierFace>();
			if ( !kind.NeedsHead || count <= 0 ) return picked;
			var pool = FacePool( tables, kind );
			if ( pool.Count == 0 ) return picked;
			int start = key == null ? 0 : (int)( StableHash( key ) % (uint)pool.Count );
			int step = key == null ? 1 : Math.Max( 1, pool.Count / count );
			for ( int i = 0; i < count && picked.Count < pool.Count; i++ )
			{
				var face = pool[( start + i * step ) % pool.Count];
				if ( !picked.Contains( face ) ) picked.Add( face );
			}
			return picked;
		}

		/// <summary>
		/// Every face a body of this kind may wear, in a fixed order, following the game's own rules where it has them:
		/// <list type="bullet">
		/// <item>Never a face the game keeps for one character (<see cref="SoldierFace.Unique"/>), a headgear face (the
		/// balaclava table and kinds 16 and up), a face of the other sex, or a woman's face without hair.</item>
		/// <item>Soldiers: their map's face groups (TppEnemyFaceGroup: AFGAN_GRP_00..14 for the Soviets, the
		/// AFRICA_GRPnnn_B/W pairs for the PF), as TppEneFova hands them to each map's soldiers.</item>
		/// <item>XOF: faces 0 to 5, the pool TppEneFova sets for Cyprus, the only map with XOF soldiers.</item>
		/// <item>Prisoners: the race TppEneFova's hostage setup asks for by default, 0 in Afghanistan and 2 in Africa
		/// (<see cref="SoldierFace.Kind"/>); prisoners in Diamond Dogs fatigues, the infected and the Cyprus hospital's
		/// people get race 0 like the Mother Base and Cyprus hostages.</item>
		/// <item>Everyone else (Mother Base staff, who are recruited from every map): every ordinary face of their sex.</item>
		/// </list>
		/// A rule that leaves nothing falls back to every ordinary face of the sex, then any usable face.
		/// </summary>
		public static List<SoldierFace> FacePool( SoldierTableSet tables, BodyKind kind )
		{
			var pool = new List<SoldierFace>();
			var seen = new HashSet<int>();
			bool Usable( SoldierFace face ) => face != null && face.Female == kind.Female && !face.Unique && face.FaceModel != null && face.FaceDeco != null
				&& !tables.FaceTypes.ContainsKey( face.Id ) && ( !kind.Female || face.Hair != null );
			void Take( IEnumerable<int> ids )
			{
				foreach ( var id in ids )
					if ( tables.Faces.TryGetValue( id, out var face ) && Usable( face ) && seen.Add( id ) ) pool.Add( face );
			}
			var ordinary = tables.Faces.Values.Where( IsOrdinary ).ToList();

			if ( kind.Group == "Soldiers" && kind.Region == "afgh" )
				for ( int g = 0; g < 15; g++ )
					if ( tables.FaceGroups.TryGetValue( $"AFGAN_GRP_{g:00}", out var group ) ) Take( group );
			if ( kind.Group == "Soldiers" && kind.Region == "mafr" )
				for ( int g = 0; g < 30; g++ )
					foreach ( var race in new[] { "B", "W" } )
						if ( tables.FaceGroups.TryGetValue( $"AFRICA_GRP{g:000}_{race}", out var group ) ) Take( group );
			if ( kind.Group == "Soldiers" && kind.Region == null && kind.Title?.StartsWith( "XOF", StringComparison.Ordinal ) == true )
				Take( Enumerable.Range( 0, 6 ) );
			if ( kind.Group == "Prisoners" || kind.Group == "Civilians" )
			{
				int race = kind.Region == "mafr" ? 2 : 0;
				Take( ordinary.Where( f => Race( f ) == race ).Select( f => f.Id ) );
			}
			if ( pool.Count == 0 ) Take( ordinary.Select( f => f.Id ) );
			if ( pool.Count == 0 ) Take( tables.Faces.Keys );
			return pool;
		}

		/// <summary>An ordinary face: one of the race groups the game hands out at random (male kinds 0..3, female 32..35), not a unique one.</summary>
		public static bool IsOrdinary( SoldierFace face ) => !face.Unique && ( face.Female ? face.Kind >= 32 && face.Kind <= 35 : face.Kind >= 0 && face.Kind <= 3 );

		/// <summary>
		/// The body variation's hand skin option (choice kind 100: svs0_hand0_def_c00..c04, lightest to darkest) that matches
		/// a face, from its race group's skin set: "cm_w" faces (groups 0 and 1) c01, "cm_y" (3) c02, "cm_b" (2) c04; -1 for a
		/// special face (left at the first option). Picked by average colour: across the face's skin area cm_w faces measure
		/// about (140..156, 102..117, 87..102) in RGB, cm_y (141..160, 105..126, 85..104) and cm_b (94..110, 71..82, 59..67);
		/// the hands c00 (177, 134, 113), c01 (159, 119, 94), c02 (158, 114, 94), c03 (121, 91, 75), c04 (101, 79, 67). The
		/// table's own column 9 doesn't follow the face (<see cref="SoldierFace.SkinTone"/>), and the game picks the hands at
		/// random, so the first option put the lightest hands on every face before.
		/// </summary>
		public static int HandTone( SoldierFace face )
		{
			switch ( Race( face ) )
			{
				case 0:
				case 1: return 1;
				case 3: return 2;
				case 2: return 4;
			}
			return -1;
		}

		/// <summary>A face's race group, 0..3 for men and women alike (see <see cref="SoldierFace.Kind"/>); -1 for special faces.</summary>
		public static int Race( SoldierFace face ) => IsOrdinary( face ) ? ( face.Female ? face.Kind - 32 : face.Kind ) : -1;

		/// <summary>FNV-1a of the lower-cased text: the same on every run and platform (string.GetHashCode isn't).</summary>
		static uint StableHash( string text )
		{
			uint hash = 2166136261;
			foreach ( char c in text.ToLowerInvariant() )
			{
				hash ^= c;
				hash *= 16777619;
			}
			// Mix the low bits, which the modulo uses, with the high ones
			hash ^= hash >> 15;
			hash *= 0x2c1b3c6d;
			hash ^= hash >> 12;
			return hash;
		}

		static string Slug( string group ) => group.ToLowerInvariant().Replace( ' ', '_' );
	}
}
