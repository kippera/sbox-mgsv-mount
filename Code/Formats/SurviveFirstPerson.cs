using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>
	/// A pose a first-person track passes through, in view space (the eyes at the origin, +X forward, +Y left, +Z up;
	/// inches): where the thing it moves is (<see cref="At"/>), the way its +X points (<see cref="Along"/>) and the way its
	/// -Z faces (<see cref="Facing"/>, made square to <see cref="Along"/>), and how the body under the view turns and
	/// leans for it (<see cref="Twist"/>: degrees about the upright, + to the left, the right shoulder forward;
	/// <see cref="Lean"/>: inches forward). A weapon's track is its grip (its right_hand point; the bow's left_hand
	/// point): +X along the blade, haft or arrow, -Z its edge or striking face (the bow's lower limb), and
	/// <see cref="Slide"/>: how far the left hand has slid up a long handle from its own grip toward the right (inches).
	/// A hand's track is the grip it closes on: +X its thumb, -Z its knuckles.
	/// </summary>
	public readonly struct SurviveFpPose
	{
		public readonly Vector3 At, Along, Facing;
		public readonly float Twist, Lean, Slide;

		public SurviveFpPose( Vector3 at, Vector3 along, Vector3 facing, float twist = 0f, float lean = 0f, float slide = 0f )
		{
			At = at;
			Along = along;
			Facing = facing;
			Twist = twist;
			Lean = lean;
			Slide = slide;
		}

		/// <summary>The same pose moved by <paramref name="move"/> (and the body by <paramref name="twist"/>, <paramref name="lean"/> more).</summary>
		public SurviveFpPose Moved( Vector3 move, float twist = 0f, float lean = 0f ) => new SurviveFpPose( At + move, Along, Facing, Twist + twist, Lean + lean, Slide );

		/// <summary>The same pose turned about its own place by <paramref name="turn"/> (roll, pitch, yaw; degrees, view axes).</summary>
		public SurviveFpPose Turned( Vector3 turn )
		{
			var q = SurviveFirstPerson.Turn( turn );
			return new SurviveFpPose( At, Vector3.Transform( Along, q ), Vector3.Transform( Facing, q ), Twist, Lean, Slide );
		}

		/// <summary>The same pose with the left hand slid <paramref name="slide"/> inches up the handle.</summary>
		public SurviveFpPose Slid( float slide ) => new SurviveFpPose( At, Along, Facing, Twist, Lean, slide );

		/// <summary>The pose as a transform: its place, and the turn taking +X to <see cref="Along"/> and -Z to <see cref="Facing"/>.</summary>
		public BoneTransform Transform => new BoneTransform( At, SurviveFirstPerson.Frame( Along, Facing ) );
	}

	/// <summary>A key of a track: the pose at a frame; <see cref="Pass"/>: moving through it (else coming to rest there).</summary>
	public readonly struct SurviveFpKey
	{
		public readonly int Frame;
		public readonly SurviveFpPose Pose;
		public readonly bool Pass;

		public SurviveFpKey( int frame, SurviveFpPose pose, bool pass = false )
		{
			Frame = frame;
			Pose = pose;
			Pass = pass;
		}
	}

	/// <summary>
	/// One first-person clip: its name and length as the weapons play it, the weapon's track and the free hand's (the
	/// one not on the weapon: a one-handed weapon's left, the bow's string hand), and a breath or a tremble over it when
	/// it loops. <see cref="HitStart"/>-<see cref="HitEnd"/>: a blow's strike (from cocked to through, <see cref="SurviveFpTiming"/>), crossing
	/// the view in it.
	/// </summary>
	public sealed class SurviveFpClip
	{
		public string Name;
		public int Frames;
		public bool Looping;
		public SurviveFpKey[] Weapon = Array.Empty<SurviveFpKey>();
		public SurviveFpKey[] Free;
		public float Breath, Tremble;
		public int HitStart = -1, HitEnd = -1;

		/// <summary>The clip (and its frame) this one starts from where that isn't the usual one (<see cref="SurviveFirstPerson.Neighbours"/>): a chained blow's, the blow before it.</summary>
		public string From;
		public int FromFrame;

		/// <summary>The weapon and right arm frame by frame, for a clip taken from <see cref="SurviveFpMotion"/> instead of keyed (<see cref="Weapon"/>).</summary>
		public SurviveFpMotion.Moment[] Track;

		public override string ToString() => $"{Name} ({Frames} f{( HitStart >= 0 ? $", hit {HitStart}-{HitEnd}" : "" )})";
	}

	/// <summary>
	/// A blow's timing in first person (frames, 60 a second): cocked, crossing the middle of the view (when it lands),
	/// through at the far edge, settled there, the first frame the next blow may follow on, and back at rest (the clip's
	/// end). Ours, not the game's: its third-person clips wind up for 0.3-2.7 s before a blow lands, which in first
	/// person is a wait after every click.
	/// </summary>
	public readonly struct SurviveFpTiming
	{
		public readonly int Cock, Cross, Through, Settle, Next, End;

		public SurviveFpTiming( int cock, int cross, int through, int settle, int next, int end )
		{
			Cock = cock;
			Cross = cross;
			Through = through;
			Settle = settle;
			Next = next;
			End = end;
		}

		public static float Seconds( int frames ) => frames / SurviveClip.FramesPerSecond;
	}

	/// <summary>
	/// A first-person clip baked for a body: each frame's local bone transforms (s&amp;box space, as a model's animation
	/// stores them), the weapon's grip in view on each frame, and how well the arms met their targets.
	/// </summary>
	public sealed class SurviveFpBaked
	{
		public SurviveFpClip Clip;
		public BoneTransform[][] Locals;
		public BoneTransform[] Grip;

		/// <summary>The worst distance (inches) of each hand from where it was to be, over the clip (right, left).</summary>
		public float RightMiss, LeftMiss;

		/// <summary>The most a shoulder was moved toward a hand out of reach (inches), the most a wrist bent and twisted (degrees).</summary>
		public float Slide, Bend, Twist;

		/// <summary>Each wrist's bend on each frame (degrees between the hand's line and the forearm's; right, left).</summary>
		public float[] RightBend, LeftBend;

		/// <summary>Each forearm's twist on each frame (degrees of supination from the bind's palm down; right, left).</summary>
		public float[] RightTwist, LeftTwist;

		/// <summary>Each wrist's sideways bend on each frame (degrees toward the thumb; toward the little finger below 0; right, left).</summary>
		public float[] RightDeviation, LeftDeviation;
	}

	/// <summary>
	/// First-person melee and bow motion for Metal Gear Survive's survivor arms (stage S5), made here, not taken from
	/// the game: the game's melee and bow clips are third-person fighting moves (the weapon cocked beside or behind the
	/// head, the body side-on), which a camera at the eyes sees nothing of. Each kind's clips
	/// are keys of the weapon's grip in view space (<see cref="SurviveFpPose"/>), eased between, on a timing of their own
	/// (<see cref="TimingOf"/>: a blow lands a moment after the click, sweeping the whole view; the game's clips wind up
	/// for 0.3-2.7 s first); the arms
	/// reach for it by two-bone IK from shoulders fixed under the eyes (<see cref="SurviveFpRig"/>): the right hand on
	/// the grip, the left on the weapon's own left_hand point (two-handed, hammer, spear) or on the bow, the free hand on
	/// its own track, the fingers closed as a game clip closes them on a grip. Engine-neutral; the key values were chosen
	/// by eye from offline renders (inferred).
	/// </summary>
	public static class SurviveFirstPerson
	{
		/// <summary>A turn from roll about forward, pitch about left and yaw about up (degrees), applied in that order.</summary>
		public static Quaternion Turn( Vector3 degrees )
		{
			const float Degree = MathF.PI / 180f;
			return Quaternion.Normalize( Quaternion.CreateFromAxisAngle( Vector3.UnitZ, degrees.Z * Degree ) * Quaternion.CreateFromAxisAngle( Vector3.UnitY, degrees.Y * Degree ) * Quaternion.CreateFromAxisAngle( Vector3.UnitX, degrees.X * Degree ) );
		}

		/// <summary>The turn taking +X, +Y, +Z to <paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/> (a right-handed frame).</summary>
		public static Quaternion Basis( Vector3 x, Vector3 y, Vector3 z ) => Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new Matrix4x4(
			x.X, x.Y, x.Z, 0,
			y.X, y.Y, y.Z, 0,
			z.X, z.Y, z.Z, 0,
			0, 0, 0, 1 ) ) );

		/// <summary>The turn taking +X along <paramref name="along"/> and -Z as near <paramref name="facing"/> as square to it allows.</summary>
		public static Quaternion Frame( Vector3 along, Vector3 facing )
		{
			var x = Unit( along, Vector3.UnitX );
			var down = facing - x * Vector3.Dot( facing, x );
			if ( down.LengthSquared() < 1e-6f ) down = Math.Abs( x.Z ) < 0.9f ? -Vector3.UnitZ : Vector3.UnitX;
			var z = -Vector3.Normalize( down );
			return Basis( x, Vector3.Cross( z, x ), z );
		}

		static Vector3 Unit( Vector3 v, Vector3 fallback ) => v.LengthSquared() > 1e-10f ? Vector3.Normalize( v ) : fallback;

		/// <summary>A direction from its parts, made unit length.</summary>
		public static Vector3 D( float x, float y, float z ) => Vector3.Normalize( new Vector3( x, y, z ) );

		static readonly Quaternion RollIn = Quaternion.CreateFromAxisAngle( Vector3.UnitX, -MathF.PI / 2 ), RollOut = Quaternion.CreateFromAxisAngle( Vector3.UnitX, MathF.PI / 2 );

		/// <summary>
		/// A spear's rear hand turned -45° about the haft: an eighth of a turn round from the front hand's (its knuckles
		/// along the haft's -Z), where both wrists bend least across the low guard, the thrusts and the overhand blows
		/// (searched offline; at the front hand's turn or square to it a wrist bent 60-90° in one or the other).
		/// </summary>
		static readonly Quaternion SpearRoll = Quaternion.CreateFromAxisAngle( Vector3.UnitX, -MathF.PI / 4 );

		/// <summary>
		/// Where a weapon's right_hand point sits on the right hand bone: the body's CNP_RIGHT_HAND (3.15 in along the hand,
		/// its +X across the palm), moved into the closed fist for a melee class (<see cref="SurviveGrip.Channel"/>: the
		/// game's point lays the handle on the knuckle joints, inside the fingers' roots), and turned -90° about the
		/// handle's line, so the edge or striking face (the weapon's -Z) lies along the knuckles. The game's clips swing
		/// every class knuckles first (the hand's -Y leads through each hit window), and the models' edges, axe bits and
		/// hammer faces lie along -Z, so the unturned point would strike with the flat (inferred). A spear's rear hand is
		/// turned by <see cref="SpearRoll"/> instead (its round haft has no edge). The handle only ever turns about its own
		/// line in the fist, never slanted across the palm: turned across it, it would leave the fingers' channel (wrists
		/// are eased by the roll about the handle, the hand's place along it and the elbows instead). A hammer's right hand holds <see cref="HandDown"/> further down the handle, by its butt.
		/// </summary>
		public static BoneTransform RightGrip( BoneTransform rightPoint, SurviveArmsKind kind, CharacterGeometry geometry ) =>
			Fist( geometry, true, kind, rightPoint ).Then( new BoneTransform( Vector3.Zero, kind == SurviveArmsKind.Spear ? SpearRoll : RollIn ) ).Then( new BoneTransform( new Vector3( HandDown( kind ), 0f, 0f ), Quaternion.Identity ) );

		/// <summary>
		/// The radius (inches) of the handle each kind's fists close on (<see cref="SurviveGrip"/>): the arms are one model
		/// per class, so one size for every weapon of it, chosen so the fingers lie on the thickest handles of the class
		/// without going into them and no more than 0.6 in off the thinnest (measured by the probe: one-handed 0.55-0.95,
		/// two-handed 0.66-0.96, spears 0.47-0.78, hammers 0.66-1.08, bow risers 0.91-1.14); 0 where no hand closes on one.
		/// </summary>
		public static float HandleRadius( SurviveArmsKind kind ) => kind switch
		{
			SurviveArmsKind.OneHanded => 0.7f,
			SurviveArmsKind.TwoHanded => 0.85f,
			SurviveArmsKind.Spear => 0.62f,
			SurviveArmsKind.Hammer => 0.85f,
			SurviveArmsKind.Bow => 0.9f,
			_ => 0f,
		};

		/// <summary>Whether a kind's right (or left) hand closes on a handle: every melee class's right, a two-handed class's left, the bow's left on its riser.</summary>
		public static bool Holds( SurviveArmsKind kind, bool right ) => right ? ClipsOf( kind ) != null : kind == SurviveArmsKind.Bow || OffGrip.ContainsKey( kind );

		/// <summary>A hand point moved into the fist for a kind's handle (<see cref="SurviveGrip.Channel"/>), where that hand holds one.</summary>
		static BoneTransform Fist( CharacterGeometry geometry, bool right, SurviveArmsKind kind, BoneTransform point )
		{
			if ( geometry == null || !Holds( kind, right ) ) return point;
			var hand = SurviveGrip.Find( geometry, geometry.FindBone( right ? PlayerArms.RightHand : PlayerArms.LeftHand ), right );
			return hand == null ? point : SurviveGrip.Channel( geometry, hand, HandleRadius( kind ), point );
		}

		/// <summary>
		/// How far down a kind's weapon from its right_hand point the right hand holds it (inches): a hammer's well down
		/// the handle, for a long swing, the left below it by the butt (31 in down), as a bat is held (our choice; the game
		/// holds it mid-handle); 0 for the others.
		/// </summary>
		public static float HandDown( SurviveArmsKind kind ) => kind == SurviveArmsKind.Hammer ? 19f : 0f;

		/// <summary>
		/// Where the left hand closes on a grip: CNP_LEFT_HAND (moved into the fist on a two-handed class's handle, as the
		/// right's is) turned as the right's is (mirrored), knuckles along the grip's -Z, thumb along +X.
		/// </summary>
		public static BoneTransform LeftGrip( BoneTransform leftPoint, SurviveArmsKind kind, CharacterGeometry geometry ) => Fist( geometry, false, kind, leftPoint ).Then( new BoneTransform( Vector3.Zero, RollOut ) );

		/// <summary>
		/// The bow's left_hand point on the left hand bone: the riser (the bow's +Z) up the thumb line through the fist and
		/// the arrow (+X) along the knuckles, the bow's back to the back of the hand. Replaces the game's hand rule, which
		/// lays the bow on its side. The riser's middle lies <see cref="BowRiserBack"/> behind the bow's left_hand point (toward
		/// the string), so the bow is set that much forward of the fist's channel, the riser through the fist.
		/// </summary>
		public static BoneTransform BowGrip( BoneTransform leftPoint, CharacterGeometry geometry ) => BowRiser( leftPoint, geometry ).Then( new BoneTransform( new Vector3( BowRiserBack, 0f, 0f ), Quaternion.Identity ) );

		/// <summary>The line the bow's riser runs along through the left fist (its Z), in the left hand bone's space.</summary>
		static BoneTransform BowRiser( BoneTransform leftPoint, CharacterGeometry geometry ) => LeftGrip( leftPoint, SurviveArmsKind.Bow, geometry ).Then( new BoneTransform( Vector3.Zero, Quaternion.CreateFromAxisAngle( Vector3.UnitY, MathF.PI / 2 ) ) );

		/// <summary>How far the middle of a bow's riser lies behind its left_hand point along the arrow (inches; 0.4-0.6 over the bows, measured from their meshes).</summary>
		const float BowRiserBack = 0.5f;

		/// <summary>
		/// Where the left hand holds each two-handed kind before it slides (<see cref="SurviveFpPose.Slide"/>), along the
		/// weapon from its right_hand point (inches; every weapon of a class has its left_hand point there: the two-handed
		/// blades and bats 5.5 in down the handle, a spear's front hand 19.7 up the haft from its rear one). A hammer's left
		/// hand is below its right one, by the butt (<see cref="HandDown"/>). The arms model is one per class, so it's the class's.
		/// </summary>
		public static readonly Dictionary<SurviveArmsKind, Vector3> OffGrip = new Dictionary<SurviveArmsKind, Vector3>
		{
			[SurviveArmsKind.TwoHanded] = new Vector3( -5.51f, 0f, 0f ),
			[SurviveArmsKind.Hammer] = new Vector3( -25f, 0f, 0f ),
			[SurviveArmsKind.Spear] = new Vector3( 19.69f, 0f, 0f ),
		};

		/// <summary>
		/// How close along a handle the left hand may slide to the right (inches, palm to palm): a fist is about 3.5 in wide,
		/// so nearer than this the two hands' meshes pass into each other (our choice, from the probe's hands-apart check).
		/// </summary>
		public const float HandsApart = 4.0f;

		/// <summary>How gradually a sliding hand comes to that stop (inches).</summary>
		const float SoftStop = 1f;

		/// <summary>Where the left hand is on a two-handed kind's weapon (its space, from the right_hand point), slid <paramref name="slide"/> inches toward the right hand, stopping <see cref="HandsApart"/> short of it.</summary>
		public static Vector3 OffHand( SurviveArmsKind kind, float slide )
		{
			if ( !OffGrip.TryGetValue( kind, out var off ) ) return Vector3.Zero;
			var toward = new Vector3( -HandDown( kind ), 0f, 0f ) - off;
			// Eased into the stop (a soft minimum, 1 in wide), so the hand slows to it rather than halting in a frame
			float room = Math.Max( 0f, toward.Length() - HandsApart ), eased = room - SoftStop * MathF.Log( 1f + MathF.Exp( ( room - slide ) / SoftStop ) );
			return toward.LengthSquared() < 1e-6f ? off : off + Vector3.Normalize( toward ) * Math.Clamp( Math.Min( slide, eased + SoftStop * MathF.Log( 2f ) ), 0f, room );
		}

		/// <summary>The game clip (and frame) whose fingers each hand takes for a kind: one where it grips as it does here (right, left).</summary>
		public static (SurviveClip Right, SurviveClip Left) FingerClips( SurviveArmsKind kind ) => kind switch
		{
			SurviveArmsKind.Bow => (SurviveWeaponClips.Bow.Hold, SurviveWeaponClips.Bow.Hold),
			_ => (ClipsOf( kind )?.Idle, ClipsOf( kind )?.Idle),
		};

		/// <summary>A melee kind's game clips (their lengths and hit windows); null for the bow and guns.</summary>
		public static SurviveMeleeClips ClipsOf( SurviveArmsKind kind ) => kind switch
		{
			SurviveArmsKind.OneHanded => SurviveWeaponClips.For( SurviveWeaponClass.OneHanded ),
			SurviveArmsKind.TwoHanded => SurviveWeaponClips.For( SurviveWeaponClass.TwoHanded ),
			SurviveArmsKind.Hammer => SurviveWeaponClips.For( SurviveWeaponClass.Hammer ),
			SurviveArmsKind.Spear => SurviveWeaponClips.For( SurviveWeaponClass.Spear ),
			_ => null,
		};

		/// <summary>
		/// Each melee kind's blows (combo 1-3, then the charged one, which starts already cocked): light weapons land 0.12 s
		/// after the click, a hammer 0.2 s (our choice; see <see cref="SurviveFpTiming"/>).
		/// </summary>
		public static SurviveFpTiming TimingOf( SurviveArmsKind kind, int blow )
		{
			bool charged = blow >= 3;
			return kind switch
			{
				SurviveArmsKind.TwoHanded => charged ? new SurviveFpTiming( 2, 6, 12, 16, 34, 54 ) : new SurviveFpTiming( 4, 9, 15, 19, 32, 56 ),
				SurviveArmsKind.Hammer => charged ? new SurviveFpTiming( 3, 8, 15, 20, 44, 70 ) : new SurviveFpTiming( 5, 12, 19, 24, 42, 72 ),
				SurviveArmsKind.Spear => charged ? new SurviveFpTiming( 2, 6, 9, 11, 28, 28 ) : blow == 2 ? new SurviveFpTiming( 4, 8, 12, 14, 30, 30 ) : new SurviveFpTiming( 4, 7, 9, 11, 24, 24 ),
				_ => charged ? new SurviveFpTiming( 2, 5, 9, 12, 26, 40 ) : new SurviveFpTiming( 3, 7, 11, 14, 24, 42 ),
			};
		}

		/// <summary>Frames a melee kind's charge takes to fill (the weapon is raised in the first of them).</summary>
		public static int ChargeFrames( SurviveArmsKind kind ) => kind switch { SurviveArmsKind.TwoHanded => 32, SurviveArmsKind.Hammer => 40, _ => 24 };

		/// <summary>Frames a melee weapon takes to be drawn (and put away).</summary>
		public static int DrawFrames( SurviveArmsKind kind ) => kind switch { SurviveArmsKind.TwoHanded => 18, SurviveArmsKind.Hammer => 24, SurviveArmsKind.Spear => 18, _ => 14 };

		/// <summary>The spear's blows that thrust along the line of sight; its third combo blow is a sweep.</summary>
		public static readonly string[] Thrusts = { SurviveArms.Names.Combo1, SurviveArms.Names.Combo2, SurviveArms.Names.Charged };

		/// <summary>The spear's thrusts from high up: the rear hand raised over the shoulder.</summary>
		public static readonly string[] Overhand = { SurviveArms.Names.Combo2, SurviveArms.Names.Charged };

		/// <summary>Frames the bow's draw (its readying) keeps of the game's ready clip.</summary>
		const int BowDrawCut = 14;

		/// <summary>Every clip a kind's arms play, by the names the weapons play them by (the idle first: it plays by default).</summary>
		public static List<SurviveFpClip> Clips( SurviveArmsKind kind, SurviveFpMotion motion = null ) => kind switch
		{
			SurviveArmsKind.Bow => BowClips(),
			SurviveArmsKind.OneHanded or SurviveArmsKind.TwoHanded or SurviveArmsKind.Hammer when motion?.Complete == true => SwungClips( kind, motion ),
			SurviveArmsKind.OneHanded or SurviveArmsKind.TwoHanded or SurviveArmsKind.Hammer or SurviveArmsKind.Spear => MeleeClips( kind ),
			_ => new List<SurviveFpClip>(),
		};

		// ---- Tracks

		/// <summary>The pose of a track at a frame: cubic between keys (eased to rest at a key, or moving through one marked to pass).</summary>
		public static SurviveFpPose Sample( SurviveFpKey[] keys, float frame )
		{
			if ( keys == null || keys.Length == 0 ) return new SurviveFpPose( Vector3.Zero, Vector3.UnitX, -Vector3.UnitZ );
			if ( frame <= keys[0].Frame ) return keys[0].Pose;
			if ( frame >= keys[^1].Frame ) return keys[^1].Pose;
			int i = 0;
			while ( i + 1 < keys.Length && keys[i + 1].Frame <= frame ) i++;
			var a = keys[i];
			var b = keys[i + 1];
			float span = Math.Max( 1, b.Frame - a.Frame );
			float t = ( frame - a.Frame ) / span;
			float h00 = 2 * t * t * t - 3 * t * t + 1, h10 = t * t * t - 2 * t * t + t, h01 = -2 * t * t * t + 3 * t * t, h11 = t * t * t - t * t;
			// Tangents (per frame) through a passing key: from its neighbours
			Vector5 Slope( int k )
			{
				if ( !keys[k].Pass || k == 0 || k == keys.Length - 1 ) return default;
				return ( Of( keys[k + 1].Pose ) - Of( keys[k - 1].Pose ) ) * ( 1f / Math.Max( 1, keys[k + 1].Frame - keys[k - 1].Frame ) );
			}
			var va = Slope( i ) * span;
			var vb = Slope( i + 1 ) * span;
			var pa = Of( a.Pose );
			var pb = Of( b.Pose );
			var p = pa * h00 + va * h10 + pb * h01 + vb * h11;
			return new SurviveFpPose( p.At, Unit( p.Along, a.Pose.Along ), Unit( p.Facing, a.Pose.Facing ), p.Twist, p.Lean, p.Slide );
		}

		static Vector5 Of( SurviveFpPose pose ) => new Vector5 { At = pose.At, Along = pose.Along, Facing = pose.Facing, Twist = pose.Twist, Lean = pose.Lean, Slide = pose.Slide };

		/// <summary>A pose's parts as one vector, for the cubic.</summary>
		struct Vector5
		{
			public Vector3 At, Along, Facing;
			public float Twist, Lean, Slide;
			public static Vector5 operator +( Vector5 a, Vector5 b ) => new Vector5 { At = a.At + b.At, Along = a.Along + b.Along, Facing = a.Facing + b.Facing, Twist = a.Twist + b.Twist, Lean = a.Lean + b.Lean, Slide = a.Slide + b.Slide };
			public static Vector5 operator -( Vector5 a, Vector5 b ) => new Vector5 { At = a.At - b.At, Along = a.Along - b.Along, Facing = a.Facing - b.Facing, Twist = a.Twist - b.Twist, Lean = a.Lean - b.Lean, Slide = a.Slide - b.Slide };
			public static Vector5 operator *( Vector5 a, float s ) => new Vector5 { At = a.At * s, Along = a.Along * s, Facing = a.Facing * s, Twist = a.Twist * s, Lean = a.Lean * s, Slide = a.Slide * s };
		}

		/// <summary>A clip's weapon pose at a frame: its track, with its breath or tremble (looping clips: whole cycles over the clip).</summary>
		public static SurviveFpPose WeaponAt( SurviveFpClip clip, int frame )
		{
			var pose = clip.Track != null ? clip.Track[Math.Clamp( frame, 0, clip.Track.Length - 1 )].Grip : Sample( clip.Weapon, frame );
			return pose.Moved( Wobble( clip, frame ) );
		}

		/// <summary>The breath (a slow rise and fall, a little sideways) and tremble (quick, small) at a frame, as cycles that fit the clip.</summary>
		static Vector3 Wobble( SurviveFpClip clip, int frame )
		{
			if ( clip.Breath == 0f && clip.Tremble == 0f || clip.Frames < 2 ) return Vector3.Zero;
			float phase = 2f * MathF.PI * frame / clip.Frames;
			int quick = Math.Max( 3, (int)MathF.Round( clip.Frames / 7f ) );
			return new Vector3( 0f, MathF.Sin( phase ) * 0.3f * clip.Breath, ( 0.5f - 0.5f * MathF.Cos( phase ) ) * clip.Breath )
				+ new Vector3( 0f, MathF.Sin( phase * quick ) * clip.Tremble, MathF.Sin( phase * quick * 2 + 1f ) * clip.Tremble * 0.7f );
		}

		// ---- Baking

		/// <summary>
		/// Bakes a kind's clips for a body: each frame the weapon's grip from its track, the hands on it (or on their own
		/// track), the arms solved to them (<see cref="SurviveFpRig"/>). <paramref name="rightFingers"/> and
		/// <paramref name="leftFingers"/>: game clips whose first frame closes each hand's fingers (<see cref="FingerClips"/>;
		/// null leaves them open). The elbows meet the clips each one follows and leads into (<see cref="Neighbours"/>): the
		/// IK's elbow can settle two ways for the same hands, so a clip solved only forward can end with its elbows far
		/// from where the next clip starts them. With <paramref name="motion"/> the swung weapons (one-handed, two-handed,
		/// hammer) move as s&amp;box's crowbar does; without it (a game other than the sandbox) all are keyed.
		/// </summary>
		public static List<SurviveFpBaked> Bake( SurviveArmsKind kind, CharacterGeometry geometry, BoneTransform rightPoint, BoneTransform leftPoint, AnimationClip rightFingers, AnimationClip leftFingers, SurviveFpMotion motion = null )
		{
			bool bow = kind == SurviveArmsKind.Bow;
			var rightGrip = RightGrip( rightPoint, kind, geometry );
			var leftGrip = LeftGrip( leftPoint, kind, geometry );
			var bowGrip = BowGrip( leftPoint, geometry );
			var bowRiser = BowRiser( leftPoint, geometry );
			// The fists closed on the handle where each holds one (its line in the hand bone's space)
			(Vector3, Vector3, float)? Handle( bool right, BoneTransform grip, Vector3 along ) => Holds( kind, right ) ? (grip.Position, grip.ApplyDirection( along ), HandleRadius( kind )) : null;
			var rig = new SurviveFpRig( geometry, rightFingers, leftFingers, Handle( true, rightGrip, Vector3.UnitX ), bow ? Handle( false, bowRiser, Vector3.UnitZ ) : Handle( false, leftGrip, Vector3.UnitX ) );
			var result = new List<SurviveFpBaked>();
			if ( !rig.Valid ) return result;
			bool twoHands = OffGrip.ContainsKey( kind );
			var clips = Clips( kind, motion );

			// The two hands on a melee weapon in a pose (the left on its own track on a one-handed weapon)
			(BoneTransform Right, BoneTransform Left) Hands( SurviveFpPose pose, BoneTransform? free )
			{
				var grip = pose.Transform;
				var left = twoHands ? grip.Then( new BoneTransform( OffHand( kind, pose.Slide ), Quaternion.Identity ) ).Then( PlayerArms.Inverse( leftGrip ) )
					: ( free ?? grip ).Then( PlayerArms.Inverse( leftGrip ) );
				return (grip.Then( PlayerArms.Inverse( rightGrip ) ), left);
			}

			// Each clip's rolls of the weapon in the hands (Relieve), chosen through the whole clip, from and to those of the
			// clips either side
			var rolls = new Dictionary<string, float[]>( StringComparer.Ordinal );
			float[] RollsOf( SurviveFpClip clip )
			{
				if ( bow ) return null;
				if ( rolls.TryGetValue( clip.Name, out var known ) ) return known;
				// The crowbar's edge leads as it was animated
				if ( clip.Track != null ) return rolls[clip.Name] = new float[clip.Frames];
				var (previous, previousFrame, following) = NeighboursOf( clip );
				float RollAt( string name, int frame )
				{
					if ( clip.Looping || name == null || name == clip.Name || clips.FirstOrDefault( c => c.Name == name ) is not { } other ) return float.NaN;
					var r = RollsOf( other );
					return r[frame < 0 ? r.Length - 1 : Math.Min( frame, r.Length - 1 )];
				}
				float start = RollAt( previous, previousFrame ), end = RollAt( following, 0 );
				var costs = new float[clip.Frames][];
				for ( int f = 0; f < clip.Frames; f++ )
				{
					var led = Leading( kind, clip, f, WeaponAt( clip, f ), out float strike );
					var free = clip.Free != null && clip.Free.Length > 0 ? Sample( clip.Free, f ).Transform : (BoneTransform?)null;
					costs[f] = RollCosts( kind, led, rig, strike, p => Hands( p, free ) );
				}
				return rolls[clip.Name] = Relieve( costs, clip.Looping, start, end );
			}

			// The hands' targets and the body's turn and lean on a frame
			(BoneTransform Right, BoneTransform Left, BoneTransform Grip, float Twist, float Lean) Targets( SurviveFpClip clip, int f )
			{
				var pose = WeaponAt( clip, f );
				var free = clip.Free != null && clip.Free.Length > 0 ? Sample( clip.Free, f ).Transform : (BoneTransform?)null;
				// A taken clip's shoulder and elbow lead the right arm's
				var led = clip.Track != null ? clip.Track[Math.Clamp( f, 0, clip.Track.Length - 1 )] : (SurviveFpMotion.Moment?)null;
				rig.RightShoulder = led?.Shoulder;
				rig.RightElbow = led?.Elbow;
				if ( !bow && led == null ) pose = Rolled( Leading( kind, clip, f, pose, out _ ), RollsOf( clip )[f] );
				var grip = pose.Transform;
				if ( bow ) return (( free ?? grip ).Then( PlayerArms.Inverse( rightGrip ) ), grip.Then( PlayerArms.Inverse( bowGrip ) ), grip, pose.Twist, pose.Lean);
				var (right, left) = Hands( pose, free );
				return (right, left, grip, pose.Twist, pose.Lean);
			}

			// Each clip's elbow swings (right, left): loops first (twice through, keeping the second, so the end hands its
			// start the elbows it began with), then each other clip once the one it leads into is done
			var swivels = new Dictionary<string, (float[] Right, float[] Left)>( StringComparer.Ordinal );
			(float, float) At( string name, int frame ) => name != null && swivels.TryGetValue( name, out var s )
				? (s.Right[frame < 0 ? s.Right.Length - 1 : Math.Min( frame, s.Right.Length - 1 )], s.Left[frame < 0 ? s.Left.Length - 1 : Math.Min( frame, s.Left.Length - 1 )])
				: (float.NaN, float.NaN);
			foreach ( var clip in clips.Where( c => c.Looping ) )
			{
				var r = new float[clip.Frames];
				var l = new float[clip.Frames];
				rig.Reset();
				if ( clip.Track != null )
				{
					// A taken clip's elbow is led there as in its blows
					var costs = Enumerable.Range( 0, clip.Frames ).Select( f => { var t = Targets( clip, f ); return (Right: rig.Swings( 0, t.Right, t.Twist, t.Lean ), Left: rig.Swings( 1, t.Left, t.Twist, t.Lean )); } ).ToArray();
					swivels[clip.Name] = (Path( costs.Select( c => c.Right ).ToArray(), float.NaN, float.NaN, clip.Frames - 1 ), Path( costs.Select( c => c.Left ).ToArray(), float.NaN, float.NaN, clip.Frames - 1 ));
					continue;
				}
				for ( int pass = 0; pass < 2; pass++ )
					for ( int f = 0; f < clip.Frames; f++ )
					{
						var t = Targets( clip, f );
						var solved = rig.Pose( t.Right, t.Left, t.Twist, t.Lean );
						r[f] = solved.RightSwivel;
						l[f] = solved.LeftSwivel;
					}
				swivels[clip.Name] = (Smooth( r, true ), Smooth( l, true ));
			}
			var pending = clips.Where( c => !c.Looping ).ToList();
			while ( pending.Count > 0 )
			{
				var clip = pending.FirstOrDefault( c => NeighboursOf( c ).Next is not { } next || !pending.Any( p => p.Name == next ) ) ?? pending[0];
				pending.Remove( clip );
				var (previous, previousFrame, following) = NeighboursOf( clip );
				var (startRight, startLeft) = At( previous, previousFrame );
				var (endRight, endLeft) = At( following, 0 );
				// The frame from which the hands stay where the clip leaves them (a blow back at the ready): the swings are
				// where the next clip starts them by then
				var last = Targets( clip, clip.Frames - 1 );
				int still = clip.Frames - 1;
				while ( still > 0 && Targets( clip, still - 1 ) is var t && Vector3.Distance( t.Right.Position, last.Right.Position ) < 0.01f && Vector3.Distance( t.Left.Position, last.Left.Position ) < 0.01f ) still--;
				var rightCosts = new float[clip.Frames][];
				var leftCosts = new float[clip.Frames][];
				for ( int f = 0; f < clip.Frames; f++ )
				{
					var t = Targets( clip, f );
					rightCosts[f] = rig.Swings( 0, t.Right, t.Twist, t.Lean );
					leftCosts[f] = rig.Swings( 1, t.Left, t.Twist, t.Lean );
				}
				swivels[clip.Name] = (Smooth( Path( rightCosts, startRight, endRight, still ), false, rightCosts ), Smooth( Path( leftCosts, startLeft, endLeft, still ), false, leftCosts ));
			}

			foreach ( var clip in clips )
			{
				var baked = new SurviveFpBaked { Clip = clip, Locals = new BoneTransform[clip.Frames][], Grip = new BoneTransform[clip.Frames], RightBend = new float[clip.Frames], LeftBend = new float[clip.Frames], RightTwist = new float[clip.Frames], LeftTwist = new float[clip.Frames], RightDeviation = new float[clip.Frames], LeftDeviation = new float[clip.Frames] };
				var (r, l) = swivels[clip.Name];
				for ( int f = 0; f < clip.Frames; f++ )
				{
					var t = Targets( clip, f );
					var solved = rig.Pose( t.Right, t.Left, t.Twist, t.Lean, r[f], l[f] );
					baked.Locals[f] = solved.Locals;
					baked.Grip[f] = t.Grip;
					baked.RightBend[f] = solved.RightBend;
					baked.LeftBend[f] = solved.LeftBend;
					baked.RightTwist[f] = solved.RightTwist;
					baked.LeftTwist[f] = solved.LeftTwist;
					baked.RightDeviation[f] = solved.RightDeviation;
					baked.LeftDeviation[f] = solved.LeftDeviation;
					baked.RightMiss = Math.Max( baked.RightMiss, solved.RightMiss );
					baked.LeftMiss = Math.Max( baked.LeftMiss, solved.LeftMiss );
					baked.Slide = Math.Max( baked.Slide, solved.Slide );
					baked.Bend = Math.Max( baked.Bend, solved.Bend );
					baked.Twist = Math.Max( baked.Twist, solved.Twist );
				}
				result.Add( baked );
			}
			return result;
		}

		/// <summary>
		/// How far (degrees) rolling a weapon's edge off the way it should face costs as much as a wrist bent 60°
		/// (<see cref="Relieve"/>) away from a blow (the authored edge); and through a strike (from 3 frames before the hit
		/// window to 3 into it, where the blow crosses the view; eased in and out over 6 frames), how far it rolls freely
		/// off the way the striking end is moving before that costs (a turn of <c>LeadSoft</c> past it weighs as a wrist bent
		/// 60°), so the edge or face leads where it lands (within the probe's 80°) without bending the wrists past 70°
		/// (a tighter lead did: measured). A spear's thrust leads with its point, so its roll stays free.
		/// </summary>
		const float RollFree = 90f, LeadSlack = 60f, LeadSoft = 40f, RollMost = 110f;

		/// <summary>How much a frame is in a blow's strike (1 in it, easing up to it from the clip's start and off over 6 frames after; 0 away from blows and for the spear).</summary>
		static float StrikeWeight( SurviveArmsKind kind, SurviveFpClip clip, int frame )
		{
			if ( clip.HitStart < 0 || kind == SurviveArmsKind.Spear || kind == SurviveArmsKind.Bow ) return 0f;
			// From none on the first frame (where the clip before left the weapon) to all by the hit, and off again after
			float t = Math.Clamp( frame < clip.HitStart ? frame / (float)clip.HitStart : frame > clip.HitEnd ? 1f - ( frame - clip.HitEnd ) / 6f : 1f, 0f, 1f );
			return t * t * ( 3f - 2f * t );
		}

		/// <summary>The way a weapon's striking end (24 in along it) moves at a frame, across its line (zero when still).</summary>
		static Vector3 Lead( SurviveFpClip clip, int frame )
		{
			SurviveFpPose At( int f ) => WeaponAt( clip, Math.Clamp( f, 0, clip.Frames - 1 ) );
			var pose = At( frame );
			Vector3 End( SurviveFpPose p ) => p.At + Unit( p.Along, Vector3.UnitX ) * 24f;
			var way = End( At( frame + 1 ) ) - End( At( frame - 1 ) );
			var along = Unit( pose.Along, Vector3.UnitX );
			way -= along * Vector3.Dot( way, along );
			return way.LengthSquared() > 1e-4f ? Vector3.Normalize( way ) : Vector3.Zero;
		}

		/// <summary>A pose's edge to roll from: the authored one, turned toward the strike's lead by how much the frame is in the strike.</summary>
		static SurviveFpPose Leading( SurviveArmsKind kind, SurviveFpClip clip, int frame, SurviveFpPose pose, out float strike )
		{
			float w = strike = StrikeWeight( kind, clip, frame );
			if ( w <= 0f ) return pose;
			// The strike's way where it is fastest, not the frame's own (a wind-up still coiling back)
			int fastest = clip.HitStart;
			float most = -1f;
			for ( int f = clip.HitStart; f <= clip.HitEnd; f++ )
			{
				SurviveFpPose a = WeaponAt( clip, Math.Max( 0, f - 1 ) ), b = WeaponAt( clip, f );
				float speed = Vector3.Distance( a.At + a.Along * 24f, b.At + b.Along * 24f );
				if ( speed > most ) { most = speed; fastest = f; }
			}
			var lead = Lead( clip, fastest );
			if ( lead == Vector3.Zero ) return pose;
			var along = Unit( pose.Along, Vector3.UnitX );
			var authored = pose.Facing - along * Vector3.Dot( pose.Facing, along );
			authored = Unit( authored, lead );
			var facing = Unit( authored * ( 1f - w ) + lead * w, lead );
			return new SurviveFpPose( pose.At, pose.Along, facing, pose.Twist, pose.Lean, pose.Slide );
		}

		/// <summary>
		/// What each roll of a melee pose about the weapon's own line costs (every 5° round, from its authored edge): how far
		/// it turns the edge from the way it should face (away from a blow the authored edge, <see cref="RollFree"/>; in a
		/// strike the way it moves, free within <see cref="LeadSlack"/> and soft past it), and how well the hands then hold
		/// it: each hand's target follows the roll (<paramref name="hands"/>, the handle through each fist) and is costed as
		/// the arm solve costs its best elbow swing (<see cref="SurviveFpRig.Comfort"/>: the wrist's bend and the forearm's
		/// turn, the elbow kept below the view), both hands on a two-handed weapon. A wrist is eased this way (the handle
		/// stays square across the palm: a fist doesn't slant on a handle to spare the wrist). <see cref="Relieve"/> picks
		/// a clip's rolls from these. Our choice: the authored edge only says which way it leads.
		/// </summary>
		static float[] RollCosts( SurviveArmsKind kind, SurviveFpPose pose, SurviveFpRig rig, float strike, Func<SurviveFpPose, (BoneTransform Right, BoneTransform Left)> hands )
		{
			var costs = new float[RollSteps];
			var along = Unit( pose.Along, Vector3.UnitX );
			var (rightShoulder, leftShoulder) = rig.Shoulders( pose.Twist, pose.Lean );
			bool both = OffGrip.ContainsKey( kind );
			const float Degree = MathF.PI / 180f;
			for ( int i = 0; i < RollSteps; i++ )
			{
				float roll = RollAngle( i );
				// Never turned past RollMost: the edge stays on its side (a turn near half round flips the hands over)
				if ( kind != SurviveArmsKind.Spear && Math.Abs( roll ) > RollMost * Degree + 1e-4f ) { costs[i] = float.PositiveInfinity; continue; }
				float c = ( 1f - strike ) * SurviveFpRig.Sq( roll / ( RollFree * Degree ) ) + strike * SurviveFpRig.Sq( Math.Max( 0f, Math.Abs( roll ) - LeadSlack * Degree ) / ( LeadSoft * Degree ) );
				var (right, left) = hands( Rolled( pose, roll ) );
				costs[i] = c + rig.Comfort( 0, rightShoulder, right ) + ( both ? rig.Comfort( 1, leftShoulder, left ) : 0f );
			}
			return costs;
		}

		/// <summary>A melee pose's rolls tried (every 5° round), and the roll index <paramref name="i"/> stands for (radians, from -180°).</summary>
		const int RollSteps = 72;
		static float RollAngle( int i ) => ( i * 360f / RollSteps - 180f ) * MathF.PI / 180f;

		/// <summary>A pose turned by <paramref name="roll"/> (radians) about the weapon's own line from its authored edge.</summary>
		static SurviveFpPose Rolled( SurviveFpPose pose, float roll )
		{
			var along = Unit( pose.Along, Vector3.UnitX );
			var facing = pose.Facing - along * Vector3.Dot( pose.Facing, along );
			if ( facing.LengthSquared() < 1e-8f ) return pose;
			facing = Vector3.Normalize( facing );
			var side = Vector3.Cross( along, facing );
			return new SurviveFpPose( pose.At, along, facing * MathF.Cos( roll ) + side * MathF.Sin( roll ), pose.Twist, pose.Lean, pose.Slide );
		}

		/// <summary>How much turning the roll from one frame to the next costs (per <see cref="RollTurn"/> degrees, squared; a wrist bent 60° weighing 1).</summary>
		const float RollWeight = 0.5f, RollTurn = 20f;

		/// <summary>
		/// A clip's rolls (radians) through its frames from each frame's cost of each roll (<see cref="RollCosts"/>): the
		/// least cost over the whole clip with the turns between frames, starting at <paramref name="start"/> and ending at
		/// <paramref name="end"/> where given (the clips either side's), a loop's last frame turning into its first. Chosen
		/// frame by frame, two rolls costing about the same could swap from one frame to the next, flipping the hands over.
		/// </summary>
		static float[] Relieve( float[][] costs, bool loop, float start, float end )
		{
			int n = costs.Length, m = RollSteps;
			var result = new float[n];
			if ( n == 0 ) return result;
			float Turn( float a, float b ) => RollWeight * SurviveFpRig.Sq( WrapAngle( a - b ) / ( RollTurn * MathF.PI / 180f ) );
			float Pin( int i, float at ) => float.IsNaN( at ) ? 0f : 20f * Turn( RollAngle( i ), at );
			// A loop: twice round, the second time's frames kept (its end turned toward its start)
			int length = loop ? 2 * n : n;
			var total = new float[length][];
			var from = new int[length][];
			for ( int k = 0; k < length; k++ )
			{
				int f = k % n;
				total[k] = new float[m];
				from[k] = new int[m];
				for ( int i = 0; i < m; i++ )
				{
					float own = costs[f][i] + ( k == 0 ? Pin( i, start ) : 0f ) + ( k == length - 1 ? Pin( i, end ) : 0f );
					if ( k == 0 ) { total[k][i] = own; continue; }
					float best = float.PositiveInfinity;
					int bestAt = i;
					for ( int j = 0; j < m; j++ )
					{
						float c = total[k - 1][j] + Turn( RollAngle( i ), RollAngle( j ) );
						if ( c < best ) { best = c; bestAt = j; }
					}
					total[k][i] = own + best;
					from[k][i] = bestAt;
				}
			}
			int at = 0;
			for ( int i = 1; i < m; i++ ) if ( total[length - 1][i] < total[length - 1][at] ) at = i;
			for ( int k = length - 1; k >= 0; k-- )
			{
				if ( k >= length - n ) result[k - ( length - n )] = RollAngle( at );
				if ( k > 0 ) at = from[k][at];
			}
			return result;
		}

		/// <summary><see cref="Neighbours"/>, a chained blow following the one before it.</summary>
		static (string Previous, int PreviousFrame, string Next) NeighboursOf( SurviveFpClip clip ) => clip.From != null ? (clip.From, clip.FromFrame, SurviveArms.Names.Idle) : Neighbours( clip.Name );

		/// <summary>
		/// The clip a clip follows (and the frame of it it starts from; -1 the last) and the one it leads into (from its
		/// first frame), as the weapons play them; null where none or it varies.
		/// </summary>
		public static (string Previous, int PreviousFrame, string Next) Neighbours( string clip ) => clip switch
		{
			SurviveArms.Names.Draw => (null, 0, SurviveArms.Names.Idle),
			SurviveArms.Names.Holster => (SurviveArms.Names.Idle, 0, null),
			SurviveArms.Names.ChargeStart => (SurviveArms.Names.Idle, 0, SurviveArms.Names.ChargeHold),
			SurviveArms.Names.ChargeCancel or SurviveArms.Names.Charged or SurviveArms.Names.ChargedStruck => (SurviveArms.Names.ChargeHold, 0, SurviveArms.Names.Idle),
			_ when clip.StartsWith( "combo", StringComparison.Ordinal ) => (SurviveArms.Names.Idle, 0, SurviveArms.Names.Idle),
			SurviveArms.Names.BowDraw => (SurviveArms.Names.Idle, 0, SurviveArms.Names.BowHold),
			SurviveArms.Names.BowRelease => (SurviveArms.Names.BowHold, 0, SurviveArms.Names.BowRecover),
			SurviveArms.Names.BowRecover => (null, 0, SurviveArms.Names.Idle),
			_ => (null, 0, null),
		};

		/// <summary>
		/// How much a turn of the elbow's swing from one frame to the next costs (per <see cref="PathTurn"/>, squared; in the
		/// solve's units, a wrist bent 60° weighing 8): enough that the elbow sweeps round over several frames rather than
		/// jumping, so a frame's best swing can be given up for its neighbours'.
		/// </summary>
		const float PathWeight = 4f, PathTurn = 25f;

		/// <summary>
		/// One elbow's swings through a clip, chosen all at once (the least cost over the clip of each frame's swing,
		/// <see cref="SurviveFpRig.Swings"/>, and the turns between frames): from the swing the clip before left it at
		/// (<paramref name="start"/>, NaN where none) to the one the next clip starts it at (<paramref name="end"/>), there
		/// from <paramref name="still"/> on (where the hands rest at the clip's end). A greedy frame-by-frame solve follows
		/// whichever way the elbow went first and can carry it round the wrong side of the arm through a fast blow,
		/// corkscrewing the forearm; this finds the swing that keeps the wrists easiest across the whole clip.
		/// </summary>
		static float[] Path( float[][] costs, float start, float end, int still )
		{
			int n = costs.Length, m = SurviveFpRig.SwingSteps;
			var result = new float[n];
			if ( n == 0 ) return result;
			// A swing held at a given one: pinned to it, a 5° step off costing as a wrist bent 60°
			float Pin( int i, float at ) => float.IsNaN( at ) ? 0f : 8f * SurviveFpRig.Sq( WrapAngle( SurviveFpRig.SwingAngle( i ) - at ) / ( 5f * MathF.PI / 180f ) );
			var turn = new float[m];
			for ( int k = 0; k < m; k++ ) turn[k] = PathWeight * SurviveFpRig.Sq( WrapAngle( SurviveFpRig.SwingAngle( k ) - SurviveFpRig.SwingAngle( 0 ) ) / ( PathTurn * MathF.PI / 180f ) );
			var total = new float[n][];
			var from = new int[n][];
			for ( int f = 0; f < n; f++ )
			{
				total[f] = new float[m];
				from[f] = new int[m];
				for ( int i = 0; i < m; i++ )
				{
					float own = costs[f][i] + ( f == 0 ? Pin( i, start ) : 0f ) + ( f >= still || f == n - 1 ? Pin( i, end ) : 0f );
					if ( f == 0 ) { total[f][i] = own; continue; }
					float best = float.MaxValue;
					int bestAt = 0;
					for ( int j = 0; j < m; j++ )
					{
						float c = total[f - 1][j] + turn[( i - j + m ) % m];
						if ( c < best ) { best = c; bestAt = j; }
					}
					total[f][i] = own + best;
					from[f][i] = bestAt;
				}
			}
			int at = 0;
			for ( int i = 1; i < m; i++ ) if ( total[n - 1][i] < total[n - 1][at] ) at = i;
			for ( int f = n - 1; f >= 0; f-- )
			{
				result[f] = SurviveFpRig.SwingAngle( at );
				if ( f > 0 ) at = from[f][at];
			}
			// The ends exactly where the clips either side have them
			if ( !float.IsNaN( start ) ) result[0] = start;
			if ( !float.IsNaN( end ) ) for ( int f = Math.Max( 1, still ); f < n; f++ ) result[f] = end;
			return result;
		}

		/// <summary>
		/// An elbow's swings eased from frame to frame (the solve picks them 5° apart, a jerk of an inch at the elbow), a
		/// loop's around its end, another clip's with its first and last frames kept (they meet the clips either side).
		/// With the swings' <paramref name="costs"/> (<see cref="Path"/>'s), a frame is eased only as far as its swing costs
		/// at most <see cref="SmoothSlack"/> more than the one chosen: an arm reaching straight out turns its forearm
		/// fast as the swing goes round (its elbow hardly moving), and easing a fast turn there left a frame in between
		/// with the forearm turned palm out past what it turns.
		/// </summary>
		static float[] Smooth( float[] angles, bool loop, float[][] costs = null )
		{
			var eased = Ease( angles, loop );
			if ( costs == null ) return eased;
			float CostAt( float[] c, float angle )
			{
				float at = ( WrapAngle( angle ) / MathF.PI * 180f + 180f ) / ( 360f / SurviveFpRig.SwingSteps );
				int i = (int)MathF.Floor( at );
				float t = at - i;
				int m = SurviveFpRig.SwingSteps;
				return c[( ( i % m ) + m ) % m] * ( 1f - t ) + c[( ( i + 1 ) % m + m ) % m] * t;
			}
			for ( int f = 0; f < angles.Length; f++ )
			{
				float chosen = CostAt( costs[f], angles[f] ) + SmoothSlack;
				float off = WrapAngle( eased[f] - angles[f] );
				for ( float share = 1f; share > 0f; share -= 0.25f )
					if ( CostAt( costs[f], angles[f] + off * share ) <= chosen || share <= 0.25f )
					{
						eased[f] = CostAt( costs[f], angles[f] + off * share ) <= chosen ? angles[f] + off * share : angles[f];
						break;
					}
			}
			return eased;
		}

		/// <summary>How much more (in the swing's cost) an eased swing may cost than the one <see cref="Path"/> chose.</summary>
		const float SmoothSlack = 60f;

		static float[] Ease( float[] angles, bool loop )
		{
			int n = angles.Length;
			if ( n < 3 ) return angles;
			// Unwrapped, so a swing through ±180° stays one swing
			var a = new float[n];
			a[0] = angles[0];
			for ( int f = 1; f < n; f++ ) a[f] = a[f - 1] + WrapAngle( angles[f] - angles[f - 1] );
			float drift = loop ? WrapAngle( a[0] - a[n - 1] ) - ( a[0] - a[n - 1] ) : 0f;
			var b = new float[n];
			for ( int pass = 0; pass < 6; pass++ )
			{
				for ( int f = 0; f < n; f++ )
				{
					if ( !loop && ( f == 0 || f == n - 1 ) ) { b[f] = a[f]; continue; }
					// A loop's neighbours across its end: shifted by the turns the loop makes
					float prev = f > 0 ? a[f - 1] : a[n - 1] + drift;
					float next = f < n - 1 ? a[f + 1] : a[0] - drift;
					b[f] = 0.25f * prev + 0.5f * a[f] + 0.25f * next;
				}
				( a, b ) = ( b, a );
			}
			return a;
		}

		static float WrapAngle( float a ) { while ( a > MathF.PI ) a -= 2 * MathF.PI; while ( a < -MathF.PI ) a += 2 * MathF.PI; return a; }

		// ---- The clips

		static SurviveFpKey K( int frame, SurviveFpPose pose, bool pass = false ) => new SurviveFpKey( frame, pose, pass );

		static SurviveFpPose P( float x, float y, float z, Vector3 along, Vector3 facing, float twist = 0f, float lean = 0f, float slide = 0f ) => new SurviveFpPose( new Vector3( x, y, z ), along, facing, twist, lean, slide );

		/// <summary>Inches from a spear's rear grip to its point (the class's; its longest are a little over).</summary>
		const float SpearReach = 55f;

		/// <summary>
		/// A spear's pose from its rear (right) hand, its point on the line of sight just under the crosshair
		/// (<paramref name="below"/> inches), wherever the hand is: so it points at the crosshair at rest, drawn back and
		/// driven out. The front hand is <paramref name="apart"/> inches up the haft from the rear one (the haft slides
		/// through it).
		/// </summary>
		static SurviveFpPose Aimed( float x, float y, float z, float twist, float lean, float apart, float below = 2.2f )
		{
			var rear = new Vector3( x, y, z );
			float across = y * y + ( z + below ) * ( z + below );
			var point = new Vector3( x + MathF.Sqrt( Math.Max( 1f, SpearReach * SpearReach - across ) ), 0f, -below );
			return Haft( rear, point - rear, twist, lean, apart );
		}

		/// <summary>A spear's pose from its rear hand along a way, the front hand <paramref name="apart"/> inches up it.</summary>
		static SurviveFpPose Haft( Vector3 rear, Vector3 along, float twist, float lean, float apart ) =>
			new SurviveFpPose( rear, Vector3.Normalize( along ), D( 0f, -1f, 0f ), twist, lean, Math.Max( 0f, OffGrip[SurviveArmsKind.Spear].X - apart ) );

		/// <summary>
		/// A hammer's pose from its right hand (well down the handle, <see cref="HandDown"/>; the left is below it, by the
		/// butt): the handle along <paramref name="along"/>, its face to <paramref name="facing"/>.
		/// </summary>
		static SurviveFpPose Sledge( float x, float y, float z, Vector3 along, Vector3 facing, float twist, float lean ) =>
			new SurviveFpPose( new Vector3( x, y, z ) + along * HandDown( SurviveArmsKind.Hammer ), along, facing, twist, lean );

		/// <summary>
		/// A blow's keys: from <paramref name="start"/> snapped to cocked, whipped through the crossing to the far edge, settled
		/// there (drifting a little on, until the next blow could follow) and brought back to <paramref name="ready"/>,
		/// dipping by <paramref name="dip"/> inches on the way so it passes under the crosshair.
		/// </summary>
		static SurviveFpKey[] Strike( SurviveFpTiming t, SurviveFpPose start, SurviveFpPose ready, SurviveFpPose[] poses, float dip )
		{
			var (cock, cross, through, settled) = (poses[0], poses[1], poses[2], poses[3]);
			var back = new SurviveFpPose( ( settled.At + ready.At ) * 0.5f - new Vector3( 0f, 0f, dip ), Unit( settled.Along + ready.Along, ready.Along ), Unit( settled.Facing + ready.Facing, ready.Facing ),
				( settled.Twist + ready.Twist ) * 0.5f, ( settled.Lean + ready.Lean ) * 0.5f, ( settled.Slide + ready.Slide ) * 0.5f );
			// Straight back, when the next blow only follows from rest
			if ( t.Next >= t.End ) return new[] { K( 0, start ), K( t.Cock, cock ), K( t.Cross, cross, true ), K( t.Through, through, true ), K( t.Settle, settled ), K( ( t.Settle + t.End ) / 2, back, true ), K( t.End, ready ) };
			return new[] { K( 0, start ), K( t.Cock, cock ), K( t.Cross, cross, true ), K( t.Through, through, true ), K( t.Settle, settled ), K( t.Next, settled.Moved( new Vector3( -0.6f, 0f, -0.5f ) ) ),
				K( ( t.Next + t.End ) / 2, back, true ), K( t.End, ready ) };
		}

		/// <summary>
		/// The weapon brought up from below the view into <paramref name="ready"/> (a draw), or taken down out of it (a
		/// holster), through <paramref name="lift"/> (the hands brought into the view before the weapon swings up, so it
		/// never shows without them).
		/// </summary>
		static SurviveFpKey[] Raise( SurviveFpPose ready, SurviveFpPose low, int frames, bool down, SurviveFpPose lift )
		{
			int last = Math.Max( 2, frames - 1 );
			return down
				? new[] { K( 0, ready ), K( last * 11 / 20, lift, true ), K( last, low ) }
				: new[] { K( 0, low ), K( last * 9 / 20, lift, true ), K( last, ready ) };
		}

		/// <summary>One kind's melee poses: ready, below the view and the one it lifts through, the charge held, and each blow's cocked, crossing, through and settled poses.</summary>
		sealed class MeleeStyle
		{
			public SurviveFpPose Ready, Low, Lift, Held, Free;
			public SurviveFpPose[][] Blows = new SurviveFpPose[4][];
			public float Breath = 0.25f, Dip = 3f;
		}

		/// <summary>
		/// The styles. Every swing goes from off one edge of the view, through the middle, off the other: a cut down to the
		/// left, a backhand to the right, then one brought down from overhead; a charged blow the widest. Each blow ends
		/// where the next is cocked from, so a chain runs on from side to side. Drawn by eye, then settled by an offline
		/// search near the drawn poses for where the wrists, forearms and elbows rest best with the edge leading; a thrust's
		/// point stays by the crosshair (<see cref="Aimed"/>'s poses, their hands' turns settled the same way).
		/// </summary>
		static MeleeStyle StyleOf( SurviveArmsKind kind )
		{
			var s = new MeleeStyle();
			// The way each swing's edge leads: down to the left, to the right, straight down
			Vector3 toLeft = D( 0f, 0.85f, -0.5f ), toRight = D( 0f, -1f, -0.1f ), down = D( 0.3f, 0f, -1f );
			switch ( kind )
			{
				case SurviveArmsKind.TwoHanded:
					s.Ready = P( 20f, -7f, -2.5f, D( 0.4f, -0.2f, 0.89f ), D( 1f, 0f, -0.3f ) );
					s.Low = P( 10f, -13.2f, -24.2f, D( 0.1f, -0.9f, -0.3f ), D( 0.66f, -0.38f, -0.65f ), -3.4f, 1.8f );
					s.Lift = P( 18f, -9.5f, -8f, D( 0.05f, -0.78f, 0.62f ), D( 0.96f, 0f, -0.29f ) );
					s.Dip = 4f;
					s.Blows[0] = new[]
					{
						P( 14.96f, -10.59f, -2.85f, D( 0.11f, -0.59f, 0.8f ), D( -0.06f, -0.15f, -0.99f ), -20.1f, -2.1f, 0f ),
						P( 19.79f, -1.7f, -6.09f, D( 0.71f, -0.07f, 0.7f ), D( -0.74f, -0.07f, 0.67f ), 20.7f, 2.2f, 0f ),
						P( 16.16f, 6.7f, -9.24f, D( 0.57f, 0.82f, 0.08f ), D( 0.79f, -0.6f, 0.13f ), 29f, -2.6f, 0f ),
						P( 18.58f, 4.71f, -7.84f, D( 0.5f, 0.83f, -0.24f ), D( 0.52f, 0.34f, -0.79f ), 17.2f, -2.1f, 0f ),
					};
					s.Blows[1] = new[]
					{
						P( 15.61f, 7.11f, -7.06f, D( 0.19f, 0.86f, 0.47f ), D( 0.14f, -0.7f, -0.7f ), 25.2f, -0.3f, 0f ),
						P( 19.32f, 0.69f, -8.28f, D( 0.73f, -0.1f, 0.67f ), D( 0.61f, -0.68f, 0.41f ), -4.4f, 3.5f, 0f ),
						P( 17f, -9.2f, -6.83f, D( 0.59f, -0.74f, 0.33f ), D( -0.04f, 0.9f, 0.43f ), -33f, -1.2f, 0f ),
						P( 20.41f, -9.41f, -6.98f, D( 0.5f, -0.7f, 0.52f ), D( 0.69f, -0.7f, 0.21f ), -11.7f, 0.3f, 0f ),
					};
					s.Blows[2] = new[]
					{
						P( 12.17f, -5.8f, 2.4f, D( -0.34f, -0.36f, 0.87f ), D( 0.43f, 0.11f, -0.89f ), 4.3f, -0.2f, 0f ),
						P( 19.48f, -4.03f, -4.29f, D( 0.6f, 0.33f, 0.73f ), D( -0.32f, -0.37f, 0.87f ), 12.4f, 6.1f, 0f ),
						P( 20.11f, -4.37f, -9.92f, D( 0.82f, 0.56f, -0.12f ), D( 0.06f, 1f, -0.06f ), -7.5f, 3.6f, 0f ),
						P( 20.29f, -3.53f, -6.4f, D( 0.73f, 0.53f, -0.43f ), D( 0.95f, 0f, 0.32f ), -14.6f, 0.7f, 0f ),
					};
					s.Held = P( 17.28f, -9.65f, -2.59f, D( 0.44f, -0.59f, 0.67f ), D( 0.41f, 0.33f, 0.85f ), -30.4f, -2.2f, 0f );
					s.Blows[3] = new[]
					{
						P( 13.35f, -11.53f, 0.66f, D( 0.03f, -0.72f, 0.69f ), D( 0.45f, 0.89f, 0f ), -41.6f, -1.5f, 0f ),
						P( 19.04f, -1.95f, -6.15f, D( 0.71f, 0.09f, 0.69f ), D( 0f, 0.83f, -0.56f ), 12.6f, 1.5f, 0f ),
						P( 18.77f, 10.21f, -9.01f, D( 0.74f, 0.66f, -0.1f ), D( 0.83f, -0.37f, -0.43f ), 48.2f, -1.4f, 0f ),
						P( 20.75f, 6.04f, -5.66f, D( 0.6f, 0.74f, -0.3f ), D( 0.79f, 0.59f, -0.18f ), 24.2f, 0.5f, 0f ),
					};
					break;
				case SurviveArmsKind.Hammer:
					// Both hands by the butt, the head swinging 50 in out from them
					s.Ready = P( 31.08f, -12.07f, 5.64f, D( 0.67f, -0.35f, 0.65f ), D( 0.6f, 0.71f, -0.37f ), -7f, 0.8f, 0f );
					s.Low = Sledge( 12f, -9f, -22f, D( 0.67f, -0.37f, -0.65f ), D( 0.35f, -0.07f, 0.93f ), -28f, 1f );
					s.Lift = Sledge( 18f, -6.5f, -9f, D( 0.6f, -0.62f, -0.5f ), D( 0.69f, 0.57f, 0.45f ), -18f, 1f );
					s.Breath = 0.35f;
					s.Dip = 3f;
					s.Blows[0] = new[]
					{
						P( 23.48f, -20.33f, 10.83f, D( 0.52f, -0.5f, 0.69f ), D( 0f, -0.9f, -0.44f ), -21.7f, -4f, 0f ),
						P( 34.49f, -2.23f, 3.71f, D( 0.69f, 0f, 0.72f ), D( 0.41f, -0.91f, -0.02f ), 8.5f, 5.9f, 0f ),
						P( 27.17f, 17.34f, -13.25f, D( 0.24f, 0.94f, -0.25f ), D( 0.36f, -0.87f, -0.32f ), 9f, 3.3f, 0f ),
						P( 32.14f, 14.81f, -11.98f, D( 0.64f, 0.74f, -0.21f ), D( 0.59f, 0.09f, -0.81f ), -2.2f, -3.5f, 0f ),
					};
					s.Blows[1] = new[]
					{
						P( 25.44f, 21.25f, -1.66f, D( 0.43f, 0.86f, 0.28f ), D( 0.94f, -0.27f, 0.22f ), 19.2f, -2.9f, 0f ),
						P( 35.28f, -0.53f, 3.06f, D( 0.84f, 0.17f, 0.52f ), D( -0.14f, -0.96f, -0.26f ), -7.1f, 2.4f, 0f ),
						P( 27.52f, -22.91f, -2.21f, D( 0.51f, -0.78f, 0.37f ), D( -0.12f, -0.84f, -0.53f ), -56.5f, -0.4f, 0f ),
						P( 30.72f, -19.84f, -0.54f, D( 0.95f, -0.32f, 0.03f ), D( -0.08f, 0.69f, 0.72f ), -14.7f, 0.5f, 0f ),
					};
					s.Blows[2] = new[]
					{
						P( 18.89f, -9.59f, 17.72f, D( 0.1f, -0.21f, 0.97f ), D( 0.95f, 0.28f, 0.11f ), -10.3f, -1.3f, 0f ),
						P( 34.74f, -2.76f, 7.28f, D( 0.6f, -0.1f, 0.79f ), D( -0.99f, 0.13f, 0.03f ), 12.5f, 4.6f, 0f ),
						P( 36.21f, 3.09f, -16.72f, D( 0.6f, 0.66f, -0.45f ), D( 0.65f, -0.69f, -0.31f ), -4.6f, 10.9f, 0f ),
						P( 35.46f, 3.05f, -14.63f, D( 0.79f, 0.35f, -0.5f ), D( 0.74f, 0.14f, 0.66f ), -0.9f, 4.9f, 0f ),
					};
					s.Held = P( 28.53f, -15.16f, 7.1f, D( 0.69f, -0.33f, 0.64f ), D( -0.67f, 0.55f, -0.5f ), -23.1f, -0.5f, 0f );
					s.Blows[3] = new[]
					{
						P( 17.57f, -15.05f, 19.33f, D( 0.08f, -0.33f, 0.94f ), D( 0.69f, 0.51f, -0.52f ), -22.8f, -3.6f, 0f ),
						P( 36.33f, -1.88f, 8.35f, D( 0.72f, 0.13f, 0.68f ), D( 0.12f, -0.35f, -0.93f ), 5.1f, 5.7f, 0f ),
						P( 34.75f, 2.13f, -16.12f, D( 0.69f, 0.67f, -0.26f ), D( 0.66f, -0.32f, -0.68f ), 9.7f, 10.2f, 0f ),
						P( 38.66f, 2f, -11.53f, D( 0.86f, 0.48f, -0.16f ), D( -0.49f, -0.35f, 0.8f ), 9.4f, -0.4f, 0f ),
					};
					break;
				case SurviveArmsKind.Spear:
					// Always at the crosshair but for the sweep: combo1 a thrust from the hip, combo2 one from over the shoulder,
					// combo3 a sweep across; the charge held high, let go in a lunge from there
					s.Ready = Aimed( 15.5f, -7f, -7.5f, -14f, 3f, 8f, 3.2f );
					s.Low = Haft( new Vector3( 12f, -8f, -20f ), D( 0.75f, 0.1f, -0.65f ), -25f, 2f, 9f );
					s.Lift = Haft( new Vector3( 13f, -7.5f, -11f ), D( 0.9f, 0.1f, -0.42f ), -20f, 2f, 10f );
					s.Breath = 0.3f;
					s.Dip = 1.5f;
					s.Blows[0] = new[]
					{
						Aimed( 5f, -9.5f, -7.5f, -34f, -1f, 13f ),
						Aimed( 20f, -4.5f, -6f, 4f, 8f, 5f ),
						Aimed( 23f, -3.5f, -5.5f, 10f, 11f, 4.5f ),
						Aimed( 20.5f, -4f, -6f, 6f, 9f, 4.5f ),
					};
					s.Blows[1] = new[]
					{
						P( 3f, -11f, 4f, D( 0.97f, 0.2f, -0.11f ), D( 0.14f, -0.99f, 0.06f ), -32.6f, 0f, 8.69f ),
						P( 15f, -8f, 4.5f, D( 0.98f, 0.15f, -0.13f ), D( 0.09f, -0.32f, 0.94f ), -12.6f, 4f, 14.69f ),
						P( 18.5f, -7.5f, 3.5f, D( 0.98f, 0.14f, -0.12f ), D( -0.26f, 0.22f, 0.94f ), -9.2f, 6f, 15.19f ),
						P( 16.5f, -8f, 3f, D( 0.98f, 0.15f, -0.11f ), D( 0.72f, -0.55f, 0.42f ), -23.3f, 5f, 15.19f ),
					};
					s.Blows[2] = new[]
					{
						P( 11.4f, -3.01f, -6.66f, D( 0.58f, -0.77f, 0.27f ), D( 0.2f, -0.95f, 0.26f ), -42.5f, 1.4f, 12.69f ),
						P( 16.01f, -3.11f, -6.59f, D( 1f, -0.01f, 0.1f ), D( 0.27f, -0.93f, -0.24f ), -0.6f, 4.8f, 13.69f ),
						P( 13.41f, 2.49f, -7.52f, D( 0.5f, 0.87f, 0.02f ), D( 0.71f, -0.62f, -0.34f ), 45.7f, 4.7f, 14.19f ),
						P( 17.6f, 2.32f, -4.23f, D( 0.79f, 0.61f, 0.03f ), D( 0.62f, -0.76f, 0.21f ), 28.1f, 2f, 14.19f ),
					};
					s.Held = Aimed( 12f, -10.5f, 4f, -30f, 3f, 9f );
					s.Blows[3] = new[]
					{
						P( 2.5f, -11.5f, 5f, D( 0.97f, 0.21f, -0.13f ), D( -0.1f, 0f, 0.99f ), -32.1f, -1f, 8.69f ),
						P( 16f, -8f, 5f, D( 0.98f, 0.15f, -0.14f ), D( 0.34f, -0.08f, 0.94f ), -31.3f, 5f, 14.69f ),
						P( 20f, -7.5f, 3.5f, D( 0.98f, 0.14f, -0.12f ), D( -0.34f, -0.14f, 0.93f ), -34.1f, 7.5f, 15.19f ),
						P( 18f, -8f, 3f, D( 0.98f, 0.15f, -0.11f ), D( -0.77f, -0.16f, 0.62f ), -27.6f, 6f, 15.19f ),
					};
					break;
				default:
					s.Ready = P( 16f, -8f, -7f, D( 0.62f, 0.1f, 0.78f ), D( 1f, 0f, -0.6f ) );
					s.Low = P( 11f, -11f, -26f, D( 0.6f, 0.1f, -0.4f ), D( 0.4f, 0f, 0.9f ) );
					s.Lift = P( 15f, -9f, -8f, D( 0.7f, -0.3f, -0.3f ), D( 0.5f, 0f, 0.9f ) );
					s.Free = P( 12f, 11f, -21f, D( 0.3f, -0.2f, 0.9f ), D( 1f, 0.2f, 0f ) );
					s.Blows[0] = new[]
					{
						P( 15.27f, -11.18f, -0.88f, D( 0.15f, -0.54f, 0.83f ), D( 0.05f, 0.58f, -0.81f ), -25f, 0f, 0f ),
						P( 18.84f, -2.24f, -6.4f, D( 0.57f, 0.04f, 0.82f ), D( -0.32f, 0.65f, -0.69f ), 4.6f, 2.9f, 0f ),
						P( 16.1f, 8.55f, -9.44f, D( 0.39f, 0.91f, -0.13f ), D( 0.08f, 0.79f, 0.61f ), 34.1f, 2.6f, 0f ),
						P( 17.14f, 7.83f, -6.06f, D( 0.68f, 0.73f, 0.08f ), D( -0.1f, 0.99f, -0.07f ), 53.5f, 0.8f, 0f ),
					};
					s.Blows[1] = new[]
					{
						P( 15.03f, 7.75f, -7.13f, D( 0.15f, 0.92f, 0.37f ), D( 0.8f, -0.58f, 0.19f ), 34.2f, -2.4f, 0f ),
						P( 18.71f, -1.12f, -9.52f, D( 0.43f, 0f, 0.9f ), D( -0.83f, -0.55f, -0.12f ), 1.4f, 1.7f, 0f ),
						P( 18.14f, -13.06f, -8.18f, D( 0.62f, -0.74f, 0.25f ), D( 0.63f, -0.66f, 0.41f ), -28f, 1.9f, 0f ),
						P( 18.52f, -10.4f, -7.31f, D( 0.66f, -0.6f, 0.45f ), D( 0.22f, -0.97f, -0.08f ), -16.8f, 0.7f, 0f ),
					};
					s.Blows[2] = new[]
					{
						P( 13.24f, -8.18f, 3.3f, D( -0.08f, -0.42f, 0.91f ), D( 0.7f, 0.66f, -0.27f ), -15.6f, -2.1f, 0f ),
						P( 17.63f, -3.63f, -2.4f, D( 0.62f, 0.13f, 0.77f ), D( 0.43f, -0.64f, -0.64f ), 3.3f, 5.6f, 0f ),
						P( 19.53f, -4f, -9.31f, D( 0.61f, 0.61f, -0.5f ), D( -0.63f, 0f, -0.78f ), 3f, 0.5f, 0f ),
						P( 21.1f, -2.07f, -4.57f, D( 0.81f, 0.46f, -0.37f ), D( 0.94f, 0.27f, -0.18f ), -0.3f, 0.5f, 0f ),
					};
					s.Held = P( 16.31f, -10.89f, -0.39f, D( 0.39f, -0.55f, 0.74f ), D( -0.36f, -0.74f, -0.56f ), -31.3f, -1f, 0f );
					s.Blows[3] = new[]
					{
						P( 14.05f, -12.06f, 2.61f, D( -0.14f, -0.59f, 0.79f ), D( 0.32f, 0.46f, -0.83f ), -37f, -1.9f, 0f ),
						P( 19.28f, -1.56f, -5.94f, D( 0.63f, 0.15f, 0.76f ), D( 0.55f, 0.24f, -0.8f ), 7.4f, 5.6f, 0f ),
						P( 16.21f, 9.26f, -11.32f, D( 0.38f, 0.92f, -0.06f ), D( 0.37f, 0.84f, -0.4f ), 39.1f, 3.3f, 0f ),
						P( 17.49f, 7.38f, -8.04f, D( 0.67f, 0.73f, -0.09f ), D( 0.2f, 0.71f, -0.67f ), 51f, 4.3f, 0f ),
					};
					break;
			}
			return s;
		}

		/// <summary>
		/// How fast each swung class plays the crowbar's swings (a heavier weapon slower), and where it's held from the
		/// crowbar's place: up, so the fist shows at rest, and a weapon in both hands a little further in.
		/// </summary>
		static (float Speed, Vector3 Move) SwungAs( SurviveArmsKind kind ) => kind switch
		{
			SurviveArmsKind.TwoHanded => (0.75f, new Vector3( 0f, 3f, 3.5f )),
			SurviveArmsKind.Hammer => (0.58f, new Vector3( 0f, 3f, 3.5f )),
			_ => (1f, new Vector3( 0f, 0f, 3.5f )),
		};

		/// <summary>Seconds into a swing where the charged strike picks it up (raised, about to cut).</summary>
		const float ChargedFrom = 0.045f;

		/// <summary>
		/// A swung class's clips from the crowbar's: its rest, draw, three swings and their hits, each also following on from
		/// the swing before (from below the view, where that one left the weapon). The crowbar has no charge: the weapon is
		/// raised from the top of a swing and let go into the rest of it.
		/// </summary>
		static List<SurviveFpClip> SwungClips( SurviveArmsKind kind, SurviveFpMotion motion )
		{
			var list = new List<SurviveFpClip>();
			var (speed, move) = SwungAs( kind );
			var free = StyleOf( SurviveArmsKind.OneHanded ).Free;
			bool two = OffGrip.ContainsKey( kind );
			float down = HandDown( kind );
			float Ease( float t ) { t = Math.Clamp( t, 0f, 1f ); return t * t * ( 3f - 2f * t ); }
			// The grip's own place on the weapon is up its handle from the hand (a hammer's)
			SurviveFpMotion.Moment Hold( SurviveFpMotion.Moment m )
			{
				// The shoulder a little back and down from the crowbar's, or the arm's cut end shows at the view's edge
				var shoulder = m.Shoulder + new Vector3( -2.5f, 0f, -1.5f );
				m = m.Moved( move );
				m = new SurviveFpMotion.Moment( m.Grip, shoulder, m.Elbow );
				// Both hands on it: the body turned so the left shoulder comes round to reach
				if ( two ) m = new SurviveFpMotion.Moment( new SurviveFpPose( m.Grip.At, m.Grip.Along, m.Grip.Facing, -30f ), m.Shoulder, m.Elbow );
				return down == 0f ? m : new SurviveFpMotion.Moment( m.Grip.Moved( m.Grip.Along * down ), m.Shoulder, m.Elbow );
			}
			// A hammer rests tipped forward, or its head is above the view: tipped out of it as a swing starts, and back into it as it ends
			float tip = kind == SurviveArmsKind.Hammer ? 0.8f : 0f;
			SurviveFpMotion.Moment At( string clip, float seconds )
			{
				var m = motion.At( clip, seconds );
				// Out of the view a long weapon still reached up into it
				if ( two && m.Grip.At.X < 6f ) m = m.Moved( new Vector3( 0f, 0f, -18f ) );
				bool blow = clip != SurviveFpMotion.Idle && clip != SurviveFpMotion.Deploy;
				float still = !blow ? 1f : Math.Max( 1f - Ease( seconds / 0.05f ), Ease( ( seconds - motion.Seconds( clip ) * 0.5f ) / 0.15f ) );
				if ( tip > 0f && still > 0f )
				{
					var turn = Quaternion.CreateFromAxisAngle( Vector3.UnitY, tip * still );
					m = new SurviveFpMotion.Moment( new SurviveFpPose( m.Grip.At, Vector3.Transform( m.Grip.Along, turn ), Vector3.Transform( m.Grip.Facing, turn ) ), m.Shoulder, m.Elbow );
				}
				return Hold( m );
			}
			SurviveFpClip Add( string name, int frames, Func<int, SurviveFpMotion.Moment> at, bool looping = false, float breath = 0f, float tremble = 0f )
			{
				var clip = new SurviveFpClip { Name = name, Frames = frames, Looping = looping, Track = Enumerable.Range( 0, frames ).Select( at ).ToArray(), Breath = breath, Tremble = tremble,
					Free = two ? null : new[] { K( 0, free ), K( Math.Max( 1, frames - 1 ), free ) } };
				list.Add( clip );
				return clip;
			}
			const float Fps = SurviveClip.FramesPerSecond;
			var rest = At( SurviveFpMotion.Idle, 0f );
			var below = rest.Moved( new Vector3( 0f, 2f, two ? -55f : -24f ) );
			Add( SurviveArms.Names.Idle, 120, f => rest, true, breath: 0.3f );
			// Drawn in the time a weapon takes, and put away by the same way back
			int draw = DrawFrames( kind );
			float deploy = motion.Seconds( SurviveFpMotion.Deploy );
			Add( SurviveArms.Names.Draw, draw, f => f == draw - 1 ? rest : At( SurviveFpMotion.Deploy, deploy * f / ( draw - 1 ) ) );
			Add( SurviveArms.Names.Holster, draw, f => f == 0 ? rest : At( SurviveFpMotion.Deploy, deploy * ( draw - 1 - f ) / ( draw - 1 ) ) );
			// The charge: from the top of the second swing, drawn further back
			var top = At( SurviveFpMotion.Swings[1], ChargedFrom );
			var back = Quaternion.CreateFromAxisAngle( Vector3.UnitY, -0.5f );
			var (leaned, hand) = (Vector3.Transform( top.Grip.Along, back ), top.Grip.At - top.Grip.Along * down);
			var held = new SurviveFpMotion.Moment( new SurviveFpPose( hand + new Vector3( -3f, -1.5f, 1f ) + leaned * down, leaned, Vector3.Transform( top.Grip.Facing, back ), top.Grip.Twist ), top.Shoulder, top.Elbow + new Vector3( -2f, -1.5f, 0f ) );
			int charge = ChargeFrames( kind ), hold = 60, cancel = 14, raise = Math.Min( 12, charge - 2 );
			Add( SurviveArms.Names.ChargeStart, charge, f => SurviveFpMotion.Moment.Lerp( rest, held, Ease( f / (float)raise ) ) );
			Add( SurviveArms.Names.ChargeLoop, hold, f => held, true, tremble: 0.12f );
			Add( SurviveArms.Names.ChargeHold, hold, f => held, true, tremble: 0.12f );
			Add( SurviveArms.Names.ChargeCancel, cancel, f => SurviveFpMotion.Moment.Lerp( held, rest, Ease( f / ( cancel - 1f ) ) ) );
			void Blow( string name, int blow, string clip, Func<int, SurviveFpMotion.Moment> at, string from = null, int fromFrame = 0 )
			{
				var t = TimingOf( kind, blow );
				var made = Add( name, t.End + 1, f => f == t.End ? rest : at( f ) );
				made.HitStart = t.Cock + 1;
				made.HitEnd = t.Through;
				made.From = from;
				made.FromFrame = fromFrame;
			}
			foreach ( bool hit in new[] { false, true } )
			{
				string Named( string name ) => hit ? SurviveArms.Names.Struck( name ) : name;
				var swings = hit ? SurviveFpMotion.Hits : SurviveFpMotion.Swings;
				for ( int i = 0; i < 3; i++ )
				{
					string swing = swings[i], combo = $"combo{i + 1}";
					Blow( Named( combo ), i, swing, f => At( swing, f / Fps * speed ) );
					// Following the swing before, which left the weapon below the view: brought up into this one
					int before = ( i + 2 ) % 3, next = TimingOf( kind, before ).Next;
					float into = TimingOf( kind, i ).Cock + 1f;
					Blow( Named( SurviveArms.Names.Chained( combo ) ), i, swing, f => SurviveFpMotion.Moment.Lerp( below, At( swing, f / Fps * speed ), Ease( f / into ) ), $"combo{before + 1}", next );
				}
				float loose = TimingOf( kind, 3 ).Cock + 1f;
				Blow( Named( SurviveArms.Names.Charged ), 3, swings[1], f => SurviveFpMotion.Moment.Lerp( held, At( swings[1], ChargedFrom + f / Fps * speed ), Ease( f / loose ) ) );
			}
			return list;
		}

		static List<SurviveFpClip> MeleeClips( SurviveArmsKind kind )
		{
			var game = ClipsOf( kind );
			var s = StyleOf( kind );
			var list = new List<SurviveFpClip>();
			if ( game == null ) return list;
			SurviveFpKey[] Hold( SurviveFpPose pose, int frames ) => new[] { K( 0, pose ), K( frames - 1, pose ) };
			SurviveFpClip Add( string name, int frames, SurviveFpKey[] keys, bool looping = false, float breath = 0f, float tremble = 0f )
			{
				var clip = new SurviveFpClip { Name = name, Frames = frames, Looping = looping, Weapon = keys, Free = s.Free.Along == Vector3.Zero ? null : Hold( s.Free, frames ), Breath = breath, Tremble = tremble };
				list.Add( clip );
				return clip;
			}
			int idle = Math.Max( 90, game.Idle?.Frames ?? 90 ), draw = DrawFrames( kind );
			Add( SurviveArms.Names.Idle, idle, Hold( s.Ready, idle ), true, breath: s.Breath );
			Add( SurviveArms.Names.Draw, draw, Raise( s.Ready, s.Low, draw, false, s.Lift ) );
			Add( SurviveArms.Names.Holster, draw, Raise( s.Ready, s.Low, draw, true, s.Lift ) );
			// The charge: raised quickly, held trembling, let down when cancelled
			int charge = ChargeFrames( kind ), hold = 60, cancel = 14;
			Add( SurviveArms.Names.ChargeStart, charge, new[] { K( 0, s.Ready ), K( Math.Min( 12, charge - 2 ), s.Held ), K( charge - 1, s.Held ) } );
			Add( SurviveArms.Names.ChargeLoop, hold, Hold( s.Held, hold ), true, tremble: 0.12f );
			Add( SurviveArms.Names.ChargeHold, hold, Hold( s.Held, hold ), true, tremble: 0.12f );
			Add( SurviveArms.Names.ChargeCancel, cancel, new[] { K( 0, s.Held ), K( cancel - 1, s.Ready ) } );
			SurviveFpClip Blow( string name, int blow, SurviveFpPose from )
			{
				var t = TimingOf( kind, blow );
				var clip = Add( name, t.End + 1, Strike( t, from, s.Ready, s.Blows[blow], s.Dip ) );
				clip.HitStart = t.Cock + 1;
				clip.HitEnd = t.Through;
				return clip;
			}
			Blow( SurviveArms.Names.Charged, 3, s.Held );
			string[] combo = { SurviveArms.Names.Combo1, SurviveArms.Names.Combo2, SurviveArms.Names.Combo3 };
			var blows = combo.Select( ( name, i ) => Blow( name, i, s.Ready ) ).ToArray();
			// The same blows following on from the one before (the third leading back to the first), from where it settled
			for ( int i = 0; i < combo.Length; i++ )
			{
				int before = ( i + 2 ) % 3, next = TimingOf( kind, before ).Next;
				var chained = Blow( SurviveArms.Names.Chained( combo[i] ), i, Sample( blows[before].Weapon, next ) );
				chained.From = combo[before];
				chained.FromFrame = next;
			}
			return list;
		}

		static List<SurviveFpClip> BowClips()
		{
			var game = SurviveWeaponClips.Bow;
			var list = new List<SurviveFpClip>();
			// At rest the bow upright in the left hand at the left, the string hand low at the right
			var rest = P( 16f, 9f, -9f, D( 0.95f, -0.15f, 0.2f ), D( 0.1f, 0.25f, -1f ), -10f );
			var low = P( 12f, 13f, -26f, D( 0.9f, 0f, -0.3f ), D( 0.2f, -0.9f, -0.5f ), -10f );
			var handRest = P( 11f, -10f, -21f, D( 0.3f, 0.2f, 0.9f ), D( 1f, 0.1f, 0.1f ) );
			// Full draw: the nock under the chin, just right of the middle; the bow 25 in out at the arrow's height, below
			// and left of the crosshair, canted (its top leaning left 25°) so its riser crosses the crosshair's height well
			// to the left; the arrow from the nock past the riser's right side (SurviveArms.ArrowSide), its head by the
			// crosshair
			var nock = new Vector3( 5.5f, -0.5f, -5f );
			var riserAt = new Vector3( 25f, 2.4f, -3.7f );
			var along = Vector3.Normalize( riserAt - nock );
			var aim = new SurviveFpPose( riserAt, along, D( 0f, -0.466f, -1f ), -35f );
			aim = aim.Moved( riserAt - aim.Transform.Apply( new Vector3( 0f, 0f, 4.29f ) ) );
			var stringRest = aim.Transform.Apply( new Vector3( -8.82f, 0f, 4.29f ) );
			// The string hand: hooked on the string (up the bow), its fingers toward the bow, its back at the right
			var hook = new SurviveFpPose( stringRest, D( 0.1f, 0.42f, 0.9f ), D( 0.3f, 0.95f, 0f ) );
			var drawn = new SurviveFpPose( nock, D( 0.1f, 0.42f, 0.9f ), D( 0.3f, 0.95f, 0f ) );
			SurviveFpClip Clip( string name, int frames, SurviveFpKey[] bow, SurviveFpKey[] hand, bool looping = false, float tremble = 0f ) =>
				new SurviveFpClip { Name = name, Frames = Math.Max( 1, frames ), Looping = looping, Weapon = bow, Free = hand, Tremble = tremble };
			list.Add( Clip( SurviveArms.Names.Idle, 1, new[] { K( 0, rest ) }, new[] { K( 0, handRest ) }, true ) );
			int draw = Math.Max( 2, ( game.Ready?.Frames ?? 32 ) - BowDrawCut );
			list.Add( Clip( SurviveArms.Names.Draw, draw, Raise( rest, low, draw, false, P( 17f, 10f, -9.5f, D( 0.95f, -0.1f, 0f ), D( 0.1f, -1f, -0.35f ), -10f ) ), new[] { K( 0, handRest ) } ) );
			int pull = game.Draw?.Frames ?? 68;
			list.Add( Clip( SurviveArms.Names.BowDraw, pull,
				new[] { K( 0, rest ), K( 18, aim ), K( pull - 1, aim ) },
				new[] { K( 0, handRest ), K( 18, hook ), K( 22, hook ), K( pull - 8, drawn ), K( pull - 1, drawn ) } ) );
			int hold = game.Hold?.Frames ?? 150;
			list.Add( Clip( SurviveArms.Names.BowHold, hold, new[] { K( 0, aim ), K( hold - 1, aim ) }, new[] { K( 0, drawn ), K( hold - 1, drawn ) }, true, 0.06f ) );
			int release = game.Release?.Frames ?? 35;
			var kicked = aim.Moved( new Vector3( 1f, 0f, -0.8f ) ).Turned( new Vector3( 0f, 4f, 0f ) );
			var after = aim.Moved( new Vector3( -1f, 0.5f, -2.5f ) );
			// Loosed: the string hand springs open off the string, out through the lower right of the view, then drops
			var loosed = new SurviveFpPose( nock + new Vector3( 5.5f, -8f, 1f ), D( 0.2f, 0.3f, 0.95f ), D( 0.6f, 0.8f, 0f ) );
			var dropped = new SurviveFpPose( nock + new Vector3( 1f, -8f, -10f ), D( 0.3f, 0.2f, 0.9f ), D( 1f, -0.2f, 0f ) );
			list.Add( Clip( SurviveArms.Names.BowRelease, release,
				new[] { K( 0, aim ), K( 4, kicked ), K( 14, after ), K( release - 1, after ) },
				new[] { K( 0, drawn ), K( 4, loosed ), K( release - 1, dropped ) } ) );
			int recover = game.Recover?.Frames ?? 47;
			list.Add( Clip( SurviveArms.Names.BowRecover, recover, new[] { K( 0, after ), K( recover - 6, rest ), K( recover - 1, rest ) }, new[] { K( 0, dropped ), K( recover - 6, handRest ), K( recover - 1, handRest ) } ) );
			return list;
		}
	}

	/// <summary>
	/// The survivor's arms solved to hand targets in view (<see cref="SurviveFirstPerson"/>): the shoulders fixed under
	/// the eyes (where the body's are, moved up and forward to where a first-person body holds them: 7 in below, 3 behind
	/// and 7.4 to each side for the man), turned and leaned by the pose; each arm by two-bone IK (upper arm and forearm,
	/// their lengths the body's), the elbow swung about the shoulder-wrist line to where the wrist bends and twists least,
	/// out and down; the hand turned as its target is; the forearm's twist bones sharing the hand's twist and the
	/// elbow's helper half the bend; the fingers as a game clip grips. A shoulder whose hand is out of reach slides toward
	/// it (at most <see cref="MaxSlide"/>). Every other bone keeps its bind place.
	/// </summary>
	public sealed class SurviveFpRig
	{
		/// <summary>The shoulders' move from the body's bind place relative to the eyes: up and forward (inches).</summary>
		public static readonly Vector3 ShoulderShift = new Vector3( 2f, 0f, 1.5f );

		/// <summary>
		/// Where both bodies' left shoulder sits from the eyes (the right mirrored): the man's bind place moved by
		/// <see cref="ShoulderShift"/>. The woman's arms are as long as his (11.2 and 10.0 in) but her shoulders are 1.6 in
		/// narrower and 0.8 in higher; at her own the poses drawn for him bent her wrist past 85° through a fast blow (the
		/// elbow taking the other way round), so hers sit where his do (our choice; only the arms are drawn, so the move
		/// doesn't show).
		/// </summary>
		public static readonly Vector3 ShoulderAt = new Vector3( -2.803152f, 7.401579f, -7.122054f );

		/// <summary>The farthest a shoulder slides toward a hand out of reach (inches).</summary>
		public const float MaxSlide = 5f;

		/// <summary>Where each elbow is drawn: out from the body and down (right, left).</summary>
		public static readonly Vector3 RightPole = new Vector3( -0.15f, -0.6f, -0.8f ), LeftPole = new Vector3( -0.15f, 0.6f, -0.8f );

		sealed class Arm
		{
			public int Upper, Fore, Hand, Side;
			public float L1, L2;
			public Vector3 Axis, Shoulder, Pole;
			public Quaternion BindFrame;
			public int Elbow = -1;
			public readonly List<(int Bone, float Share)> Twists = new List<(int, float)>();
			public readonly List<int> Fingers = new List<int>();
			public BoneTransform[] FingerLocals;
			public float Swivel = float.NaN;
		}

		readonly CharacterGeometry geometry;
		readonly Arm[] arms = new Arm[2];
		readonly BoneTransform[] bind;
		readonly BoneTransform[] bindModel;
		readonly Vector3 eye;

		public bool Valid { get; }

		/// <summary>
		/// <paramref name="rightHandle"/>, <paramref name="leftHandle"/>: the handle each hand closes on, if any (a point on
		/// its line and its way in the hand bone's space, and its radius): the fingers curled round it
		/// (<see cref="SurviveGrip.Wrap"/>).
		/// </summary>
		public SurviveFpRig( CharacterGeometry geometry, AnimationClip rightFingers, AnimationClip leftFingers, (Vector3 Point, Vector3 Along, float Radius)? rightHandle = null, (Vector3 Point, Vector3 Along, float Radius)? leftHandle = null )
		{
			this.geometry = geometry;
			bind = CharacterPose.BindLocals( geometry );
			bindModel = CharacterPose.ToModel( geometry, bind );
			eye = PlayerArms.Eye( geometry, bindModel );
			var names = new[] { ("SKL_021_RUARM", "SKL_022_RFARM", PlayerArms.RightHand), ("SKL_011_LUARM", "SKL_012_LFARM", PlayerArms.LeftHand) };
			Valid = true;
			for ( int side = 0; side < 2; side++ )
			{
				var arm = new Arm { Upper = geometry.FindBone( names[side].Item1 ), Fore = geometry.FindBone( names[side].Item2 ), Hand = geometry.FindBone( names[side].Item3 ), Side = side };
				if ( arm.Upper < 0 || arm.Fore < 0 || arm.Hand < 0 ) { Valid = false; return; }
				var b = geometry.Bones;
				arm.L1 = Vector3.Distance( b[arm.Fore].Position, b[arm.Upper].Position );
				arm.L2 = Vector3.Distance( b[arm.Hand].Position, b[arm.Fore].Position );
				arm.Axis = Vector3.Normalize( b[arm.Hand].Position - b[arm.Upper].Position );
				// The bind arm bends forward (+X), about its upright hinge
				var flex = Vector3.Normalize( Vector3.UnitX - arm.Axis * Vector3.Dot( Vector3.UnitX, arm.Axis ) );
				arm.BindFrame = SurviveFirstPerson.Basis( arm.Axis, flex, Vector3.Cross( arm.Axis, flex ) );
				arm.Shoulder = side == 0 ? new Vector3( ShoulderAt.X, -ShoulderAt.Y, ShoulderAt.Z ) : ShoulderAt;
				arm.Pole = Vector3.Normalize( side == 0 ? RightPole : LeftPole );
				// The forearm's helpers: off its line, the elbow's; on it, twist bones sharing the hand's twist by how far along they are
				for ( int i = 0; i < b.Count; i++ )
				{
					if ( b[i].Parent != arm.Fore || i == arm.Hand ) continue;
					var offset = b[i].Position - b[arm.Fore].Position;
					float along = Vector3.Dot( offset, arm.Axis );
					float off = ( offset - arm.Axis * along ).Length();
					if ( off > 1f ) arm.Elbow = i;
					else arm.Twists.Add( (i, Math.Clamp( along / arm.L2, 0f, 1f )) );
				}
				// The hand's own bones (fingers and helpers), posed as the finger clip has them
				var under = new bool[b.Count];
				under[arm.Hand] = true;
				for ( int i = 0; i < b.Count; i++ ) if ( b[i].Parent >= 0 && under[b[i].Parent] && i != arm.Hand ) { under[i] = true; arm.Fingers.Add( i ); }
				var source = side == 0 ? rightFingers : leftFingers;
				arm.FingerLocals = new BoneTransform[b.Count];
				var fingerPose = source != null ? new CharacterPose( geometry, source, CharacterPose.RootMotion.Keep ).Local( 0 ) : null;
				foreach ( int i in arm.Fingers ) arm.FingerLocals[i] = fingerPose != null ? fingerPose[i] : bind[i];
				if ( ( side == 0 ? rightHandle : leftHandle ) is { } handle && SurviveGrip.Find( geometry, arm.Hand, side == 0 ) is { } hand )
					SurviveGrip.Wrap( geometry, hand, arm.FingerLocals, handle.Point, handle.Along, handle.Radius );
				arms[side] = arm;
			}
		}

		/// <summary>Where the right shoulder is and its elbow leads (view space) for the next solves, instead of the body's; null as usual.</summary>
		public Vector3? RightShoulder, RightElbow;

		/// <summary>How much an elbow swung off the way <see cref="RightElbow"/> leads costs (per 15°, squared).</summary>
		const float LedWeight = 12f;

		/// <summary>Where the shoulders are (view space) with the body turned and leaned (right, left).</summary>
		public (Vector3 Right, Vector3 Left) Shoulders( float twist, float lean )
		{
			var turn = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, twist * MathF.PI / 180f );
			var pivot = ( arms[0].Shoulder + arms[1].Shoulder ) * 0.5f;
			var shift = new Vector3( lean, 0f, -0.3f * Math.Abs( lean ) );
			return (RightShoulder ?? pivot + Vector3.Transform( arms[0].Shoulder - pivot, turn ) + shift, pivot + Vector3.Transform( arms[1].Shoulder - pivot, turn ) + shift);
		}

		/// <summary>
		/// Which way an arm's forearm runs (elbow to wrist) with its hand at <paramref name="hand"/> and the elbow swung
		/// straight to its pole (out and down): roughly how the solve will set it.
		/// </summary>
		public Vector3 Forearm( int side, Vector3 shoulder, Vector3 hand )
		{
			var arm = arms[side];
			var toWrist = hand - shoulder;
			float reach = arm.L1 + arm.L2 - 0.02f;
			float d = Math.Clamp( toWrist.Length(), Math.Abs( arm.L1 - arm.L2 ) + 0.5f, reach );
			var n = toWrist.LengthSquared() > 1e-8f ? Vector3.Normalize( toWrist ) : -Vector3.UnitZ;
			float x = ( arm.L1 * arm.L1 - arm.L2 * arm.L2 + d * d ) / ( 2 * d );
			float r = MathF.Sqrt( Math.Max( 0f, arm.L1 * arm.L1 - x * x ) );
			var e1 = arm.Pole - n * Vector3.Dot( arm.Pole, n );
			e1 = e1.LengthSquared() > 1e-6f ? Vector3.Normalize( e1 ) : Vector3.Normalize( Vector3.Cross( n, Vector3.UnitX ) );
			var elbow = shoulder + n * x + e1 * r;
			return Vector3.Normalize( shoulder + n * d - elbow );
		}

		/// <summary>The elbow's swings <see cref="Swings"/> weighs (every 5° round from -180°), as <see cref="Solve"/> tries them.</summary>
		public const int SwingSteps = 72;

		/// <summary>The swing <see cref="Swings"/>' index <paramref name="i"/> stands for (radians).</summary>
		public static float SwingAngle( int i ) => ( i * 360f / SwingSteps - 180f ) * Degree;

		/// <summary>
		/// What each of an arm's elbow swings costs for a hand target (the body turned and leaned), as the solve weighs
		/// them before keeping near the last frame's: for choosing a clip's swings all at once.
		/// </summary>
		public float[] Swings( int side, BoneTransform target, float twist, float lean )
		{
			var arm = arms[side];
			var costs = new float[SwingSteps];
			if ( arm == null ) return costs;
			var shoulders = Shoulders( twist, lean );
			var reached = Reach( arm, side == 0 ? shoulders.Right : shoulders.Left, target.Position );
			// The way the elbow is led, about the same line
			float led = side == 0 && RightElbow is { } elbow ? MathF.Atan2( Vector3.Dot( elbow - reached.Shoulder, reached.E2 ), Vector3.Dot( elbow - reached.Shoulder, reached.E1 ) ) : float.NaN;
			for ( int i = 0; i < SwingSteps; i++ )
			{
				costs[i] = Swing( arm, reached.Shoulder, reached.N, reached.X, reached.R, reached.D, reached.E1, reached.E2, target, SwingAngle( i ), out _, out _, out _, out _, out _ );
				if ( !float.IsNaN( led ) ) costs[i] += LedWeight * Sq( Wrap( SwingAngle( i ) - led ) / ( 15f * Degree ) );
			}
			return costs;
		}

		/// <summary>Forgets the elbows' last swing (a new clip).</summary>
		public void Reset()
		{
			foreach ( var arm in arms ) if ( arm != null ) arm.Swivel = float.NaN;
		}

		public struct Result
		{
			public BoneTransform[] Locals;
			public float RightMiss, LeftMiss, Slide, Bend, Twist;

			/// <summary>Each wrist's bend and the forearm's twist (degrees).</summary>
			public float RightBend, LeftBend, RightTwist, LeftTwist, RightDeviation, LeftDeviation;

			/// <summary>Each elbow's swing about its shoulder-wrist line (radians from out and down; right, left).</summary>
			public float RightSwivel, LeftSwivel;
		}

		/// <summary>
		/// The arms with the right and left hand bones at their targets (view space), the body turned and leaned; each
		/// elbow swung where its wrist rests best, or (not NaN) as <paramref name="rightSwivel"/>, <paramref name="leftSwivel"/> say.
		/// </summary>
		public Result Pose( BoneTransform right, BoneTransform left, float twist, float lean, float rightSwivel = float.NaN, float leftSwivel = float.NaN )
		{
			var locals = bind.ToArray();
			// The body: the eyes at the origin (its other bones aren't drawn)
			for ( int b = 0; b < locals.Length; b++ ) if ( geometry.Bones[b].Parent < 0 ) locals[b] = new BoneTransform( bind[b].Position - eye, Quaternion.Identity );
			var model = CharacterPose.ToModel( geometry, locals );
			var result = new Result();
			var shoulders = Shoulders( twist, lean );
			for ( int side = 0; side < 2; side++ )
			{
				var arm = arms[side];
				var shoulder = side == 0 ? shoulders.Right : shoulders.Left;
				var target = side == 0 ? right : left;
				Solve( arm, shoulder, target, model, locals, side == 0 ? rightSwivel : leftSwivel, out float miss, out float slide, out float bend, out float wristTwist, out float deviation );
				if ( side == 0 ) { result.RightMiss = miss; result.RightSwivel = arm.Swivel; result.RightBend = bend; result.RightTwist = wristTwist; result.RightDeviation = deviation; }
				else { result.LeftMiss = miss; result.LeftSwivel = arm.Swivel; result.LeftBend = bend; result.LeftTwist = wristTwist; result.LeftDeviation = deviation; }
				result.Slide = Math.Max( result.Slide, slide );
				result.Bend = Math.Max( result.Bend, bend );
				result.Twist = Math.Max( result.Twist, Math.Abs( wristTwist ) );
			}
			result.Locals = locals;
			return result;
		}

		const float Degree = MathF.PI / 180f;

		/// <summary>
		/// How much an elbow above its wrist, or up in the view (above 22° below the middle), costs the swing that puts it
		/// there: the forearm should rise to the hand. Low in the view it may show, the whole arm being drawn
		/// (<see cref="SurviveArms.Trim"/>).
		/// </summary>
		const float ElbowWeight = 10f, ElbowInViewWeight = 10f;

		/// <summary>
		/// How much the wrist's bend weighs in the elbow's swing (and the forearm's twist beyond what a forearm turns, so it
		/// doesn't corkscrew), and keeping near the last frame's.
		/// </summary>
		const float WristWeight = 8f, FollowWeight = 1f;
		// The forearm's comfortable turn (supination, degrees from the bind's palm down: palm out to near palm up) and how much
		// a turn beyond it weighs against the wrist's bend (half as much)
		const float TwistLow = -60f, TwistHigh = 140f, TwistWeight = 4f, TwistLeast = -85f, TwistMost = 165f, BeyondWeight = 40f;

		/// <summary>How much an arm's bone line nearer the eyes than <see cref="Clearance"/> costs (per 1.5 in, squared).</summary>
		const float ClearWeight = 20f;

		/// <summary>How near (inches) the arms' bone lines may come to the eyes before the elbow is swung away.</summary>
		const float Clearance = 8f;

		/// <summary>The distance from the eyes (the origin) to the segment a-b.</summary>
		static float FromEyes( Vector3 a, Vector3 b )
		{
			var ab = b - a;
			float t = ab.LengthSquared() < 1e-6f ? 0f : Math.Clamp( -Vector3.Dot( a, ab ) / ab.LengthSquared(), 0f, 1f );
			return ( a + ab * t ).Length();
		}

		/// <summary>
		/// One swing of an elbow about its shoulder-wrist line (<paramref name="angle"/> from out and down): the arm's turns
		/// and the cost of it, the wrist's bend and twist weighed most, then the elbow kept off the eyes, below the view and
		/// under its wrist, and near the pole.
		/// </summary>
		float Swing( Arm arm, Vector3 shoulder, Vector3 n, float x, float r, float d, Vector3 e1, Vector3 e2, BoneTransform target, float angle,
			out Quaternion upper, out Quaternion fore, out Vector3 elbow, out Quaternion wristTurn, out float twist )
		{
			var wrist = target.Position;
			var swing = e1 * MathF.Cos( angle ) + e2 * MathF.Sin( angle );
			elbow = shoulder + n * x + swing * r;
			var a = Unit( elbow - shoulder, n );
			var bDir = Unit( shoulder + n * d - elbow, n );
			var flex = -swing - a * Vector3.Dot( -swing, a );
			flex = flex.LengthSquared() > 1e-6f ? Vector3.Normalize( flex ) : Vector3.Normalize( Vector3.Cross( a, e2 ) );
			var hinge = Vector3.Cross( a, flex );
			upper = SurviveFirstPerson.Basis( a, flex, hinge ) * Quaternion.Inverse( arm.BindFrame );
			fore = SurviveFirstPerson.Basis( bDir, Vector3.Cross( hinge, bDir ), hinge ) * Quaternion.Inverse( arm.BindFrame );
			wristTurn = Quaternion.Normalize( Quaternion.Inverse( fore ) * target.Rotation );
			var (flexion, deviation, supination) = Wrist( arm, wristTurn );
			twist = supination;
			// Supination positive (the palm turned toward the elbow's bend), comfortable from TwistLow to TwistHigh
			float excess = supination > TwistHigh ? supination - TwistHigh : supination < TwistLow ? TwistLow - supination : 0f;
			// ... and past what a forearm turns at all (palm out to palm up), weighed as a wrist bent past any reach
			float beyond = supination > TwistMost ? supination - TwistMost : supination < TwistLeast ? TwistLeast - supination : 0f;
			float cost = WristWeight * ( Sq( flexion / 60f ) + Sq( deviation / ( deviation > 0 ? 25f : 35f ) ) ) + TwistWeight * Sq( excess / 25f ) + BeyondWeight * Sq( beyond / 10f ) + 0.4f * Sq( angle / ( 70f * Degree ) );
			// Kept off the eyes: the upper arm and forearm (their bones' lines) no nearer than Clearance
			float near = Math.Min( FromEyes( shoulder, elbow ), FromEyes( elbow, wrist ) );
			if ( near < Clearance ) cost += ClearWeight * Sq( ( Clearance - near ) / 1.5f );
			// Rather below the view than up in it (weighed in smoothly
			// from the view's sides and the eyes' plane, so the swing doesn't jump as the elbow crosses them)
			float ahead = Smooth01( elbow.X / 2f ) * Smooth01( ( 1.25f * elbow.X - Math.Abs( elbow.Y ) ) / ( 0.3f * Math.Max( 0f, elbow.X ) + 1f ) );
			if ( ahead > 0f ) cost += ElbowInViewWeight * ahead * Sq( Math.Max( 0f, elbow.Z + 0.4f * elbow.X ) / 3f );
			// ... and under the wrist: the forearm rising to the hand, not seen side-on across the view
			cost += ElbowWeight * Sq( Math.Max( 0f, elbow.Z - wrist.Z + 3f ) / 4f );
			return cost;
		}

		/// <summary>The shoulder (moved toward a hand out of reach) and the swing's frame for an arm reaching for a wrist.</summary>
		(Vector3 Shoulder, Vector3 N, float X, float R, float D, Vector3 E1, Vector3 E2, float Slide) Reach( Arm arm, Vector3 shoulder, Vector3 wrist )
		{
			var toWrist = wrist - shoulder;
			float reach = arm.L1 + arm.L2 - 0.02f;
			float distance = toWrist.Length();
			float slide = 0f;
			if ( distance > reach )
			{
				slide = Math.Min( distance - reach, MaxSlide );
				shoulder += toWrist / distance * slide;
				toWrist = wrist - shoulder;
				distance = toWrist.Length();
			}
			float least = Math.Abs( arm.L1 - arm.L2 ) + 0.5f;
			var n = distance > 1e-4f ? toWrist / distance : -Vector3.UnitZ;
			float d = Math.Clamp( distance, least, reach );
			float x = ( arm.L1 * arm.L1 - arm.L2 * arm.L2 + d * d ) / ( 2 * d );
			float r = MathF.Sqrt( Math.Max( 0f, arm.L1 * arm.L1 - x * x ) );
			var e1 = arm.Pole - n * Vector3.Dot( arm.Pole, n );
			if ( e1.LengthSquared() < 1e-6f ) e1 = Vector3.Cross( n, Vector3.UnitX );
			e1 = Vector3.Normalize( e1 );
			return (shoulder, n, x, r, d, e1, Vector3.Cross( n, e1 ), slide);
		}

		/// <summary>
		/// How well an arm can hold a hand target (the side's shoulder as the body is turned): the least cost of the elbow's
		/// swings (every 15°), in units of a wrist bent 60°; used to roll a weapon in the hands where the arms hold it best.
		/// </summary>
		public float Comfort( int side, Vector3 shoulder, BoneTransform target )
		{
			var arm = arms[side];
			var (from, n, x, r, d, e1, e2, _) = Reach( arm, shoulder, target.Position );
			float best = float.MaxValue;
			for ( int i = 0; i < 24; i++ ) best = Math.Min( best, Swing( arm, from, n, x, r, d, e1, e2, target, ( i * 15f - 180f ) * Degree, out _, out _, out _, out _, out _ ) );
			return best / WristWeight;
		}

		void Solve( Arm arm, Vector3 shoulder, BoneTransform target, BoneTransform[] model, BoneTransform[] locals, float forced, out float miss, out float slide, out float bendOut, out float twistOut, out float deviationOut )
		{
			var wrist = target.Position;
			var reached = Reach( arm, shoulder, wrist );
			(shoulder, slide) = (reached.Shoulder, reached.Slide);
			var (n, x, r, d, e1, e2) = (reached.N, reached.X, reached.R, reached.D, reached.E1, reached.E2);

			// The swing about the shoulder-wrist line that bends and twists the wrist least, near the pole and the last frame's
			// (or the one asked for)
			float best = float.MaxValue, bestAngle = 0f;
			Quaternion bestUpper = Quaternion.Identity, bestFore = Quaternion.Identity;
			Vector3 bestElbow = shoulder;
			float bestBend = 0f, bestTwist = 0f, bestDeviation = 0f;
			bool force = !float.IsNaN( forced );
			for ( int i = 0; i < ( force ? 1 : 72 ); i++ )
			{
				float angle = force ? Wrap( forced ) : ( i * 5f - 180f ) * Degree;
				float cost = Swing( arm, shoulder, n, x, r, d, e1, e2, target, angle, out var upper, out var fore, out var elbow, out var wristTurn, out float twist );
				if ( !float.IsNaN( arm.Swivel ) ) cost += FollowWeight * Sq( Wrap( angle - arm.Swivel ) / ( 25f * Degree ) );
				if ( cost < best )
				{
					best = cost;
					bestAngle = angle;
					bestUpper = upper;
					bestFore = fore;
					bestElbow = elbow;
					// The bend shown: the angle between the hand's line and the forearm's
					bestBend = MathF.Acos( Math.Clamp( Vector3.Dot( Vector3.Normalize( Vector3.Transform( arm.Axis, wristTurn ) ), arm.Axis ), -1f, 1f ) ) / Degree;
					bestTwist = twist;
					bestDeviation = Wrist( arm, wristTurn ).Deviation;
				}
			}
			arm.Swivel = bestAngle;
			bendOut = bestBend;
			twistOut = bestTwist;
			deviationOut = bestDeviation;

			// The chain: upper arm at the shoulder, forearm at the elbow, hand at the forearm's end turned as the target
			var b = geometry.Bones;
			var parent = b[arm.Upper].Parent >= 0 ? model[b[arm.Upper].Parent] : BoneTransform.Identity;
			var upperModel = new BoneTransform( shoulder, bestUpper );
			var foreModel = new BoneTransform( bestElbow, bestFore );
			var handAt = bestElbow + Vector3.Transform( arm.Axis, bestFore ) * arm.L2;
			var handModel = new BoneTransform( handAt, target.Rotation );
			miss = Vector3.Distance( handAt, wrist );
			locals[arm.Upper] = PlayerArms.Inverse( parent ).Then( upperModel );
			locals[arm.Fore] = PlayerArms.Inverse( upperModel ).Then( foreModel );
			locals[arm.Hand] = PlayerArms.Inverse( foreModel ).Then( handModel );
			// Helpers: the twist bones share the hand's twist about the forearm; the elbow's turns back half the bend
			var handLocal = Quaternion.Normalize( Quaternion.Inverse( bestFore ) * target.Rotation );
			float roll = TwistAngle( handLocal, arm.Axis );
			foreach ( var (bone, share) in arm.Twists )
				locals[bone] = new BoneTransform( bind[bone].Position, Quaternion.CreateFromAxisAngle( arm.Axis, roll * share ) );
			if ( arm.Elbow >= 0 )
				locals[arm.Elbow] = new BoneTransform( bind[arm.Elbow].Position, Quaternion.Slerp( Quaternion.Identity, Quaternion.Inverse( Quaternion.Normalize( Quaternion.Inverse( bestUpper ) * bestFore ) ), 0.5f ) );
			foreach ( int finger in arm.Fingers ) locals[finger] = arm.FingerLocals[finger];
		}

		internal static float Sq( float v ) => v * v;
		static float Smooth01( float v ) { v = Math.Clamp( v, 0f, 1f ); return v * v * ( 3f - 2f * v ); }
		static float Wrap( float a ) { while ( a > MathF.PI ) a -= 2 * MathF.PI; while ( a < -MathF.PI ) a += 2 * MathF.PI; return a; }
		static Vector3 Unit( Vector3 v, Vector3 fallback ) => v.LengthSquared() > 1e-10f ? Vector3.Normalize( v ) : fallback;

		/// <summary>The twist (radians) of a turn about an axis (its swing-twist split).</summary>
		static float TwistAngle( Quaternion q, Vector3 axis )
		{
			float along = q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z;
			float angle = 2f * MathF.Atan2( along, q.W );
			return Wrap( angle );
		}

		/// <summary>
		/// The wrist's bend and twist for the hand's turn in the forearm's space (degrees): flexion toward the palm,
		/// deviation toward the thumb, and supination (the palm turned toward the elbow's bend from the bind's palm down).
		/// </summary>
		static (float Flexion, float Deviation, float Twist) Wrist( Arm arm, Quaternion handInFore )
		{
			float twist = TwistAngle( handInFore, arm.Axis );
			var twistTurn = Quaternion.CreateFromAxisAngle( arm.Axis, twist );
			var pointing = Vector3.Transform( arm.Axis, handInFore );
			var thumb = Vector3.Transform( Vector3.UnitX, twistTurn );
			var palm = Vector3.Transform( -Vector3.UnitZ, twistTurn );
			float deviation = MathF.Asin( Math.Clamp( Vector3.Dot( pointing, thumb ), -1f, 1f ) ) / Degree;
			float flexion = MathF.Asin( Math.Clamp( Vector3.Dot( pointing, palm ), -1f, 1f ) ) / Degree;
			if ( Vector3.Dot( pointing, arm.Axis ) < 0 ) flexion = flexion >= 0 ? 180f - flexion : -180f - flexion;
			// The right arm runs along -Y: a turn about it toward +X turns the palm toward the bend; the left's the other way
			float supination = ( arm.Side == 0 ? 1f : -1f ) * twist / Degree;
			return (flexion, deviation, supination);
		}
	}
}
