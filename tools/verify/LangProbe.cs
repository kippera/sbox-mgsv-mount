using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// The game's display text as MgsvLang serves it to addons (LangTables). Enabled with LANG_PROBE=1 (LANG is the locale):
///   LANG_PROBE=1      every language: how many tables and entries; then the weapon menu's labels (the HUD's equip cross,
///                     NONE, DMG/STN/ZZZ, the head markers) in each language, and a weapon's and an item's name and
///                     description; fails when a label is missing in any language
///   LANG_IDS=a,b      also these ids or 8-hex hashes, in every language
///   LANG_PLAIN=1      print the texts with their tags taken out (LangTables.Plain)
/// </summary>
public static class LangProbe
{
	static readonly string[] Labels =
	{
		"eqp_cross_primary_H", "eqp_cross_primary_B", "eqp_cross_secondary", "eqp_cross_support", "eqp_cross_item", "lmenu_None",
		"damage_type_dmg", "damage_type_stn", "damage_type_zzz", "head_marker_none", "head_marker_zzz", "head_marker_holdup",
	};

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "LANG_PROBE" ) != "1" && Environment.GetEnvironmentVariable( "LANG_IDS" ) == null ) return 0;
		if ( game != "tpp" && game != "gz" ) return 0;
		bool gz = game == "gz";
		var packages = PackageScanner.Build( index, gz ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		bool plain = Environment.GetEnvironmentVariable( "LANG_PLAIN" ) == "1";
		var extra = ( Environment.GetEnvironmentVariable( "LANG_IDS" ) ?? "" ).Split( new[] { ',' }, StringSplitOptions.RemoveEmptyEntries );
		var ids = Labels.Concat( gz ? new[] { "name_weapon_WP_hg00", "info_weapon_WP_hg00" } : new[] { "name_wp_1000", "info_wp_1000", "name_it_12020", "info_it_12020" } ).Concat( extra ).ToArray();
		int failures = 0;
		foreach ( var language in LangTables.Languages )
		{
			string suffix = LangTables.SuffixFor( language, gz );
			var problems = new List<string>();
			var paths = LangTables.Paths( packages, gz, suffix );
			var text = LangTables.Load( packages, gz, suffix, ( p, m ) => problems.Add( $"{p}: {m}" ) );
			Console.WriteLine( $"{game}: lang: {suffix}: {paths.Count} tables, {text.Count} entries{( problems.Count > 0 ? ", unread: " + string.Join( "; ", problems ) : "" )}" );
			foreach ( var id in ids )
			{
				uint hash = LangTables.HashOf( id );
				bool found = text.TryGetValue( hash, out var value );
				if ( !found && Array.IndexOf( Labels, id ) >= 0 ) failures++;
				string shown = found ? ( plain ? LangTables.Plain( value ) : value ).Replace( "\n", "\\n" ) : "(none)";
				if ( shown.Length > 90 ) shown = shown.Substring( 0, 90 ) + "...";
				Console.WriteLine( $"{game}: lang:   {hash:x8} {id,-22} {shown}" );
			}
		}
		Console.WriteLine( $"{game}: lang: {( failures == 0 ? "every label in every language" : failures + " labels missing" )}" );
		return failures;
	}
}
