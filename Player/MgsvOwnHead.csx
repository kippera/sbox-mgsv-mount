//
// Your own head on an MGSV body (a BodyPath of MgsvCharacter.HeadPrefix + a body): the body is worn as any other, but
// as the mount's model of it without a head (MgsvHeadSwitch), and a copy of your Citizen's head (its hair, beard, hat,
// glasses and mask with it) sits on its neck. The copy is made on every machine from that player's own Citizen object,
// which is hidden but still there, dressed; it is never networked or saved.
//
// The copy hangs from the body's head bone object, so it goes and turns with it in the same frame (the look-at, prone, a
// seat, a corpse); it stands in its rest pose without a graph, and only the bones under its head are turned, so its neck
// runs down into the collar as the body's neck does. Being part of the body's object, it is hidden in first person and
// casts its shadow exactly as the body.
//
// An avatar item can put a model in one piece in place of the avatar's whole body (the Skeleton, the Alien, the Zombie):
// no body part of it can be hidden. Its copy is whole, and everything under its neck is shrunk to a speck inside the
// collar, by posing its root bones (their scale goes down to every bone under them that isn't posed itself). So what it
// wears isn't merged onto it, or the hair and the masks' rims that hang on the chest's bones would go down there too: each
// piece is posed by itself, as it would be on the human avatar's copy.
//
// The corpse is Sandbox's, made on every machine from the body's renderer (so of the same headless model), at a moment
// when the player may be gone already: so a second copy of the head is kept ready for it (MgsvHeadKeeper, below).
// Written for Breen (see docs/PLAYER.md).
//

/// <summary>A copy of a player's Citizen, or of its head alone: its renderers with their materials, tints and skin.</summary>
public static class MgsvCitizenCopy
{
	// Sandbox's dresser tags what it hides in first person: hats, hair, faces, glasses, chains, ear and head pieces
	const string HeadwearTag = "firstperson-hidden";

	// A piece not tagged is the head's when it starts no lower than this under the neck's joint (inches). A tagged one may
	// hang lower (a long beard: 7.1 under it), but not this low: that is a costume filed as a hat. And one that ends this
	// near over the head's joint is a necklace (the highest reaches 0.7 over it, the lowest hat, beard or mask 2.4).
	// Checked on the engine's own clothes (193 models for the Citizen, 241 for the human avatar): every one comes out right
	const float NeckReach = 1f;
	const float BeardReach = 15f;
	const float NecklaceTop = 1f;


	/// <summary>The Citizen's body parts under the head, by their body groups' names.</summary>
	static readonly string[] Below = new string[] { "Chest", "Legs", "Hands", "Feet" };

	/// <summary>The local player's Citizen (hidden while they wear a body), or null.</summary>
	public static SkinnedModelRenderer Local()
	{
		var player = Player.FindLocalPlayer();
		if ( !player.IsValid() || !player.Body.IsValid() ) return null;
		return player.Body.GetComponent<SkinnedModelRenderer>( true );
	}

	/// <summary>The dresser of a Citizen (on its object, or the one above), or null.</summary>
	public static Dresser DresserOf( SkinnedModelRenderer citizen )
	{
		var dresser = citizen.GameObject.GetComponent<Dresser>( true );
		if ( !dresser.IsValid() && citizen.GameObject.Parent.IsValid() ) dresser = citizen.GameObject.Parent.GetComponent<Dresser>( true );
		return dresser.IsValid() ? dresser : null;
	}

	/// <summary>What a Citizen wears: the renderers merged onto its bones (not what it holds).</summary>
	public static void Worn( SkinnedModelRenderer citizen, List<SkinnedModelRenderer> into )
	{
		into.Clear();
		foreach ( var worn in citizen.GameObject.GetComponentsInChildren<SkinnedModelRenderer>( true ) )
			if ( worn.IsValid() && worn != citizen && worn.Model != null && worn.BoneMergeTarget == citizen ) into.Add( worn );
	}

	/// <summary>
	/// Copies a Citizen onto an object: its renderer, and each thing it wears on a child merged onto it. With
	/// <paramref name="headOnly"/> only its head: the body parts under it on their empty choice, and only what is worn on
	/// the head. The renderers made are added to <paramref name="made"/> (the body's first).
	/// </summary>
	public static SkinnedModelRenderer Copy( SkinnedModelRenderer from, GameObject onto, bool headOnly, List<SkinnedModelRenderer> made )
	{
		var body = onto.AddComponent<SkinnedModelRenderer>();
		body.CopyFrom( from );
		made.Add( body );
		var dresser = DresserOf( from );
		Skin( from, dresser, body );

		var worn = new List<SkinnedModelRenderer>();
		Worn( from, worn );
		float head = headOnly ? BoneHeight( from.Model, "head" ) : 0f;
		float neck = headOnly ? BoneHeight( from.Model, "neck_0" ) : 0f;
		bool merged = !headOnly || !InOnePiece( from.Model );
		int kept = 0;
		bool costume = false;
		foreach ( var one in worn )
		{
			if ( headOnly && !OnHead( one, head, neck ) )
			{
				// Left out though it reaches over the head: a whole costume, with a head of its own
				if ( one.Model.Bounds.Maxs.z > head + 8f ) costume = true;
				continue;
			}
			kept++;
			var child = new GameObject( onto, true, "worn" );
			child.Flags = child.Flags | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			child.NetworkMode = NetworkMode.Never;
			// Hidden in first person as the piece it copies, whatever the controller hides
			if ( headOnly ) child.Tags.Add( HeadwearTag );
			var copy = child.AddComponent<SkinnedModelRenderer>();
			copy.CopyFrom( one );
			copy.DeformationMode = one.DeformationMode;
			// (on a body shrunk away under its head they are posed by themselves: MgsvOwnHead.Follow)
			if ( merged ) copy.BoneMergeTarget = body;
			else copy.UseAnimGraph = false;
			Skin( from, dresser, copy );
			made.Add( copy );
		}
		if ( headOnly )
		{
			onto.Tags.Add( HeadwearTag );
			foreach ( var name in Below ) Choose( body, name );
			// Its head hidden under something that isn't copied: shown again
			if ( kept == 0 || costume ) ShowHead( from, body );
		}
		return body;
	}

