using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Animation archives (.mtar), their clips (gani) and rigs (.frig), decoded with Mtar / Gani / FoxRig / MotionDecoder.
/// Enabled with MOTION=1.
///   MOTION=1              read every .frig and every .mtar (in packages and loose), match each archive to a rig, decode
///                         every clip's curves and check them: quaternions finite and unit length, vectors finite, the
///                         largest frame-to-frame rotation jump. Archives on a rig with a built character (the recipe that
///                         names that rig) are also run through MotionDecoder for that skeleton and the result checked the
///                         same way (local rotations), plus IK reach and missing bones. Prints counts, failures, frame
///                         counts, unit type histograms and rigs
///   MOTION_FILTER=text    only archives whose path contains text
///   MOTION_NAMES=a,b      files of clip paths ("/Assets/tpp/motion/SI_game/fani/bodies/..." with or without .gani) used
///                         to name clips; MOTION_GUESS=1 also tries common soldier clip names
///   MOTION_DUMP=mtar#clip print one clip: raw first keys per unit, decoded first frames of the main bones, and a hand
///                         check of frame 0 (head and feet in the character's space against the bind pose). mtar is part
///                         of the archive path; clip is an index, part of a known name, or the path hash in hex
///   MOTION_AIM=1          with MOTION_DUMP: each frame's barrel direction (the right hand's Fox -X), hands and head
///   MOTION_LIST=text      list every clip of the filtered archives whose name contains text ("1": all), with its frames
///   MOTION_FRAMES=n       frames to print with MOTION_DUMP (default 3)
///   MOTION_RECENTRE=1     decode with MotionDecodeOptions.RecentreRoot (keep the root over its bind position)
///   MOTION_JUMPY=1        list every looping clip where a decoded bone turns over 30 degrees in one frame
///   MOTION_IDLES=n        list the n most idle-like looping clips of each human archive (no root travel, long)
///   MOTION_MOVES=n        list the n slowest travelling loops of each human archive, with speed and cadence at 60 fps
///   MOTION_CHARACTER=id   recipe whose skeleton the human rig is decoded for (default svs0_rfl_v00_a, GZ uss0_main0_def_v00, Survive survivor_m)
///   MOTION_EXTRACT=dir    write every .mtar, .mtard and .frig into dir (for offline study; never into the project)
/// Returns the number of failures.
/// </summary>
public static class MotionProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	const float JumpWarnDegrees = 60;

	/// <summary>A bone turning this far in one frame (1/60 s) of a looping clip is reported: 1800 degrees a second.</summary>
	const float LoopJumpWarnDegrees = 30;

	sealed class Archive
	{
		public string Path;
		public byte[] Data;
		public MtarFile File;
		public string RigPath;
		public FoxRig Rig;
	}

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "MOTION" ) != "1" && Env( "MOTION_EXTRACT" ) == null ) return 0;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );

		if ( Env( "MOTION_EXTRACT" ) is { } extractDir ) return Extract( game, index, packages, extractDir );

		// Rigs
		var rigs = new Dictionary<string, FoxRig>( StringComparer.OrdinalIgnoreCase );
		int failures = 0;
		foreach ( var file in packages.WithExtension( "frig" ) )
		{
			var path = file.Path ?? $"{file.Package.Label}#{file.Index}";
			if ( rigs.ContainsKey( path ) ) continue;
			try
			{
				var rig = FoxRig.Read( packages.Read( file ) );
				rigs[path] = rig;
				var types = rig.Units.GroupBy( u => u.Type ).OrderBy( g => g.Key ).Select( g => $"{g.Key} {g.Count()}" );
				bool storedMatch = rig.Units.All( u => u.StoredSegments.Length == 0 || u.StoredSegments[0] == u.FirstSegment );
				Console.WriteLine( $"{game}: motion: rig {path}: {rig.Units.Count} units, {rig.TrackTotal} tracks (header {rig.SegmentCount}), {rig.Bones.Count} bones, {rig.Masks.Count} masks"
					+ $" [{string.Join( ", ", types )}]{( storedMatch ? "" : " STORED SEGMENTS DIFFER" )}" );
			}
			catch ( Exception e ) { failures++; Console.WriteLine( $"{game}: motion: ! rig {path}: {e.Message}" ); }
		}

		// Archives (first copy of each path)
		var archives = new List<Archive>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var filter = Env( "MOTION_FILTER" );
		foreach ( var file in packages.WithExtension( "mtar" ) )
		{
			var path = file.Path ?? $"{file.Package.Label}#{file.Index}";
			if ( !seen.Add( path ) || (filter != null && path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) < 0) ) continue;
			archives.Add( new Archive { Path = path, Data = packages.Read( file ) } );
		}
		foreach ( var location in index.Files.Where( f => f.Entry.Extension == "mtar" ) )
		{
			var path = location.Entry.Name ?? location.Entry.Hash.ToString( "x16" );
			if ( !seen.Add( path ) || (filter != null && path.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) < 0) ) continue;
			archives.Add( new Archive { Path = path, Data = location.Read() } );
		}
		int mtards = 0, mtardBad = 0;
		foreach ( var file in packages.WithExtension( "mtard" ) )
		{
			mtards++;
			if ( !MtarFile.TryReadMtard( packages.Read( file ), out _, out _, out _, out _ ) ) mtardBad++;
		}
		Console.WriteLine( $"{game}: motion: {rigs.Count} rigs, {archives.Count} distinct mtar, {mtards} mtard ({mtardBad} unreadable), {watch.ElapsedMilliseconds} ms" );

		// Clip names
		var clipNames = LoadNames( game );

		// Skeletons for the rigs (a recipe naming each rig)
		var skeletons = BuildSkeletons( game, index, packages, rigs.Keys.ToList() );

		var formats = new SortedDictionary<string, int>();
		var frameCounts = new SortedDictionary<int, int>();
		var segmentKinds = new SortedDictionary<string, int>();
		var rigUse = new SortedDictionary<string, int>();
		var unitTypes = new Dictionary<string, SortedDictionary<string, int>>();
		var problems = new List<string>();
		int clips = 0, clipFailures = 0, named = 0, looping = 0, decoded = 0, decodeFailures = 0, nonUnit = 0, nonFinite = 0;
		double worstJump = 0, worstDecodedJump = 0, worstIk = 0, worstLoopJump = 0;
		string worstJumpAt = null, worstDecodedJumpAt = null, worstIkAt = null, worstLoopJumpAt = null;
		int loopsDecoded = 0, loopsJumpy = 0;
		var missingBones = new Dictionary<string, HashSet<uint>>();
		var jumpsOver = 0;
		var jointAngles = new Dictionary<string, List<float>>();
		var worst = new List<(float Angle, string Where)>();

		foreach ( var archive in archives )
		{
			try { archive.File = MtarFile.Read( archive.Data ); }
			catch ( Exception e ) { failures++; Console.WriteLine( $"{game}: motion: ! {archive.Path}: {e.Message}" ); continue; }

			// The UAV's has no .frig: its rig comes from its own clip (UavModel.RigFor, checked by UAV=1), never a creature's
			archive.RigPath = UavModel.IsMotion( archive.Path ) ? null : MatchRig( archive.File, rigs, out archive.Rig );
			rigUse[archive.RigPath ?? "(no rig)"] = rigUse.TryGetValue( archive.RigPath ?? "(no rig)", out int ru ) ? ru + 1 : 1;
			string format = archive.File.IsCompact ? "mtar2/gani2" : "mtar/gani1";
			formats[format] = formats.TryGetValue( format, out int fc ) ? fc + 1 : 1;
			skeletons.TryGetValue( archive.RigPath ?? "", out var skeleton );

			for ( int c = 0; c < archive.File.Entries.Count; c++ )
			{
				clips++;
				var entry = archive.File.Entries[c];
				if ( clipNames.ContainsKey( MtarFile.ClipKey( entry.PathHash, game == "gz" ) ) ) named++;
				string where = $"{archive.Path}#{c}";
				GaniClip clip;
				try { clip = archive.File.ReadClip( c ); }
				catch ( Exception e ) { clipFailures++; if ( problems.Count < 30 ) problems.Add( $"{where}: {e.Message}" ); continue; }

				frameCounts[Bucket( clip.FrameCount )] = frameCounts.TryGetValue( Bucket( clip.FrameCount ), out int n ) ? n + 1 : 1;
				if ( clip.Looping ) looping++;
				foreach ( var unit in clip.Units )
				{
					for ( int s = 0; s < unit.Curves.Length; s++ )
					{
						var curve = unit.Curves[s];
						if ( curve == null ) continue;
						string kind = $"{curve.Type} {curve.BitSize}";
						segmentKinds[kind] = segmentKinds.TryGetValue( kind, out int k ) ? k + 1 : 1;
						CheckCurve( curve, clip.FrameCount, where, ref nonUnit, ref nonFinite, ref worstJump, ref worstJumpAt, ref jumpsOver, problems );
					}
				}

				if ( archive.Rig == null || skeleton == null ) continue;
				var report = new MotionDecodeReport();
				try
				{
					var result = MotionDecoder.Decode( clip, archive.Rig, skeleton, where, Options(), report );
					if ( result == null ) continue;
					decoded++;
					double clipJump = 0;
					string clipJumpAt = null;
					CheckDecoded( result, where, ref nonUnit, ref nonFinite, ref clipJump, ref clipJumpAt, problems );
					if ( clipJump > worstDecodedJump ) { worstDecodedJump = clipJump; worstDecodedJumpAt = clipJumpAt; }
					if ( result.Looping )
					{
						// Looping clips are the ones NPCs stand and walk in: hold them to a stricter bar
						loopsDecoded++;
						if ( clipJump > LoopJumpWarnDegrees )
						{
							loopsJumpy++;
							if ( Env( "MOTION_JUMPY" ) == "1" )
							{
								clipNames.TryGetValue( MtarFile.ClipKey( entry.PathHash, game == "gz" ), out var jumpyName );
								Console.WriteLine( $"{game}: motion: jumpy loop {clipJumpAt} {clipJump:0} deg {jumpyName}" );
							}
						}
						if ( clipJump > worstLoopJump ) { worstLoopJump = clipJump; worstLoopJumpAt = clipJumpAt; }
					}
					if ( Env( "MOTION_WORST" ) is { } worstBone && result.Tracks.Values.FirstOrDefault( t => t.BoneName == worstBone ) is { } watched )
					{
						int b = skeleton.Bones.FindIndex( x => x.Name == worstBone );
						int child = skeleton.Bones.FindIndex( x => x.Parent == b );
						var axis = child >= 0 ? Vector3.Normalize( skeleton.Bones[child].FoxPosition - skeleton.Bones[b].FoxPosition ) : Vector3.UnitX;
						for ( int f = 0; f < watched.Rotations.Length; f++ )
						{
							var q = watched.Rotations[f];
							// Swing: how far the bone's own axis (towards its child) turns; twist: the rest, about that axis
							double swing = Math.Acos( Math.Clamp( Vector3.Dot( axis, Vector3.Transform( axis, q ) ), -1, 1 ) ) * 180 / Math.PI;
							var projected = Vector3.Dot( new Vector3( q.X, q.Y, q.Z ), axis ) * axis;
							var twist = Quaternion.Normalize( new Quaternion( projected, q.W ) );
							worst.Add( ((float)swing, $"{where} frame {f}: total {Angle( Quaternion.Identity, q ):0} swing {swing:0} twist {Angle( Quaternion.Identity, twist ):0}") );
						}
					}
					foreach ( var track in result.Tracks.Values )
					{
						if ( !jointAngles.TryGetValue( track.BoneName ?? "?", out var angles ) ) jointAngles[track.BoneName ?? "?"] = angles = new List<float>();
						for ( int f = 0; f < track.Rotations.Length; f += 4 ) angles.Add( (float)Angle( Quaternion.Identity, track.Rotations[f] ) );
					}
					if ( report.WorstIkMiss > worstIk ) { worstIk = report.WorstIkMiss; worstIkAt = where; }
					if ( !missingBones.TryGetValue( archive.RigPath, out var missing ) ) missingBones[archive.RigPath] = missing = new HashSet<uint>();
					foreach ( var code in report.MissingBones ) missing.Add( code );
					if ( !unitTypes.TryGetValue( archive.RigPath, out var histogram ) ) unitTypes[archive.RigPath] = histogram = new SortedDictionary<string, int>();
					foreach ( var pair in report.UnitsUsed ) histogram[pair.Key + " used"] = histogram.TryGetValue( pair.Key + " used", out int u ) ? u + pair.Value : pair.Value;
					foreach ( var pair in report.UnitsSkipped ) histogram[pair.Key + " skipped"] = histogram.TryGetValue( pair.Key + " skipped", out int u ) ? u + pair.Value : pair.Value;
				}
				catch ( Exception e ) { decodeFailures++; if ( problems.Count < 30 ) problems.Add( $"{where}: decode: {e.GetType().Name}: {e.Message}" ); }
			}
		}

		Console.WriteLine( $"{game}: motion: {archives.Count} archives ({string.Join( ", ", formats.Select( f => $"{f.Key} {f.Value}" ) )}), {clips} clips, {clipFailures} unreadable, {looping} looping, {named} named ({Pct( named, clips )})" );
		Console.WriteLine( $"{game}: motion: frames per clip: {string.Join( ", ", frameCounts.Select( f => $"{f.Key}+ {f.Value}" ) )}" );
		Console.WriteLine( $"{game}: motion: curves: {string.Join( ", ", segmentKinds.Select( f => $"{f.Key}-bit {f.Value}" ) )}" );
		Console.WriteLine( $"{game}: motion: archives per rig: {string.Join( ", ", rigUse.Select( r => $"{r.Key} {r.Value}" ) )}" );
		// Archives no rig fits: facial, shader-only and Sahelanthropus / other special rigs; show what they are
		var rigless = archives.Where( a => a.File != null && a.Rig == null ).ToList();
		if ( rigless.Count > 0 )
		{
			var groups = rigless.GroupBy( a => $"{a.File.UnitCount} units / {a.File.SegmentCount} segments" ).OrderByDescending( g => g.Count() );
			Console.WriteLine( $"{game}: motion: archives without a rig, by layout: {string.Join( "; ", groups.Take( 8 ).Select( g => $"{g.Key}: {g.Count()} (e.g. {Short( g.First().Path )})" ) )}" );
		}
		foreach ( var pair in unitTypes ) Console.WriteLine( $"{game}: motion: units ({pair.Key}, per decoded clip): {string.Join( ", ", pair.Value.Select( v => $"{v.Key} {v.Value}" ) )}" );
		if ( Env( "MOTION_BONES" ) == "1" )
			foreach ( var pair in skeletons )
				for ( int i = 0; i < pair.Value.Bones.Count; i++ )
				{
					var bone = pair.Value.Bones[i];
					Console.WriteLine( $"{game}: motion: bone {pair.Value.Recipe.Id} {i} {bone.Name} parent {( bone.Parent >= 0 ? pair.Value.Bones[bone.Parent].Name : "-" )} at {Show( bone.FoxPosition )}" );
				}
		foreach ( var pair in skeletons ) Console.WriteLine( $"{game}: motion: skeleton for {pair.Key}: {pair.Value.Recipe.Id} ({pair.Value.Bones.Count} bones)"
			+ ( missingBones.TryGetValue( pair.Key, out var gone ) && gone.Count > 0 ? $"; rig bones it lacks: {string.Join( " ", gone.Select( g => g.ToString( "x8" ) ) )}" : "; has every rig bone" ) );
		Console.WriteLine( $"{game}: motion: decoded {decoded} clips for their skeleton, {decodeFailures} failed; worst IK miss {worstIk * 100:0.0} cm ({worstIkAt})" );
		Console.WriteLine( $"{game}: motion: quaternions not unit length {nonUnit}, non-finite values {nonFinite}" );
		Console.WriteLine( $"{game}: motion: worst frame-to-frame jump in a curve {worstJump:0.0} deg ({worstJumpAt}); curves over {JumpWarnDegrees} deg: {jumpsOver}" );
		Console.WriteLine( $"{game}: motion: worst frame-to-frame jump in a decoded bone {worstDecodedJump:0.0} deg ({worstDecodedJumpAt})" );
		Console.WriteLine( $"{game}: motion: looping clips decoded {loopsDecoded}, with a bone turning over {LoopJumpWarnDegrees} deg in one frame {loopsJumpy}; worst {worstLoopJump:0.0} deg ({worstLoopJumpAt})" );
		foreach ( var problem in problems.Take( 30 ) ) Console.WriteLine( $"{game}: motion: ! {problem}" );
		foreach ( var w in worst.OrderByDescending( x => x.Angle ).Take( 8 ) ) Console.WriteLine( $"{game}: motion: worst {Env( "MOTION_WORST" )}: {w.Where}" );
		if ( worst.Count > 0 )
		{
			var twists = worst.Select( w => w.Where ).ToList();
			Console.WriteLine( $"{game}: motion: {Env( "MOTION_WORST" )} swings over 90 degrees in {worst.Count( w => w.Angle > 90 )} of {worst.Count} frames" );
		}
		if ( jointAngles.Count > 0 )
		{
			// How far each bone turns from its rest relative to its parent (every 4th frame): a plausibility check of the
			// rig semantics (a wrist or ankle that sits at 120 degrees in most clips would mean a wrong space)
			var lines = jointAngles.Where( j => j.Key.StartsWith( "SKL_0", StringComparison.Ordinal ) ).OrderBy( j => j.Key ).Select( j =>
			{
				var sorted = j.Value.OrderBy( x => x ).ToList();
				return $"{j.Key} {sorted[sorted.Count / 2]:0}/{sorted[(int)(sorted.Count * 0.95)]:0}/{sorted[sorted.Count - 1]:0}";
			} );
			Console.WriteLine( $"{game}: motion: local turn from rest, median/95%/max degrees: {string.Join( ", ", lines )}" );
		}
		failures += clipFailures + decodeFailures + nonFinite + (nonUnit > 0 ? 1 : 0);

		if ( Env( "MOTION_IDLES" ) is { } idles ) ListIdles( game, archives, int.TryParse( idles, out int top ) ? top : 10, clipNames );
		if ( Env( "MOTION_MOVES" ) is { } moves ) ListIdles( game, archives, int.TryParse( moves, out int top ) ? top : 10, clipNames, true );
		if ( Env( "MOTION_DUMP" ) is { } dump ) failures += Dump( game, archives, skeletons, clipNames, dump );
		if ( Env( "MOTION_LIST" ) is { } listed )
			foreach ( var archive in archives.Where( a => a.File != null ) )
				for ( int c = 0; c < archive.File.Entries.Count; c++ )
				{
					var hash = archive.File.Entries[c].PathHash;
					clipNames.TryGetValue( MtarFile.ClipKey( hash, game == "gz" ), out var name );
					if ( listed != "1" && ( name ?? "" ).IndexOf( listed, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
					GaniClip clip = null;
					try { clip = archive.File.ReadClip( c ); } catch ( Exception ) { }
					Console.WriteLine( $"{game}: motion: list {System.IO.Path.GetFileName( archive.Path )}#{c} {name?.Substring( name.LastIndexOf( '/' ) + 1 ) ?? hash.ToString( "x16" )}: "
						+ ( clip == null ? "unreadable" : $"{clip.FrameCount} frames{( clip.Looping ? ", looping" : "" )}" ) );
				}

		Console.WriteLine( $"{game}: motion: {( failures == 0 ? "OK" : failures + " FAILURES" )} ({watch.ElapsedMilliseconds} ms)" );
		return failures;
	}

	static string Short( string path ) => path.StartsWith( "/Assets/tpp/motion/mtar/", StringComparison.OrdinalIgnoreCase ) ? path.Substring( 24 ) : path;

	static int Bucket( int frames ) => frames < 2 ? frames : frames < 30 ? 2 : frames < 60 ? 30 : frames < 120 ? 60 : frames < 300 ? 120 : frames < 1000 ? 300 : 1000;

	static string Pct( long part, long whole ) => whole == 0 ? "-" : (100.0 * part / whole).ToString( "0.0" ) + "%";

	/// <summary>
	/// The rig an archive is written for: the rigs whose track ranges hold every segment the archive uses with the right kind
	/// of curve (rotation or vector) score by how many of its units they match; the human rig of the same game wins ties.
	/// </summary>
	public static string MatchRig( MtarFile file, Dictionary<string, FoxRig> rigs, out FoxRig rig )
	{
		rig = null;
		var layout = new List<GaniSegmentLayout>();
		if ( file.Layout != null ) foreach ( var unit in file.Layout.Units ) layout.AddRange( unit.Segments );
		else
		{
			for ( int i = 0; i < file.Entries.Count && layout.Count == 0; i++ )
			{
				try { foreach ( var unit in file.ReadClip( i ).Units ) layout.AddRange( unit.Layout.Segments ); }
				catch ( Exception ) { }
			}
		}
		if ( layout.Count == 0 ) return null;

		string best = null;
		int bestScore = 0;
		foreach ( var pair in rigs )
		{
			var candidate = pair.Value;
			if ( file.SegmentCount > candidate.TrackTotal + 1 ) continue;
			int score = 0;
			bool fits = true;
			foreach ( var segment in layout )
			{
				if ( !candidate.TrackOfSegment( segment.Id, out var unit, out int track ) ) { fits = false; break; }
				bool rotation = segment.Type == GaniSegmentType.Quaternion || segment.Type == GaniSegmentType.QuaternionDiff;
				if ( ExpectsRotation( unit, track ) is bool expected && expected != rotation ) { fits = false; break; }
				score++;
			}
			if ( !fits ) continue;
			if ( candidate.Units.Count == file.UnitCount ) score += 1000;
			if ( candidate.TrackTotal == file.SegmentCount ) score += 500;
			// Survive ships its own copy of human_finger beside The Phantom Pain's (same units): its own wins the tie
			bool ownCopy = score == bestScore && best != null && pair.Key.StartsWith( "/Assets/ssd/", StringComparison.OrdinalIgnoreCase ) && !best.StartsWith( "/Assets/ssd/", StringComparison.OrdinalIgnoreCase );
			if ( score > bestScore || ownCopy ) { bestScore = score; best = pair.Key; rig = candidate; }
		}
		return best;
	}

	/// <summary>Whether a rig track carries a rotation (true), a vector (false), or either (null).</summary>
	static bool? ExpectsRotation( RigUnit unit, int track )
	{
		switch ( unit.Type )
		{
			case RigUnitType.Root:
			case RigUnitType.Transform:
			case RigUnitType.LocalTransform:
				return track == 0;
			case RigUnitType.Orientation:
			case RigUnitType.LocalOrientation:
			case RigUnitType.MultiLocalOrientation:
				return true;
			case RigUnitType.TwoBone:
				return track == 1;
			case RigUnitType.Arm:
				return track != 1;
			case RigUnitType.AnimalLeg:
				return track != 1;
			default:
				return null;
		}
	}

	static void CheckCurve( GaniCurve curve, int frameCount, string where, ref int nonUnit, ref int nonFinite, ref double worstJump, ref string worstJumpAt, ref int jumpsOver, List<string> problems )
	{
		foreach ( var value in curve.Values )
		{
			if ( !float.IsFinite( value ) ) { nonFinite++; if ( problems.Count < 30 ) problems.Add( $"{where}: non-finite {curve}" ); return; }
		}
		if ( !curve.IsRotation )
		{
			for ( int k = 0; k < curve.KeyCount; k++ )
				if ( curve.VectorKey( k ).Length() > 1000 && problems.Count < 30 ) problems.Add( $"{where}: vector {curve.VectorKey( k )} at key {k}" );
			return;
		}
		for ( int k = 0; k < curve.KeyCount; k++ )
		{
			float length = curve.RotationKey( k ).Length();
			if ( Math.Abs( length - 1 ) > 1e-3f ) { nonUnit++; if ( problems.Count < 30 ) problems.Add( $"{where}: quaternion length {length}" ); }
		}
		if ( curve.Type == GaniSegmentType.QuaternionDiff ) return;
		bool over = false;
		var previous = curve.SampleRotation( 0 );
		for ( int f = 1; f <= frameCount; f++ )
		{
			var q = curve.SampleRotation( f );
			double jump = Angle( previous, q );
			if ( jump > worstJump ) { worstJump = jump; worstJumpAt = $"{where} frame {f}"; }
			over |= jump > JumpWarnDegrees;
			previous = q;
		}
		if ( over ) jumpsOver++;
	}

	static void CheckDecoded( AnimationClip clip, string where, ref int nonUnit, ref int nonFinite, ref double worstJump, ref string worstJumpAt, List<string> problems )
	{
		foreach ( var track in clip.Tracks.Values )
		{
			for ( int f = 0; f < track.Rotations.Length; f++ )
			{
				var q = track.Rotations[f];
				if ( !float.IsFinite( q.X ) || !float.IsFinite( q.Y ) || !float.IsFinite( q.Z ) || !float.IsFinite( q.W ) ) { nonFinite++; if ( problems.Count < 30 ) problems.Add( $"{where}: {track.BoneName} frame {f} non-finite" ); break; }
				if ( Math.Abs( q.Length() - 1 ) > 1e-3f ) nonUnit++;
				if ( f > 0 )
				{
					double jump = Angle( track.Rotations[f - 1], q );
					if ( jump > worstJump ) { worstJump = jump; worstJumpAt = $"{where} {track.BoneName} frame {f}"; }
				}
			}
			if ( track.Positions != null )
				foreach ( var p in track.Positions )
					if ( !float.IsFinite( p.X + p.Y + p.Z ) ) { nonFinite++; break; }
		}
	}

	static double Angle( Quaternion a, Quaternion b )
	{
		double dot = Math.Min( 1, Math.Abs( Quaternion.Dot( Quaternion.Normalize( a ), Quaternion.Normalize( b ) ) ) );
		return 2 * Math.Acos( dot ) * 180 / Math.PI;
	}

	/// <summary>Clip path hashes (QAR PathCode64 without the extension bits) to paths, from MOTION_NAMES files and guesses.</summary>
	static Dictionary<ulong, string> LoadNames( string game )
	{
		var map = new Dictionary<ulong, string>();
		void Add( string path )
		{
			path = path.Trim();
			if ( path.Length == 0 || path[0] != '/' ) return;
			map[MtarFile.HashClipPath( path, game == "gz" )] = path.EndsWith( ".gani", StringComparison.Ordinal ) ? path.Substring( 0, path.Length - 5 ) : path;
		}
		if ( Env( "MOTION_NAMES" ) is { } files )
			foreach ( var file in files.Split( ',' ) )
				if ( File.Exists( file ) ) foreach ( var line in File.ReadLines( file ) ) Add( line );
		if ( Env( "MOTION_GUESS" ) == "1" )
			foreach ( var path in GuessNames() ) Add( path );
		if ( map.Count > 0 ) Console.WriteLine( $"{game}: motion: {map.Count} candidate clip paths" );
		return map;
	}

	/// <summary>Soldier-style clip paths: bodies/&lt;kind&gt;/&lt;kind&gt;&lt;weapon&gt;/&lt;...&gt;_&lt;stance&gt;_&lt;action&gt;.</summary>
	static IEnumerable<string> GuessNames()
	{
		var kinds = new[] { "enem", "enet", "snap", "snam", "prs0", "hos0", "dds0", "wss0", "chd0", "ish0", "qui0", "ocep", "kaz0" };
		var weapons = new[] { "asr", "smg", "non", "hgn", "sgn", "mgn", "snp", "msl", "rdy", "bud", "mis", "zmb" };
		var stances = new[] { "s", "q", "c", "p", "f", "sq", "cr", "st" };
		var actions = new[] { "idl", "idl_l", "idl_r", "idl_a", "idl_b", "idl_lp", "idl1", "idl2", "wlk", "wlk_f", "wlk_l", "wlk_lp", "wk", "wk_f", "rn", "rn_f", "run", "run_f", "run_l", "dsh", "dsh_f", "rdy", "rdy_idl", "aim", "aim_idl", "hld_idl", "pat_idl", "pat_wlk", "cau_idl", "cau_wlk", "alt_idl", "alt_wlk", "alt_run", "nml_idl", "nml_wlk", "nml_run" };
		foreach ( var kind in kinds )
			foreach ( var weapon in weapons )
			{
				string group = kind + weapon;
				foreach ( var stance in stances )
					foreach ( var action in actions )
						yield return $"/Assets/tpp/motion/SI_game/fani/bodies/{kind}/{group}/{group}_{stance}_{action}";
			}
	}

	/// <summary>One built character per rig: the recipe naming it (the human rig: MOTION_CHARACTER or a rifleman).</summary>
	static Dictionary<string, CharacterGeometry> BuildSkeletons( string game, FileIndex index, PackageIndex packages, List<string> rigPaths )
	{
		var result = new Dictionary<string, CharacterGeometry>( StringComparer.OrdinalIgnoreCase );
		try
		{
			FormVariationLibrary variations = null;
			TableDressing dressing = null;
			if ( game != "gz" )
			{
				variations = new FormVariationLibrary( index, packages );
				variations.EnsureLoaded();
				dressing = new TableDressing( index, packages, variations, new TextureLibrary( index, packages ), SoldierTables.Read( index, new List<string>(), FoxContent.FromName( game ) ), FoxContent.FromName( game ) );
			}
			FoxDataNames partsNames = null;
			if ( packages.Unnamed > 0 ) { partsNames = new FoxDataNames(); partsNames.AddKnownPaths( index, packages ); }
			var catalog = CharacterCatalog.Build( index, packages, partsNames, dressing, FoxContent.FromName( game ) );
			var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault(), dressing, partsNames );
			string wanted = Env( "MOTION_CHARACTER" ) ?? (game == "gz" ? "uss0_main0_def_v00" : game == "survive" ? "survivor_m" : "svs0_rfl_v00_a");
			foreach ( var rigPath in rigPaths )
			{
				CharacterRecipe recipe = null;
				if ( rigPath.EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase ) )
					recipe = catalog.Recipes.FirstOrDefault( r => string.Equals( r.Id, wanted, StringComparison.OrdinalIgnoreCase ) );
				recipe ??= catalog.Recipes.FirstOrDefault( r => string.Equals( r.Rig, rigPath, StringComparison.OrdinalIgnoreCase ) );
				if ( recipe == null ) { Console.WriteLine( $"{game}: motion: no character names {rigPath}" ); continue; }
				var geometry = builder.Build( recipe );
				result[rigPath] = geometry;
			}
		}
		catch ( Exception e ) { Console.WriteLine( $"{game}: motion: ! building skeletons: {e.GetType().Name}: {e.Message}" ); }
		return result;
	}

	static void ListIdles( string game, List<Archive> archives, int top, Dictionary<ulong, string> clipNames, bool moving = false )
	{
		foreach ( var archive in archives )
		{
			if ( archive.File == null || archive.RigPath == null || !archive.RigPath.EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase ) ) continue;
			var candidates = new List<(int Index, int Frames, float Travel, float Spread)>();
			for ( int c = 0; c < archive.File.Entries.Count; c++ )
			{
				GaniClip clip;
				try { clip = archive.File.ReadClip( c ); } catch ( Exception ) { continue; }
				if ( !clip.Looping || clip.FrameCount < 30 ) continue;
				var root = clip.Units.FirstOrDefault()?.Curves.FirstOrDefault( k => k != null && !k.IsRotation );
				float travel = root == null ? 0 : (root.SampleVector( clip.FrameCount ) - root.SampleVector( 0 )).Length();
				// How much the waist moves: idles barely do
				var waist = clip.Units.Count > 1 ? clip.Units[1].Curves.FirstOrDefault( k => k != null && !k.IsRotation ) : null;
				float spread = 0;
				if ( waist != null )
					for ( int f = 0; f <= clip.FrameCount; f++ ) spread = Math.Max( spread, (waist.SampleVector( f ) - waist.SampleVector( 0 )).Length() );
				if ( moving ? travel < 0.3f : travel > 0.05f ) continue;
				candidates.Add( (c, clip.FrameCount, travel, spread) );
			}
			if ( candidates.Count == 0 ) continue;
			Console.WriteLine( $"{game}: motion: {( moving ? "travelling" : "idle-like" )} loops in {archive.Path}: {candidates.Count}" );
			var order = moving ? candidates.OrderBy( x => x.Travel / x.Frames ) : candidates.OrderBy( x => x.Spread ).ThenByDescending( x => x.Frames );
			foreach ( var candidate in order.Take( top ) )
			{
				var hash = archive.File.Entries[candidate.Index].PathHash;
				clipNames.TryGetValue( MtarFile.ClipKey( hash, game == "gz" ), out var name );
				Console.WriteLine( $"{game}: motion:   #{candidate.Index} {hash:x16} {name ?? "(unnamed)"}: {candidate.Frames} frames, root travel {candidate.Travel * 100:0.0} cm"
					+ ( moving ? $" ({candidate.Travel / candidate.Frames * 60:0.00} m/s at 60 fps; if the loop is two steps, {60.0 * 60 * 2 / candidate.Frames:0} steps a minute)" : $", waist moves {candidate.Spread * 100:0.0} cm" ) );
			}
		}
	}

	static int Dump( string game, List<Archive> archives, Dictionary<string, CharacterGeometry> skeletons, Dictionary<ulong, string> clipNames, string spec )
	{
		var split = spec.Split( '#' );
		var archive = archives.FirstOrDefault( a => a.File != null && a.Path.IndexOf( split[0], StringComparison.OrdinalIgnoreCase ) >= 0 );
		if ( archive == null ) { Console.WriteLine( $"{game}: motion: no archive matches {split[0]}" ); return 0; }
		int clipIndex = -1;
		string key = split.Length > 1 ? split[1] : "0";
		if ( int.TryParse( key, out int number ) ) clipIndex = number;
		else
		{
			// An exact clip name first, then part of a name or hash
			for ( int pass = 0; pass < 2 && clipIndex < 0; pass++ )
				for ( int c = 0; c < archive.File.Entries.Count && clipIndex < 0; c++ )
				{
					var hash = archive.File.Entries[c].PathHash;
					clipNames.TryGetValue( MtarFile.ClipKey( hash, game == "gz" ), out var name );
					if ( pass == 0 ? name != null && name.EndsWith( "/" + key, StringComparison.OrdinalIgnoreCase )
						: hash.ToString( "x16" ).Contains( key.ToLowerInvariant() ) || (name != null && name.IndexOf( key, StringComparison.OrdinalIgnoreCase ) >= 0) )
						clipIndex = c;
				}
		}
		if ( clipIndex < 0 || clipIndex >= archive.File.Entries.Count ) { Console.WriteLine( $"{game}: motion: no clip {key} in {archive.Path}" ); return 0; }

		var entry = archive.File.Entries[clipIndex];
		clipNames.TryGetValue( MtarFile.ClipKey( entry.PathHash, game == "gz" ), out var clipName );
		var clip = archive.File.ReadClip( clipIndex );
		Console.WriteLine( $"{game}: motion: dump {archive.Path}#{clipIndex} {entry.PathHash:x16} {clipName ?? "(unnamed)"}: {clip}, looping {clip.Looping}, rig {archive.RigPath}" );
		foreach ( var p in clip.Parameters ) Console.WriteLine( $"    parameter {p.Key:x8} = {p.Value}" );
		foreach ( var unit in clip.Units )
		{
			Console.WriteLine( $"    unit {unit.NameHash:x8} flags {unit.Flags}" );
			for ( int s = 0; s < unit.Curves.Length; s++ )
			{
				var curve = unit.Curves[s];
				if ( curve == null ) { Console.WriteLine( $"      segment {unit.Layout.Segments[s].Id}: none" ); continue; }
				string first = curve.IsRotation ? Show( curve.RotationKey( 0 ) ) : Show( curve.VectorKey( 0 ) );
				string last = curve.IsRotation ? Show( curve.RotationKey( curve.KeyCount - 1 ) ) : Show( curve.VectorKey( curve.KeyCount - 1 ) );
				string jumpNote = "";
				if ( curve.IsRotation )
				{
					double most = 0;
					int at = 0;
					for ( int k = 1; k < curve.KeyCount; k++ )
					{
						double jump = Angle( curve.RotationKey( k - 1 ), curve.RotationKey( k ) );
						if ( jump > most ) { most = jump; at = k; }
					}
					if ( most > 20 ) jumpNote = $", largest key step {most:0} deg into key {at} (frame {curve.Frames[at]}): {Show( curve.RotationKey( at - 1 ) )} -> {Show( curve.RotationKey( at ) )}";
				}
				Console.WriteLine( $"      segment {unit.Layout.Segments[s].Id}: {curve}, first {first}, last (frame {curve.Frames[curve.KeyCount - 1]}) {last}{jumpNote}" );
			}
		}

		if ( archive.Rig == null || !skeletons.TryGetValue( archive.RigPath, out var geometry ) ) return 0;
		var report = new MotionDecodeReport();
		var decoded = MotionDecoder.Decode( clip, archive.Rig, geometry, $"{archive.Path}#{clipIndex}", Options(), report );
		if ( decoded == null ) { Console.WriteLine( $"{game}: motion: nothing decoded" ); return 1; }
		decoded.Name = clipName ?? entry.PathHash.ToString( "x16" );
		Console.WriteLine( $"{game}: motion: decoded {decoded}; units used {string.Join( ", ", report.UnitsUsed.Select( u => $"{u.Key} {u.Value}" ) )}; skipped {string.Join( ", ", report.UnitsSkipped.Select( u => $"{u.Key} {u.Value}" ) )};"
			+ $" worst IK miss {report.WorstIkMiss * 100:0.0} cm; root travel {Show( report.RootTravel )} m ({report.RootTravel.Length() / Math.Max( 1, clip.FrameCount ) * 60:0.00} m/s at 60 fps)" );

		int frames = int.TryParse( Env( "MOTION_FRAMES" ), out int f ) ? f : 3;
		var bones = geometry.Bones;
		var main = new[] { "SKL_000_WAIST", "SKL_001_SPINE", "SKL_002_CHEST", "SKL_004_HEAD", "SKL_010_LSHLD", "SKL_011_LUARM", "SKL_012_LFARM", "SKL_013_LHAND", "SKL_030_LTHIGH", "SKL_031_LLEG", "SKL_032_LFOOT", "SKL_040_RTHIGH", "SKL_042_RFOOT" };
		foreach ( var name in main )
		{
			int b = bones.FindIndex( x => x.Name == name );
			if ( b < 0 || !decoded.Tracks.TryGetValue( bones[b].NameHash, out var track ) ) continue;
			for ( int i = 0; i < Math.Min( frames, decoded.FrameCount ); i++ )
				Console.WriteLine( $"    {name,-16} frame {i}: rotation {Show( track.Rotations[i] )}{( track.Positions != null ? " position " + Show( track.Positions[i] ) : "" )}" );
		}

		// Hand check: frame 0 against the bind pose, both measured from the ground (bind: the soles)
		float ground = geometry.GroundOffset / FmdlCoordinates.Scale;
		var world = Pose( bones, decoded, 0 );
		for ( int i = 0; i < world.Length; i++ ) world[i].Y += ground;
		float lowest = float.MaxValue;
		foreach ( var name in new[] { "SKL_000_WAIST", "SKL_002_CHEST", "SKL_004_HEAD", "SKL_013_LHAND", "SKL_023_RHAND", "SKL_032_LFOOT", "SKL_042_RFOOT", "SKL_033_LTOE", "SKL_043_RTOE" } )
		{
			int b = bones.FindIndex( x => x.Name == name );
			if ( b < 0 ) continue;
			Console.WriteLine( $"    check {name,-14} bind {Show( bones[b].FoxPosition + new Vector3( 0, ground, 0 ) )}  frame 0 {Show( world[b] )}" );
		}
		foreach ( var p in world ) lowest = Math.Min( lowest, p.Y );
		var worldTurn = PoseRotations( bones, decoded, 0 );
		foreach ( var (forearm, hand, along) in new[] { ("SKL_012_LFARM", "SKL_013_LHAND", Vector3.UnitX), ("SKL_022_RFARM", "SKL_023_RHAND", -Vector3.UnitX) } )
		{
			int a = bones.FindIndex( x => x.Name == forearm ), b = bones.FindIndex( x => x.Name == hand );
			if ( a < 0 || b < 0 ) continue;
			var forearmDirection = Vector3.Normalize( world[b] - world[a] );
			var handDirection = Vector3.Transform( along, worldTurn[b] );
			var forearmTwist = Vector3.Transform( Vector3.UnitY, worldTurn[a] );
			var handUp = Vector3.Transform( Vector3.UnitY, worldTurn[b] );
			Console.WriteLine( $"    check wrist {hand}: forearm {Show( forearmDirection )}, hand {Show( handDirection )}, bend {Math.Acos( Math.Clamp( Vector3.Dot( forearmDirection, handDirection ), -1, 1 ) ) * 180 / Math.PI:0} deg; forearm up {Show( forearmTwist )}, hand up {Show( handUp )}" );
		}
		// MOTION_AIM=1: per frame, where a gun in the right hand points (the hand's Fox -X) and where the hands and head are
		if ( Env( "MOTION_AIM" ) == "1" )
		{
			int rh = bones.FindIndex( x => x.Name == "SKL_023_RHAND" ), lh = bones.FindIndex( x => x.Name == "SKL_013_LHAND" ), hd = bones.FindIndex( x => x.Name == "SKL_004_HEAD" );
			for ( int k = 0; k < decoded.FrameCount && rh >= 0 && hd >= 0; k++ )
			{
				var at = Pose( bones, decoded, k );
				var turn = PoseRotations( bones, decoded, k );
				var barrel = Vector3.Transform( -Vector3.UnitX, turn[rh] );
				double yaw = Math.Atan2( barrel.X, barrel.Z ) * 180 / Math.PI, pitch = Math.Asin( Math.Clamp( barrel.Y, -1f, 1f ) ) * 180 / Math.PI;
				Console.WriteLine( $"    aim frame {k}: barrel {Show( barrel )} (yaw {yaw:0}, pitch {pitch:0}), right hand {Show( at[rh] )}, left hand {Show( at[lh] )}, head {Show( at[hd] )}" );
			}
		}
		// Where the right hand's own axes point (Fox space; the character faces +Z, up is +Y): which one a gun at
		// CNP_RIGHT_HAND has to lie along
		int rhand = bones.FindIndex( x => x.Name == "SKL_023_RHAND" );
		if ( rhand >= 0 )
			Console.WriteLine( $"    check right hand axes: x {Show( Vector3.Transform( Vector3.UnitX, worldTurn[rhand] ) )}, y {Show( Vector3.Transform( Vector3.UnitY, worldTurn[rhand] ) )}, "
				+ $"z {Show( Vector3.Transform( Vector3.UnitZ, worldTurn[rhand] ) )}" );
		Console.WriteLine( $"    check lowest bone at frame 0: {lowest:0.000} m above the ground (bind {bones.Min( x => x.FoxPosition.Y ) + ground:0.000}); model origin {ground:0.000} m above the soles" );
		return 0;
	}

	/// <summary>Bone positions (Fox space) at a frame: the clip's local tracks, bind offsets for the rest.</summary>
	public static Vector3[] Pose( IReadOnlyList<CharacterBone> bones, AnimationClip clip, int frame )
	{
		var rotation = new Quaternion[bones.Count];
		var position = new Vector3[bones.Count];
		for ( int i = 0; i < bones.Count; i++ )
		{
			int parent = bones[i].Parent;
			var offset = parent >= 0 ? bones[i].FoxPosition - bones[parent].FoxPosition : bones[i].FoxPosition;
			var local = Quaternion.Identity;
			if ( clip.Tracks.TryGetValue( bones[i].NameHash, out var track ) )
			{
				local = track.Rotations[frame];
				if ( track.Positions != null ) offset = track.Positions[frame];
			}
			if ( parent >= 0 )
			{
				rotation[i] = rotation[parent] * local;
				position[i] = position[parent] + Vector3.Transform( offset, rotation[parent] );
			}
			else
			{
				rotation[i] = local;
				position[i] = offset;
			}
		}
		return position;
	}

	/// <summary>Decoding as the mount will: in place (the geometry overload puts the root relative to the unlifted origin).</summary>
	public static MotionDecodeOptions Options() => new MotionDecodeOptions { RecentreRoot = Env( "MOTION_RECENTRE" ) == "1" };

	/// <summary>Bone rotations (Fox space, character frame) at a frame.</summary>
	public static Quaternion[] PoseRotations( IReadOnlyList<CharacterBone> bones, AnimationClip clip, int frame )
	{
		var rotation = new Quaternion[bones.Count];
		for ( int i = 0; i < bones.Count; i++ )
		{
			var local = clip.Tracks.TryGetValue( bones[i].NameHash, out var track ) ? track.Rotations[frame] : Quaternion.Identity;
			rotation[i] = bones[i].Parent >= 0 ? rotation[bones[i].Parent] * local : local;
		}
		return rotation;
	}

	static string Show( Quaternion q ) => $"({q.X:0.0000}, {q.Y:0.0000}, {q.Z:0.0000}, {q.W:0.0000})";
	static string Show( Vector3 v ) => $"({v.X:0.000}, {v.Y:0.000}, {v.Z:0.000})";

	static int Extract( string game, FileIndex index, PackageIndex packages, string outDir )
	{
		int n = 0;
		foreach ( var ext in new[] { "mtar", "mtard", "frig" } )
		{
			foreach ( var file in packages.WithExtension( ext ) )
			{
				var path = Path.Combine( outDir, game, (file.Path ?? ("unnamed/" + file.Package.Id + "_" + file.Index)).TrimStart( '/' ) );
				if ( File.Exists( path ) ) continue;
				Directory.CreateDirectory( Path.GetDirectoryName( path ) );
				File.WriteAllBytes( path, packages.Read( file ) );
				n++;
			}
		}
		Console.WriteLine( $"{game}: motion: extracted {n} files to {outDir}" );
		return 0;
	}
}
