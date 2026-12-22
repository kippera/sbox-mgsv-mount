using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>One model standing in a level, in s&amp;box space (inches, Z up).</summary>
	public sealed class MapPlacement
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
	/// What a level's DataSets (.fox2) place: static models, lamps and cloths, the ground's tiles and materials, the sea.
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
		/// <summary>
		/// The lights placed one by one. Nearly all of a level's are in its light list instead (<see cref="LightArrayFile"/>),
		/// which <see cref="MapCatalog.Read"/> adds for a level at night.
		/// </summary>
		public readonly List<MapLight> Lights = new List<MapLight>();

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

		readonly Dictionary<string, (string Model, string Geom)> parts = new Dictionary<string, (string, string)>( StringComparer.OrdinalIgnoreCase );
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
					case "TppBreakableStreetLampModel":
						if ( entity.GetString( "partsFile" ) is { } file && IsVisible( entity ) )
						{
							var (model, geom) = Parts( file );
							Place( model, geom, World( entity ), entity, distant );
						}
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
		static Matrix4x4 World( FoxDataEntity entity, int depth = 0 )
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
			if ( model == null )
			{
				Unnamed++;
				return;
			}
			var x = new Vector3( m.M11, m.M12, m.M13 );
			var y = new Vector3( m.M21, m.M22, m.M23 );
			var z = new Vector3( m.M31, m.M32, m.M33 );
			var scale = new Vector3( x.Length(), y.Length(), z.Length() );
			float determinant = Vector3.Dot( Vector3.Cross( x, y ), z );
			if ( !float.IsFinite( determinant ) || scale.X < 1e-6f || scale.Y < 1e-6f || scale.Z < 1e-6f )
			{
				Problems.Add( $"{entity.ClassName} {entity.Name}: {model} has a flat or broken transform" );
				return;
			}
			// None is mirrored in Ground Zeroes; if one ever is, the mirror goes into one axis of the scale
			if ( determinant < 0 ) scale.X = -scale.X;
			x /= scale.X;
			y /= scale.Y;
			z /= scale.Z;
			var turn = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new Matrix4x4( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1 ) ) );
			Models.Add( new MapPlacement
			{
				Model = model, Geom = geom, Class = entity.ClassName, Distant = distant,
				Lit = entity.ClassName == "TppBreakableStreetLampModel" && entity.GetValue( "initialOn", true ) && (night || !entity.GetValue( "lightOnlyNight", true )),
				Position = FmdlCoordinates.Position( new Vector3( m.M41, m.M42, m.M43 ) ),
				Rotation = new Quaternion( turn.Z, turn.X, turn.Y, turn.W ),
				Scale = new Vector3( scale.Z, scale.X, scale.Y ),
			} );
		}

		/// <summary>The model and collision a .parts file stands for.</summary>
		(string Model, string Geom) Parts( string file )
		{
			if ( parts.TryGetValue( file, out var known ) ) return known;
			string model = null, geom = null;
			try
			{
				if ( open( file ) is { } set )
				{
					foreach ( var entity in set.OfClass( "ModelDescription" ) ) model ??= entity.GetString( "modelFile" );
					foreach ( var entity in set.OfClass( "GeomDescription" ) ) geom ??= entity.GetString( "geomFile" );
				}
				else Problems.Add( $"{file} not found" );
			}
			catch ( InvalidDataException e )
			{
				Problems.Add( $"{file}: {e.Message}" );
			}
			return parts[file] = (model, geom);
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
