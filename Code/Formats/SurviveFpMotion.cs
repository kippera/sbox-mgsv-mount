using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>
	/// The swings of s&amp;box's own first-person crowbar (weapons/crowbar/animations in the sandbox game), as the survivor's
	/// swung weapons play them: where the weapon's grip goes and how the right arm follows. They are sampled from the
	/// player's installed s&amp;box when the arms load (Resource.SurviveArmsLoader); nothing of them is kept in the mount. A
	/// rest low at the right, the weapon upright; each swing a flick up, a cut down through the middle and out of the view,
	/// then up again from below; each swing has a version that stops short on what it hits. Engine-neutral.
	/// </summary>
	public sealed class SurviveFpMotion
	{
		/// <summary>The clips read, by their file names, and the folder they're in.</summary>
		public const string Folder = "weapons/crowbar/animations/";
		public const string Idle = "idle", Deploy = "deploy";
		public static readonly string[] Swings = { "swing_01", "swing_02", "swing_03" }, Hits = { "hit_01", "hit_02", "hit_03" };
		public static IEnumerable<string> All => new[] { Idle, Deploy }.Concat( Swings ).Concat( Hits );

		/// <summary>The bones read: the weapon's, and the right arm's shoulder and elbow.</summary>
		public const string Weapon = "weapon_root", Shoulder = "arm_upper_R", Elbow = "arm_lower_R";

		/// <summary>When a swing that lands makes contact, as a share of when a miss crosses the middle (it stops short of it).</summary>
		public const float ContactShare = 0.7f;

		/// <summary>How far down its shaft from the crowbar's own origin the right fist closes (inches; the fingers' place on it, measured).</summary>
		const float GripDown = 4.5f;

		/// <summary>One moment: the grip (a weapon's right_hand point), and where the right shoulder and elbow are (view space, inches).</summary>
		public readonly struct Moment
		{
			public readonly SurviveFpPose Grip;
			public readonly Vector3 Shoulder, Elbow;

			public Moment( SurviveFpPose grip, Vector3 shoulder, Vector3 elbow )
			{
				Grip = grip;
				Shoulder = shoulder;
				Elbow = elbow;
			}

			/// <summary>From the crowbar's bones in view space: its shaft is its +Z, and it strikes along its +X.</summary>
			public static Moment From( BoneTransform weapon, Vector3 shoulder, Vector3 elbow ) =>
				new Moment( new SurviveFpPose( weapon.Apply( new Vector3( 0f, 0f, -GripDown ) ), weapon.ApplyDirection( Vector3.UnitZ ), weapon.ApplyDirection( Vector3.UnitX ) ), shoulder, elbow );

			/// <summary>Everything moved by <paramref name="move"/>.</summary>
			public Moment Moved( Vector3 move ) => new Moment( Grip.Moved( move ), Shoulder + move, Elbow + move );

			public static Moment Lerp( Moment a, Moment b, float t )
			{
				var turn = Quaternion.Slerp( a.Grip.Transform.Rotation, b.Grip.Transform.Rotation, t );
				return new Moment( new SurviveFpPose( Vector3.Lerp( a.Grip.At, b.Grip.At, t ), Vector3.Transform( Vector3.UnitX, turn ), Vector3.Transform( -Vector3.UnitZ, turn ),
						a.Grip.Twist + ( b.Grip.Twist - a.Grip.Twist ) * t ),
					Vector3.Lerp( a.Shoulder, b.Shoulder, t ), Vector3.Lerp( a.Elbow, b.Elbow, t ) );
			}
		}

		readonly Dictionary<string, (Moment[] Frames, float Seconds)> clips = new Dictionary<string, (Moment[], float)>( StringComparer.Ordinal );

		public void Add( string name, Moment[] frames, float seconds )
		{
			if ( frames != null && frames.Length > 0 ) clips[name] = (frames, seconds);
		}

		/// <summary>Whether every clip was read.</summary>
		public bool Complete => All.All( clips.ContainsKey );

		public float Seconds( string name ) => clips.TryGetValue( name, out var c ) ? c.Seconds : 0f;

		/// <summary>A clip at a time (seconds), between its frames; its last frame after its end.</summary>
		public Moment At( string name, float seconds )
		{
			var (frames, length) = clips[name];
			if ( frames.Length == 1 || length <= 0f ) return frames[0];
			float at = Math.Clamp( seconds / length, 0f, 1f ) * ( frames.Length - 1 );
			int i = Math.Min( (int)at, frames.Length - 2 );
			// While out of the view it jumps to where it comes back from: not through what lies between
			if ( Vector3.Distance( frames[i].Grip.At, frames[i + 1].Grip.At ) > 12f ) return frames[at - i < 0.5f ? i : i + 1];
			return Moment.Lerp( frames[i], frames[i + 1], at - i );
		}
	}
}
