using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A Fox Engine .uif UI model (The Phantom Pain's HUD layouts: the crosshairs UI_rtcl_*, the scope reticles
	/// UI_wpscope_*, the lock-on marker): a tree of nodes, each with a size, scale, rotation, position and colour
	/// (colours multiply down the tree), whose sprite nodes draw triangles from a shared pool of corners, textured by
	/// texture path hashes. Layout units: one is 10 px on a 1280 x 720 screen, the origin at its centre, y up.
	/// <list type="bullet">
	/// <item>Header: "UIF ", version 0x202, then node, name and texture counts and eight offsets: the node table
	/// (absolute) and, from a base, the names (StrCode32 hashes: node names and material slot names), the texture
	/// hashes (QAR PathCode64 of the .ftex), the corner positions and UVs (vec4 each) and the index lists.</item>
	/// <item>Node table: (u16 id, u16 type, u32 record offset); type 0 root, 1 group, 2 sprite, 3 text.</item>
	/// <item>Node record: u16 parent, u16, u16 flags (0x100: the rotation is a quaternion, else Euler degrees X then Y
	/// then Z; a sprite's low nibble is its blend: 2 alpha, 4 additive), u16, then 16 floats: size (scales the node's own
	/// corners only), scale, rotation, position, RGBA.</item>
	/// <item>Sprite: corner and triangle counts, per-corner indices into the position and UV pools, the triangles,
	/// and a material: texture slots by name hash (Base_Texture, Mask_Texture: alpha times the mask's red) and 30
	/// parameters by name hash: two unnamed, then centre, shift, repeat and blend per slot (Base, Layer, Mask, Screen).
/// They aren't identity (209 sprites shift or repeat their base, 507 their mask): <see cref="Drawables"/> applies the
/// base's and the mask's when asked (the UI textures); the HUD's crosshairs and scopes are drawn without them.</item>
	/// </list>
	/// Decoded for this mount from the files themselves (2026-12-21); text nodes and the animations (.uia) aren't read.
	/// </summary>
	public sealed class UifFile
	{
		/// <summary>Pixels a layout unit is on a 720-line screen.</summary>
		public const float UnitPixelsAt720 = 10f;

		/// <summary>The texture hash every flat or masked sprite uses as its base: the engine's plain white.</summary>
		public const ulong WhiteTexture = 0x1568bebfc402a70eUL;

		/// <summary>StrCode32 of the material slot names.</summary>
		public const uint BaseSlot = 0x3bbf9889, MaskSlot = 0xbcae534b;

		public sealed class Node
		{
			public int Id, Type, Parent = -1, Order;
			public ushort Flags;
			public float[] Size = { 1, 1 }, Scale = { 1, 1 }, Rotation = { 0, 0, 0, 1 }, Position = new float[4], Colour = { 1, 1, 1, 1 };

			/// <summary>A sprite's corners (position and UV pool indices) and triangles (corner indices).</summary>
			public ushort[] Positions, Uvs, Triangles;

			/// <summary>A sprite's textures: (slot name hash, texture index).</summary>
			public readonly List<(uint Slot, int Texture)> Textures = new List<(uint, int)>();

			/// <summary>A sprite's material parameters by name hash (<see cref="BaseUv"/>, <see cref="MaskUv"/>), as stored.</summary>
			public readonly Dictionary<uint, float> Parameters = new Dictionary<uint, float>();

			float Parameter( uint hash, float fallback ) => Parameters.TryGetValue( hash, out var value ) && float.IsFinite( value ) ? value : fallback;

			/// <summary>The base texture's UV centre, shift and repeat (U then V): u' = (u - centre) * repeat + centre + shift.</summary>
			public (float CU, float CV, float SU, float SV, float RU, float RV) BaseUv =>
				(Parameter( 0xf38b8e7a, 0.5f ), Parameter( 0x7377e3cf, 0.5f ), Parameter( 0x3e2ef6c2, 0f ), Parameter( 0xa1b43647, 0f ), Parameter( 0x96b29f61, 1f ), Parameter( 0x540f4165, 1f ));

			/// <summary>The mask's UV centre, shift and repeat, as <see cref="BaseUv"/>.</summary>
			public (float CU, float CV, float SU, float SV, float RU, float RV) MaskUv =>
				(Parameter( 0x8e422b3f, 0.5f ), Parameter( 0x54c9dcea, 0.5f ), Parameter( 0xa707068b, 0f ), Parameter( 0x987bf357, 0f ), Parameter( 0x8d3c1ebc, 1f ), Parameter( 0x4ccc0901, 1f ));

			public int Blend => Flags & 0x0f;
		}

		/// <summary>One sprite ready to draw: its triangles in layout units (x right, y up), UVs (v down), colour and textures.</summary>
		public sealed class Drawable
		{
			public Node Node;

			/// <summary>The group it hangs from that is set off from the centre (a crosshair arm, which moves with the spread), or -1.</summary>
			public int Branch = -1;

			public float[] X, Y, U, V;

			/// <summary>The mask's own UVs (its material's shift and repeat applied), or null: the mask is sampled at <see cref="U"/>, <see cref="V"/>.</summary>
			public float[] MU, MV;

			/// <summary>Drawn with its material's UV shift and repeat: textures named "_clp" are sampled clamped, not wrapped.</summary>
			public bool MaterialUv;

			public ushort[] Triangles;
			public float R, G, B, A;
			public ulong BaseTexture = WhiteTexture, MaskTexture;
			public bool Additive;

			/// <summary>Drawn at alpha 0 until an animation fades it in.</summary>
			public bool Hidden;

			/// <summary>Depth (towards the viewer) and file order: drawn back to front.</summary>
			public float Depth;
		}

		public readonly List<Node> Nodes = new List<Node>();
		public uint[] Names = Array.Empty<uint>();
		public ulong[] TextureHashes = Array.Empty<ulong>();
		float[][] positions = Array.Empty<float[]>(), uvs = Array.Empty<float[]>();

		/// <summary>Reads a .uif. Throws <see cref="InvalidDataException"/> on damaged data.</summary>
		public static UifFile Read( byte[] data )
		{
			try { return Parse( data ); }
			catch ( Exception e ) when ( e is ArgumentOutOfRangeException or IndexOutOfRangeException )
			{
				throw new InvalidDataException( "truncated .uif", e );
			}
		}

		static UifFile Parse( byte[] b )
		{
			if ( b == null || b.Length < 48 || b[0] != (byte)'U' || b[1] != (byte)'I' || b[2] != (byte)'F' || b[3] != (byte)' ' )
				throw new InvalidDataException( "not a .uif" );
			ushort U16( int o ) => BinaryPrimitives.ReadUInt16LittleEndian( b.AsSpan( o ) );
			uint U32( int o ) => BinaryPrimitives.ReadUInt32LittleEndian( b.AsSpan( o ) );
			float F( int o ) => BinaryPrimitives.ReadSingleLittleEndian( b.AsSpan( o ) );

			var file = new UifFile();
			int nodes = U16( 10 ), names = U16( 12 ), textures = U16( 14 );
			int table = (int)U32( 16 ), namesAt = (int)U32( 20 ), texturesAt = (int)U32( 24 ), baseAt = (int)U32( 28 );
			int positionsAt = (int)U32( 32 ), uvsAt = (int)U32( 36 ), indicesAt = (int)U32( 40 );
			file.Names = new uint[names];
			for ( int i = 0; i < names; i++ ) file.Names[i] = U32( baseAt + namesAt + 4 * i );
			file.TextureHashes = new ulong[textures];
			for ( int i = 0; i < textures; i++ ) file.TextureHashes[i] = BinaryPrimitives.ReadUInt64LittleEndian( b.AsSpan( baseAt + texturesAt + 8 * i ) );
			float[] Vec4( int o ) => new[] { F( o ), F( o + 4 ), F( o + 8 ), F( o + 12 ) };
			int positionCount = Math.Max( 0, ( uvsAt - positionsAt ) / 16 ), uvCount = Math.Max( 0, ( indicesAt - uvsAt ) / 16 );
			file.positions = new float[positionCount][];
			for ( int i = 0; i < positionCount; i++ ) file.positions[i] = Vec4( baseAt + positionsAt + 16 * i );
			file.uvs = new float[uvCount][];
			for ( int i = 0; i < uvCount; i++ ) file.uvs[i] = Vec4( baseAt + uvsAt + 16 * i );

			ushort[] List( uint relative, int count )
			{
				if ( relative == 0xffffffff || count <= 0 ) return null;
				var list = new ushort[count];
				for ( int i = 0; i < count; i++ ) list[i] = U16( baseAt + (int)relative + 2 * i );
				return list;
			}

			for ( int i = 0; i < nodes; i++ )
			{
				int at = table + 8 * i;
				var node = new Node { Id = U16( at ), Type = U16( at + 2 ), Order = i };
				int off = (int)U32( at + 4 );
				if ( node.Type != 0 )
				{
					node.Parent = U16( off );
					node.Flags = U16( off + 4 );
					node.Size = new[] { F( off + 8 ), F( off + 12 ) };
					node.Scale = new[] { F( off + 16 ), F( off + 20 ) };
					node.Rotation = new[] { F( off + 24 ), F( off + 28 ), F( off + 32 ), F( off + 36 ) };
					node.Position = new[] { F( off + 40 ), F( off + 44 ), F( off + 48 ), F( off + 52 ) };
					node.Colour = new[] { F( off + 56 ), F( off + 60 ), F( off + 64 ), F( off + 68 ) };
				}
				if ( node.Type == 2 )
				{
					int o = off + 0x4c;
					int corners = U16( o ), triangles = U16( o + 2 );
					node.Positions = List( U32( o + 4 ), corners );
					node.Uvs = List( U32( o + 8 ), corners );
					node.Triangles = List( U32( o + 20 ), triangles * 3 );
					int m = off + 0x70;
					int binds = U16( m + 4 );
					int bindAt = (int)U32( m + 8 );
					for ( int k = 0; k < binds; k++ )
					{
						int slot = U16( bindAt + 4 * k ), texture = U16( bindAt + 4 * k + 2 );
						if ( slot < file.Names.Length ) node.Textures.Add( (file.Names[slot], texture) );
					}
					// Parameters: u16 0, u16 name index, f32 value each, at their own offset (not always after the binds)
					int parameters = U16( m + 6 );
					int parameterAt = (int)U32( m + 12 );
					for ( int k = 0; k < parameters && parameterAt > 0 && parameterAt + 8 * ( k + 1 ) <= b.Length; k++ )
					{
						int name = U16( parameterAt + 8 * k + 2 );
						if ( name < file.Names.Length ) node.Parameters[file.Names[name]] = F( parameterAt + 8 * k + 4 );
					}
				}
				file.Nodes.Add( node );
			}
			return file;
		}

		/// <summary>
		/// Every sprite as drawn at rest, back to front. <paramref name="reveal"/>: elements at alpha 0 (faded in by an
		/// animation, such as the lock-on marker) are given back their alpha.
		/// </summary>
		public List<Drawable> Drawables( bool reveal = false, bool materialUv = false )
		{
			var byId = new Dictionary<int, Node>();
			foreach ( var node in Nodes ) byId[node.Id] = node;
			var worlds = new Dictionary<int, (float[] M, float[] C, float[] Revealed, int Branch)>();
			var visiting = new HashSet<int>();

			(float[] M, float[] C, float[] Revealed, int Branch) World( Node node )
			{
				if ( worlds.TryGetValue( node.Id, out var known ) ) return known;
				(float[] M, float[] C, float[] Revealed, int Branch) result;
				// A parent chain that loops back (a few layouts) ends there
				if ( node.Type == 0 || !byId.TryGetValue( node.Parent, out var parent ) || parent == node || !visiting.Add( node.Id ) )
					result = (Identity(), new[] { 1f, 1f, 1f, 1f }, new[] { 1f, 1f, 1f, 1f }, -1);
				else
				{
					var p = World( parent );
					var colour = new float[4];
					var revealed = new float[4];
					for ( int i = 0; i < 4; i++ )
					{
						colour[i] = p.C[i] * node.Colour[i];
						revealed[i] = p.Revealed[i] * ( i == 3 && node.Colour[3] <= 0.001f ? 1f : node.Colour[i] );
					}
					// A crosshair's arms: the first group on the way down set off from the centre
					int branch = p.Branch >= 0 ? p.Branch
						: node.Type == 1 && ( MathF.Abs( node.Position[0] ) > 0.01f || MathF.Abs( node.Position[1] ) > 0.01f ) ? node.Id : -1;
					result = (Multiply( p.M, Local( node ) ), colour, revealed, branch);
					visiting.Remove( node.Id );
				}
				worlds[node.Id] = result;
				return result;
			}

			var list = new List<Drawable>();
			foreach ( var node in Nodes )
			{
				if ( node.Type != 2 || node.Positions == null || node.Triangles == null ) continue;
				var (m, c, revealedColour, branch) = World( node );
				bool hidden = c[3] <= 0.001f;
				if ( hidden && !reveal ) continue;
				var colour = hidden ? revealedColour : c;
				int n = node.Positions.Length;
				var d = new Drawable
				{
					Node = node,
					Branch = branch,
					X = new float[n], Y = new float[n], U = new float[n], V = new float[n],
					Triangles = node.Triangles,
					R = colour[0], G = colour[1], B = colour[2], A = colour[3],
					Additive = node.Blend is 4 or 5,
					Hidden = hidden,
					Depth = m[11],
				};
				for ( int k = 0; k < n; k++ )
				{
					var p = node.Positions[k] < positions.Length ? positions[node.Positions[k]] : new float[4];
					float lx = p[0] * node.Size[0], ly = p[1] * node.Size[1], lz = p[2];
					d.X[k] = m[0] * lx + m[1] * ly + m[2] * lz + m[3];
					d.Y[k] = m[4] * lx + m[5] * ly + m[6] * lz + m[7];
					if ( node.Uvs != null && node.Uvs[k] < uvs.Length ) { d.U[k] = uvs[node.Uvs[k]][0]; d.V[k] = uvs[node.Uvs[k]][1]; }
				}
				if ( materialUv )
				{
					// Each slot's UV shift and repeat about its centre, in the stored UV space (the whole texture, v down)
					var bu = node.BaseUv;
					var mu = node.MaskUv;
					d.MaterialUv = true;
					d.MU = new float[n];
					d.MV = new float[n];
					for ( int k = 0; k < n; k++ )
					{
						float u = d.U[k], v = d.V[k];
						d.U[k] = ( u - bu.CU ) * bu.RU + bu.CU + bu.SU;
						d.V[k] = ( v - bu.CV ) * bu.RV + bu.CV + bu.SV;
						d.MU[k] = ( u - mu.CU ) * mu.RU + mu.CU + mu.SU;
						d.MV[k] = ( v - mu.CV ) * mu.RV + mu.CV + mu.SV;
					}
				}
				foreach ( var (slot, texture) in node.Textures )
				{
					if ( texture >= TextureHashes.Length ) continue;
					if ( slot == BaseSlot ) d.BaseTexture = TextureHashes[texture];
					else if ( slot == MaskSlot ) d.MaskTexture = TextureHashes[texture];
				}
				list.Add( d );
			}
			list.Sort( ( a, b ) => a.Depth != b.Depth ? a.Depth.CompareTo( b.Depth ) : a.Node.Order.CompareTo( b.Node.Order ) );
			return list;
		}

		/// <summary>A node's position at rest (layout units), for a branch's offset from the centre.</summary>
		public (float X, float Y) PositionOf( int id )
		{
			foreach ( var node in Nodes ) if ( node.Id == id ) return (node.Position[0], node.Position[1]);
			return (0f, 0f);
		}

		static float[] Identity() => new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

		static float[] Multiply( float[] a, float[] b )
		{
			var r = new float[16];
			for ( int i = 0; i < 4; i++ )
				for ( int j = 0; j < 4; j++ )
				{
					float s = 0;
					for ( int k = 0; k < 4; k++ ) s += a[i * 4 + k] * b[k * 4 + j];
					r[i * 4 + j] = s;
				}
			return r;
		}

		/// <summary>Position x rotation x scale (scale x, y, 1), row-major for column vectors.</summary>
		static float[] Local( Node node )
		{
			var r = RotationOf( node );
			float sx = node.Scale[0], sy = node.Scale[1];
			var t = node.Position;
			return new[]
			{
				r[0] * sx, r[1] * sy, r[2], t[0],
				r[3] * sx, r[4] * sy, r[5], t[1],
				r[6] * sx, r[7] * sy, r[8], t[2],
				0, 0, 0, 1,
			};
		}

		static float[] RotationOf( Node node )
		{
			var q = node.Rotation;
			if ( ( node.Flags & 0x100 ) != 0 )
			{
				float x = q[0], y = q[1], z = q[2], w = q[3];
				float l = MathF.Sqrt( x * x + y * y + z * z + w * w );
				if ( l < 1e-6f ) l = 1f;
				x /= l; y /= l; z /= l; w /= l;
				return new[]
				{
					1 - 2 * ( y * y + z * z ), 2 * ( x * y - z * w ), 2 * ( x * z + y * w ),
					2 * ( x * y + z * w ), 1 - 2 * ( x * x + z * z ), 2 * ( y * z - x * w ),
					2 * ( x * z - y * w ), 2 * ( y * z + x * w ), 1 - 2 * ( x * x + y * y ),
				};
			}
			float ax = q[0] * MathF.PI / 180f, ay = q[1] * MathF.PI / 180f, az = q[2] * MathF.PI / 180f;
			float cx = MathF.Cos( ax ), sx = MathF.Sin( ax ), cy = MathF.Cos( ay ), sy = MathF.Sin( ay ), cz = MathF.Cos( az ), sz = MathF.Sin( az );
			// Rz * Ry * Rx
			return new[]
			{
				cz * cy, cz * sy * sx - sz * cx, cz * sy * cx + sz * sx,
				sz * cy, sz * sy * sx + cz * cx, sz * sy * cx - cz * sx,
				-sy, cy * sx, cy * cx,
			};
		}
	}
}
