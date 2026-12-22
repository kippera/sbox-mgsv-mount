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

		/// <summary>A lamp that is burning: by night all but a few, by day only those indoors.</summary>
		public bool Lit;

		/// <summary>The class it was placed by ("StaticModel", "StaticModelArray", ...).</summary>
		public string Class;

		/// <summary>A point of the model (s&amp;box units) in the level.</summary>
		public Vector3 ToWorld( Vector3 point ) => Vector3.Transform( point * Scale, Rotation ) + Position;
	}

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

		/// <summary>Both of these.</summary>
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
		public readonly Dictionary<string, List<string>> RouteSets = new Dictionary<string, List<string>>();

		/// <summary>The vehicles and manned guns the mission starts with. A gun is among <see cref="Fixtures"/> too.</summary>
		public readonly List<MapVehicle> Vehicles = new List<MapVehicle>();

		public readonly List<MapTerrainTile> Terrain = new List<MapTerrainTile>();

		/// <summary>The ground materials by the index terrain files use; null where a slot is unused.</summary>
		public MapGroundMaterial[] GroundMaterials = Array.Empty<MapGroundMaterial>();

		/// <summary>The coarse ground of the whole location (.tre2), and the picture of it seen from above; null when unnamed.</summary>
		public string WorldTerrain, WorldTexture;

		/// <summary>Metres over which a ground texture repeats.</summary>
		public float GroundRepeat = 4;

		/// <summary>The sea's height in metres, or null.</summary>
		public float? SeaLevel;

		/// <summary>Models hidden until a script shows them, and models whose file couldn't be named.</summary>
		public int Hidden, Unnamed;

		public readonly List<string> Problems = new List<string>();

		readonly Dictionary<string, MapFixtureKind> parts = new Dictionary<string, MapFixtureKind>( StringComparer.OrdinalIgnoreCase );
		readonly Func<string, FoxDataSet> open;

		readonly bool night;

		/// <param name="open">Reads a DataSet (.parts) by path; null when there is none.</param>
		/// <param name="night">Whether the lamps that only burn at night do.</param>
		public MapPlacements( Func<string, FoxDataSet> open, bool night )
		{
			this.open = open;
			this.night = night;
		}

		/// <summary>Adds everything one .fox2 places.</summary>
		public void Add( string path, FoxDataSet set )
		{
			bool distant = path.IndexOf( "distant_view", StringComparison.OrdinalIgnoreCase ) >= 0;
			var surfaces = new Dictionary<ulong, string>();
			foreach ( var entity in set.OfClass( "GeoxTextureMaterialRegister" ) )
				if ( entity.GetValue<FoxDataEntityLink>( "materialLink" ) is { } link && link.Handle != 0 && entity.GetString( "collisionMaterialName" ) is { } surface ) surfaces[link.Handle] = surface;

			foreach ( var entity in set.Entities )
			{
				switch ( entity.ClassName )
				{
					case "StaticModel":
						if ( IsVisible( entity ) ) Place( entity.GetString( "modelFile" ), entity.GetString( "geomFile" ), World( entity ), entity, distant );
						break;

					case "StaticModelArray":
						AddArray( entity, distant );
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

					case "TppRouteSet":
						if ( entity.Name != null ) RouteSets[entity.Name] = entity.GetStrings( "routeIds" );
						break;

					case "TerrainRender":
						AddGround( entity, surfaces );
						break;

					case "TerrainBlock":
						var centre = entity.GetValue<Vector3>( "pos" );
						if ( entity.GetString( "filePtr" ) is { } tile ) Terrain.Add( new MapTerrainTile { File = tile, Origin = new Vector2( centre.X, centre.Z ) - new Vector2( TerrainFile.TileSize / 2 ) } );
						break;

					case "SpotLight":
						AddLight( entity );
						break;

					case "TppOcean":
						SeaLevel = entity.GetValue( "baseHeight", 0f );
						break;
				}
			}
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
		/// Something the game runs a script for: crates, towers, searchlights, guns, switches, alarms, doors and soldiers. Left
		/// out is what only lies in the way to be kicked over (road cones, signs), which is marked not to be drawn at first.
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
			if ( !IsVisible( entity ) ) return;
			var files = settings.GetEntity( "fileResources" )?.Get( "resources" );
			string File( string key ) => files?.Get( key ) is FoxDataString { Text: { Length: > 0 } text } ? text : null;
			if ( (File( "parts" ) ?? File( "lodparts" ) ?? settings.GetString( "partsName" )) is not { } parts )
			{
				Unnamed++;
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

		/// <summary>The mount's name for the M276 anti-aircraft gun.</summary>
		public const string AntiAirGun = "m276_aa_gun";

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
			var sharers = new Dictionary<string, float>();
			foreach ( var fixture in Fixtures )
				for ( int i = 0; i < fixture.Lights.Count; i++ ) sharers[fixture.Lights[i]] = (sharers.TryGetValue( fixture.Lights[i], out float sum ) ? sum : 0) + fixture.LightShares[i];
			foreach ( var fixture in Fixtures )
				for ( int i = 0; i < fixture.Lights.Count; i++ ) fixture.LightShares[i] /= sharers[fixture.Lights[i]];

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

		bool IsVisible( FoxDataEntity entity )
		{
			if ( (entity.GetValue( "flags", Visible ) & Visible) != 0 ) return true;
			Hidden++;
			return false;
		}

		void AddArray( FoxDataEntity entity, bool distant )
		{
			if ( entity.Get( "transforms" ) is not { } transforms ) return;
			var parent = Matrix4x4.Identity;
			// Ground Zeroes' Mother Base hangs a few arrays on a locator
			if ( entity.GetValue<FoxDataEntityLink>( "parentLocator" ) is { } link && link.Handle != 0 && entity.DataSet.TryGetEntity( link.Handle, out var locator ) ) parent = World( locator );
			string model = entity.GetString( "modelFile" ), geom = entity.GetString( "geomFile" );
			foreach ( var value in transforms.Values )
				if ( value is float[] { Length: 16 } m )
					Place( model, geom, new Matrix4x4( m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15] ) * parent, entity, distant );
		}

		/// <summary>An entity's place in the world as a matrix for row vectors: scale, turn, move, then the parent's.</summary>
		internal static Matrix4x4 World( FoxDataEntity entity, int depth = 0 )
		{
			var matrix = Matrix4x4.Identity;
			if ( entity.GetEntity( "transform" ) is { } t )
				matrix = Matrix4x4.CreateScale( t.GetValue( "transform_scale", Vector3.One ) )
					* Matrix4x4.CreateFromQuaternion( Quaternion.Normalize( t.GetValue( "transform_rotation_quat", Quaternion.Identity ) ) )
					* Matrix4x4.CreateTranslation( t.GetValue( "transform_translation", Vector3.Zero ) );
			if ( depth > 32 || (entity.GetValue( "flags", InheritTransform ) & InheritTransform) == 0 || entity.GetEntity( "parent" ) is not { } parent ) return matrix;
			return matrix * World( parent, depth + 1 );
		}

		void Place( string model, string geom, Matrix4x4 m, FoxDataEntity entity, bool distant )
		{
			var placement = new MapPlacement { Model = model, Geom = geom, Distant = distant };
			if ( Locate( placement, m, entity ) ) Models.Add( placement );
		}

		/// <summary>Puts something where a matrix says; false when it has no model, or the matrix makes no sense.</summary>
		bool Locate( MapPlacement placement, Matrix4x4 m, FoxDataEntity entity )
		{
			if ( placement.Model == null )
			{
				Unnamed++;
				return false;
			}
			var x = new Vector3( m.M11, m.M12, m.M13 );
			var y = new Vector3( m.M21, m.M22, m.M23 );
			var z = new Vector3( m.M31, m.M32, m.M33 );
			var scale = new Vector3( x.Length(), y.Length(), z.Length() );
			float determinant = Vector3.Dot( Vector3.Cross( x, y ), z );
			if ( !float.IsFinite( determinant ) || scale.X < 1e-6f || scale.Y < 1e-6f || scale.Z < 1e-6f )
			{
				Problems.Add( $"{entity.ClassName} {entity.Name}: {placement.Model} has a flat or broken transform" );
				return false;
			}
			// None is mirrored in Ground Zeroes; if one ever is, the mirror goes into one axis of the scale
			if ( determinant < 0 ) scale.X = -scale.X;
			x /= scale.X;
			y /= scale.Y;
			z /= scale.Z;
			var turn = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new Matrix4x4( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1 ) ) );
			placement.Class = entity.ClassName;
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

		void AddGround( FoxDataEntity entity, Dictionary<ulong, string> surfaces )
		{
			WorldTerrain = entity.GetString( "filePtr" );
			WorldTexture = entity.GetString( "baseColorTexture" );
			GroundRepeat = entity.GetValue( "meterPerOneRepeat", 4f );
			if ( !(GroundRepeat > 0) ) GroundRepeat = 4;
			if ( entity.Get( "materials" ) is not { } links ) return;
			GroundMaterials = new MapGroundMaterial[links.Count];
			for ( int i = 0; i < links.Count; i++ )
			{
				if ( links.Values[i] is not FoxDataEntityLink link || link.Handle == 0 || !entity.DataSet.TryGetEntity( link.Handle, out var material ) ) continue;
				string name = material.Name ?? link.NameInArchive?.Text;
				if ( name == null ) continue;
				surfaces.TryGetValue( link.Handle, out var surface );
				GroundMaterials[i] = new MapGroundMaterial { Name = name, Surface = surface };
			}
		}
	}
}
