using Sandbox.Rendering;
using Sandbox.UI;

//
// The Phantom Pain's own HUD while you wear an MGSV body, drawn from the game's UI layouts the Fox Engine mount
// serves as textures (mount://mgsvtpp/ui/<folder>/<layout>.vtex; below each, <8 hex>.vtex is one node by its name
// hash). Every picture is the game's, at the game's size: the mount's pictures are 15 px a layout unit, centred on
// their layout's origin, so the nodes of one layout drawn centred at the same point line up as the game lays them out.
//
// The weapon box is the game's UI_hud_eqp_body, built in its own layout units (x right, y up, from its middle) as the
// game builds it:
// - back to front: the soft glow, the dark panel (the glow shows through it as a faint light in the middle), the two
//   side brackets (they hang under groups of size 0.5 in the layout, so they are drawn at half size about the middle,
//   which puts them on the panel's edges), the weapon's own icon in the icon slot, the row of rounds, the name and
//   the count;
// - the row of rounds (UI_hud_eqp_ammo_icon, three strips of 17) hangs from node 3d9c4c05 under the panel's right-hand
//   corner: one round a round in the magazine, up to 51, the row shortening from its far end as you fire;
// - the weapon's name in the box's name place (node 4fb62aa0) in the game's font cmn-hud-art-S, and the count as the
//   game shows it, magazine/reserve on one line ("30/180") right-aligned in the count place (node beb2dc7c) in
//   cmn-hud-art-M, red when the reserve is spent. A weapon without magazines shows what it has left; a bottomless one
//   (a weapon with no ammo type) shows no reserve, or without magazines the box's unlimited sign. Above 999 a number
//   shows 999+;
// - an empty hand shows the game's no-use pose: the box faint and its no-use mark.
// The box is painted flat into a picture of its own, then shown on the screen as the game shows it: low on the right,
// turned in perspective (its right-hand side nearer). Where and how it is turned was measured from the game's own
// 1080p captures (the brackets' lines and every round agree to about 1 px with the mapping below, the panel's soft edge
// to about 2), and
// matches the game's placement file for the box (hud_lmenu/equip_weapon_num.uilb: the box tilted towards you, scaled
// 0.915). The perspective is drawn by the UI (an Image panel with a CSS matrix3d): Painter's own transform takes only
// flat ones. Switches on the component draw it flat instead, or without the picture, in case either goes wrong.
//
// The item box is the same box mirrored, low on the left, as the game places it (hud_lmenu/equip_item_num.uilb is the
// weapon box's placement with its sides changed over), there while one of the game's items is in hand, worn or working
// (MgsvItems.csx): its icon, its name, how many are left (or the unlimited sign), and under it the game's own gauge
// (UI_hud_eqp_gage) for what is left of its battery or its time. With an item in hand the weapon box shows the no-use
// pose. In a cardboard box, seen through his own eyes, the edges of the view are dark (plain bars of ours).
//
// The red damage arcs are drawn around the middle of the screen, each turned towards where a hit came from and fading.
// The game has no life gauge, so none is drawn.
//
// Sandbox's own health/ammo boxes and red damage arcs are hidden while this draws and come back when the body comes
// off. Local only: one hidden object per machine, never networked, made by the owner's character (as the death camera).
//

/// <summary>On the local machine: the game's HUD while the local player wears an MGSV body.</summary>
public sealed class MgsvPlayerHud : Component, Global.IPlayerEvents
{
	/// <summary>Show the weapon box turned in perspective as the game does (off: flat, in the same place).</summary>
	[Property] public bool BoxTilted { get; set; } = true;

	/// <summary>Paint the weapon box into a picture of its own first (off: straight onto the HUD, flat).</summary>
	[Property] public bool BoxPaintedFirst { get; set; } = true;

	// ---- The game's pictures ----

	const string Lmenu = "mount://mgsvtpp/ui/hud_lmenu/";
	const string Box = Lmenu + "UI_hud_eqp_body.vtex/";
	const string BoxPanel = Box + "717536a6.vtex";
	const string BoxGlow = Box + "a0ac3d47.vtex";
	const string BoxLeftBracket = Box + "970462e9.vtex";
	const string BoxRightBracket = Box + "ee3b32c1.vtex";
	/// <summary>The box's no-use mark (node 45b73db1), shown with an empty hand.</summary>
	const string BoxEmpty = Box + "45b73db1.vtex";
	/// <summary>The box's unlimited-ammo sign, in the count's place (hidden at rest in the layout).</summary>
	const string BoxUnlimited = Box + "46479cb6.vtex";
	/// <summary>The damage tag's picture (tinted by MgsvWeaponFacts), under the name.</summary>
	const string BoxTag = Box + "e1d2a307.vtex";
	/// <summary>The item box's gauge: its frame, and its bar (white, shown from its left-hand end up to what is left).</summary>
	const string GaugeFrame = Lmenu + "UI_hud_eqp_gage_base.vtex", GaugeBar = Lmenu + "UI_hud_eqp_gage_body.vtex";
	const string DamageArc = "mount://mgsvtpp/ui/hud_damage/UI_hud_damage_angl.vtex";

	/// <summary>The three strips of 17 rounds (UI_hud_eqp_ammo_icon), nearest the box first.</summary>
	static readonly string[] RoundStrips =
	{
		Lmenu + "UI_hud_eqp_ammo_icon.vtex/80dc166c.vtex",
		Lmenu + "UI_hud_eqp_ammo_icon.vtex/45fceb14.vtex",
		Lmenu + "UI_hud_eqp_ammo_icon.vtex/b073d684.vtex",
	};

	/// <summary>How far each strip's sprite reaches (layout units from the row's origin at its right-hand end).</summary>
	static readonly float[] StripLeft = { -12.5f, -24.4f, -36.3f };
	static readonly float[] StripRight = { 0.3f, -11.6f, -23.5f };

	// ---- The box's measures, in its layout's units (x right, y up, from its middle), from the game's layouts ----

	const float UnitsHigh = 72f;
	const float PicturePixelsPerUnit = 15f;