	// The avatars' models whose heads can be shown alone, by path. Only a yes is kept: a no is looked at again each time (a
	// model asked about before it is ready has no parts and no bones yet)
	static readonly HashSet<string> split = new HashSet<string>();
	// The noes told in the log, by path and reason: each once
	static readonly HashSet<string> told = new HashSet<string>();
	// The models in one piece whose bodies didn't shrink when they were posed so, this session
	static readonly HashSet<Model> whole = new HashSet<Model>();

	/// <summary>
	/// Whether an avatar's head can be shown alone: any with a head and a neck bone, whether its body is hidden by its body
	/// parts (the Citizen, the human) or shrunk away (<see cref="InOnePiece"/>).
	/// </summary>
	public static bool CanSplit( Model model )
	{
		if ( model == null )
		{
			Tell( "(none)", "it has no model yet", "" );
			return false;
		}
		if ( whole.Contains( model ) ) return false;
		string path = model.ResourcePath;
		if ( string.IsNullOrEmpty( path ) ) path = "(no path)";
		else if ( split.Contains( path ) ) return true;
		if ( model.IsError )
		{
			Tell( path, "its model didn't load", "" );
			return false;
		}
		string why = null;
		if ( model.BoneCount == 0 ) why = "its model isn't ready (no bones)";
		else if ( BoneHeight( model, "head" ) <= 0f || BoneHeight( model, "neck_0" ) <= 0f ) why = "its model has no head or neck bone where one should be";
		if ( why != null )
		{
			Tell( path, why, Facts( model, path, why ) );
			return false;
		}
		if ( path != "(no path)" ) split.Add( path );
		// (a no told before is taken back, so the log shows how it ended)
		if ( told.Contains( path ) ) Log.Info( "MGSV Player: the avatar's head can be had by itself after all (" + path + ")" );
		return true;
	}

	/// <summary>
	/// Whether a model has no head and chest that can be shown and hidden by themselves: a player model in one piece, which
	/// the dresser puts in place of the avatar's whole body, under the same hat and glasses.
	/// </summary>
	public static bool InOnePiece( Model model )
	{
		return PartOf( model, "Head" ) < 0 || PartOf( model, "Chest" ) < 0;
	}

	/// <summary>Gives up on a model in one piece whose body can't be shrunk away: from now on it can't give its head.</summary>
	public static void Refuse( Model model )
	{
		whole.Add( model );
		string path = model.ResourcePath;
		Tell( string.IsNullOrEmpty( path ) ? "(no path)" : path, "its model is in one piece, and its body didn't shrink away under the head", "" );
	}

	/// <summary>Logs once why an avatar's head can't be had by itself.</summary>
	static void Tell( string path, string why, string facts )
	{
		if ( !told.Add( path + "|" + why ) ) return;
		told.Add( path );
		Log.Info( "MGSV Player: no own head from the avatar " + path + ": " + why + facts );
	}

	/// <summary>What the look at a model found, for the log (nothing when it has been told: it is asked twice a second).</summary>
	static string Facts( Model model, string path, string why )
	{
		if ( told.Contains( path + "|" + why ) ) return "";
		string parts = "";
		foreach ( var part in model.BodyParts ) parts += ( parts == "" ? "" : ", " ) + part.Name + " (" + part.Choices.Count + " choices)";
		return ". Found: body parts " + ( parts == "" ? "none" : parts ) + "; " + model.BoneCount + " bones, head at "
			+ BoneHeight( model, "head" ).ToString( "0.0" ) + ", neck_0 at " + BoneHeight( model, "neck_0" ).ToString( "0.0" );
	}

	/// <summary>Whether this avatar's head can be put on a body (it is there, and its head can be shown alone).</summary>
	public static bool CanGive( SkinnedModelRenderer citizen )
	{
		return citizen.IsValid() && CanSplit( citizen.Model );
	}

	static int PartOf( Model model, string name )
	{
		foreach ( var part in model.BodyParts )
			if ( string.Equals( part.Name, name, StringComparison.OrdinalIgnoreCase ) && part.Choices.Count > 1 ) return part.Index;
		return -1;
	}

	/// <summary>
	/// A body part put on its empty choice: the last one that draws nothing, else the last, as the engine's own clothing
	/// picks it (the human avatar's is in the middle).
	/// </summary>
	static void Choose( SkinnedModelRenderer renderer, string name )
	{
		foreach ( var part in renderer.Model.BodyParts )
		{
			if ( !string.Equals( part.Name, name, StringComparison.OrdinalIgnoreCase ) || part.Choices.Count == 0 ) continue;
			int choice = part.Choices.Count - 1;
			for ( int i = part.Choices.Count - 1; i >= 0; i-- )
				if ( part.Choices[i].Mask == 0 )
				{
					choice = i;
					break;
				}
			renderer.BodyGroups = ( renderer.BodyGroups & ~part.Mask ) | part.Choices[choice].Mask;
			return;
		}
	}

	// The human avatar's heads (the choices have no names to tell them by): its first five are men's, then two women's; and
	// its other parts' choices are a man's, a woman's and the empty one
	const int WomansHead = 5;
	const int WomansPart = 1;

