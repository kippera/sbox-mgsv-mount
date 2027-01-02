//
// Seeing and not being seen, for the items (MgsvItems.csx):
//
// - The NVG: what its wearer sees (MgsvNightView, on his machine alone: the game's own colour lookup, a far wider
//   exposure, a little light of its own, grain, and the warm bodies near him outlined by MgsvHeat), and the goggles on his
//   head on every machine (MgsvGoggles).
// - The stealth camos: the glass everything on him is drawn with while one hides him, on every machine (MgsvCloakLook).
//
// All of it is made here on each machine and never saved or networked. Nothing of the game is stored: its lookup table and
// the goggles are read from the installed game through the mount.
//

/// <summary>
/// What the NVG's wearer sees. A post-process volume over the whole world on a hidden object of this machine's own: the engine
/// blends it over whatever the camera and the map have, so nothing of theirs is changed and all is as it was once it goes.
/// (One thing isn't blended: of several colour lookups the engine takes the camera's own. Such a one waits, switched off.)
/// </summary>
public sealed class MgsvNightView
{
	const string HolderName = "MGSV night view";
	const float Everywhere = 1000000f;

	// Warm bodies: nearly white to these eyes, and not through walls
	static readonly Color Warm = new Color( 1f, 0.8f, 0.55f, 1f );
	static readonly Color WarmInside = new Color( 0.6f, 0.45f, 0.3f, 0.12f );
	static readonly Color Unseen = new Color( 0f, 0f, 0f, 0f );

	GameObject holder;
	PostProcessVolume volume;
	AmbientLight ambient;
	SpotLight lamp;
	float strength;
	readonly MgsvHeat heat = new MgsvHeat( "MGSV night heat", false );
	// The camera's own colour lookups, switched off meanwhile
	readonly List<ColorGrading> waiting = new List<ColorGrading>();
	RealTimeSince sinceLooked = 100f;

	/// <summary>
	/// Every frame on the wearer's machine; fades in and out over a moment. <paramref name="warm"/>: with the warm bodies
	/// outlined (two outlines of the same body wipe each other out, so not while another is drawn).
	/// </summary>
	public void Show( Scene scene, GameObject player, bool on, bool warm )
	{
		float step = Time.Delta / MgsvItemNumbers.NightFade;
		strength = on ? MathF.Min( 1f, strength + step ) : MathF.Max( 0f, strength - step );
		if ( strength <= 0f && !on )
		{
			if ( holder != null ) Remove();
			return;
		}
		if ( holder == null || !holder.IsValid() ) Make( scene );
		volume.BlendWeight = strength;
		float grey = MgsvItemNumbers.NightAmbient * strength;
		ambient.Color = new Color( grey, grey, grey, 1f );
		var camera = scene.Camera;
		if ( camera.IsValid() )
		{
			holder.WorldPosition = camera.WorldPosition;
			holder.WorldRotation = camera.WorldRotation;
			if ( sinceLooked > 0.5f )
			{
				sinceLooked = 0;
				HoldLookups( camera );
			}
		}
		float bright = MgsvItemNumbers.NightLamp * strength;
		lamp.LightColor = new Color( bright, bright, bright, 1f );
		var line = MgsvHeat.Dimmed( Warm, MgsvItemNumbers.NightGlow );
		var inside = MgsvHeat.Dimmed( WarmInside, MgsvItemNumbers.NightGlow );
		heat.Show( scene, player, on && warm ? MgsvItemNumbers.NightHeatMetres : 0f, line, inside, Unseen, Unseen );
	}

	void Make( Scene scene )
	{
		MgsvLocalObject.Clear( scene, HolderName );
		holder = MgsvLocalObject.Make( scene, HolderName );
		sinceLooked = 100f;

		// Not an infinite volume but one no map reaches out of (it goes with the camera): Sandbox takes a tonemapping in an
		// infinite one for the map's own, and switches the camera's off for it, at once and whatever its weight
		volume = holder.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Sphere, Sphere = new Sphere( Vector3.Zero, Everywhere ) };
		volume.BlendDistance = 0f;
		volume.Priority = 1000;
		volume.BlendWeight = 0f;

