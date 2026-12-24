using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>What a body's game picture is (<see cref="BodyArt"/>), so a menu frames it right.</summary>
	public enum BodyPictureKind { None, Swatch, Portrait, Plate, Photo }

	/// <summary>
	/// The game's own pictures and display names of the bodies the mount lists, for a player addon's body chooser:
	/// <list type="bullet">
	/// <item>a suit swatch: the R&amp;D menu's suit icon (EquipIcon/suit/ui_st_&lt;key&gt;_alp, 256x128) for Snake's outfits and
	/// the staff copies of them, keyed as their names are (<see cref="OutfitNames.Keys"/>); Quiet's outfits have theirs
	/// among the buddy icons (EquipIcon/buddy/ui_qwp_suit_*_alp);</item>
	/// <item>a portrait: the staff photo of the table face a staff body wears (StaffImage/ui_face_NNN_0, 512x512), or the
	/// main cast's Mother Base photo (StaffImage/mb_staff_face_*);</item>
	/// <item>a plate: the key character's name plate (plate/mb_plate_*_nml, 1024x256, the head at about 0.55 to 0.88 of
	/// its width) for the cast without a photo;</item>
	/// <item>a photo: Ground Zeroes' photo of Chico in his cell.</item>
	/// </list>
	/// Names are lang ids (the suit's R&amp;D name) or StrCode32 hashes as 8 hex digits (the cast's names: The Phantom
	/// Pain's text stores only hashes). Identifiers only: the pictures and the text are read from the game at run time.
	/// </summary>
	public static class BodyArt
	{
		public const string SuitIcons = "/Assets/tpp/ui/texture/EquipIcon/suit/";
		public const string BuddyIcons = "/Assets/tpp/ui/texture/EquipIcon/buddy/";
		public const string StaffImages = "/Assets/tpp/ui/texture/StaffImage/";
		public const string Plates = "/Assets/tpp/ui/texture/plate/";

		/// <summary>Ground Zeroes' photo of Chico (a mission target photo, 256x512), in that game's files.</summary>
		public const string ChicoPhoto = "/Assets/tpp/ui/texture/Photo/gz/mb_photo_40_20010_010_1.ftex";

		/// <summary>The main cast's Mother Base photos (StaffImage/mb_staff_face_&lt;name&gt;), by character code.</summary>
		static readonly Dictionary<string, string> CastPhotos = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["sna"] = "snake", ["kaz"] = "miller", ["oce"] = "ocelot", ["ooc"] = "ocelot", ["qui"] = "quiet", ["hyu"] = "heuy",
			["cdt"] = "codetalker", ["avm"] = "avatar",
		};

		/// <summary>The name plates of the cast without a photo (plate/mb_plate_&lt;name&gt;_nml), by character code.</summary>
		static readonly Dictionary<string, string> CastPlates = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["wsp"] = "skf", ["ish"] = "ish", ["lqd"] = "eli", ["mnt"] = "mnt", ["vol"] = "vol",
		};

		/// <summary>
		/// The cast's names in the game's text, as StrCode32 hashes (TPP's menus and Mother Base; Miller, Huey, Skull Face,
		/// Paz and Chico's are in Ground Zeroes' text too), by character code.
		/// </summary>
		static readonly Dictionary<string, uint> CastNames = new Dictionary<string, uint>( StringComparer.OrdinalIgnoreCase )
		{
			["oce"] = 0x2fae4440, ["ooc"] = 0x2fae4440, ["kaz"] = 0xc01e139e, ["qui"] = 0x3af4eb85, ["hyu"] = 0x82a685cf,
			["cdt"] = 0x9441f277, ["ish"] = 0x37bd1f74, ["wsp"] = 0xa8e5726e, ["lqd"] = 0xdbcc1e1e, ["mnt"] = 0xc666f257,
			["vol"] = 0xcbfe53ae, ["paz"] = 0x79fcd6a9, ["chi"] = 0xd1d52d23, ["wmu"] = 0xfedff785, ["avm"] = 0xd16af890,
		};

		/// <summary>The hashes <see cref="NameIdOf"/> can give, for the probe to check against the game's text.</summary>
		public static IEnumerable<uint> CastNameHashes => CastNames.Values;

		/// <summary>The character code: the stem's letters before its first digit ("dds", "qui", "wsp").</summary>
		public static string Code( string stem )
		{
			if ( string.IsNullOrEmpty( stem ) ) return "";
			int i = 0;
			while ( i < stem.Length && char.IsLetter( stem[i] ) ) i++;
			string code = stem.Substring( 0, i ).ToLowerInvariant();
			// Quiet's "quip" body is hers
			return code == "quip" ? "qui" : code;
		}

		/// <summary>A staff member's copy of one of Snake's suits ("dds4_enem0_def", "sna5_plyf0_def_v00", "dla0_plym0_def").</summary>
		public static bool IsSuitCopy( string stem ) =>
			!string.IsNullOrEmpty( stem ) && ( stem.IndexOf( "_ply", StringComparison.OrdinalIgnoreCase ) >= 0
				|| stem.StartsWith( "dds4_ene", StringComparison.OrdinalIgnoreCase ) || stem.StartsWith( "dds5_ene", StringComparison.OrdinalIgnoreCase ) );

		/// <summary>
		/// The R&amp;D suit keys a body's swatch and suit name may be under, best first: a player outfit's or a staff copy's
		/// (the sneaking suit and battle dress copies, dds4/dds5_ene*, are sna4's and sna5's); none for anyone else.
		/// <paramref name="bodyStem"/> is the body model's stem, <paramref name="stem"/> the listed one.
		/// </summary>
		public static IEnumerable<string> SuitKeys( string stem, string bodyStem, bool playerOutfit )
		{
			if ( !playerOutfit && !IsSuitCopy( stem ) ) yield break;
			if ( stem.StartsWith( "dds4_ene", StringComparison.OrdinalIgnoreCase ) ) { yield return "sna4"; yield break; }
			if ( stem.StartsWith( "dds5_ene", StringComparison.OrdinalIgnoreCase ) ) { yield return "sna5"; yield break; }
			foreach ( var key in OutfitNames.Keys( string.IsNullOrEmpty( bodyStem ) ? stem : bodyStem ) ) yield return key;
		}

		/// <summary>A suit key's swatch ("sna4" → .../EquipIcon/suit/ui_st_sna4_alp.ftex).</summary>
		public static string SuitIcon( string key ) => SuitIcons + "ui_st_" + key + "_alp.ftex";

		/// <summary>Quiet's outfit swatch for her bodies that have one (qui0's four looks, qui4, qui5), else null.</summary>
		public static string QuietIcon( string stem )
		{
			if ( string.IsNullOrEmpty( stem ) ) return null;
			string s = stem.ToLowerInvariant();
			string key = s.StartsWith( "qui0_main0_def" ) ? "qui0"
				: s.StartsWith( "qui0_main0_bld" ) ? "qui0_bld"
				: s.StartsWith( "qui0_main0_gld" ) ? "qui0_gld"
				: s.StartsWith( "qui0_main0_slv" ) ? "qui0_slv"
				: s.StartsWith( "qui4" ) ? "qui4"
				: s.StartsWith( "qui5" ) ? "qui5" : null;
			return key is null ? null : BuddyIcons + "ui_qwp_suit_" + key + "_alp.ftex";
		}

		/// <summary>A table face's staff photo ("ui_face_380" → .../StaffImage/ui_face_380_0.ftex).</summary>
		public static string StaffPhoto( string uiTexture ) => string.IsNullOrEmpty( uiTexture ) ? null : StaffImages + uiTexture + "_0.ftex";

		/// <summary>The main cast's Mother Base photo for a character code, or null.</summary>
		public static string CastPhoto( string code ) => CastPhotos.TryGetValue( code ?? "", out var name ) ? StaffImages + "mb_staff_face_" + name + ".ftex" : null;

		/// <summary>The name plate for a character code without a photo, or null.</summary>
		public static string CastPlate( string code ) => CastPlates.TryGetValue( code ?? "", out var name ) ? Plates + "mb_plate_" + name + "_nml.ftex" : null;

		/// <summary>The cast member's name as an 8-hex-digit hash for a character code, or null.</summary>
		public static string CastNameId( string code ) => CastNames.TryGetValue( code ?? "", out var hash ) ? hash.ToString( "x8" ) : null;

		/// <summary>
		/// The pictures to try for a body, best first, each with its kind: a swatch for a player outfit or a staff copy of
		/// a suit (<paramref name="suitKeys"/>), Quiet's outfit swatch, the cast's photo, the staff photo of the face it
		/// wears (<paramref name="portrait"/>), the cast's plate, and Chico's Ground Zeroes photo. The caller takes the
		/// first the game has.
		/// </summary>
		public static IEnumerable<(string Path, BodyPictureKind Kind)> Candidates( string stem, IEnumerable<string> suitKeys, string portrait )
		{
			foreach ( var key in suitKeys ) yield return (SuitIcon( key ), BodyPictureKind.Swatch);
			string code = Code( stem );
			if ( code == "qui" && QuietIcon( stem ) is { } quiet ) yield return (quiet, BodyPictureKind.Swatch);
			// (the cast's own photo first: a look-alike wearing a table face, ooc0, is still Ocelot)
			if ( CastPhoto( code ) is { } photo ) yield return (photo, BodyPictureKind.Portrait);
			if ( StaffPhoto( portrait ) is { } face ) yield return (face, BodyPictureKind.Portrait);
			if ( CastPlate( code ) is { } plate ) yield return (plate, BodyPictureKind.Plate);
			if ( code == "chi" ) yield return (ChicoPhoto, BodyPictureKind.Photo);
		}

		/// <summary>
		/// The body's display name as a lang id or hash: the suit's R&amp;D name for a player outfit or staff copy
		/// (<paramref name="suitNames"/>: key → name id; the naked Snake's by <see cref="OutfitNames.NakedName"/>), the cast's
		/// name, else null.
		/// </summary>
		public static string NameIdOf( string stem, IEnumerable<string> suitKeys, IReadOnlyDictionary<string, string> suitNames, bool playerOutfit )
		{
			if ( suitNames != null )
				foreach ( var key in suitKeys )
					if ( suitNames.TryGetValue( key, out var id ) && !string.IsNullOrEmpty( id ) ) return id;
			if ( playerOutfit && stem != null && stem.StartsWith( "sna8", StringComparison.OrdinalIgnoreCase ) ) return OutfitNames.NakedName.ToString( "x8" );
			return CastNameId( Code( stem ) );
		}
	}
}
