using System;
using System.Collections.Generic;
using Sandbox;

// The game's own words for the addon's screens (the weapon menu's arm names, NONE, later the chooser's), read at run
// time from the player's installed game through the mount's MgsvLang (mount e75a73e and later), in the language the
// player plays s&box in (or mgsv_text_language). The addon carries no game text: only the lang ids it asks for.

/// <summary>
/// The game's text by lang id ("eqp_cross_item") or its StrCode32 as 8 hex digits, with the game's tags taken out
/// (a button glyph becomes "[HOLD]", a coloured run keeps its words); null when the game has no such text or the mount
/// can't give it (an older mount: the console warns once). Looked up once and kept; kept again from scratch when the
/// language changes, and an id the mount gave nothing for is asked again a couple of seconds later (the mount may not
/// have read its files yet).
/// </summary>
public static class MgsvGameText
{
	const string Part = "game text";
	const float AskAgain = 2f;

	static readonly Dictionary<string, string> known = new Dictionary<string, string>();
	static readonly List<string> missing = new List<string>();
	// The language the kept words are in, and when the language and the missing words were last looked at
	static readonly string[] keptIn = new string[1];
	static readonly float[] lookedAt = new float[] { -1000f };

	public static string Get( string id )
	{
		if ( string.IsNullOrEmpty( id ) ) return null;
		Refresh();
		string text;
		if ( known.TryGetValue( id, out text ) ) return text;
		text = Read( id );
		known[id] = text;
		return text;
	}

	/// <summary>Upper case, as the game's HUD labels are shown (null stays null).</summary>
	public static string Upper( string id )
	{
		string text = Get( id );
		return text == null ? null : text.ToUpperInvariant();
	}

	static void Refresh()
	{
		float now = RealTime.Now;
		if ( now - lookedAt[0] < AskAgain && now >= lookedAt[0] ) return;
		lookedAt[0] = now;
		string language = ReadLanguage();
		if ( language != keptIn[0] )
		{
			keptIn[0] = language;
			known.Clear();
			return;
		}
		missing.Clear();
		foreach ( var entry in known )
			if ( entry.Value == null ) missing.Add( entry.Key );
		for ( int i = 0; i < missing.Count; i++ ) known.Remove( missing[i] );
	}

	static string Read( string id )
	{
		if ( !MgsvMountTypes.Reachable( Part ) ) return null;
		try
		{
			return ReadMount( id );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
			return null;
		}
	}

	static string ReadLanguage()
	{
		if ( !MgsvMountTypes.Reachable( Part ) ) return "";
		try
		{
			return ReadMountLanguage();
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
			return "";
		}
	}

	// The mount's names only in these two, so a mount without them turns only this part off
	static string ReadMount( string id )
	{
		string text = FoxEngine.Resource.MgsvLang.Text( id );
		if ( text == null ) return null;
		return FoxEngine.Resource.MgsvLang.Plain( text );
	}

	static string ReadMountLanguage()
	{
		return FoxEngine.Resource.MgsvLang.Language;
	}
}