	/// <summary>The brackets' groups (88cbbf60, 6f1ac76e) are of size 0.5: their pictures are drawn at half size about the middle.</summary>
	const float BracketScale = 0.5f;
	/// <summary>
	/// Where the weapon's icon goes, at a weapon picture's 2:1: as large and where the game draws it (measured from its
	/// captures: the AM MRS-4's icon, whose gun fills 77 % of its picture's width, is 8.3 units across with its middle at
	/// x 0.9, y 0.2), smaller than the layout's square icon slot (701cd223, 14.2 across), a placeholder it fills.
	/// </summary>
	const float IconX = 0.9f, IconY = 0.2f, IconHalfWidth = 5.35f, IconHalfHeight = 2.675f;
	/// <summary>The row of rounds hangs from node 3d9c4c05: its right-hand end (the strips' origin).</summary>
	const float RoundsX = 7.4f, RoundsY = -3.3f;
	/// <summary>Rounds lie 0.7 units apart, so the gap after the n-th from the row's end is at -0.7 n; 17 a strip.</summary>
	const float RoundPitch = 0.7f;
	const int RoundsPerStrip = 17, MostRounds = 51;
	/// <summary>The no-use pose (animation UI_hud_eqp_nouse_on): the box at this, its no-use mark at full.</summary>
	const float UnarmedAlpha = 0.3f;

	// ---- The text, in the game's HUD fonts ----

	/// <summary>The name's font and place (node 4fb62aa0: left-aligned from x -7.2, its line centred between y 1.8 and 3.2), kept clear of the box's right-hand side.</summary>
	const string NameFont = "cmn-hud-art-S";
	const float NameLeft = -7.2f, NameTop = 3.2f, NameBottom = 1.8f, NameEnd = 6.9f;
	/// <summary>The count's font and place (node beb2dc7c): right-aligned against x 6.923, between y -1.53 and -3.13.</summary>
	const string CountFont = "cmn-hud-art-M";
	/// <summary>
	/// The two fonts' sizes (720-line pixels), and the letter spacing their palette gives (textSpace, -3), against their
	/// glyph table's own size (34). The game adds the spacing at the font's size; the mount's advance scales it with the
	/// glyphs (a step 1.4 px too wide in cmn-hud-art-M, text about 15 % too long against the game's captures), so the
	/// step is made good here: advance + spacing (1 - size / 34).
	/// </summary>
	const float NameFontSize = 15f, CountFontSize = 18f, FontSpacing = -3f, FontTableSize = 34f;
	const float CountRight = 6.923f, CountTop = -1.53f, CountBottom = -3.13f;
	/// <summary>The text's colour in the layout (white at 0.9), and the count's when the reserve is spent (the layout's red, node b388bde1).</summary>
	const float TextAlpha = 0.9f;
	const float SpentRed = 1f, SpentGreen = 0.421f, SpentBlue = 0.369f;
	/// <summary>Font sizes are in pixels on a 720-line screen: 10 of them to a layout unit.</summary>
	const float FontPixelsPerUnit = 10f;
	/// <summary>
	/// A number above this shows as this and a plus (as Sandbox's own HUD caps it). A reserve of int.MaxValue
	/// (2147483647; Breen takes no host constants) is the engine's bottomless reserve (a weapon with no ammo type).
	/// </summary>
	const int MostShown = 999;
	const int Bottomless = 2147483647;

	// ---- Where the game shows the box ----

	/// <summary>
	/// The box's picture: the part of its layout it covers (the row of rounds reaches x -28.9, the brackets 8.1, the
	/// panel's soft edge y 4.8, the rounds -4.9), with a margin.
	/// </summary>
	const float GroupLeft = -29.5f, GroupRight = 9.5f, GroupBottom = -5.5f, GroupTop = 5.2f;
	/// <summary>
	/// Where a point (x, y) of the box's layout lands on a 1920x1080 screen, in pixels: u = (H00 x + H01 y + H02) / w,
	/// v = (H10 x + H11 y + H12) / w, w = H20 x + H21 y + 1. Fitted to the game's own captures: the brackets' corners and
	/// all 51 rounds of a full row agree to 1.1 px or better. Other screens scale it with their height, the box kept its
	/// (scaled) distance from the screen's right-hand edge, however wide the screen.
	/// </summary>
	const float H00 = 6.716248f, H01 = 5.661039f, H02 = 1647.264f;
	const float H10 = -3.622003f, H11 = -13.811577f, H12 = 899.1893f;
	const float H20 = -0.004773382f, H21 = 0.002194055f;
	const float ReferenceWidth = 1920f, ReferenceHeight = 1080f;
	/// <summary>
	/// The item box: its picture's sides (no row of rounds), and its gauge, hung from node edd00c21 under the box, whose
	/// bar's two halves reach this far each way.
	/// </summary>
	const float ItemLeft = -9.5f, ItemRight = 9.5f;
	const float GaugeY = -3.8f, GaugeReach = 7.4f;
	/// <summary>The dark edges of the view in a cardboard box: how much of it from above, below and each side, and how dark.</summary>
	const float InBoxTop = 0.16f, InBoxBottom = 0.2f, InBoxSide = 0.05f, InBoxDark = 0.92f;
	const int InBoxSteps = 4;

	// ---- Our choices of timing ----

	const float ArcLifetime = 2.5f;
	const int MostArcs = 8;
	const float ArcNearest = 16f;

	/// <summary>Makes this machine's HUD if there isn't one yet.</summary>
	public static void Ensure( Scene scene )
	{
		foreach ( var existing in scene.GetAllComponents<MgsvPlayerHud>() )
			if ( existing.IsValid() ) return;
		var go = scene.CreateObject( true );
		go.Name = "MGSV HUD";
		go.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		go.NetworkMode = NetworkMode.Never;
		go.AddComponent<MgsvPlayerHud>();
	}

	// The game's pictures, loaded in the background the first time the body is on
	readonly Dictionary<string, Texture> pictures = new Dictionary<string, Texture>();
	readonly HashSet<string> asked = new HashSet<string>();

	// The two fonts: where each glyph's picture is and how it's laid out, asked of the mount as they're needed
	readonly MgsvPlayerHudFont nameFont = new MgsvPlayerHudFont( NameFont, FontSpacing * ( 1f - NameFontSize / FontTableSize ) );
	readonly MgsvPlayerHudFont countFont = new MgsvPlayerHudFont( CountFont, FontSpacing * ( 1f - CountFontSize / FontTableSize ) );
	readonly MgsvPlayerHudFont tagFont = new MgsvPlayerHudFont( MgsvWeaponFacts.TagFont, FontSpacing * ( 1f - CountFontSize / FontTableSize ) );

	// Sandbox's own pieces we hide while ours draw
	VitalsSection vitals;
	PlayerDamageIndicators indicators;
	Texture sandboxArc;

