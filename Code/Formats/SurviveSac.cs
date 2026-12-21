using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The Bomber's head sac as a body group, so it can burst: when it blows up the sac is switched off and the stump of
	/// its neck is left. The sac isn't a mesh of its own: its glowing core (zmb2_core0) and the ring on top are, but its
	/// skin is part of the body mesh. Every triangle with at least two corners skinned most to the sac's bones
	/// (<see cref="Bones"/>: SKL_050_NECK, SKL_051_NECK and anything below them) is moved into a mesh of its own in the
	/// body group <see cref="Group"/>, drawn only by its first choice ("intact"). The blast comes from
	/// <see cref="BlastBone"/>, where the game plays its "EXP_Head" effect. Engine-neutral: the loader builds both the
	/// standing model and the ragdoll this way, so the ragdoll keeps the burst look.
	/// </summary>
	public static class SurviveSac
	{
		public const string Group = "head sac";
		public const int Intact = 0, Burst = 1;
		public const string BlastBone = "SKL_050_NECK";
		public static readonly string[] Bones = { "SKL_050_NECK", "SKL_051_NECK" };

		/// <summary>What was moved: for each source batch, the new batch and its triangle count.</summary>
		public sealed class Split
		{
			public readonly List<(int From, int To, int Triangles)> Batches = new List<(int, int, int)>();
			public int Group = -1;
		}

		/// <summary>Moves the sac's triangles into their own body group; null when the model has no sac bones or was split already.</summary>
		public static Split Separate( CharacterGeometry geometry )
		{
			if ( geometry == null || geometry.BodyGroups.Exists( g => g.Name == Group ) ) return null;
			var sac = new HashSet<int>();
			foreach ( var name in Bones )
			{
				int bone = geometry.FindBone( name );
				if ( bone >= 0 ) sac.Add( bone );
			}
			if ( sac.Count == 0 ) return null;
			// And everything hanging from them (parents come before children)
			for ( int b = 0; b < geometry.Bones.Count; b++ )
				if ( geometry.Bones[b].Parent >= 0 && sac.Contains( geometry.Bones[b].Parent ) ) sac.Add( b );

			var split = new Split { Group = geometry.BodyGroups.Count };
			var group = new CharacterBodyGroup { Name = Group };
			group.Choices.Add( ("intact", -1, -1) );
			group.Choices.Add( ("burst", -1, -1) );
			int count = geometry.Batches.Count;
			for ( int b = 0; b < count; b++ )
			{
				var batch = geometry.Batches[b];
				if ( batch.BodyGroup >= 0 ) continue;
				var indices = batch.Mesh.Indices;
				var kept = new List<int>( indices.Count );
				CharacterBatch moved = null;
				Dictionary<int, int> remap = null;
				for ( int i = 0; i + 2 < indices.Count; i += 3 )
				{
					int inSac = 0;
					for ( int k = 0; k < 3; k++ )
						if ( batch.Weights[indices[i + k] * 4] > 0 && sac.Contains( batch.Bones[indices[i + k] * 4] ) ) inSac++;
					if ( inSac < 2 )
					{
						kept.Add( indices[i] );
						kept.Add( indices[i + 1] );
						kept.Add( indices[i + 2] );
						continue;
					}
					if ( moved == null )
					{
						moved = new CharacterBatch { Piece = batch.Piece, Package = batch.Package, BodyGroup = split.Group };
						moved.Choices.Add( Intact );
						moved.Mesh.Surface = batch.Mesh.Surface;
						remap = new Dictionary<int, int>();
					}
					for ( int k = 0; k < 3; k++ ) moved.Mesh.Indices.Add( Copy( batch, moved, indices[i + k], remap ) );
				}
				if ( moved == null ) continue;
				indices.Clear();
				indices.AddRange( kept );
				geometry.Batches.Add( moved );
				split.Batches.Add( (b, geometry.Batches.Count - 1, moved.Mesh.Indices.Count / 3) );
			}
			if ( split.Batches.Count == 0 ) return null;
			group.Batches = split.Batches.Count;
			geometry.BodyGroups.Add( group );
			return split;
		}

		/// <summary>Vertex <paramref name="index"/> of <paramref name="from"/> in <paramref name="to"/> (copied the first time).</summary>
		static int Copy( CharacterBatch from, CharacterBatch to, int index, Dictionary<int, int> remap )
		{
			if ( remap.TryGetValue( index, out int copied ) ) return copied;
			var source = from.Mesh;
			var mesh = to.Mesh;
			copied = mesh.Positions.Count;
			mesh.Positions.Add( source.Positions[index] );
			mesh.Normals.Add( source.Normals[index] );
			mesh.Tangents.Add( source.Tangents[index] );
			mesh.Uvs.Add( source.Uvs[index] );
			if ( index < source.Uvs2.Count ) mesh.Uvs2.Add( source.Uvs2[index] );
			for ( int k = 0; k < 4; k++ )
			{
				to.Bones.Add( from.Bones[index * 4 + k] );
				to.Weights.Add( from.Weights[index * 4 + k] );
			}
			remap[index] = copied;
			return copied;
		}
	}
}
