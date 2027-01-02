using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// Offline checks of The Phantom Pain's vehicles (stage 6). Enabled with VEHICLES=1 (GAME=tpp).
///   VEHICLES=1          every body (VehicleCatalog): parts, mass, wheels and their bones in the model, engine curve,
///                       weapons (their bullet, attack and blast rows, a separate gun's model), attachments (their
///                       bones and points), effects, and the model's bones and connection points
///   VEHICLES_ONLY=text  only vehicles whose id contains the text
///   VEHICLES_BODIES=dir each vehicle's body as OBJ (s&amp;box units, as the mount stands it; a walker in its idle's first frame)
///                       with its seat points in &lt;id&gt;.txt, to put posed crew in (POSE=1 POSE_CLIP=core#sit_drive ...).
///                       Never into the project
/// </summary>
public static class VehicleProbe
{
	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "VEHICLES" ) != "1" || game != "tpp" ) return 0;
		var only = Environment.GetEnvironmentVariable( "VEHICLES_ONLY" );
		var packages = PackageScanner.Build( index, null, out _ );
		byte[] Read( string path )
		{
			if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
			return index.TryGet( path, out var location ) ? location.Read() : null;
		}
		int failures = 0;
		void Fail( string message ) { failures++; Console.WriteLine( $"{game}: vehicles: ! {message}" ); }

		var vehicles = VehicleCatalog.Build( packages, Read );
		var tables = WeaponTables.Read( Read );
		string Row( object[] row ) => row == null ? "none" : string.Join( ", ", row.Select( v => v?.ToString() ?? "nil" ) );
		// VEHICLES_ROWS=a,b: these ids' bullet, blast and attack rows (helicopter weapons, which no .veh names)
		foreach ( var id in ( Environment.GetEnvironmentVariable( "VEHICLES_ROWS" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
			Console.WriteLine( $"{game}: vehicles: rows {id}: bullet {Row( tables.Row( "bullet", id ) )} | blast {Row( tables.Blasts.TryGetValue( id, out var bl ) ? bl : null )} | attack {Row( tables.Damage.TryGetValue( id, out var at ) ? at : null )}" );
		// VEHICLES_ROWFIND=a,b: every bullet, blast and attack id containing one of the texts (case ignored)
		foreach ( var text in ( Environment.GetEnvironmentVariable( "VEHICLES_ROWFIND" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			bool Has( string id ) => id.Contains( text, StringComparison.OrdinalIgnoreCase );
			var bullets = tables.PartRows.TryGetValue( "bullet", out var b ) ? b.Keys.Where( Has ) : Enumerable.Empty<string>();
			Console.WriteLine( $"{game}: vehicles: rows with {text}: bullet {string.Join( " ", bullets )} | blast {string.Join( " ", tables.Blasts.Keys.Where( Has ) )} | attack {string.Join( " ", tables.Damage.Keys.Where( Has ) )}" );
		}
		// VEHICLES_MODEL=a.fmdl[|b.fcnp];...: a model's bones (named from VEHICLES_NAMES=a,b and SKL_nnn_WORD guesses for
		// VEHICLES_WORDS=w1,w2) and its connection points, for bodies no .veh describes (the helicopters)
		foreach ( var spec in ( Environment.GetEnvironmentVariable( "VEHICLES_MODEL" ) ?? "" ).Split( ';', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var parts = spec.Split( '|' );
			if ( Read( parts[0] ) is not { } data ) { Fail( $"{parts[0]}: not found" ); continue; }
			var model = FmdlFile.Read( data, FmdlNames.CreateDefault() );
			var points = parts.Length > 1 && Read( parts[1] ) is { } c ? ConnectPointFile.Read( c ) : null;
			var candidates = new List<string>( ( Environment.GetEnvironmentVariable( "VEHICLES_NAMES" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) );
			candidates.Add( "SKL_000_ROOT" );
			if ( points != null ) candidates.AddRange( points.Points.Select( p => p.Parent ).Where( n => n != null ) );
			foreach ( var word in ( Environment.GetEnvironmentVariable( "VEHICLES_WORDS" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
				for ( int n = 0; n < 60; n++ ) candidates.Add( $"SKL_{n:000}_{word}" );
			var named = VehicleCatalog.NameBones( model, candidates );
			Console.WriteLine( $"{game}: vehicles: model {parts[0]}: {model.Bones.Count} bones, {model.Meshes.Count} meshes" );
			for ( int b = 0; b < model.Bones.Count; b++ )
				Console.WriteLine( $"      bone {b} {( named.TryGetValue( b, out var bn ) ? bn : model.Bones[b].NameHash.ToString( "x12" ) )} parent {model.Bones[b].Parent} at {model.Bones[b].WorldPosition}" );
			foreach ( var p in points?.Points ?? new List<ConnectPoint>() ) Console.WriteLine( $"      cnp {p.Name} on {p.Parent} at {p.Translation} rot {p.Rotation}" );
		}
		Console.WriteLine( $"{game}: vehicles: {vehicles.Count} bodies" );
		var fmdlNames = FmdlNames.CreateDefault();
		foreach ( var def in vehicles )
		{
			if ( only != null && !def.Id.Contains( only, StringComparison.OrdinalIgnoreCase ) ) continue;
			Console.WriteLine( $"{game}: vehicles: {def}" );
			foreach ( var problem in def.Problems ) Fail( $"{def.Id}: {problem}" );
			Console.WriteLine( $"    parts {def.PartsFile}\n    model {def.ModelFile}, cnp {def.ConnectFile}\n    ph {def.PhysicsFile}, veh {def.VehicleFile}, sound {def.SoundBank}" );
			Console.WriteLine( $"    centre of mass {def.CentreOfMass}, top {def.MaxSpeed} m/s, {def.MaxTurn} deg/s; engine rpm {string.Join( "/", def.EngineRpm )} torque {string.Join( "/", def.EngineTorque )}" );
			foreach ( var box in def.Boxes ) Console.WriteLine( $"    box {box.Centre} size {box.Size} rot {box.Rotation}" );
			foreach ( var w in def.Weapons.Concat( def.Attachments.SelectMany( a => a.Weapons ) ) )
			{
				Console.WriteLine( $"    weapon {w}" );
				var bullet = tables.Row( "bullet", w.BulletId );
				Console.WriteLine( $"      bullet {Row( bullet )}" );
				Console.WriteLine( $"      attack {Row( w.AttackId != null && tables.Damage.TryGetValue( w.AttackId, out var hit ) ? hit : null )}" );
				if ( bullet != null && bullet.Length > 10 && bullet[10] is string blast ) Console.WriteLine( $"      blast {Row( tables.Blasts.TryGetValue( blast, out var b ) ? b : null )}" );
				if ( w.EquipId != null ) Console.WriteLine( $"      equip {w.EquipId}" );
				if ( w.ModelFile != null ) Console.WriteLine( $"      gun model {w.ModelFile}, cnp {w.ConnectFile}" );
			}
			foreach ( var a in def.Attachments )
			{
				Console.WriteLine( $"    attachment {a.Name}: {a.ModelFile} at {a.BodyPoint}{( a.Bone != null ? " bone " + a.Bone : "" )}" );
				foreach ( var w in a.Weapons ) Console.WriteLine( $"      weapon {w}" );
			}
			foreach ( var e in def.Effects ) Console.WriteLine( $"    effect {e.Part}: {e.Effect} at {string.Join( ", ", e.Points.Select( p => p.Point ) )}" );
			if ( def.Sights.Count > 0 ) Console.WriteLine( $"    sights {string.Join( ", ", def.Sights.Select( System.IO.Path.GetFileName ) )}" );

			// Fitted turrets and pods: their bones named the same way, and their points
			foreach ( var a in def.Attachments )
			{
				if ( a.ModelFile == null || Read( a.ModelFile ) is not { } fitData ) continue;
				var fitModel = FmdlFile.Read( fitData, fmdlNames );
				var fitDef = new VehicleDef { Id = a.Name, ModelFile = a.ModelFile, ConnectFile = a.ConnectFile };
				fitDef.Weapons.AddRange( a.Weapons );
				var fitPoints = a.ConnectFile != null && Read( a.ConnectFile ) is { } fc ? ConnectPointFile.Read( fc ) : null;
				var fitNames = VehicleCatalog.NameBones( fitModel, VehicleCatalog.BoneNames( fitDef ).Concat( fitPoints?.Points.Select( p => p.Parent ).Where( n => n != null ) ?? Enumerable.Empty<string>() ) );
				for ( int b = 0; b < fitModel.Bones.Count; b++ )
					Console.WriteLine( $"      fitted bone {b} {( fitNames.TryGetValue( b, out var fn ) ? fn : fitModel.Bones[b].NameHash.ToString( "x12" ) )} parent {fitModel.Bones[b].Parent} at {fitModel.Bones[b].WorldPosition}" );
				foreach ( var p in fitPoints?.Points ?? new List<ConnectPoint>() ) Console.WriteLine( $"      fitted cnp {p.Name} on {p.Parent} at {p.Translation}" );
			}

			// The model: bones named from the vehicle's files, the wheels found
			var data = def.ModelFile != null ? Read( def.ModelFile ) : null;
			if ( data == null ) { Fail( $"{def.Id}: model {def.ModelFile} not found" ); continue; }
			var model = FmdlFile.Read( data, fmdlNames );
			var named = VehicleCatalog.NameBones( model, VehicleCatalog.BoneNames( def ) );
			for ( int b = 0; b < model.Bones.Count; b++ )
			{
				var bone = model.Bones[b];
				Console.WriteLine( $"    bone {b} {( named.TryGetValue( b, out var n ) ? n : bone.Name ?? bone.NameHash.ToString( "x12" ) )} parent {bone.Parent} at {bone.WorldPosition}" );
			}
			foreach ( var wheel in def.Wheels )
			{
				int bone = named.FirstOrDefault( p => p.Value == wheel.Bone, new KeyValuePair<int, string>( -1, null ) ).Key;
				Console.WriteLine( $"    wheel {wheel.Bone} axle {wheel.Axle} {( bone >= 0 ? $"bone {bone} at {model.Bones[bone].WorldPosition}" : "NOT IN MODEL" )} r {wheel.Radius} susp {wheel.SuspensionLength} force {wheel.MaxSuspensionForce} friction {wheel.Friction} brake {wheel.MaxBrakeTorque} share {wheel.TorqueShare}" );
				if ( bone < 0 ) Fail( $"{def.Id}: wheel bone {wheel.Bone} isn't in the model" );
			}
			foreach ( var w in def.Weapons.Concat( def.Attachments.SelectMany( a => a.Weapons ) ) )
				foreach ( var bone in new[] { w.TurretBone, w.BarrelBone } )
					if ( bone != null && !named.ContainsValue( bone ) ) Console.WriteLine( $"    (weapon bone {bone} not in the body model)" );

			if ( def.ConnectFile != null && Read( def.ConnectFile ) is { } cnp )
			{
				var points = ConnectPointFile.Read( cnp );
				foreach ( var p in points.Points ) Console.WriteLine( $"    cnp {p.Name} on {p.Parent ?? p.ParentHash.ToString( "x8" )} at {p.Translation} rot {p.Rotation}" );
			}
		}

		// The anti-aircraft gun: its bones and points, its rows, and each part's hulls, which together cover all but the barrels
		{
			var def = VehicleCatalog.AntiAirGun();
			var model = Read( def.ModelFile ) is { } bytes ? FmdlFile.Read( bytes, fmdlNames ) : null;
			if ( model == null ) Fail( $"{def.Id}: model {def.ModelFile} not found" );
			else
			{
				var named = VehicleCatalog.NameBones( model, VehicleCatalog.BoneNames( def ) );
				foreach ( var bone in def.Bones ) if ( !named.ContainsValue( bone ) ) Fail( $"{def.Id}: bone {bone} isn't in {def.ModelFile}" );
				var points = Read( def.ConnectFile ) is { } cnp ? ConnectPointFile.Read( cnp ) : null;
				foreach ( var name in new[] { "CNP_ppos_a", "CNP_mzf_20mm", "CNP_REAR_SIGHT", "CNP_dmg_large0" } ) if ( points?.Points.Any( p => p.Name == name ) != true ) Fail( $"{def.Id}: no {name}" );
				if ( tables.Row( "bullet", "BL_Nad0" ) is null || !tables.Damage.ContainsKey( "ATK_Nad0" ) ) Fail( $"{def.Id}: no bullet or attack row" );
				var builder = new CharacterBuilder( packages, new FormVariationLibrary( index, packages ), FmdlNames.CreateDefault() );
				foreach ( var part in new[] { "base", "turret", "cradle" } )
				{
					var recipe = new CharacterRecipe { Id = def.Id, Group = "Vehicles", Source = def.ModelFile };
					recipe.Models.Add( def.ModelFile );
					var hulls = PieceHulls.ForVehicle( VehicleCatalog.AntiAirGun( part ), builder.Build( recipe ) );
					var all = hulls.SelectMany( h => h ).DefaultIfEmpty().ToList();
					var (min, max) = (all.Aggregate( System.Numerics.Vector3.Min ), all.Aggregate( System.Numerics.Vector3.Max ));
					Console.WriteLine( $"{game}: vehicles: {def.Id} {part}: {hulls.Count} hulls, {min:0} to {max:0}" );
					if ( hulls.Count == 0 ) Fail( $"{def.Id}: nothing solid in its {part}" );
				}
			}
		}

		// The bases' mortar and machine guns: their bones and points, their rows, each part's hulls, what is drawn of the gun, and the round
		foreach ( var id in game == "tpp" ? new[] { MapPlacements.Mortar, MapPlacements.GunEast, MapPlacements.GunWest } : Array.Empty<string>() )
		{
			bool mortar = id == MapPlacements.Mortar;
			var builder = new CharacterBuilder( packages, new FormVariationLibrary( index, packages ), FmdlNames.CreateDefault() );
			foreach ( var (def, wanted) in new[] { (VehicleCatalog.Emplacement( id ), mortar ? new[] { "CNP_MUZZLE_FLASH" } : new[] { "CNP_awp_a" }), (VehicleCatalog.EmplacementGun( id ), new[] { "CNP_MUZZLE_FLASH", "CNP_REAR_SIGHT" }) } )
			{
				if ( def == null ) continue;
				var model = Read( def.ModelFile ) is { } bytes ? FmdlFile.Read( bytes, fmdlNames ) : null;
				if ( model == null ) { Fail( $"{def.Id}: model {def.ModelFile} not found" ); continue; }
				var named = VehicleCatalog.NameBones( model, VehicleCatalog.BoneNames( def ) );
				foreach ( var bone in mortar ? def.Bones.Append( "SKL_000_ROOT" ) : def.Bones ) if ( !named.ContainsValue( bone ) ) Fail( $"{def.Id}: bone {bone} isn't in {def.ModelFile}" );
				var points = Read( def.ConnectFile ) is { } cnp ? ConnectPointFile.Read( cnp ) : null;
				foreach ( var name in wanted ) if ( points?.Points.Any( p => p.Name == name ) != true ) Fail( $"{def.Id}: no {name}" );
				var recipe = new CharacterRecipe { Id = def.Id, Group = "Vehicles", Source = def.ModelFile };
				recipe.Models.Add( def.ModelFile );
				var built = builder.Build( recipe );
				foreach ( var batch in built.Batches )
				{
					var (low, high) = (batch.Mesh.Positions.Aggregate( System.Numerics.Vector3.Min ), batch.Mesh.Positions.Aggregate( System.Numerics.Vector3.Max ));
					Console.WriteLine( $"{game}: vehicles: {def.Id}: {(batch.DrawnByDefault ? "drawn" : "hidden")} {batch.Mesh.Positions.Count} points, {low:0} to {high:0}" );
				}
				if ( def.Id != id ) continue;
				foreach ( var (part, _) in VehicleCatalog.EmplacementParts( id ) )
				{
					var hulls = PieceHulls.ForVehicle( VehicleCatalog.Emplacement( id, part ), built );
					var all = hulls.SelectMany( h => h ).DefaultIfEmpty().ToList();
					Console.WriteLine( $"{game}: vehicles: {id} {part}: {hulls.Count} hulls, {all.Aggregate( System.Numerics.Vector3.Min ):0.0} to {all.Aggregate( System.Numerics.Vector3.Max ):0.0}" );
					if ( hulls.Count == 0 ) Fail( $"{id}: nothing solid in its {part}" );
				}
			}
			string bullet = mortar ? "BL_Mortar" : "BL_Turret", attack = mortar ? "ATK_Mortar" : id == MapPlacements.GunEast ? "ATK_Tankgun_12_7mmHeavyMachineGun_East" : "ATK_Tankgun_12_7mmHeavyMachineGun_West";
			if ( tables.Row( "bullet", bullet ) is not { } row || !tables.Damage.ContainsKey( attack ) ) Fail( $"{id}: no bullet or attack row" );
			else Console.WriteLine( $"{game}: vehicles: {id}: {string.Join( ", ", row )}" );
			if ( mortar && !packages.TryGet( "/Assets/tpp/weapon/hew/Scenes/hw00_ammo0_def.fmdl", out _ ) ) Fail( $"{id}: its round's model isn't there" );
			if ( mortar && !tables.Blasts.ContainsKey( "BLA_Mortar" ) ) Fail( $"{id}: no blast row" );
		}

		// The helicopters (no .veh): their .parts, bones the flight and guns turn, the points the prefab needs, the
		// Blackfoot's pieces, the weapon rows and the sound events
		var helis = VehicleCatalog.Helicopters( Read );
		if ( helis.Count != 2 ) Fail( $"helicopters: {helis.Count} of 2" );
		foreach ( var def in helis )
		{
			foreach ( var problem in def.Problems ) Fail( $"{def.Id}: {problem}" );
			var data = def.ModelFile != null ? Read( def.ModelFile ) : null;
			if ( data == null ) { Fail( $"{def.Id}: model {def.ModelFile} not found" ); continue; }
			var model = FmdlFile.Read( data, fmdlNames );
			var points = def.ConnectFile != null && Read( def.ConnectFile ) is { } cnp ? ConnectPointFile.Read( cnp ) : null;
			var named = VehicleCatalog.NameBones( model, VehicleCatalog.BoneNames( def ) );
			foreach ( var bone in def.Bones ) if ( !named.ContainsValue( bone ) ) Fail( $"{def.Id}: bone {bone} isn't in {def.ModelFile}" );
			var wanted = def.Code == "uth" ? new[] { "CNP_roter_f", "CNP_roter_b", "CNP_pos_psr", "CNP_wglamp_l", "CNP_bklamp", "CNP_smo_lf" }
				: new[] { "CNP_roter_f", "CNP_roter_b", "CNP_mzf", "CNP_hlight", "CNP_MUZZLE_FLASH_LL", "CNP_MUZZLE_FLASH_RR", "CNP_pos_rfl", "CNP_smo_l" };
			foreach ( var name in wanted ) if ( points?.Points.Any( p => p.Name == name ) != true ) Fail( $"{def.Id}: no {name}" );
			Console.WriteLine( $"{game}: vehicles: helicopter {def.Id} ({def.Code}): {model.Bones.Count} bones, rotors {string.Join( "/", def.Rotors )}, "
				+ $"{points?.Points.Count ?? 0} points, effects {string.Join( " ", def.Effects.Select( e => e.Part + "=" + e.Effect ) )}" );
			if ( def.Code == "uth" )
				foreach ( var piece in new[] { "uth0_arms0_def", "uth0_arms1_def", "uth0_mgun0_def", "uth0_wepn0_def", "uth0_rckt0_def" } )
				{
					string file = "/Assets/tpp/mecha/uth/Scenes/" + piece;
					if ( Read( file + ".fmdl" ) is null || Read( file + ".fcnp" ) is null ) Fail( $"{def.Id}: piece {piece} not found" );
				}
			// Its interior (HeliPrefab.Interior): less what the body draws, still most of it, and inside the body
			if ( def.Code == "uth" )
			{
				var inside = Read( "/Assets/tpp/mecha/uth/Scenes/uth0_intr0_def.fmdl" ) is { } bytes ? FmdlFile.Read( bytes, FmdlNames.CreateDefault() ) : null;
				if ( inside == null ) Fail( $"{def.Id}: no interior" );
				else
				{
					var drawn = MeshOverlap.DrawnBy( model );
					int dropped = inside.Meshes.Count( m => drawn( m ) );
					var kept = PropBuilder.Build( inside, null, false, drawn );
					var whole = PropBuilder.Build( model );
					int keptTriangles = kept.Batches.Sum( b => b.Indices.Count ) / 3, allTriangles = PropBuilder.Build( inside ).Batches.Sum( b => b.Indices.Count ) / 3;
					bool within = kept.Min.X >= whole.Min.X && kept.Min.Y >= whole.Min.Y && kept.Min.Z >= whole.Min.Z
						&& kept.Max.X <= whole.Max.X && kept.Max.Y <= whole.Max.Y && kept.Max.Z <= whole.Max.Z;
					Console.WriteLine( $"{game}: vehicles: helicopter {def.Id} interior: {dropped} of {inside.Meshes.Count} meshes the body draws, "
						+ $"{keptTriangles} of {allTriangles} triangles kept, {( within ? "inside" : "OUTSIDE" )} the body" );
					if ( dropped < 5 || keptTriangles < allTriangles / 2 || !within ) Fail( $"{def.Id}: interior: {dropped} dropped, {keptTriangles}/{allTriangles} kept, within {within}" );
				}
			}
		}
		foreach ( var row in new[] { "BL_HeliChainGun", "BL_uth0_ammo1" } ) if ( tables.Row( "bullet", row ) is null ) Fail( $"helicopters: no bullet row {row}" );
		foreach ( var row in new[] { "ATK_HeliMiniGun", "ATK_HeliChainGun", "ATK_uth0_ammo1" } ) if ( !tables.Damage.ContainsKey( row ) ) Fail( $"helicopters: no attack row {row}" );

		// The walkers: their body on its rig, its clips decoded for it (every loop moving its bones), each loop's pace and
		// the sounds its motion events post; their pieces and weapon rows
		var walkers = VehicleCatalog.Walkers( Read );
		if ( walkers.Count != 2 ) Fail( $"walkers: {walkers.Count} of 2" );
		if ( walkers.FirstOrDefault() is { } walker )
		{
			foreach ( var problem in walker.Problems ) Fail( $"{walker.Id}: {problem}" );
			if ( walker.GameRig == null ) Fail( $"{walker.Id}: no game rig" );
			var variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() );
			var recipe = new CharacterRecipe { Id = walker.Id, Group = "Vehicles", Source = walker.PartsFile, Rig = walker.GameRig };
			recipe.Models.Add( walker.ModelFile );
			var geometry = builder.Build( recipe );
			var problems = new List<string>();
			var library = new MotionLibrary( Read, FoxGame.Tpp );
			var clips = library.ClipsFor( recipe, geometry, problems );
			foreach ( var problem in problems ) Fail( $"{walker.Id}: {problem}" );
			if ( clips.Count < 12 ) Fail( $"{walker.Id}: {clips.Count} clips of 12" );
			Console.WriteLine( $"{game}: vehicles: walker {walker.Id}: {geometry.Bones.Count} bones, rig {walker.GameRig}, ground offset {geometry.GroundOffset:0.0} in" );
			foreach ( var clip in clips )
			{
				var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace );
				float speed = MotionLibrary.GroundSpeed( geometry, clip, out var way );
				if ( pose.MatchedBones < 10 ) Fail( $"{walker.Id}: {clip.Name} moves {pose.MatchedBones} bones" );
				var sounds = clip.Sounds.Select( x => x.AnimEvent ?? x.WwiseEvent.ToString() ).Distinct();
				Console.WriteLine( $"{game}: vehicles: walker clip {clip.Name} ({clip.Source.Substring( clip.Source.LastIndexOf( '#' ) + 1 )}): {clip.FrameCount} frames at {clip.FrameRate}, "
					+ $"{pose.MatchedBones} bones, {speed:0.00} m/s toward ({way.X:0.00}, {way.Z:0.00}), sounds {clip.Sounds.Count} [{string.Join( " ", sounds )}]" );
			}
			// VEHICLES_WALKER_CLIPS=file: every clip path listed (the dictionary's wkrg_* lines) decoded on the walker, with the sounds it posts
			if ( Environment.GetEnvironmentVariable( "VEHICLES_WALKER_CLIPS" ) is { } clipFile && System.IO.File.Exists( clipFile ) )
				foreach ( var path in System.IO.File.ReadLines( clipFile ).Where( l => l.Contains( "/wkrg/" ) ) )
				{
					var reference = new MotionClipRef { Role = path.Substring( path.LastIndexOf( '/' ) + 1 ), Mtar = "/Assets/tpp/motion/mtar/walkergear2/walkergear2_layers.mtar", Clip = path.Trim() };
					try
					{
						var clip = library.Load( reference, walker.GameRig, geometry, true );
						if ( clip == null ) continue;
						float speed = MotionLibrary.GroundSpeed( geometry, clip, out var way );
						Console.WriteLine( $"{game}: vehicles: walker any {reference.Role}: {clip.FrameCount} frames, {speed:0.00} m/s ({way.X:0.0}, {way.Z:0.0}), sounds [{string.Join( " ", clip.Sounds.Select( x => $"{x.Frame}:{x.AnimEvent ?? x.WwiseEvent.ToString()}" ) )}]" );
					}
					catch ( Exception e ) { Console.WriteLine( $"{game}: vehicles: walker any {reference.Role}: {e.Message}" ); }
				}
		}
		// D-Horse: its coats, its body on its rig, the ridden set's clips decoded for it (pace and sounds), its points
		var horses = VehicleCatalog.Horses( Read );
		if ( horses.Count < 1 ) Fail( "horses: none" );
		if ( horses.FirstOrDefault() is { } horse )
		{
			foreach ( var problem in horse.Problems ) Fail( $"{horse.Id}: {problem}" );
			if ( horse.GameRig == null ) Fail( $"{horse.Id}: no game rig" );
			var variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() );
			var recipe = new CharacterRecipe { Id = horse.Id, Group = "Vehicles", Source = horse.PartsFile, Rig = horse.GameRig };
			recipe.Models.Add( horse.ModelFile );
			var geometry = builder.Build( recipe );
			var library = new MotionLibrary( Read, FoxGame.Tpp );
			var problems = new List<string>();
			var clips = library.ClipsFor( MotionCatalog.Find( horse.MotionSet ), geometry, problems );
			foreach ( var problem in problems ) Fail( $"{horse.Id}: {problem}" );
			if ( clips.Count < 20 ) Fail( $"{horse.Id}: {clips.Count} clips of 20" );
			var points = horse.ConnectFile != null && Read( horse.ConnectFile ) is { } cnp ? ConnectPointFile.Read( cnp ) : null;
			Console.WriteLine( $"{game}: vehicles: horses {string.Join( " ", horses.Select( h => h.Id + "=" + System.IO.Path.GetFileNameWithoutExtension( h.ModelFile ) ) )}; "
				+ $"{horse.Id}: {geometry.Bones.Count} bones, rig {horse.GameRig}, ground offset {geometry.GroundOffset:0.0} in, box {geometry.Min} .. {geometry.Max}, "
				+ $"effects {string.Join( " ", horse.Effects.Select( e => e.Part + "=" + e.Effect ) )}" );
			foreach ( var point in points?.Points ?? new List<ConnectPoint>() ) Console.WriteLine( $"{game}: vehicles: horse point {point}" );
			foreach ( var clip in clips )
			{
				float speed = MotionLibrary.GroundSpeed( geometry, clip, out var way );
				// Where its lowest skin sits on the clip's first frame, played as the model plays it (in place, lifted by the ground offset)
				var (skin, _) = CharacterPose.Skin( geometry, new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace ).Model( 0 ) );
				float low = skin.SelectMany( l => l ).Min( p => p.Z );
				Console.WriteLine( $"{game}: vehicles: horse clip {clip.Name}: lowest point {low:0.0} in on frame 0" );
				Console.WriteLine( $"{game}: vehicles: horse clip {clip.Name}: {clip.FrameCount} frames, {speed:0.00} m/s ({way.X:0.0}, {way.Z:0.0}), "
					+ $"sounds [{string.Join( " ", clip.Sounds.Select( x => x.AnimEvent ?? x.WwiseEvent.ToString() ).Distinct() )}]" );
			}
		}
		// Battle Gear: its rig (BattleGearParts) posed in both postures and halfway, skinned by each vertex's heaviest bone;
		// each posture stands on the ground (z 0) and the blend between them keeps the machine together; its rows.
		// VEHICLES_BTG_DUMP=dir also writes the rig (bones, each vertex with its heaviest bone) as text.
		if ( Read( BattleGearParts.Model ) is null ) Fail( "battle gear: no model" );
		else
		{
			var variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			var rigBuilder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() );
			var recipe = new CharacterRecipe { Id = "btg", Group = "Vehicles", Source = BattleGearParts.Model };
			recipe.Models.Add( BattleGearParts.Model );
			var rigged = rigBuilder.Build( recipe );
			if ( rigged.Bones.Count != 66 ) Fail( $"battle gear: {rigged.Bones.Count} bones, not 66" );
			if ( System.Numerics.Vector3.Distance( rigged.Bones[BattleGearParts.Body].Position, BattleGearParts.BodyBind ) > 0.1f
				|| System.Numerics.Vector3.Distance( rigged.Bones[BattleGearParts.Turret].Position, BattleGearParts.TurretBind ) > 0.1f )
				Fail( $"battle gear: its body and turret bones are at {rigged.Bones[BattleGearParts.Body].Position}, {rigged.Bones[BattleGearParts.Turret].Position}" );
			var low = new float[3];
			var high = new float[3];
			for ( int k = 0; k < 3; k++ )
			{
				float t = k * 0.5f;
				var places = BattleGearPose( rigged, t );
				low[k] = float.MaxValue;
				high[k] = float.MinValue;
				foreach ( var batch in rigged.Batches )
				{
					var ps = batch.Mesh.Positions;
					for ( int i = 0; i < ps.Count; i++ )
					{
						var (rot, at) = places[batch.Bones[i * 4]];
						var p = System.Numerics.Vector3.Transform( ps[i] - rigged.Bones[batch.Bones[i * 4]].Position, rot ) + at;
						low[k] = MathF.Min( low[k], p.Z );
						high[k] = MathF.Max( high[k], p.Z );
					}
				}
			}
			Console.WriteLine( $"{game}: vehicles: battle gear: {rigged.Bones.Count} bones, {BattleGearParts.Stances.Length} posed; running {low[0]:0.0} .. {high[0]:0.0} in, halfway {low[1]:0.0} .. {high[1]:0.0}, standing {low[2]:0.0} .. {high[2]:0.0}" );
			if ( MathF.Abs( low[0] ) > 3f || MathF.Abs( low[2] ) > 3f ) Fail( $"battle gear: it doesn't stand on the ground (lowest {low[0]:0.0} running, {low[2]:0.0} standing)" );
			if ( high[2] < high[0] + 50f ) Fail( $"battle gear: standing ({high[2]:0.0} in) isn't taller than running ({high[0]:0.0} in)" );
			if ( low[1] < -40f || high[1] > high[2] + 20f ) Fail( $"battle gear: halfway it comes apart ({low[1]:0.0} .. {high[1]:0.0} in)" );
			foreach ( var row in new[] { "ATK_BattleGear_RailGun", "ATK_WalkerGear_MiniGun", "ATK_WalkerGear_Missile" } )
				if ( !tables.Damage.ContainsKey( row ) ) Fail( $"battle gear: no attack row {row}" );
			foreach ( var row in new[] { "BL_mgm0_mgun0", "BL_mgm0_ammo0" } )
				if ( tables.Row( "bullet", row ) is null ) Fail( $"battle gear: no bullet row {row}" );
			if ( Environment.GetEnvironmentVariable( "VEHICLES_BTG_DUMP" ) is { } btgDir ) DumpRig( rigged, System.IO.Path.Combine( btgDir, "rig.txt" ) );
		}
		// VEHICLES_RIG_DUMP=model.fmdl VEHICLES_RIG_OUT=file: any model's rig, the same way (to see which bone carries what)
		if ( Environment.GetEnvironmentVariable( "VEHICLES_RIG_DUMP" ) is { } rigModel && Environment.GetEnvironmentVariable( "VEHICLES_RIG_OUT" ) is { } rigOut )
		{
			var variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			var recipe = new CharacterRecipe { Id = "rig", Group = "Vehicles", Source = rigModel };
			recipe.Models.Add( rigModel );
			var rigged = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() ).Build( recipe );
			DumpRig( rigged, rigOut );
			Console.WriteLine( $"{game}: vehicles: rig dump {rigModel}: {rigged.Bones.Count} bones, {rigged.Batches.Count} batches, ground offset {rigged.GroundOffset}" );
		}
		// VEHICLES_HORSE_CLIPS=file: every adsn clip path listed decoded on the D-Horse (hrs0), its pace and the sounds it posts
		if ( Environment.GetEnvironmentVariable( "VEHICLES_HORSE_CLIPS" ) is { } horseFile && System.IO.File.Exists( horseFile ) && horses.FirstOrDefault() is { } anyHorse )
		{
			var variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() );
			var recipe = new CharacterRecipe { Id = anyHorse.Id, Group = "Vehicles", Source = anyHorse.PartsFile, Rig = anyHorse.GameRig };
			recipe.Models.Add( anyHorse.ModelFile );
			var geometry = builder.Build( recipe );
			var library = new MotionLibrary( Read, FoxGame.Tpp );
			foreach ( var path in System.IO.File.ReadLines( horseFile ).Where( l => l.Contains( "/adsn/" ) ) )
			{
				var reference = new MotionClipRef { Role = path.Substring( path.LastIndexOf( '/' ) + 1 ), Mtar = "/Assets/tpp/motion/mtar/horse2/TppHorse2_layers.mtar", Clip = path.Trim() };
				try
				{
					var clip = library.Load( reference, recipe.Rig, geometry, true );
					if ( clip == null ) { Console.WriteLine( $"{game}: vehicles: horse clip {reference.Role}: not found" ); continue; }
					float speed = MotionLibrary.GroundSpeed( geometry, clip, out var way );
					Console.WriteLine( $"{game}: vehicles: horse clip {reference.Role}: {clip.FrameCount} frames, {speed:0.00} m/s ({way.X:0.0}, {way.Z:0.0}), sounds [{string.Join( " ", clip.Sounds.Select( x => $"{x.Frame}:{x.AnimEvent ?? x.WwiseEvent.ToString()}" ) )}]" );
				}
				catch ( Exception e ) { Console.WriteLine( $"{game}: vehicles: horse clip {reference.Role}: {e.Message}" ); }
			}
		}
		if ( Environment.GetEnvironmentVariable( "VEHICLES_BODIES" ) is { Length: > 0 } bodies )
			foreach ( var def in vehicles.Concat( VehicleCatalog.Helicopters( Read ) ).Concat( walkers ) )
			{
				var variations = new FormVariationLibrary( index, packages );
				variations.EnsureLoaded();
				var recipe = new CharacterRecipe { Id = def.Id, Group = "Vehicles", Source = def.PartsFile, Rig = def.GameRig };
				recipe.Models.Add( def.ModelFile );
				var geometry = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() ).Build( recipe );
				var idle = def.GameRig == null ? null : new MotionLibrary( Read, FoxGame.Tpp ).ClipsFor( recipe, geometry ).FirstOrDefault( c => c.Name == MotionRoles.Idle );
				var pose = idle == null ? null : new CharacterPose( geometry, idle, CharacterPose.RootMotion.InPlace ).Model( 0 );
				var skin = pose == null ? null : CharacterPose.Skin( geometry, pose ).Positions;
				using ( var obj = new System.IO.StreamWriter( System.IO.Path.Combine( bodies, def.Id + ".obj" ) ) )
				{
					int first = 1;
					for ( int b = 0; b < geometry.Batches.Count; b++ )
					{
						var batch = geometry.Batches[b];
						if ( !batch.DrawnByDefault ) continue;
						obj.WriteLine( $"o batch{b}" );
						var at = skin?[b] ?? batch.Mesh.Positions;
						foreach ( var v in at ) obj.WriteLine( FormattableString.Invariant( $"v {v.X} {v.Y} {v.Z}" ) );
						for ( int i = 0; i + 2 < batch.Mesh.Indices.Count; i += 3 ) obj.WriteLine( $"f {first + batch.Mesh.Indices[i]} {first + batch.Mesh.Indices[i + 1]} {first + batch.Mesh.Indices[i + 2]}" );
						first += at.Count;
					}
				}
				var seats = def.ConnectFile != null && Read( def.ConnectFile ) is { } cnp ? ConnectPointFile.Read( cnp ).Points : new List<ConnectPoint>();
				using ( var text = new System.IO.StreamWriter( System.IO.Path.Combine( bodies, def.Id + ".txt" ) ) )
				{
					text.WriteLine( FormattableString.Invariant( $"lift 0 0 {geometry.GroundOffset} 0" ) );
					foreach ( var seat in seats.Where( c => c.Name.StartsWith( "CNP_ppos", StringComparison.OrdinalIgnoreCase ) || c.Name.StartsWith( "CNP_pos_", StringComparison.OrdinalIgnoreCase ) ) )
					{
						ulong parent = FmdlNames.Hash( seat.Parent ?? "" ) & 0xFFFFFFFFFFFFUL;
						int bone = geometry.Bones.FindIndex( b => string.Equals( b.Name, seat.Parent, StringComparison.OrdinalIgnoreCase ) || ( b.NameHash & 0xFFFFFFFFFFFFUL ) == parent );
						var offset = FmdlCoordinates.Position( seat.Translation );
						var place = bone < 0 ? new Vector3( 0, 0, geometry.GroundOffset ) + offset
							: pose == null ? geometry.Bones[bone].Position + offset : pose[bone].Position + Vector3.Transform( offset, pose[bone].Rotation );
						float yaw = 2f * MathF.Atan2( seat.Rotation.Y, seat.Rotation.W ) * 180f / MathF.PI;
						text.WriteLine( FormattableString.Invariant( $"{seat.Name} {place.X} {place.Y} {place.Z} {yaw}" ) );
						if ( pose != null && bone >= 0 ) Console.WriteLine( $"{game}: vehicles: {def.Id} idle: {seat.Name} at {place}, turned {pose[bone].Rotation}" );
					}
				}
			}
		// VEHICLES_FIT=<id>: the body as VehicleLoader builds it (s&box units, raised to stand on its lowest point) against
		// its collision boxes, wheels and seats, to see that the boxes wrap the body
		if ( Environment.GetEnvironmentVariable( "VEHICLES_FIT" ) is { } fitId && vehicles.FirstOrDefault( v => v.Id == fitId ) is { } fit )
		{
			var variations = new FormVariationLibrary( index, packages );
			variations.EnsureLoaded();
			var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() );
			var recipe = new CharacterRecipe { Id = fit.Id, Group = "Vehicles", Source = fit.PartsFile };
			recipe.Models.Add( fit.ModelFile );
			var geometry = builder.Build( recipe );
			var lift = new System.Numerics.Vector3( 0, 0, geometry.GroundOffset );
			Console.WriteLine( $"{game}: vehicles: fit {fit.Id}: drawn {geometry.Min} .. {geometry.Max}, solid points {geometry.SolidPoints.Count} ({( geometry.SolidPoints.Count > 0 ? $"{geometry.SolidPoints.Aggregate( System.Numerics.Vector3.Min )} .. {geometry.SolidPoints.Aggregate( System.Numerics.Vector3.Max )}" : "" )}), ground offset {geometry.GroundOffset:0.0}" );
			foreach ( var batch in geometry.Batches )
			{
				var ps = batch.Mesh.Positions;
				if ( ps.Count == 0 ) continue;
				var lo = ps.Aggregate( System.Numerics.Vector3.Min ); var hi = ps.Aggregate( System.Numerics.Vector3.Max );
				Console.WriteLine( $"      batch {( batch.DrawnByDefault ? "" : "(hidden) " )}{ps.Count} points: {lo} .. {hi}" );
			}
			foreach ( var box in fit.Boxes )
			{
				var c = FmdlCoordinates.Position( box.Centre ) + lift;
				var s = FmdlCoordinates.Position( box.Size ) * 0.5f;
				Console.WriteLine( $"      box {c - s} .. {c + s}" );
			}
			foreach ( var b in geometry.Bones.Where( b => b.Name != null ) ) Console.WriteLine( $"      bone {b.Name} at {b.Position}" );
			var hulls = PieceHulls.ForVehicle( fit, geometry );
			Console.WriteLine( $"{game}: vehicles: fit {fit.Id}: {hulls.Count} piece hulls" );
			foreach ( var h in hulls ) Console.WriteLine( $"      hull {h.Length} corners {h.Aggregate( System.Numerics.Vector3.Min )} .. {h.Aggregate( System.Numerics.Vector3.Max )}" );
		}
		// VEHICLES_POINTS=file.fcnp,...: each connection point's name, parent bone and place (Fox metres)
		if ( Environment.GetEnvironmentVariable( "VEHICLES_POINTS" ) is { Length: > 0 } pointFiles )
			foreach ( var pointFile in pointFiles.Split( ',' ) )
			{
				var cnp = Read( pointFile ) is { } pointBytes ? ConnectPointFile.Read( pointBytes ) : null;
				if ( cnp == null ) { Console.WriteLine( $"{game}: vehicles: points {pointFile}: not found" ); continue; }
				foreach ( var point in cnp.Points ) Console.WriteLine( $"{game}: vehicles: points {System.IO.Path.GetFileName( pointFile )} {point}" );
			}
		foreach ( var piece in new[] { "mgm0_mgun0_def", "mgm0_towm0_def", "mgm1_shed0_def", "mgm0_sids0_def", "mgm0_sids1_def", "mgm1_head0_def", "mgm1_rarm0_def", "mgm0_attc0_def" } )
		{
			string file = "/Assets/tpp/mecha/mgm/Scenes/" + piece;
			if ( Read( file + ".fmdl" ) is null ) Fail( $"walkers: piece {piece} not found" );
		}
		// The walkers' weapons as WalkerPrefab hangs them: on the weapon post's CNP_WP, the post on the body's CNP_HP_L_A.
		// Each must lie wholly on the walker's left (Fox +x), clear of its middle
		{
			const string mgm = "/Assets/tpp/mecha/mgm/Scenes/";
			System.Numerics.Vector3? Place( string model, string point )
			{
				var data = Read( mgm + model + ".fmdl" );
				var cnpData = Read( mgm + model + ".fcnp" );
				if ( data is null || cnpData is null ) return null;
				var fmdl = FmdlFile.Read( data, FmdlNames.CreateDefault() );
				var found = ConnectPointFile.Read( cnpData ).Find( point );
				if ( found is null ) return null;
				ulong parentHash = FmdlNames.Hash( found.Parent ?? "" ) & 0xFFFFFFFFFFFFUL;
				var bone = fmdl.Bones.FirstOrDefault( b => string.Equals( b.Name, found.Parent, StringComparison.OrdinalIgnoreCase ) || ( b.NameHash & 0xFFFFFFFFFFFFUL ) == parentHash );
				return bone is null ? null : new System.Numerics.Vector3( bone.WorldPosition.X, bone.WorldPosition.Y, bone.WorldPosition.Z ) + found.Translation;
			}
			var hip = Place( "mgm1_main0_def", "CNP_HP_L_A" );
			var wp = Place( "mgm0_attc0_def", "CNP_WP" );
			foreach ( var weapon in new[] { "mgm0_mgun0_def", "mgm0_towm0_def" } )
			{
				var gunData = Read( mgm + weapon + ".fmdl" );
				var gunBox = gunData is null ? null : FmdlFile.Read( gunData, FmdlNames.CreateDefault() ).Bounds;
				if ( hip is null || wp is null || gunBox is null ) { Fail( $"walkers: not found:{( hip is null ? " hip point" : "" )}{( wp is null ? " post point" : "" )}{( gunBox is null ? " " + weapon + " bounds" : "" )}" ); continue; }
				var at = hip.Value + wp.Value;
				float from = at.X + gunBox.Min.X, to = at.X + gunBox.Max.X;
				Console.WriteLine( $"{game}: vehicles: walkers' post: {weapon} at {at} (Fox m), across {from:0.00} .. {to:0.00} m (left +), up {at.Y + gunBox.Min.Y:0.00} .. {at.Y + gunBox.Max.Y:0.00}, ahead {at.Z + gunBox.Min.Z:0.00} .. {at.Z + gunBox.Max.Z:0.00}" );
				if ( from < 0.05f ) Fail( $"walkers: {weapon} on the post reaches {from:0.00} m across, into the walker's middle" );
			}
		}
		foreach ( var row in new[] { "BL_mgm0_mgun0", "BL_mgm0_ammo0" } ) if ( tables.Row( "bullet", row ) is null ) Fail( $"walkers: no bullet row {row}" );
		foreach ( var row in new[] { "ATK_mgm0_mgun0", "ATK_mgm0_ammo0", "ATK_WalkerGear_MiniGun", "ATK_WalkerGear_Missile" } ) if ( !tables.Damage.ContainsKey( row ) ) Fail( $"walkers: no attack row {row}" );
		return failures;
	}

	/// <summary>Every bone's model-space turn and place, <paramref name="t"/> of the way from running to standing (as MgsvVehiclePose solves them).</summary>
	static (System.Numerics.Quaternion Rot, System.Numerics.Vector3 At)[] BattleGearPose( CharacterGeometry rig, float t )
	{
		var asked = BattleGearParts.Stances.ToDictionary( s => s.Bone, s => s.At( t ) );
		var places = new (System.Numerics.Quaternion, System.Numerics.Vector3)[rig.Bones.Count];
		for ( int b = 0; b < rig.Bones.Count; b++ )
		{
			int parent = rig.Bones[b].Parent;
			var local = parent >= 0 ? rig.Bones[b].Position - rig.Bones[parent].Position : rig.Bones[b].Position;
			var turn = System.Numerics.Quaternion.Identity;
			if ( asked.TryGetValue( b, out var a ) ) { turn = a.Turn; local += a.Shift; }
			if ( parent < 0 ) places[b] = (turn, local);
			else
			{
				var (pr, pa) = places[parent];
				places[b] = (pr * turn, pa + System.Numerics.Vector3.Transform( local, pr ));
			}
		}
		return places;
	}

	/// <summary>A built model as text, s&amp;box space: "b index parent x y z hash", "v batch x y z heaviestBone weight", "f batch i j k".</summary>
	static void DumpRig( CharacterGeometry rigged, string file )
	{
		System.IO.Directory.CreateDirectory( System.IO.Path.GetDirectoryName( System.IO.Path.GetFullPath( file ) ) );
		using var w = new System.IO.StreamWriter( file );
		for ( int b = 0; b < rigged.Bones.Count; b++ ) w.WriteLine( $"b {b} {rigged.Bones[b].Parent} {rigged.Bones[b].Position.X} {rigged.Bones[b].Position.Y} {rigged.Bones[b].Position.Z} {rigged.Bones[b].NameHash:x}" );
		int batchIndex = 0;
		foreach ( var batch in rigged.Batches )
		{
			var ps = batch.Mesh.Positions;
			for ( int i = 0; i < ps.Count; i++ ) w.WriteLine( $"v {batchIndex} {ps[i].X} {ps[i].Y} {ps[i].Z} {batch.Bones[i * 4]} {batch.Weights[i * 4]}" );
			for ( int i = 0; i + 2 < batch.Mesh.Indices.Count; i += 3 ) w.WriteLine( $"f {batchIndex} {batch.Mesh.Indices[i]} {batch.Mesh.Indices[i + 1]} {batch.Mesh.Indices[i + 2]}" );
			batchIndex++;
		}
	}
}