	// Where hits came from (world), and when
	readonly List<Vector3> hitFrom = new List<Vector3>();
	readonly List<RealTimeSince> hitAge = new List<RealTimeSince>();

	// This frame's pictures, worked out first and drawn in one go (a painter can't be handed to a method). The box's
	// are in its picture's pixels, the arcs' in the screen's
	readonly List<MgsvPlayerHudSprite> sprites = new List<MgsvPlayerHudSprite>();
	int spriteCount;

	// The two boxes, and the one whose pictures are being laid out
	readonly MgsvPlayerHudBox weaponBox = new MgsvPlayerHudBox( "mgsv_hud_box", GroupLeft, GroupRight, H00, H01, H02, H10, H11, H12, H20, H21, 1f );
	// Mirrored: the weapon box's point (-x, y), its u measured from the screen's other side
	readonly MgsvPlayerHudBox itemBox = new MgsvPlayerHudBox( "mgsv_hud_item_box", ItemLeft, ItemRight,
		H00 - ReferenceWidth * H20, ReferenceWidth * H21 - H01, ReferenceWidth - H02, H10 * -1f, H11, H12, H20 * -1f, H21, -1f );
	MgsvPlayerHudBox box;

	// The frame's measures: pixels a layout unit, picture pixels to screen pixels, and the 1080p mapping's scale and
	// offset on this screen
	float unit;
	float scale;
	float fit;
	Vector2 middle;
	float shiftX;

	protected override void OnPreRender()
	{
		var player = Player.FindLocalPlayer();
		bool on = player.IsValid() && BodyOn();
		KeepSandboxHud( player, on );
		var camera = on ? Scene.Camera : null;
		if ( camera == null || ( SpawnMenuHost.IsOpen && !( SpawnMenuHost.GetActiveMode() is ContextMenuHost ) ) )
		{
			ShowBent( weaponBox, false );
			ShowBent( itemBox, false );
			return;
		}

		var area = new Rect( Vector2.Zero, camera.ScreenRect.Size );
		if ( area.Height < 1f )
		{
			ShowBent( weaponBox, false );
			ShowBent( itemBox, false );
			return;
		}
		unit = area.Height / UnitsHigh;
		scale = unit / PicturePixelsPerUnit;
		fit = area.Height / ReferenceHeight;
		middle = area.Center;
		shiftX = area.Width * 0.5f - ReferenceWidth * 0.5f * fit;

		spriteCount = 0;
		bool shown = Hud.IsVisible( HudElement.Ammo );
		var inventory = player.GetComponent<PlayerInventory>();
		var items = player.GetComponent<MgsvItems>();
		// What the item box shows: with the items' component not there (yet), an item in hand
		BaseCombatWeapon item = null;
		if ( items.IsValid() ) item = items.Shown();
		else if ( inventory.IsValid() && MgsvItemFacts.Of( inventory.ActiveWeapon ).What != MgsvItemFacts.NoItem ) item = inventory.ActiveWeapon;
		box = weaponBox;
		box.First = spriteCount;
		box.On = shown && AddWeaponBox( inventory );
		box.Last = spriteCount;
		box = itemBox;
		box.First = spriteCount;
		box.On = shown && item != null && item.IsValid() && AddItemBox( item, items.IsValid() ? items.Left( item ) : -1f );
		box.Last = spriteCount;
		int boxSprites = spriteCount;
		if ( Hud.IsVisible( HudElement.Vitals ) ) AddDamageArcs( camera, player.EyeTransform.Position, area.Center );

		Paint( weaponBox );
		Paint( itemBox );

		using var painter = camera.BeginHud();
		painter.Stroke = Stroke.None;
		var character = MgsvCharacter.Local();
		if ( items.IsValid() && items.Boxed && character.IsValid() && character.FirstPerson )
		{
			// Looking out of a cardboard box: dark round the edges, softer inwards
			for ( int i = 0; i < InBoxSteps; i++ )
			{
				float part = 1f - 0.12f * i;
				float top = area.Height * InBoxTop * part, bottom = area.Height * InBoxBottom * part, side = area.Width * InBoxSide * part;
				float dark = i == InBoxSteps - 1 ? InBoxDark : 0.3f;
				painter.Fill = new Color( 0.03f, 0.022f, 0.015f, dark );
				painter.Rect( new Rect( 0f, 0f, area.Width, top ), 0f );
				painter.Rect( new Rect( 0f, area.Height - bottom, area.Width, bottom ), 0f );
				painter.Rect( new Rect( 0f, top, side, area.Height - top - bottom ), 0f );
				painter.Rect( new Rect( area.Width - side, top, side, area.Height - top - bottom ), 0f );
			}
			painter.Fill = Fill.None;
		}
		for ( int b = 0; b < 2; b++ )
		{
			var one = b == 0 ? weaponBox : itemBox;
			if ( !one.On ) continue;
			// Shown flat, the box's middle is where the game's is
			var at = OnScreen( one, 0f, 0f );
			var flatCorner = new Vector2( MathF.Round( at.x + one.GroupLeft * unit ), MathF.Round( at.y - GroupTop * unit ) );
			if ( BoxPaintedFirst )
			{
				if ( !BoxTilted && one.Flat != null )
					painter.Texture( one.Flat, new Rect( flatCorner, new Vector2( one.Flat.Width, one.Flat.Height ) ), Color.White, FilterMode.Bilinear );
				continue;
			}
			// Straight onto the HUD: the box's pictures from the flat picture's corner
			painter.Translate( flatCorner );
			for ( int i = one.First; i < one.Last; i++ )
			{
				var s = sprites[i];
				if ( s.Cut )
				{
					painter.Fill = Fill.Image( s.Texture, s.Tint, Length.Pixels( s.Rect.Width ), Length.Pixels( s.Rect.Height ),
						Length.Pixels( s.Rect.Left - s.Shown.Left ), Length.Pixels( s.Rect.Top - s.Shown.Top ), BackgroundRepeat.NoRepeat, FilterMode.Bilinear );
					painter.Rect( s.Shown, 0f );
					painter.Fill = Fill.None;
				}
				else painter.Texture( s.Texture, s.Rect, s.Tint, FilterMode.Bilinear );
			}
			// Breen refuses Translate( -flatCorner ) (SCR_SCOPED_ESCAPE), not a local made first
			Vector2 back = flatCorner * -1f;
			painter.Translate( back );
		}

		for ( int i = boxSprites; i < spriteCount; i++ )
		{
			var s = sprites[i];
			if ( s.Turned )
			{
				painter.Translate( s.Pivot );
				painter.Rotate( s.Turn );
			}
			painter.Texture( s.Texture, s.Rect, s.Tint, FilterMode.Bilinear );
			if ( s.Turned )
			{
				// Turned back by hand (the painter's transform can't be kept from a script)
				float turnBack = 0f - s.Turn;
				Vector2 away = s.Pivot * -1f;
				painter.Rotate( turnBack );
				painter.Translate( away );
			}
		}
	}

