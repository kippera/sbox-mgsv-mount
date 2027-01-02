//
// What the used items do (MgsvItems.csx decides when, on the player's own machine):
//
// - Time: the Phantom Cigar makes it run fast, Acceleramin slowly. MgsvClock is the only thing in this addon that touches
//   the scene's time, and it puts it back by itself.
// - The cigar itself: lit, its smoke and its sounds (MgsvSmokeLook, on every machine), and what puts it out: somebody on
//   to him (MgsvAlarm).
// - Pentazemin's steady hand (MgsvSteadyHand), Noctocyanin's sense of the living near (MgsvSense).
// - How the world looks meanwhile (MgsvMood).
//

/// <summary>
/// How fast time runs, while an item changes it. Only the local player's items ask, every frame; only while he plays alone,
/// as each machine keeps its own time and the host's clock would pull a client's back.
///
/// It must never be left changed, so this doesn't trust whoever asked: it is a component of its own, on a hidden object, and
/// when nobody has asked for a quarter of a second (he died, the body came off, a script threw) it puts time back. So it does
/// when it is switched off or destroyed (the scene goes, the addon goes, the scripts are loaded again), and before the
/// world is saved, as Sandbox saves the scene's time with it. What time was before, and what it was set to, stand in the
/// hidden object's own place, not in fields: a script reload forgets fields, and time would stay as it was left.
///
/// Another's change is left alone (Sandbox's photo mode slows time too, and gives back what it found): once ours is over
/// it waits for the number it had set to come back, and puts that right. The hidden object waits for that through a death, a
/// save loaded and a script reload. Photo mode notes the pace once, as it opens, and writes its slider's over it every frame
/// until it closes; so no pace of ours is ever one its slider has (<see cref="OffSlider"/>), and one put right is watched for a
/// moment before it is forgotten.
/// </summary>
public sealed class MgsvClock : Component
{
	const string HolderName = "MGSV clock";
	const float Unasked = 0.25f;

	// The holder's place: X what time ran at before, Y what it was set to, Z how things stand
	const float Rest = 0f, Runs = 1f, GivenUp = 2f, Settles = 3f;
	// How long time must stay as it was before the note of it goes, and the steps of photo mode's slider
	const float SettleTime = 0.25f, SliderStep = 0.05f;

	RealTimeSince sinceAsked = 100f;
	RealTimeSince sinceSettled = 100f;
	// What we had set before what the note has, since time last settled: another may have noted one of them, and give it back
	// yet (forgotten by a script reload)
	readonly List<float> earlier = new List<float>();
	float frame = 1f / 60f;

	/// <summary>This machine's clock in this scene, made if there is none.</summary>
	public static MgsvClock For( Scene scene )
	{
		foreach ( var old in scene.GetAllComponents<MgsvClock>() )
			if ( old.IsValid() ) return old;
		ClearOld( scene );
		// (one that still waits for its number to come back has a clock on it again)
		foreach ( var old in scene.GetAllComponents<MgsvClock>() )
			if ( old.IsValid() ) return old;
		return MgsvLocalObject.Make( scene, HolderName ).AddComponent<MgsvClock>();
	}

	/// <summary>
	/// What an earlier life, or an earlier copy of this script (a reload forgets its fields), left running, put right. Where
	/// another has changed time since, what it was isn't back yet: that object stays, and its clock waits for it.
	/// </summary>
	public static void ClearOld( Scene scene )
	{
		var settled = new List<GameObject>();
		foreach ( var child in scene.Children )
		{
			if ( !child.IsValid() || child.Name != HolderName ) continue;
			var note = child.LocalPosition;
			if ( note.z == Rest || Same( scene.TimeScale, note.y ) || ( note.z == Settles && Same( scene.TimeScale, note.x ) ) )
			{
				if ( note.z != Rest ) scene.TimeScale = note.x;
				child.LocalPosition = Vector3.Zero;
				settled.Add( child );
				continue;
			}
			child.LocalPosition = new Vector3( note.x, note.y, note.z == Settles ? Settles : GivenUp );
			if ( !child.GetComponent<MgsvClock>().IsValid() ) child.AddComponent<MgsvClock>();
		}
		foreach ( var child in settled ) child.Destroy();
	}

