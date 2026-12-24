using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's UI layouts (.uif, <see cref="UifFile"/>) as textures an addon can load by path, drawn by
/// <see cref="UifRaster"/> the first time each is loaded (the game's HUD pieces for a player addon: the life gauge,
/// the weapon box, the damage and notice arcs, head markers, action prompts...):
/// <list type="bullet">
/// <item><c>ui/&lt;folder&gt;/&lt;layout&gt;.vtex</c>: the whole layout as it rests (a layout that shows nothing until
/// its animation fades it in, drawn as if faded in), e.g. <c>mount://mgsvtpp/ui/hud_damage/UI_hud_damage_angl.vtex</c>
/// for /Assets/tpp/ui/ModelAsset/hud_damage/Scenes/UI_hud_damage_angl.uif;</item>
/// <item><c>.../&lt;layout&gt;.vtex/all.vtex</c>: everything in it, hidden parts included;</item>
/// <item><c>.../&lt;layout&gt;.vtex/&lt;node&gt;.vtex</c>: one node and what hangs from it, hidden parts included, by its
/// name hash as eight hex digits (the names themselves aren't known), e.g. <c>.../UI_hud_eqp_body.vtex/717536a6.vtex</c>.</item>
/// </list>
/// Every picture is centred on the layout's own origin and drawn at <see cref="UifPieces.PixelsPerUnit"/> pixels a layout unit,
/// covering the layout's reach each way from it (at most <see cref="UifPieces.MostUnits"/>): drawn centred where the layout's
/// origin goes, at its pixel size times (screen height / 72) / 15, the pictures of one layout (at rest, all, its nodes)
/// line up as the game lays them out, and an arc turned about the picture's centre turns about the layout's origin.
/// Where separate layouts sit relative to each other isn't known. Colours and alpha are baked
/// in as the layout gives them. Where the game places each layout on the screen (its .uilb), its animations (.uia) and
/// its text aren't read. Registered as DeveloperOnly: they load by path but stay off the menus.
/// </summary>
internal sealed class UifTextureLoader( PackagedFile file, uint? node = null, bool everything = false ) : ResourceLoader<FoxMount>
{
	const string Folder = "/Assets/tpp/ui/ModelAsset/";

	/// <summary>Registers every named layout under /Assets/tpp/ui/ModelAsset/ (The Phantom Pain only); returns how many.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken )
	{
		if ( host.Game != FoxGame.Tpp ) return 0;
		int count = 0;
		foreach ( var file in host.Packages.WithExtension( "uif" ) )
		{
			if ( !file.Named || !file.Path.StartsWith( Folder, StringComparison.OrdinalIgnoreCase ) ) continue;
			int slash = file.Path.IndexOf( '/', Folder.Length );
			if ( slash < 0 ) continue;
			string folder = file.Path.Substring( Folder.Length, slash - Folder.Length );
			string path = $"ui/{folder}/{System.IO.Path.GetFileNameWithoutExtension( file.Path )}";
			if ( !taken.Add( path + ".vtex" ) ) continue;
			context.Add( ResourceType.Texture, path, new UifTextureLoader( file ) { Flags = ResourceFlags.DeveloperOnly } );
			count++;
		}
		return count;
	}

	/// <summary>"all.vtex" or "&lt;8 hex digits&gt;.vtex" below a layout: everything in it, or one node and what hangs from it.</summary>
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Texture;
		if ( node is not null || everything ) return null;
		string stem = name.EndsWith( ".vtex", StringComparison.OrdinalIgnoreCase ) ? name.Substring( 0, name.Length - 5 ) : name;
		if ( stem.Equals( "all", StringComparison.OrdinalIgnoreCase ) ) return new UifTextureLoader( file, null, true ) { Flags = ResourceFlags.DeveloperOnly };
		if ( stem.Length == 8 && uint.TryParse( stem, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint hash ) )
			return new UifTextureLoader( file, hash ) { Flags = ResourceFlags.DeveloperOnly };
		return null;
	}

	protected override object Load()
	{
		if ( Host.Packages is not { } packages || Host.Textures is not { } library )
		{
			Log.Warning( $"{Host.LogName}: {Path}: the mount isn't loaded" );
			return Empty();
		}
		// The textures it names, decoded for this picture only (most layouts use a few, and nothing is kept)
		// (named by the dictionary when the find has no path, so "_clp" textures are told: they're sampled clamped)
		var names = Host switch { Mounts.Tpp.TppMount tpp => tpp.Names, Mounts.Survive.SurviveMount survive => survive.Names, _ => null };
		var reader = new UifTextures( library, names is null ? null : h => names.TryGetQarName( h, out var name ) ? name : null );
		try
		{
			var uif = UifFile.Read( packages.Read( file ) );
			var drawables = UifPieces.Pick( uif, node, everything, out string problem );
			if ( problem is not null ) Log.Info( $"{Host.LogName}: {Path}: {problem}" );
			var rgba = UifPieces.Draw( drawables, h => reader.Get( h, file.Package ), out int width, out int height );
			foreach ( var missing in reader.Problems.Distinct().Take( 3 ) ) Log.Info( $"{Host.LogName}: {Path}: {missing}" );
			if ( rgba is null )
			{
				if ( drawables.Count > 0 ) Log.Info( $"{Host.LogName}: {Path}: its sprites have no usable corners" );
				return Empty();
			}
			return Texture.Create( width, height ).WithName( Path ).WithData( rgba ).Finish();
		}
		catch ( Exception e ) when ( e is System.IO.InvalidDataException or IndexOutOfRangeException or ArgumentException or System.IO.IOException )
		{
			Log.Warning( $"{Host.LogName}: {Path}: couldn't draw {file.Path}: {e.Message}" );
			return Empty();
		}
	}

	static Texture Empty() => Texture.Create( 1, 1 ).WithName( "mgsv_ui_empty" ).WithData( new byte[4] ).Finish();
}
