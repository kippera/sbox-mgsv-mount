//
// The chooser's pictures: each body's own picture (its head and chest, rendered here in a scene of our own and kept),
// the live turning body in the big preview, and the game's iDroid menu pieces the mount serves (backdrop, tabs, tiles,
// scroll bar, page arrows). Everything is this machine's alone: private scenes, never the game's, never networked.
//
// Each body's first load builds it on the main thread (the mount's loader is synchronous, 0.6 to 1.5 s), and the body
// then stays loaded for the session (the mount's loaders keep what they build). So the pictures come one at a time,
// only for the tiles on screen, and a picture that needs a body not loaded yet is made only so often (after a rest
// twice as long as the last build took, never while the mouse moves, at most NewLoadsASession of them a session, and
// none on a host with other players on it: there a stall freezes everyone). A body already loaded (the one on the live
// preview, the ones people wear) costs only its render. A picture made once is kept for the session and written to
// this machine's data folder (FileSystem.Data, mgsv_chooser/...), so a later session reads it back instead of building
// the body again. Written for Breen (see docs/PLAYER.md).
//

using Sandbox.UI;

/// <summary>One body's picture: the texture, or that it couldn't be made (after a few tries).</summary>
public sealed class MgsvChooserShot
{
	public Texture Texture;
	public bool Failed;
	public int Tries;
}

/// <summary>
/// The bodies' pictures, by model path (or <see cref="Citizen"/> for your own Citizen): <see cref="Get"/> what is
/// ready and say what is wanted, <see cref="Pump"/> once a frame to make the next one.
/// </summary>
public static class MgsvChooserShots
{
	/// <summary>The key of your own Citizen's picture (your own look, back to normal).</summary>
	public const string Citizen = "citizen";

	/// <summary>The Citizen model, for when this machine has no player of its own to copy.</summary>
	public const string CitizenModel = "models/citizen/citizen.vmdl";

	/// <summary>A picture's size in pixels (a tile is 12 layout units: 180 px at 1080p, 240 px at 1440p).</summary>
	public const int Size = 256;

	// Kept pictures' folder: the number is the framing's, so a change of framing makes them again
	const string Folder = "mgsv_chooser/shots1";

	// At most one picture made a frame, and this many seconds from the end of one to the next
	const float Gap = 0.12f;
	// After building a body not loaded yet, no other is built for this many times as long as that one took
	const float Rest = 2f;
	// Bodies not loaded yet built for pictures in a session, at most (each stays loaded); the rest wait for the mouse
	// (the live preview loads the body under it, and its picture is then only a render)
	const int NewLoadsASession = 30;
	// Pictures read back from the data folder a frame (no body is built for them)
	const int ReadsAFrame = 4;
	const int MostTries = 3;

	static readonly Dictionary<string, MgsvChooserShot> Shots = new Dictionary<string, MgsvChooserShot>( StringComparer.OrdinalIgnoreCase );
	static readonly HashSet<string> NotSaved = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
	// The pictures asked for since the last Pump, most wanted first
	static readonly List<string> Wanted = new List<string>();
	// The bodies this session has loaded (or that are worn here): their pictures need no new build
	static readonly HashSet<string> Loaded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
	// When the last picture was finished, before when no new body is built, and how many have been
	static readonly float[] LastMade = new float[] { -100f };
	static readonly float[] RestUntil = new float[] { -100f };
	static readonly int[] NewLoads = new int[] { 0 };

	/// <summary>
	/// The picture of a body if it is ready, else null; asking counts as wanting it this frame (a tile scrolled off
	/// screen stops asking, and is left until it is back).
	/// </summary>
	public static Texture Get( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return null;
		MgsvChooserShot shot;
		if ( Shots.TryGetValue( key, out shot ) && ( shot.Texture != null || shot.Failed ) ) return shot.Texture;
		if ( !Wanted.Contains( key ) ) Wanted.Add( key );
		return null;
	}

	/// <summary>Puts a wanted picture first (the body under the mouse).</summary>
	public static void First( string key )
	{
		if ( !Wanted.Remove( key ) ) return;
		Wanted.Insert( 0, key );
	}

	/// <summary>Notes a body this machine has loaded already (one somebody wears): its picture costs only a render.</summary>
	public static void Known( string key )
	{
		if ( !string.IsNullOrEmpty( key ) ) Loaded.Add( key );
	}