	/// <summary>Time to run at this many times what it was, for this frame (1: as it was).</summary>
	public void Ask( float times )
	{
		sinceAsked = 0;
		if ( times == 1f )
		{
			PutBack();
			return;
		}
		var note = LocalPosition;
		float before = note.x;
		if ( note.z != Runs )
		{
			// Ours just given back by another: what was before it still is. Another's still on, or time stopped: theirs
			if ( note.z == Rest )
			{
				before = Scene.TimeScale;
				earlier.Clear();
			}
			else if ( !Ours( note ) && !Same( Scene.TimeScale, before ) ) return;
			if ( before <= 0f || Scene.TimeScale <= 0f ) return;
			// (as it was, but maybe only by photo mode's slider: what we had set can still come back)
			if ( note.z != Rest && Same( Scene.TimeScale, before ) ) earlier.Add( note.y );
		}
		else if ( !Ours( note ) ) return;
		float now = OffSlider( before * times );
		LocalPosition = new Vector3( before, now, Runs );
		Scene.TimeScale = now;
	}

	/// <summary>Time as it was, now.</summary>
	public void PutBack()
	{
		var note = LocalPosition;
		if ( note.z != Runs ) return;
		if ( Ours( note ) ) GiveBack( note );
		else LocalPosition = new Vector3( note.x, note.y, GivenUp );
	}

	/// <summary>Time as it was, the note of it kept until it has stayed so for a moment.</summary>
	void GiveBack( Vector3 note )
	{
		Scene.TimeScale = note.x;
		LocalPosition = new Vector3( note.x, note.y, Settles );
		sinceSettled = 0;
	}

	/// <summary>Whether time runs now at a pace set here.</summary>
	bool Ours( Vector3 note )
	{
		if ( Same( Scene.TimeScale, note.y ) ) return true;
		for ( int i = 0; i < earlier.Count; i++ )
			if ( Same( Scene.TimeScale, earlier[i] ) ) return true;
		return false;
	}

	/// <summary>This pace, moved a hair off any step of photo mode's slider: that one on its slider isn't ours given back.</summary>
	static float OffSlider( float pace )
	{
		float step = MathF.Round( pace / SliderStep ) * SliderStep;
		return MathF.Abs( pace - step ) < 0.001f ? step + 0.0017f : pace;
	}

	/// <summary>
	/// The most times faster time may run at this machine's frame rate: Sandbox takes at most two physics steps a frame, and
	/// anything faster would leave who walks and what falls behind the clock that everything else goes by.
	/// </summary>
	public float Most()
	{
		frame = MathX.Lerp( frame, Math.Clamp( RealTime.Delta, 0.002f, 0.1f ), 0.05f );
		float carried = MgsvItemNumbers.PhysicsSteps * MgsvItemNumbers.PhysicsStep / frame * 0.95f;
		return Math.Clamp( carried, 1f, MgsvItemNumbers.SmokeTime );
	}

	static bool Same( float one, float other )
	{
		return MathF.Abs( one - other ) < 0.0001f;
	}

	protected override void OnUpdate()
	{
		var note = LocalPosition;
		if ( note.z == Runs )
		{
			if ( sinceAsked > Unasked ) PutBack();
		}
		else if ( note.z == Settles && Same( Scene.TimeScale, note.x ) )
		{
			if ( sinceSettled < SettleTime ) return;
			LocalPosition = Vector3.Zero;
			earlier.Clear();
		}
		else if ( note.z != Rest )
		{
			// (settling, and another has set it since: it still has to stay as it was for a moment)
			if ( Ours( note ) ) GiveBack( note );
			else sinceSettled = 0;
		}
	}

	protected override void OnDisabled()
	{
		if ( Scene.IsValid() ) PutBack();
	}
}

/// <summary>
/// The world as it looks under an item: a post-process volume of this machine's own over all of it, faded in and out by the
/// real clock. The camera's own effects are blended over, never changed (as the NVG's view, MgsvNightView).
/// </summary>
public sealed class MgsvMood
{
	readonly string name;
	readonly float saturation, contrast, brightness, edge, bloom;
	GameObject holder;
	PostProcessVolume volume;
	float strength;

