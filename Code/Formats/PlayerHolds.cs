using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// How the player holds each kind of weapon (the player graph's "weapon" values), composed from the game's own clips.
	/// The ready idles and moves (snaprdy) are an empty-handed guard: the game lays each weapon's arms over them. Each kind
	/// has its hold (the first frame of its receiver's free-aim clip, <see cref="PlayerRoles"/>' hold_* roles), and a class
	/// (asr: rifle, smg, shotgun, machine gun; ms: missile; hg: handgun) with a lowered wall pose (W) and a standing aim sheet
	/// (S, its centre frame level and ahead). Engine-neutral: works on local bone transforms (s&amp;box space).
	/// <list type="bullet">
	/// <item>Lowered (ready): each arm bone's local rotation W × S⁻¹ × H, its position H's; then the left hand put back on the
	/// right as H has it (<see cref="ReachLeft"/>). The throw and the shield: H's arms as they are.</item>
	/// <item>Aiming (the asr class's sheets): from the spine down, sheet(f) × S⁻¹ × H, then the left hand as above. The missile
	/// and the handgun play their own sheets as they are.</item>
	/// <item>Prone (all but the handgun, the throw and the shield): the rifle class's prone sheet, the gun kept where the sheet
	/// has it and both hands put on it as H holds it (<see cref="OntoGun"/>).</item>
	/// </list>
	/// </summary>
	public static class PlayerHolds
	{
		public const string Rifle = "rifle", Handgun = "handgun", Smg = "smg", Shotgun = "shotgun", Machinegun = "machinegun",
			Missile = "missile", Throw = "throw", Shield = "shield";

		/// <summary>Every kind, the rifle (the default) first; the graph lists those its set has the clips for.</summary>
		public static readonly string[] All = { Rifle, Handgun, Smg, Shotgun, Machinegun, Missile, Throw, Shield };

		/// <summary>The class a kind is lowered and aimed by: asr, ms, hg, or null (the throw and the shield: their hold as it is).</summary>
		public static string ClassOf( string kind ) => kind switch
		{
			Rifle or Smg or Shotgun or Machinegun => "asr",
			Missile => "ms",
			Handgun => "hg",
			_ => null,
		};

		/// <summary>Whether its aim sheets are composed from the class's (the asr class) rather than played as they are.</summary>
		public static bool ComposesSheets( string kind ) => ClassOf( kind ) == "asr";

		/// <summary>Whether it lies prone on the rifle class's prone sheet with its own hands.</summary>
		public static bool ComposesProne( string kind ) => ClassOf( kind ) is "asr" or "ms";

		/// <summary>The hold a weapon is drawn with, by its equip type and receiver family (sm02, an smg held as a rifle, is the rifle).</summary>
		public static string ForGun( string equipType, string family ) => equipType switch
		{
			"EQP_TYPE_Handgun" => Handgun,
			"EQP_TYPE_Submachinegun" => string.Equals( family, "sm02", StringComparison.OrdinalIgnoreCase ) ? Rifle : Smg,
			"EQP_TYPE_Shotgun" => Shotgun,
			"EQP_TYPE_Machinegun" => Machinegun,
			"EQP_TYPE_Missile" => Missile,
			_ => Rifle,
		};

		/// <summary>Every pose the player graph holds for the kinds, composed (<see cref="Compose"/>); local transforms, whole bodies.</summary>
		public sealed class Composed
		{
			/// <summary>The kinds the set has a hold for, the rifle first.</summary>
			public readonly List<string> Kinds = new List<string>();

			/// <summary>
			/// Ready, by kind and stance: standing and crouched, the ready idle with the kind's arms (the graph lays only the
			/// arms over the ready idles and moves); prone, the whole body (the prone sheet's level frame ahead, or the throw's
			/// own); none for the shield prone (the bare ready idle).
			/// </summary>
			public readonly Dictionary<(string Kind, string Stance), BoneTransform[]> Ready = new Dictionary<(string, string), BoneTransform[]>();

			/// <summary>The aim sheets by kind and stance: each frame at its column's turn and the pitch it points the gun to.</summary>
			public readonly Dictionary<(string Kind, string Stance), List<(Vector2 Angles, int Frame, BoneTransform[] Pose)>> Sheets =
				new Dictionary<(string, string), List<(Vector2, int, BoneTransform[])>>();

			/// <summary>One aiming pose where a kind has no sheet (the throw: standing, crouched, prone).</summary>
			public readonly Dictionary<(string Kind, string Stance), BoneTransform[]> Aimed = new Dictionary<(string, string), BoneTransform[]>();

			/// <summary>The barrel as a direction in the right hand's frame, per kind with sheets (its standing sheet's centre: level, ahead).</summary>
			public readonly Dictionary<string, Vector3> Barrels = new Dictionary<string, Vector3>();

			/// <summary>How far the hands fell short of the gun (inches, the worst frame), by kind and what: for the log and the probe.</summary>
			public readonly Dictionary<string, float> Misses = new Dictionary<string, float>();
		}

		static readonly string[] Upright = { "stand", "crouch" };

		/// <summary>
		/// The kinds' poses from the player set's decoded clips by role (<paramref name="clips"/>). A kind is left out when its
		/// hold is missing, or its class's wall pose or sheets are.
		/// </summary>
		public static Composed Compose( CharacterGeometry geometry, IReadOnlyDictionary<string, AnimationClip> clips )
		{
			var result = new Composed();
			BoneTransform[] Frame( string role, int frame ) =>
				role != null && clips.TryGetValue( role, out var clip ) && clip != null ? new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace ).Local( Math.Min( frame, Math.Max( clip.FrameCount, 1 ) - 1 ) ) : null;
			int FrameCount( string role ) => role != null && clips.TryGetValue( role, out var clip ) && clip != null ? Math.Max( clip.FrameCount, 1 ) : 0;
			int hand = geometry.FindBone( RightHand );
			if ( hand < 0 || geometry.FindBone( LeftHand ) < 0 || geometry.FindBone( Spine ) < 0 ) return result;
			var arms = Arms( geometry );
			var up = Below( geometry, Spine );
			var bases = new Dictionary<string, BoneTransform[]> { ["stand"] = Frame( PlayerRoles.ReadyIdle, 0 ), ["crouch"] = Frame( PlayerRoles.CrouchReadyIdle, 0 ) };
			if ( bases.Values.Any( b => b == null ) ) return result;
			// The rifle class's standing sheet centre: its gun level and ahead (the prone sheets are its)
			var asrCentre = Frame( PlayerRoles.AimStand, PlayerRoles.SheetCentre );

			foreach ( var kind in All )
			{
				var hold = Frame( PlayerRoles.HoldOf( kind ), 0 );
				if ( hold == null ) continue;
				string cls = ClassOf( kind );
				var (wallRole, standRole, crouchRole) = PlayerRoles.ClassRoles( cls );
				var wall = Frame( wallRole, 0 );
				var centre = Frame( standRole, PlayerRoles.SheetCentre );
				if ( cls != null && ( wall == null || centre == null || FrameCount( standRole ) <= PlayerRoles.SheetCentre ) ) continue;
				result.Kinds.Add( kind );

				// Ready, standing and crouched: the class's lowered arms in the kind's hold, the left hand back on the gun
				float readyMiss = 0f;
				foreach ( var stance in Upright )
				{
					BoneTransform[] pose;
					if ( cls == null ) pose = Over( bases[stance], hold, arms );
					else
					{
						var (reached, miss) = ReachLeft( geometry, Turned( bases[stance], wall, centre, hold, arms ), hold );
						pose = reached;
						readyMiss = MathF.Max( readyMiss, miss );
					}
					result.Ready[(kind, stance)] = pose;
				}
				if ( cls != null ) result.Misses[$"{kind} ready"] = readyMiss;

				// Aiming, standing and crouched: the class's sheets, composed with the hold (asr) or as they are
				if ( cls != null )
				{
					var standCentre = ComposesSheets( kind ) ? ReachLeft( geometry, Turned( centre, centre, centre, hold, up ), hold ).Pose : centre;
					var barrel = Vector3.Transform( Vector3.UnitX, Quaternion.Inverse( CharacterPose.ToModel( geometry, standCentre )[hand].Rotation ) );
					result.Barrels[kind] = barrel;
					float aimMiss = 0f;
					foreach ( var (stance, role) in new[] { ("stand", standRole), ("crouch", crouchRole) } )
					{
						var poses = new List<(Vector2, int, BoneTransform[])>();
						for ( int f = 0; f < FrameCount( role ); f++ )
						{
							var pose = Frame( role, f );
							if ( ComposesSheets( kind ) )
							{
								var (reached, miss) = ReachLeft( geometry, Turned( pose, pose, centre, hold, up ), hold );
								pose = reached;
								aimMiss = MathF.Max( aimMiss, miss );
							}
							Add( poses, f, PlayerRoles.SheetColumns, pose, barrel );
						}
						if ( poses.Count >= 3 ) result.Sheets[(kind, stance)] = poses;
					}
					if ( ComposesSheets( kind ) ) result.Misses[$"{kind} aim"] = aimMiss;
				}
				else if ( kind == Throw && Frame( PlayerRoles.ThrowAim, 0 ) is { } throwAim )
					foreach ( var stance in Upright ) result.Aimed[(kind, stance)] = Over( bases[stance], throwAim, arms );

				// Prone
				if ( ComposesProne( kind ) && asrCentre != null && FrameCount( PlayerRoles.AimProne ) > 0 )
				{
					var classGun = GunInHand( geometry, asrCentre );
					var ownGun = GunInHand( geometry, hold );
					var asrBarrel = Vector3.Transform( Vector3.UnitX, Quaternion.Inverse( CharacterPose.ToModel( geometry, asrCentre )[hand].Rotation ) );
					var poses = new List<(Vector2, int, BoneTransform[])>();
					float rightMiss = 0f, leftMiss = 0f;
					for ( int f = 0; f < FrameCount( PlayerRoles.AimProne ); f++ )
					{
						var raw = Frame( PlayerRoles.AimProne, f );
						var (pose, r, l) = OntoGun( geometry, raw, classGun, hold, ownGun );
						rightMiss = MathF.Max( rightMiss, r );
						leftMiss = MathF.Max( leftMiss, l );
						// (where it aims: the sheet's own gun, measured as the rifle class's)
						var angles = PlayerSheets.Aim( CharacterPose.ToModel( geometry, raw ), hand, asrBarrel );
						Add( poses, f, PlayerRoles.ProneSheetColumns, pose, angles: new Vector2( PlayerRoles.SheetYaw( f, PlayerRoles.ProneSheetColumns ), angles.Y ) );
					}
					if ( poses.Count >= 3 )
					{
						result.Sheets[(kind, "prone")] = poses;
						result.Ready[(kind, "prone")] = poses.OrderBy( p => p.Item1.Length() ).First().Item3;
					}
					result.Misses[$"{kind} prone"] = MathF.Max( rightMiss, leftMiss );
				}
				else if ( kind == Handgun && Frame( PlayerRoles.HandgunAimStand, PlayerRoles.SheetCentre ) is { } hgCentre && FrameCount( PlayerRoles.HandgunAimProne ) > 0 )
				{
					var barrel = result.Barrels.TryGetValue( kind, out var known ) ? known : Vector3.UnitX;
					var poses = new List<(Vector2, int, BoneTransform[])>();
					for ( int f = 0; f < FrameCount( PlayerRoles.HandgunAimProne ); f++ )
						Add( poses, f, PlayerRoles.ProneSheetColumns, Frame( PlayerRoles.HandgunAimProne, f ), barrel );
					if ( poses.Count >= 3 )
					{
						result.Sheets[(kind, "prone")] = poses;
						result.Ready[(kind, "prone")] = poses.OrderBy( p => p.Item1.Length() ).First().Item3;
					}
				}
				else if ( kind == Throw && Frame( PlayerRoles.ThrowProne, 0 ) is { } throwProne )
				{
					result.Ready[(kind, "prone")] = throwProne;
					if ( Frame( PlayerRoles.ThrowProneAim, 0 ) is { } throwProneAim ) result.Aimed[(kind, "prone")] = throwProneAim;
				}
			}
			return result;

			// A frame at its column's turn and the pitch it points the barrel to (two on one point would make a flat
			// triangle in the blend space: the later is left out)
			void Add( List<(Vector2 Angles, int Frame, BoneTransform[] Pose)> poses, int frame, int columns, BoneTransform[] pose, Vector3 barrel = default, Vector2? angles = null )
			{
				var at = angles ?? new Vector2( PlayerRoles.SheetYaw( frame, columns ), PlayerSheets.Aim( CharacterPose.ToModel( geometry, pose ), hand, barrel ).Y );
				if ( !float.IsFinite( at.Y ) ) return;
				foreach ( var p in poses )
					if ( ( p.Angles - at ).Length() < 1f ) return;
				poses.Add( (at, frame, pose) );
			}
		}

		public const string Spine = "SKL_001_SPINE", LeftShoulder = "SKL_010_LSHLD", RightShoulder = "SKL_020_RSHLD",
			LeftUpperArm = "SKL_011_LUARM", LeftForearm = "SKL_012_LFARM", LeftHand = "SKL_013_LHAND",
			RightUpperArm = "SKL_021_RUARM", RightForearm = "SKL_022_RFARM", RightHand = PlayerSheets.RightHand;

		/// <summary>The bone and everything below it.</summary>
		public static bool[] Below( CharacterGeometry geometry, string bone )
		{
			var result = new bool[geometry.Bones.Count];
			int root = geometry.FindBone( bone );
			if ( root < 0 ) return result;
			result[root] = true;
			// (parents come before their children)
			for ( int b = root + 1; b < result.Length; b++ )
				if ( geometry.Bones[b].Parent >= 0 && result[geometry.Bones[b].Parent] ) result[b] = true;
			return result;
		}

		/// <summary>Both arms, from the shoulders down.</summary>
		public static bool[] Arms( CharacterGeometry geometry )
		{
			var left = Below( geometry, LeftShoulder );
			var right = Below( geometry, RightShoulder );
			for ( int b = 0; b < left.Length; b++ ) left[b] |= right[b];
			return left;
		}

		static BoneTransform[] Copy( BoneTransform[] pose )
		{
			var result = new BoneTransform[pose.Length];
			Array.Copy( pose, result, pose.Length );
			return result;
		}

		/// <summary><paramref name="onto"/> with the bones in <paramref name="mask"/> taken from <paramref name="from"/>.</summary>
		public static BoneTransform[] Over( BoneTransform[] onto, BoneTransform[] from, bool[] mask )
		{
			var result = Copy( onto );
			for ( int b = 0; b < result.Length; b++ )
				if ( mask[b] ) result[b] = from[b];
			return result;
		}

		/// <summary>
		/// <paramref name="onto"/> with the masked bones turned by the change <paramref name="frame"/> makes from
		/// <paramref name="centre"/>, put in front of <paramref name="hold"/>'s own turn (rotation frame × centre⁻¹ × hold),
		/// at the hold's local positions.
		/// </summary>
		public static BoneTransform[] Turned( BoneTransform[] onto, BoneTransform[] frame, BoneTransform[] centre, BoneTransform[] hold, bool[] mask )
		{
			var result = Copy( onto );
			for ( int b = 0; b < result.Length; b++ )
				if ( mask[b] )
					result[b] = new BoneTransform( hold[b].Position,
						Quaternion.Normalize( frame[b].Rotation * Quaternion.Inverse( centre[b].Rotation ) * hold[b].Rotation ) );
			return result;
		}

		/// <summary>
		/// The left hand put back where <paramref name="hold"/> has it on the right hand (two bones, the elbow kept on its
		/// side; clamped at arm's reach), its fingers as the hold has them. Returns the pose and how far the hand fell short
		/// (inches).
		/// </summary>
		public static (BoneTransform[] Pose, float Miss) ReachLeft( CharacterGeometry geometry, BoneTransform[] pose, BoneTransform[] hold )
		{
			int right = geometry.FindBone( RightHand ), left = geometry.FindBone( LeftHand );
			if ( right < 0 || left < 0 ) return (pose, 0f);
			var held = CharacterPose.ToModel( geometry, hold );
			// The left hand in the right hand's frame, as the hold has it
			var inRight = Relative( held[right], held[left] );
			var model = CharacterPose.ToModel( geometry, pose );
			return Reach( geometry, pose, model, LeftUpperArm, LeftForearm, LeftHand, model[right].Then( inRight ), hold );
		}

		/// <summary>The gun's grip point in the right hand's frame: 8 cm down the palm (s&amp;box inches).</summary>
		static readonly Vector3 Grip = new( 0f, -0.08f * 39.3701f, 0f );

		/// <summary>
		/// Both hands put on the gun as <paramref name="hold"/> holds it, the gun kept where <paramref name="pose"/> has it:
		/// its turn the right hand's in the pose times <paramref name="classGun"/> (the gun's axes in the class's hand: the
		/// inverse of the hand's rotation at its standing sheet's centre); <paramref name="ownGun"/> the same for the hold.
		/// Returns the pose and the hands' misses (inches), right then left.
		/// </summary>
		public static (BoneTransform[] Pose, float RightMiss, float LeftMiss) OntoGun( CharacterGeometry geometry, BoneTransform[] pose, Quaternion classGun,
			BoneTransform[] hold, Quaternion ownGun )
		{
			int right = geometry.FindBone( RightHand ), left = geometry.FindBone( LeftHand );
			if ( right < 0 || left < 0 ) return (pose, 0f, 0f);
			var model = CharacterPose.ToModel( geometry, pose );
			var gun = new BoneTransform( model[right].Apply( Grip ), Quaternion.Normalize( model[right].Rotation * classGun ) );
			var held = CharacterPose.ToModel( geometry, hold );
			var heldGun = new BoneTransform( held[right].Apply( Grip ), Quaternion.Normalize( held[right].Rotation * ownGun ) );
			var rightTarget = gun.Then( Relative( heldGun, held[right] ) );
			var leftTarget = gun.Then( Relative( heldGun, held[left] ) );
			var (afterRight, rightMiss) = Reach( geometry, pose, model, RightUpperArm, RightForearm, RightHand, rightTarget, hold );
			var (afterLeft, leftMiss) = Reach( geometry, afterRight, CharacterPose.ToModel( geometry, afterRight ), LeftUpperArm, LeftForearm, LeftHand, leftTarget, hold );
			return (afterLeft, rightMiss, leftMiss);
		}

		/// <summary>The gun's axes in a posed right hand: the inverse of the hand's model rotation (its centre frame: level, ahead).</summary>
		public static Quaternion GunInHand( CharacterGeometry geometry, BoneTransform[] pose )
		{
			int right = geometry.FindBone( RightHand );
			return right < 0 ? Quaternion.Identity : Quaternion.Inverse( CharacterPose.ToModel( geometry, pose )[right].Rotation );
		}

		/// <summary>The transform of <paramref name="child"/> in <paramref name="parent"/>'s frame (both model transforms).</summary>
		static BoneTransform Relative( BoneTransform parent, BoneTransform child )
		{
			var inverse = Quaternion.Inverse( parent.Rotation );
			return new BoneTransform( Vector3.Transform( child.Position - parent.Position, inverse ), Quaternion.Normalize( inverse * child.Rotation ) );
		}

		/// <summary>
		/// Two-bone reach: the upper arm and forearm turned so the hand lands on <paramref name="target"/> (clamped just
		/// short of full reach, the elbow on the side it was), the hand turned to the target's rotation, its fingers from
		/// <paramref name="fingers"/>. Returns the pose and the shortfall (inches).
		/// </summary>
		static (BoneTransform[] Pose, float Miss) Reach( CharacterGeometry geometry, BoneTransform[] pose, BoneTransform[] model, string upperName, string foreName, string handName,
			BoneTransform target, BoneTransform[] fingers )
		{
			int upper = geometry.FindBone( upperName ), fore = geometry.FindBone( foreName ), hand = geometry.FindBone( handName );
			if ( upper < 0 || fore < 0 || hand < 0 || geometry.Bones[fore].Parent != upper || geometry.Bones[hand].Parent != fore ) return (pose, 0f);
			Vector3 a = model[upper].Position, e = model[fore].Position, w = model[hand].Position;
			float l1 = Vector3.Distance( a, e ), l2 = Vector3.Distance( e, w );
			var toTarget = target.Position - a;
			float d = toTarget.Length();
			if ( l1 < 1e-4f || l2 < 1e-4f || d < 1e-4f ) return (pose, 0f);
			float reach = ( l1 + l2 ) * 0.999f;
			float miss = MathF.Max( 0f, d - reach );
			d = MathF.Min( d, reach );
			var u = toTarget / toTarget.Length();
			var pole = ( e - a ) - Vector3.Dot( e - a, u ) * u;
			if ( pole.LengthSquared() < 1e-8f ) pole = Perpendicular( u );
			pole = Vector3.Normalize( pole );
			float x = ( l1 * l1 - l2 * l2 + d * d ) / ( 2f * d );
			var elbow = a + u * x + pole * MathF.Sqrt( MathF.Max( 0f, l1 * l1 - x * x ) );
			var wrist = a + u * d;

			var upperRotation = Quaternion.Normalize( Between( e - a, elbow - a ) * model[upper].Rotation );
			var foreModelBefore = Quaternion.Normalize( model[upper].Rotation * pose[fore].Rotation );
			// (the forearm's turn in the model, before: carried along by the upper arm's, then turned onto the wrist)
			var carried = Quaternion.Normalize( Between( e - a, elbow - a ) * foreModelBefore );
			var carriedWrist = elbow + Vector3.Transform( w - e, Between( e - a, elbow - a ) );
			var foreRotation = Quaternion.Normalize( Between( carriedWrist - elbow, wrist - elbow ) * carried );

			var result = Copy( pose );
			int upperParent = geometry.Bones[upper].Parent;
			var parentRotation = upperParent >= 0 ? model[upperParent].Rotation : Quaternion.Identity;
			result[upper] = new BoneTransform( pose[upper].Position, Quaternion.Normalize( Quaternion.Inverse( parentRotation ) * upperRotation ) );
			result[fore] = new BoneTransform( pose[fore].Position, Quaternion.Normalize( Quaternion.Inverse( upperRotation ) * foreRotation ) );
			result[hand] = new BoneTransform( pose[hand].Position, Quaternion.Normalize( Quaternion.Inverse( foreRotation ) * target.Rotation ) );
			// The fingers as the hold has them
			var below = Below( geometry, handName );
			for ( int b = 0; b < result.Length; b++ )
				if ( below[b] && b != hand ) result[b] = fingers[b];
			return (result, miss);
		}

		/// <summary>The shortest turn taking direction <paramref name="from"/> onto <paramref name="to"/>.</summary>
		static Quaternion Between( Vector3 from, Vector3 to )
		{
			from = Vector3.Normalize( from );
			to = Vector3.Normalize( to );
			float dot = Vector3.Dot( from, to );
			if ( dot > 0.999999f ) return Quaternion.Identity;
			if ( dot < -0.999999f ) return Quaternion.CreateFromAxisAngle( Perpendicular( from ), MathF.PI );
			var axis = Vector3.Cross( from, to );
			return Quaternion.Normalize( new Quaternion( axis, 1f + dot ) );
		}

		static Vector3 Perpendicular( Vector3 v ) =>
			Vector3.Normalize( MathF.Abs( v.X ) < 0.9f ? Vector3.Cross( v, Vector3.UnitX ) : Vector3.Cross( v, Vector3.UnitY ) );
	}
}
