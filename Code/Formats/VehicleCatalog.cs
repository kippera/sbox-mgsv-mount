using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>One wheel of a vehicle (.veh PhxWheelConstraintParam on PhxVehicleAxis), Fox units (metres, kg).</summary>
	/// <summary>A bone whose vertices a cut model keeps, within a box (s&amp;box space, the model's own; unbounded by default).</summary>
	public sealed class VehicleKeep
	{
		public string Bone;
		public Vector3 Min = new Vector3( float.MinValue ), Max = new Vector3( float.MaxValue );

		public bool Holds( Vector3 p ) => p.X >= Min.X && p.Y >= Min.Y && p.Z >= Min.Z && p.X <= Max.X && p.Y <= Max.Y && p.Z <= Max.Z;
	}

	public sealed class VehicleWheel
	{
		/// <summary>The wheel's bone (SKL_110_WHEELLF), its axle's index in the .veh and the model bone index it names (-1: none).</summary>
		public string Bone;
		public int Axle, ModelBone = -1;

		/// <summary>The bone's bind place (Fox model space) and the physics wheel's offset from it.</summary>
		public Vector3 Position, Offset;
		public float Radius, SuspensionLength, MaxSuspensionForce, DampingElong, DampingCompress, Friction, Restitution, Inertia;

		/// <summary>The axle's brake torque (N m) and whether its pair shares torque through a differential.</summary>
		public float MaxBrakeTorque;
		public bool Differential;

		/// <summary>The engine's share of torque for this axle (0 when the .veh gives none: equal shares).</summary>
		public float TorqueShare;
	}

	/// <summary>A gun a vehicle or one of its turrets carries (TppVehicle2WeaponParameter).</summary>
	public sealed class VehicleWeapon
	{
		public string AttackId, EquipId, BulletId;
		public int ImplType;
		/// <summary>Seconds between rounds.</summary>
		public float FireInterval;
		/// <summary>A mounted gun's own .parts (the APC's 12.7 mm, "hw03_main0_def_sav0.parts"), where its muzzle is (a connection point of the owner) and its bones.</summary>
		public string WeaponFile, OwnerPoint, WeaponBone, TurretBone, BarrelBone;

		/// <summary>The model and connection points of <see cref="WeaponFile"/> (a separate gun: a cupola's machine gun).</summary>
		public string ModelFile, ConnectFile;
		/// <summary>Barrel pitch limits and the turret's turn rate, radians and radians a second.</summary>
		public float MinPitch, MaxPitch, TurnSpeed;

		public override string ToString() => $"{AttackId} ({BulletId}, every {FireInterval:0.###} s, turret {TurretBone}, barrel {BarrelBone}, pitch {MinPitch:0.##}..{MaxPitch:0.##}, {TurnSpeed:0.##} rad/s{( WeaponFile != null ? ", " + Path.GetFileName( WeaponFile ) + " at " + OwnerPoint : "" )})";
	}

	/// <summary>A turret or weapon pod mounted on a vehicle's body (TppVehicle2AttachmentData).</summary>
	public sealed class VehicleAttachment
	{
		public string Name, PartsFile, ModelFile, ConnectFile, BodyPoint, Bone;
		public readonly List<VehicleWeapon> Weapons = new List<VehicleWeapon>();
	}

	/// <summary>An effect the .parts hangs on the vehicle (EffectDescription): exhaust, lamps, broken smoke, fire.</summary>
	public sealed class VehicleEffect
	{
		/// <summary>"ExhaustSmoke", "TailLamp", "BrokenSmoke", "BrokenFire" ...</summary>
		public string Part, Effect;
		public readonly List<(string Point, Vector3 Offset)> Points = new List<(string, Vector3)>();
	}

	/// <summary>A collision box of the body (.ph PhPrimitiveShapeParam type 3), Fox model space, full size.</summary>
	public sealed class VehicleBox
	{
		public Vector3 Centre, Size;
		public Quaternion Rotation = Quaternion.Identity;
	}

	/// <summary>
	/// One of the game's drivable vehicles, from its body (veh_rl_&lt;side&gt;_&lt;kind&gt;.fox2: TppVehicle2BodyData,
	/// attachments, weapons, sound bank, sight layouts) and the files its .parts names (.ph body and boxes, .veh axles and
	/// engine, .phsd impact sound, effects).
	/// </summary>
	public sealed class VehicleDef
	{
		/// <summary>"east_lv", "west_wav_cannon": the body file's name after "veh_rl_".</summary>
		public string Id;
		/// <summary>The mecha code ("plv", "mbt"), from the .parts path.</summary>
		public string Code;
		public string BodyFile, PartsFile, ModelFile, ConnectFile, PhysicsFile, VehicleFile, SoundFile, TargetFile, SoundBank;
		public int TypeIndex, BodyImpl;

		/// <summary>From the .ph: mass (kg), centre of mass offset, top speeds (m/s, deg/s), collision boxes.</summary>
		public float Mass, MaxSpeed, MaxTurn;
		public Vector3 CentreOfMass;
		public readonly List<VehicleBox> Boxes = new List<VehicleBox>();

		/// <summary>From the .veh: the wheels in axle order, the engine's torque curve (rpm, N m, engine-brake N m).</summary>
		public readonly List<VehicleWheel> Wheels = new List<VehicleWheel>();
		public float[] EngineRpm = Array.Empty<float>(), EngineTorque = Array.Empty<float>(), EngineBrake = Array.Empty<float>();

		public readonly List<VehicleWeapon> Weapons = new List<VehicleWeapon>();
		public readonly List<VehicleAttachment> Attachments = new List<VehicleAttachment>();
		public readonly List<VehicleEffect> Effects = new List<VehicleEffect>();

		/// <summary>The sight layouts its gunner sees (UiGraphEntry rawFiles .uilb), for the HUD.</summary>
		public readonly List<string> Sights = new List<string>();

		public readonly List<string> Problems = new List<string>();

		/// <summary>Bone names known from elsewhere (the helicopters' rotors, gun mounts and searchlights: no .veh names them).</summary>
		public readonly List<string> Bones = new List<string>();

		/// <summary>
		/// Only these pieces of the model are built, when any are given (the M276's gun without its seat and base, for the
		/// Battle Gear): a triangle stays when each of its corners is carried mostly by a listed bone, inside its box.
		/// </summary>
		public readonly List<VehicleKeep> Keep = new List<VehicleKeep>();

		/// <summary>
		/// Only what this bone and those below it carry is built, but for <see cref="KeepNot"/> and those below them: a part of a
		/// gun that turns on its own. Null: everything.
		/// </summary>
		public string KeepUnder;
		/// <summary>For <see cref="KeepUnder"/>: the model's root, whatever it's called.</summary>
		public const string Root = "*";
		public readonly List<string> KeepNot = new List<string>();

		/// <summary>
		/// A helicopter's rotor bones (main first): they spin, and no collision is built from what they carry (the body
		/// collides as convex pieces of the rest, cut along its length).
		/// </summary>
		public readonly List<string> Rotors = new List<string>();

		/// <summary>The .parts' game rig (a walker's tpp_walkergear.frig): its model is built with the rig's clips (<see cref="MotionCatalog"/>).</summary>
		public string GameRig;
		/// <summary>The motion set (MotionCatalog) its clips come from, by name; null: the one its model's code picks.</summary>
		public string MotionSet;

		/// <summary>True for a tracked vehicle (a tank: a single wheel on every axle).</summary>
		public bool Tracked => Wheels.Count > 0 && Wheels.GroupBy( w => w.Axle ).All( g => g.Count() == 1 );

		/// <summary>Peak engine power, horsepower (torque times speed over the curve).</summary>
		public float Horsepower
		{
			get
			{
				float best = 0f;
				for ( int i = 0; i < Math.Min( EngineRpm.Length, EngineTorque.Length ); i++ ) best = Math.Max( best, EngineTorque[i] * EngineRpm[i] / 7121f );
				return best;
			}
		}

		public override string ToString() => $"{Id} ({Code}): {Mass:0} kg, {Wheels.Count} wheels on {Wheels.Select( w => w.Axle ).Distinct().Count()} axles{( Tracked ? " (tracked)" : "" )}, "
			+ $"{Horsepower:0} hp, {Weapons.Count + Attachments.Sum( a => a.Weapons.Count )} weapons, {Attachments.Count} attachments, {Effects.Count} effects, {Boxes.Count} boxes";
	}

	/// <summary>
	/// The Phantom Pain's drivable vehicles (stage 6): every body under /Assets/tpp/level_asset/vehicle/veh_rl_*.fox2,
	/// read with the files its .parts names. Engine-neutral; never throws for missing data (see <see cref="VehicleDef.Problems"/>).
	/// </summary>
	public static class VehicleCatalog
	{
		const string BodyFolder = "/Assets/tpp/level_asset/vehicle/veh_rl_";

		/// <summary>Builds every vehicle. <paramref name="read"/> reads a game file by path (null when missing).</summary>
		public static List<VehicleDef> Build( PackageIndex packages, Func<string, byte[]> read )
		{
			var list = new List<VehicleDef>();
			var bodies = packages.WithExtension( "fox2" ).Where( f => f.Named && f.Path.StartsWith( BodyFolder, StringComparison.OrdinalIgnoreCase ) && !f.Path.EndsWith( "_block.fox2", StringComparison.OrdinalIgnoreCase ) )
				.Select( f => f.Path ).Distinct( StringComparer.OrdinalIgnoreCase ).OrderBy( p => p, StringComparer.OrdinalIgnoreCase );
			foreach ( var path in bodies )
			{
				var def = Read( path, read );
				if ( def != null ) list.Add( def );
			}
			return list;
		}

		/// <summary>
		/// The helicopters: the UTH-66 Blackfoot (the Diamond Dogs' Pequod, uth0_main0_def.parts) and the HP-48 Krokodil (the
		/// enemy's, sbh0_main0_ene_v00.parts), as their TppHeli2Parameter files name their bodies. Their flight and the rest
		/// are in the executable, not the files; the bones the files don't name are added by hand.
		/// </summary>
		public static List<VehicleDef> Helicopters( Func<string, byte[]> read )
		{
			var list = new List<VehicleDef>();
			foreach ( var (id, parts, rotors, bones) in new[]
			{
				("support_heli", "/Assets/tpp/parts/mecha/uth/uth0_main0_def.parts", new[] { "SKL_001_ROTER", "SKL_003_RROTER" },
					new[] { "SKL_014_LDOORL", "SKL_015_LDOORR", "SKL_016_TIREL", "SKL_017_TIRER", "SKL_008_LGHBA" }),
				("enemy_heli", "/Assets/tpp/parts/mecha/sbh/sbh0_main0_ene_v00.parts", new[] { "SKL_003_MAINROTOR", "SKL_005_SUBROTIN", "SKL_006_SUBROTOUT" },
					new[] { "SKL_001_GUNBASE", "SKL_002_GUN", "SKL_007_LUPDOOR", "SKL_008_LLWDOOR", "SKL_010_RUPDOOR", "SKL_011_RLWDOOR",
						"SKL_013_LLIGHT", "SKL_014_RLIGHT", "SKL_017_TIREL", "SKL_018_TIRER", "SKL_019_TIREB", "SKL_020_SPOT" }),
			} )
			{
				var def = new VehicleDef { Id = id, PartsFile = parts };
				int at = parts.IndexOf( "/mecha/", StringComparison.OrdinalIgnoreCase );
				def.Code = parts.Substring( at + 7 ).Split( '/' )[0];
				def.Rotors.AddRange( rotors );
				def.Bones.AddRange( rotors );
				def.Bones.AddRange( bones );
				ReadParts( def, read );
				if ( def.ModelFile != null ) list.Add( def );
			}
			return list;
		}

		/// <summary>
		/// The walkers (stage 6): the Walker Gear (the enemy's TppCommonWalkerGear2, mgm1_main0_def.parts) and the D-Walker
		/// (the buddy's TppWalkerGear2, the same body), on their rig. Their pieces (guns, head, arm, shields) are fitted by
		/// the prefab from the walkers' level files' extraPartsFiles.
		/// </summary>
		public static List<VehicleDef> Walkers( Func<string, byte[]> read )
		{
			var list = new List<VehicleDef>();
			foreach ( var id in new[] { "walker_gear", "d_walker" } )
			{
				var def = new VehicleDef { Id = id, Code = "mgm", PartsFile = "/Assets/tpp/parts/mecha/mgm/mgm1_main0_def.parts" };
				def.Bones.AddRange( new[] { "SKL_000_ROOT", "SKL_001_BODY", "SKL_002_HEAD", "SKL_012_RSHAND", "SKL_022_LSHAND" } );
				ReadParts( def, read );
				if ( def.ModelFile != null ) list.Add( def );
			}
			return list;
		}

		/// <summary>
		/// D-Horse (stage 6), as the buddy files have it (buddy_horse2_00.fox2 ... _05: TppHorse2 with these parts): the
		/// plain horse and its other coats. Its clips come from <see cref="MotionSet"/> (MotionCatalog "tpp_dhorse").
		/// </summary>
		public static List<VehicleDef> Horses( Func<string, byte[]> read )
		{
			var list = new List<VehicleDef>();
			foreach ( var (id, parts) in new[] { ("d_horse", "hrs0_main0_def_v00"), ("d_horse_2", "hrs2_main0_def_v00"), ("d_horse_3", "hrs3_main0_def_v00"),
				("d_horse_4", "hrs4_main0_def_v00"), ("d_horse_5", "hrs5_main1_def_v00") } )
			{
				var def = new VehicleDef { Id = id, Code = "hrs", PartsFile = "/Assets/tpp/parts/chara/hrs/" + parts + ".parts", MotionSet = "tpp_dhorse" };
				ReadParts( def, read );
				if ( def.ModelFile != null ) list.Add( def );
			}
			return list;
		}

		static FoxDataSet Data( string path, Func<string, byte[]> read, List<string> problems )
		{
			if ( string.IsNullOrEmpty( path ) ) return null;
			var bytes = read( path );
			if ( bytes == null ) { problems.Add( $"{path} not found" ); return null; }
			try
			{
				return FoxDataSet.Read( bytes );
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException )
			{
				problems.Add( $"{path} couldn't be read: {e.Message}" );
				return null;
			}
		}

		/// <summary>One vehicle from its body file; null when the file holds no body.</summary>
		public static VehicleDef Read( string bodyPath, Func<string, byte[]> read )
		{
			var problems = new List<string>();
			var set = Data( bodyPath, read, problems );
			var body = set?.FirstOfClass( "TppVehicle2BodyData" );
			if ( body == null ) return null;
			var def = new VehicleDef
			{
				BodyFile = bodyPath,
				Id = Path.GetFileNameWithoutExtension( bodyPath ).Substring( "veh_rl_".Length ),
				TypeIndex = Convert.ToInt32( body.Get( "vehicleTypeIndex" )?.First ?? 0 ),
				BodyImpl = Convert.ToInt32( body.Get( "bodyImplTypeIndex" )?.First ?? 0 ),
				PartsFile = body.GetString( "partsFile" ),
			};
			def.Problems.AddRange( problems );
			foreach ( var weapon in body.GetEntities( "weaponParams" ) ) def.Weapons.Add( Weapon( weapon ) );
			foreach ( var entity in set.OfClass( "TppVehicle2AttachmentData" ) )
			{
				var attachment = new VehicleAttachment
				{
					Name = entity.Name,
					PartsFile = entity.GetString( "attachmentFile" ),
					BodyPoint = entity.GetString( "bodyCnpName" ),
					Bone = entity.GetString( "attachmentBoneName" ),
				};
				foreach ( var weapon in entity.GetEntities( "weaponParams" ) ) attachment.Weapons.Add( Weapon( weapon ) );
				var parts = Data( attachment.PartsFile, read, def.Problems )?.FirstOfClass( "ModelDescription" );
				attachment.ModelFile = parts?.GetString( "modelFile" );
				attachment.ConnectFile = parts?.GetString( "connectPointFile" );
				def.Attachments.Add( attachment );
			}
			def.SoundBank = set.FirstOfClass( "SoundPackage" )?.GetString( "soundDataFile" );
			foreach ( var ui in set.OfClass( "UiGraphEntry" ) ) def.Sights.AddRange( ui.GetStrings( "rawFiles" ) );

			if ( def.PartsFile != null )
			{
				int at = def.PartsFile.IndexOf( "/mecha/", StringComparison.OrdinalIgnoreCase );
				if ( at >= 0 ) def.Code = def.PartsFile.Substring( at + 7 ).Split( '/' )[0];
			}
			ReadParts( def, read );
			foreach ( var weapon in def.Weapons.Concat( def.Attachments.SelectMany( a => a.Weapons ) ) )
			{
				if ( string.IsNullOrEmpty( weapon.WeaponFile ) ) continue;
				var model = Data( weapon.WeaponFile, read, def.Problems )?.FirstOfClass( "ModelDescription" );
				weapon.ModelFile = NullIfEmpty( model?.GetString( "modelFile" ) );
				weapon.ConnectFile = NullIfEmpty( model?.GetString( "connectPointFile" ) );
			}
			ReadPhysics( def, read );
			ReadVehicle( def, read );
			return def;
		}

		static VehicleWeapon Weapon( FoxDataEntity entity ) => new VehicleWeapon
		{
			AttackId = entity.GetString( "attackId" ),
			EquipId = NullIfEmpty( entity.GetString( "equipId" ) ),
			BulletId = entity.GetString( "bulletId" ),
			ImplType = Convert.ToInt32( entity.Get( "weaponImplTypeIndex" )?.First ?? 0 ),
			FireInterval = entity.GetValue( "fireInterval", 0f ),
			WeaponFile = NullIfEmpty( entity.GetString( "weaponFile" ) ),
			OwnerPoint = NullIfEmpty( entity.GetString( "ownerCnpName" ) ),
			WeaponBone = NullIfEmpty( entity.GetString( "weaponBoneName" ) ),
			TurretBone = NullIfEmpty( entity.GetString( "turretBoneName" ) ),
			BarrelBone = NullIfEmpty( entity.GetString( "barrelBoneName" ) ),
			MinPitch = entity.GetValue( "minPitch", 0f ),
			MaxPitch = entity.GetValue( "maxPitch", 0f ),
			TurnSpeed = entity.GetValue( "rotSpeed", 0f ),
		};

		static string NullIfEmpty( string text ) => string.IsNullOrEmpty( text ) ? null : text;

		static void ReadParts( VehicleDef def, Func<string, byte[]> read )
		{
			var set = Data( def.PartsFile, read, def.Problems );
			if ( set == null ) return;
			foreach ( var entity in set.Entities )
			{
				switch ( entity.ClassName )
				{
					case "ModelDescription":
						def.ModelFile ??= entity.GetString( "modelFile" );
						def.ConnectFile ??= NullIfEmpty( entity.GetString( "connectPointFile" ) );
						def.GameRig ??= NullIfEmpty( entity.GetString( "gameRigFile" ) );
						break;
					case "PhysicsDescription": def.PhysicsFile ??= entity.GetString( "physicsFile" ); break;
					case "VehicleDescription": def.VehicleFile ??= entity.GetString( "vehicleFile" ); break;
					case "SoundDescription": def.SoundFile ??= entity.GetString( "soundFile" ); break;
					case "FoxTargetDescription": def.TargetFile ??= entity.GetString( "targetFile" ); break;
					case "EffectDescription":
					{
						// By name, else by file (the helicopters' .parts point at the .vfx)
						var effect = new VehicleEffect { Part = entity.GetString( "partName" ), Effect = NullIfEmpty( entity.GetString( "effectFileFromVfxFileLoader" ) ) };
						if ( effect.Effect == null && NullIfEmpty( entity.GetString( "effectFileFromFilePtr" ) ) is { } vfx ) effect.Effect = Path.GetFileNameWithoutExtension( vfx );
						var points = entity.GetStrings( "connectDestinationCnpNames" );
						var offsets = entity.Get( "offsetCnpPositions" );
						for ( int i = 0; i < points.Count; i++ )
							effect.Points.Add( (points[i], offsets != null && i < offsets.Count && offsets.Values[i] is Vector3 v ? v : Vector3.Zero) );
						if ( effect.Effect != null ) def.Effects.Add( effect );
						break;
					}
				}
			}
		}

		static void ReadPhysics( VehicleDef def, Func<string, byte[]> read )
		{
			var set = Data( def.PhysicsFile, read, def.Problems );
			if ( set == null ) return;
			var body = set.FirstOfClass( "PhRigidBodyParam" );
			if ( body != null )
			{
				def.Mass = body.GetValue( "mass", 0f );
				def.CentreOfMass = body.GetValue( "centerOfMassOffset", Vector3.Zero );
				def.MaxSpeed = body.GetValue( "maxLinearVelocity", 0f );
				def.MaxTurn = body.GetValue( "maxAngularVelocity", 0f );
			}
			foreach ( var shape in set.OfClass( "PhPrimitiveShapeParam" ) )
			{
				if ( Convert.ToInt32( shape.Get( "type" )?.First ?? 0 ) != 3 ) continue;
				def.Boxes.Add( new VehicleBox
				{
					Centre = shape.GetValue( "offset", Vector3.Zero ),
					Size = shape.GetValue( "size", Vector3.Zero ) * 2f,
					Rotation = shape.GetValue( "rotation", Quaternion.Identity ),
				} );
			}
		}

		static void ReadVehicle( VehicleDef def, Func<string, byte[]> read )
		{
			var set = Data( def.VehicleFile, read, def.Problems );
			if ( set == null ) return;
			var axles = set.OfClass( "PhxVehicleAxis" ).ToList();
			var engine = set.FirstOfClass( "PhxVehicleNormalEngine" );
			var shares = engine?.Get( "torqueDistributions" )?.Values.OfType<float>().ToArray() ?? Array.Empty<float>();
			for ( int a = 0; a < axles.Count; a++ )
			{
				var axle = axles[a];
				var param = axle.GetEntity( "vehicleAxisParam" );
				var wheel = axle.GetEntity( "wheelConstraintParam" );
				foreach ( var unit in axle.GetEntities( "wheelAssociationUnitParams" ) )
				{
					def.Wheels.Add( new VehicleWheel
					{
						Bone = unit.GetString( "boneName" ),
						Axle = a,
						Offset = wheel?.GetValue( "wheelPositionOffset", Vector3.Zero ) ?? Vector3.Zero,
						Radius = wheel?.GetValue( "radius", 0.4f ) ?? 0.4f,
						SuspensionLength = wheel?.GetValue( "suspensionLength", 0.3f ) ?? 0.3f,
						MaxSuspensionForce = wheel?.GetValue( "maxSuspensionForce", 1f ) ?? 1f,
						DampingElong = wheel?.GetValue( "dampingFactorElong", 0.02f ) ?? 0.02f,
						DampingCompress = wheel?.GetValue( "dampingFactorCompress", 0.003f ) ?? 0.003f,
						Friction = wheel?.GetValue( "friction", 1f ) ?? 1f,
						Restitution = wheel?.GetValue( "restitution", 0.1f ) ?? 0.1f,
						Inertia = wheel?.GetValue( "inertia", 1f ) ?? 1f,
						MaxBrakeTorque = param?.GetValue( "maxBreakTorque", 0f ) ?? 0f,
						Differential = param?.GetValue( "useDifferential", false ) ?? false,
						TorqueShare = a < shares.Length ? shares[a] : 0f,
					} );
				}
			}
			var curve = engine?.GetEntity( "vehicleNormalEngineParam" );
			if ( curve != null )
			{
				def.EngineRpm = curve.Get( "specPointAngularVelocity" )?.Values.OfType<float>().ToArray() ?? Array.Empty<float>();
				def.EngineTorque = curve.Get( "specPointTorque" )?.Values.OfType<float>().ToArray() ?? Array.Empty<float>();
				def.EngineBrake = curve.Get( "specPointBreakTorque" )?.Values.OfType<float>().ToArray() ?? Array.Empty<float>();
			}
		}

		/// <summary>
		/// Names a model's bones from the names the vehicle's files mention (wheels, turrets, barrels): the model stores
		/// hashes only. Returns name by bone index for those it knows.
		/// </summary>
		public static Dictionary<int, string> NameBones( FmdlFile model, IEnumerable<string> candidates )
		{
			var byHash = new Dictionary<ulong, string>();
			foreach ( var name in candidates )
				if ( !string.IsNullOrEmpty( name ) ) byHash[FmdlNames.Hash( name ) & 0xFFFFFFFFFFFFUL] = name;
			var names = new Dictionary<int, string>();
			for ( int b = 0; b < model.Bones.Count; b++ )
				if ( byHash.TryGetValue( model.Bones[b].NameHash & 0xFFFFFFFFFFFFUL, out var name ) ) names[b] = name;
			return names;
		}

		/// <summary>Every bone name a vehicle's files mention.</summary>
		/// <summary>The M276, the anti-aircraft gun of the bases and of Camp Omega: its turret, the cradle its seat and gun sit in, and its barrels.</summary>
		public const string GunTurret = "SKL_001_TURRET", GunCradle = "SKL_004_SEAT", GunBarrels = "SKL_005_GGUN";

		/// <summary>
		/// The M276 as a vehicle that stands still. <paramref name="part"/>: null for all of it, or what only turns as one
		/// ("base", "turret", "cradle"), for collision that turns with it. The barrels are in none: they'd push people about.
		/// </summary>
		public static VehicleDef AntiAirGun( string part = null )
		{
			const string model = "/Assets/tpp/mecha/nad/Scenes/nad0_main0_def";
			var def = new VehicleDef { Id = MapPlacements.AntiAirGun + ( part == null ? "" : "_" + part ), Code = "nad", ModelFile = model + ".fmdl", ConnectFile = model + ".fcnp", Mass = 1500f };
			def.Bones.AddRange( new[] { GunTurret, GunCradle, GunBarrels } );
			switch ( part )
			{
				case "base": def.KeepUnder = "SKL_000_ROOT"; def.KeepNot.Add( GunTurret ); break;
				case "turret": def.KeepUnder = GunTurret; def.KeepNot.Add( GunCradle ); break;
				case "cradle": def.KeepUnder = GunCradle; def.KeepNot.Add( GunBarrels ); break;
			}
			return def;
		}

		/// <summary>A mortar: its tube on the ball of its base plate, and the legs hinged on the tube. A mounted machine gun: what turns on its tripod, and the gun itself.</summary>
		public const string MortarTube = "SKL_001_UNDER", MortarLegs = "SKL_002_LEGS", MountTurret = "SKL_004_GUNBASE", MountGun = "SKL_010_GUN";

		/// <summary>The parts of each thing that stands still and is manned, and the bone each turns with (null: it stands).</summary>
		public static (string Part, string Bone)[] EmplacementParts( string id ) => id switch
		{
			MapPlacements.AntiAirGun => new[] { ("base", null), ("turret", GunTurret), ("cradle", GunCradle) },
			MapPlacements.Mortar => new[] { ("base", (string)null), ("tube", MortarTube), ("legs", MortarLegs) },
			_ => new[] { ("base", (string)null), ("turret", MountTurret) },
		};

		/// <summary>
		/// What stands still and is manned, as a vehicle: the M276, the bases' mortar, and their machine guns on a tripod (the
		/// Soviets' and the West's). <paramref name="part"/> as for <see cref="AntiAirGun"/>.
		/// </summary>
		public static VehicleDef Emplacement( string id, string part = null )
		{
			if ( id == MapPlacements.AntiAirGun ) return AntiAirGun( part );
			bool mortar = id == MapPlacements.Mortar;
			string model = "/Assets/tpp/weapon/hew/Scenes/" + (mortar ? "hw00_main0_def" : id == MapPlacements.GunEast ? "hw03_tpod0_def" : "hw01_tpod0_def");
			var def = new VehicleDef { Id = id + ( part == null ? "" : "_" + part ), Code = "hew", ModelFile = model + ".fmdl", ConnectFile = model + ".fcnp", Mass = 500f };
			def.Bones.AddRange( mortar ? new[] { MortarTube, MortarLegs } : new[] { MountTurret } );
			switch ( part )
			{
				case "base": def.KeepUnder = VehicleDef.Root; def.KeepNot.Add( mortar ? MortarTube : MountTurret ); break;
				case "tube": def.KeepUnder = MortarTube; def.KeepNot.Add( MortarLegs ); break;
				case "legs": def.KeepUnder = MortarLegs; break;
				case "turret": def.KeepUnder = MountTurret; break;
			}
			return def;
		}

		/// <summary>The machine gun on such a tripod (<see cref="MapPlacements.GunEast"/>, <see cref="MapPlacements.GunWest"/>); null for what has none.</summary>
		public static VehicleDef EmplacementGun( string id )
		{
			if ( id is not (MapPlacements.GunEast or MapPlacements.GunWest) ) return null;
			string model = "/Assets/tpp/weapon/hew/Scenes/" + (id == MapPlacements.GunEast ? "hw03_main0_def" : "hw01_main0_def");
			var def = new VehicleDef { Id = id + "_gun", Code = "hew", ModelFile = model + ".fmdl", ConnectFile = model + ".fcnp", Mass = 50f };
			def.Bones.Add( MountGun );
			return def;
		}

		public static IEnumerable<string> BoneNames( VehicleDef def )
		{
			foreach ( var bone in def.Bones ) yield return bone;
			foreach ( var wheel in def.Wheels ) yield return wheel.Bone;
			foreach ( var weapon in def.Weapons.Concat( def.Attachments.SelectMany( a => a.Weapons ) ) )
			{
				yield return weapon.TurretBone;
				yield return weapon.BarrelBone;
				yield return weapon.WeaponBone;
			}
			yield return "SKL_000_ROOT";
			yield return "SKL_001_TURRET";
			yield return "SKL_002_BARREL";
		}
	}
}
