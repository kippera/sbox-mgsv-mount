//
// The chooser that opens when you spawn "MGSV Character": the bodies the Fox Engine mount serves, as picture tiles on
// tabs (the game's own groupings: Snake's outfits, the avatar, Mother Base's staff, the main characters, plus the
// enemy forces and Ground Zeroes), with "You" first (your own look, back to normal), a search box, and the body under
// the mouse live and turning on the right. Dressed in the game's own iDroid menu pieces, which the mount serves.
//
// Laid out on a 1920 x 1080 box (15 px to the game's layout unit, as the game's 1080p menus), which the screen panel
// scales to the screen's height and the box is centred in: on 16:9 it fills the screen. Built in code because scripts
// can't use .razor files; its styles are at the bottom for the same reason. The pictures and the live preview are in
// MgsvChooserShots.csx, the tabs and groups in MgsvChooserGroups.csx.
//

using Sandbox.UI;

/// <summary>One picture tile on the chooser, as the chooser keeps it (the panel only carries numbers).</summary>
public sealed class MgsvChooserTile
{
	public MgsvChooserButton Button;
	public Panel Picture;
	public Label Waiting;
	public string Key;
	public MgsvBody Body;
	public string Name;
	public string Detail;
	public Texture Shown;
}

/// <summary>A group heading on the grid, kept to re-read its label (the game's text may come late).</summary>
public sealed class MgsvChooserHeading
{
	public Label Label;
	public int Group;
	public MgsvBody First;
}

/// <summary>
/// The character chooser. <see cref="Open"/> puts it on screen for the local player; picking a body asks the host,
/// through the spawned entity, to make them that character, and Escape or Close shuts it.
/// </summary>
public sealed class MgsvChooser : PanelComponent
{
	// What a button does is a number and an index rather than a callback: callbacks stop working after a script
	// reload, which would leave a window on screen holding the mouse.
	public const int PickBody = 0;
	public const int BackToNormal = 1;
	public const int CloseIt = 2;
	public const int PickOwnLook = 3;
	public const int PickTab = 4;
	public const int PreviousTab = 5;
	public const int NextTab = 6;
	public const int SwitchHead = 7;
	public const int GoToUniforms = 8;

	const string OwnLookTitle = "Your own look, with Snake's moves";
	const string NormalTitle = "Back to normal";
	const string OwnHeadTitle = "Your head on a uniform";
	const string SwitchTitle = "Keep my own head";

	// The layout box (px at 1080p, 15 px a layout unit) and where its parts are, as in the stylesheet below
	const float BoxWide = 1920f;
	const float BoxHigh = 1080f;
	const float TabsWide = 1710f;
	const float TabWidest = 240f;
	const float TabHigh = 45f;
	const float TabGap = 9f;
	// A tab label longer than this many letters is set smaller (another language's words may be longer)
	const int LongLabel = 18;
	const float CloseWide = 240f;
	const float NormalWide = 240f;
	const float GridTop = 195f;
	const float GridHigh = 804f;
	const float BarLeft = 1287f;
	const float BarWide = 9f;
	const float ThumbShortest = 36f;
	const float TileWide = 180f;
	const float TileHigh = 240f;
	const float PictureHigh = 180f;
	const float StageWide = 540f;
	const float StageHigh = 630f;
	const float HeadHigh = 36f;
	// The game's avatar tile (its ground, corners, tag and cursor) spans this many layout units each way from its middle
	const float TileHalf = 5f;
	// The hovered body goes on the live preview once the mouse has stayed on it this long (each new body is a load,
	// which on a host with other players on it stalls their game too: longer there)
	const float PreviewDelay = 0.2f;
	const float PreviewDelayHosting = 0.6f;
	const float LabelsEvery = 2f;

	// The spawned entity the choice goes to the host through (its object: Breen won't pass a component of another
	// script file as an argument)
	GameObject from;

	// The body this machine last picked, marked on the list until the host has put it on (or while dead)
	static readonly List<string> lastPicked = new List<string>();

	// "Keep my own head", as last switched while the game runs (empty: never, and it follows what he wears now)
	static readonly List<bool> keptHead = new List<bool>();

	Panel builtFor;
	Panel box;
	Panel tabStrip;
	Panel grid;
	Panel thumb;
	MgsvChooserArt thumbArt;
	MgsvChooserArt arrowLeft;
	MgsvChooserArt arrowRight;
	MgsvChooserButton leftButton;
	MgsvChooserButton rightButton;
	MgsvChooserStage stage;
	Label title;
	Label plate;
	Label detail;
	Label detailMore;
	Label mark;
	Label status;
	TextEntry search;
	string shownFilter;
	string thumbStyle;
	List<MgsvBody> bodies;
	bool loading;
	bool closed;
	int tab = -1;
	readonly int[] counts = new int[MgsvChooserGroups.TabCount];
	readonly List<int> shownTabs = new List<int>();
	readonly List<MgsvChooserTile> tiles = new List<MgsvChooserTile>();
	readonly List<MgsvChooserHeading> headings = new List<MgsvChooserHeading>();
	readonly List<MgsvChooserButton> buttons = new List<MgsvChooserButton>();
	string hoverKey;
	float hoverSince;
	// Whether the live preview loaded a body this frame (no picture is made in the same frame then)
	bool previewLoaded;
	float labelsAt = -100f;
	// The switch for your own head, and whether it is offered: the mount has some of the listed bodies without their heads
	MgsvChooserButton headButton;
	bool headOffered;
	// What the live preview was last asked to show, to show it again with or without your own head
	string previewKey;
	string previewName;
	string previewWhere;
	MgsvBody previewBody;
	bool previewCurrent;

	/// <summary>Opens the chooser on this machine (closing one already open), sending what is picked through the <see cref="MgsvCharacterSpawn"/> on <paramref name="spawned"/>.</summary>
	public static void Open( GameObject spawned )
	{
		var scene = spawned.Scene;
		if ( scene == null ) return;
		foreach ( var old in scene.GetAllComponents<MgsvChooser>().ToArray() ) old.Close();

		var go = scene.CreateObject( false );
		go.Name = "MGSV character chooser";
		go.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		go.NetworkMode = NetworkMode.Never;
		go.AddComponent<ScreenPanel>().ZIndex = 400;
		var chooser = go.AddComponent<MgsvChooser>();
		chooser.from = spawned;
		go.Enabled = true;
	}

	/// <summary>Shuts the chooser, and lets the host take the spawned entity away.</summary>
	public void Close()
	{
		if ( closed ) return;
		closed = true;
		var spawn = Spawn();
		if ( spawn.IsValid() ) spawn.Finished();
		GameObject.Destroy();
	}

	MgsvCharacterSpawn Spawn()
	{
		return from.IsValid() ? from.GetComponent<MgsvCharacterSpawn>() : null;
	}

	protected override void OnUpdate()
	{
		if ( Panel == null ) return;
		FitScreen();
		if ( builtFor != Panel ) Build();
		if ( Input.EscapePressed )
		{
			Input.EscapePressed = false;
			Close();
			return;
		}
		if ( search != null && search.Text != shownFilter ) Fill( true );
		if ( RealTime.Now - labelsAt > LabelsEvery || RealTime.Now < labelsAt ) Relabel();
		Hover();
		Pictures();
		ScrollBar();
	}