	/// <summary>
	/// The head put back on a copy whose avatar has it hidden (under a costume that isn't copied). Which head it was isn't
	/// to be seen then: the first, or for a woman (by what still shows of the body) the first woman's.
	/// </summary>
	static void ShowHead( SkinnedModelRenderer from, SkinnedModelRenderer copy )
	{
		bool woman = false;
		if ( IsHuman( from.Model ) )
			foreach ( var part in from.Model.BodyParts )
				foreach ( var name in Below )
					if ( string.Equals( part.Name, name, StringComparison.OrdinalIgnoreCase ) && part.Choices.Count > WomansPart
						&& part.Choices[WomansPart].Mask != 0 && ( from.BodyGroups & part.Mask ) == part.Choices[WomansPart].Mask ) woman = true;
		foreach ( var part in copy.Model.BodyParts )
		{
			if ( !string.Equals( part.Name, "Head", StringComparison.OrdinalIgnoreCase ) || part.Choices.Count == 0 ) continue;
			if ( ( copy.BodyGroups & part.Mask ) != 0 ) return;
			int choice = woman && part.Choices.Count > WomansHead && part.Choices[WomansHead].Mask != 0 ? WomansHead : 0;
			while ( choice < part.Choices.Count - 1 && part.Choices[choice].Mask == 0 ) choice++;
			copy.BodyGroups = ( copy.BodyGroups & ~part.Mask ) | part.Choices[choice].Mask;
			return;
		}
	}

	/// <summary>
	/// Whether a worn piece belongs to the head: tagged so by the dresser, or else all of it above the neck's joint. Not a
	/// necklace, nor a costume (<see cref="NecklaceTop"/>, <see cref="BeardReach"/>). By its size alone: the clothing it is
	/// can't be asked (a player's dresser takes its clothes from his connection and lists none, and scripts may not
	/// look clothing up).
	/// </summary>
	static bool OnHead( SkinnedModelRenderer worn, float head, float neck )
	{
		var bounds = worn.Model.Bounds;
		if ( bounds.Maxs.z < head + NecklaceTop ) return false;
		return bounds.Mins.z >= neck - ( worn.GameObject.Tags.Has( HeadwearTag ) ? BeardReach : NeckReach );
	}

	/// <summary>
	/// The human avatar's skin and eyes, which are render attributes (not copied with a renderer): as the dresser sets
	/// them on the body and on everything it wears. The Citizen has none.
	/// </summary>
	static void Skin( SkinnedModelRenderer from, Dresser dresser, SkinnedModelRenderer to )
	{
		if ( dresser == null || !IsHuman( from.Model ) ) return;
		to.Attributes.Set( "skin_age", dresser.ManualAge );
		to.Attributes.Set( "skin_tint", dresser.ManualTint );
		var eyes = Dresser.EyeColorGradient.Evaluate( dresser.EyeColor );
		to.Attributes.Set( "eye_color", new Vector4( eyes.r, eyes.g, eyes.b, 1f ) );
		to.Attributes.Set( "eye_align", Vector2.Zero );
	}

	/// <summary>
	/// Whether this is the human avatar (whose head is a person's size), or a model made on it, and not the Citizen. The
	/// model it is made on can't be asked by a script, so by the skeleton: only the Citizen's has the bone for scarves.
	/// </summary>
	public static bool IsHuman( Model model )
	{
		if ( model == null ) return false;
		if ( model.ResourcePath != null && model.ResourcePath.StartsWith( "models/citizen_human/", StringComparison.OrdinalIgnoreCase ) ) return true;
		return BoneOf( model, "head" ) >= 0 && BoneOf( model, "neck_clothing" ) < 0;
	}

	/// <summary>How high a bone is in a model's rest pose; 0 when it has no such bone.</summary>
	public static float BoneHeight( Model model, string name )
	{
		int bone = BoneOf( model, name );
		return bone < 0 ? 0f : model.GetBoneTransform( bone ).Position.z;
	}

	/// <summary>A model's bone by name (any case), or -1.</summary>
	public static int BoneOf( Model model, string name )
	{
		if ( model == null ) return -1;
		for ( int i = 0; i < model.BoneCount; i++ )
			if ( string.Equals( model.GetBoneName( i ), name, StringComparison.OrdinalIgnoreCase ) ) return i;
		return -1;
	}
}

/// <summary>
/// The mount's switch for a body's own head: the one place that knows its form. It is another model, below the body's
/// path: the same body (bones, clips, body groups, hitboxes; its graph is the body's) with the head and headgear cut off.
/// A mount without it leaves the plain body. So the model is chosen as the body is built, never swapped on it later.
/// </summary>
public static class MgsvHeadSwitch
{
	const string Child = "/headless.vmdl";
	const string Scheme = "mount://";

	// The headless models loaded, and the paths of those that turned out not to be of use, this session
	static readonly Dictionary<string, Model> loaded = new Dictionary<string, Model>( StringComparer.OrdinalIgnoreCase );
	static readonly HashSet<string> unusable = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
	static readonly List<string> said = new List<string>();

	/// <summary>
	/// Whether the installed mount has this body without its head. Asked of the mount's own list each time, which builds
	/// no model (it only looks whether there is one to build).
	/// </summary>
	public static bool Has( string path )
	{
		if ( string.IsNullOrEmpty( path ) || !path.StartsWith( Scheme, StringComparison.OrdinalIgnoreCase ) || unusable.Contains( path ) ) return false;
		int slash = path.IndexOf( '/', Scheme.Length );
		if ( slash < 0 ) return false;
		try
		{
			Sandbox.Mounting.BaseGameMount mount = Sandbox.Mounting.Directory.Get( path.Substring( Scheme.Length, slash - Scheme.Length ) );
			return mount != null && mount.IsMounted && mount.GetByPath( path + Child ) != null;
		}
		catch ( Exception e )
		{
			if ( said.Count == 0 ) Log.Warning( "MGSV Player: couldn't ask the mount for bodies without a head (" + e.Message + ")" );
			said.Add( path );
			return false;
		}
	}