	/// <summary>A box painted flat into its picture, and the picture shown turned as the game shows it (or not at all).</summary>
	void Paint( MgsvPlayerHudBox one )
	{
		bool painted = one.On && BoxPaintedFirst;
		if ( painted )
		{
			// Whole pixels
			float width = MathF.Ceiling( ( one.GroupRight - one.GroupLeft ) * unit );
			float height = MathF.Ceiling( ( GroupTop - GroupBottom ) * unit );
			if ( one.Flat == null || one.Flat.Width != (int)width || one.Flat.Height != (int)height )
			{
				// A new size makes a new picture (CreateRenderTarget hands back the old one only at its size); the old is
				// let go next frame, once this frame's drawing no longer uses it
				if ( one.Retired != null ) one.Retired.Dispose();
				one.Retired = one.Flat;
				one.Flat = Texture.CreateRenderTarget( one.Name, ImageFormat.RGBA8888, new Vector2( width, height ), null );
			}
			else if ( one.Retired != null )
			{
				one.Retired.Dispose();
				one.Retired = null;
			}
			using ( var into = Painter.Begin( one.Flat ) )
			{
				into.Clear( Color.Transparent );
				into.Stroke = Stroke.None;
				for ( int i = one.First; i < one.Last; i++ )
				{
					var s = sprites[i];
					if ( s.Cut )
					{
						into.Fill = Fill.Image( s.Texture, s.Tint, Length.Pixels( s.Rect.Width ), Length.Pixels( s.Rect.Height ),
							Length.Pixels( s.Rect.Left - s.Shown.Left ), Length.Pixels( s.Rect.Top - s.Shown.Top ), BackgroundRepeat.NoRepeat, FilterMode.Bilinear );
						into.Rect( s.Shown, 0f );
						into.Fill = Fill.None;
					}
					else into.Texture( s.Texture, s.Rect, s.Tint, FilterMode.Bilinear );
				}
			}
			if ( BoxTilted ) Bend( one, width, height );
		}
		ShowBent( one, painted && BoxTilted );
	}

	protected override void OnDisabled()
	{
		ShowBent( weaponBox, false );
		ShowBent( itemBox, false );
		PutBackSandbox();
	}

	protected override void OnDestroy()
	{
		weaponBox.LetGo();
		itemBox.LetGo();
		if ( phrases != null ) phrases.Delete( true );
		phrases = null;
		PutBackSandbox();
	}

	// ---- The box ----

	/// <summary>Adds the weapon box's pictures (in its picture's pixels); false when there's no box to show.</summary>
	bool AddWeaponBox( PlayerInventory inventory )
	{
		// In a seat the weapon is put away: no box at all
		if ( inventory.IsValid() && inventory.IsSeatHolstered ) return false;
		if ( Picture( BoxPanel ) == null ) return false;
		BaseCombatWeapon weapon = null;
		if ( inventory.IsValid() ) weapon = inventory.ActiveWeapon;
		// (one of the game's items in hand is the item box's)
		bool armed = weapon.IsValid() && MgsvItemFacts.Of( weapon ).What == MgsvItemFacts.NoItem;
		AddFrame( armed ? Color.White : Color.White.WithAlpha( UnarmedAlpha ) );
		if ( !armed )
		{
			AddWhole( BoxEmpty, 0f, 0f, 1f, Color.White );
			return true;
		}

		AddIcon( weapon );
		var white = Color.White.WithAlpha( TextAlpha );
		var facts = MgsvWeaponFacts.Of( weapon.GameObject );
		AddName( weapon, facts.Name(), white );
		// The damage tag under the name (DMG, STN, ZZZ: the game's word)
		string tag = facts.DamageLabel();
		if ( !string.IsNullOrEmpty( tag ) )
		{
			AddWhole( BoxTag, 0f, 0f, MgsvWeaponFacts.TagScale, MgsvWeaponFacts.TagTint( facts.Damage ).WithAlpha( MgsvWeaponFacts.TagAlpha ) );
			float grey = MgsvWeaponFacts.TagTextGrey;
			AddCentred( tag.ToUpperInvariant(), tagFont, MgsvWeaponFacts.TagX, MgsvWeaponFacts.TagY, MgsvWeaponFacts.TagTextHigh,
				new Color( grey, grey, grey, MgsvWeaponFacts.TagTextAlpha ) );
		}

		if ( !weapon.UsesAmmo ) return true;
		if ( weapon.UsesClips )
		{
			int capacity = Math.Clamp( weapon.ClipMaxSize, 0, MostRounds );
			int left = Math.Clamp( weapon.Clip1, 0, capacity );
			AddRounds( left, Color.White );
			int reserve = weapon.Ammo1;
			var tone = white;
			if ( reserve != Bottomless && reserve <= 0 ) tone = new Color( SpentRed, SpentGreen, SpentBlue, TextAlpha );
			AddText( Count( weapon.Clip1, reserve, reserve != Bottomless ), countFont, CountRight, false, CountTop, CountBottom, 0f, tone );
		}
		else
		{
			// No magazine (grenades and the like): what's left in the count's place; never running out, the box's
			// unlimited sign there instead
			int left = weapon.Ammo1;
			if ( left == Bottomless ) AddWhole( BoxUnlimited, 0f, 0f, 1f, Color.White );
			else AddText( Count( left, 0, false ), countFont, CountRight, false, CountTop, CountBottom, 0f, white );
		}
		return true;
	}

