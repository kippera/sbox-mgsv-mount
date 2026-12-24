using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A Fox Engine UI bitmap font table (.fnt, The Phantom Pain's /Assets/tpp/ui/Font/): where each glyph sits on its
	/// atlas texture (Font_*_alp.ftex, named beside it by the font's definition, <see cref="UiFontCatalog"/>).
	/// <list type="bullet">
	/// <item>Header, six u16: 0, the nominal size (<see cref="SizeX"/>, <see cref="SizeY"/>: 34 for the "32p" fonts),
	/// the atlas cell (<see cref="CellX"/>, <see cref="CellY"/>) and the record count.</item>
	/// <item>16-byte records: u32 code point, u16 y, u16 x (the cell's left edge plus the left inset), u32 0, u16 left
	/// inset, u16 right inset. The ink sits in the cell; the glyph's width is the cell's less both insets.</item>
	/// </list>
	/// The records are in atlas order, not sorted; some fonts pad the table with zero records and junk after them (the
	/// table ends at the first code 0), and a code may appear twice (the first is kept). Decoded for this mount from the
	/// files (2026-12-24).
	/// </summary>
	public sealed class FntFile
	{
		public sealed class Glyph
		{
			public int Code;

			/// <summary>The glyph's cell on the atlas (pixels, top-left origin): <see cref="CellX"/> by <see cref="CellY"/>.</summary>
			public int CellLeft, CellTop;

			/// <summary>Cell columns trimmed off the glyph's left and right: its width is the cell's less both.</summary>
			public int Left, Right;
		}

		public int SizeX, SizeY, CellX, CellY;
		public readonly Dictionary<int, Glyph> Glyphs = new Dictionary<int, Glyph>();

		/// <summary>
		/// The width a glyph steps the pen by, in atlas pixels before the font's spacing: its cell less its insets. (The
		/// nominal size is larger than the cell in two of the three tables, Rodin 116 in 94 and CUTIE 76 in 72, so less the
		/// insets it would reach past the glyph's own cell; the cell less them holds every glyph's ink in all three.)
		/// </summary>
		public int Width( Glyph glyph ) => Math.Max( 0, CellX - glyph.Left - glyph.Right );

		static ushort U16( ReadOnlySpan<byte> b, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( b.Slice( at, 2 ) );

		public static FntFile Read( ReadOnlySpan<byte> b )
		{
			if ( b.Length < 12 ) throw new InvalidDataException( "fnt: too short" );
			var file = new FntFile { SizeX = U16( b, 2 ), SizeY = U16( b, 4 ), CellX = U16( b, 6 ), CellY = U16( b, 8 ) };
			int count = U16( b, 10 );
			if ( file.SizeX == 0 || file.SizeY == 0 || file.CellX == 0 || file.CellY == 0 ) throw new InvalidDataException( "fnt: empty size or cell" );
			for ( int i = 0; i < count && 12 + 16 * ( i + 1 ) <= b.Length; i++ )
			{
				int at = 12 + 16 * i;
				int code = (int)BinaryPrimitives.ReadUInt32LittleEndian( b.Slice( at, 4 ) );
				if ( code == 0 ) break;
				int y = U16( b, at + 4 ), x = U16( b, at + 6 ), left = U16( b, at + 12 ), right = U16( b, at + 14 );
				// (a junk inset, such as 0xffff, counts as none)
				if ( left >= file.CellX ) left = 0;
				if ( right >= file.CellX || left + right >= file.CellX ) right = 0;
				if ( code < 0 || file.Glyphs.ContainsKey( code ) || x < left ) continue;
				file.Glyphs[code] = new Glyph { Code = code, CellLeft = x - left, CellTop = y, Left = left, Right = right };
			}
			return file;
		}
	}

	/// <summary>
	/// The Phantom Pain's UI fonts as its palettes define them (UiFontDataElement entities in
	/// /Assets/tpp/ui/GraphAsset/Common/data/*_art.fox2): each font name ("cmn-hud-art-M", the HUD's ammo count) with its
	/// glyph table (.fnt), atlas texture, size (pixels on a 720-line screen) and spacing. Fonts with no table use the
	/// system fonts (.ffnt) and aren't listed. The default language's (an empty language) definitions only.
	/// </summary>
	public sealed class UiFontCatalog
	{
		public sealed class Font
		{
			public string Name, Table, Texture;

			/// <summary>The size it's drawn at (pixels on a 720-line screen) across and down; the table's nominal size scales to it.</summary>
			public float Width, Height;

			/// <summary>Added to every glyph's step, in the table's pixels (scaled with the glyph: -3 at 34 is -1.6 at 18).</summary>
			public float TextSpace;

			public float LineSpace;
		}

		/// <summary>The palettes' files.</summary>
		public static readonly string[] Files =
		{
			"/Assets/tpp/ui/GraphAsset/Common/data/common_art.fox2",
			"/Assets/tpp/ui/GraphAsset/Common/data/hud_art.fox2",
			"/Assets/tpp/ui/GraphAsset/Common/data/mb_dvc_art.fox2",
			"/Assets/tpp/ui/GraphAsset/Common/data/menu_art.fox2",
			"/Assets/tpp/ui/GraphAsset/Common/data/subtitles_art.fox2",
		};

		public readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>( StringComparer.OrdinalIgnoreCase );
		public readonly List<string> Problems = new List<string>();

		/// <summary>Reads the palettes; <paramref name="read"/> gives a file's bytes by path, or null.</summary>
		public static UiFontCatalog Read( Func<string, byte[]> read )
		{
			var catalog = new UiFontCatalog();
			foreach ( var path in Files )
			{
				byte[] data;
				try { data = read( path ); }
				catch ( Exception e ) when ( e is InvalidDataException or IOException ) { catalog.Problems.Add( $"{path}: {e.Message}" ); continue; }
				if ( data == null ) { catalog.Problems.Add( $"{path}: not found" ); continue; }
				try
				{
					foreach ( var entity in FoxDataSet.Read( data ).OfClass( "UiFontDataElement" ) )
					{
						if ( !string.IsNullOrEmpty( entity.GetString( "language" ) ) ) continue;
						var name = entity.GetString( "fontName" );
						var table = entity.GetString( "fontFile" );
						var texture = entity.GetString( "texturePath" );
						if ( name == null || table == null || texture == null || catalog.Fonts.ContainsKey( name ) ) continue;
						catalog.Fonts[name] = new Font
						{
							Name = name, Table = table, Texture = texture,
							Width = entity.GetValue( "fontWidth", 0f ), Height = entity.GetValue( "fontHeight", 0f ),
							TextSpace = entity.GetValue( "textSpace", 0f ), LineSpace = entity.GetValue( "lineSpace", 0f ),
						};
					}
				}
				catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException ) { catalog.Problems.Add( $"{path}: {e.Message}" ); }
			}
			return catalog;
		}

		/// <summary>
		/// A glyph laid out at the font's size (pixels on a 720-line screen): where its cell picture goes from the pen
		/// (x right, y down from the line's top), how big, and how far the pen steps after it.
		/// </summary>
		public static (float X, float Y, float Width, float Height, float Advance) Layout( Font font, FntFile table, FntFile.Glyph glyph )
		{
			float sx = font.Width > 0 ? font.Width / table.SizeX : 1f, sy = font.Height > 0 ? font.Height / table.SizeY : 1f;
			return (-glyph.Left * sx, 0f, table.CellX * sx, table.CellY * sy, ( table.Width( glyph ) + font.TextSpace ) * sx);
		}
	}
}
