//
// The chooser's tabs and the groups inside them, decided from identifiers in each body's model path only: the
// mount's group folder, the game it comes from, and the stem's character code (its first three or four letters,
// "sna", "dds5"), its part ("_ene", "_ply") and its last letter ("_a", "_b"). The labels are the game's own words,
// asked of the mount at run time by their lang hashes (MgsvGameText); a short label of ours stands in when the mount
// can't give one. No game text or table is kept here: only codes, hashes and numbers.
//
// The tabs follow the game's own "select character" (Snake, the avatar, a Diamond Dogs soldier) and the iDroid's
// characters, plus the enemy forces (the mount's soldiers and the Skulls) and Ground Zeroes' bodies on a tab of
// their own; "You" (your own look, back to normal) comes first.
//

/// <summary>Which tab and which group a body goes in, and what they are called.</summary>
public static class MgsvChooserGroups
{
	// ---- Tabs ----

	public const int You = 0;
	public const int Uniforms = 1;
	public const int Avatar = 2;
	public const int Staff = 3;
	public const int Characters = 4;
	public const int Enemies = 5;
	public const int GroundZeroes = 6;
	public const int TabCount = 7;

	/// <summary>
	/// Each tab's label: the game's lang hashes, tried in turn (The Phantom Pain's first: with both games mounted the
	/// mount reads its text; Ground Zeroes' after, for when it is the only one), then ours.
	/// </summary>
	static readonly string[] TabText = new string[]
	{
		"",
		"32c9d8e7 b8a7d299",
		"d16af890",
		"19c2621e cc3fdac7 a07edbe5",
		"11638d0f 65d82cbd",
		"a47afde8 6fc0f2c5",
		"2675f9c4",
	};
	static readonly string[] TabOwn = new string[]
	{
		"You", "Player outfits", "Your avatar", "Mother Base staff", "Main characters", "Enemy forces", "Ground Zeroes",
	};

	/// <summary>The window's title (the game's "select character"), and ours.</summary>
	const string TitleText = "f82dc8ff 65d82cbd";
	const string TitleOwn = "MGSV Character";

	// ---- Groups within the tabs, in the order they are shown ----

	// Snake's outfits, by kind (the R&D's suit groups)
	public const int Fatigues = 0;
	public const int Sneaking = 1;
	public const int BattleDress = 2;
	public const int Special = 3;
	public const int Naked = 4;
	// The avatar
	public const int AvatarBodies = 5;
	// Mother Base staff, by what they wear
	public const int StaffFatigues = 6;
	public const int StaffCombat = 7;
	public const int StaffResearch = 8;
	public const int StaffSuits = 9;
	public const int StaffExtra = 10;
	public const int StaffOther = 11;
	// The main characters, one group each (their variants inside)
	public const int Ocelot = 12;
	public const int Miller = 13;
	public const int Quiet = 14;
	public const int Huey = 15;
	public const int CodeTalker = 16;
	public const int Ishmael = 17;
	public const int SkullFace = 18;
	public const int Eli = 19;
	public const int Mantis = 20;
	public const int ManOnFire = 21;
	public const int Paz = 22;
	public const int Chico = 23;
	public const int OtherCharacter = 24;
	// The enemy forces, by army
	public const int Soviet = 25;
	public const int Zrs = 26;
	public const int Cfa = 27;
	public const int RogueCoyote = 28;
	public const int PfUnique = 29;
	public const int Xof = 30;
	public const int Skulls = 31;
	public const int ChildSoldiers = 32;
	public const int LostMsf = 33;
	public const int OtherSoldier = 34;
	// Ground Zeroes, by the mount's group
	public const int GzPlayer = 35;
	public const int GzCharacters = 36;
	public const int GzStaff = 37;
	public const int GzSoldiers = 38;
	public const int GroupCount = 39;

	/// <summary>
	/// Each group's label: the game's lang hashes tried in turn, then ours; "" for ours means the words the mount's
	/// own names of the group's bodies share (a person's or an army's name, see Learn).
	/// </summary>
	static readonly string[] GroupText = new string[]
	{
		"137a8d7e d19670eb", "5aaac050", "53fa3022", "1bda03e9 0a2a82c1", "36a539c1 3b892a65",
		"d16af890",
		"", "", "", "", "", "",
		"2fae4440 09ae5f7d", "c01e139e", "3af4eb85 a027efcf", "82a685cf", "9441f277 863d3501", "37bd1f74", "a8e5726e",
		"dbcc1e1e", "c666f257", "cbfe53ae", "79fcd6a9", "d1d52d23", "",
		"92a793d2 bbfe68a8", "83d97ac4 c652ab0e", "9d71780e 5fbeacfa", "2904d306 54ebb5e9", "dc917bb5 d8874735",
		"17efb1c1 c8030284", "fedff785 fa53b1af", "caf00524", "d79c8ae6", "6fc0f2c5",
		"b8a7d299 32c9d8e7", "65d82cbd 11638d0f", "a07edbe5 d79c8ae6", "6fc0f2c5",
	};
	static readonly string[] GroupOwn = new string[]
	{
		"Fatigues", "Stealth suits", "Combat suits", "Other outfits", "No suit",
		"Avatar",
		"Fatigues", "Combat gear", "Researchers", "Snake's suits", "Bonus suits", "Other staff",
		"", "", "", "", "", "", "", "", "", "", "", "", "Others",
		"", "", "", "", "", "", "", "", "", "Other soldiers",
		"Player outfits", "Main characters", "Mother Base staff", "Soldiers",
	};