	/// <summary>
	/// The screen panel scales the 1080-high box to the screen's height (its own scaling); on a screen narrower than
	/// 16:9 it is scaled down a little more, so the whole 1920-wide box fits across.
	/// </summary>
	void FitScreen()
	{
		var screen = GetComponent<ScreenPanel>();
		if ( !screen.IsValid() ) return;
		var size = Screen.Size;
		float across = size.y > 1f ? size.x / size.y / ( BoxWide / BoxHigh ) : 1f;
		float scale = across < 1f ? across : 1f;
		if ( Math.Abs( screen.Scale - scale ) > 0.001f ) screen.Scale = scale;
	}

	// ---- Building ----

	void Build()
	{
		builtFor = Panel;
		MgsvChooserStyles.Apply( Panel );
		Panel.AddClass( "mgsvc-root" );
		tiles.Clear();
		headings.Clear();
		buttons.Clear();
		shownTabs.Clear();
		thumbStyle = null;
		hoverKey = null;
		// Your own Citizen's picture is made again each time (its clothes may have changed)
		MgsvChooserShots.ForgetCitizen();

		// Under everything, the clicks no button takes (the background, the gaps between tiles) come here
		var back = Panel.AddChild<MgsvChooserBack>( "mgsvc-back" );
		back.Chooser = this;
		box = back.AddChild<Panel>( "mgsvc-box" );
		// The iDroid's backdrop: its blue glow and dot grid, at the game's size, on the middle of the box
		Art( box, MgsvChooserPictures.Glow, -1f, 1f, -1f, 1f, BoxWide * 0.5f - 15f, BoxHigh * 0.5f - 15f, 30f, 30f, "" );
		Art( box, MgsvChooserPictures.Dots, -1f, 1f, -1f, 1f, BoxWide * 0.5f - 15f, BoxHigh * 0.5f - 15f, 30f, 30f, "" );

		title = box.AddChild<Label>( "mgsvc-title" );
		title.Text = MgsvChooserGroups.Title();

		search = box.AddChild<TextEntry>( "mgsvc-search" );
		search.Placeholder = "Search by name or file";

		// Back to normal is always here, whatever the tab or the search (also on the "You" tab)
		var normal = Button( box, "mgsvc-normal mgsvc-button", BackToNormal, -1, NormalTitle );
		Art( normal, MgsvChooserPictures.Tab, -2.8f, 2.8f, -1.4f, 1.4f, 0f, 0f, NormalWide, TabHigh, "" );
		Art( normal, MgsvChooserPictures.TabLit, -2.8f, 2.8f, -1.4f, 1.4f, 0f, 0f, NormalWide, TabHigh, "mgsvc-hoverart" );
		normal.Label = normal.AddChild<Label>( "mgsvc-label" );
		normal.Label.Text = NormalTitle.ToUpperInvariant();

		var close = Button( box, "mgsvc-close mgsvc-button", CloseIt, -1, "Close" );
		Art( close, MgsvChooserPictures.Tab, -2.8f, 2.8f, -1.4f, 1.4f, 0f, 0f, CloseWide, TabHigh, "" );
		Art( close, MgsvChooserPictures.TabLit, -2.8f, 2.8f, -1.4f, 1.4f, 0f, 0f, CloseWide, TabHigh, "mgsvc-hoverart" );
		close.Label = close.AddChild<Label>( "mgsvc-label" );
		close.Label.Text = "CLOSE";

		// The tab strip's page arrows (the game's, from its tab layout; a plain chevron until it shows), then the tabs
		leftButton = Button( box, "mgsvc-arrow mgsvc-arrow-left", PreviousTab, -1, "previous tab" );
		leftButton.AddChild<Label>( "mgsvc-chev" ).Text = "<";
		arrowLeft = Art( leftButton, MgsvChooserPictures.ArrowLeftDim, -6f, -3.8f, -3.53f, -0.47f, 0f, 0f, 33f, 46f, "" );
		arrowLeft.MarkParent = "artshown";
		rightButton = Button( box, "mgsvc-arrow mgsvc-arrow-right", NextTab, -1, "next tab" );
		rightButton.AddChild<Label>( "mgsvc-chev" ).Text = ">";
		arrowRight = Art( rightButton, MgsvChooserPictures.ArrowRightDim, 41.8f, 44f, -3.53f, -0.47f, 0f, 0f, 33f, 46f, "" );
		arrowRight.MarkParent = "artshown";
		tabStrip = box.AddChild<Panel>( "mgsvc-tabs" );

		grid = box.AddChild<Panel>( "mgsvc-grid" );
		// The game's scroll bar beside it: its track the grid's height, its thumb moved and sized as the grid scrolls
		// (plain bars under them until they show)
		var track = box.AddChild<Panel>( "mgsvc-track" );
		var trackArt = Art( track, MgsvChooserPictures.ScrollTrack, 0f, 0.6f, -32.8f, 0f, 0f, 0f, BarWide, GridHigh, "mgsvc-bar" );
		trackArt.MarkParent = "artshown";
		thumb = box.AddChild<Panel>( "mgsvc-thumb" );
		thumbArt = Art( thumb, MgsvChooserPictures.ScrollThumb, 0f, 0.6f, -32.8f, 0f, 0f, 0f, BarWide, GridHigh, "" );
		thumbArt.MarkParent = "artshown";

		// The live preview, framed by the avatar tile's ground and corners stretched to it, and its name plate
		var stageBox = box.AddChild<Panel>( "mgsvc-stagebox" );
		Art( stageBox, MgsvChooserPictures.TileGround, -TileHalf, TileHalf, -TileHalf, TileHalf, 0f, 0f, StageWide, StageHigh, "" );
		stage = stageBox.AddChild<MgsvChooserStage>( "mgsvc-stage" );
		Art( stageBox, MgsvChooserPictures.TileCorners, -TileHalf, TileHalf, -TileHalf, TileHalf, 0f, 0f, StageWide, StageHigh, "" );
		plate = box.AddChild<Label>( "mgsvc-plate" );
		detail = box.AddChild<Label>( "mgsvc-detail" );
		detailMore = box.AddChild<Label>( "mgsvc-detail mgsvc-detail2" );
		mark = box.AddChild<Label>( "mgsvc-mark" );

		// Your own head on whatever is picked: the game's tab, lit while it is on (left out unless the mount can take a
		// body's own head off)
		if ( keptHead.Count == 0 && MgsvCharacter.IsOwnHead( Current() ) ) keptHead.Add( true );
		headButton = Button( box, "mgsvc-keephead mgsvc-button", SwitchHead, -1, SwitchTitle );
		Art( headButton, MgsvChooserPictures.Tab, -2.8f, 2.8f, -1.4f, 1.4f, 0f, 0f, StageWide, HeadHigh, "" );
		Art( headButton, MgsvChooserPictures.TabLit, -2.8f, 2.8f, -1.4f, 1.4f, 0f, 0f, StageWide, HeadHigh, "mgsvc-hoverart" ).MarkParent = "litart";
		headButton.Label = headButton.AddChild<Label>( "mgsvc-label" );
		ShowHeadSwitch();

		status = box.AddChild<Label>( "mgsvc-status" );
		box.AddChild<Label>( "mgsvc-hint" ).Text = "Click a picture to become that character. Esc closes.";

		// Typing goes to the search box (and not to the game) from the start
		search.Focus();
		shownFilter = null;
		Worn();
		if ( bodies == null && !loading ) Load();
		else Fill( true );
	}