	/// <summary>
	/// Adds the item box's pictures: the item, how many are left (red at none, the unlimited sign for one never used up),
	/// and its gauge when <paramref name="left"/> (0 to 1) of a battery or a time is to be shown (-1: none).
	/// </summary>
	bool AddItemBox( BaseCombatWeapon item, float left )
	{
		if ( Picture( BoxPanel ) == null ) return false;
		AddFrame( Color.White );
		AddIcon( item );
		var white = Color.White.WithAlpha( TextAlpha );
		AddName( item, MgsvWeaponFacts.Of( item.GameObject ).Name(), white );
		int count = MgsvItemFacts.CountOf( item );
		if ( count < 0 ) AddWhole( BoxUnlimited, 0f, 0f, 1f, Color.White );
		else
		{
			var tone = count == 0 ? new Color( SpentRed, SpentGreen, SpentBlue, TextAlpha ) : white;
			AddText( Count( count, 0, false ), countFont, CountRight, false, CountTop, CountBottom, 0f, tone );
		}
		if ( left < 0f ) return true;
		AddWhole( GaugeFrame, 0f, GaugeY, 1f, Color.White );
		// Nearly out, it is red as a spent count is
		var bar = left < 0.2f ? new Color( SpentRed, SpentGreen, SpentBlue, 1f ) : Color.White;
		AddCut( GaugeBar, 0f, GaugeY, GaugeReach * -1f, GaugeReach * ( MathF.Min( left, 1f ) * 2f - 1f ), bar );
		return true;
	}

	/// <summary>A box's glow, panel and side brackets.</summary>
	void AddFrame( Color tint )
	{
		AddWhole( BoxGlow, 0f, 0f, 1f, tint );
		AddWhole( BoxPanel, 0f, 0f, 1f, tint );
		AddWhole( BoxLeftBracket, 0f, 0f, BracketScale, tint );
		AddWhole( BoxRightBracket, 0f, 0f, BracketScale, tint );
	}

	/// <summary>The weapon's own picture, as large as fits the icon's place, its shape kept.</summary>
	void AddIcon( BaseCombatWeapon weapon )
	{
		var icon = weapon.DisplayIcon;
		if ( !Usable( icon ) ) return;
		float fitIcon = MathF.Min( IconHalfWidth * 2f * unit / icon.Width, IconHalfHeight * 2f * unit / icon.Height );
		var size = new Vector2( icon.Width * fitIcon, icon.Height * fitIcon );
		Add( icon, new Rect( InPicture( IconX, IconY ) - size * 0.5f, size ), Color.White );
	}

	/// <summary>Its name: the game's own in the player's language where the mount gives the weapon's facts, else Sandbox's.</summary>
	void AddName( BaseCombatWeapon weapon, string game, Color tint )
	{
		string name = game ?? weapon.DisplayName;
		if ( name != box.NameFrom )
		{
			box.NameFrom = name;
			box.NameShown = string.IsNullOrEmpty( name ) ? null : ( game != null ? game : Phrase( name ) ).ToUpperInvariant();
		}
		if ( box.NameShown != null ) AddText( box.NameShown, nameFont, NameLeft, true, NameTop, NameBottom, NameEnd, tint );
	}

	/// <summary>The count's text, "first/second" or "first" (made again only when it changes).</summary>
	string Count( int first, int second, bool both )
	{
		if ( box.CountShown != null && first == box.CountFirst && second == box.CountSecond && both == box.CountBoth ) return box.CountShown;
		box.CountFirst = first;
		box.CountSecond = second;
		box.CountBoth = both;
		box.CountShown = both ? Shown( first ) + "/" + Shown( second ) : Shown( first );
		return box.CountShown;
	}

	/// <summary>
	/// A name as Sandbox shows it: "#token" is a phrase in the player's language (Sandbox's own weapons are named so:
	/// "#weapon.name.physgun", "#asset.toolgun.title"), "##text" is "#text", anything else as it is. Scripts can't
	/// reach the language itself, but a UI label looks a "#token" up as its text is set, as Sandbox's own UI does, so
	/// one unshown label does it. A phrase that can't be found shows its token's last part that isn't "title" or "name".
	/// </summary>
	string Phrase( string text )
	{
		if ( text.Length < 2 || text[0] != '#' ) return text;
		if ( text[1] == '#' ) return text.Substring( 1 );
		string token = text.Substring( 1 );
		string phrase = null;
		try
		{
			if ( phrases == null ) phrases = new Label();
			phrases.Text = text;
			phrase = phrases.Text;
		}
		catch ( Exception e )
		{
			Log.Warning( "MGSV Player: couldn't look up the phrase " + token + ": " + e.Message );
		}
		if ( !string.IsNullOrEmpty( phrase ) && phrase != token && phrase != text ) return phrase;
		var parts = token.Split( '.' );
		for ( int i = parts.Length - 1; i >= 0; i-- )
			if ( parts[i].Length > 0 && parts[i] != "title" && parts[i] != "name" ) return parts[i];
		return token;
	}

	// The label that looks phrases up (never shown)
	Label phrases;

	/// <summary>A count as the box shows it: never below 0, above 999 as 999+.</summary>
	static string Shown( int value )
	{
		if ( value < 0 ) value = 0;
		if ( value > MostShown ) return MostShown.ToString() + "+";
		return value.ToString();
	}

	/// <summary>The row's first <paramref name="count"/> rounds from its right-hand end, across the three strips.</summary>
	void AddRounds( int count, Color tint )
	{
		if ( count <= 0 ) return;
		float cut = 0f - RoundPitch * count;
		for ( int i = 0; i < RoundStrips.Length; i++ )
		{
			// A strip none of whose rounds are left isn't drawn (cut at its edge, a sliver of its margin would show)
			if ( count <= RoundsPerStrip * i ) break;
			float from = MathF.Max( cut, StripLeft[i] );
			if ( from >= StripRight[i] ) break;
			AddCut( RoundStrips[i], RoundsX, RoundsY, from, StripRight[i], tint );
		}
	}

	/// <summary>
	/// Text in one of the game's fonts, laid out as the game lays text: from <paramref name="anchor"/> (layout units
	/// from the box's middle) to the right when <paramref name="fromLeft"/>, else ending there; its line centred between
	/// <paramref name="top"/> and <paramref name="bottom"/>; glyphs past <paramref name="end"/> (when from the left, and
	/// not 0) left out. Characters the font lacks are left out (a space steps as a '0'); nothing until the font is
	/// known, and a glyph whose picture hasn't loaded yet leaves its place (they load one a frame, as every picture).
	/// </summary>
	/// <summary>One line of text centred on a point of the box's layout, <paramref name="high"/> units high (the font's line).</summary>
	void AddCentred( string text, MgsvPlayerHudFont font, float x, float y, float high, Color tint )
	{
		if ( !font.Ready() || font.LineHeight <= 0f ) return;
		float px = high * unit / font.LineHeight;
		var at = InPicture( x, y );
		float across = 0f;
		for ( int i = 0; i < text.Length; i++ ) across += Step( font, text[i] );
		float pen = at.x - across * px * 0.5f;
		float top = at.y - high * unit * 0.5f;
		for ( int i = 0; i < text.Length; i++ )
		{
			int code = text[i];
			var glyph = font.Glyph( code );
			if ( glyph != null )
			{
				var picture = Picture( glyph.Path );
				if ( picture != null )
				{
					var box = glyph.Box;
					Add( picture, new Rect( pen + box.x * px, top + box.y * px, box.z * px, box.w * px ), tint );
				}
			}
			pen += Step( font, code ) * px;
		}
	}

