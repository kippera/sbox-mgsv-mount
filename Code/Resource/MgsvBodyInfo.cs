using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The game's own picture and name of a body the mount lists, for player addons' body choosers (<see cref="BodyArt"/>),
/// by the body's model path ("mount://mgsvtpp/characters/mother_base_staff/ddr1_main0_v00.vmdl"; its resource path
/// without the mount, "characters/...", tries The Phantom Pain first). Nothing to add to a scene: call the static
/// methods. Each answers null (or false) for a body the mount doesn't list or the game has nothing for, and never throws.
/// </summary>
[Title( "MGSV Body Info" ), Category( "MGSV" ), Icon( "badge" )]
public sealed class MgsvBodyInfo : Component
{
	/// <summary>What a body's picture is, for framing: a suit swatch (256x128, the swatch in its middle), a portrait (a square photo), a plate (1024x256, the head at the right), a photo (256x512).</summary>
	public enum PictureKinds { None, Swatch, Portrait, Plate, Photo }

	/// <summary>
	/// The texture path of the game's picture of the body, or null: the R&amp;D suit swatch of Snake's outfits and the
	/// staff copies of them (Quiet's outfit swatches for her), the staff photo of the face a staff member wears, the main
	/// cast's Mother Base photo, else their name plate, and Chico's photo from Ground Zeroes. A picture from the other
	/// game's files when only that one has it (Miller's photo for Ground Zeroes' Miller needs The Phantom Pain mounted).
	/// </summary>
	public static string Picture( string model ) => Look( model ).Picture;

	/// <summary>What <see cref="Picture"/> is (None when there is none).</summary>
	public static PictureKinds PictureKind( string model ) => Look( model ).Kind;

	/// <summary>The staff photo of the face the body wears (a staff member, a soldier, a prisoner), or null: for a staff copy of a suit, whose <see cref="Picture"/> is the suit.</summary>
	public static string Portrait( string model ) => Look( model ).Portrait;

	/// <summary>The R&amp;D suit swatch of a player outfit or a staff copy of a suit, or null.</summary>
	public static string Swatch( string model ) => Look( model ).Swatch;

	/// <summary>
	/// The body's display name for <see cref="MgsvLang.Text(string)"/>, or null: the suit's R&amp;D name for Snake's
	/// outfits and the staff copies (a lang id), the cast's name (a hash as 8 hex digits; Skulls: "Skull Soldier").
	/// </summary>
	public static string NameId( string model ) => Look( model ).NameId;

	/// <summary>Whether the body is a woman's.</summary>
	public static bool Female( string model ) => Look( model ).Female;

	record struct Info( string Picture, PictureKinds Kind, string Portrait, string Swatch, string NameId, bool Female );

	// By model path, for the character lists they were found in (a remount makes new ones, and this starts again)
	static readonly Dictionary<string, Info> known = new( StringComparer.OrdinalIgnoreCase );
	static object knownFor;

	static Info Look( string model )
	{
		try
		{
			if ( string.IsNullOrEmpty( model ) ) return default;
			var tpp = Get( "mgsvtpp" );
			var gz = Get( "mgsvgz" );
			lock ( known )
			{
				// (only what both mounts have finished registering: a texture not added yet would look like one the game lacks)
				var lists = (tpp?.RegisteredCharacters, gz?.RegisteredCharacters);
				if ( !Equals( knownFor, lists ) ) { known.Clear(); knownFor = lists; }
				if ( known.TryGetValue( model, out var found ) ) return found;
				var info = Find( model, tpp, gz, out bool complete );
				// A miss isn't kept while a mount is still reading its files
				if ( complete ) known[model] = info;
				return info;
			}
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"MGSV body info: {model}: {e.Message}" );
			return default;
		}
	}

	/// <summary>The mount once it has registered everything; null before (or not mounted).</summary>
	static FoxMount Get( string ident ) => Sandbox.Mounting.Directory.Get( ident ) is FoxMount { IsMounted: true, RegisteredCharacters: not null } mount ? mount : null;

	static Info Find( string model, FoxMount tpp, FoxMount gz, out bool complete )
	{
		complete = false;
		// "mount://mgsvtpp/characters/x/y.vmdl", "characters/x/y.vmdl" or without the extension
		string id = model.Replace( '\\', '/' );
		FoxMount host = null;
		if ( id.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) )
		{
			int slash = id.IndexOf( '/', 8 );
			if ( slash < 0 ) return default;
			string ident = id.Substring( 8, slash - 8 );
			host = ident.Equals( "mgsvtpp", StringComparison.OrdinalIgnoreCase ) ? tpp : ident.Equals( "mgsvgz", StringComparison.OrdinalIgnoreCase ) ? gz : null;
			if ( host is null ) { complete = !ident.StartsWith( "mgsv", StringComparison.OrdinalIgnoreCase ); return default; }
			id = id.Substring( slash + 1 );
		}
		id = id.TrimStart( '/' );
		if ( id.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) id = id[..^5];

		CharacterRecipe recipe = null;
		foreach ( var mount in host is not null ? new[] { host } : new[] { tpp, gz } )
		{
			recipe = mount?.RegisteredCharacters?.Recipes.FirstOrDefault( r => string.Equals( r.Id, id, StringComparison.OrdinalIgnoreCase ) );
			if ( recipe is not null ) { host = mount; break; }
		}
		if ( recipe is null || recipe.Models.Count == 0 )
		{
			complete = true;
			return default;
		}

		string stem = System.IO.Path.GetFileName( recipe.Id );
		string bodyStem = System.IO.Path.GetFileNameWithoutExtension( recipe.Models[0] );
		bool playerOutfit = recipe.Group == "Player outfits";
		var keys = BodyArt.SuitKeys( stem, bodyStem, playerOutfit ).ToList();
		WeaponTables tables = null;
		if ( tpp is not null ) lock ( WeaponModels.TablesByMount ) WeaponModels.TablesByMount.TryGetValue( tpp.Ident, out tables );

		// Each picture from the body's own game's files, else the other's
		var mounts = new[] { host, host == tpp ? gz : tpp }.Where( m => m is not null ).ToArray();
		string Resolve( string gamePath )
		{
			foreach ( var mount in mounts )
				if ( WeaponIcons.ResourceOf( mount, gamePath ) is { } path ) return path;
			return null;
		}

		string swatch = null, picture = null;
		var kind = PictureKinds.None;
		foreach ( var key in keys )
			if ( Resolve( BodyArt.SuitIcon( key ) ) is { } path ) { swatch = path; break; }
		foreach ( var candidate in BodyArt.Candidates( stem, keys, recipe.Portrait ) )
			if ( Resolve( candidate.Path ) is { } path ) { picture = path; kind = (PictureKinds)(int)candidate.Kind; break; }
		string portrait = Resolve( BodyArt.StaffPhoto( recipe.Portrait ) );
		string nameId = BodyArt.NameIdOf( stem, keys, tables?.SuitNames, playerOutfit );
		// The suit names come with The Phantom Pain's weapon tables, read after its characters
		complete = keys.Count == 0 || tpp is null || tables is not null;
		return new Info( picture, kind, portrait, swatch, nameId, recipe.Female );
	}
}