	/// <summary>The bodies people wear here are loaded on this machine already: their pictures need no new build.</summary>
	void Worn()
	{
		foreach ( var character in Scene.GetAllComponents<MgsvCharacter>() )
		{
			string path = MgsvCharacter.SourceOf( character.BodyPath );
			if ( !MgsvCharacter.IsBodyPath( path ) ) continue;
			// (worn with his own head it is another model, the one without a head)
			if ( MgsvCharacter.IsOwnHead( character.BodyPath ) && MgsvHeadSwitch.Has( path ) ) continue;
			MgsvChooserShots.Known( path );
		}
	}

	/// <summary>Whether this machine is the host with other players on it: a long frame here stalls everyone's game.</summary>
	static bool Hosting()
	{
		return Networking.IsActive && Networking.IsHost && Connection.All.Count > 1;
	}

	async Task Load()
	{
		loading = true;
		if ( status != null ) status.Text = "Reading the MGSV mounts...";
		var found = await MgsvBodies.ListAsync();
		bodies = found != null ? found : new List<MgsvBody>();
		loading = false;
		if ( !this.IsValid() ) return;
		MgsvChooserGroups.Learn( bodies );
		headOffered = MgsvHeadSwitch.Any( bodies );
		ShowHeadSwitch();
		shownFilter = null;
		tab = -1;
		Fill( true );
	}

	/// <summary>A clickable panel carrying what it does (its children never take the mouse).</summary>
	MgsvChooserButton Button( Panel parent, string classes, int action, int index, string what )
	{
		var button = parent.AddChild<MgsvChooserButton>( classes );
		button.Chooser = this;
		button.Action = action;
		button.Index = index;
		button.What = what;
		buttons.Add( button );
		return button;
	}

	/// <summary>One of the game's menu pieces, its layout's region (units, y up) stretched over a rect of the parent (px).</summary>
	static MgsvChooserArt Art( Panel parent, string path, float regionLeft, float regionRight, float regionBottom, float regionTop,
		float x, float y, float wide, float high, string classes )
	{
		var art = parent.AddChild<MgsvChooserArt>( "mgsvc-art " + classes );
		art.Path = path;
		art.RegionLeft = regionLeft;
		art.RegionRight = regionRight;
		art.RegionBottom = regionBottom;
		art.RegionTop = regionTop;
		art.X = x;
		art.Y = y;
		art.Wide = wide;
		art.High = high;
		return art;
	}

	// ---- Filling the tabs and the grid ----

	string Current()
	{
		var mine = MgsvCharacter.Local();
		string current = mine.IsValid() ? mine.BodyPath : null;
		if ( string.IsNullOrEmpty( current ) && lastPicked.Count > 0 ) current = lastPicked[0];
		return current;
	}

	static bool Matches( MgsvBody body, string filter )
	{
		if ( filter.Length == 0 ) return true;
		if ( body.Name != null && body.Name.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0 ) return true;
		if ( body.Stem != null && body.Stem.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0 ) return true;
		// Its group's name too ("quiet", "xof")
		string group = MgsvChooserGroups.GroupLabel( MgsvChooserGroups.GroupOf( body ), body );
		return group.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0;
	}

