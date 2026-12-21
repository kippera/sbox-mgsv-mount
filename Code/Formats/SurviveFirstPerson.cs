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
		/// Where a melee weapon's right_hand point sits on the right hand bone: the body's CNP_RIGHT_HAND (3.15 in along the
		/// hand), turned -90° about the hand's thumb line, so the edge or striking face (the weapon's -Z) lies along the
		/// knuckles. The game's clips swing every class knuckles first (the hand's -Y leads through each hit window), and the
		/// models' edges, axe bits and hammer faces lie along -Z, so the unturned point would strike with the flat (inferred).
		/// A spear's rear hand is turned +90° instead, palm up under the haft at the hip with the knuckles along +Z, the front
		/// hand's (-Z) the other way: each forearm then comes to the haft from its own side.
		/// </summary>
		public static BoneTransform RightGrip( BoneTransform rightPoint, SurviveArmsKind kind ) =>
			rightPoint.Then( new BoneTransform( Vector3.Zero, kind == SurviveArmsKind.Spear ? RollOut : RollIn ) );

		/// <summary>Where the left hand closes on a grip: CNP_LEFT_HAND turned as the right's is (mirrored), knuckles along the grip's -Z, thumb along +X.</summary>
		public static BoneTransform LeftGrip( BoneTransform leftPoint ) => leftPoint.Then( new BoneTransform( Vector3.Zero, RollOut ) );

		/// <summary>
		/// The bow's left_hand point on the left hand bone: the riser (the bow's +Z) up the thumb line through the fist and
		/// the arrow (+X) along the knuckles, the bow's back to the back of the hand. Replaces the game's hand rule, which
		/// lays the bow on its side.
		/// </summary>
		public static BoneTransform BowGrip( BoneTransform leftPoint ) => LeftGrip( leftPoint ).Then( new BoneTransform( Vector3.Zero, Quaternion.CreateFromAxisAngle( Vector3.UnitY, MathF.PI / 2 ) ) );

		/// <summary>
		/// Where the left hand holds each two-handed kind, along the weapon from its right_hand point (inches; every weapon
		/// of a class has its left_hand point there: the two-handed blades and bats 5.5 in down the handle, hammers 23.6, a
		/// spear's front hand 19.7 up the haft from its rear one). The arms model is one per class, so it's the class's.
		/// </summary>
		public static readonly Dictionary<SurviveArmsKind, Vector3> OffGrip = new Dictionary<SurviveArmsKind, Vector3>
		{
			[SurviveArmsKind.TwoHanded] = new Vector3( -5.51f, 0f, 0f ),
			[SurviveArmsKind.Hammer] = new Vector3( -23.62f, 0f, 0f ),
			[SurviveArmsKind.Spear] = new Vector3( 19.69f, 0f, 0f ),
		};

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
			var rig = new SurviveFpRig( geometry, rightFingers, leftFingers );
			var result = new List<SurviveFpBaked>();
			if ( !rig.Valid ) return result;
			bool bow = kind == SurviveArmsKind.Bow;
			var rightGrip = RightGrip( rightPoint, kind );
			var leftGrip = LeftGrip( leftPoint );
			var bowGrip = BowGrip( leftPoint );
			bool twoHands = OffGrip.TryGetValue( kind, out var off );
			var clips = Clips( kind );

			// The hands' targets and the body's turn and lean on a frame
			(BoneTransform Right, BoneTransform Left, BoneTransform Grip, float Twist, float Lean) Targets( SurviveFpClip clip, int f )
			{
				var pose = WeaponAt( clip, f );
				var grip = pose.Transform;
				var free = clip.Free != null && clip.Free.Length > 0 ? Sample( clip.Free, f ).Transform : (BoneTransform?)null;
				if ( bow ) return (( free ?? grip ).Then( PlayerArms.Inverse( rightGrip ) ), grip.Then( PlayerArms.Inverse( bowGrip ) ), grip, pose.Twist, pose.Lean);
				var left = twoHands ? grip.Then( new BoneTransform( off + Vector3.Normalize( -off ) * pose.Slide, Quaternion.Identity ) ).Then( PlayerArms.Inverse( leftGrip ) )
					: ( free ?? grip ).Then( PlayerArms.Inverse( leftGrip ) );
				return (grip.Then( PlayerArms.Inverse( rightGrip ) ), left, grip, pose.Twist, pose.Lean);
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
				// Forward from the elbows the clip before left, and back from those the next one starts with
				var forward = (new float[clip.Frames], new float[clip.Frames]);
				var backward = (new float[clip.Frames], new float[clip.Frames]);
				rig.Reset();
				for ( int f = 0; f < clip.Frames; f++ )
				{
					var t = Targets( clip, f );
					var solved = f == 0 ? rig.Pose( t.Right, t.Left, t.Twist, t.Lean, startRight, startLeft ) : rig.Pose( t.Right, t.Left, t.Twist, t.Lean );
					forward.Item1[f] = solved.RightSwivel;
					forward.Item2[f] = solved.LeftSwivel;
				}
				rig.Reset();
				for ( int f = clip.Frames - 1; f >= 0; f-- )
				{
					var t = Targets( clip, f );
					var solved = f == clip.Frames - 1 ? rig.Pose( t.Right, t.Left, t.Twist, t.Lean, endRight, endLeft ) : rig.Pose( t.Right, t.Left, t.Twist, t.Lean );
					backward.Item1[f] = solved.RightSwivel;
					backward.Item2[f] = solved.LeftSwivel;
				}
				bool fromStart = !float.IsNaN( startRight ), toEnd = !float.IsNaN( endRight );
				// The frame from which the hands stay where the clip leaves them (a blow back at the ready): crossed over by then
				var last = Targets( clip, clip.Frames - 1 );
				int still = clip.Frames - 1;
				while ( still > 0 && Targets( clip, still - 1 ) is var t && Vector3.Distance( t.Right.Position, last.Right.Position ) < 0.01f && Vector3.Distance( t.Left.Position, last.Left.Position ) < 0.01f ) still--;
				swivels[clip.Name] = (Smooth( Join( forward.Item1, backward.Item1, fromStart, toEnd, still ), false ), Smooth( Join( forward.Item2, backward.Item2, fromStart, toEnd, still ), false ));
			}

			foreach ( var clip in clips )
			{
				var baked = new SurviveFpBaked { Clip = clip, Locals = new BoneTransform[clip.Frames][], Grip = new BoneTransform[clip.Frames] };
				var (r, l) = swivels[clip.Name];
				for ( int f = 0; f < clip.Frames; f++ )
				{
					var t = Targets( clip, f );
					var solved = rig.Pose( t.Right, t.Left, t.Twist, t.Lean, r[f], l[f] );
					baked.Locals[f] = solved.Locals;
					baked.Grip[f] = t.Grip;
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
		/// One elbow's swings through a clip from its forward solve and its backward one: the forward where it must meet
		/// the clip before, the backward where it must meet the next, crossing over (eased, over a few frames) where the
		/// two are nearest (and done by <paramref name="by"/> where the clip leaves room).
		/// </summary>
		static float[] Join( float[] forward, float[] backward, bool fromStart, bool toEnd, int by )
		{
			int n = forward.Length;
			if ( !toEnd || n < 2 ) return forward;
			if ( !fromStart ) return backward;
			var d = new float[n];
			int cross = 0;
			for ( int f = 0; f < n; f++ )
			{
				d[f] = WrapAngle( backward[f] - forward[f] );
				if ( Math.Abs( d[f] ) < Math.Abs( d[cross] ) - 1e-4f ) cross = f;
			}
			// The crossing eased over 16 frames (the whole clip when shorter), kept inside the clip: the forward at its first
			// frame, the backward at its last
			int half = Math.Min( 8, ( n - 1 ) / 2 );
			int from = Math.Clamp( cross - half, 0, Math.Max( 0, Math.Min( n - 1, by ) - 2 * half ) );
			var result = new float[n];
			for ( int f = 0; f < n; f++ )
			{
				float t = half == 0 ? ( f == n - 1 ? 1f : 0f ) : Math.Clamp( ( f - from ) / ( 2f * half ), 0f, 1f );
				t = t * t * ( 3f - 2f * t );
				result[f] = forward[f] + d[f] * t;
			}
			return result;
		}

		/// <summary>
		/// An elbow's swings eased from frame to frame (the solve picks them 5° apart, a jerk of an inch at the elbow), a
		/// loop's around its end, another clip's with its first and last frames kept (they meet the clips either side).
		/// </summary>
		static float[] Smooth( float[] angles, bool loop )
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
		/// that way, its forearm in from the left), the body turned by <paramref name="twist"/>.
		/// </summary>
		static SurviveFpPose Haft( Vector3 rear, Vector3 aim, float twist ) => new SurviveFpPose( rear, Vector3.Normalize( aim - rear ), D( 0f, -1f, 0f ), twist );

		/// <summary>
		/// A blow's keys: from <paramref name="ready"/> wound up to <paramref name="wind"/> by <paramref name="windBy"/>,
		/// coiling on to <paramref name="cocked"/> until just before the hit, struck through <paramref name="cross"/> at the
		/// hit's start (the weapon crossing the view early in a long hit window, so the blow is fast), on to
		/// <paramref name="through"/> by the hit's end, eased out to <paramref name="settle"/>, and back to
		/// <paramref name="ready"/> about when the weapon goes back to its idle (the hit's end and 0.3 s), held there to
		/// the clip's end.
		/// </summary>
		static SurviveFpKey[] Blow( SurviveClip clip, SurviveFpPose start, SurviveFpPose ready, int windBy, SurviveFpPose wind, SurviveFpPose cocked, SurviveFpPose cross, SurviveFpPose through, SurviveFpPose settle, int frames )
		{
			var hit = new Hit( clip );
			int strike = Math.Max( 2, hit.Start - 3 );
			int coil = Math.Clamp( windBy, 1, strike - 1 );
			int crossAt = Math.Min( hit.Middle, hit.Start + 3 );
			int after = Math.Max( crossAt + 5, hit.End + 2 ), eased = after + 7, back = Math.Min( frames - 1, Math.Max( eased + 8, hit.End + 20 ) );
			// Halfway back the off hand still as far up a long handle as it was (its butt kept off the face as it turns)
			var half = new SurviveFpPose( Vector3.Lerp( settle.At, ready.At, 0.5f ), Vector3.Normalize( settle.Along + ready.Along ), Vector3.Normalize( settle.Facing + ready.Facing ),
				( settle.Twist + ready.Twist ) * 0.5f, ( settle.Lean + ready.Lean ) * 0.5f, Math.Max( settle.Slide, ready.Slide ) );
			return new[]
			{
				K( 0, start ), K( coil, wind ), K( strike, cocked ), K( crossAt, cross, true ), K( after, through, true ), K( eased, settle ), K( ( eased + back ) / 2, half, true ), K( back, ready ), K( frames - 1, ready ),
			};
		}

		/// <summary>The weapon brought up from below the view into <paramref name="ready"/> (a draw), or taken down out of it (a holster).</summary>
		static SurviveFpKey[] Raise( SurviveFpPose ready, SurviveFpPose low, int frames, bool down = false )
		{
			int last = Math.Max( 1, frames - 1 );
			var mid = new SurviveFpPose( Vector3.Lerp( low.At, ready.At, 0.6f ) + new Vector3( 0f, 0f, 1.5f ), Vector3.Lerp( low.Along, ready.Along, 0.7f ), Vector3.Lerp( low.Facing, ready.Facing, 0.7f ), ready.Twist, ready.Lean, ( low.Slide + ready.Slide ) * 0.5f );
			return down
				? new[] { K( 0, ready ), K( last / 3, mid, true ), K( last, low ) }
				: new[] { K( 0, low ), K( last * 2 / 3, mid, true ), K( last, ready ) };
		}

		/// <summary>One kind's melee poses: ready, the charge held, and each blow's wind-up, cocked, crossing, through and settled poses.</summary>
		sealed class MeleeStyle
		{
			public SurviveFpPose Ready, Low, Held;
			public SurviveFpPose[][] Blows = new SurviveFpPose[4][];
			public int[] WindBy = { 14, 14, 14, 10 };
			public SurviveFpPose Free;
			public float Breath = 0.25f;
		}

		static MeleeStyle StyleOf( SurviveArmsKind kind )
		{
			var s = new MeleeStyle();
			switch ( kind )
			{
				case SurviveArmsKind.OneHanded:
					// The blade up and forward from a fist low at the right, its edge ahead; the free hand low at the left
					s.Ready = P( 15f, -8f, -7.5f, D( 0.5f, 0.18f, 0.85f ), D( 1f, 0f, -0.45f ) );
					s.Low = P( 11f, -11f, -26f, D( 0.6f, 0.1f, -0.4f ), D( 0.4f, 0f, 0.9f ) );
					s.Free = P( 12f, 11f, -21f, D( 0.3f, -0.2f, 0.9f ), D( 1f, 0.2f, 0f ) );
					s.WindBy = new[] { 12, 18, 24, 12 };
					// combo1: forehand cut from the upper right down to the lower left
					s.Blows[0] = new[]
					{
						P( 14f, -11f, 0f, D( -0.2f, -0.45f, 0.87f ), D( 0.4f, 0.8f, 0.2f ), -15f ),
						P( 13f, -12f, 1.5f, D( -0.3f, -0.45f, 0.85f ), D( 0.4f, 0.8f, 0.2f ), -20f ),
						P( 19f, -3f, -4f, D( 0.55f, 0.8f, 0.25f ), D( 0.1f, 0.5f, -0.85f ), 10f ),
						P( 15f, 7f, -12f, D( 0.3f, 0.9f, -0.3f ), D( 0f, 0.3f, -0.95f ), 25f ),
						P( 14f, 8f, -13.5f, D( 0.25f, 0.9f, -0.35f ), D( 0f, 0.3f, -0.95f ), 28f ),
					};
					// combo2: backhand from the left across to the right
					s.Blows[1] = new[]
					{
						P( 16f, 5f, -10f, D( 0.1f, 0.75f, 0.65f ), D( -0.1f, -1f, 0.1f ), 25f ),
						P( 15.5f, 6f, -10f, D( 0.05f, 0.8f, 0.6f ), D( -0.1f, -1f, 0.1f ), 30f ),
						P( 19f, -3f, -6f, D( 0.5f, 0.05f, 0.85f ), D( 0f, -1f, 0f ), 0f ),
						P( 14f, -14f, -8f, D( 0.3f, -0.8f, 0.5f ), D( -0.4f, -0.5f, -0.6f ), -20f ),
						P( 13f, -15f, -9f, D( 0.3f, -0.8f, 0.45f ), D( -0.4f, -0.5f, -0.6f ), -22f ),
					};
					// combo3: overhead chop, the blade over the head and down through the middle
					s.Blows[2] = new[]
					{
						P( 12f, -7f, 4f, D( -0.6f, 0.05f, 0.8f ), D( 0.8f, 0f, 0.6f ), -5f, -2f ),
						P( 11f, -7f, 5.5f, D( -0.7f, 0.05f, 0.7f ), D( 0.7f, 0f, 0.7f ), -5f, -3f ),
						P( 21f, -4f, -3f, D( 0.85f, 0.08f, 0.5f ), D( 0.5f, 0f, -0.85f ), 0f, 3f ),
						P( 16f, -3f, -17f, D( 0.6f, 0.1f, -0.8f ), D( -0.8f, 0f, -0.6f ), 0f, 2f ),
						P( 15f, -3f, -18f, D( 0.55f, 0.1f, -0.85f ), D( -0.8f, 0f, -0.55f ), 0f, 2f ),
					};
					// The charge: the blade cocked high at the right edge; the charged blow a big cut down to the lower left
					s.Held = P( 14f, -11f, 3f, D( -0.5f, -0.35f, 0.8f ), D( 0.45f, 0.75f, 0.45f ), -25f, -1f );
					s.Blows[3] = new[]
					{
						s.Held.Moved( new Vector3( -1f, -1f, 1f ), -5f ),
						s.Held.Moved( new Vector3( -2f, -1.5f, 1.5f ), -8f ),
						P( 20f, -2f, -4f, D( 0.55f, 0.75f, 0.35f ), D( 0.15f, 0.5f, -0.85f ), 15f, 3f ),
						P( 15f, 9f, -13f, D( 0.25f, 0.9f, -0.35f ), D( 0f, 0.3f, -0.95f ), 32f, 3f ),
						P( 14f, 10f, -15f, D( 0.2f, 0.9f, -0.4f ), D( 0f, 0.3f, -0.95f ), 34f, 2f ),
					};
					break;
				case SurviveArmsKind.TwoHanded:
					// Both hands low at the right, the bat or axe up the right side, its face ahead
					s.Ready = P( 15f, -7f, -8f, D( 0.4f, 0f, 0.92f ), D( 1f, 0f, -0.4f ) );
					s.Low = P( 10f, -4f, -21f, D( 0.4f, 0f, 0.92f ), D( 1f, 0f, -0.4f ) );
					s.WindBy = new[] { 34, 18, 30, 12 };
					// combo1: a flat swing from the right across to the left
					s.Blows[0] = new[]
					{
						P( 13f, -12f, -3f, D( -0.3f, -0.5f, 0.8f ), D( 0.3f, 0.9f, 0.2f ), -30f ),
						P( 12f, -13f, -2f, D( -0.4f, -0.5f, 0.75f ), D( 0.3f, 0.9f, 0.2f ), -38f ),
						P( 20f, -2f, -5f, D( 0.75f, 0.65f, 0.1f ), D( -0.5f, 0.85f, 0f ), 10f ),
						P( 14f, 10f, -9f, D( -0.1f, 0.95f, 0.3f ), D( -0.9f, 0f, -0.2f ), 40f ),
						P( 13f, 11f, -10f, D( -0.15f, 0.95f, 0.25f ), D( -0.9f, 0f, -0.2f ), 42f ),
					};
					// combo2: back down from the upper left to the lower right
					s.Blows[1] = new[]
					{
						P( 16f, 3f, -11f, D( -0.05f, 0.6f, 0.8f ), D( 0.3f, -0.9f, 0.2f ), 20f ),
						P( 15.5f, 3.5f, -10.5f, D( -0.15f, 0.6f, 0.78f ), D( 0.3f, -0.9f, 0.2f ), 23f ),
						P( 20f, -2f, -6f, D( 0.75f, 0.1f, 0.65f ), D( 0.1f, -0.95f, -0.2f ), 0f ),
						P( 15f, -12f, -11f, D( 0.55f, -0.8f, 0.2f ), D( -0.6f, -0.4f, -0.6f ), -20f ),
						P( 14.5f, -12.5f, -11.5f, D( 0.5f, -0.8f, 0.25f ), D( -0.6f, -0.4f, -0.6f ), -22f ),
					};
					// combo3: over the right shoulder and down across to the lower left
					s.Blows[2] = new[]
					{
						P( 13f, -10f, 1f, D( -0.6f, -0.3f, 0.75f ), D( 0.6f, 0.4f, 0.6f ), -15f, -2f ),
						P( 12f, -10.5f, 2f, D( -0.7f, -0.3f, 0.65f ), D( 0.6f, 0.4f, 0.6f ), -18f, -3f ),
						P( 21f, -3f, -2f, D( 0.8f, 0.35f, 0.5f ), D( 0.3f, 0.5f, -0.8f ), 5f, 3f ),
						P( 15f, 7f, -16f, D( 0.35f, 0.6f, -0.7f ), D( -0.3f, 0.4f, -0.85f ), 25f, 2f ),
						P( 14f, 8f, -17f, D( 0.3f, 0.6f, -0.75f ), D( -0.3f, 0.4f, -0.85f ), 27f, 2f ),
					};
					// The charge: cocked back over the right shoulder; the charged blow a big flat swing across
					s.Held = P( 13f, -11f, 2f, D( -0.6f, -0.45f, 0.65f ), D( 0.5f, 0.75f, 0.4f ), -40f, -1f );
					s.Blows[3] = new[]
					{
						s.Held.Moved( new Vector3( -1f, -1f, 0.5f ), -4f ),
						s.Held.Moved( new Vector3( -1.5f, -1.5f, 1f ), -6f ),
						P( 21f, -2f, -4f, D( 0.7f, 0.7f, 0.15f ), D( -0.6f, 0.75f, 0f ), 15f, 3f ),
						P( 14f, 11f, -8f, D( -0.1f, 0.95f, 0.3f ), D( -0.9f, 0f, -0.2f ), 45f, 3f ),
						P( 13f, 12f, -9f, D( -0.15f, 0.95f, 0.25f ), D( -0.9f, 0f, -0.2f ), 47f, 2f ),
					};
					break;
				case SurviveArmsKind.Hammer:
					// The handle across the body, the head up at the right, the left hand low on the end; the hands slide
					// together on the handle for the blows (a sledgehammer swung short)
					s.Ready = P( 14f, -6f, -5f, D( 0.3f, -0.35f, 0.88f ), D( 1f, 0f, -0.3f ) );
					s.Low = P( 14f, -6f, -11f, D( 0.3f, -0.35f, 0.88f ), D( 1f, 0f, -0.3f ), 0f, 0f, 6f );
					s.Breath = 0.35f;
					s.WindBy = new[] { 70, 60, 110, 16 };
					// combo1: raised over the right shoulder and brought down through the middle
					s.Blows[0] = new[]
					{
						P( 11f, -9f, 0f, D( -0.25f, -0.2f, 0.95f ), D( 0.95f, 0.1f, 0.25f ), -10f, -2f, 6f ),
						P( 10f, -9f, 1f, D( -0.35f, -0.2f, 0.9f ), D( 0.9f, 0.1f, 0.35f ), -12f, -3f, 6f ),
						P( 21f, -3f, -7f, D( 0.75f, 0.05f, 0.65f ), D( 0.65f, 0f, -0.75f ), 0f, 2f, 12f ),
						P( 20f, -2.5f, -16f, D( 0.93f, 0.05f, -0.3f ), D( -0.3f, 0f, -0.93f ), 0f, 2f, 14f ),
						P( 19f, -3f, -16f, D( 0.95f, 0.02f, -0.25f ), D( -0.25f, 0f, -0.95f ), 0f, 1.5f, 14f ),
					};
					// combo2: a sweep from the right across to the left
					s.Blows[1] = new[]
					{
						P( 10f, -13f, -2f, D( -0.4f, -0.7f, 0.55f ), D( 0.3f, 0.7f, 0.6f ), -35f, 0f, 8f ),
						P( 9f, -14f, -1f, D( -0.45f, -0.7f, 0.5f ), D( 0.3f, 0.7f, 0.6f ), -40f, 0f, 9f ),
						P( 19f, -2f, -6f, D( 0.85f, 0.5f, 0.15f ), D( -0.5f, 0.85f, 0f ), 5f, 0f, 12f ),
						P( 12f, 11f, -8f, D( -0.2f, 0.9f, 0.3f ), D( -0.9f, -0.1f, -0.2f ), 40f, 0f, 12f ),
						P( 11f, 12f, -9f, D( -0.25f, 0.9f, 0.25f ), D( -0.9f, -0.1f, -0.2f ), 42f, 0f, 12f ),
					};
					// combo3: back the other way, from the left across to the right
					s.Blows[2] = new[]
					{
						P( 14f, 4f, -11f, D( -0.3f, 0.75f, 0.55f ), D( 0.3f, -0.8f, 0.4f ), 8f, 0f, 16f ),
						P( 13.5f, 4.5f, -10.5f, D( -0.35f, 0.75f, 0.5f ), D( 0.3f, -0.8f, 0.4f ), 10f, 0f, 16f ),
						P( 19f, -2f, -5f, D( 0.9f, -0.3f, 0.25f ), D( -0.3f, -0.95f, 0f ), 0f, 2f, 12f ),
						P( 10f, -14f, -9f, D( -0.3f, -0.85f, 0.4f ), D( -0.9f, 0.3f, -0.2f ), -35f, 1f, 12f ),
						P( 9f, -15f, -11f, D( -0.35f, -0.85f, 0.35f ), D( -0.9f, 0.3f, -0.2f ), -37f, 1f, 12f ),
					};
					// The charge: hoisted over the right shoulder; the charged blow the biggest smash
					s.Held = P( 11f, -9f, 1f, D( -0.3f, -0.2f, 0.93f ), D( 0.93f, 0.1f, 0.3f ), -12f, -3f, 6f );
					s.Blows[3] = new[]
					{
						s.Held.Moved( new Vector3( -1f, -0.5f, 1f ), -2f, -1f ),
						s.Held.Moved( new Vector3( -1.5f, -0.5f, 1.5f ), -3f, -1f ),
						P( 22f, -3f, -7f, D( 0.75f, 0.05f, 0.65f ), D( 0.65f, 0f, -0.75f ), 0f, 2f, 12f ),
						P( 21f, -2.5f, -16f, D( 0.93f, 0.05f, -0.3f ), D( -0.3f, 0f, -0.93f ), 0f, 2f, 14f ),
						P( 20f, -3f, -16f, D( 0.95f, 0.02f, -0.25f ), D( -0.25f, 0f, -0.95f ), 0f, 1.5f, 14f ),
					};
					break;
				case SurviveArmsKind.Spear:
					// The haft in from the lower right, the rear hand by the hip and the front one ahead, the point just
					// below and right of the crosshair; the body side-on. The thrusts drive both hands along it
					s.Ready = Haft( new Vector3( -4f, -12f, -13f ), new Vector3( 52f, -2.5f, -3f ), -25f );
					s.Low = Haft( new Vector3( -3f, -11f, -21f ), new Vector3( 45f, -5f, -24f ), -30f );
					s.Breath = 0.3f;
					s.WindBy = new[] { 30, 26, 50, 8 };
					SurviveFpPose Thrust( SurviveFpPose from, float reach, float twist = 0f, float lean = 0f ) =>
						new SurviveFpPose( from.At + from.Along * reach, from.Along, from.Facing, from.Twist + twist, from.Lean + lean, from.Slide );
					// combo1: drawn back and driven straight out along the crosshair
					var aimed = Haft( new Vector3( -4f, -11f, -14f ), new Vector3( 52f, -1f, -2f ), -25f );
					s.Blows[0] = new[] { Thrust( aimed, -6f, -4f ), Thrust( aimed, -7f, -5f ), Thrust( aimed, 6f, 2f, 7f ), Thrust( aimed, 10f, 3f, 10f ), Thrust( aimed, 9f, 3f, 9f ) };
					// combo2: a second thrust a little higher, the haft turned in
					var high = Haft( new Vector3( -3f, -12f, -12f ), new Vector3( 52f, 0f, 1f ), -25f );
					s.Blows[1] = new[] { Thrust( high, -6f, -5f ), Thrust( high, -7f, -6f ), Thrust( high, 6f, 2f, 7f ), Thrust( high, 10f, 3f, 10f ), Thrust( high, 9f, 3f, 9f ) };
					// combo3: a long lunge from deep back
					s.Blows[2] = new[] { Thrust( aimed, -9f, -7f, -2f ), Thrust( aimed, -10f, -8f, -2f ), Thrust( aimed, 7f, 3f, 9f ), Thrust( aimed, 12f, 4f, 12f ), Thrust( aimed, 11f, 4f, 11f ) };
					// The charge: drawn far back and low; the charged blow the longest lunge
					s.Held = Thrust( Haft( new Vector3( -4f, -12f, -16f ), new Vector3( 52f, -2f, -4f ), -30f ), -5f, 0f, -2f );
					s.Blows[3] = new[] { Thrust( s.Held, -1f ), Thrust( s.Held, -2f ), Thrust( aimed, 7f, 4f, 10f ), Thrust( aimed, 13f, 5f, 13f ), Thrust( aimed, 12f, 5f, 12f ) };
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
				if ( hit != null ) { var h = new Hit( hit ); clip.HitStart = h.Start; clip.HitEnd = h.End; }
				list.Add( clip );
			}
			int idle = Frames( game.Idle );
			Add( SurviveArms.Names.Idle, idle, Hold( s.Ready, idle ), true, breath: s.Breath * Math.Min( 1f, idle / 90f ) );
			int draw = Frames( game.Draw, DrawCut.GetValueOrDefault( kind ) );
			Add( SurviveArms.Names.Draw, draw, Raise( s.Ready, s.Low, draw ) );
			int holster = Frames( game.Holster );
			Add( SurviveArms.Names.Holster, holster, Raise( s.Ready, s.Low, holster, true ) );
			// The charge: wound up to the held pose over most of its start, held trembling, let down when cancelled
			int start = Frames( game.ChargeStart );
			Add( SurviveArms.Names.ChargeStart, start, new[] { K( 0, s.Ready ), K( Math.Max( 1, start * 3 / 4 ), s.Held ), K( start - 1, s.Held ) } );
			int loop = Frames( game.ChargeLoop );
			Add( SurviveArms.Names.ChargeLoop, loop, Hold( s.Held, loop ), true, tremble: 0.12f );
			int hold = Frames( game.ChargeHold );
			Add( SurviveArms.Names.ChargeHold, hold, Hold( s.Held, hold ), true, tremble: 0.12f );
			int cancel = Frames( game.ChargeCancel );
			Add( SurviveArms.Names.ChargeCancel, cancel, new[] { K( 0, s.Held ), K( Math.Max( 1, cancel - 4 ), s.Ready ), K( cancel - 1, s.Ready ) } );
			int charged = Frames( game.ChargedStrike );
			var c = s.Blows[3];
			Add( SurviveArms.Names.Charged, charged, Blow( game.ChargedStrike, s.Held, s.Ready, s.WindBy[3], c[0], c[1], c[2], c[3], c[4], charged ), hit: game.ChargedStrike );
			for ( int i = 0; i < 3 && game.Combo != null && i < game.Combo.Length; i++ )
			{
				var b = s.Blows[i];
				int frames = Frames( game.Combo[i] );
				Add( $"combo{i + 1}", frames, Blow( game.Combo[i], s.Ready, s.Ready, s.WindBy[i], b[0], b[1], b[2], b[3], b[4], frames ), hit: game.Combo[i] );
			}
			return list;
		}

		static List<SurviveFpClip> BowClips()
		{
			var game = SurviveWeaponClips.Bow;
			var list = new List<SurviveFpClip>();
			// At rest the bow upright in the left hand at the left, the string hand low at the right
			var rest = P( 16f, 9f, -9f, D( 0.95f, -0.15f, 0.2f ), D( 0.1f, 0.25f, -1f ), -10f );
			var low = P( 13f, 11f, -27f, D( 0.9f, 0f, -0.3f ), D( 0.3f, 0.3f, -1f ), -10f );
			var handRest = P( 11f, -10f, -21f, D( 0.3f, 0.2f, 0.9f ), D( 1f, 0.1f, 0.1f ) );
			// Full draw: the arrow from the cheek, just right of and below the eye, to the bow ahead at the left of the
			// middle, the bow's top leaning left; the body turned side-on
			var nock = new Vector3( 4f, 0.5f, -7.5f );
			var along = Vector3.Normalize( new Vector3( 90f, 0f, 0f ) - nock );
			var aimAt = nock + along * 22f;
			var aim = new SurviveFpPose( aimAt, along, D( 0f, -0.8f, -1f ), -35f );
			aim = aim.Moved( aimAt - aim.Transform.Apply( new Vector3( 0f, 0f, 4.29f ) ) );
			var stringRest = aim.Transform.Apply( new Vector3( -8.82f, 0f, 4.29f ) );
			var hook = new SurviveFpPose( stringRest, D( 0.1f, 0.25f, 1f ), along );
			var drawn = new SurviveFpPose( nock, D( 0.1f, 0.25f, 1f ), along );
			SurviveFpClip Clip( string name, int frames, SurviveFpKey[] bow, SurviveFpKey[] hand, bool looping = false, float tremble = 0f ) =>
				new SurviveFpClip { Name = name, Frames = Math.Max( 1, frames ), Looping = looping, Weapon = bow, Free = hand, Tremble = tremble };
			list.Add( Clip( SurviveArms.Names.Idle, 1, new[] { K( 0, rest ) }, new[] { K( 0, handRest ) }, true ) );
			int draw = Math.Max( 2, ( game.Ready?.Frames ?? 32 ) - BowDrawCut );
			list.Add( Clip( SurviveArms.Names.Draw, draw, Raise( rest, low, draw ), new[] { K( 0, handRest ) } ) );
			int pull = game.Draw?.Frames ?? 68;
			list.Add( Clip( SurviveArms.Names.BowDraw, pull,
				new[] { K( 0, rest ), K( 18, aim ), K( pull - 1, aim ) },
				new[] { K( 0, handRest ), K( 18, hook ), K( 22, hook ), K( pull - 8, drawn ), K( pull - 1, drawn ) } ) );
			int hold = game.Hold?.Frames ?? 150;
			list.Add( Clip( SurviveArms.Names.BowHold, hold, new[] { K( 0, aim ), K( hold - 1, aim ) }, new[] { K( 0, drawn ), K( hold - 1, drawn ) }, true, 0.06f ) );
			int release = game.Release?.Frames ?? 35;
			var kicked = aim.Moved( new Vector3( 1f, 0f, -0.8f ) ).Turned( new Vector3( 0f, 4f, 0f ) );
			var after = aim.Moved( new Vector3( -1f, 0.5f, -2.5f ) );
			var loosed = new SurviveFpPose( nock + new Vector3( 2f, -14f, -9f ), D( 0.2f, 0.1f, 1f ), D( 0.8f, -0.4f, 0f ) );
			var dropped = new SurviveFpPose( nock + new Vector3( 0f, -8f, -9f ), D( 0.3f, 0.2f, 0.9f ), D( 1f, -0.2f, 0f ) );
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
		public static Vector3 ShoulderShift = new Vector3( 2f, 0f, 1.5f );

		/// <summary>The farthest a shoulder slides toward a hand out of reach (inches).</summary>
		public const float MaxSlide = 5f;

		/// <summary>Where each elbow is drawn: out from the body and down (right, left).</summary>
		public static Vector3 RightPole = new Vector3( -0.15f, -0.6f, -0.8f ), LeftPole = new Vector3( -0.15f, 0.6f, -0.8f );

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

		public SurviveFpRig( CharacterGeometry geometry, AnimationClip rightFingers, AnimationClip leftFingers )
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
				arm.Shoulder = b[arm.Upper].Position - eye + ShoulderShift;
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
				arms[side] = arm;
			}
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
			var turn = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, twist * MathF.PI / 180f );
			var pivot = ( arms[0].Shoulder + arms[1].Shoulder ) * 0.5f;
			for ( int side = 0; side < 2; side++ )
			{
				var arm = arms[side];
				var shoulder = pivot + Vector3.Transform( arm.Shoulder - pivot, turn ) + new Vector3( lean, 0f, -0.3f * Math.Abs( lean ) );
				var target = side == 0 ? right : left;
				Solve( arm, shoulder, target, model, locals, side == 0 ? rightSwivel : leftSwivel, out float miss, out float slide, out float bend, out float wristTwist );
				if ( side == 0 ) { result.RightMiss = miss; result.RightSwivel = arm.Swivel; }
				else { result.LeftMiss = miss; result.LeftSwivel = arm.Swivel; }
				result.Slide = Math.Max( result.Slide, slide );
				result.Bend = Math.Max( result.Bend, bend );
				result.Twist = Math.Max( result.Twist, Math.Abs( wristTwist ) );
			}
			result.Locals = locals;
			return result;
		}

		const float Degree = MathF.PI / 180f;

		/// <summary>How near (inches) the arms' bone lines may come to the eyes before the elbow is swung away.</summary>
		const float Clearance = 8f;

		/// <summary>The distance from the eyes (the origin) to the segment a-b.</summary>
		static float FromEyes( Vector3 a, Vector3 b )
		{
			var ab = b - a;
			float t = ab.LengthSquared() < 1e-6f ? 0f : Math.Clamp( -Vector3.Dot( a, ab ) / ab.LengthSquared(), 0f, 1f );
			return ( a + ab * t ).Length();
		}

		void Solve( Arm arm, Vector3 shoulder, BoneTransform target, BoneTransform[] model, BoneTransform[] locals, float forced, out float miss, out float slide, out float bendOut, out float twistOut )
		{
			var wrist = target.Position;
			var toWrist = wrist - shoulder;
			float reach = arm.L1 + arm.L2 - 0.02f;
			float distance = toWrist.Length();
			slide = 0f;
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
			var e2 = Vector3.Cross( n, e1 );

			// The swing about the shoulder-wrist line that bends and twists the wrist least, near the pole and the last frame's
			// (or the one asked for)
			float best = float.MaxValue, bestAngle = 0f;
			Quaternion bestUpper = Quaternion.Identity, bestFore = Quaternion.Identity;
			Vector3 bestElbow = shoulder;
			float bestBend = 0f, bestTwist = 0f;
			bool force = !float.IsNaN( forced );
			for ( int i = 0; i < ( force ? 1 : 72 ); i++ )
			{
				float angle = force ? Wrap( forced ) : ( i * 5f - 180f ) * Degree;
				var swing = e1 * MathF.Cos( angle ) + e2 * MathF.Sin( angle );
				var elbow = shoulder + n * x + swing * r;
				var a = Unit( elbow - shoulder, n );
				var bDir = Unit( shoulder + n * d - elbow, n );
				var flex = -swing - a * Vector3.Dot( -swing, a );
				flex = flex.LengthSquared() > 1e-6f ? Vector3.Normalize( flex ) : Vector3.Normalize( Vector3.Cross( a, e2 ) );
				var hinge = Vector3.Cross( a, flex );
				var upper = SurviveFirstPerson.Basis( a, flex, hinge ) * Quaternion.Inverse( arm.BindFrame );
				var fore = SurviveFirstPerson.Basis( bDir, Vector3.Cross( hinge, bDir ), hinge ) * Quaternion.Inverse( arm.BindFrame );
				var wristTurn = Quaternion.Normalize( Quaternion.Inverse( fore ) * target.Rotation );
				var (flexion, deviation, twist) = Wrist( arm, wristTurn );
				// Supination positive (the palm turned toward the elbow's bend): comfortable from -80° to 100° of the bind's palm-down
				float supination = twist;
				float excess = supination > 100f ? supination - 100f : supination < -80f ? -80f - supination : 0f;
				float cost = Sq( flexion / 60f ) + Sq( deviation / ( deviation > 0 ? 25f : 35f ) ) + Sq( excess / 25f ) + 0.4f * Sq( angle / ( 70f * Degree ) );
				if ( !float.IsNaN( arm.Swivel ) ) cost += 0.6f * Sq( Wrap( angle - arm.Swivel ) / ( 25f * Degree ) );
				// Kept off the eyes: the upper arm and forearm (their bones' lines) no nearer than Clearance
				float near = Math.Min( FromEyes( shoulder, elbow ), FromEyes( elbow, wrist ) );
				if ( near < Clearance ) cost += Sq( ( Clearance - near ) / 1.5f );
				if ( cost < best )
				{
					best = cost;
					bestAngle = angle;
					bestUpper = upper;
					bestFore = fore;
					bestElbow = elbow;
					bestBend = MathF.Sqrt( flexion * flexion + deviation * deviation );
					bestTwist = twist;
				}
			}
			arm.Swivel = bestAngle;
			bendOut = bestBend;
			twistOut = bestTwist;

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

		static float Sq( float v ) => v * v;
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