	/// <summary>Snake's outfits in the R&D's order (its suit groups), by the stem's first four letters, then three.</summary>
	static readonly string[] SuitOrder = new string[]
	{
		"sna0", "dla", "sna2", "sna4", "dlb", "sna5", "sna7", "sna3", "sna6", "nin0", "rai0", "dld", "sna1", "sna8", "sna9",
	};

	/// <summary>The tab a body goes on.</summary>
	public static int TabOf( MgsvBody body )
	{
		if ( body.Mount != MgsvBodies.Mounts[0] ) return GroundZeroes;
		string stem = Lower( body.Stem );
		string code = Code( stem, 3 );
		if ( body.Folder == "player_outfits" )
		{
			if ( code == "avm" ) return Avatar;
			// Snake's suits worn by the staff (sna4_plyf0_def...)
			if ( stem.Contains( "_ply" ) ) return Staff;
			return Uniforms;
		}
		if ( body.Folder == "main_characters" ) return code == "wmu" ? Enemies : Characters;
		if ( body.Folder == "mother_base_staff" ) return Staff;
		if ( body.Folder == "soldiers" ) return Enemies;
		return Characters;
	}

	/// <summary>The group a body goes in, on its tab.</summary>
	public static int GroupOf( MgsvBody body )
	{
		string stem = Lower( body.Stem );
		string code = Code( stem, 3 );
		string code4 = Code( stem, 4 );
		int tab = TabOf( body );
		if ( tab == GroundZeroes )
		{
			if ( body.Folder == "player_outfits" ) return GzPlayer;
			if ( body.Folder == "mother_base_staff" ) return GzStaff;
			if ( body.Folder == "soldiers" ) return GzSoldiers;
			return GzCharacters;
		}
		if ( tab == Avatar ) return AvatarBodies;
		if ( tab == Uniforms )
		{
			if ( code4 == "sna0" || code == "dla" ) return Fatigues;
			if ( code4 == "sna2" || code4 == "sna4" || code == "dlb" ) return Sneaking;
			if ( code4 == "sna5" ) return BattleDress;
			if ( code4 == "sna8" || code4 == "sna9" ) return Naked;
			return Special;
		}
		if ( tab == Staff )
		{
			if ( code == "ddr" ) return StaffResearch;
			if ( stem.Contains( "_ene" ) || ( code == "sna" && stem.Contains( "_ply" ) ) ) return StaffSuits;
			if ( code == "dla" || code == "dlb" || code == "dlc" || code == "dld" || code == "dle" ) return StaffExtra;
			if ( code4 == "dds5" || code4 == "dds8" ) return StaffCombat;
			if ( code == "dds" ) return StaffFatigues;
			return StaffOther;
		}
		if ( tab == Characters )
		{
			if ( code == "oce" || code == "ooc" ) return Ocelot;
			if ( code == "kaz" ) return Miller;
			if ( code == "qui" ) return Quiet;
			if ( code == "hyu" ) return Huey;
			if ( code == "cdt" ) return CodeTalker;
			if ( code == "ish" ) return Ishmael;
			if ( code == "wsp" ) return SkullFace;
			if ( code == "lqd" ) return Eli;
			if ( code == "mnt" ) return Mantis;
			if ( code == "vol" ) return ManOnFire;
			if ( code == "paz" ) return Paz;
			if ( code == "chi" ) return Chico;
			return OtherCharacter;
		}
		// The enemy forces. The private forces' companies by the stem's last letter (a, b, c)
		if ( code == "wmu" ) return Skulls;
		if ( code == "wss" ) return Xof;
		if ( code == "chd" ) return ChildSoldiers;
		if ( stem.Contains( "_dds" ) ) return LostMsf;
		if ( code == "svs" || code == "sva" ) return Soviet;
		if ( code == "pfs" || code == "pfa" )
		{
			if ( stem.Contains( "_unq" ) ) return PfUnique;
			if ( stem.EndsWith( "_a" ) ) return Zrs;
			if ( stem.EndsWith( "_b" ) ) return Cfa;
			if ( stem.EndsWith( "_c" ) ) return RogueCoyote;
			return PfUnique;
		}
		return OtherSoldier;
	}

	/// <summary>Where a body comes in its group: Snake's outfits in the R&D's order, the rest by name and then file.</summary>
	public static int Compare( MgsvBody a, MgsvBody b )
	{
		int c = GroupOf( a ).CompareTo( GroupOf( b ) );
		if ( c != 0 ) return c;
		c = SuitRank( a ).CompareTo( SuitRank( b ) );
		if ( c != 0 ) return c;
		c = string.Compare( a.Name, b.Name, StringComparison.OrdinalIgnoreCase );
		if ( c != 0 ) return c;
		return string.Compare( a.Stem, b.Stem, StringComparison.OrdinalIgnoreCase );
	}