		// The eye opens far wider than a camera's. The curve and method are the first tonemapping's the engine finds: the
		// camera's own (these, Sandbox's, are for a camera that has none)
		var tone = holder.AddComponent<Tonemapping>();
		tone.Mode = Tonemapping.TonemappingMode.AgX;
		tone.ExposureMethod = Tonemapping.ExposureColorSpaceEnum.RGB;
		tone.AutoExposureEnabled = true;
		tone.MinimumExposure = 1f;
		tone.MaximumExposure = MgsvItemNumbers.NightExposure;
		tone.ExposureCompensation = MgsvItemNumbers.NightStops;
		tone.Rate = MgsvItemNumbers.NightRate;

		var table = MgsvNightTable.Get();
		if ( table != null )
		{
			var grade = holder.AddComponent<ColorGrading>();
			grade.GradingMethod = ColorGrading.GradingType.LUT;
			grade.LookupTexture = table;
			grade.BlendFactor = MgsvItemNumbers.NightStrength;
		}

		var grain = holder.AddComponent<FilmGrain>();
		grain.Intensity = MgsvItemNumbers.NightGrain;
		grain.Response = 0.5f;
		var bloom = holder.AddComponent<Bloom>();
		bloom.Strength = MgsvItemNumbers.NightBloom;
		bloom.Threshold = 1f;
		var edge = holder.AddComponent<Vignette>();
		edge.Color = Color.Black;
		edge.Intensity = MgsvItemNumbers.NightEdge;
		edge.Roundness = 1f;
		edge.Smoothness = 1f;

		// Where there is no light at all there is nothing to amplify: a trace of light everywhere, and a weak lamp at his
		// eyes for rooms whose light was baked (which the first doesn't reach). By day neither shows
		ambient = holder.AddComponent<AmbientLight>();
		ambient.Color = Color.Black;
		lamp = holder.AddComponent<SpotLight>();
		lamp.LightColor = Color.Black;
		lamp.Radius = MgsvItemNumbers.NightLampReach;
		lamp.ConeOuter = 60f;
		lamp.ConeInner = 30f;
		lamp.Shadows = false;
		lamp.FogStrength = 0f;
	}

	/// <summary>A colour lookup on the camera itself would be taken instead of ours: off until the NVG is.</summary>
	void HoldLookups( CameraComponent camera )
	{
		foreach ( var other in camera.GameObject.GetComponentsInChildren<ColorGrading>( false ) )
		{
			if ( !other.IsValid() || !other.Enabled || holder.IsDescendant( other.GameObject ) ) continue;
			other.Enabled = false;
			waiting.Add( other );
		}
	}

	/// <summary>The camera's own colour lookups on again (as they are to be saved; half a second later they wait once more).</summary>
	public void FreeLookups()
	{
		for ( int i = 0; i < waiting.Count; i++ )
			if ( waiting[i].IsValid() ) waiting[i].Enabled = true;
		waiting.Clear();
		sinceLooked = 0;
	}

	/// <summary>At once as if it had never been on.</summary>
	public void Remove()
	{
		strength = 0f;
		heat.Remove();
		FreeLookups();
		if ( holder != null && holder.IsValid() ) holder.Destroy();
		holder = null;
	}

	/// <summary>What an earlier copy of this script left (a reload forgets it).</summary>
	public static void ClearOld( Scene scene )
	{
		MgsvLocalObject.Clear( scene, HolderName );
		MgsvLocalObject.Clear( scene, "MGSV night heat" );
	}
}

/// <summary>Hidden objects of this machine's own at the top of the scene, by their names.</summary>
public static class MgsvLocalObject
{
	public static GameObject Make( Scene scene, string name )
	{
		var made = scene.CreateObject( true );
		made.Name = name;
		made.Flags = made.Flags | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		made.NetworkMode = NetworkMode.Never;
		return made;
	}

	public static void Clear( Scene scene, string name )
	{
		var old = new List<GameObject>();
		foreach ( var child in scene.Children )
			if ( child.IsValid() && child.Name == name ) old.Add( child );
		foreach ( var child in old ) child.Destroy();
	}
}

