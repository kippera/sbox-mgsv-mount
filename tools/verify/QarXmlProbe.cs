using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FoxEngine.Formats;

/// <summary>
/// Compares the QAR reader with GzsTool's own view of the same archives: the XML files GzsTool writes when it unpacks
/// an archive, as collected in kapuragu/FoxQarXml (MIT; e.g. its ssd/release folder for Metal Gear Survive, tpp/ for
/// The Phantom Pain). Enabled with QARXML=folder. A file "chunk0.dat.xml" checks master/chunk0.dat; "0_00.dat.xml"
/// checks master/0/00.dat. Per archive: flags, version and entry count from the XML's ArchiveFile element, then every
/// entry by hash (its Hash attribute, else the hash of its FilePath): present, same MD5 (DataHash), same compressed
/// flag, same layer 2 magic and key. Read-only; the XML is never copied into the project.
/// Returns the number of archives that disagree.
/// </summary>
public static class QarXmlProbe
{
	static readonly Regex Attribute = new Regex( "(\\w+)=\"([^\"]*)\"", RegexOptions.Compiled );

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		var folder = Environment.GetEnvironmentVariable( "QARXML" );
		if ( string.IsNullOrEmpty( folder ) || game == "gz" ) return 0;
		if ( !Directory.Exists( folder ) ) { Console.WriteLine( $"{game}: qarxml: FAIL no folder {folder}" ); return 1; }

		int failures = 0, archivesChecked = 0;
		foreach ( var archive in index.Archives.OfType<QarArchive>() )
		{
			string name = archive.Name.Replace( ".original", "" );
			string xmlName = name.StartsWith( "master/", StringComparison.Ordinal ) ? name.Substring( 7 ) : name;
			xmlName = xmlName.Replace( '/', '_' ) + ".xml";
			string xmlPath = Path.Combine( folder, xmlName );
			if ( !File.Exists( xmlPath ) )
			{
				Console.WriteLine( $"{game}: qarxml: {archive.Name}: no {xmlName} (skipped)" );
				continue;
			}
			archivesChecked++;
			if ( !Check( game, archive, xmlPath ) ) failures++;
		}
		Console.WriteLine( $"{game}: qarxml: {archivesChecked} archives compared, {failures} disagree" );
		return failures;
	}

	static bool Check( string game, QarArchive archive, string xmlPath )
	{
		var ours = new Dictionary<ulong, QarEntry>();
		foreach ( var entry in archive.QarEntries ) ours[entry.Hash] = entry;

		uint flags = 0, version = 0;
		int count = 0, missing = 0, md5 = 0, compressed = 0, layer2 = 0;
		var problems = new List<string>();
		foreach ( var line in File.ReadLines( xmlPath ) )
		{
			var attributes = Attribute.Matches( line ).Cast<Match>().ToDictionary( m => m.Groups[1].Value, m => m.Groups[2].Value );
			if ( line.Contains( "<ArchiveFile" ) )
			{
				flags = uint.Parse( attributes["Flags"] );
				version = uint.Parse( attributes["Version"] );
				continue;
			}
			if ( !line.Contains( "<Entry " ) ) continue;
			count++;

			ulong hash = attributes.TryGetValue( "Hash", out var text ) ? ulong.Parse( text ) : Hashing.HashFileNameWithExtension( attributes["FilePath"] );
			if ( !ours.TryGetValue( hash, out var entry ) )
			{
				if ( missing++ < 5 ) problems.Add( $"not found: {attributes["FilePath"]} ({hash:x16})" );
				continue;
			}
			if ( Convert.ToBase64String( entry.DataHash ) != attributes["DataHash"] && md5++ < 5 )
				problems.Add( $"MD5 differs: {attributes["FilePath"]}" );
			if ( entry.Compressed != (attributes["Compressed"] == "true") && compressed++ < 5 )
				problems.Add( $"compressed flag differs: {attributes["FilePath"]}" );
			uint encryption = attributes.TryGetValue( "Encryption", out var e ) ? uint.Parse( e ) : 0;
			uint key = attributes.TryGetValue( "Key", out var k ) ? uint.Parse( k ) : 0;
			if ( (entry.Encryption != encryption || entry.Key != key) && layer2++ < 5 )
				problems.Add( $"layer 2 differs: {attributes["FilePath"]}" );
		}

		bool ok = flags == archive.Flags && version == archive.Version && count == archive.QarEntries.Count
			&& missing == 0 && md5 == 0 && compressed == 0 && layer2 == 0;
		Console.WriteLine( $"{game}: qarxml: {archive.Name}: {(ok ? "OK" : "FAIL")} flags 0x{archive.Flags:x} (xml 0x{flags:x}), version {archive.Version} "
			+ $"(xml {version}), {archive.QarEntries.Count} entries (xml {count}); missing {missing}, MD5 {md5}, compressed {compressed}, layer 2 {layer2}" );
		foreach ( var problem in problems ) Console.WriteLine( $"{game}: qarxml:   {problem}" );
		return ok;
	}
}
