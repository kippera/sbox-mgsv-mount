using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's UI fonts as textures, for player addons to draw the HUD's numbers in the game's own glyphs
/// (<see cref="UiFontCatalog"/>, <see cref="FntFile"/>): <c>ui/font/&lt;font&gt;.vtex</c> is the font's atlas as the
/// game draws from it, <c>ui/font/&lt;font&gt;.vtex/&lt;code point, 4 hex digits&gt;.vtex</c> one glyph's cell (e.g.
/// <c>mount://mgsvtpp/ui/font/cmn-hud-art-M.vtex/0037.vtex</c>, the HUD ammo count's 7). Where each goes and how far
/// the pen steps: <see cref="MgsvHudFonts"/>. Registered as DeveloperOnly.
/// </summary>
internal sealed class UiFontLoader( string font, int code = -1 ) : ResourceLoader<FoxMount>
{
	/// <summary>Registers each of The Phantom Pain's table fonts; returns how many.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken )
	{
		if ( host.Game != FoxGame.Tpp || For( host ) is not { } fonts ) return 0;
		foreach ( var problem in fonts.Catalog.Problems ) Log.Info( $"{host.LogName}: UI fonts: {problem}" );
		int count = 0;
		foreach ( var name in fonts.Catalog.Fonts.Keys )
		{
			// (a font whose table is missing or unreadable isn't offered: its problem is logged above)
			if ( fonts.Get( name ).Table is null ) continue;
			string path = $"ui/font/{name}";
			if ( !taken.Add( path + ".vtex" ) ) continue;
			context.Add( ResourceType.Texture, path, new UiFontLoader( name ) { Flags = ResourceFlags.DeveloperOnly } );
			count++;
		}
		return count;
	}

	/// <summary>A mount's fonts: their definitions and glyph tables, read once per registration.</summary>
	internal sealed class Fonts
	{
		public UiFontCatalog Catalog;
		public readonly Dictionary<string, FntFile> Tables = new( StringComparer.OrdinalIgnoreCase );
		public object Packages;

		/// <summary>Each atlas decoded once, by its path (glyph textures are cut from it): null when it can't be.</summary>
		public readonly Dictionary<string, (byte[] Rgba, int Width, int Height, string Problem)> Atlases = new( StringComparer.OrdinalIgnoreCase );

		/// <summary>A font and its table, or nulls.</summary>
		public (UiFontCatalog.Font Font, FntFile Table) Get( string name ) =>
			name != null && Catalog.Fonts.TryGetValue( name, out var font ) && Tables.TryGetValue( font.Table, out var table ) ? (font, table) : (null, null);
	}

	static readonly Dictionary<string, Fonts> byMount = new( StringComparer.Ordinal );

	/// <summary>The mount's UI fonts, read the first time (and again after the mount is read again), or null.</summary>
	internal static Fonts For( FoxMount host )
	{
		if ( host?.Packages is not { } packages || host.Game != FoxGame.Tpp ) return null;
		lock ( byMount )
		{
			if ( byMount.TryGetValue( host.Ident, out var known ) && known.Packages == packages ) return known;
			byte[] Read( string path ) => packages.TryGet( path, out var file ) ? packages.Read( file ) : host.Files.TryGet( path, out var location ) ? location.Read() : null;
			var fonts = new Fonts { Catalog = UiFontCatalog.Read( Read ), Packages = packages };
			foreach ( var font in fonts.Catalog.Fonts.Values )
			{
				if ( fonts.Tables.ContainsKey( font.Table ) ) continue;
				try
				{
					if ( Read( font.Table ) is { } data ) fonts.Tables[font.Table] = FntFile.Read( data );
					else fonts.Catalog.Problems.Add( $"{font.Table}: not found" );
				}
				catch ( Exception e ) when ( e is System.IO.InvalidDataException or IndexOutOfRangeException or ArgumentException ) { fonts.Catalog.Problems.Add( $"{font.Table}: {e.Message}" ); }
			}
			byMount[host.Ident] = fonts;
			return fonts;
		}
	}