	public MgsvMood( string name, float saturation, float contrast, float brightness, float edge, float bloom )
	{
		this.name = name;
		this.saturation = saturation;
		this.contrast = contrast;
		this.brightness = brightness;
		this.edge = edge;
		this.bloom = bloom;
	}

	public void Show( Scene scene, bool on )
	{
		float step = RealTime.Delta / MgsvItemNumbers.MoodFade;
		strength = on ? MathF.Min( 1f, strength + step ) : MathF.Max( 0f, strength - step );
		if ( strength <= 0f && !on )
		{
			if ( holder != null ) Remove();
			return;
		}
		if ( holder == null || !holder.IsValid() ) Make( scene );
		volume.BlendWeight = strength;
	}

	void Make( Scene scene )
	{
		MgsvLocalObject.Clear( scene, name );
		holder = MgsvLocalObject.Make( scene, name );
		volume = holder.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		// Under the NVG's
		volume.Priority = 900;
		volume.BlendWeight = 0f;
		var colours = holder.AddComponent<ColorAdjustments>();
		colours.Saturation = saturation;
		colours.Contrast = contrast;
		colours.Brightness = brightness;
		var dark = holder.AddComponent<Vignette>();
		dark.Color = Color.Black;
		dark.Intensity = edge;
		dark.Roundness = 1f;
		dark.Smoothness = 1f;
		if ( bloom <= 0f ) return;
		var glow = holder.AddComponent<Bloom>();
		glow.Strength = bloom;
		glow.Threshold = 1f;
	}

	public void Remove()
	{
		strength = 0f;
		if ( holder != null && holder.IsValid() ) holder.Destroy();
		holder = null;
	}
}

/// <summary>
/// Noctocyanin: he is aware of who lives near, through walls too, whether he can see them or not; a stealth camo or a
/// cardboard box doesn't hide anybody from it. Only on his machine.
/// </summary>
public sealed class MgsvSense
{
	const string HolderName = "MGSV sense";

	readonly MgsvHeat living = new MgsvHeat( HolderName, true );

	/// <summary>
	/// Every frame: how long it still works (none: off), and whether he looks through the NVG, whose exposure lifts these
	/// colours too. It fades as it wears off.
	/// </summary>
	public void Show( Scene scene, GameObject player, float left, bool night )
	{
		if ( left <= 0f )
		{
			living.Remove();
			return;
		}
		float strong = Math.Clamp( left / MgsvItemNumbers.SenseFade, 0f, 1f );
		float light = night ? MgsvItemNumbers.NightGlow : 1f;
		var line = MgsvHeat.Dimmed( new Color( 1f, 0.62f, 0.2f, 0.9f * strong ), light );
		var inside = MgsvHeat.Dimmed( new Color( 1f, 0.5f, 0.12f, 0.1f * strong ), light );
		// Behind something: fainter, and filled, so a shape shows and not only its edge
		var lineBehind = MgsvHeat.Dimmed( new Color( 1f, 0.62f, 0.2f, 0.6f * strong ), light );
		var insideBehind = MgsvHeat.Dimmed( new Color( 1f, 0.5f, 0.12f, 0.22f * strong ), light );
		living.Show( scene, player, MgsvItemNumbers.SenseMetres, line, inside, lineBehind, insideBehind );
	}

	public void Remove()
	{
		living.Remove();
	}

	public static void ClearOld( Scene scene )
	{
		MgsvLocalObject.Clear( scene, HolderName );
	}
}

/// <summary>
/// Pentazemin: the gun in his hand scatters less (its spread's own multiplier, which players' guns otherwise leave at 1), and
/// the mount's guns sway less before his eyes. Each gun gets its own number back when another is taken in hand, when it
/// wears off, and when he dies. What they were, and what they were set to, stand in the places of two hidden objects of this
/// machine's own (one on the gun, one in the scene) besides the fields here, which a script reload forgets.
/// </summary>
public sealed class MgsvSteadyHand
{
	const string Part = "gun sway";
	const string NoteName = "MGSV steady hand";

