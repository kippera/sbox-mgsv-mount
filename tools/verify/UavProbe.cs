using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// UAV=1: the enemy UAV of stage 3e (<see cref="UavModel"/>), built as the mount builds it, and checked:
/// <list type="bullet">
/// <item>every named bone matches its hash in the model, and the hit volumes and connection points hang on bones it has;</item>
/// <item>the weapon body group: each choice draws its weapon's meshes and no other's, and the body is drawn by all;</item>
/// <item>the four colour variations become material groups that swap textures that exist;</item>
/// <item>the idle (uav0_s_idl) decodes against the rig written for it, drives the root, the rotor and the legs, loops,
/// and the rotor turns steadily (about 30 degrees a frame);</item>
/// <item>after the side legs' constant turns are folded into the model, the skin in every frame stays within a few
/// centimetres of the bind pose (rotor excepted): the legs no longer swing out, and the bind pose is the stance;</item>
/// <item>the connection points read from the .fcnp agree with the ones written down.</item>
/// </list>
/// UAV_DUMP=1 also lists the bones, batches and clip tracks; UAV_EVENTS=1 the FoxData nodes of its .mtar clip and any
/// motion events in them (it has none: no rotor sound in the clip); UAV_FX=text every TPP .parts EffectDescription (in
/// .parts paths containing text), counted by (part name, effect). Returns the number of failures.
/// </summary>
public static class UavProbe
{
	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "UAV" ) != "1" || game != "tpp" ) return 0;
		bool dump = Environment.GetEnvironmentVariable( "UAV_DUMP" ) == "1";
		var packages = PackageScanner.Build( index, null, out _ );
		var variations = new FormVariationLibrary( index, packages );
		variations.EnsureLoaded();
		byte[] Read( string path )
		{
			if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
			return index.TryGet( path, out var location ) ? location.Read() : null;
		}

		if ( Environment.GetEnvironmentVariable( "UAV_EVENTS" ) == "1" ) DumpEvents( game, Read( UavModel.MotionPath ) );
		if ( Environment.GetEnvironmentVariable( "UAV_FX" ) is { Length: > 0 } fxFilter ) EffectCensus( game, packages, fxFilter );
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var build = UavModel.Build( packages, variations, FmdlNames.CreateDefault(), Read );
		var geometry = build.Geometry;
		Console.WriteLine( $"{game}: uav: built in {watch.ElapsedMilliseconds} ms: {geometry.Bones.Count} bones, {geometry.Batches.Count} batches, {geometry.TriangleCount} triangles, "
			+ $"lift {geometry.GroundOffset / FmdlCoordinates.Scale:0.000} m, box {geometry.Min} .. {geometry.Max}" );
		int failures = 0;
		void Fail( string message ) { failures++; Console.WriteLine( $"{game}: uav: ! {message}" ); }
		foreach ( var problem in build.Problems ) Fail( problem );
		if ( build.Model == null ) return failures + 1;

		// Bones
		foreach ( var bone in geometry.Bones )
		{
			bool named = !bone.Name.StartsWith( "SKL_", StringComparison.Ordinal ) || bone.Name.Length != 16 || bone.Name.Substring( 4 ).Any( c => !Hex( c ) );
			if ( named && ( FmdlNames.Hash( bone.Name ) & 0xFFFFFFFFFFFFUL ) != ( bone.NameHash & 0xFFFFFFFFFFFFUL ) ) Fail( $"bone {bone.Name} doesn't match its hash {bone.NameHash:x12}" );
			if ( dump ) Console.WriteLine( $"{game}: uav:   bone {bone.Name} parent {bone.Parent} fox {bone.FoxPosition}" );
		}
		foreach ( var volume in UavModel.HitVolumes ) if ( geometry.FindBone( volume.Bone ) < 0 ) Fail( $"hit volume {volume.Name} hangs on {volume.Bone}, which the model lacks" );
		foreach ( var point in build.Points ) if ( geometry.FindBone( point.Value.Bone ) < 0 ) Fail( $"connection point {point.Key} hangs on {point.Value.Bone}, which the model lacks" );

		// The weapon body group: which mesh groups each choice draws
		var model = build.Model;
		var weapon = geometry.BodyGroups.FirstOrDefault( g => g.Name == UavModel.WeaponGroup );
		if ( weapon == null || weapon.Choices.Count != UavModel.Weapons.Length ) Fail( "no weapon body group with every choice" );
		var drawnBy = new int[UavModel.Weapons.Length];
		int always = 0;
		foreach ( var batch in geometry.Batches )
		{
			if ( batch.BodyGroup < 0 ) always += batch.Mesh.Indices.Count / 3;
			else foreach ( int c in batch.Choices ) drawnBy[c] += batch.Mesh.Indices.Count / 3;
			if ( dump ) Console.WriteLine( $"{game}: uav:   batch material {batch.Mesh.Surface.Material} {batch.Mesh.Indices.Count / 3} triangles, choices {( batch.BodyGroup < 0 ? "all" : string.Join( ",", batch.Choices ) )}" );
		}
		// Expected triangles per choice, straight from the model's mesh groups
		var expected = new int[UavModel.Weapons.Length];
		int expectedAlways = 0;
		foreach ( var mesh in model.Meshes )
		{
			ulong group = model.MeshGroups[mesh.MeshGroup].NameHash & 0xFFFFFFFFFFFFUL;
			bool any = false;
			for ( int c = 0; c < UavModel.Weapons.Length; c++ )
				if ( UavModel.Weapons[c].MeshGroups.Any( n => ( FmdlNames.Hash( n ) & 0xFFFFFFFFFFFFUL ) == group ) ) { expected[c] += mesh.Indices.Length / 3; any = true; }
			if ( !any ) expectedAlways += mesh.Indices.Length / 3;
		}
		Console.WriteLine( $"{game}: uav: body {always} triangles; weapon choices {string.Join( ", ", UavModel.Weapons.Select( ( w, c ) => $"{w.Label} {drawnBy[c]}" ) )}" );
		if ( always != expectedAlways || always == 0 ) Fail( $"the body draws {always} triangles, the model's other groups {expectedAlways}" );
		for ( int c = 0; c < expected.Length; c++ ) if ( drawnBy[c] != expected[c] ) Fail( $"{UavModel.Weapons[c].Label} draws {drawnBy[c]} triangles, its mesh groups hold {expected[c]}" );
		if ( drawnBy[UavModel.MachineGun] == 0 || drawnBy[UavModel.GrenadeLauncher] == 0 || drawnBy[UavModel.Unarmed] != 0 ) Fail( "a weapon choice draws the wrong things" );

		// Colours
		Console.WriteLine( $"{game}: uav: material groups {string.Join( ", ", geometry.MaterialGroups )}" );
		if ( geometry.MaterialGroups.Count != UavModel.Colours.Length ) Fail( $"{geometry.MaterialGroups.Count} colour material groups, expected {UavModel.Colours.Length}" );

		// The idle
		var clip = build.Idle;
		if ( clip == null ) return failures + 1;
		Console.WriteLine( $"{game}: uav: idle {clip}, looping {clip.Looping}; units used {string.Join( ", ", build.Report.UnitsUsed.Select( p => $"{p.Key} {p.Value}" ) )}; folded {string.Join( ", ", build.Folded )}" );
		if ( build.Report.MissingBones.Count > 0 ) Fail( $"{build.Report.MissingBones.Count} rig bones missing from the skeleton" );
		if ( clip.FrameCount != 240 || !clip.Looping ) Fail( "the idle should be a 240-frame loop" );
		foreach ( var bone in new[] { UavModel.Root, UavModel.Rotor, "SKL_021_ARM_L_END", "SKL_031_ARM_R_END", "SKL_011_ARM_M_END" } )
			if ( !clip.Tracks.ContainsKey( geometry.Bones[Math.Max( 0, geometry.FindBone( bone ) )].NameHash ) ) Fail( $"the idle doesn't drive {bone}" );
		if ( !build.Folded.Contains( "SKL_020_ARM_L" ) || !build.Folded.Contains( "SKL_030_ARM_R" ) || build.Folded.Count != 2 ) Fail( "expected exactly the side legs' turns folded" );

		// The rotor: a steady spin
		int rotor = geometry.FindBone( UavModel.Rotor );
		if ( rotor >= 0 && clip.Tracks.TryGetValue( geometry.Bones[rotor].NameHash, out var spin ) )
		{
			float least = float.MaxValue, most = 0;
			for ( int f = 1; f < spin.Rotations.Length; f++ )
			{
				float step = 2f * MathF.Acos( Math.Min( 1f, Math.Abs( Quaternion.Dot( spin.Rotations[f - 1], spin.Rotations[f] ) ) ) ) * 180f / MathF.PI;
				least = Math.Min( least, step );
				most = Math.Max( most, step );
			}
			Console.WriteLine( $"{game}: uav: rotor turns {least:0.0} to {most:0.0} degrees a frame" );
			if ( least < 10f || most > 60f ) Fail( "the rotor doesn't spin steadily" );
		}

		// The skin, every 10th frame, against the bind pose (the folded legs must stay put)
		var pose = new CharacterPose( geometry, clip );
		var locals = new BoneTransform[geometry.Bones.Count];
		float worst = 0;
		int worstFrame = 0, worstBone = -1;
		var perBone = new float[geometry.Bones.Count];
		for ( int f = 0; f < pose.FrameCount; f += 10 )
		{
			pose.Local( f, locals );
			var posed = CharacterPose.ToModel( geometry, locals );
			var skin = CharacterPose.Skin( geometry, posed ).Positions;
			// Measured against the bind pose carried by the root (its hover bob moves everything alike)
			var root = posed[0];
			var rootBind = geometry.Bones[0].Position;
			for ( int b = 0; b < geometry.Batches.Count; b++ )
			{
				var batch = geometry.Batches[b];
				for ( int v = 0; v < batch.Mesh.Positions.Count; v++ )
				{
					if ( batch.Bones[v * 4] == rotor ) continue;
					float moved = Vector3.Distance( skin[b][v], root.Apply( batch.Mesh.Positions[v] - rootBind ) );
					if ( moved > worst ) { worst = moved; worstFrame = f; worstBone = batch.Bones[v * 4]; }
					perBone[batch.Bones[v * 4]] = Math.Max( perBone[batch.Bones[v * 4]], moved );
				}
			}
		}
		Console.WriteLine( $"{game}: uav: skin moves at most {worst / FmdlCoordinates.Scale * 100:0.0} cm from the bind pose carried by the root (frame {worstFrame}, {( worstBone >= 0 ? geometry.Bones[worstBone].Name : "-" )}), rotor aside; by bone "
			+ string.Join( ", ", perBone.Select( ( m, i ) => (m, i) ).Where( x => x.m > 0 ).Select( x => $"{geometry.Bones[x.i].Name} {x.m / FmdlCoordinates.Scale * 100:0.0}" ) ) );
		if ( worst > 0.03f * FmdlCoordinates.Scale ) Fail( "the idle moves the body or legs far from the bind pose (the legs' turns weren't folded right)" );

		// The connection points against the written-down ones
		var data = Read( UavModel.ConnectPointsPath );
		if ( data != null )
			foreach ( var point in ConnectPointFile.Read( data ).Points )
				if ( point.Name is { } name && build.Points.TryGetValue( name, out var known ) && Vector3.Distance( known.Offset, point.Translation ) > 0.001f )
					Fail( $"connection point {name} is at {point.Translation} in the file" );

		if ( dump )
			foreach ( var track in clip.Tracks.Values )
				Console.WriteLine( $"{game}: uav:   track {track.BoneName}: {track.Rotations?.Length} rotations, {track.Positions?.Length ?? 0} positions, first {track.Rotations?[0]}" );
		Console.WriteLine( $"{game}: uav: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	static bool Hex( char c ) => c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F';

	/// <summary>UAV_EVENTS=1: the FoxData nodes of each GANI1 clip in the UAV's .mtar, and any motion events in them.</summary>
	static void DumpEvents( string game, byte[] data )
	{
		if ( data == null ) { Console.WriteLine( $"{game}: uav: events: no {UavModel.MotionPath}" ); return; }
		var mtar = MtarFile.Read( data );
		Console.WriteLine( $"{game}: uav: events: {mtar.Entries.Count} clips, compact {mtar.IsCompact}, {data.Length} bytes" );
		uint sd = MotionEvents.Sound;
		for ( int i = 0; i + 4 <= data.Length; i += 4 )
			if ( BitConverter.ToUInt32( data, i ) == sd ) Console.WriteLine( $"{game}: uav: events: \"sd\" StrCode32 at {i}" );
		foreach ( var entry in mtar.Entries )
		{
			int nodes = entry.Offset + BitConverter.ToInt32( data, entry.Offset + 4 );
			Console.WriteLine( $"{game}: uav: events: clip {entry.PathHash:x16} at {entry.Offset}, nodes at {nodes}" );
			Walk( data, nodes, 0 );
		}

		void Walk( byte[] d, int node, int depth )
		{
			for ( int guard = 0; guard < 256 && node > 0 && node + 40 <= d.Length && depth < 8; guard++ )
			{
				uint name = BitConverter.ToUInt32( d, node );
				int nameOffset = BitConverter.ToInt32( d, node + 4 );
				int dataOffset = BitConverter.ToInt32( d, node + 12 ), size = BitConverter.ToInt32( d, node + 16 );
				int child = BitConverter.ToInt32( d, node + 24 ), next = BitConverter.ToInt32( d, node + 32 );
				string text = "";
				int at = node + nameOffset;
				if ( nameOffset > 0 && at < d.Length ) { int end = at; while ( end < d.Length && end - at < 32 && d[end] != 0 ) end++; text = System.Text.Encoding.ASCII.GetString( d, at, end - at ); }
				Console.WriteLine( $"{game}: uav: events: {new string( ' ', depth * 2 )}node {name} \"{text}\" data {dataOffset} size {size}" );
				if ( dataOffset != 0 && text.StartsWith( "EV", StringComparison.OrdinalIgnoreCase ) )
					foreach ( var unit in MotionEvents.Read( d, node + dataOffset ) )
						Console.WriteLine( $"{game}: uav: events: {new string( ' ', depth * 2 )}  unit category {unit.Category:x8} (sd {unit.Category == sd}) sections {string.Join( " ", unit.Sections )} ints {string.Join( ",", unit.Ints )} strings {string.Join( ",", unit.Strings.Select( x => x.ToString( "x12" ) ) )}" );
				if ( child != 0 ) Walk( d, node + child, depth + 1 );
				if ( next == 0 ) break;
				node += next;
			}
		}
	}

	/// <summary>
	/// UAV_FX=text: every TPP .parts whose path contains text ("/" for all) and its EffectDescriptions, then how often
	/// each (part name, effect) pair is used: which .vfx the game hangs on a muzzle, a grenade, a machine.
	/// </summary>
	static void EffectCensus( string game, PackageIndex packages, string filter )
	{
		var uses = new Dictionary<string, List<string>>( StringComparer.Ordinal );
		int files = 0;
		foreach ( var file in packages.WithExtension( "parts" ) )
		{
			if ( file.Path == null || file.Path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
			PartsFile parts;
			try { parts = PartsFile.Read( file.Path, packages.Read( file ) ); }
			catch ( Exception ) { continue; }
			foreach ( var entity in parts.Data.OfClass( "EffectDescription" ) )
			{
				string vfx = entity.GetString( "effectFileFromFilePtr" );
				if ( string.IsNullOrEmpty( vfx ) ) vfx = entity.GetString( "effectFileFromVfxFileLoader" );
				string key = $"{entity.GetString( "partName" )} = {System.IO.Path.GetFileNameWithoutExtension( vfx ?? "" )}";
				if ( !uses.TryGetValue( key, out var list ) ) uses[key] = list = new List<string>();
				list.Add( file.Path );
			}
			files++;
		}
		Console.WriteLine( $"{game}: uav: fx: {files} .parts matching \"{filter}\", {uses.Count} (part, effect) pairs" );
		foreach ( var pair in uses.OrderByDescending( p => p.Value.Count ).ThenBy( p => p.Key ) )
			Console.WriteLine( $"{game}: uav: fx: {pair.Value.Count,4}  {pair.Key}  (e.g. {pair.Value[0]})" );
	}
}
