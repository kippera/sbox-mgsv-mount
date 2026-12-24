using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A person without a head, for player addons that put the player's own head on an MGSV body (the Snake addon's
	/// request 12): "headless.vmdl" below a person's model is the same model with every triangle that follows the head
	/// cut out, in every body group choice (face, eyes, teeth, hair, beard, glasses, eyepatch, horn, and every cap,
	/// helmet, balaclava, beret, hood, goggles and headset). Everything from the collar down stays, scarves included.
	/// <para>
	/// A triangle goes when at least <see cref="Corners"/> of its corners are skinned more than <see cref="Share"/> to the
	/// head bone or anything below it (<see cref="HeadBones"/>; the neck is not a head bone, so the seam sits just under
	/// the jaw). Loose bits left above the neck (a few hairs at the nape, scraps of a hood) go too: a connected piece
	/// whose every vertex carries some head weight and none hangs lower than <see cref="IslandReach"/> below the joint.
	/// Bodies whose head is part of the body's own mesh (child soldiers, XOF, the one-piece cast) are cut the same way.
	/// </para>
	/// <para>
	/// A child model and not a "head" body group: a mesh in s&amp;box sits in one body group's choice, and a group can only
	/// switch meshes on, so the head pieces in the soldiers' headgear, goggles and gas mask groups couldn't also obey a
	/// head group. The child keeps the same bones, body groups, choices and material groups, so a renderer's body group
	/// mask and material group carry over between the two.
	/// </para>
	/// Engine-neutral, never changes the geometry (it is shared with the person's graphs): <see cref="Plan"/> returns the
	/// triangles to draw. Bodies to check by eye: XOF wss0 (its hose ends mid-air), sva0 (a rim of the helmet's neck
	/// guard), dds0_main1 and GZ dds0 (the mask's collar), rai0 and the high collars of sna4, wmu0 and wmu1.
	/// </summary>
	public static class CharacterHead
	{
		/// <summary>The head bone: the first found. Every bone below it counts as the head.</summary>
		public static readonly string[] HeadBones = { "SKL_004_HEAD", "SKL_005_HEAD" };

		/// <summary>A corner follows the head when more than this share of its weight is on head bones.</summary>
		public const float Share = 0.5f;

		/// <summary>A triangle is cut when at least this many of its corners follow the head.</summary>
		public const int Corners = 2;

		/// <summary>A loose piece goes when every vertex carries at least this much head weight...</summary>
		public const float IslandShare = 0.02f;

		/// <summary>...and none is lower than this many inches below the head joint.</summary>
		public const float IslandReach = 1.0f;

		/// <summary>Head weight above which a kept corner counts for <see cref="Cut.HighestKept"/>.</summary>
		public const float Headish = 0.05f;

		/// <summary>What to draw without the head.</summary>
		public sealed class Cut
		{
			/// <summary>The head bone's index and height (inches, Z up).</summary>
			public int HeadBone = -1;
			public float HeadZ;

			/// <summary>Per batch: null when nothing was cut (draw its own indices), else the indices kept (empty: it's gone).</summary>
			public List<int>[] Indices;

			/// <summary>Triangles kept, cut by the rule, and cut as loose pieces; meshes left with nothing, and meshes split.</summary>
			public int Kept, Dropped, Islands, BatchesGone, BatchesSplit;

			/// <summary>Inches below the head joint of the lowest corner that the rule cut (loose pieces are all within <see cref="IslandReach"/>).</summary>
			public float Deepest;

			/// <summary>Inches above the head joint of the highest corner kept that follows the head a little (a collar).</summary>
			public float HighestKept = float.NegativeInfinity;

			/// <summary>Per split mesh: "piece surface: kept k, cut d".</summary>
			public readonly List<string> Notes = new List<string>();

			public int Removed => Dropped + Islands;
		}

		/// <summary>Which bones are the head (the head bone and everything below it), or null when it has none.</summary>
		public static bool[] HeadSet( CharacterGeometry geometry, out int headBone )
		{
			headBone = -1;
			foreach ( var name in HeadBones )
				if ( ( headBone = geometry.FindBone( name ) ) >= 0 ) break;
			if ( headBone < 0 ) return null;
			var head = new bool[geometry.Bones.Count];
			for ( int b = 0; b < head.Length; b++ )
			{
				// Up the parents: the bones' order isn't relied on
				int at = b;
				for ( int steps = 0; at >= 0 && steps <= head.Length; steps++ )
				{
					if ( at == headBone ) { head[b] = true; break; }
					at = geometry.Bones[at].Parent;
				}
			}
			return head;
		}

		/// <summary>Each vertex's weight on head bones.</summary>
		public static float[] Shares( CharacterBatch batch, bool[] head )
		{
			int count = batch.Mesh.Positions.Count;
			var shares = new float[count];
			for ( int v = 0; v < count; v++ )
				for ( int k = 0; k < 4 && v * 4 + k < batch.Bones.Count; k++ )
				{
					int bone = batch.Bones[v * 4 + k];
					float weight = batch.Weights[v * 4 + k];
					if ( weight > 0 && bone >= 0 && bone < head.Length && head[bone] ) shares[v] += weight;
				}
			return shares;
		}

		/// <summary>The triangles to draw without the head, or null when the body has no head bone.</summary>
		public static Cut Plan( CharacterGeometry geometry )
		{
			var head = HeadSet( geometry, out int headBone );
			if ( head is null ) return null;
			var cut = new Cut { HeadBone = headBone, HeadZ = geometry.Bones[headBone].Position.Z, Indices = new List<int>[geometry.Batches.Count] };
			for ( int b = 0; b < geometry.Batches.Count; b++ )
			{
				var batch = geometry.Batches[b];
				var source = batch.Mesh;
				var shares = Shares( batch, head );
				var kept = new List<int>( source.Indices.Count );
				int dropped = 0;
				for ( int i = 0; i + 2 < source.Indices.Count; i += 3 )
				{
					int a = source.Indices[i], c = source.Indices[i + 1], d = source.Indices[i + 2];
					int following = ( shares[a] > Share ? 1 : 0 ) + ( shares[c] > Share ? 1 : 0 ) + ( shares[d] > Share ? 1 : 0 );
					if ( following >= Corners )
					{
						dropped++;
						foreach ( int v in new[] { a, c, d } )
							if ( shares[v] > Share ) cut.Deepest = System.Math.Max( cut.Deepest, cut.HeadZ - source.Positions[v].Z );
						continue;
					}
					kept.Add( a ); kept.Add( c ); kept.Add( d );
				}
				int islands = dropped > 0 || HasHeadWeight( shares ) ? DropIslands( source, kept, shares, cut.HeadZ ) : 0;
				foreach ( int v in kept )
					if ( shares[v] > Headish ) cut.HighestKept = System.Math.Max( cut.HighestKept, source.Positions[v].Z - cut.HeadZ );
				cut.Dropped += dropped;
				cut.Islands += islands;
				cut.Kept += kept.Count / 3;
				if ( dropped + islands == 0 ) continue;
				cut.Indices[b] = kept;
				if ( kept.Count == 0 ) cut.BatchesGone++;
				else
				{
					cut.BatchesSplit++;
					string piece = batch.Piece >= 0 && batch.Piece < geometry.Pieces.Count ? geometry.Pieces[batch.Piece].Path : "?";
					cut.Notes.Add( $"{piece} {source.Surface?.Shader}: kept {kept.Count / 3}, cut {dropped + islands}" );
				}
			}
			return cut;
		}

		static bool HasHeadWeight( float[] shares )
		{
			foreach ( float s in shares ) if ( s >= IslandShare ) return true;
			return false;
		}

		/// <summary>Removes from <paramref name="kept"/> the loose pieces above the neck; returns how many triangles went.</summary>
		static int DropIslands( PropBatch source, List<int> kept, float[] shares, float headZ )
		{
			int triangles = kept.Count / 3;
			if ( triangles == 0 ) return 0;
			// Pieces: triangles sharing a vertex, or a vertex at the same place (seams duplicate vertices)
			var parent = new int[source.Positions.Count];
			for ( int i = 0; i < parent.Length; i++ ) parent[i] = i;
			int Find( int x ) { while ( parent[x] != x ) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
			void Union( int x, int y ) { x = Find( x ); y = Find( y ); if ( x != y ) parent[x] = y; }
			var byPlace = new Dictionary<System.Numerics.Vector3, int>();
			foreach ( int v in kept )
			{
				if ( byPlace.TryGetValue( source.Positions[v], out int same ) ) Union( v, same );
				else byPlace[source.Positions[v]] = v;
			}
			for ( int t = 0; t < triangles; t++ )
			{
				Union( kept[t * 3], kept[t * 3 + 1] );
				Union( kept[t * 3], kept[t * 3 + 2] );
			}
			// A piece is loose when all of it follows the head a little and none of it hangs below the neck
			var loose = new Dictionary<int, bool>();
			foreach ( int v in kept )
			{
				int root = Find( v );
				bool ok = shares[v] >= IslandShare && source.Positions[v].Z >= headZ - IslandReach;
				loose[root] = loose.TryGetValue( root, out bool sofar ) ? sofar && ok : ok;
			}
			var result = new List<int>( kept.Count );
			int gone = 0;
			for ( int t = 0; t < triangles; t++ )
			{
				if ( loose[Find( kept[t * 3] )] ) { gone++; continue; }
				result.Add( kept[t * 3] ); result.Add( kept[t * 3 + 1] ); result.Add( kept[t * 3 + 2] );
			}
			kept.Clear();
			kept.AddRange( result );
			return gone;
		}
	}
}