	static bool Says( string text, string filter )
	{
		return filter.Length == 0 || text.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) >= 0;
	}

	/// <summary>
	/// Fills the tabs and the grid for the search box's text. <paramref name="jump"/>: the text has changed (or the
	/// list is new), so when the open tab has nothing it finds, the first tab that has something opens; a tab the user
	/// picked is left open (its grid empty).
	/// </summary>
	void Fill( bool jump )
	{
		if ( grid == null ) return;
		shownFilter = search != null ? search.Text : "";
		if ( shownFilter == null ) shownFilter = "";
		string filter = shownFilter.Trim();
		string current = Current();
		string snake = MgsvBodies.OwnLookSource( bodies );

		// How many each tab has (that the search finds), and which tabs there are at all ("You" always)
		for ( int t = 0; t < counts.Length; t++ ) counts[t] = 0;
		var all = new int[MgsvChooserGroups.TabCount];
		if ( snake != null )
		{
			all[MgsvChooserGroups.You]++;
			if ( Says( OwnLookTitle, filter ) || Says( "citizen", filter ) ) counts[MgsvChooserGroups.You]++;
		}
		if ( headOffered )
		{
			all[MgsvChooserGroups.You]++;
			if ( Says( OwnHeadTitle, filter ) || Says( "citizen", filter ) ) counts[MgsvChooserGroups.You]++;
		}
		all[MgsvChooserGroups.You]++;
		if ( Says( NormalTitle, filter ) || Says( "citizen", filter ) ) counts[MgsvChooserGroups.You]++;
		if ( bodies != null )
			foreach ( var body in bodies )
			{
				int t = MgsvChooserGroups.TabOf( body );
				all[t]++;
				if ( Matches( body, filter ) ) counts[t]++;
			}
		shownTabs.Clear();
		for ( int t = 0; t < all.Length; t++ )
			if ( all[t] > 0 ) shownTabs.Add( t );

		// The tab first shown: the current body's, else Snake's outfits; while searching, one with something found
		if ( tab < 0 || !shownTabs.Contains( tab ) ) tab = FirstTab( current );
		if ( jump && filter.Length > 0 && counts[tab] == 0 )
			foreach ( int t in shownTabs )
				if ( counts[t] > 0 )
				{
					tab = t;
					break;
				}
		BuildTabs();
		BuildGrid( filter, current, snake );

		if ( bodies == null ) return;
		if ( bodies.Count == 0 )
		{
			status.Text = "No MGSV characters found. Is the Fox Engine mount installed, and The Phantom Pain or Ground Zeroes mounted?";
			return;
		}
		int found = 0;
		foreach ( var body in bodies ) if ( Matches( body, filter ) ) found++;
		status.Text = filter.Length == 0 ? bodies.Count + " characters" : found + " of " + bodies.Count + " characters"
			+ ( counts[tab] == 0 ? " found, none on this tab" : "" );
		if ( stage != null && stage.Showing() == null ) ShowFirst( current );
	}

	int FirstTab( string current )
	{
		if ( bodies != null && !string.IsNullOrEmpty( current ) )
		{
			if ( MgsvCharacter.IsOwnLook( current ) ) return MgsvChooserGroups.You;
			foreach ( var body in bodies )
				if ( string.Equals( body.Model, MgsvCharacter.SourceOf( current ), StringComparison.OrdinalIgnoreCase ) ) return MgsvChooserGroups.TabOf( body );
		}
		if ( shownTabs.Contains( MgsvChooserGroups.Uniforms ) ) return MgsvChooserGroups.Uniforms;
		foreach ( int t in shownTabs )
			if ( t != MgsvChooserGroups.You ) return t;
		return MgsvChooserGroups.You;
	}

	/// <summary>The tabs, as wide as fits them all across (240 px at most), each with the game's tab under its label.</summary>
	void BuildTabs()
	{
		for ( int i = buttons.Count - 1; i >= 0; i-- )
			if ( buttons[i].Parent == tabStrip ) buttons.RemoveAt( i );
		tabStrip.DeleteChildren( true );
		int n = shownTabs.Count;
		float wide = n > 0 ? ( TabsWide - TabGap * ( n - 1 ) ) / n : TabWidest;
		if ( wide > TabWidest ) wide = TabWidest;
		wide = (float)Math.Floor( wide );
		var c = System.Globalization.CultureInfo.InvariantCulture;
		foreach ( int t in shownTabs )
		{
			string label = MgsvChooserGroups.TabLabel( t );
			var button = Button( tabStrip, "mgsvc-tab mgsvc-button", PickTab, t, label );
			button.Style.Set( "width", wide.ToString( "0", c ) + "px" );
			button.SetClass( "chosen", t == tab );
			button.SetClass( "empty", counts[t] == 0 );
			// The game's tab, and its lit tab over it when chosen (a little lit under the mouse)
			Art( button, MgsvChooserPictures.Tab, -2.8f, 2.8f, -1.4f, 1.4f, 0f, 0f, wide, TabHigh, "" );
			// (once it shows, the chosen tab's label goes dark over it; until then a plain light tab is under it)
			var lit = Art( button, MgsvChooserPictures.TabLit, -2.8f, 2.8f, -1.4f, 1.4f, 0f, 0f, wide, TabHigh, "mgsvc-hoverart" );
			lit.MarkParent = "litart";
			button.Label = button.AddChild<Label>( "mgsvc-label" );
			button.Label.Text = label;
			button.Label.SetClass( "long", label.Length > LongLabel );
			button.AddChild<Label>( "mgsvc-count" ).Text = counts[t].ToString();
		}
		bool back = Step( -1 ) >= 0;
		bool on = Step( 1 ) >= 0;
		if ( arrowLeft != null ) arrowLeft.Show( back ? MgsvChooserPictures.ArrowLeft : MgsvChooserPictures.ArrowLeftDim );
		if ( arrowRight != null ) arrowRight.Show( on ? MgsvChooserPictures.ArrowRight : MgsvChooserPictures.ArrowRightDim );
		if ( Alive( leftButton ) ) leftButton.SetClass( "dim", !back );
		if ( Alive( rightButton ) ) rightButton.SetClass( "dim", !on );
	}

	/// <summary>The tab an arrow goes to (<paramref name="way"/> -1 or 1): the next one along, while searching the next that finds something; -1 for none.</summary>
	int Step( int way )
	{
		bool searching = shownFilter != null && shownFilter.Trim().Length > 0;
		int at = shownTabs.IndexOf( tab );
		if ( at < 0 ) return -1;
		for ( int k = at + way; k >= 0 && k < shownTabs.Count; k += way )
			if ( !searching || counts[shownTabs[k]] > 0 ) return shownTabs[k];
		return -1;
	}

	void BuildGrid( string filter, string current, string snake )
	{
		for ( int i = buttons.Count - 1; i >= 0; i-- )
			if ( buttons[i].Parent == grid ) buttons.RemoveAt( i );
		grid.DeleteChildren( true );
		tiles.Clear();
		headings.Clear();
		grid.ScrollOffset = Vector2.Zero;
		string tabLabel = MgsvChooserGroups.TabLabel( tab );

		if ( tab == MgsvChooserGroups.You )
		{
			if ( snake != null && ( Says( OwnLookTitle, filter ) || Says( "citizen", filter ) ) )
				Tile( PickOwnLook, -1, MgsvChooserShots.Citizen, null, OwnLookTitle, "Your own Citizen, in your clothes", MgsvCharacter.IsOwnLook( current ) );
			if ( headOffered && ( Says( OwnHeadTitle, filter ) || Says( "citizen", filter ) ) )
				Tile( GoToUniforms, -1, MgsvChooserShots.Citizen, null, OwnHeadTitle, "Your own head on a body you pick next", MgsvCharacter.IsOwnHead( current ) );
			if ( Says( NormalTitle, filter ) || Says( "citizen", filter ) )
				Tile( BackToNormal, -1, MgsvChooserShots.Citizen, null, NormalTitle, "Your own Sandbox self again", string.IsNullOrEmpty( current ) );
			return;
		}
		if ( bodies == null ) return;

		// This tab's bodies, by group (each group under its heading when the tab has more than one)
		var shown = new List<int>();
		for ( int i = 0; i < bodies.Count; i++ )
			if ( MgsvChooserGroups.TabOf( bodies[i] ) == tab && Matches( bodies[i], filter ) ) shown.Add( i );
		shown.Sort( ( a, b ) => MgsvChooserGroups.Compare( bodies[a], bodies[b] ) );
		bool groups = false;
		for ( int k = 1; k < shown.Count; k++ )
			if ( MgsvChooserGroups.GroupOf( bodies[shown[k]] ) != MgsvChooserGroups.GroupOf( bodies[shown[0]] ) ) groups = true;
		// The words every name of a group starts with, left off its tiles ("Mother base staff diamond dogs combat")
		var named = new Dictionary<int, List<string>>();
		foreach ( int i in shown )
		{
			int g = MgsvChooserGroups.GroupOf( bodies[i] );
			if ( !named.ContainsKey( g ) ) named[g] = new List<string>();
			named[g].Add( bodies[i].Name );
		}
		var shared = new Dictionary<int, string>();
		foreach ( var entry in named ) shared[entry.Key] = Shared( entry.Value );
		int group = -1;
		foreach ( int i in shown )
		{
			var body = bodies[i];
			int g = MgsvChooserGroups.GroupOf( body );
			string groupLabel = MgsvChooserGroups.GroupLabel( g, body );
			if ( groups && g != group )
			{
				var heading = new MgsvChooserHeading();
				heading.Label = grid.AddChild<Label>( "mgsvc-head" );
				heading.Group = g;
				heading.First = body;
				heading.Label.Text = groupLabel;
				headings.Add( heading );
			}
			group = g;
			string where = groupLabel.Length > 0 && groupLabel != tabLabel ? tabLabel + "  ·  " + groupLabel : tabLabel;
			bool isCurrent = !MgsvCharacter.IsOwnLook( current ) && string.Equals( body.Model, MgsvCharacter.SourceOf( current ), StringComparison.OrdinalIgnoreCase );
			var tile = Tile( PickBody, i, body.Model, body, body.Name, where, isCurrent );
			tile.Button.SetClass( "nohead", KeepsHead() && !MgsvHeadSwitch.Has( body.Model ) );
			tile.Button.Label.Text = Short( body.Name, shared[g] );
		}
	}

	/// <summary>
	/// The words all these names start with, when there are two of them at least and every name has more; else "". The
	/// tiles then show what tells them apart, the full name being on the preview's name plate and the tooltip.
	/// </summary>
	static string Shared( List<string> names )
	{
		if ( names.Count < 2 || string.IsNullOrEmpty( names[0] ) ) return "";
		var first = names[0].Split( ' ' );
		int words = first.Length;
		foreach ( var name in names )
		{
			var these = ( name == null ? "" : name ).Split( ' ' );
			int same = 0;
			while ( same < words && same < these.Length && string.Equals( these[same], first[same], StringComparison.OrdinalIgnoreCase ) ) same++;
			words = same;
			// Every name has to keep a word of its own
			if ( these.Length <= words ) words = these.Length - 1;
		}
		if ( words < 2 ) return "";
		return string.Join( " ", first, 0, words );
	}

	/// <summary>A name without the words its group shares, its first letter a capital.</summary>
	static string Short( string name, string shared )
	{
		if ( string.IsNullOrEmpty( name ) || string.IsNullOrEmpty( shared ) || name.Length <= shared.Length ) return name;
		string rest = name.Substring( shared.Length ).Trim();
		if ( rest.Length == 0 ) return name;
		return char.ToUpperInvariant( rest[0] ) + rest.Substring( 1 );
	}

	/// <summary>
	/// A picture tile: the game's avatar tile (its dark ground over the whole tile, its picture corners over the
	/// picture, its corner tag on the current body, its cursor's glow and frame lit under the mouse), the picture, and
	/// the name and file under it.
	/// </summary>
	MgsvChooserTile Tile( int action, int index, string key, MgsvBody body, string name, string where, bool current )
	{
		var button = Button( grid, "mgsvc-tile", action, index, name );
		button.SetClass( "current", current );
		button.Tooltip = body != null ? name + "\n" + body.Stem : name;
		Art( button, MgsvChooserPictures.TileGround, -TileHalf, TileHalf, -TileHalf, TileHalf, 0f, 0f, TileWide, TileHigh, "" );
		var picture = button.AddChild<Panel>( "mgsvc-picture" );
		var waiting = button.AddChild<Label>( "mgsvc-waiting" );
		waiting.Text = "Point here to see this one";
		Art( button, MgsvChooserPictures.TileCorners, -TileHalf, TileHalf, -TileHalf, TileHalf, 0f, 0f, TileWide, PictureHigh, "" );
		if ( current ) Art( button, MgsvChooserPictures.TileTag, -TileHalf, TileHalf, -TileHalf, TileHalf, 0f, 0f, TileWide, PictureHigh, "" );
		button.Label = button.AddChild<Label>( "mgsvc-name" );
		button.Label.Text = name;
		button.AddChild<Label>( "mgsvc-stem" ).Text = body != null ? body.Stem : "";
		Art( button, MgsvChooserPictures.CursorGlow, -TileHalf, TileHalf, -TileHalf, TileHalf, 0f, 0f, TileWide, TileHigh, "mgsvc-cursor" );
		Art( button, MgsvChooserPictures.CursorFrame, -TileHalf, TileHalf, -TileHalf, TileHalf, 0f, 0f, TileWide, TileHigh, "mgsvc-cursor" );

		var tile = new MgsvChooserTile();
		tile.Button = button;
		tile.Picture = picture;
		tile.Waiting = waiting;
		tile.Key = key;
		tile.Body = body;
		tile.Name = name;
		tile.Detail = where;
		tiles.Add( tile );
		return tile;
	}

	/// <summary>Re-reads the game's words (the mount may give them a moment after the chooser opens).</summary>
	void Relabel()
	{
		labelsAt = RealTime.Now;
		if ( title != null ) title.Text = MgsvChooserGroups.Title();
		foreach ( var heading in headings )
		{
			string text = MgsvChooserGroups.GroupLabel( heading.Group, heading.First );
			if ( heading.Label.Text != text ) heading.Label.Text = text;
		}
		foreach ( var button in buttons )
		{
			if ( button.Action != PickTab || button.Label == null ) continue;
			string text = MgsvChooserGroups.TabLabel( button.Index );
			if ( text == button.What ) continue;
			button.What = text;
			button.Label.Text = text;
			button.Label.SetClass( "long", text.Length > LongLabel );
		}
	}

	// ---- Every frame: what's under the mouse, the pictures, the scroll bar ----

	/// <summary>
	/// Lights the button the engine says the mouse is on (so what a click would pick is plain to see), and puts the
	/// body under it on the live preview once the mouse has stayed there a moment.
	/// </summary>
	void Hover()
	{
		foreach ( var button in buttons )
			if ( Alive( button ) ) button.SetClass( "lit", button.HasHovered );
		MgsvChooserTile under = null;
		foreach ( var tile in tiles )
			if ( Alive( tile.Button ) && tile.Button.HasHovered ) under = tile;
		if ( under == null ) return;
		if ( under.Key != hoverKey )
		{
			hoverKey = under.Key;
			hoverSince = RealTime.Now;
		}
		if ( stage == null || RealTime.Now - hoverSince < ( Hosting() ? PreviewDelayHosting : PreviewDelay ) ) return;
		string key = StageKey( under.Key, under.Body );
		if ( stage.Showing() != key || plate.Text != under.Name )
		{
			previewLoaded = stage.Showing() != key;
			Preview( under.Key, under.Name, under.Detail, under.Body, under.Button.HasClass( "current" ) );
		}
	}

	/// <summary>Whether a panel is there and not deleted.</summary>
	static bool Alive( Panel panel )
	{
		return panel != null && panel.IsValid;
	}

	/// <summary>Puts a body on the live preview, with its name plate.</summary>
	void Preview( string key, string name, string where, MgsvBody body, bool current )
	{
		previewKey = key;
		previewName = name;
		previewWhere = where;
		previewBody = body;
		previewCurrent = current;
		stage.Show( StageKey( key, body ) );
		plate.Text = name != null ? name : "";
		detail.Text = where != null ? where : "";
		string game = body == null ? "" : body.Mount == MgsvBodies.Mounts[0] ? "The Phantom Pain" : "Ground Zeroes";
		detailMore.Text = body != null ? body.Stem + "  ·  " + game : "";
		bool wants = body != null && KeepsHead();
		var mine = MgsvCitizenCopy.Local();
		if ( wants && !MgsvHeadSwitch.Has( body.Model ) ) mark.Text = "THIS ONE KEEPS ITS OWN HEAD: YOURS WON'T FIT IT";
		else if ( wants && mine.IsValid() && !MgsvCitizenCopy.CanGive( mine ) ) mark.Text = "THIS ONE KEEPS ITS OWN HEAD: YOUR AVATAR'S DOESN'T COME OFF";
		else mark.Text = current ? "YOU ARE THIS CHARACTER NOW" : "";
	}

	// ---- Your own head ----

	/// <summary>Whether what is picked gets your own head: switched on, and offered (<see cref="headOffered"/>).</summary>
	bool KeepsHead()
	{
		return headOffered && keptHead.Count > 0 && keptHead[0];
	}

	/// <summary>What is chosen for a body: with your own head while that is on, where the mount has the body without its own.</summary>
	string ChoiceOf( string model )
	{
		return KeepsHead() && MgsvHeadSwitch.Has( model ) ? MgsvCharacter.HeadPrefix + model : model;
	}

	/// <summary>What the live preview shows for a tile: the body as it would be picked (your own Citizen as it is).</summary>
	string StageKey( string key, MgsvBody body )
	{
		return body != null ? ChoiceOf( body.Model ) : key;
	}

	/// <summary>The switch as it is now: on or off, or not there.</summary>
	void ShowHeadSwitch()
	{
		if ( !Alive( headButton ) ) return;
		bool on = KeepsHead();
		headButton.SetClass( "shown", headOffered );
		headButton.SetClass( "chosen", on );
		headButton.Label.Text = SwitchTitle.ToUpperInvariant() + ( on ? ":  ON" : ":  OFF" );
	}

	/// <summary>Switches your own head on or off: dims the open tab's tiles that can't take it, and shows the body on the preview so.</summary>
	void KeepHead( bool on )
	{
		keptHead.Clear();
		keptHead.Add( on );
		ShowHeadSwitch();
		foreach ( var tile in tiles )
			if ( Alive( tile.Button ) && tile.Body != null ) tile.Button.SetClass( "nohead", KeepsHead() && !MgsvHeadSwitch.Has( tile.Body.Model ) );
		if ( previewBody == null || stage == null ) return;
		previewLoaded = true;
		Preview( previewKey, previewName, previewWhere, previewBody, previewCurrent );
	}

	/// <summary>On opening: the body you are now on the preview (it is loaded already), else your own Citizen.</summary>
	void ShowFirst( string current )
	{
		if ( !string.IsNullOrEmpty( current ) && !MgsvCharacter.IsOwnLook( current ) && bodies != null )
			foreach ( var body in bodies )
				if ( string.Equals( body.Model, MgsvCharacter.SourceOf( current ), StringComparison.OrdinalIgnoreCase ) )
				{
					int g = MgsvChooserGroups.GroupOf( body );
					string where = MgsvChooserGroups.TabLabel( MgsvChooserGroups.TabOf( body ) ) + "  ·  " + MgsvChooserGroups.GroupLabel( g, body );
					Preview( body.Model, body.Name, where, body, true );
					return;
				}
		bool own = MgsvCharacter.IsOwnLook( current );
		Preview( MgsvChooserShots.Citizen, own ? OwnLookTitle : NormalTitle, MgsvChooserGroups.TabLabel( MgsvChooserGroups.You ), null,
			own || string.IsNullOrEmpty( current ) );
	}

	/// <summary>
	/// The tiles on screen (and a little beyond) get their pictures: the game's own where the mount gives one, else the
	/// body's render (made one at a time, the one under the mouse first).
	/// </summary>
	void Pictures()
	{
		if ( grid == null ) return;
		// Bodies not loaded yet are built for pictures only when it stalls nobody else's game, and not while the mouse moves
		bool hosting = Hosting();
		bool newLoads = !hosting && Mouse.Delta.Length < 0.5f;
		var view = grid.Box.Rect;
		if ( view.Width >= 1f && view.Height >= 1f )
		{
			float reach = view.Height * 0.15f;
			foreach ( var tile in tiles )
			{
				if ( !Alive( tile.Button ) ) continue;
				var rect = tile.Button.Box.Rect;
				if ( rect.Bottom < view.Top - reach || rect.Top > view.Bottom + reach ) continue;
				Texture picture = null;
				string game = tile.Body != null ? MgsvChooserShots.GamePicture( tile.Body ) : null;
				if ( game != null ) picture = MgsvChooserPictures.Get( game );
				if ( picture == null ) picture = MgsvChooserShots.Get( tile.Key );
				// No picture coming without the mouse on it: say so (the live preview loads it, then its picture is made)
				// (not while the preview shows it with your own head: that is another model, and its picture still wouldn't come)
				if ( Alive( tile.Waiting ) ) tile.Waiting.SetClass( "shown", picture == null && tile.Shown == null && !MgsvChooserShots.Coming( tile.Key, !hosting ) && StageKey( tile.Key, tile.Body ) == tile.Key );
				if ( picture == null || picture == tile.Shown ) continue;
				tile.Shown = picture;
				tile.Picture.Style.SetBackgroundImage( picture );
			}
		}
		if ( hoverKey != null ) MgsvChooserShots.First( hoverKey );
		MgsvChooserShots.Pump( !previewLoaded, newLoads );
		previewLoaded = false;
	}

	/// <summary>The scroll bar's thumb: as long as the share of the grid in view, as far down as the grid is scrolled.</summary>
	void ScrollBar()
	{
		if ( grid == null || thumb == null ) return;
		float view = grid.Box.Rect.Height;
		float range = grid.ScrollSize.y;
		string style;
		if ( view < 1f || range < 1f ) style = "display:none;";
		else
		{
			float high = GridHigh * view / ( view + range );
			if ( high < ThumbShortest ) high = ThumbShortest;
			high = (float)Math.Round( high );
			float down = grid.ScrollOffset.y / range;
			if ( down < 0f ) down = 0f;
			if ( down > 1f ) down = 1f;
			float top = GridTop + ( GridHigh - high ) * down;
			var c = System.Globalization.CultureInfo.InvariantCulture;
			style = "display:flex;top:" + top.ToString( "0", c ) + "px;height:" + high.ToString( "0", c ) + "px;";
			if ( thumbArt != null && thumbArt.High != high ) thumbArt.Fit( 0f, 0f, BarWide, high );
		}
		if ( style == thumbStyle ) return;
		thumbStyle = style;
		thumb.Style.Set( style );
	}

	// ---- Clicks ----

	/// <summary>
	/// Gives the search box the focus again: a click on anything but a text box (a tab, an arrow, the background)
	/// takes it away, and typing should go on going to the search box, not to the game.
	/// </summary>
	public void Refocus()
	{
		if ( !closed && search != null && search.IsValid ) search.Focus();
	}

	public void Clicked( int action, int index )
	{
		if ( action == CloseIt )
		{
			Close();
			return;
		}
		if ( action == PickTab || action == PreviousTab || action == NextTab )
		{
			int to = action == PickTab ? index : Step( action == NextTab ? 1 : -1 );
			Refocus();
			// The tab open already, or no tab that way: nothing changes (the grid keeps its place)
			if ( to < 0 || to == tab || !shownTabs.Contains( to ) ) return;
			tab = to;
			Fill( false );
			return;
		}
		if ( action == SwitchHead )
		{
			KeepHead( !KeepsHead() );
			return;
		}
		if ( action == GoToUniforms )
		{
			// Switched on, and on to the staff's uniforms (Snake's outfits without them, else the first bodies there are: only
			// Ground Zeroes mounted has neither tab), the search cleared
			KeepHead( true );
			if ( search != null ) search.Text = "";
			tab = shownTabs.Contains( MgsvChooserGroups.Staff ) ? MgsvChooserGroups.Staff : MgsvChooserGroups.Uniforms;
			if ( !shownTabs.Contains( tab ) )
				foreach ( int t in shownTabs )
					if ( t != MgsvChooserGroups.You )
					{
						tab = t;
						break;
					}
			Fill( false );
			Refocus();
			return;
		}
		var spawn = Spawn();
		if ( !spawn.IsValid() )
		{
			if ( status != null ) status.Text = "This chooser has expired: spawn MGSV Character again.";
			return;
		}
		if ( action == PickOwnLook )
		{
			// The best Snake this machine has; a machine that can't load it moves the Citizen with its own best
			string snake = MgsvBodies.OwnLookSource( bodies );
			if ( snake == null ) return;
			string choice = MgsvCharacter.OwnLookPrefix + snake;
			spawn.RequestBecome( choice );
			lastPicked.Clear();
			lastPicked.Add( choice );
			Close();
		}
		else if ( action == PickBody )
		{
			if ( bodies == null || index < 0 || index >= bodies.Count ) return;
			// While dead it is kept for the respawn
			string choice = ChoiceOf( bodies[index].Model );
			spawn.RequestBecome( choice );
			lastPicked.Clear();
			lastPicked.Add( choice );
			Close();
		}
		else if ( action == BackToNormal )
		{
			spawn.RequestNormal();
			lastPicked.Clear();
			Close();
		}
	}
}

