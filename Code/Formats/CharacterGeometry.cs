using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// One bone of a character's merged skeleton. Fox Engine models store bind positions only, never rotations (see
	/// <see cref="FmdlBone"/>), so every bone's bind rotation is the identity: in Fox space and, because
	/// <see cref="FmdlCoordinates"/> is a pure rotation of the axes, in s&amp;box space too. A bone's frame is therefore
	/// the model's own frame moved to <see cref="Position"/>.
	/// </summary>
	public sealed class CharacterBone
	{
		/// <summary>The bone's name ("SKL_004_HEAD") when known, else "SKL_" plus its 48-bit hash in hex. Unique in a skeleton.</summary>
		public string Name;

		/// <summary>StrCode64 of the name: what the pieces are matched by.</summary>
		public ulong NameHash;

		/// <summary>Index of the parent in <see cref="CharacterGeometry.Bones"/>, or -1 for the root. Parents come before children.</summary>
		public int Parent = -1;

		/// <summary>Bind position in model space, s&amp;box units (inches, Z up, +X forward).</summary>
		public Vector3 Position;

		/// <summary>Bind position in the base model's Fox space (metres, Y up), as stored or as placed for an added bone.</summary>
		public Vector3 FoxPosition;

		/// <summary>Index into <see cref="CharacterGeometry.Pieces"/> of the piece that brought the bone (0: the main body).</summary>
		public int Piece;

		public override string ToString() => $"{Name} (parent {Parent})";
	}

	/// <summary>
	/// The vertices and triangles of one piece drawn with one look, skinned to the merged skeleton. <see cref="Mesh"/> holds
	/// positions, normals, tangents, UVs and the surface in s&amp;box space, exactly as a prop batch; the bone lists add four
	/// influences per vertex.
	/// </summary>
	public sealed class CharacterBatch
	{
		/// <summary>Index into <see cref="CharacterGeometry.Pieces"/>.</summary>
		public int Piece;

		/// <summary>The package the piece was read from: textures are looked for in the .pftxs next to it.</summary>
		public PackageInfo Package;

		/// <summary>Geometry and surface, as for a prop (its <see cref="PropBatch.Surface"/> material index is the piece's own).</summary>
		public readonly PropBatch Mesh = new PropBatch();

		/// <summary>Four bone indices per vertex into <see cref="CharacterGeometry.Bones"/>, strongest first (unused slots 0).</summary>
		public readonly List<int> Bones = new List<int>();

		/// <summary>Four weights per vertex matching <see cref="Bones"/>, summing to 1 (unused slots 0).</summary>
		public readonly List<float> Weights = new List<float>();

		/// <summary>
		/// Index into <see cref="CharacterGeometry.BodyGroups"/> when this batch is drawn only with some of a body group's
		/// choices (<see cref="Choices"/>), or -1 for a batch drawn whatever the body groups say.
		/// </summary>
		public int BodyGroup = -1;

		/// <summary>The choices of <see cref="BodyGroup"/> that draw this batch, ascending; empty when it has none.</summary>
		public readonly List<int> Choices = new List<int>();

		/// <summary>True when the default outfit (choice 0 of every body group) draws this batch.</summary>
		public bool DrawnByDefault => BodyGroup < 0 || ( Choices.Count > 0 && Choices[0] == 0 );
	}

	/// <summary>
	/// A switchable part of a character's outfit, for s&amp;box's body groups: one or more of a variation's choice kinds
	/// (<see cref="FovaChoice.Kind"/>: the cap and helmet share "headgear"). Choice 0 is the outfit the character is built
	/// in (<see cref="FovaOutfit.Pick"/> with the recipe's picks); every other choice changes one kind's option.
	/// </summary>
	public sealed class CharacterBodyGroup
	{
		/// <summary>The group's name, e.g. "headgear", "chest rig", "look 1".</summary>
		public string Name;

		/// <summary>The choice kinds the group switches.</summary>
		public readonly List<int> Kinds = new List<int>();

		/// <summary>Per choice: a label ("none", "cap", "helmet", "option 2") and the pick it makes (kind, option or <see cref="FovaOutfit.None"/>).</summary>
		public readonly List<(string Label, int Kind, int Option)> Choices = new List<(string, int, int)>();

		/// <summary>How many batches only some choices draw.</summary>
		public int Batches;

		public override string ToString() => $"{Name}: {string.Join( ", ", Choices.ConvertAll( c => c.Label ) )}";
	}

	/// <summary>
	/// A named set of texture swaps for s&amp;box's material groups: the hands' skin tone (a soldier body's choice kind 100),
	/// or an animal's alternative coat (another variation of the same model). Applied over the batches' own textures.
	/// </summary>
	public sealed class CharacterMaterialGroup
	{
		/// <summary>The group's name, e.g. "skin 4" or "coat ber0_c01".</summary>
		public string Name;

		/// <summary>The swaps: batch (index into <see cref="CharacterGeometry.Batches"/>), texture role, texture.</summary>
		public readonly List<(int Batch, string Role, FtexSource Source)> Swaps = new List<(int, string, FtexSource)>();

		public override string ToString() => $"{Name} ({Swaps.Count} swaps)";
	}

	/// <summary>One model of a character, and what building it did: how its bones joined the skeleton and what was drawn.</summary>
	public sealed class CharacterPiece
	{
		/// <summary>The .fmdl's game path.</summary>
		public string Path;

		/// <summary>Where it was read from.</summary>
		public PackagedFile File;

		public FmdlFile Model;

		/// <summary>"recipe", or the path of the variation that attached it.</summary>
		public string AddedBy;

		/// <summary>The piece's bone indices mapped to <see cref="CharacterGeometry.Bones"/>.</summary>
		public int[] BoneMap;

		/// <summary>Bones found in the skeleton by name, and bones added to it from this piece.</summary>
		public int MatchedBones, AddedBones;

		/// <summary>Names (or hashes) of the bones this piece added.</summary>
		public readonly List<string> Added = new List<string>();

		/// <summary>
		/// How far the piece's model space sits from the main body's, in Fox metres: the merged position minus the piece's
		/// own, averaged over the matched bones (a face is modelled around its chest bone, so about (0, 0.15, 0)), and the
		/// largest difference between one matched bone's offset and that average (0 when the piece fits the body exactly).
		/// </summary>
		public Vector3 Offset;
		public float OffsetSpread;

		/// <summary>Meshes drawn, and meshes left out (shadow proxies, hidden mesh groups).</summary>
		public int DrawnMeshes, HiddenMeshes;

		/// <summary>Meshes the default outfit doesn't draw but a body group choice does (gear, a look's alternatives).</summary>
		public int SwitchableMeshes;

		/// <summary>Each mesh group's visibility once the variations are applied (indices as in <see cref="FmdlFile.MeshGroups"/>).</summary>
		public bool[] GroupVisible;

		/// <summary>The variations applied, in order, e.g. "default svs0_rfl_v00_a.fv2 (same prefix)", with what each changed here.</summary>
		public readonly List<string> Variations = new List<string>();

		/// <summary>Surface textures replaced by the variations.</summary>
		public int TextureSwaps;

		public override string ToString() => Path;
	}

	/// <summary>
	/// A character built from a <see cref="CharacterRecipe"/> by <see cref="CharacterBuilder"/>: one merged skeleton, the
	/// skinned batches of every piece in s&amp;box space at the highest level of detail, and what went wrong. Engine-neutral.
	/// </summary>
	public sealed class CharacterGeometry
	{
		public CharacterRecipe Recipe;

		/// <summary>The merged skeleton, parents before children; bone 0 is the main body's root.</summary>
		public readonly List<CharacterBone> Bones = new List<CharacterBone>();

		public readonly List<CharacterBatch> Batches = new List<CharacterBatch>();

		/// <summary>The outfit's switchable parts (equipment, clothes looks), for s&amp;box body groups; choice 0 of each is the built outfit.</summary>
		public readonly List<CharacterBodyGroup> BodyGroups = new List<CharacterBodyGroup>();

		/// <summary>
		/// Alternative looks that only swap textures, for s&amp;box material groups (the built look is the model's own
		/// "default"); <see cref="DefaultMaterialGroup"/> names the one the build already wears, when there is one.
		/// </summary>
		public readonly List<CharacterMaterialGroup> MaterialGroups = new List<CharacterMaterialGroup>();

		/// <summary>The <see cref="MaterialGroups"/> entry matching the textures the character is built with, or null.</summary>
		public string DefaultMaterialGroup;

		/// <summary>The models, main body first, then the rest of the recipe, then models variations attached.</summary>
		public readonly List<CharacterPiece> Pieces = new List<CharacterPiece>();

		/// <summary>Everything that didn't go to plan (a model or variation not found, a texture swap with no texture, ...).</summary>
		public readonly List<string> Problems = new List<string>();

		/// <summary>Every solid triangle (as for props), for collision and traces.</summary>
		public readonly List<Vector3> SolidPoints = new List<Vector3>();
		public readonly List<int> SolidIndices = new List<int>();

		/// <summary>Box around everything drawn (zero when nothing is).</summary>
		public Vector3 Min, Max;

		/// <summary>
		/// How far everything was raised (s&amp;box units, along Z) so the lowest drawn point sits at the model's origin. Fox
		/// models put their origin at the hips; s&amp;box places a character (a player model, an NPC) by its feet. Bone
		/// <see cref="CharacterBone.FoxPosition"/>s are not raised: stage 3 adds this to the root when it bakes animations.
		/// </summary>
		public float GroundOffset;

		/// <summary>
		/// Hangs on its parent what hangs on a bone that never moves against it and that only switchable meshes use, which
		/// looks exactly the same. In s&amp;box a Soviet soldier's rolled sleeves (look 1, option 1) drew a long blade from
		/// each bare forearm, whose upper end alone uses four elbow and shoulder helpers (SKL_f95f17c46537, SKL_633d4b89fc94
		/// and two more); posed offline it is whole, so the engine is thought not to place bones so seldom used.
		/// The bones stay in the skeleton. Returns how many were emptied.
		/// </summary>
		public int FoldStillBones( ICollection<ulong> driven, IEnumerable<int> alsoDriven = null )
		{
			var used = new bool[Bones.Count];
			var keep = new bool[Bones.Count];
			if ( alsoDriven != null ) foreach ( int b in alsoDriven ) keep[b] = true;
			foreach ( var batch in Batches )
				for ( int i = 0; i < batch.Bones.Count; i++ )
				{
					if ( batch.Weights[i] <= 0 ) continue;
					used[batch.Bones[i]] = true;
					if ( batch.BodyGroup < 0 ) keep[batch.Bones[i]] = true;
				}
			var target = new int[Bones.Count];
			int folded = 0;
			for ( int b = 0; b < target.Length; b++ )
			{
				bool still = Bones[b].Parent >= 0 && !keep[b] && !driven.Contains( Bones[b].NameHash );
				target[b] = still ? target[Bones[b].Parent] : b;
				if ( still && used[b] ) folded++;
			}
			if ( folded == 0 ) return 0;
			var merged = new List<(int Bone, float Weight)>( 4 );
			foreach ( var batch in Batches )
				for ( int v = 0; v + 3 < batch.Bones.Count; v += 4 )
				{
					merged.Clear();
					for ( int k = 0; k < 4; k++ )
					{
						float weight = batch.Weights[v + k];
						if ( weight <= 0 ) continue;
						int bone = target[batch.Bones[v + k]], at = merged.FindIndex( m => m.Bone == bone );
						if ( at < 0 ) merged.Add( (bone, weight) );
						else merged[at] = (bone, merged[at].Weight + weight);
					}
					merged.Sort( ( x, y ) => y.Weight.CompareTo( x.Weight ) );
					for ( int k = 0; k < 4; k++ ) (batch.Bones[v + k], batch.Weights[v + k]) = k < merged.Count ? merged[k] : (0, 0f);
				}
			return folded;
		}

		/// <summary>Raises everything so the lowest drawn point is at Z = 0 (see <see cref="GroundOffset"/>).</summary>
		public void StandOnOrigin()
		{
			if ( IsEmpty || Max.Z <= Min.Z ) return;
			float lift = -Min.Z;
			if ( Math.Abs( lift ) < 1e-4f ) return;
			var up = new Vector3( 0, 0, lift );
			foreach ( var bone in Bones ) bone.Position += up;
			foreach ( var batch in Batches )
			{
				var positions = batch.Mesh.Positions;
				for ( int i = 0; i < positions.Count; i++ ) positions[i] += up;
			}
			for ( int i = 0; i < SolidPoints.Count; i++ ) SolidPoints[i] += up;
			Min += up;
			Max += up;
			GroundOffset += lift;
		}

		/// <summary>The skeleton's bone count before merging (the main body's).</summary>
		public int BaseBones;

		/// <summary>Bones dropped because the merged skeleton was too big to skin: ones that move no vertex and carry none that do.</summary>
		public int PrunedBones;

		/// <summary>Leaf bones whose weights went to their parents because the skeleton was still too big (cloth simulation bones).</summary>
		public int FoldedBones;

		readonly Dictionary<ulong, int> byHash = new Dictionary<ulong, int>();

		/// <summary>True when nothing is drawn.</summary>
		public bool IsEmpty => Batches.Count == 0;

		public int TriangleCount
		{
			get
			{
				int count = 0;
				foreach ( var batch in Batches ) count += batch.Mesh.Indices.Count / 3;
				return count;
			}
		}

		public int VertexCount
		{
			get
			{
				int count = 0;
				foreach ( var batch in Batches ) count += batch.Mesh.Positions.Count;
				return count;
			}
		}

		/// <summary>The merged bone with this name hash, or -1.</summary>
		public int FindBone( ulong hash ) => byHash.TryGetValue( hash, out int index ) ? index : -1;

		/// <summary>The merged bone with this name, or -1.</summary>
		public int FindBone( string name ) => FindBone( FmdlNames.Hash( name ) );

		/// <summary>Adds a bone (its hash must not be in the skeleton yet) and returns its index.</summary>
		internal int AddBone( CharacterBone bone )
		{
			int index = Bones.Count;
			Bones.Add( bone );
			if ( !byHash.ContainsKey( bone.NameHash ) ) byHash.Add( bone.NameHash, index );
			return index;
		}

		/// <summary>Replaces the skeleton with the same bones in another order (parents already remapped).</summary>
		internal void ReplaceBones( List<CharacterBone> bones )
		{
			Bones.Clear();
			byHash.Clear();
			foreach ( var bone in bones ) AddBone( bone );
		}

		/// <summary>The bones from <paramref name="bone"/> up to the root, the bone itself first.</summary>
		public IEnumerable<int> Ancestry( int bone )
		{
			for ( int depth = 0; bone >= 0 && bone < Bones.Count && depth < 512; depth++ )
			{
				yield return bone;
				bone = Bones[bone].Parent;
			}
		}
	}
}