	/// <summary>"&lt;4 hex digits&gt;.vtex" below a font: one glyph's cell.</summary>
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Texture;
		if ( code >= 0 ) return null;
		string stem = name.EndsWith( ".vtex", StringComparison.OrdinalIgnoreCase ) ? name.Substring( 0, name.Length - 5 ) : name;
		if ( stem.Length is < 2 or > 6 || !int.TryParse( stem, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int glyph ) ) return null;
		return new UiFontLoader( font, glyph ) { Flags = ResourceFlags.DeveloperOnly };
	}

	/// <summary>The font's atlas at full size, decoded once per mount reading.</summary>
	(byte[] Rgba, int Width, int Height, string Problem) Atlas( Fonts fonts, UiFontCatalog.Font definition, TextureLibrary library )
	{
		lock ( fonts.Atlases )
		{
			if ( fonts.Atlases.TryGetValue( definition.Texture, out var known ) ) return known;
			(byte[], int, int, string) atlas;
			try
			{
				var source = library.Find( new FmdlTexture { FtexPath = definition.Texture }, null );
				if ( source is null ) atlas = (null, 0, 0, $"no atlas {definition.Texture}");
				else
				{
					var rgba = DdsDecoder.Decode( library.ToDds( source, 0, out var ftex ), out int width, out int height );
					if ( rgba is null ) atlas = (null, 0, 0, $"{definition.Texture}: a format not decoded");
					// (the glyph table counts full-size pixels: an atlas missing its largest level, its side file, won't do)
					else if ( ftex != null && ( width != ftex.Width || height != ftex.Height ) ) atlas = (null, 0, 0, $"{definition.Texture}: only {width}x{height} of {ftex.Width}x{ftex.Height} (a side file is missing)");
					else atlas = (rgba, width, height, null);
				}
			}
			catch ( Exception e ) when ( e is System.IO.InvalidDataException or IndexOutOfRangeException or ArgumentException or System.IO.IOException or NotSupportedException )
			{
				atlas = (null, 0, 0, $"{definition.Texture}: {e.Message}");
			}
			fonts.Atlases[definition.Texture] = atlas;
			return atlas;
		}
	}

	protected override object Load()
	{
		var fonts = For( Host );
		var (definition, table) = fonts?.Get( font ) ?? (null, null);
		if ( definition is null || table is null || Host.Textures is not { } library ) return Empty( "the font isn't there" );
		try
		{
			var (rgba, width, height, problem) = Atlas( fonts, definition, library );
			if ( rgba is null ) return Empty( problem );
			if ( code < 0 ) return Texture.Create( width, height ).WithName( Path ).WithData( rgba ).Finish();
			if ( !table.Glyphs.TryGetValue( code, out var glyph ) ) return Empty( $"no glyph {code:x4}" );
			// The glyph's cell, clipped to the atlas (outside it is clear)
			int w = table.CellX, h = table.CellY;
			var cell = new byte[w * h * 4];
			for ( int y = 0; y < h; y++ )
			{
				int sy = glyph.CellTop + y;
				if ( sy < 0 || sy >= height ) continue;
				for ( int x = 0; x < w; x++ )
				{
					int sx = glyph.CellLeft + x;
					if ( sx < 0 || sx >= width ) continue;
					Buffer.BlockCopy( rgba, ( sy * width + sx ) * 4, cell, ( y * w + x ) * 4, 4 );
				}
			}
			return Texture.Create( w, h ).WithName( Path ).WithData( cell ).Finish();
		}
		catch ( Exception e ) when ( e is System.IO.InvalidDataException or IndexOutOfRangeException or ArgumentException or System.IO.IOException )
		{
			return Empty( e.Message );
		}
	}

	Texture Empty( string why )
	{
		Log.Info( $"{Host.LogName}: {Path}: {why}" );
		return Texture.Create( 1, 1 ).WithName( "mgsv_font_empty" ).WithData( new byte[4] ).Finish();
	}
}

