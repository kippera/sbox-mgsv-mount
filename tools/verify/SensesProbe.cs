using System;
using System.Collections.Generic;
using FoxEngine.Formats;

/// <summary>
/// SENSES=1: reads the game's soldier sight and hearing table (<see cref="SoldierSenses"/>) and checks it against the
/// built-in defaults, which copy TPP's values. Ground Zeroes has no such script, so it falls back to the defaults.
/// Returns the number of failures.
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
		var defaults = SoldierSenses.Defaults();
		foreach ( var set in defaults.Sight )
		{
			var read = senses.SightFor( set.Key );
			for ( int band = 0; band < 4; band++ )
			{
				var a = set.Value.Cones[band]; var b = read.Cones[band];
				if ( a.Distance != b.Distance || a.HorizontalAngle != b.HorizontalAngle || a.VerticalAngle != b.VerticalAngle )
				{
					Console.WriteLine( $"{game}: senses: ! default {set.Key} {(SightBand)band} is {a}, the game's is {b}" );
					failures++;
				}
			}
		}
		foreach ( var weather in defaults.Hearing )
			foreach ( var range in weather.Value )
				if ( senses.HearingRange( range.Key, weather.Key ) != range.Value )
				{
					Console.WriteLine( $"{game}: senses: ! default hearing {weather.Key}.{range.Key} is {range.Value}, the game's is {senses.HearingRange( range.Key, weather.Key )}" );
					failures++;
				}
		Console.WriteLine( $"{game}: senses: defaults {( failures == 0 ? "match the game" : $"differ in {failures} values" )}" );
		return failures + problems.Count;
	}

	static IEnumerable<string> Pairs( Dictionary<string, float> values )
	{
		foreach ( var pair in values ) yield return $"{pair.Key} {pair.Value}";
	}
}
