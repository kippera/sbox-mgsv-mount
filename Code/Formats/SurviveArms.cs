using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>Which of Survive's player weapon sets an arms model plays.</summary>
	public enum SurviveArmsKind { OneHanded, TwoHanded, Spear, Hammer, Bow, Gun }

	/// <summary>One clip an arms model plays: its name in the model, where it comes from, and whether it loops.</summary>
	public sealed class SurviveArmsClip
	{
		public string Name;
		public SurviveClip Clip;
		public bool Looping;

		/// <summary>A frame of the clip held still instead of the clip (-1: the clip as it is; past the end: its last).</summary>
		public int Hold = -1;

		public SurviveArmsClip( string name, SurviveClip clip, bool looping = false, int hold = -1 )
		{
			Name = name;
			Clip = clip;
			Looping = looping;
			Hold = hold;
		}

		public override string ToString() => $"{Name} = {Clip}";
	}

	/// <summary>How an arms model's clips are put in view (<see cref="SurviveArms.FollowPlaces"/>).</summary>
	public sealed class SurviveArmsView
	{
		/// <summary>The eyes at rest, from the root's place on the floor (s&amp;box inches, the body's space).</summary>
		public Vector3 RestEye;

		/// <summary>The view's turn in the body's space (steady through every clip).</summary>
		public Quaternion Turn = Quaternion.Identity;

		/// <summary>How much of the eyes' move from <see cref="RestEye"/> the camera follows.</summary>
		public float Follow;

		/// <summary>The bone the pull is measured on (the weapon hand), where it rests in view before the pull, the pull (view space) and how far it reaches.</summary>
		public int Bone = -1;
		public Vector3 RestBone, Pull;
		public float Reach = 24f;

		/// <summary>The turn the pull gives the arms about the bone at rest (view space), so the weapon leans out of the middle of the view.</summary>
		public Quaternion PullTurn = Quaternion.Identity;

		/// <summary>The camera's place for a pose (the root's travel on the floor taken out): model space to view space, before the pull.</summary>
		public BoneTransform Place( CharacterGeometry geometry, BoneTransform[] model, int root )
		{
			var floor = root >= 0 ? new Vector3( model[root].Position.X, model[root].Position.Y, 0 ) : Vector3.Zero;
			var eye = PlayerArms.Eye( geometry, model ) - floor;
			var camera = floor + RestEye + ( eye - RestEye ) * Follow;
			return PlayerArms.Inverse( new BoneTransform( camera, Turn ) );
		}

		/// <summary>The place with the pull: whole where the bone is at rest, nothing once it's <see cref="Reach"/> away.</summary>
		public BoneTransform Pulled( CharacterGeometry geometry, BoneTransform[] model, BoneTransform place )
		{
			if ( Bone < 0 || Pull == Vector3.Zero ) return place;
			float away = Vector3.Distance( place.Apply( model[Bone].Position ), RestBone );
			float t = Math.Clamp( ( away - Reach * 0.25f ) / ( Reach * 0.75f ), 0f, 1f );
			float weight = 1f - t * t * ( 3f - 2f * t );
			var turn = Quaternion.Slerp( Quaternion.Identity, PullTurn, weight );
			// Turned about where the bone rests, then moved
			var about = new BoneTransform( RestBone + Pull * weight, turn ).Then( new BoneTransform( -RestBone, Quaternion.Identity ) );
			return about.Then( place );
		}

		/// <summary>Sets the pull so the bone at <paramref name="clip"/>'s first frame lands at <paramref name="target"/> in view.</summary>
		public void PullTo( CharacterGeometry geometry, AnimationClip clip, Vector3 target, Vector3 turn = default )
		{
			// Roll about forward, pitch about left, yaw about up (degrees)
			const float Degree = MathF.PI / 180f;
			PullTurn = Quaternion.Normalize( Quaternion.CreateFromAxisAngle( Vector3.UnitZ, turn.Z * Degree ) * Quaternion.CreateFromAxisAngle( Vector3.UnitY, turn.Y * Degree ) * Quaternion.CreateFromAxisAngle( Vector3.UnitX, turn.X * Degree ) );
			if ( Bone < 0 ) return;
			var model = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep ).Model( 0 );
			RestBone = Place( geometry, model, geometry.Bones.FindIndex( b => b.Parent < 0 ) ).Apply( model[Bone].Position );
			Pull = target - RestBone;
		}
	}

	/// <summary>
	/// First-person arms for Metal Gear Survive's player weapons (stage S5): the survivor avatar's own arms, cut down as
	/// Snake's are (<see cref="PlayerArms.KeepArms"/>; the two rigs have the same bones), playing the game's clips.
	/// Survive has no first-person clips: its guns play The Phantom Pain's player gun clips, which it ships again at the same
	/// paths (pl_rcvr_*.mtar; the slingshot's in its own archive), so guns go through <see cref="PlayerArms"/> unchanged
	/// with this body; its melee and bow clips are full-body third-person clips in SsdPlayer_layers.mtar
	/// (<see cref="SurviveWeaponClips"/>), sampled on the whole avatar and put in view here
	/// (<see cref="FollowPlaces"/>): the camera at the eyes, its turn steady and its travel damped, so a swing reads as the
	/// arms moving. The weapon rides the hand at the body's own connection point (<see cref="HandPoints"/>) less the
	/// weapon's own point for that hand (<see cref="WeaponOnHand"/>). Engine-neutral.
	/// </summary>
	public static class SurviveArms
	{
		/// <summary>The base bodies (a skeleton with no mesh): male, female.</summary>
		static readonly string[] Bases = { "/Assets/ssd/chara/base/Scenes/bsm0_main0_def.fmdl", "/Assets/ssd/chara/base/Scenes/bsf0_main0_def.fmdl" };

		/// <summary>The player's own arm (bare forearm and hand, the infected left arm): male, female.</summary>
		static readonly string[] BareArms = { "/Assets/ssd/chara/arm/Scenes/arm90_main0_def.fmdl", "/Assets/ssd/chara/arm/Scenes/arf90_main0_def.fmdl" };

		/// <summary>The first outfit's arm piece (the sleeve and glove of the right arm): male, female.</summary>
		static readonly string[] Sleeves = { "/Assets/ssd/chara/arm/Scenes/arm0_main0_def.fmdl", "/Assets/ssd/chara/arm/Scenes/arf0_main0_def.fmdl" };

		/// <summary>The rig Survive's player clips are decoded with (TPP's own, which Survive also ships, decodes them the same).</summary>
		public const string Rig = "/Assets/ssd/rig/frig/human_finger.frig";

		/// <summary>The male base body's connection points: the hands' (the female base has none; the bones are the same).</summary>
		public const string BodyPoints = "/Assets/ssd/chara/base/Scenes/bsm0_main0_def.fcnp";

		/// <summary>The slingshot's player clips (Survive's own archive), and the gun family whose clip names they carry.</summary>
		public const string SlingshotArchive = "/Assets/ssd/motion/mtar/player/equip/receiver/pl_rcvr_hg20.mtar";
		public const string SlingshotFamily = "hg20", SlingshotClips = "hg01";

		/// <summary>Where The Phantom Pain names a family's player archive (Survive ships its own copies there).</summary>
		public static string TppArchive( string family ) => $"/Assets/tpp/motion/mtar/player2/Receiver/pl_rcvr_{family}.mtar";

		/// <summary>The survivor's arms: base body, bare arm and the first outfit's sleeve (<paramref name="female"/>: the woman's).</summary>
		public static CharacterRecipe Recipe( bool female )
		{
			int sex = female ? 1 : 0;
			var recipe = new CharacterRecipe { Id = female ? "player/survivor_f_arms" : "player/survivor_m_arms", Title = female ? "Survivor's arms (female)" : "Survivor's arms", Group = "Player", Rig = Rig };
			recipe.Models.Add( Bases[sex] );
			recipe.Models.Add( BareArms[sex] );
			recipe.Models.Add( Sleeves[sex] );
			return recipe;
		}

		/// <summary>The models <see cref="Recipe"/> needs (all must exist).</summary>
		public static IEnumerable<string> RecipeModels( bool female ) => Recipe( female ).Models;

		/// <summary>The gun family whose clips the survivor's arms play for a Survive gun (its receiver's model code).</summary>
		public static string Family( SurviveWeapon weapon ) => weapon?.SoundCode is { Length: 4 } code ? code.ToLowerInvariant() : weapon?.Code?.ToLowerInvariant();

		/// <summary>
		/// A reader for a gun family's arms: Survive's own files, except that the slingshot's archive answers for the family
		/// whose clip names it carries (<see cref="SlingshotClips"/>), so <see cref="PlayerArms.Pick"/> finds them.
		/// Returns the family to ask <see cref="PlayerArms"/> for.
		/// </summary>
		public static string ClipFamily( string family, Func<string, byte[]> read, out Func<string, byte[]> reader )
		{
			reader = read;
			if ( !string.Equals( family, SlingshotFamily, StringComparison.OrdinalIgnoreCase ) || read( SlingshotArchive ) == null ) return family;
			string own = TppArchive( SlingshotClips );
			reader = p => string.Equals( p, own, StringComparison.OrdinalIgnoreCase ) ? read( SlingshotArchive )
				: p.StartsWith( "/Assets/tpp/motion/mtar/player2/Receiver/", StringComparison.OrdinalIgnoreCase ) && p.IndexOf( SlingshotClips + "_v00", StringComparison.OrdinalIgnoreCase ) >= 0 ? null : read( p );
			return SlingshotClips;
		}

		/// <summary>
		/// The body's hand connection points (CNP_RIGHT_HAND on SKL_023_RHAND, CNP_LEFT_HAND on SKL_013_LHAND), each in its
		/// hand bone's space (s&amp;box): 8 cm along the hand, unturned. Read from <see cref="BodyPoints"/>; those values when
		/// it can't be read.
		/// </summary>
		public static (BoneTransform Right, BoneTransform Left) HandPoints( Func<string, byte[]> read )
		{
			var right = new BoneTransform( AnimationSpace.Position( new Vector3( -0.08f, 0, 0 ) ), Quaternion.Identity );
			var left = new BoneTransform( AnimationSpace.Position( new Vector3( 0.08f, 0, 0 ) ), Quaternion.Identity );
			try
			{
				if ( read( BodyPoints ) is { } data )
				{
					var file = ConnectPointFile.Read( data );
					if ( file.Find( "CNP_RIGHT_HAND" ) is { } r ) right = new BoneTransform( AnimationSpace.Position( r.Translation ), AnimationSpace.Unit( AnimationSpace.Rotation( r.Rotation ) ) );
					if ( file.Find( "CNP_LEFT_HAND" ) is { } l ) left = new BoneTransform( AnimationSpace.Position( l.Translation ), AnimationSpace.Unit( AnimationSpace.Rotation( l.Rotation ) ) );
				}
			}
			catch ( System.IO.InvalidDataException ) { }
			return (right, left);
		}

		/// <summary>
		/// Where a weapon sits on a hand bone: the body's point for the hand (<see cref="HandPoints"/>) less the weapon's own
		/// point for it (its CNP_RIGHT_HAND or CNP_LEFT_HAND, model space), so the two meet. The game's rule.
		/// </summary>
		public static BoneTransform WeaponOnHand( BoneTransform bodyPoint, BoneTransform weaponPoint ) => bodyPoint.Then( PlayerArms.Inverse( weaponPoint ) );

		/// <summary>The clips each kind bakes, by the names the weapons play them by.</summary>
		public static class Names
		{
			public const string Idle = "idle", Draw = "draw", Holster = "holster";
			public const string Combo1 = "combo1", Combo2 = "combo2", Combo3 = "combo3";
			public const string ChargeStart = "charge_start", ChargeLoop = "charge_loop", ChargeHold = "charge_hold", ChargeCancel = "charge_cancel", Charged = "charged";
			public const string BowDraw = "bow_draw", BowHold = "bow_hold", BowRelease = "bow_release", BowRecover = "bow_recover";
		}

		/// <summary>The clips a melee class's arms bake (idle first: it plays by default).</summary>
		public static List<SurviveArmsClip> MeleeClips( SurviveMeleeClips clips )
		{
			var list = new List<SurviveArmsClip>
			{
				new SurviveArmsClip( Names.Idle, clips.Idle, true ),
				new SurviveArmsClip( Names.Draw, clips.Draw ),
				new SurviveArmsClip( Names.Holster, clips.Holster ),
				new SurviveArmsClip( Names.ChargeStart, clips.ChargeStart ),
				new SurviveArmsClip( Names.ChargeLoop, clips.ChargeLoop, true ),
				new SurviveArmsClip( Names.ChargeHold, clips.ChargeHold, true ),
				new SurviveArmsClip( Names.ChargeCancel, clips.ChargeCancel ),
				new SurviveArmsClip( Names.Charged, clips.ChargedStrike ),
			};
			for ( int i = 0; i < 3 && clips.Combo != null && i < clips.Combo.Length; i++ ) list.Add( new SurviveArmsClip( $"combo{i + 1}", clips.Combo[i] ) );
			return list.Where( c => c.Clip != null ).ToList();
		}

		/// <summary>
		/// The clips the bow's arms bake. Its idle is the ready clip's last frame held (the bow has no idle clip; the ready clip
		/// ends at rest, the bow low in the left hand).
		/// </summary>
		public static List<SurviveArmsClip> BowClips( SurviveBowClips clips ) => new List<SurviveArmsClip>
		{
			new SurviveArmsClip( Names.Idle, clips.Ready, true, int.MaxValue ),
			new SurviveArmsClip( Names.Draw, clips.Ready ),
			new SurviveArmsClip( Names.BowDraw, clips.Draw ),
			new SurviveArmsClip( Names.BowHold, clips.Hold, true ),
			new SurviveArmsClip( Names.BowRelease, clips.Release ),
			new SurviveArmsClip( Names.BowRecover, clips.Recover ),
		}.Where( c => c.Clip != null ).ToList();

		/// <summary>The clip with this path hash from the player archive, decoded for <paramref name="geometry"/>; null when it's not there.</summary>
		public static AnimationClip Decode( MtarFile archive, FoxRig rig, CharacterGeometry geometry, SurviveClip clip, string name )
		{
			if ( archive == null || clip == null ) return null;
			int index = archive.Entries.FindIndex( e => e.PathHash == clip.Hash );
			if ( index < 0 ) return null;
			var decoded = MotionDecoder.Decode( archive.ReadClip( index ), rig, geometry, $"{SurviveWeaponClips.Archive}#{clip.Hash:x16}" );
			if ( decoded == null ) return null;
			decoded.Name = name;
			decoded.Looping = false;
			return decoded;
		}

		/// <summary>A planned clip decoded (<see cref="Decode(MtarFile, FoxRig, CharacterGeometry, SurviveClip, string)"/>), held at its frame where it says, looping where it says.</summary>
		public static AnimationClip Decode( MtarFile archive, FoxRig rig, CharacterGeometry geometry, SurviveArmsClip item )
		{
			var decoded = Decode( archive, rig, geometry, item.Clip, item.Name );
			if ( decoded == null ) return null;
			if ( item.Hold >= 0 ) MotionLibrary.Hold( decoded, Math.Min( item.Hold, decoded.FrameCount - 1 ) );
			decoded.Looping = item.Looping;
			return decoded;
		}

		/// <summary>The root bone (the waist), whose travel across the floor the view takes out.</summary>
		static int Root( CharacterGeometry geometry ) => geometry.Bones.FindIndex( b => b.Parent < 0 );

		/// <summary>
		/// How much of the eyes' move from where they are at rest the camera follows in a melee clip: the rest stays with
		/// the arms, so a swing that turns and dips the head shows as the arms swinging (inferred: 30 %).
		/// </summary>
		public const float EyeFollow = 0.3f;

		/// <summary>The eyes at rest, from the root's place on the floor (s&amp;box inches): where the view is put from.</summary>
		public static Vector3 RestEye( CharacterGeometry geometry, AnimationClip rest, int frame = 0 )
		{
			var pose = new CharacterPose( geometry, rest, CharacterPose.RootMotion.Keep );
			var model = pose.Model( Math.Min( frame, pose.FrameCount - 1 ) );
			int root = Root( geometry );
			var floor = root >= 0 ? new Vector3( model[root].Position.X, model[root].Position.Y, 0 ) : Vector3.Zero;
			return PlayerArms.Eye( geometry, model ) - floor;
		}

		/// <summary>
		/// Each frame's place for <paramref name="clip"/> (applied to every root bone), putting it in view (<see cref="SurviveArmsView"/>):
		/// the root's travel across the floor taken out (a lunge doesn't carry the arms away); the camera at the view's eyes
		/// at rest (from the root on the floor) plus <see cref="SurviveArmsView.Follow"/> of the eyes' move from there,
		/// turned by <see cref="SurviveArmsView.Turn"/> (steady); then the arms pulled by <see cref="SurviveArmsView.Pull"/>,
		/// fully while the pulled bone is where it rests and less the further it goes (none past <see cref="SurviveArmsView.Reach"/>), turned about it by <see cref="SurviveArmsView.PullTurn"/> as much,
		/// so a weapon held behind the eyes at rest comes into view and a swing keeps its own reach.
		/// </summary>
		public static BoneTransform[] FollowPlaces( CharacterGeometry geometry, AnimationClip clip, SurviveArmsView view )
		{
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
			int root = Root( geometry );
			var result = new BoneTransform[pose.FrameCount];
			for ( int f = 0; f < result.Length; f++ )
			{
				var model = pose.Model( f );
				var place = view.Place( geometry, model, root );
				result[f] = view.Pulled( geometry, model, place );
			}
			return result;
		}

		/// <summary>A view turned to look along <paramref name="forward"/> (body space), upright.</summary>
		public static Quaternion LookAlong( Vector3 forward )
		{
			forward = Vector3.Normalize( forward );
			var up = Vector3.UnitZ - forward * Vector3.Dot( Vector3.UnitZ, forward );
			up = up.LengthSquared() < 1e-6f ? Vector3.UnitZ : Vector3.Normalize( up );
			var left = Vector3.Cross( up, forward );
			return Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new Matrix4x4(
				forward.X, forward.Y, forward.Z, 0,
				left.X, left.Y, left.Z, 0,
				up.X, up.Y, up.Z, 0,
				0, 0, 0, 1 ) ) );
		}

		/// <summary>One frame of a clip as local transforms (s&amp;box space), each root moved by <paramref name="place"/>.</summary>
		public static void Frame( CharacterPose pose, int frame, BoneTransform place, BoneTransform[] locals )
		{
			pose.Local( frame, locals );
			var bones = pose.Geometry.Bones;
			for ( int b = 0; b < locals.Length; b++ ) if ( bones[b].Parent < 0 ) locals[b] = place.Then( locals[b] );
		}

		/// <summary>
		/// Where each kind's weapon hand rests in view (forward, left, up from the eyes; inches) and the turn the arms take
		/// about it (roll, pitch, yaw; degrees): low and to the right, the weapon leaning away from the middle, as a
		/// first-person view holds one ready, the hand high enough to show at the bottom of a 90° view (a weapon with
		/// no hand under it looks to float). The game's idles hold it at the shoulder or the hip, behind and below where
		/// the eyes look; the view pulls the arms there at rest (<see cref="FollowPlaces"/>). Chosen by eye from offline
		/// renders (inferred); public so the probe can try others.
		/// </summary>
		public static readonly Dictionary<SurviveArmsKind, (Vector3 Hand, Vector3 Turn)> Resting = new Dictionary<SurviveArmsKind, (Vector3, Vector3)>
		{
			[SurviveArmsKind.OneHanded] = (new Vector3( 18f, -10f, -10f ), new Vector3( -25f, 0f, -25f )),
			[SurviveArmsKind.TwoHanded] = (new Vector3( 18f, -8f, -12f ), new Vector3( -20f, 20f, -30f )),
			[SurviveArmsKind.Hammer] = (new Vector3( 17f, -8f, -9f ), new Vector3( -20f, 20f, -30f )),
			[SurviveArmsKind.Spear] = (new Vector3( 18f, -9f, -8.5f ), new Vector3( -20f, -20f, -15f )),
			[SurviveArmsKind.Bow] = (new Vector3( 18f, 7f, -7f ), Vector3.Zero),
		};

		/// <summary>How far (inches) the weapon hand goes from its rest before the view's pull on the arms is gone (inferred).</summary>
		public const float PullReach = 32f;

		/// <summary>
		/// The view for a melee class: the eyes at rest are the idle's first frame's, the view looks straight ahead of the
		/// body (+X, level), and the right hand is pulled from where the idle holds it to its <see cref="Resting"/> place.
		/// </summary>
		public static SurviveArmsView MeleeView( CharacterGeometry geometry, AnimationClip idle, SurviveArmsKind kind )
		{
			var view = new SurviveArmsView { RestEye = RestEye( geometry, idle ), Turn = Quaternion.Identity, Follow = EyeFollow, Bone = geometry.FindBone( PlayerArms.RightHand ), Reach = PullReach };
			var (hand, turn) = Resting.TryGetValue( kind, out var rest ) ? rest : (new Vector3( 14f, -6f, -8f ), Vector3.Zero);
			view.PullTo( geometry, idle, hand, turn );
			return view;
		}

		/// <summary>
		/// The view for the bow: the eyes as the full-draw hold has them, looking along the arrow (from the drawing right
		/// hand to the bow hand at that frame), so a drawn arrow points where the crosshair is; at rest (the bow low in the
		/// left hand) the bow hand is pulled up into view, to its <see cref="Resting"/> place.
		/// </summary>
		public static SurviveArmsView BowView( CharacterGeometry geometry, AnimationClip idle, AnimationClip hold )
		{
			var model = new CharacterPose( geometry, hold, CharacterPose.RootMotion.Keep ).Model( 0 );
			var view = new SurviveArmsView { RestEye = RestEye( geometry, hold ), Turn = LookAlong( Arrow( geometry, model ) ), Follow = BowFollow, Bone = geometry.FindBone( PlayerArms.LeftHand ), Reach = PullReach };
			view.PullTo( geometry, idle, Resting[SurviveArmsKind.Bow].Hand, Resting[SurviveArmsKind.Bow].Turn );
			return view;
		}

		/// <summary>The arrow's line in a pose: from the right hand (on the string) to the left (on the bow); +X when they aren't so.</summary>
		public static Vector3 Arrow( CharacterGeometry geometry, BoneTransform[] model )
		{
			int right = geometry.FindBone( PlayerArms.RightHand ), left = geometry.FindBone( PlayerArms.LeftHand );
			var along = right >= 0 && left >= 0 ? model[left].Position - model[right].Position : Vector3.UnitX;
			return along.LengthSquared() < 1e-4f || along.X <= 0 ? Vector3.UnitX : Vector3.Normalize( along );
		}

		/// <summary>
		/// The bow on the left hand: its own left_hand point at the body's CNP_LEFT_HAND, turned so that at the full-draw
		/// hold's first frame it points along the arrow (<see cref="Arrow"/>), upright. The game's hand rule with its turn
		/// left as stored puts the bow on its side; this one is worked out (inferred).
		/// </summary>
		public static BoneTransform BowOnHand( CharacterGeometry geometry, AnimationClip hold, BoneTransform leftPoint, BoneTransform bowLeftPoint ) =>
			BowGripOnHand( geometry, hold, leftPoint ).Then( new BoneTransform( -bowLeftPoint.Position, Quaternion.Identity ) );

		/// <summary>
		/// The bow's grip on the left hand bone (<see cref="BowOnHand"/> without the bow's own point): where its left_hand
		/// point goes and how the bow is turned there, in the hand's space. The bow is this less its point's position.
		/// </summary>
		public static BoneTransform BowGripOnHand( CharacterGeometry geometry, AnimationClip hold, BoneTransform leftPoint )
		{
			int left = geometry.FindBone( PlayerArms.LeftHand );
			if ( left < 0 || hold == null ) return leftPoint;
			var model = new CharacterPose( geometry, hold, CharacterPose.RootMotion.Keep ).Model( 0 );
			var grip = model[left].Then( leftPoint );
			return PlayerArms.Inverse( model[left] ).Then( new BoneTransform( grip.Position, LookAlong( Arrow( geometry, model ) ) ) );
		}

		/// <summary>The arms kind a weapon class shows with (null for those with none: throwables and traps).</summary>
		public static SurviveArmsKind? KindOf( SurviveWeaponClass type ) => type switch
		{
			SurviveWeaponClass.OneHanded => SurviveArmsKind.OneHanded,
			SurviveWeaponClass.TwoHanded => SurviveArmsKind.TwoHanded,
			SurviveWeaponClass.Spear => SurviveArmsKind.Spear,
			SurviveWeaponClass.Hammer => SurviveArmsKind.Hammer,
			SurviveWeaponClass.Bow => SurviveArmsKind.Bow,
			_ => null,
		};

		/// <summary>The gun's arms family when it's a gun (<see cref="Family"/>), else null.</summary>
		public static string GunFamily( SurviveWeapon weapon ) => weapon != null && weapon.IsGun ? Family( weapon ) : null;

		/// <summary>The bone of a bow's string at the nock (SKL_002_STRING_B), by its name's hash as GunRig names bones (part&lt;n&gt;_&lt;hash&gt;).</summary>
		public static readonly string StringBone = "_" + ( (uint)FmdlNames.Hash( "SKL_002_STRING_B" ) ).ToString( "x8" );

		/// <summary>
		/// Where a bow's nock goes with the drawing hand at <paramref name="hand"/> (the bow's space): back along the arrow
		/// (-X) from where it rests to the hand, never forward of its rest nor further back than <paramref name="most"/>,
		/// and not at all while the hand is off the arrow's line (more than <paramref name="reach"/>, a quarter more for
		/// each inch drawn, as <see cref="StringDraw"/>).
		/// </summary>
		public static Vector3 Nock( Vector3 stringRest, Vector3 hand, float most, float reach )
		{
			float back = Math.Clamp( stringRest.X - hand.X, 0f, most );
			float off = new Vector2( hand.Y - stringRest.Y, hand.Z - stringRest.Z ).Length();
			return back <= 0f || off >= reach + back * 0.25f ? stringRest : new Vector3( stringRest.X - back, stringRest.Y, stringRest.Z );
		}

		/// <summary>How much of the eyes' move the bow's view follows (its clips keep the head nearly still).</summary>
		public const float BowFollow = 0.3f;

		/// <summary>A bone's model transform on each frame of a clip placed by <paramref name="places"/> (view space).</summary>
		public static BoneTransform[] Track( CharacterGeometry geometry, AnimationClip clip, BoneTransform[] places, int bone )
		{
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
			var result = new BoneTransform[pose.FrameCount];
			var locals = new BoneTransform[geometry.Bones.Count];
			for ( int f = 0; f < result.Length; f++ )
			{
				Frame( pose, f, places[Math.Min( f, places.Length - 1 )], locals );
				result[f] = CharacterPose.ToModel( geometry, locals )[bone];
			}
			return result;
		}

		/// <summary>
		/// How far the bow's string is drawn on each frame of a clip: the right hand's distance back from where the string
		/// rests, along the arrow (inches, 0 at rest, never more than <paramref name="most"/>), the bow riding the left hand at
		/// <paramref name="bowOnLeft"/> with its string's rest at <paramref name="stringRest"/> (the bow's space). Zero while
		/// the right hand is away from the string (more than <paramref name="reach"/> off the arrow's line).
		/// </summary>
		public static float[] StringDraw( BoneTransform[] leftHand, BoneTransform[] rightHand, BoneTransform bowOnLeft, BoneTransform rightPoint, Vector3 stringRest, float most, float reach = 4f )
		{
			var result = new float[Math.Min( leftHand.Length, rightHand.Length )];
			for ( int f = 0; f < result.Length; f++ )
			{
				var bow = leftHand[f].Then( bowOnLeft );
				var hand = PlayerArms.Inverse( bow ).Apply( rightHand[f].Then( rightPoint ).Position );
				float back = stringRest.X - hand.X;
				float off = MathF.Sqrt( ( hand.Y - stringRest.Y ) * ( hand.Y - stringRest.Y ) + ( hand.Z - stringRest.Z ) * ( hand.Z - stringRest.Z ) );
				result[f] = back > 0 && off < reach + back * 0.25f ? Math.Min( back, most ) : 0f;
			}
			return result;
		}
	}
}
