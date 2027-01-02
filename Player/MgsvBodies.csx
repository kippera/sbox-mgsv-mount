//
// The bodies a player can become, listed from what the Fox Engine mount serves at run time. Nothing about the games
// is stored in this addon: the list, the names and the models all come from the mount, which reads the player's own
// installed games.
//
// Written for Breen, the engine's .csx interpreter, which runs a subset of C# (no records or tuples, static fields
// only readonly, no await inside try): see docs/PLAYER.md.
//

/// <summary>One body on the chooser: its model, the mount it comes from, its group and the name the mount gives it.</summary>
public sealed class MgsvBody
{
	public string Model;
	public string Mount;
	public string Group;
	/// <summary>The mount's group folder (<c>player_outfits</c>, <c>soldiers</c>...): what the chooser sorts it by.</summary>
	public string Folder;
	public string Name;
	public string Stem;
}

/// <summary>
/// Lists the people the mount serves under <c>characters/&lt;group&gt;/&lt;stem&gt;.vmdl</c> for the groups the chooser
/// offers. The mount also serves an NPC prefab for each, <c>npcs/&lt;group&gt;/&lt;slug of "name (stem)"&gt;.prefab</c>;
/// the display name is read back from that prefab's path, so it is always the mount's own.
/// </summary>
public static class MgsvBodies
{
	/// <summary>The Fox Engine mount's idents: The Phantom Pain first, then Ground Zeroes.</summary>
	public static readonly string[] Mounts = new string[] { "mgsvtpp", "mgsvgz" };

	/// <summary>
	/// The mount's character groups the chooser offers, in its order, and the heading for each (the soldiers for the
	/// chooser's enemy forces).
	/// </summary>
	public static readonly string[] GroupFolders = new string[] { "player_outfits", "main_characters", "mother_base_staff", "soldiers" };
	public static readonly string[] GroupHeadings = new string[] { "Player outfits", "Main characters", "Mother Base staff", "Soldiers" };

	/// <summary>Every body on offer. Empty when no MGSV mount is mounted.</summary>
	public static async Task<List<MgsvBody>> ListAsync()
	{
		var bodies = new List<MgsvBody>();
		for ( int m = 0; m < Mounts.Length; m++ )
		{
			string ident = Mounts[m];
			Sandbox.Mounting.BaseGameMount mount = Sandbox.Mounting.Directory.Get( ident );
			if ( mount == null ) continue;
			bool ready = await mount.PrepareAsync();
			if ( !ready || !mount.IsMounted ) continue;
			// One game's listing going wrong leaves the other's
			try
			{
				AddFrom( mount, ident, bodies );
			}
			catch ( Exception e )
			{
				Log.Warning( "MGSV Player: couldn't list the " + ident + " characters (" + e.Message + ")" );
			}
		}

		bodies.Sort( ( a, b ) => Compare( a, b ) );
		return bodies;
	}