	BaseCombatWeapon gun;
	float spreadBefore, spreadSet;
	bool swaying;
	float swayBefore, swaySet;
	// The hidden objects that keep the numbers too: X what it was, Y what it was set to
	GameObject gunNote, swayNote;

	/// <summary>Every frame on his machine: the gun in hand (null for none), and whether the drug works.</summary>
	public void Show( Scene scene, BaseCombatWeapon held, bool steady )
	{
		if ( !steady )
		{
			Restore();
			return;
		}
		if ( gun != null && ( held != gun || !gun.IsValid() ) ) LetGo();
		if ( gun == null && held != null && held.IsValid() )
		{
			gun = held;
			spreadBefore = gun.SpreadScale;
			spreadSet = spreadBefore * MgsvItemNumbers.SteadySpread;
			gunNote = new GameObject( gun.GameObject, true, NoteName );
			gunNote.Flags = gunNote.Flags | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
			gunNote.NetworkMode = NetworkMode.Never;
			gunNote.LocalPosition = new Vector3( spreadBefore, spreadSet, 0f );
			gun.SpreadScale = spreadSet;
		}
		if ( swaying ) return;
		swaying = true;
		swayBefore = Sway();
		swaySet = swayBefore * MgsvItemNumbers.SteadySway;
		if ( swayBefore <= 0f ) return;
		swayNote = MgsvLocalObject.Make( scene, NoteName );
		swayNote.LocalPosition = new Vector3( swayBefore, swaySet, 0f );
		SetSway( swaySet );
	}

	/// <summary>The gun and the sway as they were (unless somebody has changed them since).</summary>
	public void Restore()
	{
		LetGo();
		if ( !swaying ) return;
		swaying = false;
		if ( swayBefore > 0f && Sway() == swaySet ) SetSway( swayBefore );
		if ( swayNote != null && swayNote.IsValid() ) swayNote.Destroy();
		swayNote = null;
	}

	void LetGo()
	{
		if ( gun != null && gun.IsValid() && gun.SpreadScale == spreadSet ) gun.SpreadScale = spreadBefore;
		gun = null;
		if ( gunNote != null && gunNote.IsValid() ) gunNote.Destroy();
		gunNote = null;
	}

	/// <summary>
	/// Our numbers left on his guns and the sway by an earlier copy of this script, put back by its notes (unless somebody
	/// has changed them since).
	/// </summary>
	public static void ClearOld( Scene scene, GameObject player )
	{
		var notes = new List<GameObject>();
		foreach ( var weapon in player.GetComponentsInChildren<BaseCombatWeapon>( true ) )
		{
			if ( !weapon.IsValid() ) continue;
			foreach ( var child in weapon.GameObject.Children )
			{
				if ( !child.IsValid() || child.Name != NoteName ) continue;
				if ( Same( weapon.SpreadScale, child.LocalPosition.y ) ) weapon.SpreadScale = child.LocalPosition.x;
				notes.Add( child );
			}
		}
		foreach ( var child in scene.Children )
		{
			if ( !child.IsValid() || child.Name != NoteName ) continue;
			if ( Same( Sway(), child.LocalPosition.y ) ) SetSway( child.LocalPosition.x );
			notes.Add( child );
		}
		foreach ( var note in notes ) note.Destroy();
	}

	static bool Same( float one, float other )
	{
		return MathF.Abs( one - other ) < 0.00001f;
	}

	/// <summary>How much the mount's guns sway (its console setting mgsv_gun_sway); 0 without the mount.</summary>
	static float Sway()
	{
		if ( !MgsvMountTypes.Reachable( Part ) ) return 0f;
		try
		{
			return ReadSway();
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
			return 0f;
		}
	}

	static void SetSway( float sway )
	{
		if ( !MgsvMountTypes.Reachable( Part ) ) return;
		try
		{
			WriteSway( sway );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
		}
	}

	static float ReadSway()
	{
		return FoxEngine.Npc.MgsvGun.SwayScale;
	}

	static void WriteSway( float sway )
	{
		FoxEngine.Npc.MgsvGun.SwayScale = sway;
	}
}

