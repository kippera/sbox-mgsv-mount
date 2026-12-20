using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Optional names for Wwise ids (events, banks, switch groups and values), for debug output only: nothing plays
	/// differently with or without them. Read from a wwnames-style list (one name per line, "#" comments), such as
	/// bnnm/wwiser-utils' Metal Gear Survive or Phantom Pain list, when the user keeps one locally; ids are <see cref="WwiseBank.Fnv1Lower"/>.
	/// </summary>
	public sealed class WwiseNames
	{
		/// <summary>Where the mount and the verify tool look for the list, under Assets (git-ignored; never shipped).</summary>
		public const string LocalPath = "dictionary/local/survive_wwnames.txt";

		/// <summary>The Phantom Pain's list (bnnm/wwiser-utils' "Metal Gear Solid V - The Phantom Pain (PC) (single player)"), same rules; the user approved it on 2026-12-20.</summary>
		public const string TppLocalPath = "dictionary/local/tpp_wwnames.txt";

		readonly Dictionary<uint, string> names = new Dictionary<uint, string>();

		public int Count => names.Count;

		public static readonly WwiseNames Empty = new WwiseNames();

		/// <summary>Adds every name line of a list's text (comments, blanks and anything with spaces skipped).</summary>
		public static WwiseNames Parse( string text )
		{
			var result = new WwiseNames();
			if ( string.IsNullOrEmpty( text ) ) return result;
			foreach ( var raw in text.Split( '\n' ) )
			{
				var line = raw.Trim();
				if ( line.Length == 0 || line[0] == '#' || line.IndexOf( ' ' ) >= 0 ) continue;
				uint id = WwiseBank.Fnv1Lower( line );
				if ( !result.names.ContainsKey( id ) ) result.names[id] = line;
			}
			return result;
		}

		public bool TryGet( uint id, out string name ) => names.TryGetValue( id, out name );

		/// <summary>The name, or the id as a number.</summary>
		public string Show( uint id ) => names.TryGetValue( id, out var name ) ? name : id.ToString();
	}
}