	/// <summary>Whether it has any of these bodies so (asked until one has it).</summary>
	public static bool Any( List<MgsvBody> bodies )
	{
		if ( bodies != null )
			foreach ( var body in bodies )
				if ( Has( body.Model ) ) return true;
		return false;
	}

	/// <summary>The body without its head (built the first time), or null: the mount has none, or it can't carry another.</summary>
	public static Model Load( string path )
	{
		if ( !Has( path ) ) return null;
		var model = Model.Load( path + Child );
		if ( model == null || model.IsError || MgsvCitizenCopy.BoneOf( model, MgsvOwnHead.HeadBone ) < 0 || MgsvCitizenCopy.BoneOf( model, MgsvOwnHead.NeckBone ) < 0 )
		{
			unusable.Add( path );
			Log.Warning( "MGSV Player: " + path + Child + " didn't load, or has no neck to put a head on: that body keeps its own head" );
			return null;
		}
		loaded[path] = model;
		return model;
	}

	/// <summary>Whether a model is one of these bodies without a head.</summary>
	public static bool IsHeadless( Model model )
	{
		return model != null && loaded.ContainsValue( model );
	}
}

/// <summary>One player's own head on one MGSV body (or corpse), on this machine.</summary>
public sealed class MgsvOwnHead
{
	public const string HeadBone = "SKL_004_HEAD";
	public const string NeckBone = "SKL_003_NECK";
	const string ChestBone = "SKL_002_CHEST";

	// Where the head goes and how big it is, measured offline (inches; +X ahead, Z up) on nine of the mount's bodies in
	// their idle: Snake's fatigues, four of Diamond Dogs' staff, a soldier, Ocelot, a woman, a child.
	//
	// The Citizen's head is a cartoon's: 15.1 from its joint to the crown, 12 across (15.7 with the ears) and 13 deep, its
	// neck as wide as its head down to a rim 3 to 4 under the joint. The game's heads have 8 to 9 from joint to crown. At
	// 0.7 it is 8.5 across and 10.6 high: still plainly a Citizen's, on shoulders the size of the game's. It goes down 1.5,
	// for its short neck to reach the collars, and back 0.75. Left at its own width the neck hangs outside the lapels (a
	// third of its rim shows, over the nine bodies); so the bones under the head draw it in to 0.65 about the neck's joint
	// and 0.75 further down, which leaves 3 in 100 of it showing. A closed stand-up collar (the staff's combat gear) still
	// cuts into the chin a little: the head is wider than it.
	const float CitizenScale = 0.7f;
	static readonly Vector3 CitizenOffset = new Vector3( -0.75f, 0f, -1.5f );
	const float CitizenNeckWidth = 0.65f;
	static readonly Vector3 CitizenNeck = new Vector3( 0f, 0f, -0.75f );

	// The human avatar's head is a person's, the size of the game's (8.5 from joint to crown): 1. Its neck leans the other
	// way: its base is 1.4 behind the head's joint, the game's 0.6 ahead of it. So the bones under the head go 1.2 ahead
	// and 0.3 down, and the yoke of skin they carry (9 across at 3 under the joint) is drawn in to 0.75 about the neck's
	// joint; without that it shows through the backs of most of the shirts. (In an open collar the game's own neck skin,
	// which the mount's headless body keeps, shows below it. Drawn in to 0.85 it covers two fifths more of that, but comes
	// through the women's shoulders.)
	const float HumanScale = 1f;
	static readonly Vector3 HumanOffset = new Vector3( 0.3f, 0f, -0.2f );
	const float HumanNeckWidth = 0.75f;
	static readonly Vector3 HumanNeck = new Vector3( 1.2f, 0f, -0.3f );

	// The models in one piece stand on the human avatar's skeleton, so their heads go where its head goes. Of their necks
	// only what the neck bone alone carries is left, so nothing has to be drawn in past the lapels as the human's yoke:
	// - The skeleton: 8.4 from joint to crown, 6.2 wide. Its neck is bare bone, 2 to 3 across, and keeps that size; the
	//   human's shift stands it half an inch behind the middle of the collar, where a spine is. Nothing fills the collar
	//   round it: the ring of the game's own neck skin the mount's headless body keeps is seen there.
	// - The alien: 11.5 to the crown and 11 wide, over any hat. At 0.9 its chin still closes most collars; its neck (5
	//   across) is widened a little, to stand in that ring.
	// - The zombie: 9.4 to the crown, 8 wide, a man's thick neck. At 0.8 it stays inside the collars; wider the edge of
	//   its own shirt, which hangs on its neck bone too, comes out of the women's; narrower the game's skin comes through.
	// Any other is taken as the human.
	const float SkeletonNeckWidth = 1f;
	const float AlienScale = 0.9f;
	static readonly Vector3 AlienOffset = new Vector3( 0.2f, 0f, 0f );
	const float AlienNeckWidth = 1.2f;
	const float ZombieNeckWidth = 0.8f;
	// What is made for the human's face (the NVG's goggles) is this much bigger on the alien's: 5.4 from the middle to the
	// side at its eyes, which are 4.8 over the joint, where his are 3.9 and 3.4
	const float AlienWorn = 1.4f;

	// Where the rest of a body in one piece goes: this far under the neck's joint (inches, in the copy's size), at this
	// scale (its farthest vertex is then 0.3 from there). Not at none: the engine divides by a parent bone's scale
	static readonly Vector3 Pit = new Vector3( 0f, 0f, -2f );
	const float Speck = 0.005f;
	// It has shrunk when the bone farthest from the head has come this near to it, of its distance at rest; given up on
	// when it hasn't on a living wearer in this long (s; a long frame counts as a short one)
	const float ShrunkTo = 0.5f;
	const float ShrinkWait = 5f;
	const float LongFrame = 0.1f;

