using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// SENSES=1: reads the game's soldier sight and hearing table (<see cref="SoldierSenses"/>) and checks it against the
/// built-in defaults, which copy TPP's values. Ground Zeroes has no such script, so it falls back to the defaults.
/// Metal Gear Survive ships its own copy, which changes the night set and the fog rate: there the differences are
/// listed as notes, not failures, and the probe goes on to the wanderers (<see cref="WandererProfiles"/>): Survive's
/// boss table (BossParameterTables.lua), the sight set each profile sees by, day and night (scaled by the soldier
/// table's night set over its base set, as the mount does), each profile's motion set and clips (a missing set, sight
/// set or walk clip is a failure), and the stage 3c attacks of the profiles and the statue bosses (<see cref="BossProfiles"/>):
/// an attack whose clip role the set lacks, or a hit frame past its clip's end, is a failure (MOTIONCAT=1 checks the
/// frame counts against the archives); a muzzle point (<see cref="MuzzlePoint"/>) whose written-in offset or way differs
/// from its connection points in the game's files is one too. Returns the number of failures.
/// </summary>
public static class SensesProbe
{
	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "SENSES" ) != "1" ) return 0;
		var problems = new List<string>();
		var senses = SoldierSenses.Read( index, problems, FoxContent.FromName( game ) );
		foreach ( var problem in problems ) Console.WriteLine( $"{game}: senses: ! {problem}" );
		if ( senses == null )
		{
			Console.WriteLine( $"{game}: senses: no {SoldierSenses.Script}; soldiers use the defaults" );
			return problems.Count;
		}
		Console.WriteLine( $"{game}: senses: {senses}" );
		foreach ( var pair in senses.Sight ) Console.WriteLine( $"{game}: senses:   sight {pair.Key,-14} {pair.Value}" );
		foreach ( var pair in senses.Weather ) Console.WriteLine( $"{game}: senses:   weather {pair.Key,-10} distance x{pair.Value.Distance}, angle x{pair.Value.Angle}" );
		foreach ( var pair in senses.Hearing ) Console.WriteLine( $"{game}: senses:   hearing {pair.Key,-10} {string.Join( ", ", Pairs( pair.Value ) )}" );
		Console.WriteLine( $"{game}: senses:   life {string.Join( ", ", Pairs( senses.Life ) )}" );

		// The defaults must agree with the game's own table, or a Ground Zeroes-only install would play differently
		int failures = 0;
		bool survive = game == "survive";
		string mark = survive ? "note:" : "!";
		var defaults = SoldierSenses.Defaults();
		foreach ( var set in defaults.Sight )
		{
			var read = senses.SightFor( set.Key );
			for ( int band = 0; band < 4; band++ )
			{
				var a = set.Value.Cones[band]; var b = read.Cones[band];
				// Two empty cones agree whatever their numbers (Survive's night far cone is 41 m wide 0 degrees)
				if ( a.IsEmpty && b.IsEmpty ) continue;
				if ( a.Distance != b.Distance || a.HorizontalAngle != b.HorizontalAngle || a.VerticalAngle != b.VerticalAngle )
				{
					Console.WriteLine( $"{game}: senses: {mark} default {set.Key} {(SightBand)band} is {a}, the game's is {b}" );
					failures++;
				}
			}
		}
		foreach ( var weather in defaults.Hearing )
			foreach ( var range in weather.Value )
				if ( senses.HearingRange( range.Key, weather.Key ) != range.Value )
				{
					Console.WriteLine( $"{game}: senses: {mark} default hearing {weather.Key}.{range.Key} is {range.Value}, the game's is {senses.HearingRange( range.Key, weather.Key )}" );
					failures++;
				}
		Console.WriteLine( $"{game}: senses: defaults {( failures == 0 ? "match the game" : $"differ in {failures} values" )}" );
		if ( !survive ) return failures + problems.Count;
		return Wanderers( game, index, senses ) + problems.Count;
	}

	/// <summary>Survive: the boss table and what each wanderer profile sees by, walks and runs with.</summary>
	static int Wanderers( string game, FileIndex index, SoldierSenses soldier )
	{
		int failures = 0;
		var problems = new List<string>();
		var boss = SoldierSenses.Read( index, problems, FoxContent.Survive, SoldierSenses.BossScript, SoldierSenses.BossFunction );
		foreach ( var problem in problems ) Console.WriteLine( $"{game}: senses: ! {problem}" );
		failures += problems.Count;
		if ( boss == null )
		{
			Console.WriteLine( $"{game}: senses: ! no {SoldierSenses.BossScript}" );
			failures++;
			boss = soldier;
		}
		else
		{
			Console.WriteLine( $"{game}: senses: boss table {boss}" );
			foreach ( var name in new[] { "base", "night", "combat" } ) Console.WriteLine( $"{game}: senses:   boss sight {name,-9} {boss.SightFor( name )}" );
			foreach ( var pair in boss.Weather ) Console.WriteLine( $"{game}: senses:   boss weather {pair.Key,-10} distance x{pair.Value.Distance}, angle x{pair.Value.Angle}" );
		}

		foreach ( var profile in WandererProfiles.All )
		{
			var table = profile.Table == WandererTable.Boss ? boss : soldier;
			Console.WriteLine( $"{game}: senses: wanderer {profile}" );
			if ( !table.Sight.ContainsKey( profile.Sight ) )
			{
				Console.WriteLine( $"{game}: senses: ! {profile.Set}: no {profile.Sight} sight set in its table" );
				failures++;
				continue;
			}
			var day = table.SightFor( profile.Sight );
			var night = day.ScaledLike( soldier.SightFor( "base" ), soldier.SightFor( "night" ) );
			Console.WriteLine( $"{game}: senses:   day   {day}" );
			Console.WriteLine( $"{game}: senses:   night {Round( night )}" );
			var set = MotionCatalog.Find( profile.Set );
			if ( set == null || set.Game != FoxGame.Survive )
			{
				Console.WriteLine( $"{game}: senses: ! {profile.Set}: no such Survive motion set" );
				failures++;
				continue;
			}
			var roles = new HashSet<string>();
			for ( var s = set; s != null; s = MotionCatalog.Find( s.Base ) )
				foreach ( var clip in s.Clips ) roles.Add( clip.Role );
			Console.WriteLine( $"{game}: senses:   clips {string.Join( ", ", MotionRoles.Order.Where( roles.Contains ) )}" );
			if ( !roles.Contains( MotionRoles.Idle ) || ( profile.Kind != WandererKind.Sentinel && !roles.Contains( MotionRoles.Walk ) ) )
			{
				Console.WriteLine( $"{game}: senses: ! {profile.Set}: no idle or walk clip" );
				failures++;
			}
			if ( profile.Run > 0 && !roles.Contains( MotionRoles.Run ) )
			{
				Console.WriteLine( $"{game}: senses: ! {profile.Set}: a run speed but no run clip" );
				failures++;
			}
			failures += Attacks( game, profile.Set, profile.Attacks, roles );
			failures += Muzzles( game, index, profile.Set, profile.Attacks );
		}

		foreach ( var pair in BossProfiles.All )
		{
			Console.WriteLine( $"{game}: senses: boss {pair.Key}: {pair.Value.Count} attacks" );
			var roles = new HashSet<string>();
			for ( var s = MotionCatalog.Find( pair.Key ); s != null; s = MotionCatalog.Find( s.Base ) )
				foreach ( var clip in s.Clips ) roles.Add( clip.Role );
			if ( roles.Count == 0 ) { Console.WriteLine( $"{game}: senses: ! {pair.Key}: no such Survive motion set" ); failures++; }
			failures += Attacks( game, pair.Key, pair.Value, roles );
			failures += Muzzles( game, index, pair.Key, pair.Value );
		}
		// The huge ones that move (Shagohod drives, Gluttony and the Lord of Dust walk): a set with an idle and its moving loops, and attacks
		int machines = 0;
		foreach ( var machine in MachineProfiles.All )
		{
			machines++;
			Console.WriteLine( $"{game}: senses: machine {machine}  [{machine.Source}]" );
			var roles = new HashSet<string>();
			for ( var s = MotionCatalog.Find( machine.Set ); s != null; s = MotionCatalog.Find( s.Base ) )
				foreach ( var clip in s.Clips ) roles.Add( clip.Role );
			string problem = !roles.Contains( MotionRoles.Idle ) || machine.Gaits.Length == 0 || !machine.Gaits.All( g => roles.Contains( g.Role ) ) ? "its set lacks its idle or one of its moving loops"
				: BossProfiles.Find( machine.Set ) == null ? "no attacks (BossProfiles)"
				: machine.DriveSpeed <= 0 || machine.TurnRate <= 0 || machine.PivotRate <= 0 || machine.Gaits.Any( g => g.ClipSpeed <= 0 ) || machine.OpenGround <= 0
					|| machine.MaxPlayback < machine.MinPlayback || machine.RunSpeed > 0 && machine.RunBeyond <= machine.StopRange ? "bad speeds or ranges"
				// Its fastest speed must play its fastest loop no faster than it may (else its feet slide)
				: Math.Max( machine.DriveSpeed, machine.RunSpeed ) > machine.Gaits[^1].ClipSpeed * machine.MaxPlayback + 0.01f && machine.Walks ? "faster than its loops play" : null;
			if ( problem == null ) continue;
			Console.WriteLine( $"{game}: senses: ! machine {machine.Set}: {problem}" );
			failures++;
		}
		// The Lord of Dust's chain: the joints its segments hang on each other by, against the game's connection points
		if ( CharacterChains.Find( "kij0_main0_def_v00" ) is { } chain )
		{
			Console.WriteLine( $"{game}: senses: chain kij0: {chain.Count} segments {chain.Spacing} in apart, front joint {chain.FrontRest} in, back joint {chain.BackRest} in" );
			failures += Muzzles( game, index, "kij0 chain", new[] { new SurviveAttack { Name = "joints", Muzzles = new[] { chain.Front, chain.Back } } } );
		}
		// The flyers (Siren camera, Aerial): a set with an idle and a fly loop, every clip baked as stored (the flyer holds it up)
		int flyers = 0;
		foreach ( var flyer in FlyerProfiles.All )
		{
			flyers++;
			Console.WriteLine( $"{game}: senses: flyer {flyer}  [{flyer.Source}]" );
			var set = MotionCatalog.Find( flyer.Set );
			string problem = set == null ? "no such motion set"
				: !set.Clips.Exists( c => c.Role == MotionRoles.Idle ) || !set.Clips.Exists( c => c.Role == MotionRoles.Fly ) ? "its set has no idle and fly loops"
				: set.Clips.Exists( c => !c.AsAuthored ) ? "a clip of its set is lifted onto the floor"
				: WandererProfiles.Find( flyer.Set ) == null && BossProfiles.Find( flyer.Set ) == null ? "neither a wanderer nor a boss"
				: flyer.HoverLow <= flyer.Below || flyer.HoverHigh < flyer.HoverLow || flyer.Cruise <= 0 || flyer.Fast < flyer.Cruise || flyer.TurnRate <= 0 || flyer.Acceleration <= 0 ? "bad heights or speeds"
				: flyer.Circles && ( flyer.SwoopHeight <= flyer.Below * 0.75f || flyer.SightRange <= 0 || flyer.SwoopEvery <= 0 ) ? "bad swoop" : null;
			if ( problem == null ) continue;
			Console.WriteLine( $"{game}: senses: ! flyer {flyer.Set}: {problem}" );
			failures++;
		}
		Console.WriteLine( $"{game}: senses: {WandererProfiles.All.Count} wanderer profiles, {machines} machines, {flyers} flyers, {failures} failures" );
		return failures;
	}

	/// <summary>Lists a set's attacks; counts those whose clip role the set lacks or whose hit frames fall outside the clip.</summary>
	static int Attacks( string game, string set, IEnumerable<SurviveAttack> attacks, HashSet<string> roles )
	{
		int failures = 0;
		foreach ( var attack in attacks )
		{
			Console.WriteLine( $"{game}: senses:   attack {attack}  [{attack.Source}]" );
			string problem = null;
			if ( attack.Role != null && !roles.Contains( attack.Role ) ) problem = $"no {attack.Role} clip in the set";
			else if ( attack.Role != null && ( attack.Frames <= 0 || attack.HitFrames.Length == 0 || attack.HitFrames.Any( f => f < 0 || f >= attack.Frames ) ) ) problem = "hit frames outside the clip";
			else if ( attack.Role == null && attack.Kind is AttackKind.Strike or AttackKind.Lunge or AttackKind.Grab or AttackKind.Slam or AttackKind.Line ) problem = "a blow with no clip";
			else if ( attack.Travel > 0 && ( attack.TravelTo <= attack.TravelFrom || attack.TravelTo > attack.Frames ) ) problem = "travel frames outside the clip";
			else if ( attack.MaxRange < attack.MinRange || attack.Cooldown <= 0 || attack.Damage <= 0 && !attack.Harmless ) problem = "bad range, cooldown or damage";
			else if ( attack.Kind == AttackKind.Ram && ( attack.Speed <= 0 || attack.Duration <= 0 || MachineProfiles.Find( set ) == null ) ) problem = "a ram needs a speed, a duration and a machine that drives";
			else if ( attack.Ranged && ( attack.Rounds <= 0 || attack.Interval <= 0 && attack.Rounds > 1 ) ) problem = "no rounds";
			else if ( attack.Kind == AttackKind.Missile && ( attack.Speed <= 0 || attack.Radius <= 0 ) ) problem = "a missile with no speed or blast";
			else if ( attack.Muzzles.Length > 0 && !attack.Ranged && attack.Kind is not ( AttackKind.Beam or AttackKind.Ram or AttackKind.Breath ) ) problem = "muzzles on an attack that fires nothing";
			else if ( attack.Kind == AttackKind.Beam && ( attack.Muzzles.Length == 0 || attack.HitFrames.Length < 2 || attack.HitFrames.Length % 2 != 0 || !Rising( attack.HitFrames ) || attack.Reach <= 0 || attack.Radius <= 0 ) ) problem = "a beam needs a muzzle, start and end frames in pairs, a reach and a width";
			else if ( attack.Ranged && attack.Role != null && attack.Windup + ( attack.Rounds - 1 ) * attack.Interval > attack.Frames / 60f ) problem = "rounds past the end of its clip";
			if ( problem == null ) continue;
			Console.WriteLine( $"{game}: senses: ! {set} {attack.Name}: {problem}" );
			failures++;
		}
		return failures;
	}

	static PackageIndex packages;

	/// <summary>
	/// Each muzzle point of a set's attacks recomputed from the game's files: every link of its chain read from its .fcnp
	/// (a later link from the part hung at the point before, on that part's root or on one of its bones, whose bind place
	/// from the part's .fmdl counts), the first link's bone in the body's .fmdl, and the written-in offset and way
	/// compared (1 mm, 0.5 degrees). Counts the muzzles that don't match.
	/// </summary>
	static int Muzzles( string game, FileIndex index, string set, IEnumerable<SurviveAttack> attacks )
	{
		int failures = 0;
		foreach ( var attack in attacks )
			foreach ( var muzzle in attack.Muzzles )
			{
				packages ??= PackageScanner.Build( index, null, out _ );
				string problem = Recompute( muzzle, out var offset, out var forward );
				if ( problem == null && Vector3.Distance( offset, muzzle.Offset ) > 0.001f ) problem = $"offset is ({offset.X:0.####}, {offset.Y:0.####}, {offset.Z:0.####}) in the files";
				if ( problem == null && Vector3.Dot( Vector3.Normalize( forward ), Vector3.Normalize( muzzle.Forward ) ) < MathF.Cos( 0.5f * MathF.PI / 180f ) ) problem = $"way is ({forward.X:0.###}, {forward.Y:0.###}, {forward.Z:0.###}) in the files";
				Console.WriteLine( $"{game}: senses:     muzzle {muzzle} ({muzzle.HashedBone}) via {string.Join( " > ", muzzle.Chain )}: {problem ?? ( muzzle.Placed ? "placed by us; the bone is the model's" : "matches the files" )}" );
				if ( problem != null ) failures++;
			}
		if ( failures > 0 ) Console.WriteLine( $"{game}: senses: ! {set}: {failures} muzzle points don't match the game's files" );
		return failures;
	}

	static string Recompute( MuzzlePoint muzzle, out Vector3 offset, out Vector3 forward )
	{
		offset = Vector3.Zero;
		forward = Vector3.UnitZ;
		if ( muzzle.Chain.Length == 0 ) return "no chain";
		if ( muzzle.Placed )
		{
			// Ours, on a body with no connection point there: only the bone is checked
			var body = Find( muzzle.Chain[0] + ".fmdl" );
			if ( body == null ) return $"no {muzzle.Chain[0]}.fmdl";
			ulong hash = FmdlNames.Hash( muzzle.Bone );
			if ( !FmdlFile.Read( packages.ReadMemory( body ).Span ).Bones.Exists( b => b.NameHash == hash ) ) return $"{muzzle.Bone} isn't a bone of {muzzle.Chain[0]}.fmdl";
			offset = muzzle.Offset;
			forward = muzzle.Forward;
			return null;
		}
		var rotation = Quaternion.Identity;
		for ( int i = 0; i < muzzle.Chain.Length; i++ )
		{
			var link = muzzle.Chain[i].Split( '#' );
			if ( link.Length != 2 ) return $"bad link {muzzle.Chain[i]}";
			var file = Find( link[0] + ".fcnp" );
			if ( file == null ) return $"no {link[0]}.fcnp";
			var point = ConnectPointFile.Read( packages.ReadMemory( file ).Span ).Find( link[1] );
			if ( point == null ) return $"no {link[1]} in {link[0]}.fcnp";
			var model = Find( link[0] + ".fmdl" );
			if ( model == null ) return $"no {link[0]}.fmdl";
			var bones = FmdlFile.Read( packages.ReadMemory( model ).Span ).Bones;
			ulong parent = FmdlNames.Hash( point.Parent ?? "" );
			int bone = bones.FindIndex( b => b.NameHash == parent );
			if ( i == 0 )
			{
				// The body: the point's bone is the muzzle's bone
				if ( !string.Equals( point.Parent, muzzle.Bone, StringComparison.OrdinalIgnoreCase ) ) return $"{link[1]} is on {point.Parent}, not {muzzle.Bone}";
				if ( bone < 0 ) return $"{muzzle.Bone} isn't a bone of {link[0]}.fmdl";
			}
			else
			{
				// A part hung at the point before: its root sits there; a point on another of its bones adds that bone's bind place
				if ( bone < 0 ) return $"{link[1]}'s bone {point.Parent} isn't in {link[0]}.fmdl";
				var at = bones[bone].WorldPosition;
				offset += Vector3.Transform( new Vector3( at.X, at.Y, at.Z ), rotation );
			}
			offset += Vector3.Transform( point.Translation, rotation );
			rotation = Quaternion.Normalize( rotation * point.Rotation );
		}
		forward = Vector3.Transform( Vector3.UnitZ, rotation );
		return null;
	}

	/// <summary>True when every frame comes after the one before.</summary>
	static bool Rising( int[] frames )
	{
		for ( int i = 1; i < frames.Length; i++ ) if ( frames[i] <= frames[i - 1] ) return false;
		return true;
	}

	static PackagedFile Find( string name ) =>
		packages.WithExtension( System.IO.Path.GetExtension( name ).TrimStart( '.' ) ).FirstOrDefault( f => f.Path.EndsWith( "/" + name, StringComparison.OrdinalIgnoreCase ) );

	static string Round( SightSet set ) => string.Join( "; ", set.Cones.Select( c => c.IsEmpty ? "none" : $"{Math.Round( c.Distance, 2 )} m, {Math.Round( c.HorizontalAngle, 1 )}x{Math.Round( c.VerticalAngle, 1 )} deg" ) );

	static IEnumerable<string> Pairs( Dictionary<string, float> values )
	{
		foreach ( var pair in values ) yield return $"{pair.Key} {pair.Value}";
	}
}
