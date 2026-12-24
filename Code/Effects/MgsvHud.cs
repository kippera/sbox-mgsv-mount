using System.Threading.Tasks;
using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Effects;

/// <summary>
/// The Phantom Pain's own HUD pieces for the MGSV guns, drawn from the game's .uif layouts (<see cref="UifFile"/>) into
/// textures on first use (<see cref="UifRaster"/>, off the main thread):
/// <list type="bullet">
/// <item>the crosshairs (UI_rtcl_hand, _aslt, _smcn, _mcn, _shot, _snpr, _gndr, _msil; _hand_scale for the tranquiliser
/// pistols), one picture per arm so the arms can spread with the gun's bloom;</item>
/// <item>the scope reticles (UI_wpscope_st00 ... st16, ar02, ms00 ... ms03), under the scope's black lens frame: the
/// binocular layout's lens mask (UI_bino's hud_msk_fps_c4_clp sprite, which the game's raise animation draws round), as
/// a circle 83 units across with black beyond (a dot sight's, st02 and st10, without the frame, over the raised gun);</item>
/// <item>the lock-on marker (UI_hud_mrkr_lkon, its faded-in state).</item>
/// </list>
/// Layout units: 72 to the screen's height. Every machine draws its own; nothing here is networked.
/// </summary>
public static class MgsvHud
{
	const string ReticleFolder = "/Assets/tpp/ui/ModelAsset/hud_reticle/Scenes/";
	const string ScopeFolder = "/Assets/tpp/ui/ModelAsset/hud_bino/Scenes/";
	const string LockOnPath = "/Assets/tpp/ui/ModelAsset/hud_marker_lockon/Scenes/UI_hud_mrkr_lkon.uif";
	const string FramePath = ScopeFolder + "UI_bino.uif";

	/// <summary>Layout units to a screen's height; pixels a unit is drawn at in the baked pictures.</summary>
	const float UnitsHigh = 72f, BakePixels = 15f;

	/// <summary>The scope's lens across (layout units: in the game a 1080p screen's lens is about 1250 px).</summary>
	const float LensUnits = 83f;

	/// <summary>A baked piece: its picture, its box at rest (layout units: left, top, width, height; y down) and how it moves with the spread.</summary>
	sealed class Piece
	{
		public byte[] Rgba;
		public int Width, Height;
		public Texture Texture;
		public float Left, Top, SizeX, SizeY;
		public Vector2 Arm;
	}

	sealed class Layout
	{
		public volatile bool Ready;
		public List<Piece> Pieces = new();
	}

	static readonly Dictionary<string, Layout> layouts = new( StringComparer.OrdinalIgnoreCase );
	static UifTextures textures;
	static TextureLibrary texturesOf;

	/// <summary>The crosshair layout for a receiver's reticle type (RETICLE_UI_ASSAULT ...), or null for none.</summary>
	public static string CrosshairFor( string reticle ) => reticle switch
	{
		"RETICLE_UI_HANDGUN" => "UI_rtcl_hand",
		"RETICLE_UI_HANDGUN_TRANQ" => "UI_rtcl_hand_scale",
		"RETICLE_UI_ASSAULT" => "UI_rtcl_aslt",
		"RETICLE_UI_SUBMACHINEGUN" => "UI_rtcl_smcn",
		"RETICLE_UI_MACHINEGUN" => "UI_rtcl_mcn",
		"RETICLE_UI_SHOTGUN" => "UI_rtcl_shot",
		"RETICLE_UI_SNIPER" => "UI_rtcl_snpr",
		"RETICLE_UI_GRENADER" => "UI_rtcl_gndr",
		"RETICLE_UI_MISSILE" => "UI_rtcl_msil",
		_ => null,
	};