/// <summary>
/// Whether somebody near is on to him, for the cigar (the game's doesn't work under stress, as when he is spotted). Asked
/// where the NPCs think: on the host, which he is, as the cigar is for playing alone.
///
/// The mount doesn't tell scripts whom a soldier has seen, only that he has seen somebody (his awareness) and that his side is
/// on alert (his phase, 90 s after the last sighting): so any soldier within reach who fights, whoever with, counts. A UAV
/// says whom it tracks, and Sandbox's own fighters whom they see. A hunting animal counts within 30 m.
/// The mount's enums aren't ones a script may name, so they are read as numbers.
/// </summary>
public static class MgsvAlarm
{
	const string Part = "soldiers' alarm";
	const int Spotted = 2, Alert = 3, Tracking = 2, Hunting = 2;
	const float AnimalMetres = 30f;

	public static bool Raised( Scene scene, GameObject player )
	{
		var at = player.WorldPosition;
		float reach = MgsvItemNumbers.AlarmMetres * MgsvLiving.Metre;
		foreach ( var npc in scene.GetAllComponents<Sandbox.Npcs.BaseCombatNpc>() )
		{
			if ( !npc.IsValid() || npc.Health <= 0 || !npc.Senses.IsValid() ) continue;
			foreach ( var seen in npc.Senses.VisibleHostiles )
				if ( seen == player ) return true;
		}
		if ( !MgsvMountTypes.Reachable( Part ) ) return false;
		try
		{
			return AskMount( scene, player, at, reach );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
			return false;
		}
	}

	static bool AskMount( Scene scene, GameObject player, Vector3 at, float reach )
	{
		foreach ( var soldier in scene.GetAllComponents<FoxEngine.Npc.MgsvSoldier>() )
		{
			if ( !soldier.IsValid() || soldier.Health <= 0 || soldier.KnockedOut || !Near( soldier.GameObject, at, reach ) ) continue;
			if ( (int)soldier.Awareness == Spotted || (int)soldier.Phase == Alert ) return true;
		}
		foreach ( var uav in scene.GetAllComponents<FoxEngine.Npc.MgsvUav>() )
			if ( uav.IsValid() && (int)uav.State == Tracking && uav.Target == player ) return true;
		foreach ( var animal in scene.GetAllComponents<FoxEngine.Npc.MgsvAnimal>() )
			if ( animal.IsValid() && (int)animal.State == Hunting && Near( animal.GameObject, at, AnimalMetres * MgsvLiving.Metre ) ) return true;
		return false;
	}

	static bool Near( GameObject one, Vector3 at, float reach )
	{
		return one.WorldPosition.Distance( at ) <= reach;
	}
}

/// <summary>
/// The Phantom Cigar in his fingers, on every machine: lit, a thread of smoke from its tip, a breath of it from his mouth,
/// and the game's sounds, at the times the game's own clips have them (his body plays those at an ordinary pace however
/// fast time runs, so these go by the real clock). The smoke itself runs with time.
/// </summary>
public sealed class MgsvSmokeLook
{
	// The lighting (2.5 s) is faded into the loop from here on, and the loop comes round
	const float LoopFrom = 2.2f, LoopTime = 10.08f;
	// Seconds into each (frames at 60 a second)
	static readonly float[] LightAt = new float[] { 37f / 60f, 42f / 60f, 49f / 60f, 123f / 60f };
	static readonly string[] LightSounds = new string[] { MgsvItemSounds.LighterOut, MgsvItemSounds.LighterOpen, MgsvItemSounds.LighterLit, MgsvItemSounds.CigarDraw };
	static readonly float[] DrawAt = new float[] { 65f / 60f, 336f / 60f, 375f / 60f, 568f / 60f };
	static readonly string[] DrawSounds = new string[] { MgsvItemSounds.CigarLeave, MgsvItemSounds.CigarDraw, MgsvItemSounds.CigarLeave, MgsvItemSounds.CigarDraw };
	static readonly float[] BreathAt = new float[] { 112f / 60f, 412f / 60f };
	// Into putting it away: something of the hand's
	const float AwayAt = 131f / 60f;
	// From the cigar's middle to its lit end (inches along it)
	static readonly Vector3 Tip = new Vector3( 2.11f, 0f, 0f );
	// What goes on until it is put out goes by these names, so a script reload can find it (the thread is an object of the
	// scene's: his id is in its name)
	const string GlowName = "MGSV cigar tip", ThreadName = "MGSV cigar smoke ";

