using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>
	/// A survivor's hand closed on a handle in first person (<see cref="SurviveFirstPerson"/>): which of the hand's bones
	/// are the thumb and each finger, where the palm is, the channel a closed fist holds a handle in, and the fingers
	/// curled round a handle of a given thickness. The game's hand points (CNP_RIGHT_HAND, CNP_LEFT_HAND) put a weapon's
	/// handle across the knuckles' line on the knuckle joints themselves, and the fingers its idle clips close stay half
	/// open: on Survive's 1.5-2 in handles the handle ran through the knuckles with the fingers off it. Engine-neutral;
	/// the sizes are our choice, sized by the probe's grip check (inferred, not the game's).
	/// </summary>
	public static class SurviveGrip
	{
		/// <summary>A hand's bones: the hand, the thumb (base to end joint), and the index, middle, ring and little fingers (knuckle, middle and end joints).</summary>
		public sealed class HandBones
		{
			public int Hand;
			public int[] Thumb;
			public int[][] Fingers;
			public bool Right;
		}

		/// <summary>
		/// How far the palm's skin lies from the line of the hand's joints (wrist and knuckles) on the palm side (inches,
		/// the male hand; scaled by the hand's length for others).
		/// </summary>
		public const float PalmDepth = 0.6f;

		/// <summary>How far a finger's skin lies from its bones' line (inches, the male hand; scaled as <see cref="PalmDepth"/>).</summary>
		public const float FingerDepth = 0.38f;

		/// <summary>The male survivor's wrist to middle knuckle (inches): the hand the sizes above are for.</summary>
		const float MaleHand = 3.67f;

		/// <summary>
		/// The hand's bones under <paramref name="hand"/>: of its child chains the thumb is the one starting nearest the
		/// wrist, the index finger the next nearest the thumb; the ring and little fingers hang from one shared bone (the
		/// ring finger the nearer the middle one). Null when the hand isn't built so.
		/// </summary>
		public static HandBones Find( CharacterGeometry geometry, int hand, bool right )
		{
			if ( hand < 0 ) return null;
			var b = geometry.Bones;
			List<int> Children( int i ) => Enumerable.Range( 0, b.Count ).Where( c => b[c].Parent == i ).ToList();
			// A chain of single children from a bone (the bone itself first)
			int[] Chain( int i )
			{
				var chain = new List<int> { i };
				for ( var next = Children( i ); next.Count == 1; next = Children( next[0] ) ) chain.Add( next[0] );
				return chain.ToArray();
			}
			var single = new List<int[]>();
			var shared = new List<int[]>();
			foreach ( int c in Children( hand ) )
			{
				var under = Children( c );
				if ( under.Count >= 2 ) shared.AddRange( under.Select( Chain ).Where( ch => ch.Length >= 3 ) );
				else if ( Chain( c ) is { Length: >= 3 } chain ) single.Add( chain );
			}
			if ( single.Count != 3 || shared.Count != 2 ) return null;
			Vector3 P( int i ) => b[i].Position;
			var thumb = single.OrderBy( ch => Vector3.Distance( P( ch[0] ), P( hand ) ) ).First();
			var rest = single.Where( ch => ch != thumb ).OrderBy( ch => Vector3.Distance( P( ch[0] ), P( thumb[0] ) ) ).ToList();
			var middle = rest[1];
			var ringPinky = shared.OrderBy( ch => Vector3.Distance( P( ch[0] ), P( middle[0] ) ) ).ToList();
			int[] Three( int[] ch ) => ch.Take( 3 ).ToArray();
			return new HandBones { Hand = hand, Right = right, Thumb = Three( thumb ), Fingers = new[] { Three( rest[0] ), Three( middle ), Three( ringPinky[0] ), Three( ringPinky[1] ) } };
		}

		/// <summary>The hand's size against the male hand the depths are for (wrist to middle knuckle).</summary>
		public static float Scale( HandBones hand, Func<int, Vector3> at ) => Vector3.Distance( at( hand.Fingers[1][0] ), at( hand.Hand ) ) / MaleHand;

		/// <summary>
		/// The palm: its centre on the skin (the middle of the wrist and the index, middle and little knuckles, moved
		/// <see cref="PalmDepth"/> to the palm side) and the way the palm faces, with the hand's bones where
		/// <paramref name="at"/> puts them.
		/// </summary>
		public static (Vector3 Centre, Vector3 Facing) Palm( HandBones hand, Func<int, Vector3> at )
		{
			var wrist = at( hand.Hand );
			var index = at( hand.Fingers[0][0] );
			var middle = at( hand.Fingers[1][0] );
			var little = at( hand.Fingers[3][0] );
			var facing = Vector3.Normalize( Vector3.Cross( middle - wrist, index - little ) ) * ( hand.Right ? -1f : 1f );
			return (( wrist + index + middle + little ) / 4f + facing * PalmDepth * Scale( hand, at ), facing);
		}

		/// <summary>
		/// Where a handle of <paramref name="radius"/> lies in the closed fist, in the hand bone's own space: the game's hand
		/// point (<paramref name="handPoint"/>: its +X along the handle, square across the hand) laid across the palm on the
		/// natural diagonal (its far end turned <see cref="Diagonal"/> toward the fingertips: the handle runs from the
		/// index finger's root to the heel of the hand) and moved square to the handle off the palm's skin by the radius and
		/// a little, toward the fingers' roots, so the palm is on one side of it and the fingers curl round the rest
		/// (<see cref="Wrap"/>); along the handle it stays where the game's point is. The bind's metacarpals (they don't
		/// move in the clips).
		/// </summary>
		public static BoneTransform Channel( CharacterGeometry geometry, HandBones hand, float radius, BoneTransform handPoint )
		{
			var bind = geometry.Bones;
			var origin = bind[hand.Hand].Position;
			Vector3 Local( int i ) => bind[i].Position - origin; // bind rotations are the identity
			var (centre, facing) = Palm( hand, Local );
			float scale = Scale( hand, Local );
			var toFingers = Local( hand.Fingers[1][0] );
			var square = handPoint.ApplyDirection( Vector3.UnitX );
			float sense = Vector3.Dot( Vector3.Cross( facing, square ), toFingers ) >= 0f ? 1f : -1f;
			var rotation = Quaternion.Normalize( Quaternion.CreateFromAxisAngle( facing, sense * Diagonal * MathF.PI / 180f ) * handPoint.Rotation );
			var axis = Vector3.Transform( Vector3.UnitX, rotation );
			facing = Vector3.Normalize( facing - axis * Vector3.Dot( facing, axis ) );
			toFingers = Vector3.Normalize( toFingers - axis * Vector3.Dot( toFingers, axis ) - facing * Vector3.Dot( toFingers, facing ) );
			var point = centre + facing * ( radius + ChannelGap * scale ) + toFingers * ( ChannelForward * scale );
			point += axis * Vector3.Dot( handPoint.Position - point, axis );
			return new BoneTransform( point, rotation );
		}

		/// <summary>
		/// How far (degrees) a handle's far end is turned from square across the hand toward the fingertips: about 17°
		/// across the knuckles' line (which itself leans 7°), within the 15-20° a fist closes on a handle at.
		/// </summary>
		public const float Diagonal = 24f;

		/// <summary>How far off the palm's skin (inches) a handle's surface sits, and how far toward the fingers from the palm's centre.</summary>
		const float ChannelGap = 0.1f, ChannelForward = 0.35f;

		/// <summary>
		/// The fingers (and thumb) curled round a handle: each joint of each finger turned about the handle's line, from the
		/// knuckle out, until the next joint (the last: the fingertip) lies on the finger's skin's depth off the handle,
		/// flexing where it stood off it and opening where it went into it. <paramref name="hand"/>'s bones are posed by
		/// <paramref name="locals"/> (the hand bone's own space from its fingers' parents down); the handle's line passes
		/// through <paramref name="point"/> along <paramref name="axis"/> (the hand bone's space). Only the bones under the
		/// hand change.
		/// </summary>
		public static void Wrap( CharacterGeometry geometry, HandBones hand, BoneTransform[] locals, Vector3 point, Vector3 axis, float radius )
		{
			var b = geometry.Bones;
			// The hand's bones in the hand bone's own space
			var space = new BoneTransform[b.Count];
			var under = new bool[b.Count];
			space[hand.Hand] = BoneTransform.Identity;
			under[hand.Hand] = true;
			for ( int i = 0; i < b.Count; i++ )
				if ( i != hand.Hand && b[i].Parent >= 0 && under[b[i].Parent] ) { under[i] = true; space[i] = space[b[i].Parent].Then( locals[i] ); }
			Func<int, Vector3> at = i => space[i].Position;
			float scale = Scale( hand, at );
			var a = Vector3.Normalize( axis );
			var (_, facing) = Palm( hand, at );
			float Off( Vector3 p ) { var d = p - point; return ( d - a * Vector3.Dot( d, a ) ).Length(); }
			foreach ( var finger in hand.Fingers )
				Curl( finger, radius + FingerDepth * scale, facing );
			// Rewrite the locals of the chains from the hand's space
			for ( int i = 0; i < b.Count; i++ )
				if ( i != hand.Hand && under[i] ) locals[i] = PlayerArms.Inverse( space[b[i].Parent] ).Then( space[i] );

			// One finger's joints turned about lines along the handle's through each: the middle of the bone from it to the
			// next joint (or the tip) onto the ring (the bone's middle, not its end, so a bone's chord across the curve
			// doesn't cut into the handle)
			void Curl( int[] chain, float ring, Vector3 palm )
			{
				// The fingertip: past the end joint by most of the middle bone's length
				var tipOffset = PlayerArms.Inverse( space[chain[2]] ).ApplyDirection( ( at( chain[2] ) - at( chain[1] ) ) * TipShare );
				Vector3 Tip() => space[chain[2]].Apply( tipOffset );
				// Flexing turns the finger toward the palm side
				var root = at( chain[1] ) - at( chain[0] );
				float sense = Vector3.Dot( Vector3.Cross( a, root ), palm ) >= 0f ? 1f : -1f;
				for ( int j = 0; j < 3; j++ )
				{
					var pivot = at( chain[j] );
					Vector3 Next() => ( pivot + ( j < 2 ? at( chain[j + 1] ) : Tip() ) ) * 0.5f;
					// Turn bone chain[j] (and so those after it) about the line through its joint along the handle
					void Turn( float angle )
					{
						var q = Quaternion.CreateFromAxisAngle( a, angle * sense );
						for ( int k = j; k < 3; k++ )
							space[chain[k]] = new BoneTransform( pivot + Vector3.Transform( space[chain[k]].Position - pivot, q ), Quaternion.Normalize( q * space[chain[k]].Rotation ) );
					}
					const float Step = MathF.PI / 180f;
					float off = Off( Next() );
					if ( off > ring )
					{
						// Flex until the bone's middle is on the ring (at most JointMost), else as near as it comes
						float best = off, bestAt = 0f, turned = 0f;
						while ( turned < JointMost * Step )
						{
							Turn( Step );
							turned += Step;
							float now = Off( Next() );
							if ( now < best ) { best = now; bestAt = turned; }
							if ( now <= ring ) { bestAt = turned; break; }
						}
						Turn( bestAt - turned );
					}
					else
					{
						// Open until it is (at most JointOpen)
						float turned = 0f;
						while ( Off( Next() ) < ring && turned > -JointOpen * Step ) { Turn( -Step ); turned -= Step; }
					}
				}
			}
		}

		/// <summary>The fingertip past the end joint (a share of the middle bone's length), and the most a joint is flexed or opened (degrees).</summary>
		const float TipShare = 0.8f, JointMost = 100f, JointOpen = 45f;
	}
}