	/// <summary>
	/// Draws crosshair <paramref name="name"/> centred on <paramref name="centre"/>, each arm pushed out to
	/// <paramref name="spreadPixels"/> from the centre when that's further than it rests. False while it isn't ready.
	/// </summary>
	public static bool DrawCrosshair( Painter painter, string name, Vector2 centre, float spreadPixels, float opacity = 1f )
	{
		var layout = Get( name, ReticleFolder + name + ".uif", Kind.Crosshair );
		if ( layout is null || !layout.Ready ) return false;
		float unit = centre.y * 2f / UnitsHigh;
		foreach ( var piece in layout.Pieces )
		{
			if ( !Upload( piece ) ) continue;
			var push = Vector2.Zero;
			if ( piece.Arm.Length > 0.01f )
			{
				float rest = piece.Arm.Length * unit;
				push = piece.Arm.Normal * MathF.Max( 0f, spreadPixels - rest );
			}
			var rect = new Rect( centre.x + piece.Left * unit + push.x, centre.y + piece.Top * unit + push.y, piece.SizeX * unit, piece.SizeY * unit );
			painter.Texture( piece.Texture, rect, Color.White.WithAlpha( opacity ), Sandbox.Rendering.FilterMode.Bilinear );
		}
		return true;
	}

	/// <summary>Draws scope <paramref name="name"/> (UI_wpscope_st09 ...) over the whole screen, inside its black lens frame (a dot sight's, st02 ..., without). False while it isn't ready.</summary>
	public static bool DrawScope( Painter painter, string name, Vector2 centre, bool frame = true )
	{
		var lens = frame ? Get( "frame", FramePath, Kind.Frame ) : null;
		var reticle = name is null ? null : Get( name, ScopeFolder + name + ".uif", Kind.Scope );
		float unit = centre.y * 2f / UnitsHigh;
		bool drawn = false;
		if ( reticle is { Ready: true } )
			foreach ( var piece in reticle.Pieces )
			{
				if ( !Upload( piece ) ) continue;
				painter.Texture( piece.Texture, new Rect( centre.x + piece.Left * unit, centre.y + piece.Top * unit, piece.SizeX * unit, piece.SizeY * unit ), Color.White, Sandbox.Rendering.FilterMode.Bilinear );
				drawn = true;
			}
		if ( lens is { Ready: true } && lens.Pieces.Count > 0 && Upload( lens.Pieces[0] ) )
		{
			var piece = lens.Pieces[0];
			var box = new Rect( centre.x + piece.Left * unit, centre.y + piece.Top * unit, piece.SizeX * unit, piece.SizeY * unit );
			painter.Texture( piece.Texture, box, Color.White, Sandbox.Rendering.FilterMode.Bilinear );
			// Black beyond the frame's square
			using var scope = painter.Scope();
			painter.Fill = Color.Black;
			painter.Stroke = Stroke.None;
			float w = centre.x * 2f, h = centre.y * 2f;
			if ( box.Left > 0 ) { painter.Rect( new Rect( 0, 0, box.Left + 1, h ), default ); painter.Rect( new Rect( box.Right - 1, 0, w - box.Right + 1, h ), default ); }
			if ( box.Top > 0 ) { painter.Rect( new Rect( 0, 0, w, box.Top + 1 ), default ); painter.Rect( new Rect( 0, box.Bottom - 1, w, h - box.Bottom + 1 ), default ); }
			drawn = true;
		}
		return drawn;
	}

	/// <summary>Draws the lock-on marker centred on <paramref name="centre"/>, <paramref name="size"/> times its size; a lock in the making is fainter and larger.</summary>
	public static bool DrawLockOn( Painter painter, Vector2 centre, Vector2 screenCentre, float size, float opacity )
	{
		var layout = Get( "lockon", LockOnPath, Kind.LockOn );
		if ( layout is null || !layout.Ready ) return false;
		float unit = screenCentre.y * 2f / UnitsHigh * size;
		foreach ( var piece in layout.Pieces )
		{
			if ( !Upload( piece ) ) continue;
			painter.Texture( piece.Texture, new Rect( centre.x + piece.Left * unit, centre.y + piece.Top * unit, piece.SizeX * unit, piece.SizeY * unit ), Color.White.WithAlpha( opacity ), Sandbox.Rendering.FilterMode.Bilinear );
		}
		return true;
	}

	enum Kind { Crosshair, Scope, Frame, LockOn }