	bool smoking;
	RealTimeSince since;
	float last;
	GameObject glow, thread;
	RealTimeSince sinceMade = 100f;

	/// <summary>
	/// Every frame: whether he smokes, the cigar in his hand (null for none), where his mouth is, and whether this machine
	/// looks out of his eyes (the cigar in his hand isn't drawn then, so nor is what comes from it).
	/// </summary>
	public void Show( Scene scene, GameObject player, bool on, GameObject cigar, global::Transform mouth, bool inside )
	{
		if ( on != smoking )
		{
			smoking = on;
			since = 0;
			last = 0f;
		}
		float now = since;
		bool held = cigar != null && cigar.IsValid();
		if ( on )
		{
			for ( int i = 0; i < LightAt.Length; i++ )
				if ( Passed( LightAt[i], 0f, now ) ) MgsvItemSounds.PlayNear( LightSounds[i], mouth.Position );
			for ( int i = 0; i < DrawAt.Length; i++ )
				if ( Passed( LoopFrom + DrawAt[i], LoopTime, now ) ) MgsvItemSounds.PlayNear( DrawSounds[i], mouth.Position );
			for ( int i = 0; i < BreathAt.Length; i++ )
				if ( Passed( LoopFrom + BreathAt[i], LoopTime, now ) ) MgsvItemEffects.Play( scene, MgsvItemEffects.CigarBreath, mouth );
		}
		else if ( held && Passed( AwayAt, 0f, now ) ) MgsvItemSounds.PlayNear( MgsvItemSounds.LighterOut, mouth.Position );
		last = now;

		if ( !on || !held || inside || now < LightAt[3] )
		{
			PutOut();
			return;
		}
		var tip = cigar.WorldTransform.PointToWorld( Tip );
		if ( sinceMade > 5f )
		{
			// (one that wouldn't load is tried again now and then)
			sinceMade = 0;
			if ( glow == null || !glow.IsValid() )
			{
				glow = MgsvItemEffects.Keep( scene, MgsvItemEffects.CigarLit, new global::Transform( tip, cigar.WorldRotation ), cigar );
				if ( glow != null ) glow.Name = GlowName;
			}
			if ( thread == null || !thread.IsValid() )
			{
				thread = MgsvItemEffects.Keep( scene, MgsvItemEffects.CigarSmoke, new global::Transform( tip ), null );
				if ( thread != null ) thread.Name = ThreadOf( player );
			}
		}
		// Upright whichever way the cigar points
		if ( thread != null && thread.IsValid() ) thread.WorldPosition = tip;
	}

	/// <summary>Whether this moment of the clip (coming again every <paramref name="period"/>, 0 for once) has just come.</summary>
	bool Passed( float at, float period, float now )
	{
		if ( now < at ) return false;
		if ( last < at ) return true;
		return period > 0f && MathF.Floor( ( now - at ) / period ) > MathF.Floor( ( last - at ) / period );
	}

	void PutOut()
	{
		if ( glow != null && glow.IsValid() ) glow.Destroy();
		glow = null;
		// (what smoke there is drifts off)
		if ( thread != null && thread.IsValid() ) MgsvItemEffects.LetGo( thread );
		thread = null;
		sinceMade = 100f;
	}

	static string ThreadOf( GameObject player )
	{
		return ThreadName + player.Id.ToString();
	}

	/// <summary>What an earlier copy of this script left burning on him: it would never go out.</summary>
	public static void ClearOld( Scene scene, GameObject player )
	{
		MgsvLocalObject.Clear( scene, ThreadOf( player ) );
		var old = new List<GameObject>();
		foreach ( var child in player.GetAllObjects( false ) )
			if ( child.IsValid() && child.Name == GlowName ) old.Add( child );
		foreach ( var child in old ) child.Destroy();
	}

	/// <summary>All of it gone.</summary>
	public void Off()
	{
		if ( thread != null && thread.IsValid() ) thread.Destroy();
		thread = null;
		PutOut();
		smoking = false;
	}
}