/// <summary>
/// The NVG's colours as the 256 x 16 table the engine's ColorGrading looks up: 16 squares side by side, red across, green
/// down, blue by the square.
///
/// The game's table is read from the installed game through the mount and made over for the engine: the engine looks a colour up
/// (and takes the answer) as linear light, and the game's table is taken to hold gamma-encoded colours on both sides, as
/// its even steps of grey suggest (nobody has read the game's shader; <see cref="MgsvItemNumbers.NightGamma"/> 1 leaves
/// the table as it is). A mount from before it served the table gives a grey stand-in: then a plain green one of ours.
/// </summary>
public static class MgsvNightTable
{
	const string Game = "mount://mgsvtpp/Assets/tpp/effect/gr_pic/lut/common_nvg_a_FILTERLUT.vtex";
	const int Side = 16, Wide = Side * Side;

	// Made once a session
	static readonly List<Texture> made = new List<Texture>();

	/// <summary>The table, or null when it couldn't be made (the view is then only brighter).</summary>
	public static Texture Get()
	{
		if ( made.Count > 0 && made[0].IsValid() ) return made[0];
		made.Clear();
		try
		{
			made.Add( Build( Read() ) );
		}
		catch ( Exception e )
		{
			Log.Warning( "MGSV Player: no colours for the NVG (" + e.Message + ")" );
			return null;
		}
		return made[0];
	}

	/// <summary>The game's table's pixels, or null where there is none.</summary>
	static Color32[] Read()
	{
		Texture texture = Texture.Load( Game );
		if ( texture == null || !texture.IsValid() || texture.Width != Wide || texture.Height != Side ) return null;
		var pixels = texture.GetPixels();
		if ( pixels == null || pixels.Length != Wide * Side ) return null;
		// Black stays black and white is bright, or it isn't the table
		if ( pixels[0].g > 40 || pixels[pixels.Length - 1].g < 128 ) return null;
		return pixels;
	}

	static Texture Build( Color32[] game )
	{
		float gamma = MgsvItemNumbers.NightGamma;
		// Each step of the new table as a place in the game's: the cell under it, and how far to the next
		var cell = new int[Side];
		var part = new float[Side];
		var level = new float[Side];
		for ( int i = 0; i < Side; i++ )
		{
			level[i] = MathF.Pow( i / (float)( Side - 1 ), 1f / gamma );
			float at = level[i] * ( Side - 1 );
			cell[i] = Math.Min( (int)at, Side - 2 );
			part[i] = at - cell[i];
		}
		// A byte's linear light
		var linear = new float[256];
		for ( int i = 0; i < 256; i++ ) linear[i] = MathF.Pow( i / 255f, gamma );

		var data = new byte[Wide * Side * 4];
		for ( int b = 0; b < Side; b++ )
		{
			for ( int g = 0; g < Side; g++ )
			{
				for ( int r = 0; r < Side; r++ )
				{
					float red = 0f, green = 0f, blue = 0f;
					if ( game == null )
					{
						float light = 0.3f * level[r] + 0.59f * level[g] + 0.11f * level[b];
						red = MathF.Pow( light * light * 0.8f, gamma );
						green = MathF.Pow( light, gamma );
						blue = MathF.Pow( light * light * 0.5f, gamma );
					}
					else
					{
						for ( int k = 0; k < 8; k++ )
						{
							int kr = k & 1, kg = ( k >> 1 ) & 1, kb = k >> 2;
							float weight = ( kr == 1 ? part[r] : 1f - part[r] ) * ( kg == 1 ? part[g] : 1f - part[g] ) * ( kb == 1 ? part[b] : 1f - part[b] );
							if ( weight <= 0f ) continue;
							var pixel = game[( cell[g] + kg ) * Wide + ( cell[b] + kb ) * Side + cell[r] + kr];
							red += weight * linear[pixel.r];
							green += weight * linear[pixel.g];
							blue += weight * linear[pixel.b];
						}
					}
					int to = ( g * Wide + b * Side + r ) * 4;
					data[to] = Eight( red );
					data[to + 1] = Eight( green );
					data[to + 2] = Eight( blue );
					data[to + 3] = (byte)255;
				}
			}
		}
		return Texture.Create( Wide, Side, ImageFormat.RGBA8888 ).WithName( "mgsv_night_table" ).WithData( data ).Finish();
	}