	void AddText( string text, MgsvPlayerHudFont font, float anchor, bool fromLeft, float top, float bottom, float end, Color tint )
	{
		if ( !font.Ready() ) return;
		float px = unit / FontPixelsPerUnit;
		var line = InPicture( anchor, ( top + bottom ) * 0.5f );
		float lineTop = line.y - font.LineHeight * px * 0.5f;
		float pen = line.x;
		if ( !fromLeft )
		{
			float across = 0f;
			for ( int i = 0; i < text.Length; i++ ) across += Step( font, text[i] );
			pen -= across * px;
		}
		float limit = InPicture( end, 0f ).x;
		for ( int i = 0; i < text.Length; i++ )
		{
			int code = text[i];
			var glyph = font.Glyph( code );
			float step = Step( font, code ) * px;
			if ( fromLeft && end != 0f && pen + step > limit ) break;
			if ( glyph != null )
			{
				var picture = Picture( glyph.Path );
				if ( picture != null )
				{
					var box = glyph.Box;
					Add( picture, new Rect( pen + box.x * px, lineTop + box.y * px, box.z * px, box.w * px ), tint );
				}
			}
			pen += step;
		}
	}

	/// <summary>How far a character steps the pen, in the font's pixels (a space or a character the font lacks: as a '0', a space; else 0).</summary>
	static float Step( MgsvPlayerHudFont font, int code )
	{
		var glyph = font.Glyph( code );
		if ( glyph != null ) return glyph.Advance;
		if ( code != ' ' ) return 0f;
		var zero = font.Glyph( '0' );
		return zero != null ? zero.Advance : 0f;
	}

	// ---- Showing the box ----

	/// <summary>Where a point of a box's layout (x right, y up, from its middle) lands on this screen, in pixels.</summary>
	Vector2 OnScreen( MgsvPlayerHudBox one, float x, float y )
	{
		float w = one.H20 * x + one.H21 * y + 1f;
		float u = ( one.H00 * x + one.H01 * y + one.H02 ) / w;
		float v = ( one.H10 * x + one.H11 * y + one.H12 ) / w;
		return new Vector2( middle.x + shiftX * one.Side + ( u - ReferenceWidth * 0.5f ) * fit, middle.y + ( v - ReferenceHeight * 0.5f ) * fit );
	}

	/// <summary>
	/// Shows the box's picture turned, through an Image panel whose CSS matrix3d takes the picture's pixels to the
	/// screen's: the mapping above, from the picture's corner (the panel sits there, so the matrix moves nothing at
	/// that corner and stays near 1 elsewhere). The style is set again only when it changes (a new screen size).
	/// </summary>
	void Bend( MgsvPlayerHudBox one, float width, float height )
	{
		if ( one.Bent == null )
		{
			var screen = GameObject.GetOrAddComponent<ScreenPanel>();
			screen.AutoScreenScale = false;
			screen.Scale = 1f;
			// Under Sandbox's own HUD panel (100): its menus, feed and popups draw over the box, as over the HUD painter
			screen.ZIndex = 99;
			var image = new Image();
			image.Parent = screen.GetPanel();
			image.Style.Set( "position", "absolute" );
			image.Style.Set( "pointer-events", "none" );
			one.Bent = image;
			one.BentShown = true;
		}
		var shown = (Image)one.Bent;
		if ( shown.Texture != one.Flat ) shown.Texture = one.Flat;
		// Everything below follows from the screen's size: worked out again only when that changes
		if ( width == one.BentWidth && height == one.BentHeight && unit == one.BentUnit && middle == one.BentMiddle ) return;
		one.BentWidth = width;
		one.BentHeight = height;
		one.BentUnit = unit;
		one.BentMiddle = middle;

		// The picture's pixel (px, py) is the layout's (one.GroupLeft + px / unit, GroupTop - py / unit)
		float perUnit = 1f / unit;
		float wx = one.H20 * perUnit, wy = 0f - one.H21 * perUnit, w0 = one.H20 * one.GroupLeft + one.H21 * GroupTop + 1f;
		float ux = one.H00 * perUnit, uy = 0f - one.H01 * perUnit, u0 = one.H00 * one.GroupLeft + one.H01 * GroupTop + one.H02;
		float vx = one.H10 * perUnit, vy = 0f - one.H11 * perUnit, v0 = one.H10 * one.GroupLeft + one.H11 * GroupTop + one.H12;
		var corner = OnScreen( one, one.GroupLeft, GroupTop );
		// Screen pixels from the corner, times w: fit (u - 960) + (origin - corner) w, the same for y
		float ox = middle.x + shiftX * one.Side - ReferenceWidth * 0.5f * fit - corner.x;
		float oy = middle.y - ReferenceHeight * 0.5f * fit - corner.y;
		float m00 = ( fit * ux + ox * wx ) / w0, m01 = ( fit * uy + ox * wy ) / w0, m02 = ( fit * u0 + ox * w0 ) / w0;
		float m10 = ( fit * vx + oy * wx ) / w0, m11 = ( fit * vy + oy * wy ) / w0, m12 = ( fit * v0 + oy * w0 ) / w0;
		float m20 = wx / w0, m21 = wy / w0;

		var c = System.Globalization.CultureInfo.InvariantCulture;
		string style = "left:" + corner.x.ToString( "0.###", c ) + "px;top:" + corner.y.ToString( "0.###", c ) + "px;width:"
			+ width.ToString( "0", c ) + "px;height:" + height.ToString( "0", c ) + "px;transform-origin:0px 0px;transform:matrix3d("
			+ m00.ToString( Digits, c ) + "," + m10.ToString( Digits, c ) + ",0," + m20.ToString( Digits, c ) + ","
			+ m01.ToString( Digits, c ) + "," + m11.ToString( Digits, c ) + ",0," + m21.ToString( Digits, c ) + ","
			+ "0,0,1,0,"
			+ m02.ToString( Digits, c ) + "," + m12.ToString( Digits, c ) + ",0,1)";
		shown.Style.Set( style );
	}