	/// <summary>Whether a body's picture needs no new build (your own Citizen, or a body loaded already).</summary>
	public static bool IsLoaded( string key )
	{
		return key == Citizen || Loaded.Contains( key );
	}

	/// <summary>
	/// Whether the tile of this body will get its picture without the mouse on it: it is kept, made, loaded already, or
	/// may still be built (<paramref name="newLoads"/>: the chooser allows new builds at all here).
	/// </summary>
	public static bool Coming( string key, bool newLoads )
	{
		MgsvChooserShot shot;
		if ( Shots.TryGetValue( key, out shot ) && shot.Texture != null ) return true;
		if ( !NotSaved.Contains( key ) || IsLoaded( key ) ) return true;
		return newLoads && NewLoads[0] < NewLoadsASession;
	}

	/// <summary>Forgets your own Citizen's picture (its clothes may have changed since).</summary>
	public static void ForgetCitizen()
	{
		Shots.Remove( Citizen );
	}

	/// <summary>
	/// Reads back kept pictures and makes the most wanted new one (at most one a frame, and not when
	/// <paramref name="mayMake"/> is false: something else built a body this frame). A body not loaded yet is built
	/// only when <paramref name="newLoads"/> (the chooser's say: not on a host with other players, not while the mouse
	/// moves), after the rest since the last, and while the session's count allows. Once a frame, after the frame's
	/// <see cref="Get"/>s.
	/// </summary>
	public static void Pump( bool mayMake, bool newLoads )
	{
		float now = RealTime.Now;
		// The clock started again (a new game): start over
		if ( now < LastMade[0] || now < RestUntil[0] - 600f )
		{
			LastMade[0] = -100f;
			RestUntil[0] = -100f;
		}
		bool mayLoad = newLoads && NewLoads[0] < NewLoadsASession && now >= RestUntil[0];
		int reads = 0;
		string make = null;
		for ( int i = 0; i < Wanted.Count; i++ )
		{
			string key = Wanted[i];
			if ( key != Citizen && reads < ReadsAFrame && !NotSaved.Contains( key ) )
			{
				reads++;
				var kept = Kept( key );
				if ( kept != null )
				{
					var shot = Of( key );
					shot.Texture = kept;
					continue;
				}
				NotSaved.Add( key );
			}
			if ( make == null && ( key == Citizen || NotSaved.Contains( key ) ) && ( IsLoaded( key ) || mayLoad ) ) make = key;
		}
		Wanted.Clear();
		if ( make == null || !mayMake || now - LastMade[0] < Gap ) return;
		bool fresh = !IsLoaded( make );
		// Timed from the end of the picture (the clock is live: a build inside it would be its own gap)
		float start = RealTime.Now;
		Make( make );
		float end = RealTime.Now;
		LastMade[0] = end;
		if ( !fresh ) return;
		NewLoads[0]++;
		RestUntil[0] = end + Rest * ( end - start );
	}

	static MgsvChooserShot Of( string key )
	{
		MgsvChooserShot shot;
		if ( !Shots.TryGetValue( key, out shot ) )
		{
			shot = new MgsvChooserShot();
			Shots[key] = shot;
		}
		return shot;
	}

	static void Make( string key )
	{
		var shot = Of( key );
		shot.Tries++;
		Bitmap bitmap = null;
		try
		{
			bitmap = Shoot( key );
		}
		catch ( Exception e )
		{
			Log.Warning( "MGSV Player: no picture of " + key + " (" + e.Message + ")" );
		}
		if ( bitmap == null || Empty( bitmap ) )
		{
			// Nothing drawn (materials not ready yet, or no such body): tried again later, a few times
			if ( bitmap != null ) bitmap.Dispose();
			if ( shot.Tries >= MostTries ) shot.Failed = true;
			return;
		}
		shot.Texture = bitmap.ToTexture( false );
		if ( key != Citizen ) Keep( key, bitmap );
		bitmap.Dispose();
	}

	/// <summary>Whether almost nothing was drawn (a few pixels of every 64 looked at).</summary>
	static bool Empty( Bitmap bitmap )
	{
		var pixels = bitmap.GetPixels32();
		if ( pixels == null || pixels.Length == 0 ) return true;
		int seen = 0;
		int drawn = 0;
		for ( int i = 0; i < pixels.Length; i += 61 )
		{
			seen++;
			if ( pixels[i].a > 8 ) drawn++;
		}
		return drawn * 50 < seen;
	}