	static byte Eight( float value )
	{
		return (byte)Math.Clamp( (int)( value * 255f + 0.5f ), 0, 255 );
	}
}

/// <summary>
/// The living near a player, outlined on this machine alone: one hidden object's outline lists their renderers, so nothing
/// is added to them. The NVG shows those in sight; with colours for what is behind something, it shows them through walls.
/// </summary>
public sealed class MgsvHeat
{
	readonly string name;
	readonly bool sensed;
	GameObject holder;
	HighlightOutline outline;
	readonly List<GameObject> near = new List<GameObject>();
	RealTimeSince sinceLooked = 100f;

	/// <param name="name">Its hidden object's.</param>
	/// <param name="sensed">The living are sensed, not seen: a stealth camo or a cardboard box doesn't hide a player.</param>
	public MgsvHeat( string name, bool sensed )
	{
		this.name = name;
		this.sensed = sensed;
	}

	/// <summary>
	/// Every frame: the living within <paramref name="metres"/> of him (0: none) with a line and a tint inside it, where
	/// they are seen and where they are behind something (a colour with no alpha: not drawn).
	/// </summary>
	public void Show( Scene scene, GameObject player, float metres, Color line, Color inside, Color lineBehind, Color insideBehind )
	{
		if ( metres <= 0f )
		{
			if ( holder != null ) Remove();
			return;
		}
		if ( holder == null || !holder.IsValid() )
		{
			MgsvLocalObject.Clear( scene, name );
			holder = MgsvLocalObject.Make( scene, name );
			outline = holder.AddComponent<HighlightOutline>();
			outline.OverrideTargets = true;
			outline.Targets = new List<Renderer>();
			outline.Width = MgsvItemNumbers.HeatLine;
			sinceLooked = 100f;
			// Sandbox's camera draws outlines; one that doesn't gets it from here for as long as this is on
			var camera = scene.Camera;
			if ( camera.IsValid() && !camera.GameObject.GetComponentInChildren<Highlight>().IsValid() ) DrawOutlines();
		}
		outline.Color = line;
		outline.InsideColor = inside;
		outline.ObscuredColor = lineBehind;
		outline.InsideObscuredColor = insideBehind;
		var targets = outline.Targets;
		if ( sinceLooked < 0.2f )
		{
			// (gone since it was last looked)
			for ( int i = targets.Count - 1; i >= 0; i-- )
				if ( !targets[i].IsValid() ) targets.RemoveAt( i );
			return;
		}
		sinceLooked = 0;
		targets.Clear();
		MgsvLiving.Near( scene, player, metres * MgsvLiving.Metre, MgsvItemNumbers.HeatMost, sensed, near );
		foreach ( var one in near )
			foreach ( var part in one.GetComponentsInChildren<ModelRenderer>( false ) )
				if ( Drawn( part ) ) targets.Add( part );
	}

	/// <summary>A colour with this much of its light, and as opaque as it was.</summary>
	public static Color Dimmed( Color colour, float light )
	{
		return new Color( colour.r * light, colour.g * light, colour.b * light, colour.a );
	}

	void DrawOutlines()
	{
		var volume = holder.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		holder.AddComponent<Highlight>();
	}

	static bool Drawn( ModelRenderer part )
	{
		if ( !part.IsValid() ) return false;
		var drawn = part.SceneObject;
		return drawn.IsValid() && drawn.RenderingEnabled;
	}

	public void Remove()
	{
		if ( holder != null && holder.IsValid() ) holder.Destroy();
		holder = null;
		outline = null;
		near.Clear();
	}
}

/// <summary>Who lives near a point: other players, Sandbox's NPCs (the mount's soldiers and animals are such), and the mount's horses and creatures.</summary>
public static class MgsvLiving
{
	/// <summary>Inches in a metre.</summary>
	public const float Metre = 39.37f;

	const string Part = "creatures";