	static int SuitRank( MgsvBody body )
	{
		if ( body.Folder != "player_outfits" ) return 0;
		string stem = Lower( body.Stem );
		for ( int i = 0; i < SuitOrder.Length; i++ )
			if ( stem.StartsWith( SuitOrder[i] ) ) return i;
		return SuitOrder.Length;
	}

	// ---- Labels ----

	/// <summary>A tab's label, upper case as the iDroid's tabs.</summary>
	public static string TabLabel( int tab )
	{
		if ( tab < 0 || tab >= TabCount ) return "";
		return Text( TabText[tab], TabOwn[tab] ).ToUpperInvariant();
	}

	/// <summary>A group's label, upper case; <paramref name="first"/> is the group's first body (for the groups named after a person or an army).</summary>
	public static string GroupLabel( int group, MgsvBody first )
	{
		if ( group < 0 || group >= GroupCount ) return "";
		string own = GroupOwn[group];
		if ( own.Length == 0 ) own = Derived[group] != null ? Derived[group] : first != null ? Plain( first.Name ) : "";
		if ( own.Length == 0 ) own = group <= OtherCharacter ? "Others" : "Soldiers";
		return Text( GroupText[group], own ).ToUpperInvariant();
	}

	// The groups named after a person or an army, without the game's word for them: the words all their bodies'
	// names share (see Learn)
	static readonly string[] Derived = new string[GroupCount];

	/// <summary>
	/// Works out, from the bodies' names (the mount's, read at run time), what the person and army groups are called
	/// when the game's word for one isn't to be had: the words every name in the group has, in the first name's order,
	/// without numbers and "male"/"female" ("Pf soldier zrs", "Skull face"). Once the body list is read.
	/// </summary>
	public static void Learn( List<MgsvBody> bodies )
	{
		for ( int g = 0; g < GroupCount; g++ ) Derived[g] = null;
		if ( bodies == null ) return;
		var names = new Dictionary<int, List<string>>();
		foreach ( var body in bodies )
		{
			int g = GroupOf( body );
			if ( GroupOwn[g].Length > 0 || string.IsNullOrEmpty( body.Name ) ) continue;
			if ( !names.ContainsKey( g ) ) names[g] = new List<string>();
			names[g].Add( body.Name );
		}
		foreach ( var entry in names )
		{
			var first = entry.Value[0].Split( ' ' );
			var kept = new List<string>();
			foreach ( var word in first )
			{
				if ( !Says( word ) || HasWord( string.Join( " ", kept ), word ) ) continue;
				bool everyName = true;
				foreach ( var name in entry.Value )
					if ( !HasWord( name, word ) ) everyName = false;
				if ( everyName ) kept.Add( word );
			}
			Derived[entry.Key] = string.Join( " ", kept );
		}
	}

	/// <summary>A name without its numbers and "male"/"female" (a group's label from one name).</summary>
	static string Plain( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return "";
		var kept = new List<string>();
		foreach ( var word in name.Split( ' ' ) )
			if ( Says( word ) ) kept.Add( word );
		return string.Join( " ", kept );
	}

	/// <summary>Whether a word of a name says something of its group (not a number, not "male" or "female").</summary>
	static bool Says( string word )
	{
		if ( string.IsNullOrEmpty( word ) ) return false;
		foreach ( char c in word )
			if ( char.IsDigit( c ) || c == ',' || c == '(' || c == ')' || c == '?' ) return false;
		return !string.Equals( word, "male", StringComparison.OrdinalIgnoreCase ) && !string.Equals( word, "female", StringComparison.OrdinalIgnoreCase );
	}

	static bool HasWord( string name, string word )
	{
		if ( string.IsNullOrEmpty( name ) ) return false;
		foreach ( var other in name.Split( ' ' ) )
			if ( string.Equals( other, word, StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	/// <summary>The window's title.</summary>
	public static string Title()
	{
		return Text( TitleText, TitleOwn ).ToUpperInvariant();
	}

	/// <summary>The game's text for the first of these hashes the mount has, else <paramref name="own"/>.</summary>
	static string Text( string hashes, string own )
	{
		if ( !string.IsNullOrEmpty( hashes ) )
		{
			var ids = hashes.Split( ' ' );
			for ( int i = 0; i < ids.Length; i++ )
			{
				if ( ids[i].Length == 0 ) continue;
				string text = MgsvGameText.Get( ids[i] );
				if ( !string.IsNullOrWhiteSpace( text ) ) return text.Trim();
			}
		}
		return own == null ? "" : own;
	}

	/// <summary>The stem's first <paramref name="letters"/> characters (its character code), lower case.</summary>
	static string Code( string stem, int letters )
	{
		return stem.Length >= letters ? stem.Substring( 0, letters ) : stem;
	}

	static string Lower( string text )
	{
		return text == null ? "" : text.ToLowerInvariant();
	}
}
