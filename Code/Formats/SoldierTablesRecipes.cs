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
		/// per soldier) are left to the builder; see <see cref="SoldierFace.SkinTone"/>. Models a variation hangs at a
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

				var faces = PickFaces( tables, kind, 1 + ( kind.Group == "Soldiers" ? extraFaces : 0 ) );
				for ( int i = 0; i < Math.Max( 1, faces.Count ); i++ )
				{
					var face = i < faces.Count ? faces[i] : null;
					var recipe = Assemble( body, kind, found, face, resolver, problems );
					if ( recipe == null ) continue;
					string stem = body.Name ?? Stem( body.Variation );
					recipe.Id = $"characters/{Slug( kind.Group )}/{stem}" + ( i > 0 ? $"_face{face.Id}" : "" );
					if ( !ids.Add( recipe.Id ) ) recipe.Id += "_" + body.Id;
					recipe.Title = kind.Title + ( kind.Female ? ", female" : ", male" ) + ( i > 0 ? $" (face {face.Id})" : "" );
					recipe.Group = kind.Group;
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
			if ( face != null && kind.NeedsHead )
			{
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
				+ ( face != null && kind.NeedsHead ? $", face {face.Id}" : "" )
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
		/// that has the most of the mesh groups and materials the variation names.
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

		static readonly System.Text.RegularExpressions.Regex VersionSuffix = new System.Text.RegularExpressions.Regex( @"_v\d+$" );

		/// <summary>Faces for a body: from its region's face groups when it has one, else the first faces of its sex.</summary>
		internal static List<SoldierFace> PickFaces( SoldierTableSet tables, BodyKind kind, int count )
		{
			var picked = new List<SoldierFace>();
			if ( !kind.NeedsHead ) return picked;

			bool Usable( SoldierFace face ) => face != null && face.Female == kind.Female && face.FaceModel != null && face.FaceDeco != null
				&& !tables.FaceTypes.ContainsKey( face.Id ) && ( !kind.Female || face.Hair != null );

			void Take( IEnumerable<int> ids )
			{
				foreach ( var id in ids )
				{
					if ( picked.Count >= count ) return;
					if ( tables.Faces.TryGetValue( id, out var face ) && Usable( face ) && !picked.Contains( face ) ) picked.Add( face );
				}
			}

			if ( kind.Region == "afgh" )
				for ( int g = 0; g < 15 && picked.Count < count; g++ )
					if ( tables.FaceGroups.TryGetValue( $"AFGAN_GRP_{g:00}", out var group ) ) Take( group.Take( 1 + count / 15 ) );
			if ( kind.Region == "mafr" )
				for ( int g = 0; g < 30 && picked.Count < count; g++ )
					foreach ( var race in new[] { "B", "W" } )
						if ( tables.FaceGroups.TryGetValue( $"AFRICA_GRP{g:000}_{race}", out var group ) ) Take( group.Take( 1 ) );
			// Anyone else (and regions whose groups ran short, such as the women, who are in no group): the ordinary
			// faces in id order; in Africa those whose skin textures are the "cm_b..." set first
			var ordinary = tables.Faces.Values.Where( f => ( f.Kind >= 0 && f.Kind <= 3 ) || ( f.Female && f.Kind >= 32 && f.Kind <= 35 ) );
			if ( kind.Region == "mafr" ) Take( ordinary.Where( f => Stem( f.FaceDeco )?.StartsWith( "cm_b" ) == true ).Select( f => f.Id ) );
			Take( ordinary.Select( f => f.Id ) );
			Take( tables.Faces.Keys );
			return picked;
		}

		static string Slug( string group ) => group.ToLowerInvariant().Replace( ' ', '_' );
	}
}