	// The game's grown men and women have 12.165 from the chest's joint to the neck's (Snake, the staff); a child 9.6, the
	// Skulls 14.6: the head is sized by it
	const float GrownNeck = 12.165f;

	// The Citizen's bones under its head that carry skin of its neck (or long hair, a scarf)
	static readonly string[] NeckBones = new string[] { "neck_0", "neck_clothing", "spine_2", "clavicle_L", "clavicle_R" };

	// How often the Citizen is looked at for new clothes (s): the dresser takes its time, and may dress it again later
	const float LookEvery = 0.5f;

	/// <summary>On top of the measured size and place (test switches of <see cref="MgsvCharacter"/>): times, and inches.</summary>
	public float Scale = 1f;
	public Vector3 Offset = Vector3.Zero;
	/// <summary>The copy's neck turns with the body's neck, not stiffly with the head.</summary>
	public bool NeckBends = true;

	/// <summary>Counts the copies made (the corpse's spare is made again with each).</summary>
	public int Made;

	SkinnedModelRenderer body;
	SkinnedModelRenderer citizen;
	GameObject root;
	// The copy before this one, drawn until this one's neck has been posed (a pose shows from the next frame on)
	GameObject last;
	bool posed;
	readonly List<SkinnedModelRenderer> parts = new List<SkinnedModelRenderer>();
	bool shown = true;
	// Switched on once it hangs from the bone (a spare: once it is on a corpse)
	bool wanted;
	RealTimeSince sinceLooked;

	// The Citizen as it was copied
	Model seenModel;
	ulong seenGroups;
	string seenMaterials;
	Color seenTint;
	float seenSkin;
	bool seenDressing;
	readonly List<SkinnedModelRenderer> seenWorn = new List<SkinnedModelRenderer>();
	readonly List<SkinnedModelRenderer> worn = new List<SkinnedModelRenderer>();

	// The copy's rest: its head's joint and its neck's, and the bones posed (the head first, held at its rest)
	bool human;
	float fitScale = CitizenScale;
	Vector3 fitOffset = CitizenOffset;
	float fitNeckWidth = CitizenNeckWidth;
	Vector3 fitNeck = CitizenNeck;
	float fitWorn = 1f;
	float bodySize = 1f;
	Vector3 restHead;
	Vector3 restNeck;
	readonly List<StringToken> tokens = new List<StringToken>();
	readonly List<global::Transform> rests = new List<global::Transform>();
	readonly List<int> bones = new List<int>();
	int neckBone;
	// Of a model in one piece: the bones that take all of it but the head and the neck away with them (its roots), and the
	// bone to see by that they have
	bool onePiece;
	readonly List<StringToken> roots = new List<StringToken>();
	StringToken farBone;
	float farRest;
	float unshrunk;

	/// <summary>Whether the head is on the body.</summary>
	public bool On => root.IsValid() && body.IsValid();

	/// <summary>
	/// For what is worn on it: a human avatar's or a Citizen's, how far its joint sits from the body's head joint, and its
	/// size (as a face against theirs: the alien's is bigger).
	/// </summary>
	public bool Human => human;
	public Vector3 JointOffset => Off();
	public float Size => Full() * fitWorn;

	/// <summary>
	/// Every frame, for a headless body (<see cref="MgsvHeadSwitch"/>): makes the copy, again when the Citizen has
	/// changed. Whether the head is on it.
	/// </summary>
	public bool Keep( SkinnedModelRenderer onto, SkinnedModelRenderer from )
	{
		if ( body != onto )
		{
			Drop();
			body = onto;
		}
		if ( !body.IsValid() ) return false;
		if ( !from.IsValid() || from.Model == null ) return On;
		if ( citizen != from )
		{
			citizen = from;
			sinceLooked = LookEvery;
		}
		if ( On && sinceLooked < LookEvery ) return true;
		sinceLooked = 0;
		// (one whose head can't be had alone any more: the last copy stays until the body is built with its own head)
		if ( ( On && !Changed() ) || !MgsvCitizenCopy.CanSplit( from.Model ) ) return On;
		Make( body.GameObject, true );
		return true;
	}

	/// <summary>Whether the Citizen isn't as it was copied (and isn't in the middle of being dressed).</summary>
	bool Changed()
	{
		var dresser = MgsvCitizenCopy.DresserOf( citizen );
		// Being dressed now: once that is done it is copied again, whatever it changed (a skin leaves no other sign)
		if ( dresser != null && dresser.IsDressing )
		{
			seenDressing = true;
			return false;
		}
		if ( seenDressing || citizen.Model != seenModel || citizen.BodyGroups != seenGroups || citizen.MaterialGroup != seenMaterials || citizen.Tint != seenTint ) return true;
		if ( SkinOf( dresser ) != seenSkin ) return true;
		MgsvCitizenCopy.Worn( citizen, worn );
		if ( worn.Count != seenWorn.Count ) return true;
		for ( int i = 0; i < worn.Count; i++ )
			if ( worn[i] != seenWorn[i] ) return true;
		return false;
	}

	/// <summary>The human avatar's age, tint and eyes as one number, to see them change.</summary>
	static float SkinOf( Dresser dresser )
	{
		return dresser == null ? 0f : dresser.ManualAge + 7f * dresser.ManualTint + 53f * dresser.EyeColor;
	}

