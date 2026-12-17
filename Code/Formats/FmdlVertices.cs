// Ported from BobDoleOwndU/FMDL-Studio-v2 (MIT): Assets/Fmdl Studio/Scripts/Classes/Fmdl.cs (ReadBuffer), generalised to
// the element types listed in kapuragu/FoxEngineTemplates (MIT) fmdl.bt instead of assuming one type per usage.
using System;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// What a vertex element holds (its "usage"). Positions sit alone in the first stream; everything else is
	/// interleaved in the second (and rarely a third).
	/// </summary>
	public enum FmdlVertexUsage
	{
		Position = 0,
		BoneWeight0 = 1,
		Normal = 2,
		Color = 3,
		BoneIndex0 = 7,
		Uv0 = 8,
		Uv1 = 9,
		Uv2 = 10,
		Uv3 = 11,
		BoneWeight1 = 12,
		BoneIndex1 = 13,
		Tangent = 14,
	}

	/// <summary>How a vertex element is stored.</summary>
	public enum FmdlVertexType
	{
		Float3 = 1,
		UShort4 = 4,
		Half4 = 6,
		Half2 = 7,
		UNorm8x4 = 8,
		UInt8x4 = 9,
	}

	ref partial struct FmdlReader
	{
		/// <summary>
		/// Decodes a mesh's vertices. Its layout (8 bytes: stream count, element count, ?, UV set count, first stream,
		/// first element) lists streams (8 bytes: file buffer index, element count, stride, bind slot, offset in that
		/// buffer) and elements (4 bytes: usage, type, offset in the vertex). Each stream takes the next run of
		/// elements.
		/// </summary>
		void DecodeVertices( FmdlMesh mesh, int layoutIndex )
		{
			int layouts = Table( FeatureLayouts, 8 );
			if ( layouts < 0 || layoutIndex >= Count( FeatureLayouts ) ) throw new InvalidDataException( "Mesh vertex layout out of range" );
			int layout = layouts + layoutIndex * 8;
			int streamCount = U8( layout ), elementCount = U8( layout + 1 );
			int firstStream = U16( layout + 4 ), firstElement = U16( layout + 6 );

			int streams = Table( FeatureVertexBuffers, 8 );
			int elements = Table( FeatureVertexElements, 4 );
			int fileBuffers = Table( FeatureFileBuffers, 16 );
			if ( streams < 0 || elements < 0 || fileBuffers < 0 ) throw new InvalidDataException( "Fmdl has no vertex layout tables" );
			if ( firstStream + streamCount > Count( FeatureVertexBuffers ) || firstElement + elementCount > Count( FeatureVertexElements ) )
				throw new InvalidDataException( "Vertex layout tables out of range" );

			int n = mesh.VertexCount;
			var layoutText = new StringBuilder();
			int element = firstElement;
			for ( int s = 0; s < streamCount; s++ )
			{
				int stream = streams + (firstStream + s) * 8;
				int fileBuffer = U8( stream );
				int streamElements = U8( stream + 1 );
				int stride = U8( stream + 2 );
				int offset = I32( stream + 4 );
				if ( fileBuffer >= Count( FeatureFileBuffers ) ) throw new InvalidDataException( "Vertex stream file buffer out of range" );
				if ( element + streamElements > firstElement + elementCount ) throw new InvalidDataException( "Vertex stream elements out of range" );

				int bufferSize = I32( fileBuffers + fileBuffer * 16 + 4 );
				int bufferStart = I32( fileBuffers + fileBuffer * 16 + 8 );
				if ( offset < 0 || (long)offset + (long)stride * n > bufferSize ) throw new InvalidDataException( "Vertex stream runs past its buffer" );
				int start = MeshBuffer( bufferStart + offset, stride * n );

				if ( s > 0 ) layoutText.Append( ' ' );
				layoutText.Append( s ).Append( ':' );
				for ( int e = 0; e < streamElements; e++, element++ )
				{
					int at = elements + element * 4;
					var usage = (FmdlVertexUsage)U8( at );
					var type = (FmdlVertexType)U8( at + 1 );
					int elementOffset = U16( at + 2 );
					if ( elementOffset + Size( type ) > stride ) throw new InvalidDataException( "Vertex element " + usage + " past the stride" );
					if ( e > 0 ) layoutText.Append( ',' );
					layoutText.Append( (int)usage ).Append( '/' ).Append( (int)type );
					DecodeElement( mesh, usage, type, start + elementOffset, stride );
				}
			}
			mesh.Layout = layoutText.ToString();

			if ( mesh.Positions == null ) throw new InvalidDataException( "Mesh has no positions" );
			MapBones( mesh, mesh.BoneIndices );
			MapBones( mesh, mesh.BoneIndices2 );
		}

		static int Size( FmdlVertexType type )
		{
			switch ( type )
			{
				case FmdlVertexType.Float3: return 12;
				case FmdlVertexType.UShort4: return 8;
				case FmdlVertexType.Half4: return 8;
				case FmdlVertexType.Half2: return 4;
				case FmdlVertexType.UNorm8x4: return 4;
				case FmdlVertexType.UInt8x4: return 4;
				default: throw new InvalidDataException( "Unknown vertex element type " + (int)type );
			}
		}

		void DecodeElement( FmdlMesh mesh, FmdlVertexUsage usage, FmdlVertexType type, int start, int stride )
		{
			int n = mesh.VertexCount;
			switch ( usage )
			{
				case FmdlVertexUsage.Position:
					mesh.Positions = new Vector3[n];
					for ( int i = 0; i < n; i++ ) { var v = Element( type, start + i * stride ); mesh.Positions[i] = new Vector3( v.X, v.Y, v.Z ); }
					break;
				case FmdlVertexUsage.Normal:
					mesh.Normals = new Vector3[n];
					for ( int i = 0; i < n; i++ ) { var v = Element( type, start + i * stride ); mesh.Normals[i] = new Vector3( v.X, v.Y, v.Z ); }
					break;
				case FmdlVertexUsage.Tangent:
					mesh.Tangents = new Vector4[n];
					for ( int i = 0; i < n; i++ ) mesh.Tangents[i] = Element( type, start + i * stride );
					break;
				case FmdlVertexUsage.Color:
					mesh.Colors = new Vector4[n];
					for ( int i = 0; i < n; i++ ) mesh.Colors[i] = Element( type, start + i * stride );
					break;
				case FmdlVertexUsage.Uv0:
				case FmdlVertexUsage.Uv1:
				case FmdlVertexUsage.Uv2:
				case FmdlVertexUsage.Uv3:
					var uv = new Vector2[n];
					for ( int i = 0; i < n; i++ ) { var v = Element( type, start + i * stride ); uv[i] = new Vector2( v.X, v.Y ); }
					mesh.Uvs[usage - FmdlVertexUsage.Uv0] = uv;
					break;
				case FmdlVertexUsage.BoneWeight0:
					mesh.BoneWeights = Weights( type, start, stride, n );
					break;
				case FmdlVertexUsage.BoneWeight1:
					mesh.BoneWeights2 = Weights( type, start, stride, n );
					break;
				case FmdlVertexUsage.BoneIndex0:
					mesh.BoneIndices = Indices( type, start, stride, n );
					break;
				case FmdlVertexUsage.BoneIndex1:
					mesh.BoneIndices2 = Indices( type, start, stride, n );
					break;
				default:
					throw new InvalidDataException( "Unknown vertex usage " + (int)usage );
			}
		}

		float[] Weights( FmdlVertexType type, int start, int stride, int n )
		{
			var result = new float[n * 4];
			for ( int i = 0; i < n; i++ )
			{
				var v = Element( type, start + i * stride );
				result[i * 4] = v.X; result[i * 4 + 1] = v.Y; result[i * 4 + 2] = v.Z; result[i * 4 + 3] = v.W;
			}
			return result;
		}

		ushort[] Indices( FmdlVertexType type, int start, int stride, int n )
		{
			var result = new ushort[n * 4];
			for ( int i = 0; i < n; i++ )
			{
				int at = start + i * stride;
				for ( int k = 0; k < 4; k++ )
					result[i * 4 + k] = (ushort)( type == FmdlVertexType.UShort4 ? U16( at + k * 2 )
						: type == FmdlVertexType.UInt8x4 || type == FmdlVertexType.UNorm8x4 ? U8( at + k )
						: throw new InvalidDataException( "Bone indices stored as type " + (int)type ) );
			}
			return result;
		}

		/// <summary>Turns bone-group-local indices into model bone indices (unused slots, weight 0, may point anywhere).</summary>
		void MapBones( FmdlMesh mesh, ushort[] indices )
		{
			if ( indices == null ) return;
			ushort[] palette = mesh.BoneGroup >= 0 ? model.BoneGroups[mesh.BoneGroup] : null;
			for ( int i = 0; i < indices.Length; i++ )
			{
				int local = indices[i];
				if ( palette != null && local < palette.Length ) indices[i] = palette[local];
				else if ( palette == null && local < model.Bones.Count ) indices[i] = (ushort)local;
				else indices[i] = 0;
			}
		}

		/// <summary>One element as up to four floats (unused components 0). UNorm8 becomes 0..1, UInt8/UShort raw values.</summary>
		Vector4 Element( FmdlVertexType type, int at )
		{
			switch ( type )
			{
				case FmdlVertexType.Float3:
					return new Vector4( F32( at ), F32( at + 4 ), F32( at + 8 ), 0 );
				case FmdlVertexType.Half4:
					return new Vector4( Half( U16( at ) ), Half( U16( at + 2 ) ), Half( U16( at + 4 ) ), Half( U16( at + 6 ) ) );
				case FmdlVertexType.Half2:
					return new Vector4( Half( U16( at ) ), Half( U16( at + 2 ) ), 0, 0 );
				case FmdlVertexType.UNorm8x4:
					return new Vector4( U8( at ) / 255f, U8( at + 1 ) / 255f, U8( at + 2 ) / 255f, U8( at + 3 ) / 255f );
				case FmdlVertexType.UInt8x4:
					return new Vector4( U8( at ), U8( at + 1 ), U8( at + 2 ), U8( at + 3 ) );
				case FmdlVertexType.UShort4:
					return new Vector4( U16( at ), U16( at + 2 ), U16( at + 4 ), U16( at + 6 ) );
				default:
					throw new InvalidDataException( "Unknown vertex element type " + (int)type );
			}
		}

		/// <summary>IEEE 754 half precision to float.</summary>
		static float Half( int bits )
		{
			int sign = (bits & 0x8000) << 16, exponent = (bits >> 10) & 0x1F, mantissa = bits & 0x3FF;
			if ( exponent == 0 )
			{
				// Zero or subnormal: mantissa * 2^-24
				float small = mantissa * (1f / 16777216f);
				return sign != 0 ? -small : small;
			}
			if ( exponent == 31 ) return BitConverter.Int32BitsToSingle( sign | 0x7F800000 | (mantissa << 13) );
			return BitConverter.Int32BitsToSingle( sign | ((exponent + 112) << 23) | (mantissa << 13) );
		}
	}
}