	// ---- Rendering ----

	/// <summary>
	/// The body's head and chest from the front (a little from its left), in its own idle, lit by a fixed key, fill
	/// and rim, on a transparent background; in a scene of its own made for it and thrown away after.
	/// </summary>
	static Bitmap Shoot( string key )
	{
		var studio = new Scene();
		studio.WantsSystemScene = false;
		Bitmap bitmap = null;
		try
		{
			using ( studio.Push() )
			{
				var body = Pose( key );
				if ( body == null ) return null;
				// Two ticks of the new scene (as the engine's own preview scenes, before they render): the renderer
				// makes its scene model and plays the clip into it, the second a quarter second in
				studio.GameTick( 0.25 );
				studio.GameTick( 0.25 );
				Light();

				// The mount's people (and the Citizen) face +X: the camera looks back along -X, 18 degrees round to his
				// left and 6 down, aimed a little under the head bone, close enough for the head and chest
				var head = HeadOf( body );
				var view = Rotation.From( 6f, 180f + 18f, 0f );
				var aim = head + Vector3.Down * 9f;
				var camera = new GameObject( true, "camera" ).AddComponent<CameraComponent>();
				camera.BackgroundColor = Color.Transparent;
				camera.FieldOfView = 30f;
				camera.ZNear = 1f;
				camera.ZFar = 2000f;
				camera.WorldRotation = view;
				camera.WorldPosition = aim - view.Forward * 82f;

				bitmap = new Bitmap( Size, Size, false );
				camera.RenderToBitmap( bitmap, false );
			}
		}
		finally
		{
			studio.Destroy();
		}
		return bitmap;
	}

	/// <summary>
	/// A body in the scene pushed now, standing at the origin in its idle: the mount's model in its own "idle" clip,
	/// or for <see cref="Citizen"/> a copy of this player's own dressed Citizen (its clothes merged onto it), standing
	/// in the Citizen's graph. A body with your own head on it (<see cref="MgsvCharacter.HeadPrefix"/> before its path)
	/// is that body without its own, for the live preview to put yours on (<see cref="MgsvHeadSwitch.IsHeadless"/>), or the
	/// plain body where it can't be had. Null when the model doesn't load.
	/// </summary>
	public static SkinnedModelRenderer Pose( string key )
	{
		if ( key == Citizen ) return DressedCitizen();
		string path = MgsvCharacter.SourceOf( key );
		var model = MgsvCharacter.IsOwnHead( key ) && MgsvCitizenCopy.CanGive( MgsvCitizenCopy.Local() ) ? MgsvHeadSwitch.Load( path ) : null;
		bool headless = model != null;
		if ( !headless )
		{
			model = Model.Load( path );
			if ( model == null || !model.IsValid() || model.IsError ) return null;
			// (the headless one is another model: the body's own picture would still have to build it)
			Loaded.Add( path );
		}
		var body = new GameObject( true, "body" ).AddComponent<SkinnedModelRenderer>();
		body.Model = model;
		// The head hangs from the body's head bone object
		if ( headless ) body.CreateBoneObjects = true;
		body.UseAnimGraph = false;
		// The idle every animated person the mount serves carries (else the bind pose, a T)
		body.Sequence.Name = "idle";
		body.Sequence.Looping = true;
		return body;
	}

	/// <summary>This machine's player's Citizen with its clothes, copied (the plain Citizen without a player).</summary>
	static SkinnedModelRenderer DressedCitizen()
	{
		var from = MgsvCitizenCopy.Local();
		var place = new GameObject( true, "body" );
		SkinnedModelRenderer body;
		if ( from.IsValid() && from.Model != null ) body = MgsvCitizenCopy.Copy( from, place, false, new List<SkinnedModelRenderer>() );
		else
		{
			body = place.AddComponent<SkinnedModelRenderer>();
			body.Model = Model.Load( CitizenModel );
		}
		// Standing, not falling, in the Citizen's own graph
		body.Set( "b_grounded", true );
		return body;
	}

