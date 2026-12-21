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
		return failures;
	}
}