	/// <summary>The nearest living within <paramref name="reach"/> inches of a player, himself left out, <paramref name="most"/> at most; those hidden by a camo or a box only if <paramref name="hidden"/>.</summary>
	public static void Near( Scene scene, GameObject player, float reach, int most, bool hidden, List<GameObject> into )
	{
		into.Clear();
		var at = player.WorldPosition;
		foreach ( var other in scene.GetAllComponents<Player>() )
		{
			if ( !other.IsValid() || other.GameObject == player || other.Health <= 0f || ( !hidden && Hidden( other ) ) ) continue;
			Add( other.GameObject, at, reach, into );
		}
		foreach ( var npc in scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
			if ( npc.IsValid() && npc.Health > 0 ) Add( npc.GameObject, at, reach, into );
		if ( MgsvMountTypes.Reachable( Part ) )
		{
			try
			{
				AddCreatures( scene, at, reach, into );
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( Part, e );
			}
		}
		if ( into.Count <= most ) return;
		into.Sort( ( a, b ) => a.WorldPosition.DistanceSquared( at ).CompareTo( b.WorldPosition.DistanceSquared( at ) ) );
		into.RemoveRange( most, into.Count - most );
	}

	/// <summary>The stealth camo hides a player from these eyes too, and so does a cardboard box.</summary>
	static bool Hidden( Player other )
	{
		var items = other.GameObject.GetComponent<MgsvItems>();
		return items.IsValid() && ( items.Cloaked || items.Boxed );
	}

	static void Add( GameObject one, Vector3 at, float reach, List<GameObject> into )
	{
		if ( one.WorldPosition.Distance( at ) <= reach && !into.Contains( one ) ) into.Add( one );
	}

	/// <summary>The mount's that aren't NPCs to Sandbox (these come to their end by being destroyed or falling apart).</summary>
	static void AddCreatures( Scene scene, Vector3 at, float reach, List<GameObject> into )
	{
		foreach ( var horse in scene.GetAllComponents<FoxEngine.Npc.MgsvHorse>() ) Add( horse.GameObject, at, reach, into );
		foreach ( var flyer in scene.GetAllComponents<FoxEngine.Npc.SurviveFlyer>() ) Add( flyer.GameObject, at, reach, into );
		foreach ( var boss in scene.GetAllComponents<FoxEngine.Npc.SurviveBoss>() ) Add( boss.GameObject, at, reach, into );
	}
}

/// <summary>
/// The NVG on its wearer's head, on every machine. It isn't hung from a bone: each frame it is put where the head is, the
/// same way for every kind of body, and stays an object of the player's own, so a body changed or built again takes
/// nothing with it.
/// </summary>
public sealed class MgsvGoggles
{
	const string ModelPath = "mount://mgsvtpp/Assets/tpp/item/thm/Scenes/thm0_main0_def.vmdl";
	const string ObjectName = "MGSV goggles";
	const string ViewerTag = "viewer";
	const string AvatarHead = "head";

	// From the head's joint to the model's origin (inches; +X ahead, Z up). On the game's heads, the game's own places (the
	// item's connection points of men and women). On the avatars' heads ours, fitted offline to their meshes, with the size
	static readonly Vector3 OnMan = new Vector3( 5.43f, 0f, 3.19f );
	static readonly Vector3 OnWoman = new Vector3( 5.12f, 0f, 2.56f );
	static readonly Vector3 OnHuman = new Vector3( 5.13f, 0f, 3.39f );
	static readonly Vector3 OnCitizen = new Vector3( 9.2f, 0f, 6f );
	const float HumanSize = 1.02f, CitizenSize = 1.95f;

	const string Part = "body info";

	GameObject model;
	bool failed;
	// The body last worn on, whether it has the head's bone, and what turns that bone's rest upright
	Model placed;
	bool hasHead;
	Rotation upright;
	Model sexOf;
	bool woman;

	/// <summary>On the head of an MGSV body with its own head.</summary>
	public void OnBody( GameObject player, SkinnedModelRenderer body, bool inside )
	{
		if ( sexOf != body.Model )
		{
			sexOf = body.Model;
			woman = IsWoman( body.Model );
		}
		Wear( player, body, MgsvOwnHead.HeadBone, woman ? OnWoman : OnMan, 1f, inside );
	}