	static void AddFrom( Sandbox.Mounting.BaseGameMount mount, string ident, List<MgsvBody> bodies )
	{
		var models = new List<string>();
		foreach ( var entry in mount.GetAll( Sandbox.Mounting.ResourceType.Model ) )
		{
			// A body another mount lists too is hidden in this one (developer only, and it has no prefab here): take
			// it from that one
			if ( entry.Flags.Contains( Sandbox.Mounting.ResourceFlags.DeveloperOnly ) ) continue;
			models.Add( entry.RelativePath );
		}
		var prefabs = new List<string>();
		foreach ( var entry in mount.GetAll( Sandbox.Mounting.ResourceType.PrefabFile ) ) prefabs.Add( entry.RelativePath );

		for ( int g = 0; g < GroupFolders.Length; g++ )
		{
			string modelPrefix = "characters/" + GroupFolders[g] + "/";
			string prefabPrefix = "npcs/" + GroupFolders[g] + "/";

			var names = new List<string>();
			foreach ( var path in prefabs )
				if ( path.StartsWith( prefabPrefix, StringComparison.OrdinalIgnoreCase ) )
					names.Add( System.IO.Path.GetFileNameWithoutExtension( path ) );

			// Every body of the group, those left off the list too: the names are paired with the models over the whole
			// group (as the mount registered them) before any is left out, or the pairing below would miss
			var relatives = new List<string>();
			var stems = new List<string>();
			foreach ( var relative in models )
			{
				if ( !relative.StartsWith( modelPrefix, StringComparison.OrdinalIgnoreCase ) ) continue;
				// Children of a model (its ragdoll, its graph) are paths below it
				if ( relative.IndexOf( ".vmdl/", StringComparison.OrdinalIgnoreCase ) >= 0 ) continue;
				if ( !relative.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) continue;
				relatives.Add( relative );
				stems.Add( System.IO.Path.GetFileNameWithoutExtension( relative ) );
			}

			// Most prefab names end in their stem. Those the mount titles from the soldier tables ("kind, male") don't:
			// the mount registers each body's model and then its prefab, so when the leftovers on both sides are as
			// many, the n-th leftover model is the n-th leftover prefab's
			var found = new string[stems.Count];
			var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			for ( int i = 0; i < stems.Count; i++ )
			{
				string prefab = PrefabFor( names, stems[i] );
				if ( prefab == null ) continue;
				found[i] = NameIn( prefab, stems[i] );
				used.Add( prefab );
			}
			var spareNames = new List<string>();
			foreach ( var name in names ) if ( !used.Contains( name ) ) spareNames.Add( name );
			var spareModels = new List<int>();
			for ( int i = 0; i < stems.Count; i++ ) if ( found[i] == null ) spareModels.Add( i );
			if ( spareNames.Count == spareModels.Count )
				for ( int k = 0; k < spareModels.Count; k++ ) found[spareModels[k]] = Words( spareNames[k] );

			for ( int i = 0; i < stems.Count; i++ )
			{
				if ( Left( stems[i] ) ) continue;
				var body = new MgsvBody();
				body.Model = "mount://" + ident + "/" + relatives[i];
				body.Mount = ident;
				body.Group = GroupHeadings[g];
				body.Folder = GroupFolders[g];
				body.Name = found[i] != null ? found[i] : stems[i];
				// The Phantom Pain's own suit names for Snake's outfits ("Sneaking Suit", "Olive Drab"), read by the mount
				if ( ident == "mgsvtpp" && GroupFolders[g] == "player_outfits" )
				{
					string suit = SuitName( stems[i] );
					if ( !string.IsNullOrEmpty( suit ) ) body.Name = suit;
				}
				body.Stem = stems[i];
				bodies.Add( body );
			}
		}
	}

	/// <summary>
	/// Model families left off the list: Mother Base staff in the DLC swimsuits (the codes dlf, dlg, dlh: the 72 made
	/// from the staff tables, dlf_..., and the three built from parts, dlf0_...), which the user doesn't want offered.
	/// </summary>
	static readonly string[] LeftOut = new string[] { "dlf", "dlg", "dlh" };

