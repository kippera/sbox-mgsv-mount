// Ported from Atvaark/GzsTool (MIT): GzsTool.Core/Utility/Hashing.cs

using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Fox Engine's file name hashes.
	/// <para>
	/// A QAR archive names each file with 64 bits: the top 13 bits say the extension, bit 50 is the "meta" flag, and the
	/// low 50 bits are a seeded CityHash64 of the path without its extension. Paths under "/Assets/" are hashed without
	/// that prefix; anything else (and "/Assets/tpptest...") gets the meta flag. Fpk packs instead name files by an MD5
	/// of the path text.
	/// </para>
	/// </summary>
	public static class Hashing
	{
		/// <summary>Bit 50 of a QAR hash: set for paths outside "/Assets/" (and for "/Assets/tpptest...").</summary>
		public const ulong MetaFlag = 0x4000000000000;

		/// <summary>The low 50 bits of a QAR hash: the hash of the path itself.</summary>
		public const ulong PathMask = 0x3FFFFFFFFFFFF;

		/// <summary>A QAR hash keeps its extension id in the bits from here up.</summary>
		public const int ExtensionShift = 51;

		// Every extension the games use. An extension's id is the low 13 bits of its own (unprefixed) file name hash.
		static readonly string[] FileExtensions =
		{
			"1.ftexs", "1.nav2", "2.ftexs", "3.ftexs", "4.ftexs", "5.ftexs", "6.ftexs", "ag.evf", "aia", "aib", "aibc",
			"aig", "aigc", "aim", "aip", "ait", "atsh", "bnd", "bnk", "cc.evf", "clo", "csnav", "dat", "des", "dnav",
			"dnav2", "eng.lng", "ese", "evb", "evf", "fag", "fage", "fago", "fagp", "fagx", "fclo", "fcnp", "fcnpx",
			"fdes", "fdmg", "ffnt", "fmdl", "fmdlb", "fmtt", "fnt", "fova", "fox", "fox2", "fpk", "fpkd", "fpkl", "frdv",
			"fre.lng", "frig", "frt", "fsd", "fsm", "fsml", "fsop", "fstb", "ftex", "fv2", "fx.evf", "fxp", "gani", "geom",
			"ger.lng", "gpfp", "grxla", "grxoc", "gskl", "htre", "info", "ita.lng", "jpn.lng", "json", "lad", "ladb",
			"lani", "las", "lba", "lng", "lpsh", "lua", "mas", "mbl", "mog", "mtar", "mtl", "nav2", "nta", "obr", "obrb",
			"param", "parts", "path", "pftxs", "ph", "phep", "phsd", "por.lng", "qar", "rbs", "rdb", "rdf", "rnav",
			"rus.lng", "sad", "sand", "sani", "sbp", "sd.evf", "sdf", "sim", "simep", "snav", "spa.lng", "spch", "sub",
			"subp", "tgt", "tre2", "txt", "uia", "uif", "uig", "uigb", "uil", "uilb", "utxl", "veh", "vfx", "vfxbin",
			"vfxdb", "vnav", "vo.evf", "vpc", "wem", "wmv", "xml"
		};

		static readonly Dictionary<ulong, string> ExtensionById = new Dictionary<ulong, string>();
		static readonly Dictionary<string, ulong> IdByExtension = new Dictionary<string, ulong>( StringComparer.Ordinal );

		static Hashing()
		{
			foreach ( var extension in FileExtensions )
			{
				ulong id = HashFileName( extension, false ) & 0x1FFF;
				ExtensionById[id] = extension;
				IdByExtension[extension] = id;
			}
		}

		/// <summary>
		/// The 50-bit path hash (plus <see cref="MetaFlag"/> when it applies) of a path such as
		/// "/Assets/tpp/chara/sna/sna0_main0_def". With <paramref name="removeExtension"/> everything from the first dot
		/// is dropped first.
		/// </summary>
		public static ulong HashFileName( string text, bool removeExtension = true )
		{
			if ( removeExtension )
				text = StripExtension( text );

			bool metaFlag = false;
			const string assets = "/Assets/";
			if ( text.StartsWith( assets, StringComparison.Ordinal ) )
			{
				text = text.Substring( assets.Length );
				if ( text.StartsWith( "tpptest", StringComparison.Ordinal ) )
					metaFlag = true;
			}
			else
			{
				metaFlag = true;
			}

			text = text.TrimStart( '/' );

			// The second seed is the last (up to) eight characters, read backwards as a little-endian number.
			const ulong seed0 = 0x9ae16a3b2f90404f;
			ulong seed1 = 0;
			for ( int i = text.Length - 1, j = 0; i >= 0 && j < 8; i--, j++ )
				seed1 |= (ulong)(byte)text[i] << (8 * j);

			ulong hash = CityHash.Hash64WithSeeds( ToBytes( text ), seed0, seed1 ) & PathMask;
			return metaFlag ? hash | MetaFlag : hash;
		}

		/// <summary>The older 48-bit name hash (GzsTool uses it for the keys of encrypted fpk references).</summary>
		public static ulong HashFileNameLegacy( string text, bool removeExtension = true )
		{
			if ( removeExtension )
				text = StripExtension( text );

			const ulong seed0 = 0x9ae16a3b2f90404f;
			ulong seed1 = text.Length > 0 ? (uint)(text[0] << 16) + (uint)text.Length : 0;
			return CityHash.Hash64WithSeeds( ToBytes( text + "\0" ), seed0, seed1 ) & 0xFFFFFFFFFFFF;
		}

		/// <summary>
		/// The full QAR entry hash of a path with its extension, e.g. "/Assets/tpp/pack/player/fova/plfova_sna0_face0_v00.fpk":
		/// the path hash with the extension's id in the top 13 bits. An unknown extension gets id 0.
		/// </summary>
		public static ulong HashFileNameWithExtension( string filePath )
		{
			filePath = filePath.Replace( '\\', '/' );
			int dot = filePath.IndexOf( '.' );
			string hashable = dot == -1 ? filePath : filePath.Substring( 0, dot );
			string extension = dot == -1 ? "" : filePath.Substring( dot + 1 );

			IdByExtension.TryGetValue( extension, out ulong typeId );
			return (typeId << ExtensionShift) | HashFileName( hashable );
		}

		/// <summary>The extension (without the dot, e.g. "fpk" or "1.ftexs") a QAR hash's top 13 bits stand for.</summary>
		public static bool TryGetExtension( ulong hash, out string extension )
		{
			return ExtensionById.TryGetValue( hash >> ExtensionShift, out extension );
		}

		/// <summary>MD5 of raw bytes.</summary>
		public static byte[] Md5( byte[] data ) => FoxEngine.Formats.Md5.Hash( data );

		/// <summary>MD5 of a path's text, one byte per character: how fpk packs name their files.</summary>
		public static byte[] Md5Text( string text ) => FoxEngine.Formats.Md5.Hash( ToBytes( text ) );

		// Everything from the first dot is the extension (so "a.1.ftexs" has the extension "1.ftexs").
		internal static string StripExtension( string text )
		{
			int dot = text.IndexOf( '.' );
			return dot == -1 ? text : text.Substring( 0, dot );
		}

		// The game hashes 8-bit strings. Paths are ASCII; anything else keeps its low byte (Latin-1).
		static byte[] ToBytes( string text )
		{
			var bytes = new byte[text.Length];
			for ( int i = 0; i < text.Length; i++ )
				bytes[i] = (byte)text[i];
			return bytes;
		}
	}
}