	/// <summary>Makes the copy, in place of the last one, under <paramref name="parent"/>.</summary>
	void Make( GameObject parent, bool enabled )
	{
		if ( last.IsValid() ) last.Destroy();
		last = root;
		posed = false;
		var made = new GameObject( parent, false, "MGSV own head" );
		made.Flags = made.Flags | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		made.NetworkMode = NetworkMode.Never;
		parts.Clear();
		var head = MgsvCitizenCopy.Copy( citizen, made, true, parts );
		// Its rest pose, no graph: nothing but the bones below is moved
		head.UseAnimGraph = false;
		root = made;
		Measure( citizen.Model );
		unshrunk = 0f;

		var dresser = MgsvCitizenCopy.DresserOf( citizen );
		seenModel = citizen.Model;
		seenGroups = citizen.BodyGroups;
		seenMaterials = citizen.MaterialGroup;
		seenTint = citizen.Tint;
		seenSkin = SkinOf( dresser );
		seenDressing = dresser != null && dresser.IsDressing;
		MgsvCitizenCopy.Worn( citizen, seenWorn );
		Made++;

		wanted = enabled;
		Place();
		// Not even in this frame's first person shadow, before its body has shrunk away
		if ( onePiece ) Draw( false );
	}

	void Measure( Model model )
	{
		human = MgsvCitizenCopy.IsHuman( model );
		onePiece = MgsvCitizenCopy.InOnePiece( model );
		Fit( model );
		tokens.Clear();
		rests.Clear();
		bones.Clear();
		roots.Clear();
		int head = MgsvCitizenCopy.BoneOf( model, "head" );
		neckBone = MgsvCitizenCopy.BoneOf( model, "neck_0" );
		restHead = model.GetBoneTransform( head ).Position;
		restNeck = model.GetBoneTransform( neckBone ).Position;
		farRest = 0f;
		foreach ( var bone in model.Bones.AllBones )
		{
			bool posed = bone.Index == head;
			foreach ( var name in NeckBones )
				if ( string.Equals( bone.Name, name, StringComparison.OrdinalIgnoreCase ) ) posed = true;
			if ( onePiece && bone.Index != head && bone.Index != neckBone )
			{
				float far = ( model.GetBoneTransform( bone.Index ).Position - restHead ).Length;
				if ( model.GetBoneParent( bone.Index ) < 0 ) roots.Add( bone.NameToken );
				else if ( far > farRest )
				{
					farRest = far;
					farBone = bone.NameToken;
				}
			}
			if ( !posed ) continue;
			// The head first
			int at = bone.Index == head ? 0 : tokens.Count;
			tokens.Insert( at, bone.NameToken );
			rests.Insert( at, model.GetBoneTransform( bone.Index ) );
			bones.Insert( at, bone.Index );
		}
	}

	/// <summary>The size and place for this head: the Citizen's, the human avatar's, or a known model's in one piece.</summary>
	void Fit( Model model )
	{
		fitScale = human ? HumanScale : CitizenScale;
		fitOffset = human ? HumanOffset : CitizenOffset;
		fitNeckWidth = human ? HumanNeckWidth : CitizenNeckWidth;
		fitNeck = human ? HumanNeck : CitizenNeck;
		fitWorn = 1f;
		if ( !onePiece || !human || model.ResourcePath == null ) return;
		string path = model.ResourcePath;
		if ( path.IndexOf( "skeleton", StringComparison.OrdinalIgnoreCase ) >= 0 ) fitNeckWidth = SkeletonNeckWidth;
		else if ( path.IndexOf( "zombie", StringComparison.OrdinalIgnoreCase ) >= 0 ) fitNeckWidth = ZombieNeckWidth;
		else if ( path.IndexOf( "alien", StringComparison.OrdinalIgnoreCase ) >= 0 )
		{
			fitScale = AlienScale;
			fitOffset = AlienOffset;
			fitNeckWidth = AlienNeckWidth;
			fitWorn = AlienWorn;
		}
	}

	/// <summary>
	/// Hangs the copy from the body's head bone, its own head's joint on that bone (and the offset), the two rests lined
	/// up: both look ahead along +X, and the Fox bones rest unturned, so no turn is needed.
	/// </summary>
	void Place()
	{
		if ( !root.IsValid() || !body.IsValid() ) return;
		var bone = body.GetBoneObject( HeadBone );
		if ( !bone.IsValid() ) return;
		if ( root.Parent != bone )
		{
			root.SetParent( bone, false );
			bodySize = SizeOf( body.Model );
		}
		float scale = Full();
		var place = new global::Transform( Off() - restHead * scale, Rotation.Identity, scale );
		if ( root.LocalTransform != place ) root.LocalTransform = place;
		if ( wanted && !root.Enabled ) root.Enabled = true;
	}

	/// <summary>How far the copy's head joint sits from the body's (inches): the measured offset by the body's size, and the test switch's.</summary>
	Vector3 Off()
	{
		return fitOffset * bodySize + Offset;
	}

	/// <summary>The copy's whole scale: the measured one, by the body's size, by the test switch.</summary>
	float Full()
	{
		float scale = fitScale * bodySize * Scale;
		return scale < 0.05f ? 0.05f : scale;
	}

	/// <summary>A body's size against a grown man's, by the length of its upper spine at rest.</summary>
	static float SizeOf( Model model )
	{
		int neck = MgsvCitizenCopy.BoneOf( model, NeckBone );
		int chest = MgsvCitizenCopy.BoneOf( model, ChestBone );
		if ( neck < 0 || chest < 0 ) return 1f;
		float size = ( model.GetBoneTransform( neck ).Position - model.GetBoneTransform( chest ).Position ).Length / GrownNeck;
		return Math.Clamp( size, 0.6f, 1.4f );
	}

