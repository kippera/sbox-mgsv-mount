using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>One row of the game's face table (faceDefinition in Soldier2FaceAndBodyData.lua).</summary>
	public sealed class SoldierFace
	{
		/// <summary>The face id the game's scripts and saves use, e.g. 0..303 for random faces, 550+ for balaclavas.</summary>
		public int Id;

		/// <summary>
		/// Column 2 (unnamed in the game). For the ordinary faces it is a race group: male 0..3, female 32..35 (32 plus
		/// the same group). The face textures each group uses agree: male 0 and 1 and female 32 use the "cm_w" skin
		/// set, male 2 and female 34 "cm_b", male 3 and female 35 "cm_y". TppEneFova's hostage setup asks the engine for
		/// race 0 in Afghanistan, Mother Base and Cyprus and race 2 in Africa. 16 and up are special faces (headgear,
		/// mission characters). Kept as stored.
		/// </summary>
		public int Kind;

		/// <summary>True for a female face (column 3: 0 male, 1 female).</summary>
		public bool Female;

		/// <summary>
		/// Column 4 (unnamed): 1 on the faces made for one mission's or quest's character (ids 600 and up, the ones
		/// TppEneFova names one at a time), 0 on the ordinary faces the game hands out at random. Unique faces are never
		/// given to generic people here.
		/// </summary>
		public bool Unique;

		/// <summary>The .fv2 that attaches the head model (faceFova), or null.</summary>
		public string FaceModel;

		/// <summary>The .fv2 that dresses the head with skin, eyebrows and beard textures (faceDecoFova), or null.</summary>
		public string FaceDeco;

		/// <summary>The .fv2 that attaches a hair model (hairFova), or null (most male faces have none).</summary>
		public string Hair;

		/// <summary>The .fv2 with the hair's colour (hairDecoFova), or null.</summary>
		public string HairDeco;

		/// <summary>
		/// Column 9 (unnamed). Ranges 0..4 like the five hand-skin options of the soldier body variations
		/// (svs0_hand0_def_c00..c04, lightest to darkest), but it doesn't follow the face's skin: every one of the 104
		/// "cm_b" (dark-skinned) male faces has 1 while light-skinned faces have 0, 1, 3 and 4. So its meaning is unknown
		/// and nothing here uses it. Kept as stored; -1 when unset.
		/// </summary>
		public int SkinTone = -1;

		/// <summary>The staff photo texture name ("ui_face_000"), or null.</summary>
		public string UiTexture;

		public override string ToString() => $"face {Id} ({( Female ? "female" : "male" )}, kind {Kind})";
	}

	/// <summary>One body (outfit) the game's soldier system knows: a TppEnemyBodyId and its body variation.</summary>
	public sealed class SoldierBody
	{
		/// <summary>The body id (TppEnemyBodyId value), e.g. 0 for svs0_rfl_v00_a.</summary>
		public int Id;

		/// <summary>The TppEnemyBodyId name, e.g. "svs0_rfl_v00_a", or null when the id has none.</summary>
		public string Name;

		/// <summary>The body variation (.fv2) that picks the outfit's parts and colours on the body model.</summary>
		public string Variation;

		/// <summary>The package the game loads with it (may be empty in the table).</summary>
		public string Package;

		/// <summary>Column 3 of bodyDefinition (1 only for the Soviet armour body); kept as stored.</summary>
		public int Flag;

		public override string ToString() => $"body {Id} {Name ?? Variation}";
	}

	/// <summary>The soldier face and body tables of one game, as its own scripts define them.</summary>
	public sealed class SoldierTableSet
	{
		/// <summary>The .fv2 lists by table name ("faceFova", "faceDecoFova", "hairFova", "hairDecoFova", "bodyFova"): (variation, package) pairs indexed from 0 as the game indexes them.</summary>
		public readonly Dictionary<string, List<(string Variation, string Package)>> Lists = new Dictionary<string, List<(string, string)>>( StringComparer.Ordinal );

		/// <summary>Faces by face id.</summary>
		public readonly SortedDictionary<int, SoldierFace> Faces = new SortedDictionary<int, SoldierFace>();

		/// <summary>Bodies by body id.</summary>
		public readonly SortedDictionary<int, SoldierBody> Bodies = new SortedDictionary<int, SoldierBody>();

		/// <summary>TppEnemyBodyId: names to body ids.</summary>
		public readonly Dictionary<string, int> BodyIds = new Dictionary<string, int>( StringComparer.Ordinal );

		/// <summary>TppEnemyFaceId: names to face ids (balaclavas and the like).</summary>
		public readonly Dictionary<string, int> FaceIds = new Dictionary<string, int>( StringComparer.Ordinal );

		/// <summary>TppEnemyFaceGroup: each face group (by its TppEnemyFaceGroupId name, e.g. "AFGAN_GRP_00") and its face ids.</summary>
		public readonly Dictionary<string, int[]> FaceGroups = new Dictionary<string, int[]>( StringComparer.Ordinal );

		/// <summary>Face ids the hats-and-balaclava table (modFaceFova) names, with its type name ("Balaclava").</summary>
		public readonly Dictionary<int, string> FaceTypes = new Dictionary<int, string>();

		/// <summary>Body ids the cap table (modBodyFova) names, with its type name and number ("CapType 1").</summary>
		public readonly Dictionary<int, string> BodyTypes = new Dictionary<int, string>();

		/// <summary>The list entry at an index, or null when the index is missing or invalid (EnemyFova.INVALID_FOVA_VALUE).</summary>
		public string Entry( string list, object index )
		{
			int? i = LuaData.Int( index );
			if ( i == null || !Lists.TryGetValue( list, out var entries ) || i < 0 || i >= entries.Count ) return null;
			var path = entries[i.Value].Variation;
			return string.IsNullOrEmpty( path ) ? null : path;
		}
	}

	/// <summary>
	/// Reads how The Phantom Pain dresses its generic people. The game picks a body (outfit) and a face for every
	/// soldier, hostage and Mother Base staff member from tables in its scripts:
	/// <list type="bullet">
	/// <item>Soldier2FaceAndBodyData.lua hands five .fv2 lists to the engine (TppSoldierFace.SetFovaFileTable): faceFova
	/// (each attaches a head model), faceDecoFova (head textures: skin, brows, beard), hairFova (each attaches a hair
	/// model), hairDecoFova (hair colour) and bodyFova (each picks an outfit's mesh groups and colours on the body model).
	/// It then defines faces (SetFaceFovaDefinitionTable: face id, gender, and an index into each of the four head
	/// lists) and bodies (SetBodyFovaDefinitionTable: body id and an index into bodyFova).</item>
	/// <item>TppEnemyBodyId.lua and TppEnemyFaceId.lua name the ids; TppEnemyFaceGroup.lua groups faces by region
	/// (Afghanistan, Africa black/white) for the random soldiers of each map.</item>
	/// </list>
	/// The body model itself is not in the tables: a mission sets it with a .parts file (e.g.
	/// svs0_main0_def_v00.parts, whose model is /Assets/tpp/chara/svs/Scenes/svs0_main0_def.fmdl) and the body
	/// variation is applied to it. <see cref="BuildRecipes"/> finds that model by matching the variation's mesh group and
	/// material names against the models of the variation's character folder.
	/// Ground Zeroes has none of these tables; its people are whole .parts models.
	/// </summary>
	public static partial class SoldierTables
	{
		public const string FaceAndBodyScript = "/Assets/tpp/level_asset/chara/enemy/Soldier2FaceAndBodyData.lua";
		public const string BodyIdScript = "/Assets/tpp/level_asset/chara/enemy/TppEnemyBodyId.lua";
		public const string FaceIdScript = "/Assets/tpp/level_asset/chara/enemy/TppEnemyFaceId.lua";
		public const string FaceGroupIdScript = "/Assets/tpp/level_asset/chara/enemy/TppEnemyFaceGroupId.lua";
		public const string FaceGroupScript = "/Assets/tpp/level_asset/chara/enemy/TppEnemyFaceGroup.lua";

		/// <summary>The five .fv2 list names of SetFovaFileTable.</summary>
		public static readonly string[] ListNames = { "faceFova", "faceDecoFova", "hairFova", "hairDecoFova", "bodyFova" };

		/// <summary>
		/// Metal Gear Survive's face table (SsdNpcFaceSystem): the same four head lists and face rows as
		/// <see cref="FaceAndBodyScript"/> (435 faces: 335 male, 100 female, every .fv2 shipped under
		/// /Assets/ssd/pack/fova/common_source/chara/cm_head/), an empty bodyFova list and a body id table
		/// (SetBodyIdInfoTable: npc0..18 are ids 0..18, the unique crew 100..104 and 110..112) that names no variations:
		/// Survive's people are whole .parts bodies that need a head. Survive also ships a copy of The Phantom Pain's
		/// Soldier2FaceAndBodyData.lua (under /Assets/tpp/ and /Assets/ssd/level_asset/), but none of its body variations,
		/// so that isn't read for Survive.
		/// </summary>
		public const string SurviveFaceScript = "/Assets/ssd/fova/common_source/chara/cm_head/face_id/SsdNpcFaceAndBodyData.lua";

		/// <summary>
		/// Reads the tables from the game's scripts in <paramref name="index"/>: Soldier2FaceAndBodyData.lua for The
		/// Phantom Pain, SsdNpcFaceAndBodyData.lua for Survive (<paramref name="content"/>; faces only, see
		/// <see cref="SurviveFaceScript"/>). Returns null when the game has neither (Ground Zeroes). Anything odd is added
		/// to <paramref name="problems"/>.
		/// </summary>
		public static SoldierTableSet Read( FileIndex index, List<string> problems, FoxContent content = null )
		{
			bool survive = content != null && content.IsSurvive;
			string script = survive ? SurviveFaceScript : FaceAndBodyScript;
			if ( !index.TryGet( script, out var mainLocation ) ) return null;
			var set = new SoldierTableSet();

			// The id scripts each return a table of names to numbers (The Phantom Pain only)
			if ( !survive )
			{
				foreach ( var pair in ModuleNumbers( index, BodyIdScript, problems ) ) set.BodyIds[pair.Key] = pair.Value;
				foreach ( var pair in ModuleNumbers( index, FaceIdScript, problems ) ) set.FaceIds[pair.Key] = pair.Value;
				ReadFaceGroups( index, set, problems );
			}

			LuaChunk chunk;
			try
			{
				chunk = LuaData.Run( mainLocation.Read() );
			}
			catch ( LuaDataException e )
			{
				problems.Add( $"{script}: {e.Message}" );
				return null;
			}

			foreach ( var call in chunk.Calls )
			{
				var table = call.Table;
				if ( table == null ) continue;
				switch ( call.Function )
				{
					case "TppSoldierFace.SetFovaFileTable":
					case "SsdNpcFaceSystem.SetFovaFileTable":
						foreach ( var name in ListNames )
						{
							var list = new List<(string, string)>();
							var source = ( table.Get( name ) as LuaTable )?.Get( "table" ) as LuaTable;
							if ( source == null ) { problems.Add( $"{script}: no {name} list" ); continue; }
							foreach ( var row in source.Array )
							{
								var entry = row as LuaTable;
								list.Add( (LuaData.String( entry?.Get( 1 ) ), LuaData.String( entry?.Get( 2 ) )) );
							}
							set.Lists[name] = list;
						}
						break;
					case "TppSoldierFace.SetFaceFovaDefinitionTable":
					case "SsdNpcFaceSystem.SetFaceIdInfoTable": // the same row layout
						ReadFaces( set, table.Get( "table" ) as LuaTable, problems );
						break;
					case "TppSoldierFace.SetBodyFovaDefinitionTable":
						ReadBodies( set, table.Get( "table" ) as LuaTable, problems );
						break;
					case "TppSoldierFace.ModFaceFovaDefinitionTable":
					case "TppSoldierFace.ModBodyFovaDefinitionTable":
						if ( table.Get( "table" ) is LuaTable rows )
							foreach ( var row in rows.Array )
							{
								if ( !( row is LuaTable r ) || LuaData.Int( r.Get( 1 ) ) is not int id ) continue;
								string text = LuaData.String( r.Get( 2 ) ) + " " + LuaData.ToText( r.Get( 3 ) );
								( call.Function.Contains( "Face" ) ? set.FaceTypes : set.BodyTypes )[id] = text;
							}
						break;
				}
			}
			if ( set.Lists.Count == 0 ) problems.Add( $"{script}: the script set no .fv2 lists" );
			return set;
		}

		static IEnumerable<KeyValuePair<string, int>> ModuleNumbers( FileIndex index, string path, List<string> problems )
		{
			var result = new List<KeyValuePair<string, int>>();
			if ( !index.TryGet( path, out var location ) ) { problems.Add( path + ": not found" ); return result; }
			try
			{
				var module = LuaData.Run( location.Read() ).Module;
				if ( module == null ) { problems.Add( path + ": returned no table" ); return result; }
				foreach ( var key in module.Keys )
					if ( key is string name && LuaData.Int( module.Get( key ) ) is int value ) result.Add( new KeyValuePair<string, int>( name, value ) );
			}
			catch ( LuaDataException e ) { problems.Add( $"{path}: {e.Message}" ); }
			return result;
		}

		/// <summary>TppEnemyFaceGroup.GetFaceGroupTable( n ) for every group id TppEnemyFaceGroupId names.</summary>
		static void ReadFaceGroups( FileIndex index, SoldierTableSet set, List<string> problems )
		{
			var groupIds = new List<KeyValuePair<string, int>>( ModuleNumbers( index, FaceGroupIdScript, problems ) );
			if ( !index.TryGet( FaceGroupScript, out var location ) ) { problems.Add( FaceGroupScript + ": not found" ); return; }
			try
			{
				var module = LuaData.Run( location.Read() ).Module;
				var function = module?.Get( "GetFaceGroupTable" );
				if ( !LuaData.IsFunction( function ) ) { problems.Add( FaceGroupScript + ": no GetFaceGroupTable" ); return; }
				foreach ( var pair in groupIds )
				{
					if ( pair.Key == "GroupCount" ) continue;
					var results = LuaData.Call( function, pair.Value );
					if ( results.Length == 0 || !( results[0] is LuaTable faces ) ) continue;
					var ids = new List<int>();
					foreach ( var value in faces.Array )
						if ( LuaData.Int( value ) is int id ) ids.Add( id );
					set.FaceGroups[pair.Key] = ids.ToArray();
				}
			}
			catch ( LuaDataException e ) { problems.Add( $"{FaceGroupScript}: {e.Message}" ); }
		}

		/// <summary>faceDefinition rows: {faceId, kind, gender, unique, faceFova, faceDecoFova, hairFova, hairDecoFova, skin, ?, ?, uiTexture, ...}.</summary>
		static void ReadFaces( SoldierTableSet set, LuaTable rows, List<string> problems )
		{
			if ( rows == null ) { problems.Add( "faceDefinition: missing" ); return; }
			foreach ( var item in rows.Array )
			{
				if ( !( item is LuaTable row ) || LuaData.Int( row.Get( 1 ) ) is not int id ) { problems.Add( "faceDefinition: a row without a face id" ); continue; }
				var face = new SoldierFace
				{
					Id = id,
					Kind = LuaData.Int( row.Get( 2 ) ) ?? -1,
					Female = LuaData.Int( row.Get( 3 ) ) == 1,
					Unique = LuaData.Int( row.Get( 4 ) ) == 1,
					FaceModel = set.Entry( "faceFova", row.Get( 5 ) ),
					FaceDeco = set.Entry( "faceDecoFova", row.Get( 6 ) ),
					Hair = set.Entry( "hairFova", row.Get( 7 ) ),
					HairDeco = set.Entry( "hairDecoFova", row.Get( 8 ) ),
					SkinTone = LuaData.Int( row.Get( 9 ) ) ?? -1,
					UiTexture = LuaData.String( row.Get( 12 ) ),
				};
				if ( face.UiTexture == "" ) face.UiTexture = null;
				set.Faces[id] = face;
			}
		}

		/// <summary>bodyDefinition rows: {bodyId, bodyFova index, flag}.</summary>
		static void ReadBodies( SoldierTableSet set, LuaTable rows, List<string> problems )
		{
			if ( rows == null ) { problems.Add( "bodyDefinition: missing" ); return; }
			var names = new Dictionary<int, string>();
			foreach ( var pair in set.BodyIds )
				if ( !names.ContainsKey( pair.Value ) ) names.Add( pair.Value, pair.Key );
			set.Lists.TryGetValue( "bodyFova", out var bodyFova );
			foreach ( var item in rows.Array )
			{
				if ( !( item is LuaTable row ) || LuaData.Int( row.Get( 1 ) ) is not int id || LuaData.Int( row.Get( 2 ) ) is not int fova )
				{
					problems.Add( "bodyDefinition: a row without a body id or bodyFova index" );
					continue;
				}
				if ( bodyFova == null || fova < 0 || fova >= bodyFova.Count )
				{
					problems.Add( $"bodyDefinition: body {id} points at bodyFova {fova}, outside the list" );
					continue;
				}
				set.Bodies[id] = new SoldierBody
				{
					Id = id,
					Name = names.TryGetValue( id, out var name ) ? name : null,
					Variation = bodyFova[fova].Variation,
					Package = string.IsNullOrEmpty( bodyFova[fova].Package ) ? null : bodyFova[fova].Package,
					Flag = LuaData.Int( row.Get( 3 ) ) ?? 0,
				};
			}
		}
	}
}