/// <summary>
/// Something to click on the chooser (a tile, a tab, an arrow, Close), carrying what it does as numbers. Its own box
/// is all that takes the mouse: everything in it is drawn with pointer-events off.
/// </summary>
public sealed class MgsvChooserButton : Panel
{
	public MgsvChooser Chooser;
	public int Action;
	public int Index = -1;
	public string What;
	public Label Label;

	protected override void OnClick( MousePanelEvent e )
	{
		e.StopPropagation();
		// Finding why a click picked the entry next to the one clicked (unproven: the editor's game view's mouse
		// offset?): where the engine thought this button and the mouse were. Drop once the cause is known
		Log.Info( "MGSV chooser click: \"" + What + "\" box " + Box.Rect + ", mouse " + Mouse.Position + ", local " + e.LocalPosition + ", screen " + Screen.Size );
		if ( !Chooser.IsValid() ) return;
		Chooser.Clicked( Action, Index );
		Chooser.Refocus();
	}
}

/// <summary>The chooser's background: a click that no button took (it lands here) gives the search box its focus back.</summary>
public sealed class MgsvChooserBack : Panel
{
	public MgsvChooser Chooser;

	protected override void OnClick( MousePanelEvent e )
	{
		if ( Chooser.IsValid() ) Chooser.Refocus();
	}
}