	/// <summary>On the copy of the avatar's head that a uniform wears: <paramref name="offset"/> and <paramref name="size"/> are the copy's on the body.</summary>
	public void OnCopy( GameObject player, SkinnedModelRenderer body, bool human, Vector3 offset, float size, bool inside )
	{
		Wear( player, body, MgsvOwnHead.HeadBone, offset + ( human ? OnHuman : OnCitizen ) * size, ( human ? HumanSize : CitizenSize ) * size, inside );
	}

	/// <summary>On your own avatar.</summary>
	public void OnAvatar( GameObject player, SkinnedModelRenderer citizen, bool inside )
	{
		bool human = MgsvCitizenCopy.IsHuman( citizen.Model );
		Wear( player, citizen, AvatarHead, human ? OnHuman : OnCitizen, human ? HumanSize : CitizenSize, inside );
	}

	void Wear( GameObject player, SkinnedModelRenderer body, string bone, Vector3 offset, float size, bool inside )
	{
		if ( placed != body.Model )
		{
			placed = body.Model;
			int index = MgsvCitizenCopy.BoneOf( placed, bone );
			hasHead = index >= 0;
			if ( hasHead ) upright = placed.GetBoneTransform( index ).Rotation.Inverse;
		}
		global::Transform head;
		// (an avatar without such a bone, the alien's, goes without)
		if ( !hasHead || !body.TryGetBoneTransform( bone, out head ) || !Make( player ) )
		{
			Off();
			return;
		}
		// The avatars' bones rest turned: the place, upright at rest, as the bone sees it
		var local = new global::Transform( upright * offset, upright, size );
		model.WorldTransform = head.ToWorld( local );
		// Not before its wearer's own eyes
		if ( model.Tags.Has( ViewerTag ) != inside )
		{
			if ( inside ) model.Tags.Add( ViewerTag );
			else model.Tags.Remove( ViewerTag );
		}
	}

	bool Make( GameObject player )
	{
		if ( model != null && model.IsValid() ) return true;
		if ( failed ) return false;
		var drawn = Model.Load( ModelPath );
		if ( drawn == null || drawn.IsError )
		{
			failed = true;
			return false;
		}
		ClearOld( player );
		model = new GameObject( player, true, ObjectName );
		model.Flags = model.Flags | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		model.NetworkMode = NetworkMode.Never;
		var renderer = model.AddComponent<ModelRenderer>();
		renderer.Model = drawn;
		return true;
	}

	static bool IsWoman( Model body )
	{
		if ( !MgsvMountTypes.Reachable( Part ) ) return false;
		try
		{
			return AskWoman( body.ResourcePath );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
			return false;
		}
	}

	static bool AskWoman( string body )
	{
		return FoxEngine.Resource.MgsvBodyInfo.Female( body );
	}

	/// <summary>Taken off.</summary>
	public void Off()
	{
		if ( model != null && model.IsValid() ) model.Destroy();
		model = null;
	}

	/// <summary>A pair an earlier copy of this script left on him.</summary>
	public static void ClearOld( GameObject player )
	{
		var old = new List<GameObject>();
		foreach ( var child in player.Children )
			if ( child.IsValid() && child.Name == ObjectName ) old.Add( child );
		foreach ( var child in old ) child.Destroy();
	}
}

/// <summary>
/// The stealth camo's look, on every machine: everything on him (the body, your own head's copy or your avatar and its
/// clothes, what he holds, the arms and gun before his own eyes) drawn with clear glass that bends what is behind it a
/// little, and casting no shadow.
///
/// The glass goes on what each renderer draws (its scene object), never on the renderer: a renderer's own override would be
/// saved and sent with it, and copied to his corpse. The renderer still knows its own materials, so taking the glass off
/// asks it for them again, and a scene object made anew (a respawn, a body change, a gun drawn) never had any.
/// </summary>
public sealed class MgsvCloakLook
{
	Material glass;
	bool on;
	float ripple;
	readonly List<ModelRenderer> covered = new List<ModelRenderer>();
	readonly HashSet<ModelRenderer> seen = new HashSet<ModelRenderer>();

