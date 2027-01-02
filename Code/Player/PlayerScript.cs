using System;
using System.Collections.Generic;
using System.Text;

namespace FoxEngine.Player;

/// <summary>
/// The player's scripts (Player/*.csx) as the one file s&amp;box is given: it takes named scripts one at a time, and these
/// need each other. Kept free of the engine, so tools/breencheck checks the same text the mount loads.
/// </summary>
internal sealed class PlayerScript
{
	readonly List<(string Name, int First, int[] Lines)> files = new();

	/// <summary>The joined source.</summary>
	public string Source { get; }

	/// <param name="scripts">Each file's name and text, in any order.</param>
	public PlayerScript( IEnumerable<(string Name, string Text)> scripts )
	{
		var sorted = new List<(string Name, string Text)>( scripts );
		sorted.Sort( ( a, b ) => string.CompareOrdinal( a.Name, b.Name ) );

		// Usings go above everything, once each
		var usings = new SortedSet<string>( StringComparer.Ordinal );
		var bodies = new List<(string Name, List<string> Text, List<int> Lines)>();
		foreach ( var (name, text) in sorted )
		{
			var kept = new List<string>();
			var numbers = new List<int>();
			int number = 0;
			foreach ( var raw in text.TrimStart( '\uFEFF' ).Split( '\n' ) )
			{
				number++;
				var line = raw.TrimEnd( '\r' );
				if ( line.StartsWith( "using ", StringComparison.Ordinal ) && line.TrimEnd().EndsWith( ';' ) )
				{
					usings.Add( line.TrimEnd() );
					continue;
				}
				kept.Add( line );
				numbers.Add( number );
			}
			bodies.Add( (name, kept, numbers) );
		}

		var joined = new StringBuilder();
		int at = 1;
		foreach ( var line in usings ) { joined.Append( line ).Append( '\n' ); at++; }
		foreach ( var (name, text, numbers) in bodies )
		{
			files.Add( (name, at, numbers.ToArray()) );
			foreach ( var line in text ) { joined.Append( line ).Append( '\n' ); at++; }
		}
		Source = joined.ToString();
	}

	/// <summary>The file and line a line of <see cref="Source"/> came from, e.g. "MgsvItems.csx:120".</summary>
	public string Where( int line )
	{
		for ( int i = files.Count - 1; i >= 0; i-- )
		{
			int within = line - files[i].First;
			if ( within < 0 ) continue;
			return within < files[i].Lines.Length ? $"{files[i].Name}:{files[i].Lines[within]}" : files[i].Name;
		}
		return $"line {line}";
	}
}