/// <summary>
/// The Phantom Pain's UI fonts for player addons' HUDs: lay a number or a word out in the game's own glyphs, drawing
/// each glyph's texture (<see cref="GlyphPath"/>) at its box (<see cref="GlyphBox"/>) from the pen, then stepping the
/// pen on by its <see cref="Advance"/>. Sizes are pixels on a 720-line screen at the size the game's palette gives the
/// font (multiply by screen height / 720). The HUD's ammo count is "cmn-hud-art-M" (18 px); the other HUD numbers
/// "cmn-hud-art-S" (15), "-L" (20), "-SS" (12); the results screens' big digits "cmn-num-S/M/L" (25/30/35). Font names
/// are the game's palette names (<see cref="Names"/> lists them). Nothing to add to a scene: call the static methods.
/// </summary>
[Title( "MGSV HUD Fonts" ), Category( "MGSV" ), Icon( "pin" )]
public sealed class MgsvHudFonts : Component
{
	static UiFontLoader.Fonts Fonts => UiFontLoader.For( Effects.MgsvEffects.Mount );

	/// <summary>Every font name, comma separated (empty when The Phantom Pain isn't mounted).</summary>
	public static string Names => Fonts is { } fonts ? string.Join( ",", fonts.Catalog.Fonts.Keys.Where( n => fonts.Get( n ).Table is not null ).OrderBy( n => n ) ) : "";

	/// <summary>True when the font is there and has a glyph for <paramref name="code"/> (a code point: '7', '/', 'x', '%').</summary>
	public static bool Has( string font, int code ) => Fonts?.Get( font ).Table?.Glyphs.ContainsKey( code ) == true;

	/// <summary>The glyph's texture, "mount://mgsvtpp/ui/font/&lt;font&gt;.vtex/&lt;code&gt;.vtex", or null when the font has none.</summary>
	public static string GlyphPath( string font, int code ) =>
		Fonts?.Get( font ) is ({ } definition, { } table) && table.Glyphs.ContainsKey( code )
			? $"mount://{Effects.MgsvEffects.Mount.Ident}/ui/font/{definition.Name}.vtex/{code:x4}.vtex" : null;

	/// <summary>
	/// Where the glyph's texture goes from the pen, at the font's size: x right (it starts left of the pen by the glyph's
	/// left inset), y down from the line's top, width, height. Zero when the font has no such glyph.
	/// </summary>
	public static Vector4 GlyphBox( string font, int code )
	{
		var (definition, table) = Fonts?.Get( font ) ?? (null, null);
		if ( table is null || !table.Glyphs.TryGetValue( code, out var glyph ) ) return default;
		var l = UiFontCatalog.Layout( definition, table, glyph );
		return new Vector4( l.X, l.Y, l.Width, l.Height );
	}

	/// <summary>How far the pen steps after the glyph, at the font's size, its spacing included; 0 when it has none.</summary>
	public static float Advance( string font, int code )
	{
		var (definition, table) = Fonts?.Get( font ) ?? (null, null);
		return table is not null && table.Glyphs.TryGetValue( code, out var glyph ) ? UiFontCatalog.Layout( definition, table, glyph ).Advance : 0f;
	}

	/// <summary>The font's size: the height a glyph's box is at the size the game draws it (0 when it isn't there).</summary>
	public static float LineHeight( string font )
	{
		var (definition, table) = Fonts?.Get( font ) ?? (null, null);
		return table is null ? 0f : table.CellY * ( definition.Height > 0 ? definition.Height / table.SizeY : 1f );
	}

	/// <summary>How wide <paramref name="text"/> is laid out in the font: the sum of its glyphs' advances (characters it lacks count 0).</summary>
	public static float Measure( string font, string text )
	{
		if ( string.IsNullOrEmpty( text ) ) return 0f;
		float width = 0f;
		foreach ( char c in text ) width += Advance( font, c );
		return width;
	}
}