	/// <summary>
	/// Every frame, after everything has moved: hidden or not. <paramref name="except"/> (a box over him, or null) is left as
	/// it is.
	/// </summary>
	public void Show( GameObject player, bool hide, GameObject except )
	{
		if ( !hide )
		{
			if ( on ) Restore();
			return;
		}
		if ( glass == null ) glass = MakeGlass();
		if ( glass == null ) return;
		if ( !on )
		{
			on = true;
			ripple = 1f;
			Bend();
		}
		else if ( ripple > 0f )
		{
			// It shimmers as it comes on, and settles
			ripple = MathF.Max( 0f, ripple - Time.Delta / MgsvItemNumbers.CamoRipple );
			Bend();
		}
		seen.Clear();
		foreach ( var part in player.GetComponentsInChildren<ModelRenderer>( false ) )
		{
			if ( !part.IsValid() || ( except != null && except.IsValid() && except.IsDescendant( part.GameObject ) ) ) continue;
			seen.Add( part );
			var drawn = part.SceneObject;
			if ( !drawn.IsValid() ) continue;
			// (every frame: the renderer puts its own back whenever something of it changes, and the engine makes nothing of
			// the same one set again)
			drawn.SetMaterialOverride( glass );
			if ( drawn.Flags.CastShadows ) drawn.Flags.CastShadows = false;
		}
		// What isn't his any more (a gun put down) shows
		for ( int i = 0; i < covered.Count; i++ )
			if ( !seen.Contains( covered[i] ) ) Uncover( covered[i] );
		covered.Clear();
		covered.AddRange( seen );
	}

	/// <summary>Everything as it was.</summary>
	public void Restore()
	{
		on = false;
		for ( int i = 0; i < covered.Count; i++ ) Uncover( covered[i] );
		covered.Clear();
		seen.Clear();
	}

	/// <summary>All there is on a player as its renderers have it, whatever an earlier copy of this script left.</summary>
	public static void ClearOld( GameObject player )
	{
		foreach ( var part in player.GetComponentsInChildren<ModelRenderer>( true ) ) Uncover( part );
	}

	/// <summary>
	/// A renderer's own materials and shadow again, in the order it sets them itself. (Its overrides by attribute, the avatars'
	/// skins, are kept apart by the engine and were never touched.)
	/// </summary>
	static void Uncover( ModelRenderer part )
	{
		if ( !part.IsValid() ) return;
		var drawn = part.SceneObject;
		if ( !drawn.IsValid() ) return;
		drawn.SetMaterialOverride( null );
		if ( part.MaterialOverride != null ) drawn.SetMaterialOverride( part.MaterialOverride );
		else if ( part.Model != null && part.Model.MaterialGroupCount > 0 ) drawn.SetMaterialGroup( part.MaterialGroup );
		drawn.Flags.CastShadows = part.RenderType != ModelRenderer.ShadowRenderType.Off;
	}

	void Bend()
	{
		glass.Set( "RefractionStrength", MgsvItemNumbers.CamoBend + ripple * ripple * MgsvItemNumbers.CamoRippleBend );
	}

	static Material MakeGlass()
	{
		var made = Material.Create( "mgsv_stealth_camo", "shaders/glass.shader", true );
		if ( made == null || made.IsError ) return null;
		// Its first kind: what is behind, bent by the surface, and nothing of its own but a sheen where it turns away
		made.SetFeature( "F_GLASS_QUALITY", 0 );
		made.SetFeature( "F_DO_NOT_CAST_SHADOWS", 1 );
		made.Set( "Color", Texture.White );
		made.Set( "Normal", Pixel( 128, 128, 255, 255 ) );
		// Roughness, metal, occlusion, transmission
		made.Set( "Rma", Pixel( (int)( MgsvItemNumbers.CamoRough * 255f ), 0, 255, 0 ) );
		float clear = MgsvItemNumbers.CamoClear;
		made.Set( "TintColor", new Vector3( clear, clear, clear ) );
		made.Set( "BlurAmount", 0f );
		return made;
	}

	static Texture Pixel( int r, int g, int b, int a )
	{
		return Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[] { (byte)r, (byte)g, (byte)b, (byte)a } ).Finish();
	}
}
