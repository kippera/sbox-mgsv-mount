using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>Which of Survive's player weapon sets an arms model plays.</summary>
	public enum SurviveArmsKind { OneHanded, TwoHanded, Spear, Hammer, Bow, Gun }

	/// <summary>
	/// First-person arms for Metal Gear Survive's player weapons (stage S5): the survivor avatar's own arms, cut down as
	/// Snake's are (<see cref="PlayerArms.KeepArms"/>; the two rigs have the same bones). Survive has no first-person
	/// clips: its guns play The Phantom Pain's player gun clips, which it ships again at the same paths (pl_rcvr_*.mtar;
	/// the slingshot's in its own archive), so guns go through <see cref="PlayerArms"/> unchanged with this body; its
	/// melee and bow clips (SsdPlayer_layers.mtar, <see cref="SurviveWeaponClips"/>) are third-person fighting moves, so
	/// melee and the bow play first-person motion made for them instead (<see cref="SurviveFirstPerson"/>). The weapon rides the hand at the body's own connection point (<see cref="HandPoints"/>) less the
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

		/// <summary>
		/// How much of the upper arms <see cref="PlayerArms.KeepArms"/> keeps: for melee and the bow nearly all, their
		/// shoulders staying below and behind the eyes while an elbow often comes into the view (cut above the elbow, the
		/// arm's end showed); for guns as Snake's.
		/// </summary>
		public static int Trim( CharacterGeometry geometry, SurviveArmsKind kind ) => kind == SurviveArmsKind.Gun ? PlayerArms.KeepArms( geometry ) : PlayerArms.KeepArms( geometry, 0.9f );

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

			/// <summary>A combo blow's clip when it follows on from the blow before it (from where that one ended, not from rest).</summary>
			public static string Chained( string combo ) => combo + "_chain";

			/// <summary>A blow's clip when it lands on something: stopped short, where the arms have one.</summary>
			public static string Struck( string blow ) => blow + "_hit";
			public const string ChargedStruck = Charged + "_hit";
			public const string BowDraw = "bow_draw", BowHold = "bow_hold", BowRelease = "bow_release", BowRecover = "bow_recover";
		}

		/// <summary>The clip with this path hash from the player archive, decoded for <paramref name="geometry"/>; null when it (or the archive) isn't there.</summary>
		public static AnimationClip Decode( MtarFile archive, FoxRig rig, CharacterGeometry geometry, SurviveClip clip, string name )
		{
			if ( archive == null || rig == null || clip == null ) return null;
			int index = archive.Entries.FindIndex( e => e.PathHash == clip.Hash );
			if ( index < 0 ) return null;
			var decoded = MotionDecoder.Decode( archive.ReadClip( index ), rig, geometry, $"{SurviveWeaponClips.Archive}#{clip.Hash:x16}" );
			if ( decoded == null ) return null;
			decoded.Name = name;
			decoded.Looping = false;
			return decoded;
		}

		/// <summary>
		/// Where a launcher (ms*) rests in view (forward, left, up; inches): further right and lower than The Phantom Pain's
		/// long-gun place (<see cref="PlayerArms.LongGunGrip"/>), where its tube or box, on the shoulder by the eyes, filled
		/// the middle of the view; the box launchers (ms01, ms03) further still. Chosen by eye from offline renders
		/// (inferred); public so the probe can try others.
		/// </summary>
		public static readonly Dictionary<string, Vector3> LauncherGrips = new Dictionary<string, Vector3>( StringComparer.OrdinalIgnoreCase )
		{
			["ms00"] = new Vector3( 8f, -9f, -11f ),
			["ms01"] = new Vector3( 8f, -12f, -13f ),
			["ms02"] = new Vector3( 8f, -9f, -11f ),
			["ms03"] = new Vector3( 8f, -12f, -13f ),
		};

		/// <summary>Where a gun family's grip rests in view: <see cref="LauncherGrips"/> for launchers, else as Snake's (<see cref="PlayerArms.RestingGripFor"/>).</summary>
		public static Vector3 RestingGripFor( string family ) => family != null && LauncherGrips.TryGetValue( family, out var grip ) ? grip : PlayerArms.RestingGripFor( family );

		/// <summary>
		/// How much of the gun's travel away from where it rests in view a reload keeps (the rest the arms are moved back by):
		/// The Phantom Pain's reloads are third-person clips that take the gun down to the chest, out of a first-person
		/// view, so the arms follow the gun only this far and the hands work it in view. Chosen by eye (inferred).
		/// </summary>
		public static float ReloadKeep = 0.15f;

		/// <summary>
		/// Gun families whose reload keeps all of the gun's travel (<see cref="ReloadKeep"/> not applied): the revolver
		/// (hg06), whose reload brings the gun to the chest and the left arm up across it, so the arms held up put the
		/// left arm through the eyes.
		/// </summary>
		public static readonly HashSet<string> ReloadAsIs = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { "hg06" };

		/// <summary>
		/// How far (inches) a handgun's shot may take the gun from where it rests before the arms are held back, and how much
		/// of the travel past that they keep: a heavy handgun's recoil (hg02) throws the hands up through the eyes. Long
		/// guns' shots are left as they are (their bolt and pump work is the clip's). Inferred.
		/// </summary>
		public const float ShotFree = 2f, ShotKeep = 0.3f;

		/// <summary>The gun's travel a family's clip keeps (<see cref="GunPlaces"/>): (keep, free distance) for its reload or its shot.</summary>
		public static (float Keep, float Free) GunHold( string family, bool reload )
		{
			if ( reload ) return ReloadAsIs.Contains( family ?? "" ) ? (1f, 0f) : (ReloadKeep, 0f);
			return family != null && family.StartsWith( "hg", StringComparison.OrdinalIgnoreCase ) ? (ShotKeep, ShotFree) : (1f, 0f);
		}

		/// <summary>
		/// Each frame's place for a gun clip: <paramref name="place"/> (the clip's own, as <see cref="PlayerArms.ClipPlace"/>
		/// gives it), then the arms moved back toward where the gun rests in view (<paramref name="rest"/>, the gun's
		/// origin on the right hand at <paramref name="grip"/>) by all but <paramref name="keep"/> of the gun's travel
		/// past <paramref name="free"/> inches from it, so the gun stays in view; its turns are the clip's own.
		/// </summary>
		public static BoneTransform[] GunPlaces( CharacterGeometry geometry, AnimationClip clip, BoneTransform place, BoneTransform grip, Vector3 rest, float keep, float free = 0f )
		{
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
			int hand = geometry.FindBone( PlayerArms.RightHand );
			var result = new BoneTransform[pose.FrameCount];
			for ( int f = 0; f < result.Length; f++ )
			{
				if ( hand < 0 || keep >= 1f ) { result[f] = place; continue; }
				var away = place.Then( pose.Model( f )[hand] ).Then( grip ).Position - rest;
				float length = away.Length();
				var past = length > free ? away * ( ( length - free ) / length ) : Vector3.Zero;
				result[f] = new BoneTransform( -past * ( 1f - keep ), Quaternion.Identity ).Then( place );
			}
			return result;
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
		/// each inch drawn).
		/// </summary>
		public static Vector3 Nock( Vector3 stringRest, Vector3 hand, float most, float reach )
		{
			float back = Math.Clamp( stringRest.X - hand.X, 0f, most );
			float off = new Vector2( hand.Y - stringRest.Y, hand.Z - stringRest.Z ).Length();
			return back <= 0f || off >= reach + back * 0.25f ? stringRest : new Vector3( stringRest.X - back, stringRest.Y, stringRest.Z );
		}

		/// <summary>How far to the right of the bow's middle (inches, its space) the arrow passes the riser.</summary>
		public const float ArrowSide = 2.4f;

		/// <summary>
		/// The arrow's turn about the bow's up axis (degrees, its space): from the nock to its rest on the riser's right
		/// side at the grip, <see cref="ArrowSide"/> off the bow's middle (the string, and so the nock, in the middle).
		/// </summary>
		public static float ArrowYaw( Vector3 nock, Vector3 grip )
		{
			var to = new Vector3( grip.X, grip.Y - ArrowSide, 0f ) - new Vector3( nock.X, nock.Y, 0f );
			return to.X < 1f ? 0f : MathF.Atan2( to.Y, to.X ) * 180f / MathF.PI;
		}

		/// <summary>
		/// Whether the drawing hand at <paramref name="hand"/> (the bow's space) is on the string: within
		/// <paramref name="reach"/> of the arrow's line (a quarter more for each inch drawn), from just ahead of the string's
		/// rest to <paramref name="most"/> behind it. The arrow is on the string (shown) only then.
		/// </summary>
		public static bool OnString( Vector3 stringRest, Vector3 hand, float most, float reach )
		{
			float back = stringRest.X - hand.X;
			float off = new Vector2( hand.Y - stringRest.Y, hand.Z - stringRest.Z ).Length();
			return back > -reach && back < most + reach && off < reach + Math.Max( back, 0f ) * 0.25f;
		}
	}
}