/// <summary>
/// One of the game's menu pictures on the chooser. The mount draws a layout's piece centred on the layout's origin,
/// <see cref="MgsvChooserPictures.PixelsPerUnit"/> pixels a unit; this places it so that the layout's region (units
/// from its origin, y up) covers a rect of the parent (px), stretched to fit. Every piece of one layout is given the
/// same region, so they keep their places on each other. Never takes the mouse; shows nothing until the picture loads
/// (or at all, without The Phantom Pain mounted: the chooser's plain styles are under it, and the parent gets
/// <see cref="MarkParent"/> once it shows, for the plain look to step aside).
/// </summary>
public sealed class MgsvChooserArt : Panel
{
	public string Path;
	public float RegionLeft = -1f;
	public float RegionRight = 1f;
	public float RegionBottom = -1f;
	public float RegionTop = 1f;
	public float X;
	public float Y;
	public float Wide;
	public float High;
	/// <summary>A class put on the parent once the picture shows (its plain look under the art then steps aside).</summary>
	public string MarkParent;
	string shown;

	/// <summary>Shows another of the game's pictures in the same place.</summary>
	public void Show( string path )
	{
		if ( path == Path ) return;
		Path = path;
		shown = null;
	}

	/// <summary>Moves it to another rect of the parent (px).</summary>
	public void Fit( float x, float y, float wide, float high )
	{
		X = x;
		Y = y;
		Wide = wide;
		High = high;
		shown = null;
	}