	// Plain decimals for the matrix (no exponent), to a billionth
	const string Digits = "0.#########";

	/// <summary>Shows or hides the panel that shows the box turned (when there is one).</summary>
	void ShowBent( MgsvPlayerHudBox one, bool show )
	{
		if ( one.Bent == null || one.BentShown == show ) return;
		one.BentShown = show;
		one.Bent.Style.Set( "display", show ? "flex" : "none" );
	}

	// ---- The hits ----

	void AddDamageArcs( CameraComponent camera, Vector3 eye, Vector2 centre )
	{
		var picture = Picture( DamageArc );
		for ( int i = hitFrom.Count - 1; i >= 0; i-- )
		{
			float age = hitAge[i];
			if ( age >= ArcLifetime )
			{
				hitFrom.RemoveAt( i );
				hitAge.RemoveAt( i );
				continue;
			}
			if ( picture == null ) continue;
			var to = ( hitFrom[i] - eye ).WithZ( 0f );
			if ( to.Length < 1f ) continue;
			// Straight ahead turns it 0 (the arc is above the middle), to the right a quarter turn clockwise
			float turn = camera.WorldRotation.Angles().yaw - MathF.Atan2( to.y, to.x ).RadianToDegree();
			float t = age / ArcLifetime;
			var size = picture.Size * scale;
			var s = Next();
			s.Texture = picture;
			s.Rect = new Rect( -size * 0.5f, size );
			s.Tint = Color.White.WithAlpha( 1f - t * t );
			s.Turn = turn;
			s.Turned = true;
			s.Pivot = centre;
		}
	}

	void Global.IPlayerEvents.OnPlayerDamage( Player player, PlayerDamageParams args )
	{
		if ( !player.IsValid() || !player.IsLocalPlayer ) return;
		// Only hits from someone or something else point an arc (as Sandbox's own arcs)
		if ( args.Origin == Vector3.Zero ) return;
		if ( !args.Instigator.IsValid() || args.Instigator.Root == player.GameObject.Root ) return;
		if ( ( args.Origin - player.EyeTransform.Position ).WithZ( 0f ).Length < ArcNearest ) return;
		if ( hitFrom.Count >= MostArcs )
		{
			hitFrom.RemoveAt( 0 );
			hitAge.RemoveAt( 0 );
		}
		hitFrom.Add( args.Origin );
		RealTimeSince now = 0;
		hitAge.Add( now );
	}

	// ---- Sandbox's own HUD ----

	/// <summary>
	/// Hides Sandbox's health and ammo boxes (its Vitals wrote them this frame in OnUpdate; the HUD paints them after
	/// every OnPreRender) and its red arcs while the body is on; puts its arcs back when it comes off. The game shows
	/// no health, so Sandbox's goes with its ammo box once ours can draw.
	/// </summary>
	void KeepSandboxHud( Player player, bool on )
	{
		if ( !on )
		{
			hitFrom.Clear();
			hitAge.Clear();
		}
		// Only what ours can stand in for: a body from a game without the HUD's pictures keeps Sandbox's boxes
		bool box = on && Picture( BoxPanel ) != null;
		bool arcs = on && Picture( DamageArc ) != null;
		if ( box )
		{
			vitals = HudLayer.FindSection<VitalsSection>( this, vitals );
			if ( vitals != null )
			{
				var data = vitals.Data;
				data.ShowVitals = false;
				data.ShowAmmo = false;
				vitals.Data = data;
			}
		}

		var current = player.IsValid() ? player.GetComponent<PlayerDamageIndicators>() : null;
		if ( current != indicators )
		{
			// A new life has its own: what we kept belonged to the last (gone with it, or to be put back now)
			PutBackSandbox();
			indicators = current;
		}
		if ( !indicators.IsValid() ) return;
		if ( arcs && indicators.RadialDamageIcon != null )
		{
			sandboxArc = indicators.RadialDamageIcon;
			indicators.RadialDamageIcon = null;
		}
		else if ( !arcs ) PutBackSandbox();
	}

	void PutBackSandbox()
	{
		if ( indicators.IsValid() && sandboxArc != null && indicators.RadialDamageIcon == null ) indicators.RadialDamageIcon = sandboxArc;
		sandboxArc = null;
	}

	/// <summary>Whether the local player wears a built MGSV body (not while it loads, or if it won't).</summary>
	bool BodyOn()
	{
		var character = MgsvCharacter.Local();
		return character.IsValid() && character.Enabled && character.Worn;
	}

	// ---- Laying pictures out ----

	/// <summary>A point of the box's layout (x right, y up, from its middle) in its picture's pixels (y down).</summary>
	Vector2 InPicture( float x, float y )
	{
		return new Vector2( ( x - box.GroupLeft ) * unit, ( GroupTop - y ) * unit );
	}

	/// <summary>A layout picture centred on a point of the box's layout, at its size times <paramref name="times"/> (in the box's picture).</summary>
	void AddWhole( string path, float x, float y, float times, Color tint )
	{
		var picture = Picture( path );
		if ( picture == null ) return;
		var size = picture.Size * ( scale * times );
		Add( picture, new Rect( InPicture( x, y ) - size * 0.5f, size ), tint );
	}

	/// <summary>A layout picture centred on a point of the box's layout, shown only between two x (layout units from that point), its full height.</summary>
	void AddCut( string path, float x, float y, float fromX, float toX, Color tint )
	{
		var picture = Picture( path );
		if ( picture == null || toX <= fromX ) return;
		var origin = InPicture( x, y );
		var size = picture.Size * scale;
		var rect = new Rect( origin - size * 0.5f, size );
		float left = MathF.Max( origin.x + fromX * unit, rect.Left );
		float right = MathF.Min( origin.x + toX * unit, rect.Right );
		if ( right - left < 0.5f ) return;
		var s = Next();
		s.Texture = picture;
		s.Rect = rect;
		s.Cut = true;
		s.Shown = new Rect( left, rect.Top, right - left, rect.Height );
		s.Tint = tint;
	}

	void Add( Texture texture, Rect rect, Color tint )
	{
		var s = Next();
		s.Texture = texture;
		s.Rect = rect;
		s.Tint = tint;
	}

	MgsvPlayerHudSprite Next()
	{
		if ( spriteCount == sprites.Count ) sprites.Add( new MgsvPlayerHudSprite() );
		var s = sprites[spriteCount];
		spriteCount++;
		s.Cut = false;
		s.Turned = false;
		s.Turn = 0f;
		return s;
	}

