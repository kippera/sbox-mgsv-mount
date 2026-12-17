using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>How a prop surface mixes with what is behind it, from the mesh's render flags.</summary>
	public enum PropBlend
	{
		/// <summary>Solid.</summary>
		Opaque = 0,

		/// <summary>Cut out where the colour texture's alpha is below one half (fences, foliage cards, decals).</summary>
		AlphaTest = 1,

		/// <summary>Alpha blended (glass, "3ddc" decals).</summary>
		Translucent = 2,

		/// <summary>Added on top (glows).</summary>
		Additive = 3,
	}

	/// <summary>
	/// How one mesh of a model is drawn: which of the model's material instances, its blend mode and the three textures a
	/// prop material uses. Fox Engine keeps blending, cut-out and two-sidedness on the mesh, not the material, so two meshes
	/// with one material can still draw differently.
	/// <para>
	/// Texture roles: "Base_Tex_SRGB" (or "Base_Tex_LIN" on water and some glass) is the colour, alpha the opacity;
	/// "NormalMap_Tex_NRM" the normal map (x in alpha, y in green, DirectX convention); "SpecularMap_Tex_LIN" the "_srm"
	/// map (red specular, green roughness, blue metalness). Detail ("SubNormal"), layer, dirt and material-parameter maps
	/// are left out for now; their UV repeat parameters only ever scale those secondary maps (checked on every material
	/// in both games), so the main maps use the mesh's first UV set as stored.
	/// </para>
	/// </summary>
	public sealed class PropSurface
	{
		/// <summary>Index into <see cref="FmdlFile.Materials"/>.</summary>
		public int Material;

		/// <summary>The material's Fox shader name, e.g. "fox_3ddf_basic" (null when the name isn't known).</summary>
		public string Shader;

		public PropBlend Blend;

		/// <summary>Drawn from both sides.</summary>
		public bool TwoSided;

		/// <summary>Not lit (the game's "constant" shaders).</summary>
		public bool Unlit;

		/// <summary>The textures, or null when the material has none in that role.</summary>
		public FmdlTexture Color, Normal, Specular;

		/// <summary>Takes part in collision: solid surfaces and cut-outs, but not two-sided cards (foliage) or anything see-through.</summary>
		public bool Solid => Blend == PropBlend.Opaque || ( Blend == PropBlend.AlphaTest && !TwoSided );

		/// <summary>Meshes with the same key draw the same way and are merged into one batch.</summary>
		public string Key => Material + "|" + (int)Blend + "|" + (TwoSided ? 1 : 0) + "|" + (Unlit ? 1 : 0);

		/// <summary>Reads how a mesh is drawn.</summary>
		public static PropSurface Of( FmdlFile model, FmdlMesh mesh )
		{
			var material = mesh.Material >= 0 && mesh.Material < model.Materials.Count ? model.Materials[mesh.Material] : null;
			var surface = new PropSurface
			{
				Material = mesh.Material,
				Shader = material?.Shader,
				TwoSided = mesh.Has( FmdlMeshFlags.TwoSided ),
				Unlit = mesh.Has( FmdlMeshFlags.Unlit ),
			};

			if ( mesh.Has( FmdlMeshFlags.Blend ) ) surface.Blend = mesh.BlendMode == 1 ? PropBlend.Additive : PropBlend.Translucent;
			else if ( mesh.Has( FmdlMeshFlags.AlphaTest ) || mesh.Has( FmdlMeshFlags.HardCutout ) ) surface.Blend = PropBlend.AlphaTest;

			if ( material != null )
			{
				surface.Color = TextureOf( model, material, "Base_Tex_SRGB" ) ?? TextureOf( model, material, "Base_Tex_LIN" );
				surface.Normal = TextureOf( model, material, "NormalMap_Tex_NRM" );
				surface.Specular = TextureOf( model, material, "SpecularMap_Tex_LIN" );
			}
			return surface;
		}

		static FmdlTexture TextureOf( FmdlFile model, FmdlMaterialInstance material, string role )
		{
			var slot = material.FindTexture( role );
			return slot != null && slot.Texture >= 0 && slot.Texture < model.Textures.Count ? model.Textures[slot.Texture] : null;
		}
	}

	/// <summary>The vertices and triangles drawn with one <see cref="PropSurface"/>, in s&amp;box space (inches, Z up, counter-clockwise).</summary>
	public sealed class PropBatch
	{
		public PropSurface Surface;
		public readonly List<Vector3> Positions = new List<Vector3>();
		public readonly List<Vector3> Normals = new List<Vector3>();

		/// <summary>Tangent along increasing U; w is +1 when normal × tangent points along increasing V, else -1.</summary>
		public readonly List<Vector4> Tangents = new List<Vector4>();
		public readonly List<Vector2> Uvs = new List<Vector2>();
		public readonly List<int> Indices = new List<int>();
	}

	/// <summary>A model ready to become an s&amp;box prop: its drawn batches and the solid surface collision is built from.</summary>
	public sealed class PropGeometry
	{
		public readonly List<PropBatch> Batches = new List<PropBatch>();

		/// <summary>Every solid triangle (see <see cref="PropSurface.Solid"/>) as positions and a triangle list.</summary>
		public readonly List<Vector3> SolidPoints = new List<Vector3>();
		public readonly List<int> SolidIndices = new List<int>();

		/// <summary>Box around everything drawn (zero when nothing is).</summary>
		public Vector3 Min, Max;

		/// <summary>Meshes drawn, and meshes left out because the game hides them by default (shadow proxies, "_IV" groups).</summary>
		public int DrawnMeshes, HiddenMeshes;

		public int TriangleCount
		{
			get
			{
				int count = 0;
				foreach ( var batch in Batches ) count += batch.Indices.Count / 3;
				return count;
			}
		}
	}

	/// <summary>
	/// Turns an .fmdl into <see cref="PropGeometry"/>: every mesh the game draws by default (<see cref="FmdlFile.IsVisibleByDefault"/>),
	/// at its highest level of detail, converted to s&amp;box space with <see cref="FmdlCoordinates"/>, grouped by how it is
	/// drawn. Tangents are rebuilt from the UVs so their handedness matches what the prop shader expects. Engine-neutral and
	/// thread-safe (no shared state).
	/// </summary>
	public static class PropBuilder
	{
		public static PropGeometry Build( FmdlFile model )
		{
			var geometry = new PropGeometry();
			var batches = new Dictionary<string, PropBatch>();
			bool any = false;
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );

			foreach ( var mesh in model.Meshes )
			{
				if ( !model.IsVisibleByDefault( mesh ) || mesh.Positions == null || mesh.Indices == null || mesh.Indices.Length < 3 )
				{
					geometry.HiddenMeshes++;
					continue;
				}

				var surface = PropSurface.Of( model, mesh );
				PropBatch batch;
				if ( !batches.TryGetValue( surface.Key, out batch ) )
				{
					batch = new PropBatch { Surface = surface };
					batches.Add( surface.Key, batch );
					geometry.Batches.Add( batch );
				}

				int first = batch.Positions.Count;
				int count = mesh.Positions.Length;
				var uvs = mesh.Uvs[0];
				for ( int i = 0; i < count; i++ )
				{
					var position = FmdlCoordinates.Position( mesh.Positions[i] );
					batch.Positions.Add( position );
					var normal = mesh.Normals != null && i < mesh.Normals.Length ? FmdlCoordinates.Direction( mesh.Normals[i] ) : Vector3.UnitZ;
					float length = normal.Length();
					batch.Normals.Add( length > 1e-6f ? normal / length : Vector3.UnitZ );
					batch.Uvs.Add( uvs != null && i < uvs.Length ? uvs[i] : Vector2.Zero );
					min = Vector3.Min( min, position );
					max = Vector3.Max( max, position );
				}
				any = true;

				// Fox Engine's front faces are clockwise; the axis swap keeps that, so each triangle is reversed
				var triangles = FmdlCoordinates.Triangles( mesh.Indices );
				int firstIndex = batch.Indices.Count;
				foreach ( int index in triangles )
				{
					if ( index < 0 || index >= count ) throw new System.IO.InvalidDataException( $"Mesh {mesh.Index} index {index} is outside its {count} vertices" );
					batch.Indices.Add( first + index );
				}
				AddTangents( batch, first, firstIndex );

				if ( surface.Solid )
				{
					int pointFirst = geometry.SolidPoints.Count;
					for ( int i = 0; i < count; i++ ) geometry.SolidPoints.Add( batch.Positions[first + i] );
					foreach ( int index in triangles ) geometry.SolidIndices.Add( pointFirst + index );
				}
				geometry.DrawnMeshes++;
			}

			geometry.Min = any ? min : Vector3.Zero;
			geometry.Max = any ? max : Vector3.Zero;
			return geometry;
		}

		/// <summary>
		/// Per-vertex tangents for the vertices from <paramref name="first"/> on, from each triangle's texture directions,
		/// with w saying whether increasing V runs along normal × tangent (+1) or against it (-1), so mirrored UVs keep
		/// their normal maps the right way up. The same rule as the Fallout 3 mount's, which the engine draws correctly.
		/// </summary>
		static void AddTangents( PropBatch batch, int first, int firstIndex )
		{
			int count = batch.Positions.Count - first;
			var tangents = new Vector3[count];
			var bitangents = new Vector3[count];
			for ( int i = firstIndex; i + 2 < batch.Indices.Count; i += 3 )
			{
				int a = batch.Indices[i] - first, b = batch.Indices[i + 1] - first, c = batch.Indices[i + 2] - first;
				var e1 = batch.Positions[first + b] - batch.Positions[first + a];
				var e2 = batch.Positions[first + c] - batch.Positions[first + a];
				var d1 = batch.Uvs[first + b] - batch.Uvs[first + a];
				var d2 = batch.Uvs[first + c] - batch.Uvs[first + a];
				float r = d1.X * d2.Y - d2.X * d1.Y;
				if ( MathF.Abs( r ) < 1e-12f ) continue;
				var t = ( e1 * d2.Y - e2 * d1.Y ) / r;
				var bt = ( e2 * d1.X - e1 * d2.X ) / r;
				tangents[a] += t; tangents[b] += t; tangents[c] += t;
				bitangents[a] += bt; bitangents[b] += bt; bitangents[c] += bt;
			}

			for ( int i = 0; i < count; i++ )
			{
				var n = batch.Normals[first + i];
				var t = tangents[i] - n * Vector3.Dot( n, tangents[i] );
				if ( t.LengthSquared() < 1e-12f ) t = Vector3.Cross( n, MathF.Abs( n.Z ) < 0.9f ? Vector3.UnitZ : Vector3.UnitX );
				t = Vector3.Normalize( t );
				float sign = Vector3.Dot( Vector3.Cross( n, t ), bitangents[i] ) < 0 ? -1f : 1f;
				batch.Tangents.Add( new Vector4( t, sign ) );
			}
		}
	}
}