	/// <summary>Whether a stem is one of <see cref="LeftOut"/>'s: its code followed by a digit or "_".</summary>
	public static bool Left( string stem )
	{
		if ( stem == null || stem.Length < 4 ) return false;
		char next = stem[3];
		if ( next != '_' && !char.IsDigit( next ) ) return false;
		for ( int i = 0; i < LeftOut.Length; i++ )
			if ( stem.StartsWith( LeftOut[i], StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	// ---- Your own look's Snake ----

	/// <summary>
	/// How good a body is to move your own look (the hidden body whose moves the Citizen takes), lower better; -1 for
	/// one that can't: Snake in his fatigues in The Phantom Pain (the body the player clips are his own), then his
	/// other fatigues there, then his other outfits, then any other player outfit; Ground Zeroes' (fingers found by
	/// shape) after The Phantom Pain's of the same kind.
	/// </summary>
	public static int OwnLookRank( string group, string mount, string stem )
	{
		if ( group != GroupHeadings[0] ) return -1;
		string s = stem == null ? "" : stem.ToLowerInvariant();
		int rank = s == "sna0_main0_def" ? 0 : s.StartsWith( "sna0_main0" ) ? 2 : s.StartsWith( "sna" ) ? 4 : 6;
		if ( mount != Mounts[0] ) rank += 1;
		return rank;
	}

	/// <summary>
	/// This machine's bodies for your own look, best first (<see cref="OwnLookRank"/>), from the mounts already mounted
	/// here (read at once, no waiting): what a machine falls back on when the body the player chose won't load here (a
	/// machine with only one of the games, or another install). Empty when no MGSV mount is mounted.
	/// </summary>
	public static List<string> OwnLookSources()
	{
		var found = new List<MgsvBody>();
		for ( int m = 0; m < Mounts.Length; m++ )
		{
			string ident = Mounts[m];
			try
			{
				Sandbox.Mounting.BaseGameMount mount = Sandbox.Mounting.Directory.Get( ident );
				if ( mount == null || !mount.IsMounted ) continue;
				string prefix = "characters/" + GroupFolders[0] + "/";
				foreach ( var entry in mount.GetAll( Sandbox.Mounting.ResourceType.Model ) )
				{
					if ( entry.Flags.Contains( Sandbox.Mounting.ResourceFlags.DeveloperOnly ) ) continue;
					string relative = entry.RelativePath;
					if ( relative == null || !relative.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) continue;
					if ( relative.IndexOf( ".vmdl/", StringComparison.OrdinalIgnoreCase ) >= 0 ) continue;
					if ( !relative.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) continue;
					var body = new MgsvBody();
					body.Model = "mount://" + ident + "/" + relative;
					body.Mount = ident;
					body.Group = GroupHeadings[0];
					body.Folder = GroupFolders[0];
					body.Stem = System.IO.Path.GetFileNameWithoutExtension( relative );
					body.Name = body.Stem;
					found.Add( body );
				}
			}
			catch ( Exception e )
			{
				Log.Warning( "MGSV Player: couldn't list the " + ident + " player outfits for your own look (" + e.Message + ")" );
			}
		}
		found.Sort( ( a, b ) => CompareOwnLook( a, b ) );
		var paths = new List<string>();
		foreach ( var body in found ) paths.Add( body.Model );
		return paths;
	}

	/// <summary>The best body for your own look in a list (the chooser's), or null when it has none.</summary>
	public static string OwnLookSource( List<MgsvBody> bodies )
	{
		if ( bodies == null ) return null;
		MgsvBody best = null;
		foreach ( var body in bodies )
		{
			if ( OwnLookRank( body.Group, body.Mount, body.Stem ) < 0 ) continue;
			if ( best == null || CompareOwnLook( body, best ) < 0 ) best = body;
		}
		return best != null ? best.Model : null;
	}

	static int CompareOwnLook( MgsvBody a, MgsvBody b )
	{
		int c = OwnLookRank( a.Group, a.Mount, a.Stem ).CompareTo( OwnLookRank( b.Group, b.Mount, b.Stem ) );
		if ( c != 0 ) return c;
		return string.Compare( a.Stem, b.Stem, StringComparison.OrdinalIgnoreCase );
	}

	const string OutfitNames = "outfit names";

	/// <summary>
	/// The Phantom Pain's own name for one of Snake's outfits, from the mount's MgsvOutfitNames; null when it has none
	/// or the mount's names can't be reached (the outfit keeps the name from its prefab then).
	/// </summary>
	static string SuitName( string stem )
	{
		if ( !MgsvMountTypes.Reachable( OutfitNames ) ) return null;
		try
		{
			return OutfitName( stem );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( OutfitNames, e );
			return null;
		}
	}

	// The mount's type is named only here, so that a missing one fails this method alone (see MgsvMountTypes)
	static string OutfitName( string stem )
	{
		return FoxEngine.Resource.MgsvOutfitNames.NameOf( stem );
	}

	/// <summary>By group, then The Phantom Pain before Ground Zeroes, then name, then file.</summary>
	static int Compare( MgsvBody a, MgsvBody b )
	{
		int c = Array.IndexOf( GroupHeadings, a.Group ).CompareTo( Array.IndexOf( GroupHeadings, b.Group ) );
		if ( c != 0 ) return c;
		c = Array.IndexOf( Mounts, a.Mount ).CompareTo( Array.IndexOf( Mounts, b.Mount ) );
		if ( c != 0 ) return c;
		c = string.Compare( a.Name, b.Name, StringComparison.OrdinalIgnoreCase );
		if ( c != 0 ) return c;
		return string.Compare( a.Stem, b.Stem, StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>
	/// The NPC prefab whose name is the slug of "name (stem)" for this stem: it ends in "_stem", or in "_stem_2" and
	/// so on when the mount told two apart. Null when there is none.
	/// </summary>
	static string PrefabFor( List<string> prefabNames, string stem )
	{
		foreach ( var name in prefabNames )
			if ( NameIn( name, stem ) != null ) return name;
		return null;
	}

	/// <summary>The name part of a prefab slug that ends in this stem, as words; null if it doesn't end in it.</summary>
	static string NameIn( string prefab, string stem )
	{
		string tail = "_" + stem.ToLowerInvariant();
		string bare = prefab.ToLowerInvariant();
		if ( !bare.EndsWith( tail ) )
		{
			int dup = bare.LastIndexOf( '_' );
			int number = 0;
			if ( dup > 0 && int.TryParse( bare.Substring( dup + 1 ), out number ) ) bare = bare.Substring( 0, dup );
		}
		if ( !bare.EndsWith( tail ) || bare.Length == tail.Length ) return null;
		string words = Words( bare.Substring( 0, bare.Length - tail.Length ) );
		return words.Length == 0 ? null : words;
	}

	/// <summary>A prefab slug as words: underscores as spaces, the first letter capital.</summary>
	static string Words( string slug )
	{
		string words = slug.Replace( '_', ' ' ).Trim();
		if ( words.Length == 0 ) return slug;
		return char.ToUpperInvariant( words[0] ) + words.Substring( 1 );
	}
}

/// <summary>
/// The parts of the addon that use the Fox Engine mount's own types (its stealth profile, its outfit names), and
/// which of them couldn't be reached. Scripts get only the mount types it marks for the engine's type library (its
/// components), and Breen refuses a name scripts can't have: in a declaration it fails the whole method each time it
/// is called, anywhere else each time that line runs. So each mount type is named only in a small method of its own,
/// called in a try. When Breen refuses a name there (no mount, an older or newer one, a name scripts can't have), the
/// part is warned about once and not tried again (it would be refused every time), and the rest of the addon goes on
/// without it. Any other failure (an object being torn down, a refresh that didn't go) is that call's alone: it is
/// warned about once by its message, and the part is tried again next time.
/// </summary>
public static class MgsvMountTypes
{
	static readonly HashSet<string> unreachable = new HashSet<string>();
	static readonly HashSet<string> warned = new HashSet<string>();

	/// <summary>Whether Breen hasn't refused this part's names yet (so it is worth trying).</summary>
	public static bool Reachable( string part )
	{
		return !unreachable.Contains( part );
	}

	/// <summary>
	/// This part threw. A name Breen refuses ("Type 'FoxEngine' is unavailable.", "Name 'FoxEngine' is unavailable in
	/// this script module.", "SetMember 'Stance' is unavailable on ...") turns the part off for the session, warning the
	/// first time; anything else is only warned about (once a message) and the part stays on.
	/// </summary>
	public static void Failed( string part, Exception e )
	{
		string message = e.Message;
		if ( message == null ) message = "";
		if ( message.Contains( " is unavailable" ) )
		{
			if ( !unreachable.Add( part ) ) return;
			Log.Warning( "MGSV Player: going on without the Fox Engine mount's " + part + " (" + message
				+ "). Is the mount installed here, and as new as the host's?" );
			return;
		}
		// A few distinct messages a part at most: one that comes back every frame is warned about once
		if ( warned.Count >= 32 || !warned.Add( part + "|" + message ) ) return;
		Log.Warning( "MGSV Player: the Fox Engine mount's " + part + " failed this time (" + message
			+ "); trying it again next time" );
	}
}