	/// <summary>Where the body's head is: its posed head bone (the mount's, else the Citizen's), else near the top of its bounds.</summary>
	public static Vector3 HeadOf( SkinnedModelRenderer body )
	{
		Transform bone;
		if ( body.TryGetBoneTransform( "SKL_004_HEAD", out bone ) ) return bone.Position;
		if ( body.TryGetBoneTransform( "head", out bone ) ) return bone.Position;
		// The mount's bounds cover every baked clip, so they're taller than the body
		return new Vector3( 0f, 0f, body.Model != null ? body.Model.Bounds.Maxs.z * 0.85f : 64f );
	}

	/// <summary>The lights of a body's picture and of the live preview, in the scene pushed now: fill, a warm key from the front and a cool rim from behind.</summary>
	public static void Light()
	{
		var envmap = new GameObject( true, "envmap" ).AddComponent<EnvmapProbe>();
		envmap.Texture = Texture.Load( "textures/cubemaps/default2.vtex", false );
		envmap.Bounds = BBox.FromPositionAndSize( Vector3.Zero, 100000f );
		new GameObject( true, "fill" ).AddComponent<AmbientLight>().Color = Color.White * 0.35f;
		var key = new GameObject( true, "key" ).AddComponent<DirectionalLight>();
		key.WorldRotation = Rotation.From( 35f, 180f + 50f, 0f );
		key.LightColor = new Color( 1f, 0.95f, 0.88f ) * 1.6f;
		key.Shadows = false;
		var rim = new GameObject( true, "rim" ).AddComponent<DirectionalLight>();
		rim.WorldRotation = Rotation.From( 20f, 0f - 30f, 0f );
		rim.LightColor = new Color( 0.7f, 0.85f, 1f ) * 1.2f;
		rim.Shadows = false;
	}

	// ---- Kept on this machine ----

	/// <summary>A kept picture's file in the data folder: the model's path as a file name.</summary>
	static string FileOf( string key )
	{
		string name = key;
		if ( name.StartsWith( "mount://" ) ) name = name.Substring( "mount://".Length );
		if ( name.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) name = name.Substring( 0, name.Length - 5 );
		var chars = name.ToCharArray();
		for ( int i = 0; i < chars.Length; i++ )
			if ( !char.IsLetterOrDigit( chars[i] ) && chars[i] != '_' ) chars[i] = '_';
		return Folder + "/" + new string( chars ) + ".png";
	}

	static void Keep( string key, Bitmap bitmap )
	{
		try
		{
			FileSystem.Data.CreateDirectory( Folder );
			FileSystem.Data.WriteAllBytes( FileOf( key ), bitmap.ToPng() );
		}
		catch ( Exception e )
		{
			Log.Warning( "MGSV Player: couldn't keep the picture of " + key + " (" + e.Message + ")" );
		}
	}

	static Texture Kept( string key )
	{
		try
		{
			string file = FileOf( key );
			if ( !FileSystem.Data.FileExists( file ) ) return null;
			// Straight from the file (no byte span to carry through the script)
			var texture = Texture.Load( FileSystem.Data, file, false );
			if ( texture == null || !texture.IsValid() || texture.IsError || texture.Width < 2 ) return null;
			return texture;
		}
		catch ( Exception e )
		{
			Log.Warning( "MGSV Player: couldn't read the kept picture of " + key + " (" + e.Message + ")" );
			return null;
		}
	}

	// ---- The game's own pictures ----

	/// <summary>
	/// The game's own picture of a body, as a mount path, or null (it shows its render then): the R&D suit swatch for
	/// Snake's outfits and the staff's copies of them, Quiet's suit swatches, the cast's Mother Base photo, the staff
	/// photo of the face a body wears, a name plate, Chico's photo; from the mount's MgsvBodyInfo (mount 6568b77). The
	/// mount answers only once both games are registered, and keeps no misses, so a body without an answer is asked
	/// again every few seconds; an answer is kept for the session.
	/// </summary>
	public static string GamePicture( MgsvBody body )
	{
		if ( body == null || string.IsNullOrEmpty( body.Model ) ) return null;
		string kept;
		if ( gamePictures.TryGetValue( body.Model, out kept ) ) return kept;
		float now = RealTime.Now;
		float asked;
		if ( gameAsked.TryGetValue( body.Model, out asked ) && now - asked < GameAskEvery ) return null;
		gameAsked[body.Model] = now;
		if ( !MgsvMountTypes.Reachable( BodyInfoPart ) ) return null;
		string path = null;
		try
		{
			path = BodyPicture( body.Model );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( BodyInfoPart, e );
			return null;
		}
		if ( string.IsNullOrEmpty( path ) ) return null;
		gamePictures[body.Model] = path;
		gameAsked.Remove( body.Model );
		return path;
	}