	public override void Tick()
	{
		base.Tick();
		if ( string.IsNullOrEmpty( Path ) || shown == Path ) return;
		var picture = MgsvChooserPictures.Get( Path );
		if ( picture == null ) return;
		shown = Path;
		var c = System.Globalization.CultureInfo.InvariantCulture;
		float sx = Wide / ( RegionRight - RegionLeft );
		float sy = High / ( RegionTop - RegionBottom );
		// The layout's origin in the parent, and the picture (centred on it) at that scale
		float ox = X - RegionLeft * sx;
		float oy = Y + RegionTop * sy;
		float w = picture.Width / MgsvChooserPictures.PixelsPerUnit * sx;
		float h = picture.Height / MgsvChooserPictures.PixelsPerUnit * sy;
		this.Style.Set( "left:" + ( ox - w * 0.5f ).ToString( "0.##", c ) + "px;top:" + ( oy - h * 0.5f ).ToString( "0.##", c )
			+ "px;width:" + w.ToString( "0.##", c ) + "px;height:" + h.ToString( "0.##", c ) + "px;" );
		this.Style.SetBackgroundImage( picture );
		if ( !string.IsNullOrEmpty( MarkParent ) && Parent != null ) Parent.AddClass( MarkParent );
	}
}

/// <summary>
/// The chooser's styles, kept in the script (an addon's .scss files are left out of uploads, and keeping them here
/// keeps everything in one place). Sizes in px of the 1920 x 1080 box (15 px a layout unit).
/// </summary>
public static class MgsvChooserStyles
{
	public static void Apply( Panel panel )
	{
		panel.StyleSheet.Parse( Css, true );
	}

