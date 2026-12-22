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
	/// it loops. <see cref="HitStart"/>-<see cref="HitEnd"/>: a blow's hit window (the game clip's), the strike crossing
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

		/// <summary>A blow's frame where its wind-up is reached (from there to the hit the weapon is cocked); -1 none.</summary>
		public int WindFrom = -1;

		public override string ToString() => $"{Name} ({Frames} f{( HitStart >= 0 ? $", hit {HitStart}-{HitEnd}" : "" )})";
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
	/// head, the body side-on), which a camera at the eyes sees nothing of. Each kind's clips (the names and lengths the
	/// weapons play, every blow crossing the view inside its game clip's hit window, so the blow's timing, sound and damage
	/// are the game's) are keys of the weapon's grip in view space (<see cref="SurviveFpPose"/>), eased between; the arms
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
		/// How far down a kind's weapon from its right_hand point the right hand holds it (inches): a hammer's by the butt
		/// (the game's left_hand point is 23.6 in down, the butt 31), so the left hand can slide down the long handle to it
		/// through a blow, as a sledgehammer is swung (our choice; the game holds it mid-handle); 0 for the others.
		/// </summary>
		public static float HandDown( SurviveArmsKind kind ) => kind == SurviveArmsKind.Hammer ? 25f : 0f;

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
		/// hand starts up by the game's right_hand point, 1 in below it, the right being by the butt (<see cref="HandDown"/>),
		/// and slides down to it. The arms model is one per class, so it's the class's.
		/// </summary>
		public static readonly Dictionary<SurviveArmsKind, Vector3> OffGrip = new Dictionary<SurviveArmsKind, Vector3>
		{
			[SurviveArmsKind.TwoHanded] = new Vector3( -5.51f, 0f, 0f ),
			[SurviveArmsKind.Hammer] = new Vector3( -1f, 0f, 0f ),
			[SurviveArmsKind.Spear] = new Vector3( 19.69f, 0f, 0f ),
		};

		/// <summary>
		/// How close along a handle the left hand may slide to the right (inches, palm to palm): a fist is about 3.5 in wide,
		/// so nearer than this the two hands' meshes pass into each other (our choice, from the probe's hands-apart check).
		/// </summary>
		public const float HandsApart = 4.0f;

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
		/// Frames each melee kind's draw keeps of the game's draw (its length less the frames the game spends taking the
		/// weapon off the back or the hip), so the draw lasts as it did when the game's clip played.
		/// </summary>
		static readonly Dictionary<SurviveArmsKind, int> DrawCut = new Dictionary<SurviveArmsKind, int>
		{
			[SurviveArmsKind.OneHanded] = 16,
			[SurviveArmsKind.TwoHanded] = 34,
			[SurviveArmsKind.Hammer] = 36,
			[SurviveArmsKind.Spear] = 0,
		};

		/// <summary>The spear's blows struck overhand: raised over the shoulder, the point angled down, driven forward and down.</summary>
		public static readonly string[] Overhand = { SurviveArms.Names.Combo2, SurviveArms.Names.Charged };

		/// <summary>Frames the bow's draw (its readying) keeps of the game's ready clip.</summary>
		const int BowDrawCut = 14;

		/// <summary>Every clip a kind's arms play, by the names the weapons play them by (the idle first: it plays by default).</summary>
		public static List<SurviveFpClip> Clips( SurviveArmsKind kind ) => kind switch
		{
			SurviveArmsKind.Bow => BowClips(),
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
			var pose = Sample( clip.Weapon, frame );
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
		/// from where the next clip starts them.
		/// </summary>
		public static List<SurviveFpBaked> Bake( SurviveArmsKind kind, CharacterGeometry geometry, BoneTransform rightPoint, BoneTransform leftPoint, AnimationClip rightFingers, AnimationClip leftFingers )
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
			var clips = Clips( kind );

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
				var (previous, previousFrame, following) = Neighbours( clip.Name );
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
				if ( !bow ) pose = Rolled( Leading( kind, clip, f, pose, out _ ), RollsOf( clip )[f] );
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
				var clip = pending.FirstOrDefault( c => Neighbours( c.Name ).Next is not { } next || !pending.Any( p => p.Name == next ) ) ?? pending[0];
				pending.Remove( clip );
				var (previous, previousFrame, following) = Neighbours( clip.Name );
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

		/// <summary>How much a frame is in a blow's strike (1 in it, easing to 0 over 6 frames either side; 0 away from blows and for the spear).</summary>
		static float StrikeWeight( SurviveArmsKind kind, SurviveFpClip clip, int frame )
		{
			if ( clip.HitStart < 0 || kind == SurviveArmsKind.Spear || kind == SurviveArmsKind.Bow ) return 0f;
			int last = Math.Min( clip.HitEnd, clip.HitStart + 3 );
			float off = frame < clip.HitStart - 3 ? clip.HitStart - 3 - frame : frame > last ? frame - last : 0f;
			float t = 1f - Math.Clamp( off / 6f, 0f, 1f );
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
			// The strike's way where it is fastest (early in the window), not the frame's own (a wind-up still coiling back)
			int fastest = clip.HitStart;
			float most = -1f;
			for ( int f = clip.HitStart; f <= Math.Min( clip.HitEnd, clip.HitStart + 4 ); f++ )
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

		/// <summary>
		/// The clip a clip follows (and the frame of it it starts from; -1 the last) and the one it leads into (from its
		/// first frame), as the weapons play them; null where none or it varies.
		/// </summary>
		public static (string Previous, int PreviousFrame, string Next) Neighbours( string clip ) => clip switch
		{
			SurviveArms.Names.Draw => (null, 0, SurviveArms.Names.Idle),
			SurviveArms.Names.Holster => (SurviveArms.Names.Idle, 0, null),
			SurviveArms.Names.ChargeStart => (SurviveArms.Names.Idle, 0, SurviveArms.Names.ChargeHold),
			SurviveArms.Names.ChargeCancel or SurviveArms.Names.Charged => (SurviveArms.Names.ChargeHold, 0, SurviveArms.Names.Idle),
			SurviveArms.Names.Combo1 or SurviveArms.Names.Combo2 or SurviveArms.Names.Combo3 => (SurviveArms.Names.Idle, 0, SurviveArms.Names.Idle),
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

		/// <summary>A blow's key frames from its game clip's hit window: the strike from just before it to just after, crossing the view at its middle.</summary>
		readonly struct Hit
		{
			public readonly int Start, End, Middle;
			public Hit( SurviveClip clip )
			{
				Start = clip?.HitStart >= 0 ? clip.HitStart : 20;
				End = clip?.HitEnd >= 0 ? clip.HitEnd : Start + 6;
				Middle = ( Start + End ) / 2;
			}
		}

		static SurviveFpKey K( int frame, SurviveFpPose pose, bool pass = false ) => new SurviveFpKey( frame, pose, pass );

		static SurviveFpPose P( float x, float y, float z, Vector3 along, Vector3 facing, float twist = 0f, float lean = 0f, float slide = 0f ) => new SurviveFpPose( new Vector3( x, y, z ), along, facing, twist, lean, slide );

		/// <summary>
		/// A spear's pose from its rear (right) hand toward a point it aims at, its -Z to the right (the front hand's knuckles
		/// that way, its forearm in from the left), the body turned by <paramref name="twist"/> and leaned by
		/// <paramref name="lean"/>, the front hand <paramref name="apart"/> inches up the haft from the rear one (the haft
		/// slides through it as the rear hand drives it).
		/// </summary>
		static SurviveFpPose Haft( Vector3 rear, Vector3 aim, float twist, float lean = 0f, float apart = 19.69f ) =>
			new SurviveFpPose( rear, Vector3.Normalize( aim - rear ), D( 0f, -1f, 0f ), twist, lean, Math.Max( 0f, OffGrip[SurviveArmsKind.Spear].X - apart ) );

		/// <summary>
		/// A hammer's pose from its right hand (by the butt, <see cref="HandDown"/>): the handle along <paramref name="along"/>,
		/// its face to <paramref name="facing"/>, the left hand <paramref name="apart"/> inches up the handle from the right.
		/// </summary>
		static SurviveFpPose Sledge( float x, float y, float z, Vector3 along, Vector3 facing, float twist, float lean, float apart )
		{
			float down = HandDown( SurviveArmsKind.Hammer );
			return new SurviveFpPose( new Vector3( x, y, z ) + along * down, along, facing, twist, lean, Math.Max( 0f, down + OffGrip[SurviveArmsKind.Hammer].X - apart ) );
		}

		/// <summary>
		/// A thrust's keys (the spear), <paramref name="poses"/> being the drawn-back, cocked, full-reach, held-out and
		/// settled poses and any passed on the way back: held at <paramref name="start"/> until <paramref name="windBy"/>,
		/// drawn back over the frames to the drive (the anticipation that shows), a moment cocked, driven out over
		/// <paramref name="drive"/> frames centred on the hit's start (so the fastest frames are inside the window), held out
		/// for 5 frames, eased back over 12 to the settled pose and back to <paramref name="ready"/> by the hit's end and
		/// 0.3 s (when the weapon goes back to its idle), held to the clip's end.
		/// </summary>
		static SurviveFpKey[] Lunge( SurviveClip clip, SurviveFpPose start, SurviveFpPose ready, int windBy, SurviveFpPose[] poses, int frames, int drive, SurviveFpPose? via = null )
		{
			var hit = new Hit( clip );
			int cock = Math.Max( 8, hit.Start - drive / 2 ), home = cock + drive, held = home + 5, eased = held + 12;
			int from = Math.Clamp( windBy, 1, cock - 6 ), drawn = cock - 3;
			var keys = new List<SurviveFpKey> { K( 0, start ), K( from, start ) };
			// Raised (overhand) by way of the right if a pose is given, the butt kept off the face
			if ( via is { } passing && poses[0].At.Z > start.At.Z + 4f ) keys.Add( K( ( from + drawn ) / 2, passing, true ) );
			keys.AddRange( new[] { K( drawn, poses[0] ), K( cock, poses[1] ), K( home, poses[2] ), K( held, poses[3] ), K( eased, poses[4] ) } );
			int back = Math.Min( frames - 1, Math.Max( eased + 6 * ( poses.Length - 4 ), hit.End + 20 ) );
			for ( int i = 5; i < poses.Length; i++ ) keys.Add( K( eased + ( back - eased ) * ( i - 4 ) / ( poses.Length - 4 ), poses[i], true ) );
			keys.Add( K( back, ready ) );
			if ( back < frames - 1 ) keys.Add( K( frames - 1, ready ) );
			return keys.ToArray();
		}

		/// <summary>
		/// A blow's keys, <paramref name="poses"/> being the wound-up, cocked, crossing, through and settled poses and any
		/// passed on the way back: from <paramref name="start"/> wound up by <paramref name="windBy"/>, coiling on to cocked
		/// until just before the hit, struck through the crossing at the hit's start plus 3 (or its middle, if sooner: the
		/// weapon crossing the view early in a long hit window, so the blow is fast), on through by the hit's end, eased out
		/// to settle, and back to <paramref name="ready"/> about when the weapon goes back to its idle (the hit's end and 0.3
		/// s), held there to the clip's end. A <paramref name="heavy"/> blow (the hammer) is through 5 frames after crossing
		/// and settled 7 after that, so its way back (around the view's edge, by the poses passed) takes longer and goes
		/// slower than the blow. Without poses passed, the way back passes halfway between settled and ready, dropped by
		/// <paramref name="dip"/> inches and tipped forward with it (low, under the crosshair).
		/// </summary>
		static SurviveFpKey[] Blow( SurviveClip clip, SurviveFpPose start, SurviveFpPose ready, int windBy, SurviveFpPose[] poses, int frames, bool heavy, float dip = 0f )
		{
			var hit = new Hit( clip );
			int strike = Math.Max( 2, hit.Start - 3 );
			int coil = Math.Clamp( windBy, 1, strike - 1 );
			int crossAt = Math.Min( hit.Middle, hit.Start + 3 );
			int after = heavy ? crossAt + 5 : Math.Max( crossAt + 5, hit.End + 2 );
			int eased = after + 7;
			int back = Math.Min( frames - 1, Math.Max( eased + ( heavy ? 12 : 8 ), hit.End + 20 ) );
			var settle = poses[4];
			var keys = new List<SurviveFpKey> { K( 0, start ), K( coil, poses[0] ), K( strike, poses[1] ), K( crossAt, poses[2], true ), K( after, poses[3], true ), K( eased, settle ) };
			if ( poses.Length > 5 )
				for ( int i = 5; i < poses.Length; i++ ) keys.Add( K( eased + ( back - eased ) * ( i - 4 ) / ( poses.Length - 4 ), poses[i], true ) );
			else
				// Halfway back the off hand still as far up a long handle as it was (its butt kept off the face as it turns)
				keys.Add( K( ( eased + back ) / 2, new SurviveFpPose( Vector3.Lerp( settle.At, ready.At, 0.5f ) - new Vector3( 0f, 0f, dip ), Unit( settle.Along + ready.Along + new Vector3( 0.15f, 0f, -0.1f ) * dip, ready.Along ), Unit( settle.Facing + ready.Facing, ready.Facing ),
					( settle.Twist + ready.Twist ) * 0.5f, ( settle.Lean + ready.Lean ) * 0.5f, Math.Max( settle.Slide, ready.Slide ) ), true ) );
			keys.Add( K( back, ready ) );
			if ( back < frames - 1 ) keys.Add( K( frames - 1, ready ) );
			return keys.ToArray();
		}

		/// <summary>
		/// The weapon brought up from below the view into <paramref name="ready"/> (a draw), or taken down out of it (a
		/// holster): through <paramref name="lift"/> if given (the hands brought into the view before the weapon swings up,
		/// so it never shows without them), else a pose between.
		/// </summary>
		static SurviveFpKey[] Raise( SurviveFpPose ready, SurviveFpPose low, int frames, bool down = false, SurviveFpPose? lift = null )
		{
			int last = Math.Max( 1, frames - 1 );
			var mid = lift ?? new SurviveFpPose( Vector3.Lerp( low.At, ready.At, 0.6f ) + new Vector3( 0f, 0f, 1.5f ), Vector3.Lerp( low.Along, ready.Along, 0.7f ), Vector3.Lerp( low.Facing, ready.Facing, 0.7f ), ready.Twist, ready.Lean, ( low.Slide + ready.Slide ) * 0.5f );
			return down
				? new[] { K( 0, ready ), K( lift != null ? last * 11 / 20 : last / 3, mid, true ), K( last, low ) }
				: new[] { K( 0, low ), K( lift != null ? last * 9 / 20 : last * 2 / 3, mid, true ), K( last, ready ) };
		}

		/// <summary>
		/// One kind's melee poses: ready, the charge held, and each blow's wind-up, cocked, crossing, through and settled
		/// poses (then any passed on the way back to ready); the draw's low pose and the one it lifts through.
		/// </summary>
		sealed class MeleeStyle
		{
			public SurviveFpPose Ready, Low, Held;
			public SurviveFpPose? Lift;

			/// <summary>A pose the weapon passes on its way between ready and <see cref="Held"/> (wound up for a charge or let down from one), if not straight.</summary>
			public SurviveFpPose? Lowered;
			public SurviveFpPose[][] Blows = new SurviveFpPose[4][];
			public int[] WindBy = { 14, 14, 14, 10 };
			public SurviveFpPose Free;
			public float Breath = 0.25f;

			/// <summary>Heavy blows (the hammer, <see cref="Blow"/>): through soon after crossing, a long slow way back.</summary>
			public bool Heavy;

			/// <summary>
			/// How far (inches) the hand drops and the weapon tips forward halfway back from a blow (<see cref="Blow"/>), so
			/// a blade or bat brought back from the left passes low, under the crosshair, not across it.
			/// </summary>
			public float Dip;

			/// <summary>Thrusts (the spear: <see cref="Lunge"/>) rather than swings, each driven out in these frames; WindBy is then when the draw back starts.</summary>
			public int[] Drive;
		}

		static MeleeStyle StyleOf( SurviveArmsKind kind )
		{
			var s = new MeleeStyle();
			switch ( kind )
			{
				case SurviveArmsKind.OneHanded:
					// The blade up and forward from a fist low at the right, its edge ahead; the free hand low at the left.
					// Each blow crosses the middle with the hand low and the blade angled up from it (the wrist near straight),
					// and follows through to an edge of the view, the blade still in it. The blows' keys were drawn by eye, then
					// refined by an offline search over the baked clips against the probe's limits (wrists, forearm turns,
					// elbows, the blow's speed and lead), kept near the drawn ones
					s.Ready = P( 15f, -8f, -6.3f, D( 0.65f, 0.18f, 0.74f ), D( 1f, 0f, -0.6f ) );
					s.Low = P( 11f, -11f, -26f, D( 0.6f, 0.1f, -0.4f ), D( 0.4f, 0f, 0.9f ) );
					s.Lift = P( 15f, -9f, -8f, D( 0.7f, -0.3f, -0.3f ), D( 0.5f, 0f, 0.9f ) );
					s.Free = P( 12f, 11f, -21f, D( 0.3f, -0.2f, 0.9f ), D( 1f, 0.2f, 0f ) );
					s.WindBy = new[] { 12, 18, 24, 12 };
					s.Dip = 2.5f;
					// combo1: forehand cut from the upper right down to the left, the hand ending low by the middle
					s.Blows[0] = new[]
					{
						P( 14f, -11f, 0f, D( -0.2f, -0.45f, 0.87f ), D( 0.62f, 0.72f, 0.31f ), -15f, 0f, 0f ),
						P( 10.82f, -10.96f, 0.89f, D( -0.35f, -0.48f, 0.81f ), D( 0.58f, 0.72f, 0.37f ), -24.43f, -0.27f, 0f ),
						P( 18.6f, -5.41f, -7.93f, D( 0.7f, 0.45f, 0.55f ), D( 0.53f, 0.27f, -0.81f ), 2.83f, -0.36f, 0f ),
						P( 21.38f, 0.69f, -4.51f, D( 0.36f, 0.74f, -0.57f ), D( 0.69f, -0.25f, -0.67f ), 2.55f, 0.81f, 0f ),
						P( 20.45f, 0.44f, -3.79f, D( 0.64f, 0.39f, -0.66f ), D( 0.89f, -0.13f, -0.43f ), 16.28f, -0.33f, 0f ),
						P( 20.81f, -9.75f, -2.68f, D( 0.89f, 0.31f, -0.33f ), D( 0.96f, -0.25f, -0.16f ), 10.34f, -0.18f, 0f ),
						P( 16.77f, -10.42f, -3.39f, D( 0.57f, 0.3f, 0.76f ), D( 0.98f, -0.19f, -0.09f ), 4.05f, -2.11f, 0f ),
					};
					// combo2: backhand from the left across to the right
					s.Blows[1] = new[]
					{
						P( 18.38f, 4.21f, -3.19f, D( -0f, 0.82f, 0.57f ), D( 0.87f, -0.45f, -0.19f ), 19.39f, -0.99f, 0f ),
						P( 16.59f, 5.15f, -6.16f, D( -0.05f, 0.77f, 0.64f ), D( 0.5f, -0.84f, 0.2f ), 30.74f, -0.45f, 0f ),
						P( 19.21f, -1.24f, -6.2f, D( 0.73f, -0.07f, 0.68f ), D( 0.49f, -0.85f, -0.21f ), -8f, -1.27f, 0f ),
						P( 16.11f, -10.17f, -6.57f, D( 0.28f, -0.82f, 0.5f ), D( 0.68f, 0.07f, -0.73f ), -21.86f, 0.92f, 0f ),
						P( 15f, -10f, -7f, D( 0.3f, -0.85f, 0.43f ), D( 0.81f, 0.2f, -0.55f ), -22f, 0f, 0f ),
					};
					// combo3: a chop, the blade cocked up at the upper right (its tip in view), down through the middle and
					// across to the lower left, its flat in view there
					s.Blows[2] = new[]
					{
						P( 13f, -9f, 1.5f, D( 0.15f, -0.3f, 0.94f ), D( 1f, 0f, 0.1f ), -12f, -2f, 0f ),
						P( 15.63f, -14.55f, 1.84f, D( 0.53f, -0.7f, 0.48f ), D( 0.66f, -0.08f, -0.75f ), -14.18f, -0.23f, 0f ),
						P( 18.96f, -1.91f, -1.99f, D( 0.75f, 0.18f, 0.63f ), D( 0.45f, 0.16f, -0.88f ), 0.68f, 1.15f, 0f ),
						P( 19.23f, -0.72f, -8.74f, D( 0.27f, 0.61f, -0.75f ), D( -0.3f, -0.24f, -0.92f ), 11.15f, 4.19f, 0f ),
						P( 13.47f, 2.32f, -8.29f, D( 0.78f, 0.29f, -0.56f ), D( 0.92f, -0.34f, -0.21f ), 25.65f, 8.17f, 0f ),
						P( 15.17f, -10.35f, -10.87f, D( 0.9f, 0.37f, -0.24f ), D( 0.8f, -0.09f, -0.6f ), 11.18f, 0.33f, 0f ),
						P( 15.57f, 0.6f, -6.75f, D( 0.45f, -0.19f, 0.87f ), D( 0.86f, 0.48f, 0.16f ), 18.52f, -0.71f, 0f ),
					};
					// The charge: the blade cocked high at the right edge; the charged blow a big cut down to the lower left
					s.Held = P( 14f, -11f, 3f, D( -0.5f, -0.35f, 0.8f ), D( 0.46f, 0.76f, 0.46f ), -25f, -1f, 0f );
					s.Blows[3] = new[]
					{
						P( 12.63f, -12.23f, 3.84f, D( -0.59f, -0.4f, 0.7f ), D( 0.5f, 0.62f, 0.6f ), -35.55f, -0.37f, 0f ),
						P( 11.84f, -14.75f, 3.15f, D( -0.71f, -0.38f, 0.59f ), D( -0.03f, 0.93f, 0.36f ), -21.61f, -0.73f, 0f ),
						P( 22.51f, -7.01f, -7.1f, D( 0.58f, 0.51f, 0.64f ), D( 0.68f, 0.07f, -0.73f ), 1.83f, 4.2f, 0f ),
						P( 22.34f, 0.83f, -4.3f, D( 0.32f, 0.77f, -0.55f ), D( 0.56f, -0.22f, -0.8f ), -2.25f, 3.6f, 0f ),
						P( 22.45f, -1.47f, -6.44f, D( 0.42f, 0.57f, -0.7f ), D( 0.44f, -0.01f, -0.9f ), 22.28f, 0.17f, 0f ),
						P( 19.72f, -7.73f, -4.52f, D( 0.76f, 0.49f, -0.43f ), D( 0.78f, -0.08f, -0.62f ), -2.92f, -2.58f, 0f ),
						P( 18.72f, -7.81f, -8.65f, D( 0.51f, -0.09f, 0.85f ), D( 0.72f, -0.7f, 0.02f ), -2.14f, -0.75f, 0f ),
					};
					break;
				case SurviveArmsKind.TwoHanded:
					// Both hands on the handle low at the right, the left under the right, the bat or axe upright up the right
					// side, its face ahead. The blows as the one-handed ones, the hands kept higher (the left is 5.5 in below),
					// their keys refined offline as the one-handed ones are
					s.Ready = P( 19f, -6.5f, -1.5f, D( 0.15f, -0.1f, 0.98f ), D( 1f, 0f, -0.15f ) );
					// Drawn from below at the right, the bat lying out to the right under the view until the hands are in
					s.Low = P( 10f, -13.2f, -24.2f, D( 0.1f, -0.9f, -0.3f ), D( 0.66f, -0.38f, -0.65f ), -3.4f, 1.8f, 0f );
					s.Lift = P( 18f, -9.5f, -8f, D( 0.05f, -0.78f, 0.62f ), D( 0.96f, 0f, -0.29f ), 0f, 0f, 0f );
					s.Dip = 4f;
					s.WindBy = new[] { 34, 18, 30, 12 };
					// combo1: a flat swing from the right across to the left
					s.Blows[0] = new[]
					{
						P( 14f, -10f, -4f, D( -0.3f, -0.55f, 0.78f ), D( 0.41f, 0.82f, 0.41f ), -30f, 0f, 0f ),
						P( 11.67f, -12.61f, -2f, D( -0.32f, -0.53f, 0.79f ), D( 0.4f, 0.85f, 0.33f ), -39.64f, 0.43f, 0f ),
						P( 20.08f, -0f, -3.27f, D( 0.77f, 0.46f, 0.44f ), D( 0.35f, 0.66f, -0.66f ), 14.41f, -0.47f, 0f ),
						P( 14.23f, 6.78f, -10.09f, D( -0.14f, 0.85f, 0.51f ), D( 0.6f, 0.21f, -0.77f ), 38.06f, 0.21f, 0f ),
						P( 11.68f, 8.04f, -7.18f, D( -0.05f, 0.91f, 0.41f ), D( 0.6f, 0.06f, -0.79f ), 20.89f, -0.71f, 0f ),
					};
					// combo2: back down from the upper left to the lower right
					s.Blows[1] = new[]
					{
						P( 16.85f, 3.53f, -6.22f, D( -0.01f, 0.53f, 0.85f ), D( 0.49f, -0.84f, 0.22f ), 21.04f, -0.79f, 0f ),
						P( 15.8f, 3.86f, -4.4f, D( -0.13f, 0.56f, 0.82f ), D( 0.53f, -0.81f, 0.24f ), 20.06f, -0.28f, 0f ),
						P( 18.82f, -3.07f, -3.64f, D( 0.82f, 0.02f, 0.57f ), D( 0.65f, -0.61f, -0.45f ), 3.46f, -0.42f, 0f ),
						P( 16.97f, -9.19f, -8.14f, D( 0.6f, -0.72f, 0.35f ), D( 0.58f, 0.18f, -0.8f ), -36.66f, -0.23f, 0f ),
						P( 17.97f, -9.44f, -8.43f, D( 0.6f, -0.73f, 0.34f ), D( 0.7f, 0.52f, -0.48f ), -33.97f, -1.87f, 0f ),
					};
					// combo3: over the right shoulder and down across to the lower left
					s.Blows[2] = new[]
					{
						P( 12.3f, -8.07f, 0.55f, D( -0.63f, -0.37f, 0.68f ), D( 0.4f, 0.64f, 0.66f ), -19.51f, -3.7f, 0f ),
						P( 11.31f, -6.53f, 0.13f, D( -0.83f, -0.07f, 0.55f ), D( 0.49f, 0.69f, 0.53f ), -27.78f, -1.9f, 0f ),
						P( 18.3f, -7.12f, -4.59f, D( 0.8f, 0.25f, 0.55f ), D( 0.41f, 0.4f, -0.82f ), 18.5f, 1.78f, 0f ),
						P( 14.05f, 4.74f, -9.6f, D( 0.36f, 0.93f, 0.05f ), D( 0.46f, 0.2f, -0.86f ), 41.5f, 2.49f, 0f ),
						P( 9.05f, 6.2f, -6.84f, D( -0.02f, 0.99f, 0.15f ), D( 0.6f, 0f, -0.8f ), 31.53f, -0.36f, 0f ),
					};
					// The charge: cocked back over the right shoulder; the charged blow a big flat swing across
					s.Held = P( 14f, -10f, 1f, D( -0.55f, -0.45f, 0.7f ), D( 0.51f, 0.76f, 0.41f ), -40f, -1f, 0f );
					s.Blows[3] = new[]
					{
						P( 13f, -11f, 1.5f, D( -0.55f, -0.45f, 0.7f ), D( 0.51f, 0.76f, 0.41f ), -44f, -1f, 0f ),
						P( 12.5f, -11.91f, 4.35f, D( -0.63f, -0.59f, 0.5f ), D( 0.55f, 0.53f, 0.65f ), -40.84f, 0.32f, 0f ),
						P( 22f, -0.07f, -4.4f, D( 0.71f, 0.5f, 0.49f ), D( 0.53f, 0.53f, -0.67f ), 14.6f, 1.61f, 0f ),
						P( 14.52f, 6.15f, -11.36f, D( 0.01f, 0.98f, 0.18f ), D( 0.21f, -0.13f, -0.97f ), 50.81f, -0.18f, 0f ),
						P( 14.49f, 7.55f, -9.22f, D( -0.16f, 0.97f, 0.2f ), D( 0.52f, -0.03f, -0.85f ), 51.3f, 4.33f, 0f ),
					};
					break;
				case SurviveArmsKind.Hammer:
					// Held across: the right hand by the butt low in the middle, the left 5 in up the handle, the handle up
					// to the right so the head rests in view at the upper right (about 28° right, 25° up, 60 in out). The
					// hands stay low (at about the shoulders' height) through every move, or the left arm, reaching across to
					// a hand up at the right, shows its cut end in front of the eyes. Each blow is cocked with the head raised
					// at the upper right corner and the hands at the lower right (from the eyes a sledgehammer's head behind
					// the shoulder is gone, leaving a fist), struck through the middle with both hands low in the view, through
					// soon after (a heavy blow), then the head is let down to the bottom edge and lifted up the right edge to
					// rest (combo3's back up the middle). Keys drawn by eye, then refined offline as the one-handed ones are
					s.Heavy = true;
					s.Ready = P( 32.5f, -13.03f, 8.26f, D( 0.58f, -0.48f, 0.65f ), D( 0.46f, 0.73f, -0.5f ), -10.83f, -0.9f, 19f );
					// Drawn from below the view, the head down ahead at the right: the hands come into the view first, then
					// the head swings up
					s.Low = P( 25.72f, -18.2f, -35.46f, D( 0.67f, -0.37f, -0.65f ), D( 0.35f, -0.07f, 0.93f ), -28.24f, 1.33f, 19f );
					s.Lift = P( 33.49f, -14.22f, -23.08f, D( 0.56f, -0.55f, -0.62f ), D( 0.69f, 0.57f, 0.45f ), -18.29f, -2.59f, 19f );
					s.Breath = 0.35f;
					s.WindBy = new[] { 40, 40, 70, 16 };
					var down = D( 0.5f, 0.2f, -0.85f );
					var lowRight = Sledge( 15f, -4f, -6.8f, D( 0.9f, -0.42f, -0.08f ), D( -0.4f, 0.2f, -0.9f ), -8f, 2f, 3f );
					// combo1: from raised at the right brought down through the middle, the head ending low ahead, then let
					// down to the lower right
					s.Blows[0] = new[]
					{
						P( 29.16f, -18.49f, 3.9f, D( 0.53f, -0.48f, 0.7f ), D( 0.22f, -0.59f, -0.78f ), -16.59f, -0.14f, 19.5f ),
						P( 32.82f, -22.66f, 4.85f, D( 0.5f, -0.57f, 0.65f ), D( 0.35f, -0.4f, -0.85f ), -36.57f, 0.97f, 20f ),
						P( 40.09f, -3.67f, -3.25f, D( 0.96f, -0.27f, 0f ), D( -0.07f, -0.16f, -0.98f ), 0.41f, 4.01f, 19.5f ),
						P( 38.57f, -3.42f, -15.59f, D( 0.91f, -0.1f, -0.4f ), D( -0.35f, 0.32f, -0.88f ), -0.1f, 3.52f, 21f ),
						P( 38.15f, -7.98f, -4.19f, D( 0.82f, -0.53f, -0.2f ), D( 0.12f, 0.96f, -0.26f ), 17.55f, 5.32f, 21f ),
						P( 37.49f, -11.68f, 0.59f, D( 0.67f, -0.58f, 0.46f ), D( 0.4f, 0.71f, -0.58f ), -2.68f, 1.4f, 20f ),
					};
					// combo2: a flat sweep from the right edge across the middle and out at the left, let down below the
					// view and brought back along the bottom to the lower right
					s.Blows[1] = new[]
					{
						P( 33.57f, -24.12f, -4.55f, D( 0.52f, -0.82f, 0.23f ), D( 0.81f, 0.53f, -0.24f ), -23.18f, 3.26f, 19.5f ),
						P( 33.2f, -26.61f, -1.42f, D( 0.65f, -0.76f, -0.05f ), D( 0.49f, 0.53f, 0.7f ), -47.23f, 2.88f, 20f ),
						P( 41.76f, 3.06f, 2.64f, D( 0.99f, -0.05f, 0.12f ), D( 0.11f, 0.95f, 0.29f ), -3.76f, 4.58f, 19.5f ),
						P( 35.94f, 12.94f, -5.33f, D( 0.94f, 0.18f, -0.27f ), D( -0.28f, 0.85f, -0.46f ), 19.08f, 1.27f, 20f ),
						P( 40.62f, 0.33f, -15.04f, D( 0.84f, -0.01f, -0.54f ), D( -0.22f, 0.91f, -0.36f ), 18.84f, 0.99f, 20f ),
						P( 38.67f, -11.76f, -8.11f, D( 0.81f, -0.59f, -0.08f ), D( -0.09f, 0.62f, -0.78f ), 2.98f, 0.74f, 21f ),
					};
					// combo3: hoisted higher at the right and brought down across the middle to the lower left (the other
					// diagonal), then lifted back up it, slower, to rest (swung back along the bottom, the hands dropped out
					// of the view)
					s.Blows[2] = new[]
					{
						P( 27.78f, -19.01f, 3.28f, D( 0.28f, -0.57f, 0.77f ), D( 0.74f, -0.21f, -0.64f ), -23.26f, 1.42f, 19.5f ),
						P( 30.93f, -13.99f, 8.78f, D( 0.53f, -0.63f, 0.57f ), D( 0.53f, 0.01f, -0.85f ), -17.85f, -2.46f, 20f ),
						P( 42.52f, 5.53f, -3.23f, D( 0.92f, 0.34f, 0.18f ), D( 0.23f, 0.04f, -0.97f ), -13.23f, -1.87f, 19.5f ),
						P( 40.62f, 11.96f, -18.9f, D( 0.77f, 0.46f, -0.44f ), D( -0.32f, 0.04f, -0.95f ), 23.72f, 2.68f, 20f ),
						P( 45.31f, 4.71f, -15.77f, D( 0.94f, 0.06f, -0.34f ), D( 0f, -0.84f, -0.55f ), 12.68f, 4.57f, 20f ),
						P( 43.47f, -3.95f, -3.25f, D( 0.97f, 0.21f, 0.15f ), D( 0.16f, 0.13f, -0.98f ), -12.31f, 0.29f, 20f ),
						P( 34.7f, -9.54f, 2f, D( 0.73f, -0.41f, 0.55f ), D( 0.17f, 0.17f, -0.97f ), 4.14f, 1.73f, 20f ),
					};
					// The charge: hoisted at the right, the head at the upper right corner; the charged blow the biggest
					// smash, leaned into
					s.Held = P( 29.37f, -22.3f, 5.8f, D( 0.54f, -0.49f, 0.68f ), D( 0.62f, -0.06f, -0.78f ), -45.43f, -2.2f, 20f );
					s.Blows[3] = new[]
					{
						P( 28.96f, -22.39f, 6.2f, D( 0.6f, -0.44f, 0.66f ), D( 0.68f, 0.27f, -0.68f ), -48.6f, -1.79f, 20f ),
						P( 31.04f, -19.89f, 3.81f, D( 0.54f, -0.62f, 0.57f ), D( 0.12f, -0.44f, -0.89f ), -21.07f, -4.52f, 20f ),
						P( 41.15f, -0.57f, -2.6f, D( 0.97f, -0.23f, 0.1f ), D( 0.05f, -0.1f, -0.99f ), 2.68f, 3.26f, 19.5f ),
						P( 39.82f, 3.15f, -11.46f, D( 0.93f, -0.22f, -0.29f ), D( -0.3f, -0.02f, -0.95f ), -11.58f, 7.5f, 21f ),
						P( 39.25f, -10.89f, -10.53f, D( 0.83f, -0.54f, -0.12f ), D( -0.67f, -0.17f, -0.73f ), 0.04f, -2.41f, 21f ),
					};
					break;
				case SurviveArmsKind.Spear:
					// A low guard: the rear hand low at the right, the front hand 8 in up the haft ahead of it (both in view,
					// the elbows below it), the point below the crosshair. The jab (combo1) and the rising thrust (combo3)
					// draw the rear hand back (the point pulled back and dropped, so the anticipation shows), drive it out
					// through the front hand over 4 frames (the haft sliding through it), hold a moment at full reach and come
					// back. The overhand stab (combo2) and the charge raise the spear over the shoulder (the rear hand up by
					// the ear, the point angled down ahead) and drive it forward and down, the rear hand still high at full
					// reach. Each pose was searched near the one drawn for where both wrists bend least with the haft through
					// both fists (offline, by the probe's measures)
					s.Ready = Haft( new Vector3( 15f, -5.6f, -6.4f ), new Vector3( 65.6f, -2.3f, -16.4f ), -19.3f, 3.1f, 8f );
					// Brought in from upright at the right, the point swung down to the guard
					s.Low = Haft( new Vector3( 13.3f, -6.6f, -15.2f ), new Vector3( 49.2f, -1.2f, -37.8f ), -27.8f, 4f, 6.8f );
					s.Lift = Haft( new Vector3( 14f, -6f, -8f ), new Vector3( 60f, -2.5f, -33f ), -22f, 3.5f, 7.5f );
					s.Breath = 0.3f;
					s.WindBy = new[] { 28, 14, 48, 24 };
					s.Drive = new[] { 4, 4, 4, 4 };
					var settled = Haft( new Vector3( 15.6f, -4.2f, -5.2f ), new Vector3( 64.2f, 1.4f, -12.4f ), -11.5f, 4.8f, 7.5f );
					// combo1: a straight jab, drawn back with the point dropped and turned right, driven into the crosshair
					s.Blows[0] = new[]
					{
						Haft( new Vector3( 10.2f, -8.3f, -4.7f ), new Vector3( 54.3f, -5.3f, -12.5f ), -29.7f, -0.5f, 11.5f ),
						Haft( new Vector3( 9.7f, -8.3f, -4.6f ), new Vector3( 54.3f, -5.8f, -13f ), -31.7f, -0.5f, 11.5f ),
						Haft( new Vector3( 19.9f, -4.1f, -4.7f ), new Vector3( 71.5f, 0.6f, -4f ), -3.6f, 8.1f, 4f ),
						Haft( new Vector3( 20.3f, -4f, -4.7f ), new Vector3( 71.7f, 0.6f, -3.8f ), -3.3f, 8.2f, 4f ),
						settled,
					};
					// combo2: overhand: the spear raised over the right shoulder, the rear hand up by the ear and the point
					// angled down below the crosshair, then driven forward and down, the rear hand still at the eyes' height
					s.Blows[1] = new[]
					{
						Haft( new Vector3( 11f, -7.8f, 1.5f ), new Vector3( 52.5f, -1.1f, -6.9f ), -39f, -0.3f, 10.8f ),
						Haft( new Vector3( 10.6f, -7.6f, 1.6f ), new Vector3( 51.2f, -2.2f, -6.9f ), -40.3f, 0f, 11.1f ),
						Haft( new Vector3( 23.4f, -3.6f, -1f ), new Vector3( 82f, 8f, -21.5f ), -17f, 8f, 4.2f ),
						Haft( new Vector3( 23.8f, -3.6f, -1.2f ), new Vector3( 82.1f, 8f, -22.2f ), -17f, 8f, 4.2f ),
						settled,
					};
					// combo3: a rising thrust, drawn back low (the point dipped), driven up into the crosshair
					s.Blows[2] = new[]
					{
						Haft( new Vector3( 10.4f, -8f, -5.6f ), new Vector3( 50f, -4f, -19.5f ), -29f, -1.8f, 10.2f ),
						Haft( new Vector3( 10.1f, -7.8f, -5.7f ), new Vector3( 50f, -4f, -20.4f ), -30.8f, -1.9f, 10.2f ),
						Haft( new Vector3( 19.3f, -4.1f, -5f ), new Vector3( 75.5f, 1.5f, 0.4f ), -3.6f, 8.6f, 4.5f ),
						Haft( new Vector3( 19.7f, -4f, -5f ), new Vector3( 75.6f, 1.5f, 0.6f ), -3.3f, 8.7f, 4.5f ),
						settled,
					};
					// The charge: held raised overhand (both hands in view, the rear one by the ear, the point level ahead);
					// the charged blow a big overhand lunge from it, leaned into, the point brought down from the crosshair's
					// height to well below it
					// Wound up to the charge and let down from it by way of the right, the butt kept off the face
					s.Lowered = Haft( new Vector3( 13f, -8f, -2f ), new Vector3( 61f, -2f, -12f ), -28f, 1f, 8.5f );
					s.Held = Haft( new Vector3( 11f, -7.6f, 2.8f ), new Vector3( 57.4f, 0f, -8.6f ), -36f, -0.5f, 9.4f );
					s.Blows[3] = new[]
					{
						Haft( new Vector3( 10.8f, -7f, 2.7f ), new Vector3( 57.6f, 1.6f, -9.7f ), -36f, -1.1f, 8.8f ),
						Haft( new Vector3( 11.2f, -8.2f, 2.5f ), new Vector3( 58.3f, 1.6f, -10.8f ), -36f, -1.7f, 8.2f ),
						Haft( new Vector3( 25.4f, -4.4f, -1.6f ), new Vector3( 89f, 10f, -30f ), -2.3f, 12f, 4.2f ),
						Haft( new Vector3( 25.8f, -4.4f, -1.8f ), new Vector3( 89f, 9.6f, -30.6f ), -2f, 12f, 4.2f ),
						settled,
					};
					break;
				default:
					return StyleOf( SurviveArmsKind.OneHanded );
			}
			return s;
		}

		static List<SurviveFpClip> MeleeClips( SurviveArmsKind kind )
		{
			var game = ClipsOf( kind );
			var s = StyleOf( kind );
			var list = new List<SurviveFpClip>();
			if ( game == null ) return list;
			int Frames( SurviveClip c, int cut = 0 ) => Math.Max( 2, ( c?.Frames ?? 30 ) - cut );
			SurviveFpKey[] Hold( SurviveFpPose pose, int frames ) => new[] { K( 0, pose ), K( frames - 1, pose ) };
			SurviveFpKey[] Free( int frames ) => s.Free.Along == Vector3.Zero ? null : Hold( s.Free, frames );
			void Add( string name, int frames, SurviveFpKey[] keys, bool looping = false, SurviveClip hit = null, float breath = 0f, float tremble = 0f )
			{
				var clip = new SurviveFpClip { Name = name, Frames = frames, Looping = looping, Weapon = keys, Free = Free( frames ), Breath = breath, Tremble = tremble };
				if ( hit != null ) { var h = new Hit( hit ); clip.HitStart = h.Start; clip.HitEnd = h.End; clip.WindFrom = keys.Length > 1 ? keys[1].Frame : -1; }
				list.Add( clip );
			}
			int idle = Frames( game.Idle );
			Add( SurviveArms.Names.Idle, idle, Hold( s.Ready, idle ), true, breath: s.Breath * Math.Min( 1f, idle / 90f ) );
			int draw = Frames( game.Draw, DrawCut.GetValueOrDefault( kind ) );
			Add( SurviveArms.Names.Draw, draw, Raise( s.Ready, s.Low, draw, lift: s.Lift ) );
			int holster = Frames( game.Holster );
			Add( SurviveArms.Names.Holster, holster, Raise( s.Ready, s.Low, holster, true, s.Lift ) );
			// The charge: wound up to the held pose over most of its start, held trembling, let down when cancelled
			int start = Frames( game.ChargeStart );
			Add( SurviveArms.Names.ChargeStart, start, s.Lowered is { } passing
				? new[] { K( 0, s.Ready ), K( Math.Max( 1, start * 3 / 4 ) / 2, passing, true ), K( Math.Max( 1, start * 3 / 4 ), s.Held ), K( start - 1, s.Held ) }
				: new[] { K( 0, s.Ready ), K( Math.Max( 1, start * 3 / 4 ), s.Held ), K( start - 1, s.Held ) } );
			int loop = Frames( game.ChargeLoop );
			Add( SurviveArms.Names.ChargeLoop, loop, Hold( s.Held, loop ), true, tremble: 0.12f );
			int hold = Frames( game.ChargeHold );
			Add( SurviveArms.Names.ChargeHold, hold, Hold( s.Held, hold ), true, tremble: 0.12f );
			int cancel = Frames( game.ChargeCancel );
			Add( SurviveArms.Names.ChargeCancel, cancel, s.Lowered is { } lowered
				? new[] { K( 0, s.Held ), K( Math.Max( 1, cancel - 4 ) / 2, lowered, true ), K( Math.Max( 1, cancel - 4 ), s.Ready ), K( cancel - 1, s.Ready ) }
				: new[] { K( 0, s.Held ), K( Math.Max( 1, cancel - 4 ), s.Ready ), K( cancel - 1, s.Ready ) } );
			int charged = Frames( game.ChargedStrike );
			Add( SurviveArms.Names.Charged, charged, s.Drive != null ? Lunge( game.ChargedStrike, s.Held, s.Ready, s.WindBy[3], s.Blows[3], charged, s.Drive[3] )
				: Blow( game.ChargedStrike, s.Held, s.Ready, s.WindBy[3], s.Blows[3], charged, s.Heavy, s.Dip ), hit: game.ChargedStrike );
			for ( int i = 0; i < 3 && game.Combo != null && i < game.Combo.Length; i++ )
			{
				int frames = Frames( game.Combo[i] );
				Add( $"combo{i + 1}", frames, s.Drive != null ? Lunge( game.Combo[i], s.Ready, s.Ready, s.WindBy[i], s.Blows[i], frames, s.Drive[i], s.Lowered )
					: Blow( game.Combo[i], s.Ready, s.Ready, s.WindBy[i], s.Blows[i], frames, s.Heavy, s.Dip ), hit: game.Combo[i] );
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
			list.Add( Clip( SurviveArms.Names.Draw, draw, Raise( rest, low, draw, lift: P( 17f, 10f, -9.5f, D( 0.95f, -0.1f, 0f ), D( 0.1f, -1f, -0.35f ), -10f ) ), new[] { K( 0, handRest ) } ) );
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

		/// <summary>Where the shoulders are (view space) with the body turned and leaned (right, left).</summary>
		public (Vector3 Right, Vector3 Left) Shoulders( float twist, float lean )
		{
			var turn = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, twist * MathF.PI / 180f );
			var pivot = ( arms[0].Shoulder + arms[1].Shoulder ) * 0.5f;
			var shift = new Vector3( lean, 0f, -0.3f * Math.Abs( lean ) );
			return (pivot + Vector3.Transform( arms[0].Shoulder - pivot, turn ) + shift, pivot + Vector3.Transform( arms[1].Shoulder - pivot, turn ) + shift);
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
			for ( int i = 0; i < SwingSteps; i++ )
				costs[i] = Swing( arm, reached.Shoulder, reached.N, reached.X, reached.R, reached.D, reached.E1, reached.E2, target, SwingAngle( i ), out _, out _, out _, out _, out _ );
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
		/// How much an elbow up in the view (above 33° below the middle), or above its wrist, costs the swing that puts it
		/// there: the bare forearm's cut end at the elbow shows as a lump in front of the eyes.
		/// </summary>
		const float ElbowWeight = 10f;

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
			// Kept below the view: an elbow up in it shows the arm end-on, a lump in front of the eyes (weighed in smoothly
			// from the view's sides and the eyes' plane, so the swing doesn't jump as the elbow crosses them)
			float ahead = Smooth01( elbow.X / 2f ) * Smooth01( ( 1.25f * elbow.X - Math.Abs( elbow.Y ) ) / ( 0.3f * Math.Max( 0f, elbow.X ) + 1f ) );
			if ( ahead > 0f ) cost += ElbowWeight * ahead * Sq( Math.Max( 0f, elbow.Z + 0.65f * elbow.X ) / 3f );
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