	/// <summary>
	/// Every frame, once the body is animated: the copy's neck turned as the body's neck is, about the body's head joint.
	/// The head itself needs nothing (it hangs from the bone). The bones are in the copy's model space, as your own
	/// look's; the engine takes them on its next animation, so the neck is a frame behind the head.
	/// </summary>
	public void Follow()
	{
		if ( !root.IsValid() || !body.IsValid() || parts.Count == 0 || !parts[0].IsValid() ) return;
		Place();
		// Not drawn before its body has shrunk away (with a bone not there yet, none of this is posed)
		if ( onePiece && !posed ) Draw( false );
		global::Transform head;
		global::Transform neck;
		if ( !body.TryGetBoneTransform( HeadBone, out head ) || !body.TryGetBoneTransform( NeckBone, out neck ) ) return;
		var turn = NeckBends ? head.Rotation.Inverse * neck.Rotation : Rotation.Identity;
		float width = fitNeckWidth;
		float scale = Full();
		var low = fitNeck * ( bodySize / scale );
		// The copy's head sits off the body's head joint, and that offset turns with the head; the neck's turns with the
		// neck, or its base would slide out of the collar as the head tips (looking 35 degrees up, 21 in 100 of the Citizen's
		// neck rim showed then; 7 with the neck's)
		var off = Off() / scale;
		for ( int i = 0; i < tokens.Count; i++ )
		{
			var pose = rests[i];
			bool own = i == 0 || bones[i] == neckBone;
			if ( i > 0 )
			{
				// (under a neck in one piece that is wider than the human's, the rims of what is worn are drawn in as on his)
				float wide = own ? width : Math.Min( width, HumanNeckWidth );
				var from = ( pose.Position - restNeck ) * wide + ( restNeck - restHead ) + low;
				pose = new global::Transform( restHead - off + turn * ( off + from ), turn * pose.Rotation, wide );
			}
			if ( own || !onePiece ) parts[0].TrySetBoneTransform( tokens[i], pose );
			if ( !onePiece ) continue;
			for ( int p = 1; p < parts.Count; p++ )
				if ( parts[p].IsValid() ) parts[p].TrySetBoneTransform( tokens[i], pose );
		}
		bool whole = false;
		if ( onePiece )
		{
			// The rest of a body in one piece, as a speck in the neck
			var pit = new global::Transform( restHead - off + turn * ( off + restNeck - restHead + low + Pit ), turn, Speck );
			foreach ( var one in roots ) parts[0].TrySetBoneTransform( one, pit );
			whole = !Shrunk();
			unshrunk = whole ? unshrunk + Math.Min( Time.Delta, LongFrame ) : 0f;
			// (not for a corpse's, nor the chooser's, whose time runs on while a paused game poses nothing)
			if ( unshrunk > ShrinkWait && body.GetComponentInParent<MgsvCharacter>( true ).IsValid() ) MgsvCitizenCopy.Refuse( seenModel );
		}
		// The first time, the copy before it is drawn once more in its place
		bool wait = whole || ( !posed && last.IsValid() );
		if ( !wait && last.IsValid() ) last.Destroy();
		posed = !whole;
		Draw( shown && !wait );
	}

	/// <summary>
	/// Whether the body of a copy in one piece has gone into its neck, by the pose it is drawn in (a pose set shows from the
	/// next frame on, and a copy that was switched off starts whole again): its farthest bone against its own head.
	/// </summary>
	bool Shrunk()
	{
		if ( farRest <= 0f ) return true;
		global::Transform head;
		global::Transform far;
		if ( !parts[0].TryGetBoneTransform( tokens[0], out head ) || !parts[0].TryGetBoneTransform( farBone, out far ) ) return false;
		// (in the world, where the wearer may have been scaled)
		return ( far.Position - head.Position ).Length < farRest * root.WorldScale.x * ShrunkTo;
	}

	void Draw( bool draw )
	{
		foreach ( var part in parts )
		{
			if ( !part.IsValid() ) continue;
			var model = part.SceneModel;
			if ( model.IsValid() && model.RenderingEnabled != draw ) model.RenderingEnabled = draw;
		}
	}

	/// <summary>Drawn or not, with the body it is on (a vehicle that hides its crew).</summary>
	public void Show( bool show )
	{
		shown = show;
	}

	/// <summary>Takes the head off.</summary>
	public void Drop()
	{
		if ( root.IsValid() ) root.Destroy();
		if ( last.IsValid() ) last.Destroy();
		root = null;
		last = null;
		parts.Clear();
	}

	/// <summary>Another copy of the same Citizen's head, put away (switched off) under <paramref name="holder"/>.</summary>
	public MgsvOwnHead Spare( GameObject holder )
	{
		var spare = new MgsvOwnHead();
		spare.citizen = citizen;
		spare.Scale = Scale;
		spare.Offset = Offset;
		spare.NeckBends = NeckBends;
		spare.Make( holder, false );
		return spare;
	}

	/// <summary>Puts a spare on a corpse (of the same headless body).</summary>
	public void PutOn( SkinnedModelRenderer corpse )
	{
		body = corpse;
		if ( !root.IsValid() ) return;
		// Until the corpse has its bone objects it waits on the corpse itself, switched off
		root.SetParent( corpse.GameObject, false );
		wanted = true;
		Follow();
	}
}

/// <summary>A head kept ready for a player's corpse.</summary>
public sealed class MgsvSpareHead
{
	public GameObject Player;
	public MgsvCharacter Character;
	public Connection Owner;
	public Model Body;
	public Vector3 At;
	public MgsvOwnHead Head;
	public RealTimeSince SinceWorn;
	/// <summary>On a corpse now, or thrown away: a wearer still alive needs another.</summary>
	public bool Gone;
}