	const string BodyInfoPart = "body pictures";
	const float GameAskEvery = 3f;
	static readonly Dictionary<string, string> gamePictures = new Dictionary<string, string>();
	static readonly Dictionary<string, float> gameAsked = new Dictionary<string, float>();

	// The mount's type is named only here, so that a missing one fails this method alone (see MgsvMountTypes)
	static string BodyPicture( string model )
	{
		return FoxEngine.Resource.MgsvBodyInfo.Picture( model );
	}
}

/// <summary>
/// The game's menu pictures the mount serves, loaded when first wanted (one a frame: each decodes on the main thread)
/// and kept. One that doesn't load (the mount not ready yet, or The Phantom Pain not mounted) is tried again a few
/// seconds later, each time a little later, so an early failure doesn't outlive the moment.
/// </summary>
public static class MgsvChooserPictures
{
	public const string Ui = "mount://mgsvtpp/ui/";

	// The iDroid's backdrop: its blue glow and dot grid
	public const string Glow = Ui + "mb_common/UI_mb_cmn_bg.vtex/92789a83.vtex";
	public const string Dots = Ui + "mb_common/UI_mb_cmn_bg.vtex/8921591c.vtex";
	// A tab, and the lit (chosen) tab
	public const string Tab = Ui + "prefab_common/UI_tab_b.vtex/e3b372b8.vtex";
	public const string TabLit = Ui + "prefab_common/UI_tabcursor_b.vtex/cef0aa15.vtex";
	// The avatar menu's picture tile: its dark ground, corner tag and picture corners; its cursor's glow and frame
	public const string TileGround = Ui + "avatar/UI_avatar_preset_tilerecord.vtex/92789a83.vtex";
	public const string TileTag = Ui + "avatar/UI_avatar_preset_tilerecord.vtex/97b13c03.vtex";
	public const string TileCorners = Ui + "avatar/UI_avatar_preset_tilerecord.vtex/892e1722.vtex";
	public const string CursorGlow = Ui + "avatar/UI_avatar_preset_tilecursor.vtex/d7aa155a.vtex";
	public const string CursorFrame = Ui + "avatar/UI_avatar_preset_tilecursor.vtex/96d0d115.vtex";
	// The scroll bar's track and thumb
	public const string ScrollTrack = Ui + "prefab_common/UI_scrollbar.vtex/92789a83.vtex";
	public const string ScrollThumb = Ui + "prefab_common/UI_scrollbar.vtex/87e74251.vtex";
	// The tab strip's page arrows, bright and dim
	public const string ArrowLeft = Ui + "mb_common/UI_mb_cmn_lyt_tab.vtex/45b73db1.vtex";
	public const string ArrowLeftDim = Ui + "mb_common/UI_mb_cmn_lyt_tab.vtex/451c8536.vtex";
	public const string ArrowRight = Ui + "mb_common/UI_mb_cmn_lyt_tab.vtex/d7e29d65.vtex";
	public const string ArrowRightDim = Ui + "mb_common/UI_mb_cmn_lyt_tab.vtex/d5c06ac7.vtex";

	/// <summary>The mount draws its layout pictures at this many pixels a layout unit, centred on the layout's origin.</summary>
	public const float PixelsPerUnit = 15f;

	// Seconds before a picture that didn't load is tried again, times its failures so far (at most RetryLongest)
	const float RetryAfter = 4f;
	const float RetryLongest = 60f;

	static readonly Dictionary<string, Texture> pictures = new Dictionary<string, Texture>();
	static readonly Dictionary<string, float> failedAt = new Dictionary<string, float>();
	static readonly Dictionary<string, int> failures = new Dictionary<string, int>();
	static readonly float[] loadedAt = new float[] { -1f };