	/// <summary>The layout, starting its bake the first time (null when TPP isn't mounted or it isn't there).</summary>
	static Layout Get( string key, string path, Kind kind )
	{
		lock ( layouts )
		{
			if ( layouts.TryGetValue( key, out var known ) ) return known;
			if ( MgsvEffects.Mount is not { } mount || mount.Packages is not { } packages || !packages.TryGet( path, out var file ) )
			{
				layouts[key] = null;
				return null;
			}
			if ( texturesOf != mount.Textures ) { textures = new UifTextures( mount.Textures ); texturesOf = mount.Textures; }
			var layout = new Layout();
			layouts[key] = layout;
			var reader = textures;
			_ = GameTask.RunInThreadAsync( () =>
			{
				try
				{
					var uif = UifFile.Read( packages.Read( file ) );
					layout.Pieces = Bake( uif, kind, h => reader.Get( h, file.Package ) );
				}
				catch ( Exception e ) { Log.Warning( e, $"MGSV HUD: {path} didn't draw" ); }
				foreach ( var problem in reader.Problems.Distinct().Take( 3 ) ) Log.Info( $"MGSV HUD: {problem}" );
				layout.Ready = true;
			} );
			return layout;
		}
	}

	static List<Piece> Bake( UifFile uif, Kind kind, Func<ulong, RasterTexture> texture )
	{
		var pieces = new List<Piece>();
		var drawables = uif.Drawables( kind == Kind.LockOn );
		if ( drawables.Count == 0 ) drawables = uif.Drawables( true ); // a scope drawn in only by its animation (st03, st14)
		switch ( kind )
		{
			case Kind.Frame:
			{
				// The lens mask, its hole stretched to a circle LensUnits across
				const int side = 1024;
				var rgba = UifRaster.Frame( drawables, side, texture, out float holeX, out float holeY );
				if ( rgba is null || holeX < 0.2f || holeY < 0.2f ) break;
				float sizeX = LensUnits / holeX, sizeY = LensUnits / holeY;
				pieces.Add( new Piece { Rgba = rgba, Width = side, Height = side, Left = -sizeX / 2f, Top = -sizeY / 2f, SizeX = sizeX, SizeY = sizeY } );
				break;
			}
			case Kind.Crosshair:
				foreach ( var arm in drawables.GroupBy( d => d.Branch ) )
				{
					if ( UifRaster.Bounds( arm ) is not { } b ) continue;
					var offset = arm.Key >= 0 ? uif.PositionOf( arm.Key ) : (0f, 0f);
					pieces.Add( Picture( arm, b.L - 1f, b.T + 1f, b.R - b.L + 2f, b.T - b.B + 2f, BakePixels * 2f, texture, new Vector2( offset.Item1, -offset.Item2 ) ) );
				}
				break;
			default:
			{
				if ( UifRaster.Bounds( drawables ) is not { } b ) break;
				// Scopes: the whole reticle, at most the width a wide screen shows
				float l = MathF.Max( b.L - 1f, -100f ), r = MathF.Min( b.R + 1f, 100f ), t = MathF.Min( b.T + 1f, 50f ), bottom = MathF.Max( b.B - 1f, -50f );
				pieces.Add( Picture( drawables, l, t, r - l, t - bottom, kind == Kind.LockOn ? BakePixels * 2f : BakePixels, texture, Vector2.Zero ) );
				break;
			}
		}
		return pieces;
	}

	/// <summary>Bakes sprites inside the layout box (left, top, width, height; y up) at <paramref name="pixels"/> a unit.</summary>
	static Piece Picture( IEnumerable<UifFile.Drawable> drawables, float left, float top, float width, float height, float pixels, Func<ulong, RasterTexture> texture, Vector2 arm )
	{
		int w = Math.Clamp( (int)MathF.Ceiling( width * pixels ), 4, 4096 ), h = Math.Clamp( (int)MathF.Ceiling( height * pixels ), 4, 4096 );
		var rgba = UifRaster.Draw( drawables, w, h, left + width / 2f, top - height / 2f, pixels, texture );
		return new Piece { Rgba = rgba, Width = w, Height = h, Left = left, Top = -top, SizeX = width, SizeY = height, Arm = arm };
	}

	/// <summary>The piece's texture, made on the main thread the first time it's drawn.</summary>
	static bool Upload( Piece piece )
	{
		if ( piece.Texture is not null ) return piece.Texture.IsValid();
		if ( piece.Rgba is null ) return false;
		piece.Texture = Texture.Create( piece.Width, piece.Height ).WithName( "mgsv_hud" ).WithData( piece.Rgba ).Finish();
		piece.Rgba = null;
		return piece.Texture.IsValid();
	}
}