/// <summary>
/// On every machine, hidden: the heads for the corpses. Sandbox builds a dead player's corpse on each machine from his
/// body's renderer just before (or in the same moment as) his player object goes, Citizen and all; so while he lives a
/// spare of his head is kept here, switched off, and put on his corpse when it appears. It goes with the corpse.
/// </summary>
public sealed class MgsvHeadKeeper : Component
{
	// A spare whose wearer has gone (or taken the head off) without a corpse is thrown away after this long (s)
	const float WaitForCorpse = 3f;
	// A corpse with no owner on it is the nearest wearer's, within this (inches)
	const float Reach = 200f;

	readonly List<MgsvSpareHead> spares = new List<MgsvSpareHead>();
	readonly List<MgsvOwnHead> corpses = new List<MgsvOwnHead>();
	readonly List<DeathCameraTarget> seen = new List<DeathCameraTarget>();

	/// <summary>This machine's keeper, made if there is none yet (null when <paramref name="make"/> is false).</summary>
	static MgsvHeadKeeper Of( Scene scene, bool make )
	{
		foreach ( var existing in scene.GetAllComponents<MgsvHeadKeeper>() )
			if ( existing.IsValid() ) return existing;
		if ( !make ) return null;
		var go = scene.CreateObject( true );
		go.Name = "MGSV heads";
		go.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		go.NetworkMode = NetworkMode.Never;
		var keeper = go.AddComponent<MgsvHeadKeeper>();
		// The corpses there already aren't of anyone it keeps a head for
		foreach ( var target in scene.GetAllComponents<DeathCameraTarget>() ) keeper.seen.Add( target );
		return keeper;
	}

	/// <summary>
	/// Keeps a spare of this player's head (its object: Breen won't pass a component of another script file), in place of
	/// the last. What is kept (null when it can't be): to be made again once it is <see cref="MgsvSpareHead.Gone"/>.
	/// </summary>
	public static MgsvSpareHead Keep( GameObject player, MgsvOwnHead head, SkinnedModelRenderer body )
	{
		var character = player.GetComponent<MgsvCharacter>();
		if ( !character.IsValid() || !body.IsValid() ) return null;
		var keeper = Of( player.Scene, true );
		MgsvSpareHead spare = null;
		foreach ( var one in keeper.spares )
			if ( one.Player == player ) spare = one;
		if ( spare == null )
		{
			spare = new MgsvSpareHead();
			spare.Player = player;
			keeper.spares.Add( spare );
		}
		else spare.Head.Drop();
		spare.Character = character;
		spare.Owner = player.Network.Owner;
		spare.Body = body.Model;
		spare.At = player.WorldPosition;
		spare.Head = head.Spare( keeper.GameObject );
		spare.SinceWorn = 0;
		return spare;
	}

	/// <summary>Looks for new corpses now (the death camera asks before it takes the mark off this player's own).</summary>
	public static void LookNow( Scene scene )
	{
		var keeper = Of( scene, false );
		if ( keeper != null ) keeper.Look();
	}

	protected override void OnUpdate()
	{
		Look();
		for ( int i = spares.Count - 1; i >= 0; i-- )
		{
			var spare = spares[i];
			if ( spare.Player.IsValid() )
			{
				spare.At = spare.Player.WorldPosition;
				if ( spare.Character.IsValid() && spare.Character.OwnHeadOn ) spare.SinceWorn = 0;
			}
			if ( spare.SinceWorn < WaitForCorpse ) continue;
			spare.Head.Drop();
			spare.Gone = true;
			spares.RemoveAt( i );
		}
	}

	protected override void OnPreRender()
	{
		for ( int i = corpses.Count - 1; i >= 0; i-- )
		{
			// Gone with its corpse
			if ( !corpses[i].On ) corpses.RemoveAt( i );
			else corpses[i].Follow();
		}
	}

	protected override void OnDestroy()
	{
		foreach ( var spare in spares ) spare.Head.Drop();
		spares.Clear();
	}

	/// <summary>Each corpse not seen before that is one of the bodies kept for gets its head.</summary>
	void Look()
	{
		for ( int i = seen.Count - 1; i >= 0; i-- )
			if ( !seen[i].IsValid() ) seen.RemoveAt( i );
		foreach ( var target in Scene.GetAllComponents<DeathCameraTarget>() )
		{
			if ( !target.IsValid() || seen.Contains( target ) ) continue;
			var corpse = target.GetComponent<SkinnedModelRenderer>();
			// Not built yet: looked at again
			if ( !corpse.IsValid() || corpse.Model == null ) continue;
			seen.Add( target );
			var spare = For( target, corpse );
			if ( spare == null ) continue;
			spares.Remove( spare );
			spare.Gone = true;
			spare.Head.PutOn( corpse );
			corpses.Add( spare.Head );
		}
	}

	/// <summary>
	/// Whose corpse this is, of the wearers with this body: its owner's, or with no owner on it (he has left) the nearest's,
	/// first of those whose player is gone. Only a headless body's: one who took his own head off just before he died has
	/// the plain body's corpse, with a head on it already.
	/// </summary>
	MgsvSpareHead For( DeathCameraTarget target, SkinnedModelRenderer corpse )
	{
		if ( !MgsvHeadSwitch.IsHeadless( corpse.Model ) ) return null;
		MgsvSpareHead best = null;
		float nearest = Reach;
		bool gone = false;
		foreach ( var spare in spares )
		{
			if ( spare.Body != corpse.Model ) continue;
			if ( target.Connection != null && spare.Owner != null )
			{
				if ( target.Connection == spare.Owner ) return spare;
				continue;
			}
			float far = ( spare.At - corpse.WorldPosition ).Length;
			bool left = !spare.Player.IsValid();
			if ( far > Reach || ( gone && !left ) || ( gone == left && far > nearest ) ) continue;
			gone = left;
			nearest = far;
			best = spare;
		}
		return best;
	}
}
