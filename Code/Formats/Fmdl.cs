// Ported from BobDoleOwndU/FMDL-Studio-v2 (MIT), read side only: Assets/Fmdl Studio/Scripts/Classes/Fmdl.cs.
// Field meanings (feature-header count overflow, mesh flags, vertex element types, texture reference forms) are from
// kapuragu/FoxEngineTemplates (MIT): fmdl.bt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// A Fox Engine model (.fmdl, magic "FMDL"). Ground Zeroes writes version 2.03 and names things with plain strings;
	/// The Phantom Pain writes 2.04 and names things with 64-bit hashes (StrCode64 for names, PathCode64 for texture
	/// paths, see <see cref="FmdlNames"/> and <see cref="FmdlTextureResolver"/>).
	/// <para>
	/// The file is a header, a table of "features" (fixed-size records: bones, mesh groups, meshes, materials, vertex
	/// layouts, ...) and a table of "buffers" (raw data: material parameter vectors, the vertex and index buffers,
	/// strings). Everything is decoded on <see cref="Read"/>; nothing refers back to the input afterwards.
	/// </para>
	/// <para>
	/// Everything is as stored: Fox Engine is right-handed, Y up, +Z forward, +X to the model's left, in metres, with
	/// clockwise front faces and V = 0 at the top row of the texture. <see cref="FmdlCoordinates"/> converts to s&amp;box.
	/// </para>
	/// </summary>
	public sealed class FmdlFile
	{
		/// <summary>The header's version: 2.03 (Ground Zeroes, and 1 of 6,886 TPP models) or 2.04 (The Phantom Pain).</summary>
		public float Version { get; internal set; }

		/// <summary>True when names are stored as text (version 2.03); false when only their hashes are (2.04).</summary>
		public bool HasStrings { get; internal set; }

		public List<FmdlBone> Bones { get; } = new List<FmdlBone>();
		public List<FmdlMeshGroup> MeshGroups { get; } = new List<FmdlMeshGroup>();
		public List<FmdlMesh> Meshes { get; } = new List<FmdlMesh>();
		public List<FmdlMaterialInstance> Materials { get; } = new List<FmdlMaterialInstance>();
		public List<FmdlTexture> Textures { get; } = new List<FmdlTexture>();
		public List<FmdlBoundingBox> BoundingBoxes { get; } = new List<FmdlBoundingBox>();

		/// <summary>Bone palettes: a mesh's vertex bone indices index its group, which lists model bone indices.</summary>
		public List<ushort[]> BoneGroups { get; } = new List<ushort[]>();

		/// <summary>How many levels of detail each mesh has in <see cref="FmdlMesh.Lods"/> (1 when the file says nothing).</summary>
		public int LodCount { get; internal set; } = 1;

		/// <summary>How many name lookups <see cref="FmdlNames"/> couldn't answer (always 0 for files with strings).</summary>
		public int UnnamedCount { get; internal set; }

		/// <summary>
		/// True when the game draws the mesh in a model's default state: it isn't a shadow-only proxy (the
		/// <see cref="FmdlMeshFlags.ShadowOnly"/> flag; shader "fox_3dndw_shadow" meshes all carry it) and neither its
		/// group nor any parent group is invisible (broken parts, alternative heads, lights' glow, "_IV" groups).
		/// </summary>
		public bool IsVisibleByDefault( FmdlMesh mesh ) => IsVisible( mesh, null );

		/// <summary>
		/// As <see cref="IsVisibleByDefault"/>, but invisible groups named in <paramref name="shown"/> (name hashes, low 48
		/// bits, as <see cref="FmdlNames.Hash"/> gives) count as visible: the ones the game shows when a part needs them,
		/// e.g. a receiver's sight rail ("MESH_RAIL_SHORT_IV") once a sight is mounted. Null shows none.
		/// </summary>
		public bool IsVisible( FmdlMesh mesh, ICollection<ulong> shown )
		{
			if ( mesh.Has( FmdlMeshFlags.ShadowOnly ) ) return false;
			int group = mesh.MeshGroup;
			for ( int depth = 0; group >= 0 && group < MeshGroups.Count && depth < 64; depth++ )
			{
				if ( MeshGroups[group].Invisible && ( shown == null || !shown.Contains( MeshGroups[group].NameHash & 0xffffffffffffUL ) ) ) return false;
				group = MeshGroups[group].Parent;
			}
			return true;
		}

		/// <summary>The model's overall box: the first bounding box, which every file has.</summary>
		public FmdlBoundingBox Bounds => BoundingBoxes.Count > 0 ? BoundingBoxes[0] : null;

		/// <summary>True when the data starts with "FMDL".</summary>
		public static bool IsFmdl( ReadOnlySpan<byte> data )
		{
			return data.Length >= 4 && data[0] == 'F' && data[1] == 'M' && data[2] == 'D' && data[3] == 'L';
		}

		/// <summary>
		/// Parses a model. <paramref name="names"/> names TPP's hashed names (bones, mesh groups, materials, texture and
		/// parameter roles); without it, or for hashes it doesn't know, names stay null and only the hashes are set.
		/// Throws <see cref="InvalidDataException"/> on anything malformed.
		/// </summary>
		public static FmdlFile Read( ReadOnlySpan<byte> data, FmdlNames names = null )
		{
			return new FmdlReader( data, names ).Read();
		}
	}

	/// <summary>One bone. Fox Engine stores bind positions only (no rotations): the skeleton's rest pose is unrotated.</summary>
	public sealed class FmdlBone
	{
		public string Name;
		public ulong NameHash;

		/// <summary>Index of the parent bone, or -1 for a root.</summary>
		public int Parent;

		/// <summary>Index into <see cref="FmdlFile.BoundingBoxes"/>: the box of the vertices this bone moves.</summary>
		public int BoundingBox;

		/// <summary>Raw flags; bit 0 means the bone has a bounding box.</summary>
		public ushort Flags;

		/// <summary>
		/// Offset as stored (w is 1). Usually WorldPosition minus the parent's; not for some rigs (e.g. TPP's "_AVAT_" face
		/// bones, 3,824 of 29,778 TPP bones), so build skeletons from <see cref="WorldPosition"/>.
		/// </summary>
		public Vector4 LocalPosition;

		/// <summary>Position in model space, as stored (w is 1).</summary>
		public Vector4 WorldPosition;
	}

	/// <summary>
	/// A named group of meshes, e.g. "MESH_body" or "MESH_LOD1". Groups form a tree; the game hides invisible ones by
	/// default (they are switched on by code or by a form variation).
	/// </summary>
	public sealed class FmdlMeshGroup
	{
		public string Name;
		public ulong NameHash;

		/// <summary>Index of the parent group, or -1.</summary>
		public int Parent;

		/// <summary>Raw flags: bit 0 invisible, bit 1 "fragment" (breakable piece).</summary>
		public ushort Flags;

		public bool Invisible => (Flags & 1) != 0;

		/// <summary>Index into <see cref="FmdlFile.BoundingBoxes"/> of the group's first run of meshes, or -1 when it holds none.</summary>
		public int BoundingBox = -1;

		/// <summary>
		/// Indices into <see cref="FmdlFile.Meshes"/> of the meshes in this group (empty for a pure parent). A group can be
		/// listed by several "definitions", each a run of meshes with its own bounding box.
		/// </summary>
		public List<int> Meshes { get; } = new List<int>();
	}

	/// <summary>Render flags of a mesh (the "packet" flags the game's passes filter on).</summary>
	[Flags]
	public enum FmdlMeshFlags : uint
	{
		None = 0,

		/// <summary>Alpha blended (the low 4 bits then say how: 0 alpha, 1 additive).</summary>
		Blend = 1 << 4,

		/// <summary>Drawn without back-face culling.</summary>
		TwoSided = 1 << 5,

		/// <summary>Doesn't write depth (also how decals are flagged).</summary>
		NoDepthWrite = 1 << 6,

		/// <summary>Alpha tested (drawn in the masked pass).</summary>
		AlphaTest = 1 << 7,

		/// <summary>Casts no shadow.</summary>
		NoShadow = 1 << 8,

		/// <summary>Only drawn into shadow maps: a shadow proxy, never seen.</summary>
		ShadowOnly = 1 << 9,

		/// <summary>Drawn only in the forward (transparent) pass.</summary>
		Forward = 1 << 10,

		/// <summary>Not lit.</summary>
		Unlit = 1 << 13,

		/// <summary>Alpha test without dithering.</summary>
		HardCutout = 1 << 14,
	}

	/// <summary>A range of the model's index buffer holding one level of detail of a mesh.</summary>
	public struct FmdlIndexSpan
	{
		/// <summary>First index (not byte) in <see cref="FmdlMesh.Indices"/>' source buffer, as stored.</summary>
		public int Start;

		/// <summary>Number of indices (three per triangle).</summary>
		public int Count;
	}

	/// <summary>
	/// One mesh: one material over one vertex list. Vertex attributes are decoded to floats; an attribute the mesh
	/// doesn't have is null. Indices are triangle lists into this mesh's own vertices.
	/// </summary>
	public sealed class FmdlMesh
	{
		public int Index;

		/// <summary>Index into <see cref="FmdlFile.MeshGroups"/>, or -1 when no group lists the mesh.</summary>
		public int MeshGroup = -1;

		/// <summary>Index into <see cref="FmdlFile.Materials"/>.</summary>
		public int Material;

		/// <summary>Index into <see cref="FmdlFile.BoneGroups"/>, or -1.</summary>
		public int BoneGroup = -1;

		/// <summary>Raw render flags; see <see cref="FmdlMeshFlags"/>. The low 4 bits are the blend mode.</summary>
		public uint Flags;

		public bool Has( FmdlMeshFlags flag ) => (Flags & (uint)flag) != 0;

		/// <summary>0 alpha blend, 1 additive (only meaningful with <see cref="FmdlMeshFlags.Blend"/>).</summary>
		public int BlendMode => (int)(Flags & 0xF);

		/// <summary>
		/// 0, or 1..7: the game stops drawing this mesh once the model is small on screen (7 = earliest). Small detail
		/// meshes carry it; they are not separate levels of detail.
		/// </summary>
		public int RejectSizeLevel => (int)((Flags >> 16) & 0xF);

		/// <summary>Draw order among decals (higher on top).</summary>
		public int Priority => (int)((Flags >> 20) & 0x7F);

		public int VertexCount;

		/// <summary>Model-space positions (metres, Y up).</summary>
		public Vector3[] Positions;

		/// <summary>Unit normals; null if the mesh has none.</summary>
		public Vector3[] Normals;

		/// <summary>Tangents, w as stored (the bitangent sign); null if the mesh has none.</summary>
		public Vector4[] Tangents;

		/// <summary>Vertex colours, 0..1 RGBA; null if none.</summary>
		public Vector4[] Colors;

		/// <summary>Texture coordinate sets 0..3 (null entries for missing sets). V as stored: 0 is the top of the image.</summary>
		public Vector2[][] Uvs = new Vector2[4][];

		/// <summary>Four model bone indices per vertex (already mapped through the bone group); null when not skinned.</summary>
		public ushort[] BoneIndices;

		/// <summary>Four weights per vertex, 0..1, matching <see cref="BoneIndices"/>; null when not skinned.</summary>
		public float[] BoneWeights;

		/// <summary>The second set of four bone indices/weights (8-weight skinning); null when absent.</summary>
		public ushort[] BoneIndices2;
		public float[] BoneWeights2;

		/// <summary>The highest level of detail's triangle list (three indices per triangle, clockwise front faces).</summary>
		public int[] Indices;

		/// <summary>
		/// Every level of detail as a span of the model's index buffer, highest detail first. Lods[0] is the span
		/// <see cref="Indices"/> was read from.
		/// </summary>
		public FmdlIndexSpan[] Lods;

		/// <summary>Triangle lists of the lower levels of detail, matching <see cref="Lods"/> (LodIndices[0] == Indices).</summary>
		public int[][] LodIndices;

		/// <summary>Number of vertex streams and their element layout, e.g. "0:pos/f3 1:nrm/h4,tan/h4,uv0/h2", for diagnostics.</summary>
		public string Layout;
	}

	/// <summary>A texture slot of a material: which role (e.g. "Base_Tex_SRGB") uses which of the model's textures.</summary>
	public sealed class FmdlMaterialTexture
	{
		public string Role;
		public ulong RoleHash;

		/// <summary>Index into <see cref="FmdlFile.Textures"/>.</summary>
		public int Texture;
	}

	/// <summary>A vector parameter of a material, e.g. "URepeat_UV" = (1, 0, 0, 0).</summary>
	public sealed class FmdlMaterialParameter
	{
		public string Role;
		public ulong RoleHash;
		public Vector4 Value;
	}

	/// <summary>
	/// A material instance: a named use of a shader ("fox_3ddf_basic") and technique ("fox3DDF_Blin_LNM") with
	/// its textures and vector parameters.
	/// </summary>
	public sealed class FmdlMaterialInstance
	{
		public string Name;
		public ulong NameHash;

		/// <summary>The material/shader name, e.g. "fox_3ddf_basic".</summary>
		public string Shader;
		public ulong ShaderHash;

		/// <summary>The shader technique, e.g. "fox3DDF_Blin_LNM".</summary>
		public string Technique;
		public ulong TechniqueHash;

		public List<FmdlMaterialTexture> Textures { get; } = new List<FmdlMaterialTexture>();
		public List<FmdlMaterialParameter> Parameters { get; } = new List<FmdlMaterialParameter>();

		/// <summary>The slot with the given role name ("Base_Tex_SRGB"), or null.</summary>
		public FmdlMaterialTexture FindTexture( string role )
		{
			ulong hash = FmdlNames.Hash( role );
			foreach ( var texture in Textures )
				if ( texture.RoleHash == hash ) return texture;
			return null;
		}

		/// <summary>The parameter with the given role name ("URepeat_UV"), or null.</summary>
		public FmdlMaterialParameter FindParameter( string role )
		{
			ulong hash = FmdlNames.Hash( role );
			foreach ( var parameter in Parameters )
				if ( parameter.RoleHash == hash ) return parameter;
			return null;
		}
	}

	/// <summary>
	/// A texture the model uses. TPP stores the .ftex path's QAR hash (<see cref="PathHash"/>) and the StrCode64 of the
	/// file name without extension; GZ stores a folder ("/Assets/gz/.../") and a source file name ("foo.tga" or
	/// "foo.psd"), and the game loads the .ftex of the same name. <see cref="FmdlTextureResolver"/> finds the file.
	/// </summary>
	public sealed class FmdlTexture
	{
		/// <summary>TPP: the QAR hash of the .ftex path, i.e. Hashing.HashFileNameWithExtension("/Assets/.../name.ftex"). 0 in GZ.</summary>
		public ulong PathHash;

		/// <summary>GZ: the folder, e.g. "/Assets/gz/chara/.../". Null in TPP.</summary>
		public string Folder;

		/// <summary>GZ: the stored file name with its source extension, e.g. "foo_bsm.tga". TPP: the name without extension when known.</summary>
		public string FileName;

		/// <summary>StrCode64 of the file name without extension.</summary>
		public ulong NameHash;

		/// <summary>The .ftex path when it can be told without an index (always in GZ; in TPP only once resolved).</summary>
		public string FtexPath;
	}

	/// <summary>An axis-aligned box in model space, as stored.</summary>
	public sealed class FmdlBoundingBox
	{
		public Vector3 Min;
		public Vector3 Max;
	}

	/// <summary>Reads one .fmdl. Not thread-safe itself; each Read makes its own. Vertex decoding is in FmdlVertices.cs.</summary>
	ref partial struct FmdlReader
	{
		// Feature types (fixed-size record tables)
		const int FeatureBones = 0, FeatureMeshGroups = 1, FeatureMeshGroupDefs = 2, FeatureMeshes = 3, FeatureMaterials = 4,
			FeatureBoneGroups = 5, FeatureTextures = 6, FeatureMaterialParams = 7, FeatureShaders = 8, FeatureLayouts = 9,
			FeatureVertexBuffers = 10, FeatureVertexElements = 11, FeatureStrings = 12, FeatureBoundingBoxes = 13,
			FeatureFileBuffers = 14, FeatureLodInfo = 16, FeatureIndexSpans = 17, FeaturePathHashes = 21, FeatureNameHashes = 22;

		// Buffer types (raw data)
		const int BufferVectors = 0, BufferMesh = 2, BufferStrings = 3;

		readonly ReadOnlySpan<byte> data;
		readonly FmdlNames names;
		readonly FmdlFile model;

		// Per feature type: entry count and absolute offset (-1 offset when absent)
		readonly int[] featureCount;
		readonly int[] featureOffset;
		readonly int[] bufferOffset;
		readonly int[] bufferSize;

		string[] strings;
		ulong[] nameHashes;
		ulong[] pathHashes;
		int unnamed;

		public FmdlReader( ReadOnlySpan<byte> data, FmdlNames names )
		{
			this.data = data;
			this.names = names;
			model = new FmdlFile();
			featureCount = new int[32];
			featureOffset = new int[32];
			bufferOffset = new int[8];
			bufferSize = new int[8];
			strings = null;
			nameHashes = null;
			pathHashes = null;
			unnamed = 0;
		}

		public FmdlFile Read()
		{
			ReadHeader();
			ReadNames();
			ReadBoundingBoxes();
			ReadBones();
			ReadMeshGroups();
			ReadTextures();
			ReadMaterials();
			ReadBoneGroups();
			ReadMeshes();
			model.UnnamedCount = unnamed;
			return model;
		}

		// Header (0x40 bytes): "FMDL", version (float), offset of the tables, two 64-bit masks of which feature and buffer
		// types are present, the two table sizes, and where the feature data and buffer data start and how long they are.
		void ReadHeader()
		{
			if ( data.Length < 0x40 || !FmdlFile.IsFmdl( data ) ) throw new InvalidDataException( "Not an fmdl" );
			model.Version = BinaryPrimitives.ReadSingleLittleEndian( data.Slice( 4 ) );
			int tables = I32( 8 );
			int featureTypes = I32( 0x20 );
			int bufferTypes = I32( 0x24 );
			int featuresStart = I32( 0x28 );
			int buffersStart = I32( 0x30 );

			for ( int i = 0; i < featureOffset.Length; i++ ) featureOffset[i] = -1;
			for ( int i = 0; i < bufferOffset.Length; i++ ) bufferOffset[i] = -1;

			// Feature table entry (8 bytes): type byte, count overflow byte (count = overflow * 65536 + low count), low
			// count (u16), offset from the start of the feature data.
			for ( int i = 0; i < featureTypes; i++ )
			{
				int at = tables + i * 8;
				int type = U8( at );
				if ( type >= featureCount.Length ) continue;
				featureCount[type] = U8( at + 1 ) * 0x10000 + U16( at + 2 );
				featureOffset[type] = Check( featuresStart + I32( at + 4 ), 0 );
			}

			// Buffer table entry (12 bytes): type, offset from the start of the buffer data, size.
			for ( int i = 0; i < bufferTypes; i++ )
			{
				int at = tables + featureTypes * 8 + i * 12;
				int type = I32( at );
				if ( type < 0 || type >= bufferOffset.Length ) continue;
				bufferOffset[type] = buffersStart + I32( at + 4 );
				bufferSize[type] = I32( at + 8 );
				Check( bufferOffset[type], bufferSize[type] );
			}
		}

		// GZ keeps names as strings (string headers point into the string buffer); TPP as StrCode64 and PathCode64 tables.
		void ReadNames()
		{
			int count = featureCount[FeatureStrings];
			if ( featureOffset[FeatureStrings] >= 0 && bufferOffset[BufferStrings] >= 0 )
			{
				model.HasStrings = true;
				strings = new string[count];
				int table = Table( FeatureStrings, 8 );
				for ( int i = 0; i < count; i++ )
				{
					// String header: buffer type (3), length, offset into the string buffer.
					int length = U16( table + i * 8 + 2 );
					int offset = bufferOffset[BufferStrings] + I32( table + i * 8 + 4 );
					strings[i] = Encoding.Latin1.GetString( data.Slice( Check( offset, length ), length ) );
				}
			}

			if ( featureOffset[FeatureNameHashes] >= 0 )
			{
				int table = Table( FeatureNameHashes, 8 );
				nameHashes = new ulong[featureCount[FeatureNameHashes]];
				for ( int i = 0; i < nameHashes.Length; i++ ) nameHashes[i] = U64( table + i * 8 );
			}

			if ( featureOffset[FeaturePathHashes] >= 0 )
			{
				int table = Table( FeaturePathHashes, 8 );
				pathHashes = new ulong[featureCount[FeaturePathHashes]];
				for ( int i = 0; i < pathHashes.Length; i++ ) pathHashes[i] = U64( table + i * 8 );
			}
		}

		// A name index: into the strings (GZ) or the StrCode64 table (TPP).
		void Name( int index, out string name, out ulong hash )
		{
			if ( strings != null )
			{
				if ( (uint)index >= (uint)strings.Length ) throw new InvalidDataException( "Name index " + index + " out of range" );
				name = strings[index];
				hash = FmdlNames.Hash( name );
				return;
			}

			if ( nameHashes == null || (uint)index >= (uint)nameHashes.Length ) throw new InvalidDataException( "Name index " + index + " out of range" );
			hash = nameHashes[index];
			name = null;
			if ( names == null || !names.TryGet( hash, out name ) ) unnamed++;
		}

		void ReadBoundingBoxes()
		{
			// 32 bytes: max (x, y, z, w), min (x, y, z, w)
			int table = Table( FeatureBoundingBoxes, 32 );
			for ( int i = 0; i < featureCount[FeatureBoundingBoxes]; i++ )
			{
				int at = table + i * 32;
				model.BoundingBoxes.Add( new FmdlBoundingBox { Max = V3( at ), Min = V3( at + 16 ) } );
			}
		}

		void ReadBones()
		{
			// 48 bytes: name, parent (-1 = root), bounding box, flags, 8 bytes padding, local position, world position.
			int table = Table( FeatureBones, 48 );
			for ( int i = 0; i < featureCount[FeatureBones]; i++ )
			{
				int at = table + i * 48;
				var bone = new FmdlBone
				{
					Parent = (short)U16( at + 2 ),
					BoundingBox = U16( at + 4 ),
					Flags = (ushort)U16( at + 6 ),
					LocalPosition = V4( at + 16 ),
					WorldPosition = V4( at + 32 ),
				};
				Name( U16( at ), out bone.Name, out bone.NameHash );
				if ( bone.Parent >= featureCount[FeatureBones] ) throw new InvalidDataException( "Bone parent out of range" );
				model.Bones.Add( bone );
			}
		}

		void ReadMeshGroups()
		{
			// Header, 8 bytes: name, flags, parent (-1 = none), -1.
			int table = Table( FeatureMeshGroups, 8 );
			for ( int i = 0; i < featureCount[FeatureMeshGroups]; i++ )
			{
				int at = table + i * 8;
				var group = new FmdlMeshGroup { Flags = (ushort)U16( at + 2 ), Parent = (short)U16( at + 4 ) };
				Name( U16( at ), out group.Name, out group.NameHash );
				model.MeshGroups.Add( group );
			}

			// Definition, 32 bytes: 0, group index, mesh count, first mesh, bounding box, padding, first index span, padding.
			// One group may have several definitions (runs of meshes); the meshes are assigned in ReadMeshes.
			table = Table( FeatureMeshGroupDefs, 32 );
			for ( int i = 0; i < featureCount[FeatureMeshGroupDefs]; i++ )
			{
				int at = table + i * 32;
				int index = U16( at + 4 );
				if ( index >= model.MeshGroups.Count ) throw new InvalidDataException( "Mesh group definition out of range" );
				var group = model.MeshGroups[index];
				int count = U16( at + 6 ), first = U16( at + 8 );
				if ( group.BoundingBox < 0 ) group.BoundingBox = U16( at + 10 );
				for ( int m = first; m < first + count; m++ ) group.Meshes.Add( m );
			}
		}

		void ReadTextures()
		{
			// 4 bytes: name index, path index. TPP: StrCode64 of the name, PathCode64 of the .ftex path. GZ: "name.tga" and
			// "/Assets/.../" as strings.
			int table = Table( FeatureTextures, 4 );
			for ( int i = 0; i < featureCount[FeatureTextures]; i++ )
			{
				int at = table + i * 4;
				int nameIndex = U16( at ), pathIndex = U16( at + 2 );
				var texture = new FmdlTexture();
				if ( strings != null )
				{
					if ( nameIndex >= strings.Length || pathIndex >= strings.Length ) throw new InvalidDataException( "Texture string out of range" );
					texture.FileName = strings[nameIndex];
					texture.Folder = strings[pathIndex];
					texture.NameHash = FmdlNames.Hash( Hashing.StripExtension( texture.FileName ) );
					texture.FtexPath = FmdlTextureResolver.GzFtexPath( texture.Folder, texture.FileName );
				}
				else
				{
					if ( pathHashes == null || pathIndex >= pathHashes.Length ) throw new InvalidDataException( "Texture path index out of range" );
					texture.PathHash = pathHashes[pathIndex];
					Name( nameIndex, out texture.FileName, out texture.NameHash );
				}
				model.Textures.Add( texture );
			}
		}

		void ReadMaterials()
		{
			// Shader/technique pairs, 4 bytes each: name of the material/shader, name of the technique.
			int shaderTable = Table( FeatureShaders, 4 );
			int shaders = featureCount[FeatureShaders];

			// Vector parameters live in the vector buffer, 16 bytes each.
			int vectors = bufferOffset[BufferVectors];
			int vectorCount = vectors < 0 ? 0 : bufferSize[BufferVectors] / 16;

			int paramTable = Table( FeatureMaterialParams, 4 );
			int paramCount = featureCount[FeatureMaterialParams];

			// Material instance, 16 bytes: name, 0, shader index, texture count, parameter count, first texture parameter,
			// first vector parameter, 0. Both parameter kinds are runs of the parameter table (role name, reference): a
			// texture parameter references a texture, a vector parameter a vector.
			int table = Table( FeatureMaterials, 16 );
			for ( int i = 0; i < featureCount[FeatureMaterials]; i++ )
			{
				int at = table + i * 16;
				var material = new FmdlMaterialInstance();
				Name( U16( at ), out material.Name, out material.NameHash );

				int shader = U16( at + 4 );
				if ( shader >= shaders ) throw new InvalidDataException( "Material shader index out of range" );
				Name( U16( shaderTable + shader * 4 ), out material.Shader, out material.ShaderHash );
				Name( U16( shaderTable + shader * 4 + 2 ), out material.Technique, out material.TechniqueHash );

				int textureCount = U8( at + 6 ), vectorParams = U8( at + 7 );
				int firstTexture = U16( at + 8 ), firstVector = U16( at + 10 );
				if ( firstTexture + textureCount > paramCount || firstVector + vectorParams > paramCount )
					throw new InvalidDataException( "Material parameters out of range" );

				for ( int j = 0; j < textureCount; j++ )
				{
					int p = paramTable + (firstTexture + j) * 4;
					var slot = new FmdlMaterialTexture { Texture = U16( p + 2 ) };
					if ( slot.Texture >= featureCount[FeatureTextures] ) throw new InvalidDataException( "Material texture out of range" );
					Name( U16( p ), out slot.Role, out slot.RoleHash );
					material.Textures.Add( slot );
				}

				for ( int j = 0; j < vectorParams; j++ )
				{
					int p = paramTable + (firstVector + j) * 4;
					int vector = U16( p + 2 );
					if ( vector >= vectorCount ) throw new InvalidDataException( "Material vector out of range" );
					var parameter = new FmdlMaterialParameter { Value = V4( vectors + vector * 16 ) };
					Name( U16( p ), out parameter.Role, out parameter.RoleHash );
					material.Parameters.Add( parameter );
				}

				model.Materials.Add( material );
			}
		}

		void ReadBoneGroups()
		{
			// 0x44 bytes: most weights any vertex uses, bone count, then up to 32 model bone indices.
			int table = Table( FeatureBoneGroups, 0x44 );
			for ( int i = 0; i < featureCount[FeatureBoneGroups]; i++ )
			{
				int at = table + i * 0x44;
				int count = U16( at + 2 );
				if ( count > 32 ) throw new InvalidDataException( "Bone group with " + count + " bones" );
				var bones = new ushort[count];
				for ( int j = 0; j < count; j++ )
				{
					bones[j] = (ushort)U16( at + 4 + j * 2 );
					if ( bones[j] >= model.Bones.Count ) throw new InvalidDataException( "Bone group bone out of range" );
				}
				model.BoneGroups.Add( bones );
			}
		}

		void ReadMeshes()
		{
			// How many levels of detail (16 bytes: count (u16), 2 padding, three floats)
			if ( featureOffset[FeatureLodInfo] >= 0 && featureCount[FeatureLodInfo] > 0 )
				model.LodCount = Math.Max( 1, U16( Table( FeatureLodInfo, 16 ) ) );

			// The index buffer: the file mesh buffer of type 1 (16 bytes each: type (u16), 2, size, offset in the mesh
			// buffer, 0). Type 0 entries are vertex buffers.
			int fileBuffers = Table( FeatureFileBuffers, 16 );
			int fileBufferCount = featureCount[FeatureFileBuffers];
			int indexStart = -1, indexSize = 0;
			for ( int i = 0; i < fileBufferCount; i++ )
			{
				if ( U16( fileBuffers + i * 16 ) != 1 ) continue;
				indexSize = I32( fileBuffers + i * 16 + 4 );
				indexStart = MeshBuffer( I32( fileBuffers + i * 16 + 8 ), indexSize );
			}
			int indexCount = indexSize / 2;

			int spans = Table( FeatureIndexSpans, 8 );
			int spanCount = featureCount[FeatureIndexSpans];

			// Mesh, 48 bytes: flags, material instance, bone group, vertex layout, vertex count, vertex start, 0, highest
			// detail index span (first index, count), first index span of the LOD table, 20 bytes padding.
			int table = Table( FeatureMeshes, 48 );
			for ( int i = 0; i < featureCount[FeatureMeshes]; i++ )
			{
				int at = table + i * 48;
				var mesh = new FmdlMesh
				{
					Index = i,
					Flags = U32( at ),
					Material = U16( at + 4 ),
					BoneGroup = U16( at + 6 ),
					VertexCount = U16( at + 10 ),
				};
				if ( mesh.Material >= model.Materials.Count ) throw new InvalidDataException( "Mesh material out of range" );
				if ( mesh.BoneGroup >= model.BoneGroups.Count ) mesh.BoneGroup = -1;
				int layout = U16( at + 8 );
				var main = new FmdlIndexSpan { Start = I32( at + 16 ), Count = I32( at + 20 ) };
				int firstSpan = I32( at + 24 );

				DecodeVertices( mesh, layout );

				// Levels of detail: LodCount spans from the mesh's first span. Their starts are relative to the main span.
				mesh.Lods = new FmdlIndexSpan[model.LodCount];
				mesh.LodIndices = new int[model.LodCount][];
				for ( int lod = 0; lod < model.LodCount; lod++ )
				{
					var span = main;
					if ( lod > 0 || spanCount > 0 )
					{
						if ( spans < 0 || firstSpan + lod >= spanCount ) throw new InvalidDataException( "Mesh LOD span out of range" );
						span = new FmdlIndexSpan { Start = main.Start + I32( spans + (firstSpan + lod) * 8 ), Count = I32( spans + (firstSpan + lod) * 8 + 4 ) };
					}
					mesh.Lods[lod] = span;
					mesh.LodIndices[lod] = ReadIndices( indexStart, indexCount, span, mesh.VertexCount );
				}
				mesh.Indices = ReadIndices( indexStart, indexCount, main, mesh.VertexCount );
				model.Meshes.Add( mesh );
			}

			for ( int g = 0; g < model.MeshGroups.Count; g++ )
			{
				foreach ( int m in model.MeshGroups[g].Meshes )
				{
					if ( m >= model.Meshes.Count ) throw new InvalidDataException( "Mesh group meshes out of range" );
					model.Meshes[m].MeshGroup = g;
				}
			}
		}

		int[] ReadIndices( int start, int count, FmdlIndexSpan span, int vertexCount )
		{
			if ( span.Count == 0 ) return new int[0];
			if ( start < 0 || span.Start < 0 || span.Count < 0 || (long)span.Start + span.Count > count )
				throw new InvalidDataException( "Index span outside the index buffer" );
			var result = new int[span.Count];
			for ( int i = 0; i < span.Count; i++ )
			{
				int index = U16( start + (span.Start + i) * 2 );
				if ( index >= vertexCount ) throw new InvalidDataException( "Vertex index " + index + " past " + vertexCount + " vertices" );
				result[i] = index;
			}
			return result;
		}

		// --- Access for the vertex decoder ---

		/// <summary>Feature table start for a type, or -1 when absent; checks the table fits.</summary>
		internal int Table( int type, int recordSize )
		{
			int offset = featureOffset[type];
			if ( offset < 0 ) return -1;
			return Check( offset, featureCount[type] * recordSize );
		}

		internal int Count( int type ) => featureCount[type];

		/// <summary>Absolute offset of a range of the mesh (vertex/index) buffer.</summary>
		internal int MeshBuffer( int offset, int size )
		{
			if ( bufferOffset[BufferMesh] < 0 ) throw new InvalidDataException( "Fmdl has no mesh buffer" );
			if ( offset < 0 || size < 0 || (long)offset + size > bufferSize[BufferMesh] ) throw new InvalidDataException( "Mesh buffer range out of bounds" );
			return bufferOffset[BufferMesh] + offset;
		}

		internal int Check( int offset, int length )
		{
			if ( offset < 0 || length < 0 || (long)offset + length > data.Length ) throw new InvalidDataException( "Fmdl data out of bounds" );
			return offset;
		}

		internal int U8( int at ) => data[Check( at, 1 )];
		internal int U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( Check( at, 2 ) ) );
		internal int I32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.Slice( Check( at, 4 ) ) );
		internal uint U32( int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( Check( at, 4 ) ) );
		internal ulong U64( int at ) => BinaryPrimitives.ReadUInt64LittleEndian( data.Slice( Check( at, 8 ) ) );
		internal float F32( int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.Slice( Check( at, 4 ) ) );
		internal Vector3 V3( int at ) => new Vector3( F32( at ), F32( at + 4 ), F32( at + 8 ) );
		internal Vector4 V4( int at ) => new Vector4( F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 ) );
	}
}