	const string Css = @"
.mgsvc-root { position: absolute; left: 0px; top: 0px; right: 0px; bottom: 0px; justify-content: center; align-items: center; pointer-events: all; background-color: rgba( 1, 5, 9, 0.93 ); font-family: Poppins; color: #e2edf0; }
.mgsvc-back { position: absolute; left: 0px; top: 0px; right: 0px; bottom: 0px; justify-content: center; align-items: center; pointer-events: all; }
.mgsvc-box { position: relative; width: 1920px; height: 1080px; flex-shrink: 0; }
.mgsvc-art { position: absolute; pointer-events: none; background-size: 100% 100%; background-repeat: no-repeat; }
.mgsvc-title { position: absolute; left: 60px; top: 30px; height: 48px; font-size: 32px; font-weight: 700; letter-spacing: 3px; pointer-events: none; }
.mgsvc-search { position: absolute; left: 1110px; top: 36px; width: 480px; height: 45px; padding: 0px 14px; font-size: 20px; align-items: center; background-color: rgba( 255, 255, 255, 0.07 ); border: 1px solid rgba( 160, 210, 225, 0.35 ); }
.mgsvc-button { cursor: pointer; justify-content: center; align-items: center; }
.mgsvc-close { position: absolute; left: 1620px; top: 36px; width: 240px; height: 45px; border-bottom: 2px solid rgba( 200, 225, 232, 0.4 ); }
.mgsvc-normal { position: absolute; left: 840px; top: 36px; width: 240px; height: 45px; border-bottom: 2px solid rgba( 200, 225, 232, 0.4 ); }
.mgsvc-arrow { position: absolute; top: 120px; width: 33px; height: 46px; cursor: pointer; justify-content: center; align-items: center; }
.mgsvc-arrow-left { left: 60px; }
.mgsvc-arrow-right { left: 1827px; }
.mgsvc-arrow.lit { background-color: rgba( 120, 170, 185, 0.22 ); }
.mgsvc-chev { pointer-events: none; font-size: 26px; font-weight: 700; color: #dfe9ec; }
.mgsvc-arrow.dim .mgsvc-chev { opacity: 0.3; }
.mgsvc-arrow.artshown .mgsvc-chev { display: none; }
.mgsvc-tabs { position: absolute; left: 105px; top: 120px; width: 1710px; height: 45px; flex-direction: row; }
.mgsvc-tab { position: relative; height: 45px; margin-right: 9px; flex-shrink: 0; overflow: hidden; border-bottom: 2px solid rgba( 200, 225, 232, 0.25 ); }
.mgsvc-close.lit, .mgsvc-normal.lit, .mgsvc-tab.lit { background-color: rgba( 120, 170, 185, 0.22 ); }
.mgsvc-tab.chosen { border-bottom: 2px solid rgba( 235, 245, 248, 0.95 ); background-color: rgba( 214, 230, 236, 0.92 ); }
.mgsvc-tab.chosen.litart { background-color: rgba( 0, 0, 0, 0 ); }
.mgsvc-tab.empty { opacity: 0.4; }
.mgsvc-hoverart { opacity: 0; }
.mgsvc-button.lit .mgsvc-hoverart { opacity: 0.3; }
.mgsvc-tab.chosen .mgsvc-hoverart { opacity: 1; }
.mgsvc-label { position: relative; pointer-events: none; font-size: 16px; font-weight: 700; letter-spacing: 1px; color: #dfe9ec; white-space: nowrap; }
.mgsvc-label.long { font-size: 13px; letter-spacing: 0px; }
.mgsvc-tab.chosen .mgsvc-label { color: #0c1215; }
.mgsvc-count { position: absolute; right: 8px; bottom: 2px; pointer-events: none; font-size: 11px; color: #9fb4ba; }
.mgsvc-tab.chosen .mgsvc-count { color: #34444a; }
.mgsvc-grid { position: absolute; left: 60px; top: 195px; width: 1215px; height: 804px; padding-left: 8px; padding-top: 10px; flex-direction: row; flex-wrap: wrap; align-content: flex-start; align-items: flex-start; overflow: scroll; }
.mgsvc-head { width: 1188px; height: 42px; margin-bottom: 12px; padding-top: 10px; flex-shrink: 0; font-size: 17px; font-weight: 700; letter-spacing: 2px; color: #bcd3da; border-bottom: 1px solid rgba( 188, 211, 218, 0.3 ); pointer-events: none; }
.mgsvc-tile { position: relative; width: 180px; height: 240px; margin-right: 18px; margin-bottom: 18px; flex-shrink: 0; cursor: pointer; background-color: rgba( 0, 0, 0, 0.35 ); }
.mgsvc-tile.lit { background-color: rgba( 120, 170, 185, 0.22 ); }
.mgsvc-picture { position: absolute; left: 6px; top: 6px; width: 168px; height: 168px; pointer-events: none; background-size: contain; background-position: center; background-repeat: no-repeat; }
.mgsvc-waiting { position: absolute; left: 18px; top: 72px; width: 144px; height: 40px; font-size: 13px; color: #6f878e; text-align: center; white-space: normal; pointer-events: none; display: none; }
.mgsvc-waiting.shown { display: flex; }
.mgsvc-tile.lit .mgsvc-waiting { display: none; }
.mgsvc-name { position: absolute; left: 9px; top: 181px; width: 162px; height: 36px; font-size: 14px; line-height: 18px; font-weight: 700; white-space: normal; overflow: hidden; pointer-events: none; }
.mgsvc-tile.current .mgsvc-name { color: #f0d27a; }
.mgsvc-stem { position: absolute; left: 9px; top: 219px; width: 162px; font-size: 11px; color: #8fa6ad; white-space: nowrap; overflow: hidden; pointer-events: none; }
.mgsvc-cursor { opacity: 0; }
.mgsvc-tile.lit .mgsvc-cursor { opacity: 1; }
.mgsvc-bar { opacity: 0.8; }
.mgsvc-track { position: absolute; left: 1287px; top: 195px; width: 9px; height: 804px; pointer-events: none; background-color: rgba( 200, 225, 232, 0.12 ); }
.mgsvc-thumb { position: absolute; left: 1287px; top: 195px; width: 9px; height: 804px; pointer-events: none; background-color: rgba( 200, 225, 232, 0.55 ); }
.mgsvc-track.artshown, .mgsvc-thumb.artshown { background-color: rgba( 0, 0, 0, 0 ); }
.mgsvc-stagebox { position: absolute; left: 1320px; top: 195px; width: 540px; height: 630px; pointer-events: none; }
.mgsvc-stage { position: absolute; left: 12px; top: 12px; width: 516px; height: 606px; pointer-events: none; }
.mgsvc-plate { position: absolute; left: 1320px; top: 837px; width: 540px; height: 42px; padding-left: 15px; align-items: center; background-color: rgba( 214, 230, 236, 0.92 ); color: #0d1316; font-size: 22px; font-weight: 700; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; pointer-events: none; }
.mgsvc-detail { position: absolute; left: 1320px; top: 888px; width: 540px; font-size: 15px; color: #a9bec5; white-space: nowrap; pointer-events: none; }
.mgsvc-detail2 { top: 912px; color: #7f969d; }
.mgsvc-mark { position: absolute; left: 1320px; top: 942px; width: 540px; font-size: 13px; font-weight: 700; letter-spacing: 1px; color: #f0d27a; pointer-events: none; }
.mgsvc-keephead { position: absolute; left: 1320px; top: 965px; width: 540px; height: 36px; overflow: hidden; border-bottom: 2px solid rgba( 200, 225, 232, 0.4 ); display: none; }
.mgsvc-keephead.shown { display: flex; }
.mgsvc-keephead.lit { background-color: rgba( 120, 170, 185, 0.22 ); }
.mgsvc-keephead.chosen { border-bottom: 2px solid rgba( 235, 245, 248, 0.95 ); background-color: rgba( 214, 230, 236, 0.92 ); }
.mgsvc-keephead.chosen.litart { background-color: rgba( 0, 0, 0, 0 ); }
.mgsvc-keephead.chosen .mgsvc-hoverart { opacity: 1; }
.mgsvc-keephead.chosen .mgsvc-label { color: #0c1215; }
.mgsvc-tile.nohead { opacity: 0.4; }
.mgsvc-status { position: absolute; left: 60px; top: 1011px; width: 1215px; font-size: 15px; color: #93aab1; pointer-events: none; }
.mgsvc-hint { position: absolute; left: 1320px; top: 1011px; width: 540px; font-size: 14px; color: #6f878e; pointer-events: none; }
";
}
