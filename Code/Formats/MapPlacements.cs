using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>One model standing in a level, in s&amp;box space (inches, Z up).</summary>
	public class MapPlacement
	{
		/// <summary>The .fmdl and, when it has collision of its own, the .geom, both in the model's space.</summary>
		public string Model, Geom;

		public Vector3 Position;
		public Quaternion Rotation = Quaternion.Identity;
		public Vector3 Scale = Vector3.One;

		/// <summary>Background far outside the play area: drawn, but neither solid nor casting shadows.</summary>
		public bool Distant;

		/// <summary>Part of the level, but beyond where anyone fights: no paths are made there.</summary>
		public bool Remote;

		/// <summary>A lamp that is burning: by night all but a few, by day only those indoors.</summary>
		public bool Lit;

		/// <summary>For what grows, and stones strewn about: how it moves and how far off it is drawn; else null.</summary>
		public MapSway Sway;

		/// <summary>Water (a TppPrimRiverModel's): metres of depth over which its edge comes in; 0 for anything else.</summary>
		public float Water;

		/// <summary>The class it was placed by ("StaticModel", "StaticModelArray", ...).</summary>
		public string Class;

		/// <summary>A point of the model (s&amp;box units) in the level.</summary>
		public Vector3 ToWorld( Vector3 point ) => Vector3.Transform( point * Scale, Rotation ) + Position;
	}

	/// <summary>Something light that only lies about to be knocked over: a road cone, a sign.</summary>
	public sealed class MapLoose : MapPlacement { }

	/// <summary>One of a location's ground materials.</summary>
	public sealed class MapGroundMaterial
	{
		/// <summary>The material's name, e.g. "cm_gntn_tr_soil004"; its textures are "name_bsm.ftex" and so on.</summary>
		public string Name;

		/// <summary>The surface it feels and sounds like ("MTR_SOIL_A"), or null.</summary>
		public string Surface;
	}

	/// <summary>A tile of ground: its .htre and the Fox X, Z of its lowest corner.</summary>
	public struct MapTerrainTile
	{
		public string File;
		public Vector2 Origin;
	}

	/// <summary>
	/// What a level's DataSets (.fox2) place: static models, lamps and cloths, things that break, the ground's tiles and materials, the sea.
	/// <para>
	/// A StaticModel stands at its transform (scale, then turn, then move), inside its parent's when it has one. A
	/// StaticModelArray holds many copies as matrices already in world space. Lamps (TppBreakableStreetLampModel) and
	/// tents and tarps (TppSkeletalModel) name a .parts file, whose ModelDescription is the model.
	/// </para>
	/// </summary>
	public sealed class MapPlacements
	{
		/// <summary>"flags" bits: drawn from the start (cleared on states a script switches to), and moving with its parent.</summary>
		const uint Visible = 1, InheritTransform = 4;

		public readonly List<MapPlacement> Models = new List<MapPlacement>();

		/// <summary>The things that break, open or are switched, in an order every player's game gives alike.</summary>
		public readonly List<MapFixture> Fixtures = new List<MapFixture>();

		/// <summary>What lies about to be knocked over. Not among <see cref="Everything"/>.</summary>
		public readonly List<MapLoose> Loose = new List<MapLoose>();

		/// <summary>Signs' writing, dirt, puddles and markings, and the roads over the ground.</summary>
		public readonly List<MapDecal> Decals = new List<MapDecal>();
		public readonly List<MapRoad> Roads = new List<MapRoad>();

		/// <summary>Decals on nothing the level has, or whose look isn't known.</summary>
		public int LostDecals;

		/// <summary>The files (.geom) of the level's invisible walls, in world space.</summary>
		public readonly List<(string File, Matrix4x4? Root)> Walls = new List<(string, Matrix4x4?)>();

		/// <summary><see cref="Models"/> and <see cref="Fixtures"/>.</summary>
		public IEnumerable<MapPlacement> Everything
		{
			get
			{
				foreach ( var model in Models ) yield return model;
				foreach ( var fixture in Fixtures ) yield return fixture;
			}
		}

		/// <summary>
		/// The lights placed one by one. Nearly all of a level's are in its light list instead (<see cref="LightArrayFile"/>),
		/// which <see cref="MapCatalog.Read"/> adds for a level at night.
		/// </summary>
		public readonly List<MapLight> Lights = new List<MapLight>();

		/// <summary>The soldiers a mission starts with, and its lists of routes in use by name (<see cref="MapRouting"/>).</summary>
		public readonly List<MapSoldier> Soldiers = new List<MapSoldier>();
		public readonly List<MapAnimals> Animals = new List<MapAnimals>();
		public readonly Dictionary<string, List<string>> RouteSets = new Dictionary<string, List<string>>();

		/// <summary>The vehicles and manned guns the mission starts with. A gun is among <see cref="Fixtures"/> too.</summary>
		public readonly List<MapVehicle> Vehicles = new List<MapVehicle>();

		public readonly List<MapTerrainTile> Terrain = new List<MapTerrainTile>();

		/// <summary>The ground materials by the index terrain files use; null where a slot is unused.</summary>
		public MapGroundMaterial[] GroundMaterials = Array.Empty<MapGroundMaterial>();

		/// <summary>The coarse ground of the whole location (.tre2), and the picture of it seen from above; null when unnamed.</summary>
		public string WorldTerrain, WorldTexture;

		/// <summary>The same picture of an open world in squares, row by row, and how many there are in a row; empty when it is one.</summary>
		public List<string> WorldTiles = new List<string>();
		public int WorldTileColumns;

		/// <summary>Metres over which a ground texture repeats.</summary>
		public float GroundRepeat = 4;

		/// <summary>The sea's height in metres, or null.</summary>
		public float? SeaLevel;

		/// <summary>The colours, normals and speculars of all ground materials as sheets of 4 x 4, by number; null where each has its own.</summary>
		public string[] GroundSheets;

		/// <summary>Models hidden until a script shows them, and models whose file couldn't be named.</summary>
		public int Hidden, Unnamed;

		public readonly List<string> Problems = new List<string>();

		readonly Dictionary<string, MapFixtureKind> parts = new Dictionary<string, MapFixtureKind>( StringComparer.OrdinalIgnoreCase );
		// Decals name what they are on and what they look like by file and name, often before that has been read
		readonly Dictionary<string, MapDecalLook> looks = new Dictionary<string, MapDecalLook>();
		readonly Dictionary<string, MapPlacement> named = new Dictionary<string, MapPlacement>();
		/// <summary>Things named by a name for a file ("id_x|thing"), and what surface a ground material is.</summary>
		readonly Dictionary<string, string> identified = new Dictionary<string, string>(), groundSurfaces = new Dictionary<string, string>();
		readonly HashSet<string> grounds = new HashSet<string>();
		readonly List<(MapDecal Decal, string Look, List<string> On)> waiting = new List<(MapDecal, string, List<string>)>();
		readonly List<(MapRoad Road, string Look)> waitingRoads = new List<(MapRoad, string)>();

		readonly Func<string, FoxDataSet> open;

		readonly Func<string, ReadOnlyMemory<byte>?> read;
		readonly bool night;

		/// <summary>What the whole of an open world has, for a block of it; else null.</summary>
		readonly MapPlacements common;

		/// <summary>For a block of an open world: only what grows and is seen from near (true), or everything but that (false).</summary>
		public bool? OnlyNear;

		/// <summary>The kinds of plants of an open world, whose blocks say where they grow.</summary>
		Brushes brushes;

		sealed class Brushes
		{
			public FoxDataEntity[] Kinds;
			public MapSway[] Sways;
			public List<(string Model, Matrix4x4 Place)>[] Together;
		}

		/// <param name="read">Any file by path; null when there is none.</param>
		/// <param name="open">Reads a DataSet (.parts) by path; null when there is none.</param>
		/// <param name="night">Whether the lamps that only burn at night do.</param>
		/// <param name="common">For a block of an open world: what the world has.</param>
		public MapPlacements( Func<string, FoxDataSet> open, Func<string, ReadOnlyMemory<byte>?> read, bool night, MapPlacements common = null )
		{
			this.common = common;
			this.open = open;
			this.read = read;
			this.night = night;
		}

		readonly Dictionary<string, FoxDataEntity> unseen = new Dictionary<string, FoxDataEntity>();
		readonly List<(string Model, float Blend)> waters = new List<(string, float)>();

		/// <summary>Once all is added: puts the water where its models are, which may be listed in another file.</summary>
		public void AddWater()
		{
			foreach ( var (key, blend) in waters )
			{
				if ( named.TryGetValue( key, out var seen ) )
				{
					seen.Water = blend;
					continue;
				}
				if ( !unseen.TryGetValue( key, out var entity ) ) continue;
				var water = new MapPlacement { Model = entity.GetString( "modelFile" ), Water = blend };
				if ( !Locate( water, World( entity ), entity ) ) continue;
				Models.Add( water );
				Hidden--;
			}
			waters.Clear();
			unseen.Clear();
		}

		/// <summary>Adds everything one .fox2 places.</summary>
		/// <param name="withLights">False when the lights are listed in a file of their own.</param>
		public void Add( string path, FoxDataSet set, bool withLights = true )
		{
			bool distant = path.IndexOf( "distant_view", StringComparison.OrdinalIgnoreCase ) >= 0;
			Animals.AddRange( MapAnimals.Read( set ) );
			foreach ( var entity in set.OfClass( "GeoxTextureMaterialRegister" ) )
				if ( entity.GetValue<FoxDataEntityLink>( "materialLink" )?.NameInArchive?.Text is { } link && entity.GetString( "collisionMaterialName" ) is { } surface ) groundSurfaces[link] = surface;
			foreach ( var entity in set.OfClass( "DataIdentifier" ) )
				if ( entity.GetString( "identifier" ) is { } id && entity.Get( "links" ) is { Keys: { } keys } links )
					for ( int i = 0; i < links.Count && i < keys.Length; i++ ) if ( LinkKey( links.Values[i] ) is { } key ) identified[$"{id}|{keys[i]}"] = key;

			foreach ( var entity in set.Entities )
			{
				switch ( entity.ClassName )
				{
					case "StaticModel":
						if ( IsHidden( entity ) ) unseen.TryAdd( $"{path}|{entity.Name}", entity );
						if ( IsVisible( entity ) && Place( entity.GetString( "modelFile" ), entity.GetString( "geomFile" ), World( entity ), entity, distant ) is { } single ) named.TryAdd( $"{path}|{entity.Name}", single );
						break;

					case "TppPrimRiverModel":
						// Draws models of its own, which are hidden for that
						if ( !entity.GetValue( "visibility", true ) || entity.Get( "staticModels" ) is not { } pools ) break;
						foreach ( var pool in pools.Values ) if ( LinkKey( pool, path, set ) is { } water ) waters.Add( (water, MathF.Max( entity.GetValue( "depthBlendLength", 0.2f ), 0.02f )) );
						break;

					case "StaticModelArray":
						var copies = AddArray( entity, distant );
						foreach ( var target in set.OfClass( "StaticModelArrayLinkTarget" ) )
							if ( target.GetEntity( "staticModelArray" ) == entity && target.GetValue( "arrayIndex", 0u ) is var number && number < copies.Count && copies[(int)number] is { } copy ) named.TryAdd( $"{path}|{target.Name}", copy );
						break;

					case "Material":
						if ( entity.Name != null )
							looks.TryAdd( entity.Name, new MapDecalLook { Name = entity.Name, Color = entity.GetString( "diffuseTexture" ), Normal = entity.GetString( "normalTexture" ), Specular = entity.GetString( "srmTexture" ) } );
						break;

					case "DecalArray":
						AddDecals( path, entity );
						break;

					case "GeoxGeomSetLoader":
						if ( entity.GetString( "geomSetFile" ) is { } geoms ) Walls.Add( (geoms, set.Root) );
						break;

					case "GeoxCollisionPrimitivePack":
						// Named by the drive it was built on: "Z:/tpp/release/..."
						if ( entity.GetString( "geomFile" ) is { } wall ) Walls.Add( (wall.Substring( wall.IndexOf( ':' ) + 1 ), set.Root) );
						break;

					case "TerrainDecalPack":
						AddRoads( path, entity );
						break;

					case "TppSkeletalModel":
						if ( entity.GetString( "partsFile" ) is { } file && IsVisible( entity ) )
						{
							var kind = Parts( file );
							Place( kind.Model, kind.Geom, World( entity ), entity, distant );
						}
						break;

					case "TppBreakableStreetLampModel":
						if ( entity.GetString( "partsFile" ) is { } lamp && IsVisible( entity ) ) AddLamp( entity, Parts( lamp ) );
						break;

					case "ChCharacterLocatorData":
						if ( entity.GetEntity( "params" ) is { } settings && entity.GetValue( "enable", true ) ) AddLocator( entity, settings );
						break;

					case "ObjectBrushBlock":
						if ( entity.GetString( "obrbFile" ) is { } square && common?.brushes is { } kinds )
						{
							if ( read( square ) is { } plants ) Plant( kinds, ObjectBrushFile.Read( plants.Span, (OpenWorld.Side, OpenWorld.Side, OpenWorld.Cell) ) );
							else Problems.Add( $"{square} not found" );
						}
						break;

					case "ObjectBrush":
						AddBrush( entity );
						break;

					case "TppBinaryLocatedGimmickData":
					case "TppSharedGimmickData":
					case "TppPermanentGimmickData":
						AddLocated( entity );
						break;

					case "TppRouteSet":
						if ( entity.Name != null ) RouteSets[entity.Name] = entity.GetStrings( "routeIds" );
						break;

					case "TerrainRender":
						grounds.Add( $"{path}|{entity.Name}" );
						AddGround( entity );
						break;

					case "TerrainBlock":
						var centre = entity.GetValue<Vector3>( "pos" );
						if ( entity.GetString( "filePtr" ) is { } tile ) Terrain.Add( new MapTerrainTile { File = tile, Origin = new Vector2( centre.X, centre.Z ) - new Vector2( TerrainFile.TileSize / 2 ) } );
						break;

					case "SpotLight":
						if ( withLights ) AddLight( entity );
						break;

					case "TppOcean":
						SeaLevel = entity.GetValue( "baseHeight", 0f );
						break;
				}
			}
		}

		/// <summary>What a link of an entity's leads to: the thing itself where the file holds it, else what the link calls it.</summary>
		static string LinkKey( object value, string path, FoxDataSet set ) =>
			value is FoxDataEntityLink { Handle: not 0 } link && set.TryGetEntity( link.Handle, out var target ) && target.Name != null ? $"{path}|{target.Name}" : LinkKey( value );

		static string LinkKey( object value ) => value is FoxDataEntityLink { NameInArchive: { Text: { Length: > 0 } name } } link ? $"{link.ArchivePath?.Text}|{name}" : null;

		void AddDecals( string path, FoxDataEntity entity )
		{
			string look = LinkKey( entity.GetValue<FoxDataEntityLink>( "material" ), path, entity.DataSet );
			object[] Values( string name ) => entity.Get( name )?.Values ?? Array.Empty<object>();
			object[] scales = Values( "scales" ), turns = Values( "rotations" ), places = Values( "translations" ), priorities = Values( "renderingPriorities" ), targets = Values( "targets" ), indices = Values( "targetIndices" ), starts = Values( "targetStartIndices" );
			for ( int i = 0; i < scales.Length && i < turns.Length && i < places.Length; i++ )
			{
				if ( scales[i] is not Vector3 size || turns[i] is not Quaternion turn || places[i] is not Vector3 place ) continue;
				var decal = new MapDecal
				{
					Position = place, Rotation = Quaternion.Normalize( turn ), Size = Vector3.Abs( size ), Repeat = new Vector2( entity.GetValue( "repeatU", 1f ), entity.GetValue( "repeatV", 1f ) ),
					Opacity = entity.GetValue( "transparency", 1f ), Priority = i < priorities.Length && priorities[i] is int p ? p : 0, Steepest = entity.GetValue( "drawRejectionDegree", 60f ),
				};
				var on = new List<string>();
				if ( i + 1 < starts.Length && starts[i] is uint first && starts[i + 1] is uint end )
					for ( uint k = first; k < end && k < indices.Length; k++ )
						if ( indices[k] is uint target && target < targets.Length && LinkKey( targets[target], path, entity.DataSet ) is { } key ) on.Add( key );
				if ( entity.DataSet.Root is { } root )
				{
					decal.Position = Vector3.Transform( place, root );
					decal.Rotation = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( root ) * decal.Rotation );
				}
				waiting.Add( (decal, look, on) );
			}
		}

		void AddRoads( string path, FoxDataEntity entity )
		{
			// The entity names the file by a path on somebody's disk; it lies beside the DataSet
			string file = path.Replace( "/Assets/tpp/", "/tpp/release/" ) + ".steam.ftdp", sameFolder = path.Replace( ".fox2", "_fox2_win.ftdp" );
			if ( read( sameFolder ) != null ) file = sameFolder;
			if ( read( file ) is not { } data )
			{
				Problems.Add( $"{file} not found" );
				return;
			}
			var materials = entity.Get( "materialLinks" )?.Values ?? Array.Empty<object>();
			foreach ( var road in MapRoad.Read( data.Span ) )
				waitingRoads.Add( (road, road.Material >= 0 && road.Material < materials.Length ? LinkKey( materials[road.Material], path, entity.DataSet ) : null) );
		}

		/// <summary>After a file that is read more than once, each time for another place: what its names mean ends here.</summary>
		public void Settle()
		{
			SortDecals();
			named.Clear();
		}

		/// <summary>Something to be seen from afar.</summary>
		public void AddFar( string model, string geom, Matrix4x4 place )
		{
			var placement = new MapPlacement { Model = model, Geom = geom, Remote = true };
			if ( Locate( placement, place, null ) ) Models.Add( placement );
		}

		/// <summary>Once everything is read: ties the decals to what they are on and to their looks.</summary>
		public void SortDecals()
		{
			// A link names its file, or a name some file goes by; a look's own name is enough
			string Known( string key ) => key != null && (identified.TryGetValue( key, out var known ) || common != null && common.identified.TryGetValue( key, out known )) ? known : key;
			string NameOf( string key ) => Known( key ) is { } link ? link.Substring( link.IndexOf( '|' ) + 1 ) : null;
			foreach ( var material in GroundMaterials )
				if ( material != null && groundSurfaces.TryGetValue( material.Name, out var surface ) ) material.Surface = surface;
			MapDecalLook LookOf( string name ) => name != null && (looks.TryGetValue( name, out var look ) || common != null && common.looks.TryGetValue( name, out look )) && look.Color != null ? look : null;
			foreach ( var (decal, link, links) in waiting )
			{
				string look = NameOf( link );
				foreach ( var key in links.ConvertAll( Known ) )
					if ( grounds.Contains( key ) || common != null && common.grounds.Contains( key ) ) decal.OnGround = true;
					else if ( named.TryGetValue( key, out var target ) ) decal.On.Add( target );
				decal.Look = LookOf( look );
				if ( decal.Look != null && (decal.OnGround || decal.On.Count > 0) ) Decals.Add( decal );
				else LostDecals++;
			}
			foreach ( var (road, link) in waitingRoads )
				if ( (road.Look = LookOf( NameOf( link ) )) != null ) Roads.Add( road );
				else LostDecals++;
			waiting.Clear();
			waitingRoads.Clear();
		}

		void AddLamp( FoxDataEntity entity, MapFixtureKind kind )
		{
			kind.Lamp = true;
			// Any hit puts a lamp out
			var lamp = new MapFixture { Name = entity.Name, Kind = kind, Life = 1, Vehicles = true, Lights = Links( entity, "relatedLights" ) };
			lamp.Lit = entity.GetValue( "initialOn", true ) && (night || !entity.GetValue( "lightOnlyNight", true ));
			var weights = entity.Get( "weightLights" )?.Values;
			for ( int i = 0; i < lamp.Lights.Count; i++ ) lamp.LightShares.Add( weights != null && i < weights.Length && weights[i] is float w && w > 0 ? w : 1 );
			AddFixture( lamp, entity );
		}

		/// <summary>
		/// Something the game runs a script for: crates, towers, searchlights, guns, switches, alarms, doors and soldiers. What
		/// only lies in the way to be kicked over (road cones, signs) is marked not to be drawn at first.
		/// </summary>
		void AddLocator( FoxDataEntity entity, FoxDataEntity settings )
		{
			switch ( settings.ClassName )
			{
				case "TppHumanEnemyLocatorParameter":
					AddSoldier( entity, settings );
					return;
				case "TppVehicleLocatorParameter":
					AddVehicle( entity, settings );
					return;
				case "TppDoorLocatorParameter":
				case "TppBreakableObjectLocatorParameter":
				case "TppSearchLightObjectLocatorParameter":
				case "TppAttackEmplacementLocatorParameter":
				case "TppAnimateObjectLocatorParameter":
				case "TppSwitchGadgetLocatorParameter":
					break;
				default:
					return;
			}
			bool loose = settings.ClassName == "TppBreakableObjectLocatorParameter" && (entity.GetValue( "flags", Visible ) & Visible) == 0;
			if ( !loose && !IsVisible( entity ) ) return;
			var files = settings.GetEntity( "fileResources" )?.Get( "resources" );
			string File( string key ) => files?.Get( key ) is FoxDataString { Text: { Length: > 0 } text } ? text : null;
			if ( (File( "parts" ) ?? File( "lodparts" ) ?? settings.GetString( "partsName" )) is not { Length: > 0 } parts )
			{
				// One mission's painted marks are a model and nothing else; anything else without a name is counted there
				Place( File( "model" ), null, World( entity ), entity, distant: false );
				return;
			}

			if ( loose )
			{
				var kicked = new MapLoose { Model = Parts( parts ).Model };
				if ( Locate( kicked, World( entity ), entity ) ) Loose.Add( kicked );
				return;
			}

			string id = entity.GetString( "characterId" );
			if ( settings.ClassName == "TppDoorLocatorParameter" )
			{
				var door = new MapDoor
				{
					Id = id, Slides = settings.GetValue( "isSlideDoor", false ), Seconds = settings.GetValue( "timeToOpen", 0f ),
					Locked = settings.GetValue( "isLocked", false ), Pickable = settings.GetValue( "enablePicking", false ),
					Sound = MapSounds.Door( settings.GetString( "soundType" ) ),
				};
				AddFixture( new MapFixture { Name = entity.Name, Kind = Parts( parts ), Door = door }, entity );
				return;
			}

			// What a damage set lets through goes before the type's name, which says too little
			string hurtBy = settings.GetString( "damageSetType" ) ?? "", rules = File( "damageSet" );
			bool blastsOnly = rules != null && rules.EndsWith( "gadget_exp_dmgset.fdmg", StringComparison.Ordinal );
			var kind = Parts( parts );
			var fixture = new MapFixture
			{
				Name = entity.Name, Kind = kind,
				// Alarms have no life of their own: they go like lamps
				Life = MathF.Max( settings.GetValue( "life", 1 ), 1 ),
				ExplosionsOnly = blastsOnly || rules == null && hurtBy.Contains( "EXPLOSION" ),
				Vehicles = !blastsOnly && !hurtBy.Contains( "NO_VEHICLE" ),
				Blast = MapBlast.Of( settings.GetString( "explodeWeaponId" ) ),
				Switches = Links( settings, "relatedObjects" ),
				SwitchId = settings.ClassName == "TppSwitchGadgetLocatorParameter" ? id : null,
				Lit = settings.ClassName == "TppSwitchGadgetLocatorParameter" && settings.GetValue( "initialOn", false ),
			};
			if ( settings.ClassName == "TppSearchLightObjectLocatorParameter" )
			{
				kind.Turns = true;
				float Half( string key ) => settings.GetValue( key, 0f ) * 180 / MathF.PI;
				fixture.Searchlight = new MapSearchlight
				{
					// Turning towards +X is down in Fox space
					Yaw = settings.GetValue( "maxYAxisAngle", 60f ), Down = settings.GetValue( "maxXAxisAngle", 45f ), Up = -settings.GetValue( "minXAxisAngle", -45f ),
					SureRange = settings.GetValue( "rangeDiscovery", 0f ), SureAngle = Half( "angleLeftRightDiscovery" ),
					DimRange = settings.GetValue( "rangeDim", 0f ), DimAngle = Half( "angleLeftRightDim" ),
					Behind = settings.GetValue( "headBackDistanceDim", 0f ),
				};
			}
			if ( AddFixture( fixture, entity ) && settings.ClassName == "TppAttackEmplacementLocatorParameter" && Path.GetFileNameWithoutExtension( parts ) == "nad0_main0_def" )
				Vehicles.Add( new MapVehicle { Id = AntiAirGun, Position = fixture.Position, Rotation = fixture.Rotation, Fixture = fixture } );
		}

		/// <summary>Grass, bushes, trees and stones.</summary>
		void AddBrush( FoxDataEntity entity )
		{
			if ( entity.GetString( "obrFile" ) is not { } path || entity.Get( "pluginHandle" ) is not { } handles ) return;
			if ( read( path ) is not { } data )
			{
				Problems.Add( $"{path} not found" );
				return;
			}
			var kinds = new FoxDataEntity[handles.Count];
			for ( int i = 0; i < kinds.Length; i++ ) kinds[i] = handles.Values[i] is ulong handle && handle != 0 && entity.DataSet.TryGetEntity( handle, out var brush ) ? brush : null;
			brushes = new Brushes
			{
				Kinds = kinds, Sways = Array.ConvertAll( kinds, b => b == null ? null : MapSway.Of( b ) ),
				// A bush put together from others: each one's model and places
				Together = Array.ConvertAll( kinds, b => b == null ? null : Together( b ) ),
			};
			// An open world's are drawn as far as the game's own soldiers can be told from them; only trees and rocks are landmarks
			if ( entity.Get( "blockDataName" ) is { Count: > 0 } )
				for ( int i = 0; i < kinds.Length; i++ )
					if ( brushes.Sways[i] is { Reach: 0 } sway && !IsLandmark( kinds[i] ) ) sway.Reach = OpenWorld.PlantReach;
			Plant( brushes, ObjectBrushFile.Read( data.Span ) );
		}

		static bool IsLandmark( FoxDataEntity brush )
		{
			var models = brush.GetStrings( "modelFile" );
			string name = models.Count > 0 && models[0] != null ? Path.GetFileNameWithoutExtension( models[0] ) : "";
			return name.Contains( "_tree" ) || !name.Contains( "_grss" ) && !name.Contains( "_leaf" ) && !brush.ClassName.StartsWith( "TppObjectBrushPluginBush", StringComparison.Ordinal );
		}

		void Plant( Brushes kinds, List<ObjectBrushFile.Item> items )
		{
			var (brushes, sways, together) = (kinds.Kinds, kinds.Sways, kinds.Together);
			foreach ( var item in items )
			{
				if ( item.Plugin >= brushes.Length || brushes[item.Plugin] is not { } brush || !brush.GetValue( "visibility", true ) ) continue;
				if ( OnlyNear is { } near && near != sways[item.Plugin].Reach > 0 ) continue;
				float size = brush.GetValue( "minSize", 1f );
				size += (brush.GetValue( "maxSize", 1f ) - size) * item.Size;
				var place = Matrix4x4.CreateScale( size ) * Matrix4x4.CreateFromQuaternion( item.Rotation ) * Matrix4x4.CreateTranslation( item.Position );
				if ( together[item.Plugin] is { Count: > 0 } parts )
				{
					foreach ( var (model, at) in parts ) PlaceBrush( model, null, at * place, brush, sways[item.Plugin] );
					continue;
				}
				// A tree has a second model for afar
				var models = brush.GetStrings( "modelFile" );
				var geoms = brush.GetStrings( "geomFile" );
				PlaceBrush( models.Count > 0 ? models[0] : null, geoms.Count > 0 ? geoms[0] : null, place, brush, sways[item.Plugin] );
			}
		}

		void PlaceBrush( string model, string geom, Matrix4x4 m, FoxDataEntity brush, MapSway sway )
		{
			var placement = new MapPlacement { Model = model, Geom = geom, Sway = sway };
			if ( Locate( placement, m, brush ) ) Models.Add( placement );
		}

		static List<(string Model, Matrix4x4 Place)> Together( FoxDataEntity brush )
		{
			var result = new List<(string, Matrix4x4)>();
			foreach ( var value in brush.Get( "compositeDataElementArray" )?.Values ?? Array.Empty<object>() )
			{
				if ( value is not ulong handle || !brush.DataSet.TryGetEntity( handle, out var element ) || element.GetString( "modelFile" ) is not { Length: > 0 } model ) continue;
				foreach ( var offset in element.Get( "offsetArray" )?.Values ?? Array.Empty<object>() )
					if ( offset is ulong at && brush.DataSet.TryGetEntity( at, out var transform ) ) result.Add( (model, Of( transform )) );
			}
			return result;
		}

		/// <summary>What only falls down in the course of a mission (rubble, a tunnel caving in) or stands in for another in a cutscene.</summary>
		static bool IsLater( string parts )
		{
			string name = Path.GetFileNameWithoutExtension( parts );
			return name.Contains( "_rbbl" ) || name.Contains( "_tnnl" ) || name.EndsWith( "_de" );
		}

		/// <summary>
		/// The doors of the hospital and the Quarantine Platform, which only their cutscenes open. They are placed as plain models, some twice: shut and ajar.
		/// </summary>
		static bool IsLeaf( string model ) => model != null && Path.GetFileNameWithoutExtension( model ) is "cypr_door001_door002" or "cypr_door002" or "cypr_door003_door001" or "cypr_door004_door001"
			or "mtbs_door004" or "mtbs_door005_door001" or "mtbs_door007";

		readonly List<MapPlacement> leaves = new List<MapPlacement>();

		/// <summary>Makes one door that opens of all the leaves in one place, standing as the shut one does.</summary>
		void SortLeaves()
		{
			float Ajar( MapPlacement leaf )
			{
				var along = Vector3.Transform( Vector3.UnitY, leaf.Rotation );
				return MathF.Min( MathF.Abs( along.X ), MathF.Abs( along.Y ) );
			}
			leaves.Sort( ( a, b ) => Ajar( a ).CompareTo( Ajar( b ) ) );
			var hung = new List<MapPlacement>();
			var kinds = new Dictionary<string, MapFixtureKind>();
			foreach ( var leaf in leaves )
			{
				if ( hung.Exists( h => Vector3.Distance( h.Position, leaf.Position ) < 0.6f * FmdlCoordinates.Scale ) || Fixtures.Exists( f => f.Door != null && f.Model == leaf.Model && Vector3.Distance( f.Position, leaf.Position ) < 4 ) ) continue;
				hung.Add( leaf );
				if ( !kinds.TryGetValue( leaf.Model, out var kind ) ) kinds[leaf.Model] = kind = new MapFixtureKind { Model = leaf.Model, Geom = leaf.Geom };
				Fixtures.Add( new MapFixture
				{
					Name = $"{Path.GetFileNameWithoutExtension( leaf.Model )} {hung.Count}", Kind = kind, Model = leaf.Model, Geom = leaf.Geom, Class = leaf.Class,
					Position = leaf.Position, Rotation = leaf.Rotation, Scale = leaf.Scale, Door = new MapDoor { Id = $"hospital {hung.Count}", Sound = MapSounds.Door( null ) },
				} );
			}
			leaves.Clear();
		}

		/// <summary>Barricades and agaves: one kind of thing at every place of a list.</summary>
		void AddLocated( FoxDataEntity entity )
		{
			if ( entity.GetString( "locaterFile" ) is not { } path || entity.GetString( "partsFile" ) is not { } parts ) return;
			if ( entity.ClassName == "TppPermanentGimmickData" && IsLater( parts ) )
			{
				Hidden++;
				return;
			}
			if ( read( path ) is not { } data )
			{
				Problems.Add( $"{path} not found" );
				return;
			}
			// Without a model of its own it is what its parts say
			var kind = entity.GetString( "modelFile" ) is { } own ? Parts( parts ).With( own, entity.GetString( "geomFile" ), entity.GetString( "breakedModelFile" ), entity.GetString( "breakedGeomFile" ) ) : Parts( parts );
			if ( kind.Model is not { } model )
			{
				// Places Survive's scripts put chests and portals at
				if ( Path.GetFileName( parts ).StartsWith( "gim_null_", StringComparison.Ordinal ) ) Hidden++;
				else Problems.Add( $"{parts} names no model" );
				return;
			}
			// The first byte is taken for what breaks it: 1 anything (agaves), 2 only what is stronger than bullets (concrete)
			bool sturdy = (entity.GetValue( "flags1", 0u ) & 0xff) == 2;
			float life = MathF.Max( entity.GetEntity( "parameters" )?.GetValue( "life", 1u ) ?? 1, 1 );
			int number = 0;
			if ( IsLeaf( model ) )
			{
				foreach ( var place in LocatorFile.Read( data.Span ) ) Place( model, kind.Geom, place, entity, distant: false );
				return;
			}
			if ( entity.GetEntity( "parameters" ) is { ClassName: "TppPermanentGimmickDoorParameter" } settings )
			{
				string name = Path.GetFileNameWithoutExtension( parts );
				uint attribute = settings.GetValue( "attribute", 0u );
				foreach ( var place in LocatorFile.Read( data.Span ) )
				{
					var door = new MapFixture { Name = $"{name} {++number}", Kind = kind, Model = kind.Model, Geom = kind.Geom, Door = MapDoor.Of( $"{name} {number}", attribute ) };
					if ( Locate( door, place, entity ) ) Fixtures.Add( door );
				}
				return;
			}
			foreach ( var place in LocatorFile.Read( data.Span ) )
			{
				var fixture = new MapFixture { Name = $"{Path.GetFileNameWithoutExtension( model )} {number++}", Kind = kind, Life = life, Vehicles = true, ExplosionsOnly = sturdy, Model = kind.Model, Geom = kind.Geom };
				if ( !Locate( fixture, place, entity ) ) continue;
				Fixtures.Add( fixture );
				if ( EmplacementOf( parts ) is { } manned ) Vehicles.Add( new MapVehicle { Id = manned, Position = fixture.Position, Rotation = fixture.Rotation, Fixture = fixture } );
			}
		}

		/// <summary>The mount's name for the M276 anti-aircraft gun.</summary>
		public const string AntiAirGun = "m276_aa_gun";

		/// <summary>And for the bases' mortar and their machine guns on tripods, the Soviets' and the West's.</summary>
		public const string Mortar = "mortar", GunEast = "mounted_gun_east", GunWest = "mounted_gun_west";

		/// <summary>Which of them stands where a level has these parts; null for anything else.</summary>
		static string EmplacementOf( string parts ) => Path.GetFileNameWithoutExtension( parts ) switch
		{
			"nad0_main0_def" => AntiAirGun,
			"hw00_main0_def" => Mortar,
			"hw03_tpod0_def_v00" => GunEast,
			"hw01_tpod0_def" => GunWest,
			_ => null,
		};

		/// <summary>The kinds of vehicle a level names by number, as The Phantom Pain's vehicles: the jeep, the truck and the APC of the Marines.</summary>
		static string VehicleOf( uint type ) => type switch { 2 => "west_lv", 3 => "west_trc", 5 => "west_wav_machinegun", _ => null };

		void AddVehicle( FoxDataEntity entity, FoxDataEntity settings )
		{
			uint type = settings.GetValue( "vehicleType", 0u );
			if ( VehicleOf( type ) is not { } id )
			{
				Problems.Add( $"vehicle {entity.Name} is of an unknown kind {type}" );
				return;
			}
			var place = World( entity );
			if ( !Matrix4x4.Decompose( place, out _, out var turn, out var at ) ) return;
			Vehicles.Add( new MapVehicle { Id = id, Position = FmdlCoordinates.Position( at ), Rotation = new Quaternion( turn.Z, turn.X, turn.Y, turn.W ) } );
		}

		void AddSoldier( FoxDataEntity entity, FoxDataEntity settings )
		{
			var place = World( entity );
			var facing = FmdlCoordinates.Direction( Vector3.TransformNormal( Vector3.UnitZ, place ) );
			Soldiers.Add( new MapSoldier
			{
				Name = entity.GetString( "characterId" ) ?? entity.Name, Weapon = settings.GetString( "initWeaponId" ),
				Position = FmdlCoordinates.Position( place.Translation ), Yaw = MathF.Atan2( facing.Y, facing.X ) * 180 / MathF.PI,
			} );
		}

		/// <summary>The names of what a property links to.</summary>
		static List<string> Links( FoxDataEntity entity, string property )
		{
			var names = new List<string>();
			foreach ( var value in entity.Get( property )?.Values ?? Array.Empty<object>() )
				if ( value is FoxDataEntityLink { NameInArchive: { Text: { Length: > 0 } name } } ) names.Add( name );
			return names;
		}

		bool AddFixture( MapFixture fixture, FoxDataEntity entity )
		{
			fixture.Model = fixture.Kind.Model;
			fixture.Geom = fixture.Kind.Geom;
			if ( !Locate( fixture, World( entity ), entity ) ) return false;
			Fixtures.Add( fixture );
			return true;
		}

		/// <summary>
		/// Once everything is read: what neither breaks, opens nor is switched, nor is worked by a switch, is scenery like the rest.
		/// </summary>
		public void SortFixtures()
		{
			SortLeaves();
			// Some doors are in the lists of plain models too
			foreach ( var door in Fixtures )
				if ( door.Door != null ) Models.RemoveAll( m => m.Model == door.Model && Vector3.Distance( m.Position, door.Position ) < 4 );
			var sharers = new Dictionary<string, float>();
			foreach ( var fixture in Fixtures )
				for ( int i = 0; i < fixture.Lights.Count; i++ ) sharers[fixture.Lights[i]] = (sharers.TryGetValue( fixture.Lights[i], out float sum ) ? sum : 0) + fixture.LightShares[i];
			foreach ( var fixture in Fixtures )
				for ( int i = 0; i < fixture.Lights.Count; i++ ) fixture.LightShares[i] /= sharers[fixture.Lights[i]];

			// A mission's searchlight can stand where the camp has one already, to shine differently: the mission's stays
			for ( int i = 0; i < Fixtures.Count; i++ )
				if ( Fixtures[i].Searchlight != null )
					for ( int later = i + 1; later < Fixtures.Count; later++ )
						if ( Fixtures[later].Searchlight != null && Vector3.Distance( Fixtures[i].Position, Fixtures[later].Position ) < 0.5f * FmdlCoordinates.Scale )
						{
							Fixtures.RemoveAt( i-- );
							break;
						}

			// The switch of a gate isn't linked to it, only named after it
			foreach ( var fixture in Fixtures )
				if ( fixture.SwitchId != null )
					foreach ( var gate in Fixtures )
						if ( gate.Door is { Id: { } id } && fixture.SwitchId == id + "Switch" )
						{
							fixture.Opens = gate;
							gate.Door.Remote = true;
						}

			var worked = new HashSet<string>();
			foreach ( var fixture in Fixtures ) worked.UnionWith( fixture.Switches );
			for ( int i = 0; i < Fixtures.Count; )
			{
				var fixture = Fixtures[i];
				if ( fixture.Kind.Breaks || fixture.IsSwitch || fixture.Door != null || worked.Contains( fixture.Name ) )
				{
					i++;
					continue;
				}
				Models.Add( fixture );
				Fixtures.RemoveAt( i );
			}
		}

		void AddLight( FoxDataEntity entity )
		{
			var place = World( entity );
			var colour = entity.GetValue( "color", Vector4.One );
			Lights.Add( new MapLight
			{
				Name = entity.Name, Spot = true, Enabled = entity.GetValue( "enable", true ), CastsShadow = entity.GetValue( "castShadow", false ),
				Position = place.Translation,
				Direction = Vector3.Normalize( Vector3.TransformNormal( entity.GetValue( "reachPoint", -Vector3.UnitY ), place ) ),
				OuterRange = entity.GetValue( "outerRange", 0f ), InnerRange = entity.GetValue( "innerRange", 0f ),
				OuterAngle = entity.GetValue( "umbraAngle", 0f ), InnerAngle = entity.GetValue( "penumbraAngle", 0f ),
				Color = new Vector3( colour.X, colour.Y, colour.Z ), Temperature = entity.GetValue( "temperature", 6500f ), Lumen = entity.GetValue( "lumen", 0f ),
			} );
		}

		internal static bool IsHidden( FoxDataEntity entity ) => (entity.GetValue( "flags", Visible ) & Visible) == 0;

		bool IsVisible( FoxDataEntity entity )
		{
			if ( !IsHidden( entity ) ) return true;
			Hidden++;
			return false;
		}

		/// <returns>The copies by their number; null for one left out.</returns>
		List<MapPlacement> AddArray( FoxDataEntity entity, bool distant )
		{
			var copies = new List<MapPlacement>();
			if ( entity.Get( "transforms" ) is not { } transforms ) return copies;
			var parent = entity.DataSet.Root ?? Matrix4x4.Identity;
			// Ground Zeroes' Mother Base hangs a few arrays on a locator
			if ( entity.GetValue<FoxDataEntityLink>( "parentLocator" ) is { } link && link.Handle != 0 && entity.DataSet.TryGetEntity( link.Handle, out var locator ) ) parent = World( locator );
			string model = entity.GetString( "modelFile" ), geom = entity.GetString( "geomFile" );
			foreach ( var value in transforms.Values )
				copies.Add( value is float[] { Length: 16 } m
					? Place( model, geom, new Matrix4x4( m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15] ) * parent, entity, distant ) : null );
			return copies;
		}

		/// <summary>An entity's place in the world as a matrix for row vectors: scale, turn, move, then the parent's.</summary>
		internal static Matrix4x4 World( FoxDataEntity entity, int depth = 0 )
		{
			var matrix = entity.GetEntity( "transform" ) is { } t ? Of( t ) : Matrix4x4.Identity;
			if ( depth > 32 || (entity.GetValue( "flags", InheritTransform ) & InheritTransform) == 0 || entity.GetEntity( "parent" ) is not { } parent ) return entity.DataSet.Root is { } root ? matrix * root : matrix;
			return matrix * World( parent, depth + 1 );
		}

		/// <summary>What an entity hangs on: its parent, or an array's locator.</summary>
		internal static FoxDataEntity Above( FoxDataEntity entity )
		{
			if ( entity.GetEntity( "parent" ) is { } parent ) return parent;
			return entity.GetValue<FoxDataEntityLink>( "parentLocator" ) is { } link && link.Handle != 0 && entity.DataSet.TryGetEntity( link.Handle, out var locator ) ? locator : null;
		}

		static Matrix4x4 Of( FoxDataEntity transform ) => Matrix4x4.CreateScale( transform.GetValue( "transform_scale", Vector3.One ) )
			* Matrix4x4.CreateFromQuaternion( Quaternion.Normalize( transform.GetValue( "transform_rotation_quat", Quaternion.Identity ) ) )
			* Matrix4x4.CreateTranslation( transform.GetValue( "transform_translation", Vector3.Zero ) );

		MapPlacement Place( string model, string geom, Matrix4x4 m, FoxDataEntity entity, bool distant )
		{
			// What stands in for a whole piece from afar
			if ( entity.DataSet.Root != null && model != null && model.Contains( "/superlow/" ) )
			{
				Hidden++;
				return null;
			}
			var placement = new MapPlacement { Model = model, Geom = geom, Distant = distant };
			if ( !Locate( placement, m, entity ) ) return null;
			if ( IsLeaf( model ) ) leaves.Add( placement );
			else Models.Add( placement );
			return placement;
		}

		/// <summary>Puts something where a matrix says; false when it has no model, or the matrix makes no sense.</summary>
		bool Locate( MapPlacement placement, Matrix4x4 m, FoxDataEntity entity )
		{
			if ( placement.Model == null )
			{
				// The Phantom Pain bars doors in its cutscenes with what can't be seen
				if ( placement.Geom != null ) Hidden++;
				else Unnamed++;
				return false;
			}
			var x = new Vector3( m.M11, m.M12, m.M13 );
			var y = new Vector3( m.M21, m.M22, m.M23 );
			var z = new Vector3( m.M31, m.M32, m.M33 );
			var scale = new Vector3( x.Length(), y.Length(), z.Length() );
			float determinant = Vector3.Dot( Vector3.Cross( x, y ), z );
			if ( !float.IsFinite( determinant ) || scale.X < 1e-6f || scale.Y < 1e-6f || scale.Z < 1e-6f )
			{
				// Made nothing of on purpose: some places of a list are kept but not used
				if ( float.IsFinite( determinant ) && scale.Length() < 1e-3f ) Hidden++;
				else Problems.Add( $"{entity.ClassName} {entity.Name}: {placement.Model} has a flat or broken transform {scale} at {m.Translation}" );
				return false;
			}
			// None is mirrored in Ground Zeroes; if one ever is, the mirror goes into one axis of the scale
			if ( determinant < 0 ) scale.X = -scale.X;
			x /= scale.X;
			y /= scale.Y;
			z /= scale.Z;
			var turn = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new Matrix4x4( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1 ) ) );
			placement.Class = entity?.ClassName;
			placement.Position = FmdlCoordinates.Position( new Vector3( m.M41, m.M42, m.M43 ) );
			placement.Rotation = new Quaternion( turn.Z, turn.X, turn.Y, turn.W );
			placement.Scale = new Vector3( scale.Z, scale.X, scale.Y );
			return true;
		}

		/// <summary>What a .parts file stands for; empty when it can't be read.</summary>
		MapFixtureKind Parts( string file )
		{
			if ( parts.TryGetValue( file, out var known ) ) return known;
			var kind = new MapFixtureKind();
			try
			{
				if ( open( file ) is { } set ) kind = MapFixtureKind.Read( set );
				else Problems.Add( $"{file} not found" );
			}
			catch ( InvalidDataException e )
			{
				Problems.Add( $"{file}: {e.Message}" );
			}
			return parts[file] = kind;
		}

		void AddGround( FoxDataEntity entity )
		{
			WorldTerrain = entity.GetString( "filePtr" );
			if ( entity.GetString( "packedAlbedoTexturePath" ) is { } sheet ) GroundSheets = new[] { sheet, entity.GetString( "packedNormalTexturePath" ), entity.GetString( "packedSrmTexturePath" ) };
			WorldTexture = entity.GetString( "baseColorTexture" );
			WorldTiles = entity.GetStrings( "worldTextureTilePathes" );
			WorldTileColumns = (int)entity.GetValue( "worldTextureDividedNumX", 0u );
			GroundRepeat = entity.GetValue( "meterPerOneRepeat", 4f );
			if ( !(GroundRepeat > 0) ) GroundRepeat = 4;
			if ( entity.Get( "materials" ) is not { } links ) return;
			GroundMaterials = new MapGroundMaterial[links.Count];
			for ( int i = 0; i < links.Count; i++ )
			{
				if ( links.Values[i] is not FoxDataEntityLink link || link.NameInArchive?.Text is not { Length: > 0 } name ) continue;
				GroundMaterials[i] = new MapGroundMaterial { Name = name };
			}
		}
	}
}
