using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A rig for an archive made without one: The Phantom Pain's rats and birds (TppRat_layers, TppRaven_layers,
	/// Eagle_layers, Stork_layers) ship no .frig. Their clips name each unit after the skeleton bone it drives (the
	/// StrCode32 of "SKL_000_WAIST", not of "RIG_..."), with the root motion first (a QuaternionDiff and a VectorDiff
	/// segment). Each bone's rotation is relative to its parent: the stork's flight loop trails its legs straight back,
	/// as storks fly, where read as whole-body rotations they hang down (ANIMALS_UNITS=tpp_stork ANIMALS_FK=1). The root
	/// bone (the waist) also carries its position.
	/// <para>
	/// The birds' clips name their right wing SKL_020_RSHLD to SKL_023_RHAND (and a few more bones), which their models store
	/// under other names: the units left without a bone are paired with the bones left without a unit that mirror a driven
	/// one, in the order of the units driving their mirrors (the clips list the right side in the order of the left); failing
	/// that, with every bone left without a unit, in order, when there are as many of each.
	/// </para>
	/// </summary>
	public static class SkeletonRig
	{
		/// <summary>
		/// A rig made from <paramref name="clip"/>'s own units for <paramref name="skeleton"/>; <paramref name="paired"/>
		/// counts the units matched by order (unnamed), <paramref name="unmatched"/> the ones that drive nothing.
		/// </summary>
		public static FoxRig For( GaniClip clip, IReadOnlyList<CharacterBone> skeleton, out int paired, out int unmatched )
		{
			paired = unmatched = 0;
			var rig = new FoxRig();
			var byCode = new Dictionary<uint, int>();
			for ( int i = 0; i < skeleton.Count; i++ ) byCode[(uint)skeleton[i].NameHash] = i;

			var boneOf = new int[clip.Units.Count];
			var used = new bool[skeleton.Count];
			var loose = new List<int>();
			for ( int u = 0; u < clip.Units.Count; u++ )
			{
				boneOf[u] = -1;
				var unit = clip.Units[u];
				if ( IsRoot( unit ) ) continue;
				if ( byCode.TryGetValue( unit.NameHash, out int bone ) && !used[bone] ) { boneOf[u] = bone; used[bone] = true; }
				else loose.Add( u );
			}
			if ( loose.Count > 0 )
			{
				// The spare bones that mirror a driven one (the right wing's, a second tail feather), in the order of the units
				// driving their mirrors: the clips list the right side in the same order as the left
				var unitOfBone = new int[skeleton.Count];
				for ( int b = 0; b < skeleton.Count; b++ ) unitOfBone[b] = -1;
				for ( int u = 0; u < boneOf.Length; u++ ) if ( boneOf[u] >= 0 ) unitOfBone[boneOf[u]] = u;
				var mirrors = new List<(int Bone, int Order)>();
				for ( int b = 0; b < skeleton.Count; b++ )
				{
					if ( used[b] ) continue;
					int mirror = Mirror( skeleton, b );
					if ( mirror >= 0 && unitOfBone[mirror] >= 0 ) mirrors.Add( (b, unitOfBone[mirror]) );
				}
				mirrors.Sort( ( a, c ) => a.Order.CompareTo( c.Order ) );
				var spare = new List<int>();
				for ( int b = 0; b < skeleton.Count; b++ ) if ( !used[b] ) spare.Add( b );
				var candidates = mirrors.Count == loose.Count ? mirrors.ConvertAll( m => m.Bone ) : spare.Count == loose.Count ? spare : null;
				if ( candidates != null )
					for ( int i = 0; i < loose.Count; i++ ) { boneOf[loose[i]] = candidates[i]; paired++; }
				else unmatched = loose.Count;
			}

			int segments = 0;
			for ( int u = 0; u < clip.Units.Count; u++ )
			{
				var layout = clip.Units[u].Layout;
				if ( layout.Segments.Count == 0 ) continue;
				var rigUnit = new RigUnit
				{
					Index = rig.Units.Count,
					TrackCount = layout.Segments.Count,
					FirstSegment = layout.Segments[0].Id,
				};
				segments = Math.Max( segments, layout.Segments[layout.Segments.Count - 1].Id + 1 );
				if ( IsRoot( clip.Units[u] ) ) rigUnit.Type = RigUnitType.Root;
				else if ( boneOf[u] < 0 ) continue;
				else
				{
					int bone = boneOf[u];
					// The root bone's position is its whole position; every other bone turns about its parent
					rigUnit.Type = skeleton[bone].Parent < 0 && HasPosition( clip.Units[u] ) ? RigUnitType.Transform : RigUnitType.LocalOrientation;
					rigUnit.Bones = new[] { rig.Bones.Count };
					rig.Bones.Add( new RigBone { Unit = rigUnit.Index, NameHash = (uint)skeleton[bone].NameHash } );
				}
				rig.Units.Add( rigUnit );
			}
			rig.SegmentCount = segments;
			return rig;
		}

		/// <summary>
		/// Some of the birds' clips (the vulture's fast flight and landing, the stork's take-off and landing) store only the
		/// left half of the body: each bone the clip leaves still whose mirror image it moves takes that bone's motion,
		/// mirrored across the body's middle (parent-relative rotations, X flipped). Returns how many bones it filled.
		/// </summary>
		public static int MirrorMissing( AnimationClip clip, IReadOnlyList<CharacterBone> skeleton )
		{
			int filled = 0;
			for ( int b = 0; b < skeleton.Count; b++ )
			{
				if ( clip.Tracks.ContainsKey( skeleton[b].NameHash ) ) continue;
				int mirror = Mirror( skeleton, b );
				if ( mirror < 0 || !clip.Tracks.TryGetValue( skeleton[mirror].NameHash, out var source ) || source.Rotations == null ) continue;
				var rotations = new System.Numerics.Quaternion[source.Rotations.Length];
				for ( int f = 0; f < rotations.Length; f++ )
				{
					var q = source.Rotations[f];
					rotations[f] = new System.Numerics.Quaternion( q.X, -q.Y, -q.Z, q.W );
				}
				System.Numerics.Vector3[] positions = null;
				if ( source.Positions != null )
				{
					positions = new System.Numerics.Vector3[source.Positions.Length];
					for ( int f = 0; f < positions.Length; f++ ) positions[f] = source.Positions[f] * new System.Numerics.Vector3( -1, 1, 1 );
				}
				clip.Tracks[skeleton[b].NameHash] = new AnimationTrack { BoneHash = skeleton[b].NameHash, BoneName = skeleton[b].Name, Rotations = rotations, Positions = positions };
				filled++;
			}
			return filled;
		}

		/// <summary>The bone on the other side of <paramref name="bone"/> (bind position mirrored across X, within a millimetre), or -1.</summary>
		static int Mirror( IReadOnlyList<CharacterBone> skeleton, int bone )
		{
			var at = skeleton[bone].FoxPosition;
			if ( Math.Abs( at.X ) < 1e-3f ) return -1;
			for ( int b = 0; b < skeleton.Count; b++ )
			{
				var other = skeleton[b].FoxPosition;
				if ( b != bone && Math.Abs( other.X + at.X ) < 1e-3f && Math.Abs( other.Y - at.Y ) < 1e-3f && Math.Abs( other.Z - at.Z ) < 1e-3f ) return b;
			}
			return -1;
		}

		static bool IsRoot( GaniUnit unit )
		{
			foreach ( var segment in unit.Layout.Segments )
				if ( segment.Type == GaniSegmentType.QuaternionDiff || segment.Type == GaniSegmentType.VectorDiff ) return true;
			return false;
		}

		static bool HasPosition( GaniUnit unit )
		{
			for ( int s = 0; s < unit.Layout.Segments.Count && s < unit.Curves.Length; s++ )
				if ( unit.Layout.Segments[s].Type == GaniSegmentType.Vector3 && unit.Curves[s] != null ) return true;
			return false;
		}
	}
}
