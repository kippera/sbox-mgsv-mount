using System;
using System.Collections.Generic;
using System.Linq;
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
/// frame counts against the archives). Returns the number of failures.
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
		}

		foreach ( var pair in BossProfiles.All )
		{
			Console.WriteLine( $"{game}: senses: boss {pair.Key}: {pair.Value.Count} attacks" );
			var roles = new HashSet<string>();
			for ( var s = MotionCatalog.Find( pair.Key ); s != null; s = MotionCatalog.Find( s.Base ) )
				foreach ( var clip in s.Clips ) roles.Add( clip.Role );
			if ( roles.Count == 0 ) { Console.WriteLine( $"{game}: senses: ! {pair.Key}: no such Survive motion set" ); failures++; }
			failures += Attacks( game, pair.Key, pair.Value, roles );
		}
		Console.WriteLine( $"{game}: senses: {WandererProfiles.All.Count} wanderer profiles, {failures} failures" );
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
			else if ( attack.MaxRange < attack.MinRange || attack.Cooldown <= 0 || attack.Damage <= 0 ) problem = "bad range, cooldown or damage";
			if ( problem == null ) continue;
			Console.WriteLine( $"{game}: senses: ! {set} {attack.Name}: {problem}" );
			failures++;
		}
		return failures;
	}

	static string Round( SightSet set ) => string.Join( "; ", set.Cones.Select( c => c.IsEmpty ? "none" : $"{Math.Round( c.Distance, 2 )} m, {Math.Round( c.HorizontalAngle, 1 )}x{Math.Round( c.VerticalAngle, 1 )} deg" ) );

	static IEnumerable<string> Pairs( Dictionary<string, float> values )
	{
		foreach ( var pair in values ) yield return $"{pair.Key} {pair.Value}";
	}
}
