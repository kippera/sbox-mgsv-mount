using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>The states a level's lamps, boxes and machines are drawn in.</summary>
	public enum MapLook
	{
		/// <summary>Whole; a lamp or switch that is off.</summary>
		Off,

		/// <summary>Whole and burning, or switched on.</summary>
		On,

		Broken,
	}

	/// <summary>The explosion something makes when it breaks: the game's lethal damage and how far it reaches, in metres.</summary>
	public struct MapBlast
	{
		public float Damage, Metres;

		/// <summary>
		/// By the name a level gives it ("explodeWeaponId"); none for null or a name not known. All three are as strong as the
		/// game's other big blasts (16000); how far each reaches is judged from its size, as the game keeps that elsewhere.
		/// </summary>
		public static MapBlast Of( string name )
		{
			switch ( name )
			{
				case "ATK_GuardTower": return new MapBlast { Damage = 16000, Metres = 6 };
				case "WP_HydrantTank": return new MapBlast { Damage = 16000, Metres = 9 };
				case "WP_Drum": return new MapBlast { Damage = 16000, Metres = 5 };
				default: return default;
			}
		}
	}

	/// <summary>
	/// What a .parts file says of something that can break or be switched: its model, what is left of it broken, what is
	/// solid, and the effect of breaking.
	/// </summary>
	public sealed class MapFixtureKind
	{
		/// <summary>The .fmdl drawn while whole. Broken, it may have meshes of its own for that ("MESH_break").</summary>
		public string Model;

		/// <summary>The model's connection points (.fcnp), which effects hang from; or null.</summary>
		public string Points;

		/// <summary>The collision (.geom) while whole; null when the drawn model must do.</summary>
		public string Geom;

		/// <summary>What stands there instead once broken: a stump, rubble. Empty when the model shows it itself, or nothing is left.</summary>
		public readonly List<string> BrokenModels = new List<string>();

		/// <summary>The collision once broken; empty when it stays as it was, or goes with the model.</summary>
		public readonly List<string> BrokenGeoms = new List<string>();

		/// <summary>A lamp: small, and in nobody's way.</summary>
		public bool Lamp;

		/// <summary>
		/// It turns: its first bone's children yaw, theirs pitch, and each part is a model of its own
		/// (<see cref="MapFixtureModel.Joints"/>).
		/// </summary>
		public bool Turns;

		/// <summary>The model comes with the pieces it falls into (<see cref="FragmentFile"/>).</summary>
		public bool Fragments;

		/// <summary>The effects of breaking and of smoking on afterwards ("fx_tpp_brkbox01_s1"), or null.</summary>
		public string Effect, Smoke;

		/// <summary>The connection points the breaking effect plays at.</summary>
		public List<string> EffectPoints = new List<string>();

		/// <summary>Or the bone it plays at, and how far from it (Fox metres).</summary>
		public string EffectBone;
		public Vector3 EffectOffset;

		/// <summary>Whether the game lets it break at all.</summary>
		public bool Breaks => Effect != null;

		/// <summary>The same, breaking alike, with other models: null where there is none.</summary>
		public MapFixtureKind With( string model, string geom, string broken, string brokenGeom )
		{
			var kind = new MapFixtureKind { Model = model, Geom = geom, Points = Points, Effect = Effect, Smoke = Smoke, EffectPoints = EffectPoints, EffectBone = EffectBone, EffectOffset = EffectOffset };
			if ( broken != null ) kind.BrokenModels.Add( broken );
			if ( brokenGeom != null ) kind.BrokenGeoms.Add( brokenGeom );
			return kind;
		}

		public static MapFixtureKind Read( FoxDataSet parts )
		{
			var kind = new MapFixtureKind();
			var geoms = new List<string>();
			foreach ( var entity in parts.Entities )
			{
				string part = entity.GetString( "partName" );
				bool broken = part == "BreakGimmick" || part == "DebrisGimmick" || part == "breakGeom";
				switch ( entity.ClassName )
				{
					case "ModelDescription":
					case "DestructionModelDescription":
						var model = entity.GetString( "modelFile" );
						if ( model == null ) break;
						if ( broken ) kind.BrokenModels.Add( model );
						else if ( kind.Model == null )
						{
							kind.Model = model;
							kind.Points = entity.GetString( "connectPointFile" );
							kind.Fragments = entity.ClassName == "DestructionModelDescription";
						}
						break;

					case "GeomDescription":
						var geom = entity.GetString( "geomFile" );
						if ( geom == null ) break;
						// A box's rubble has its collision second, unnamed
						if ( broken || kind.Geom != null ) kind.BrokenGeoms.Add( geom );
						else kind.Geom = geom;
						break;

					case "EffectDescription":
						var effect = Path.GetFileNameWithoutExtension( entity.GetString( "effectFile" ) ?? entity.GetString( "effectFileFromFilePtr" ) );
						if ( effect == null ) break;
						if ( part == "BreakGimmick" || part == "BreakExplosionM" )
						{
							kind.Effect = effect;
							kind.EffectPoints = entity.GetStrings( "connectDestinationCnpNames" );
							var bones = entity.GetStrings( "connectDestinationSkelNames" );
							if ( bones.Count > 0 ) kind.EffectBone = bones[0];
							kind.EffectOffset = entity.GetValue( "offsetSkelPositions", Vector3.Zero );
						}
						else if ( part == "BreakSmoke" || part == "BrokenSmokeAfter" ) kind.Smoke = effect;
						break;
				}
			}
			return kind;
		}
	}

	/// <summary>
	/// What makes a fixture a door. It stands shut where it is placed, its hinge at its origin and its leaf along s&amp;box's
	/// +Y (some of The Phantom Pain's: -Y); a sliding one lies along -Y and goes on that way by its own length.
	/// </summary>
	public sealed class MapDoor
	{
		/// <summary>What scripts call it.</summary>
		public string Id;

		/// <summary>It slides along its own length instead of swinging.</summary>
		public bool Slides;

		/// <summary>How long it takes to open, seconds. Near nothing for doors the game's people open by hand.</summary>
		public float Seconds;

		public bool Locked, Pickable;

		/// <summary>What its sound events start with (<see cref="MapSounds.Door"/>).</summary>
		public string Sound;

		/// <summary>It has a switch (<see cref="MapFixture.Opens"/>) and isn't opened by hand.</summary>
		public bool Remote;

		/// <summary>One of The Phantom Pain's. What the bits of its attribute mean is guessed from the doors that have them.</summary>
		public static MapDoor Of( string id, uint attribute )
		{
			uint kind = attribute & 0xf;
			bool locked = (attribute & 0x40) != 0;
			return new MapDoor { Id = id, Seconds = 0.5f, Locked = locked, Pickable = locked, Sound = MapSounds.Door( kind == 0 ? "FenceDoor" : kind == 3 ? "WoodenDoor" : null ) };
		}
	}

	/// <summary>
	/// A searchlight: how far it turns either way and down or up from straight ahead (degrees), and how well whoever is in
	/// its beam is seen. The beam is a cone whose tip lies some way behind the lamp.
	/// </summary>
	public sealed class MapSearchlight
	{
		public float Yaw, Up, Down;

		/// <summary>Metres from the lamp and half angles (degrees) within which one is seen at once, and seen dimly.</summary>
		public float SureRange, SureAngle, DimRange, DimAngle;

		/// <summary>Metres from the lamp back to the tip of the cones.</summary>
		public float Behind;
	}

	/// <summary>A vehicle or a manned gun a mission puts in a level (s&amp;box space).</summary>
	public sealed class MapVehicle
	{
		/// <summary>The Phantom Pain's vehicle of the same model ("west_lv"), which stands in for it.</summary>
		public string Id;

		public Vector3 Position;
		public Quaternion Rotation = Quaternion.Identity;

		/// <summary>For a gun: the fixture that stands there where The Phantom Pain isn't installed; else null.</summary>
		public MapFixture Fixture;
	}

	/// <summary>
	/// A thing in a level with a state of its own: a lamp, a crate, a guard tower. It can be broken, opened, or switched on and off,
	/// or several of these, so it is an object of its own rather than part of the scenery.
	/// </summary>
	public sealed class MapFixture : MapPlacement
	{
		public string Name;

		public MapFixtureKind Kind;

		/// <summary>The game's life points: a rifle bullet takes some hundreds.</summary>
		public float Life;

		/// <summary>Bullets and blows do nothing to it.</summary>
		public bool ExplosionsOnly;

		/// <summary>A vehicle driving into it counts.</summary>
		public bool Vehicles;

		public MapBlast Blast;

		/// <summary>The names of the lights (<see cref="MapLight.Name"/>) that go out with it.</summary>
		public List<string> Lights = new List<string>();

		/// <summary>How much of each of <see cref="Lights"/> is this lamp's (a light can stand for several lamps).</summary>
		public List<float> LightShares = new List<float>();

		/// <summary>For a power switch: the names of the lamps it works. Otherwise empty.</summary>
		public List<string> Switches = new List<string>();

		/// <summary>For a switch: what scripts call it, and the gate it opens; else null.</summary>
		public string SwitchId;
		public MapFixture Opens;

		public bool IsSwitch => Switches.Count > 0 || Opens != null;

		/// <summary>For a door; else null.</summary>
		public MapDoor Door;

		/// <summary>For a searchlight; else null.</summary>
		public MapSearchlight Searchlight;
	}

	/// <summary>
	/// The pieces a model falls into (.fdes): each is a mesh group of the model drawn round its own middle, and this file
	/// says where that middle is while the thing stands.
	/// </summary>
	public static class FragmentFile
	{
		/// <summary>A piece: the mesh group it is and where it goes, in Fox metres in the model's space.</summary>
		public struct Fragment
		{
			public int MeshGroup;
			public Matrix4x4 Place;
		}

		const int Head = 0x20, Matrices = 0x80, Stride = 0x90;

		// "FDES0100"; at 0x20 the whole model (its own two matrices, then 16 bytes: its number from 1 and more), then where its
		// pieces are (counted from 0x20) and how many. A piece is a matrix for its centre of mass, one for its mesh, and the
		// same 16 bytes. Two more tables, not read, hold which piece holds up which.
		public static List<Fragment> Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < Head + Stride + 16 || !data.Slice( 0, 8 ).SequenceEqual( new[] { (byte)'F', (byte)'D', (byte)'E', (byte)'S', (byte)'0', (byte)'1', (byte)'0', (byte)'0' } ) )
				throw new InvalidDataException( "Not a fragment file" );
			long start = Head + (long)BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( Head + Stride ) );
			uint count = BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( Head + Stride + 4 ) );
			if ( count > 4096 || start + count * (long)Stride > data.Length ) throw new InvalidDataException( $"{count} fragments don't fit the file" );
			var result = new List<Fragment>();
			for ( int i = 0; i < count; i++ )
			{
				var record = data.Slice( (int)start + i * Stride, Stride );
				int number = BinaryPrimitives.ReadInt32LittleEndian( record.Slice( Matrices ) );
				var m = new float[16];
				for ( int k = 0; k < 16; k++ )
				{
					m[k] = BinaryPrimitives.ReadSingleLittleEndian( record.Slice( Matrices / 2 + k * 4 ) );
					if ( !float.IsFinite( m[k] ) ) throw new InvalidDataException( $"Fragment {i} has a broken place" );
				}
				if ( number < 1 ) throw new InvalidDataException( $"Fragment {i} has number {number}" );
				result.Add( new Fragment { MeshGroup = number - 1, Place = new Matrix4x4( m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15] ) } );
			}
			return result;
		}

		/// <summary>The model's fragment file in the packages. It lies beside the model, but Ground Zeroes' packages only know it by its path's MD5.</summary>
		public static bool TryFind( string model, PackageIndex packages, out PackagedFile file )
		{
			string path = Path.ChangeExtension( model, ".fdes" ).Replace( '\\', '/' );
			return packages.TryGet( path, out file ) || packages.TryGet( Convert.ToHexString( Md5.Hash( System.Text.Encoding.UTF8.GetBytes( path ) ) ) + ".fdes", out file );
		}
	}
}