	/// <summary>A picture once it has loaded (asked for the first time it is wanted, one a frame), else null; one that didn't load is asked again later.</summary>
	public static Texture Get( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		Texture picture;
		if ( pictures.TryGetValue( path, out picture ) ) return picture;
		float failed;
		int times = 0;
		failures.TryGetValue( path, out times );
		if ( failedAt.TryGetValue( path, out failed ) )
		{
			float wait = RetryAfter * times;
			if ( wait > RetryLongest ) wait = RetryLongest;
			if ( RealTime.Now >= failed && RealTime.Now - failed < wait ) return null;
		}
		if ( loadedAt[0] == Time.Now ) return null;
		loadedAt[0] = Time.Now;
		string why = null;
		try
		{
			picture = Texture.Load( path, false );
		}
		catch ( Exception e )
		{
			why = e.Message;
			picture = null;
		}
		if ( Usable( picture ) )
		{
			pictures[path] = picture;
			failedAt.Remove( path );
			return picture;
		}
		failedAt[path] = RealTime.Now;
		failures[path] = times + 1;
		// Said once (it is tried again quietly)
		if ( times == 0 )
			Log.Warning( "MGSV Player: the chooser's picture " + path + " didn't load (" + ( why != null ? why : "is The Phantom Pain mounted?" ) + "), trying again later" );
		return null;
	}

	static bool Usable( Texture picture )
	{
		return picture != null && picture.IsValid() && !picture.IsError && picture.Width > 1;
	}
}

/// <summary>
/// The big preview: one body, live, in its idle and turning slowly, in the panel's own scene (which the panel ticks
/// and renders itself). Shown whole, from the front.
/// </summary>
public sealed class MgsvChooserStage : ScenePanel
{
	// Degrees a second it turns, and where it starts (three quarters to its left)
	const float TurnRate = 14f;
	const float StartYaw = -30f;
	// How much of him is in view (inches, up) and where the camera aims (his middle)
	const float ViewHeight = 86f;
	const float AimHeight = 37f;

	CameraComponent camera;
	GameObject shownBody;
	SkinnedModelRenderer shownRenderer;
	// Your own head on the body on show, when the key asks for it
	MgsvOwnHead head;
	string shown;
	float yaw;

	/// <summary>The key of the body on show (a model path, with <see cref="MgsvCharacter.HeadPrefix"/> before it for your own head on it, or <see cref="MgsvChooserShots.Citizen"/>), or null.</summary>
	public string Showing()
	{
		return shown;
	}

	/// <summary>Puts this body on show (a model path, or your own Citizen); null takes it off.</summary>
	public void Show( string key )
	{
		if ( key == shown ) return;
		shown = key;
		using ( RenderScene.Push() )
		{
			if ( !camera.IsValid() )
			{
				camera = new GameObject( true, "camera" ).AddComponent<CameraComponent>();
				camera.BackgroundColor = Color.Transparent;
				camera.FieldOfView = 30f;
				camera.ZNear = 1f;
				camera.ZFar = 2000f;
				MgsvChooserShots.Light();
			}
			if ( shownBody.IsValid() ) shownBody.Destroy();
			shownBody = null;
			shownRenderer = null;
			head = null;
			if ( string.IsNullOrEmpty( key ) ) return;
			var body = MgsvChooserShots.Pose( key );
			if ( body != null )
			{
				shownBody = body.GameObject;
				shownRenderer = body;
				if ( MgsvHeadSwitch.IsHeadless( body.Model ) ) head = new MgsvOwnHead();
			}
			KeepHead();
		}
		yaw = StartYaw;
		Frame();
	}

	public override void Tick()
	{
		base.Tick();
		if ( !shownBody.IsValid() ) return;
		yaw += RealTime.Delta * TurnRate;
		if ( yaw > 360f ) yaw -= 360f;
		Frame();
		if ( head == null ) return;
		using ( RenderScene.Push() ) KeepHead();
	}

	/// <summary>Your own head on the body on show, its neck with the body's.</summary>
	void KeepHead()
	{
		if ( head == null ) return;
		head.Keep( shownRenderer, MgsvCitizenCopy.Local() );
		head.Follow();
	}

	void Frame()
	{
		if ( shownBody.IsValid() ) shownBody.WorldRotation = Rotation.FromYaw( yaw );
		if ( !camera.IsValid() ) return;
		// The field of view is across: as far back as fits him in from top to bottom at this panel's shape
		float wide = Box.Rect.Width;
		float high = Box.Rect.Height;
		float aspect = high > 1f && wide > 1f ? wide / high : 0.85f;
		float tanAcross = 0.26795f;
		float distance = ViewHeight * 0.5f * aspect / tanAcross;
		camera.WorldRotation = Rotation.From( 2f, 180f, 0f );
		camera.WorldPosition = new Vector3( distance, 0f, AimHeight );
	}
}