	// ---- Loading ----

	/// <summary>A picture of the game's once it has loaded (asked for in the background the first time), else null.</summary>
	Texture Picture( string path )
	{
		Texture picture;
		if ( pictures.TryGetValue( path, out picture ) ) return Usable( picture ) ? picture : null;
		if ( loadedFrame == Time.Now || !asked.Add( path ) ) return null;
		loadedFrame = Time.Now;
		picture = Texture.Load( path, false );
		pictures[path] = picture;
		if ( !Usable( picture ) ) Log.Warning( "MGSV Player: the HUD picture " + path + " didn't load (is The Phantom Pain mounted?)" );
		return Usable( picture ) ? picture : null;
	}

	float loadedFrame = -1f;

	static bool Usable( Texture picture )
	{
		return picture != null && picture.IsValid() && !picture.IsError && picture.Width > 1;
	}
}

/// <summary>
/// One of the HUD's two boxes: the part of its layout its picture covers, where the game shows it (the mapping of
/// MgsvPlayerHud's H00 to H21, and which side of the screen it keeps to: 1 right, -1 left), its picture, the panel that
/// shows it turned, and its text as last shown.
/// </summary>
public sealed class MgsvPlayerHudBox
{
	public readonly string Name;
	public readonly float GroupLeft, GroupRight;
	public readonly float H00, H01, H02, H10, H11, H12, H20, H21;
	public readonly float Side;

	// This frame: shown, and which of the HUD's pictures are its
	public bool On;
	public int First, Last;

	// The box's picture (and the one it replaced, let go a frame later), and the panel that shows it turned
	public Texture Flat;
	public Texture Retired;
	public Panel Bent;
	public bool BentShown;
	public float BentWidth, BentHeight, BentUnit;
	public Vector2 BentMiddle;

	// The text as last shown, kept while it doesn't change
	public string NameFrom, NameShown, CountShown;
	public int CountFirst, CountSecond;
	public bool CountBoth;

	public MgsvPlayerHudBox( string name, float left, float right, float h00, float h01, float h02, float h10, float h11, float h12, float h20, float h21, float side )
	{
		Name = name;
		GroupLeft = left;
		GroupRight = right;
		H00 = h00;
		H01 = h01;
		H02 = h02;
		H10 = h10;
		H11 = h11;
		H12 = h12;
		H20 = h20;
		H21 = h21;
		Side = side;
	}

	public void LetGo()
	{
		if ( Bent != null ) Bent.Delete( true );
		Bent = null;
		if ( Flat != null ) Flat.Dispose();
		Flat = null;
		if ( Retired != null ) Retired.Dispose();
		Retired = null;
	}
}

/// <summary>
/// One of the game's HUD fonts, as the mount lays it out (FoxEngine.Resource.MgsvHudFonts): its line's height and,
/// for each character asked for, its glyph (picture path, box from the pen, advance), in pixels on a 720-line screen at
/// the font's size. Asked of the mount once its fonts are there (none while The Phantom Pain isn't mounted, or still
/// mounting), one character at a time as the text needs it, then kept.
/// </summary>
public sealed class MgsvPlayerHudFont
{
	public readonly string Name;
	public float LineHeight;
	bool lineKnown;
	readonly Dictionary<int, MgsvPlayerHudGlyph> glyphs = new Dictionary<int, MgsvPlayerHudGlyph>();

	/// <summary>What each step is made good by (see the HUD's FontSpacing), in the font's pixels.</summary>
	public readonly float StepFix;

	public MgsvPlayerHudFont( string name, float stepFix )
	{
		Name = name;
		StepFix = stepFix;
	}

	/// <summary>Whether the font is there; asks the mount (in a try: see MgsvMountTypes) until it is.</summary>
	public bool Ready()
	{
		if ( lineKnown ) return true;
		if ( !MgsvMountTypes.Reachable( HudFonts ) ) return false;
		try
		{
			return AskLine();
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( HudFonts, e );
			return false;
		}
	}

	/// <summary>The font's glyph for a character, or null when it has none (or the font isn't there yet).</summary>
	public MgsvPlayerHudGlyph Glyph( int code )
	{
		MgsvPlayerHudGlyph known;
		if ( glyphs.TryGetValue( code, out known ) ) return known.Path == null ? null : known;
		if ( !Ready() || !MgsvMountTypes.Reachable( HudFonts ) ) return null;
		try
		{
			known = AskGlyph( code );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( HudFonts, e );
			return null;
		}
		// A miss while the font has gone (the game unmounted) isn't kept: asked again once it's back
		if ( known == null )
		{
			lineKnown = false;
			return null;
		}
		glyphs[code] = known;
		return known.Path == null ? null : known;
	}

	// The mount's MgsvHudFonts is named only in AskLine() and AskGlyph(), so a mount without it fails just those, and
	// the HUD draws no text
	const string HudFonts = "HUD fonts";

	bool AskLine()
	{
		float line = FoxEngine.Resource.MgsvHudFonts.LineHeight( Name );
		if ( line <= 0f ) return false;
		LineHeight = line;
		lineKnown = true;
		return true;
	}

	/// <summary>The glyph as the mount gives it; its path null when the font has no such character; null while the font isn't there.</summary>
	MgsvPlayerHudGlyph AskGlyph( int code )
	{
		var glyph = new MgsvPlayerHudGlyph();
		string path = FoxEngine.Resource.MgsvHudFonts.GlyphPath( Name, code );
		float advance = FoxEngine.Resource.MgsvHudFonts.Advance( Name, code );
		if ( path == null || advance <= 0f )
			return FoxEngine.Resource.MgsvHudFonts.LineHeight( Name ) > 0f ? glyph : null;
		glyph.Path = path;
		glyph.Box = FoxEngine.Resource.MgsvHudFonts.GlyphBox( Name, code );
		glyph.Advance = advance + StepFix;
		return glyph;
	}
}

/// <summary>One glyph of a HUD font: its picture, its box from the pen (x right, y down from the line's top, width, height) and its advance.</summary>
public sealed class MgsvPlayerHudGlyph
{
	public string Path;
	public Vector4 Box;
	public float Advance;
}

/// <summary>One picture of the HUD this frame: where, how tinted, cut to part of it, turned about a point.</summary>
public sealed class MgsvPlayerHudSprite
{
	public Texture Texture;
	public Rect Rect;
	public Color Tint;
	public bool Cut;
	public Rect Shown;
	public float Turn;
	public bool Turned;
	public Vector2 Pivot;
}
