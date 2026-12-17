using System;
using System.Buffers.Binary;
using System.Numerics;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A plain MD5 (RFC 1321). Fox Engine uses it to name files inside fpk packs and as a checksum and key seed in QAR
	/// archives; never for anything security related. Kept local because s&amp;box may block the cryptography namespace.
	/// </summary>
	internal static class Md5
	{
		static readonly int[] Shifts =
		{
			7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22,
			5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20,
			4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23,
			6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21
		};

		static readonly uint[] Sines = BuildSines();

		static uint[] BuildSines()
		{
			var table = new uint[64];
			for ( int i = 0; i < 64; i++ )
				table[i] = (uint)(long)Math.Floor( Math.Abs( Math.Sin( i + 1 ) ) * 4294967296.0 );
			return table;
		}

		/// <summary>The 16-byte digest of the input.</summary>
		public static byte[] Hash( ReadOnlySpan<byte> input )
		{
			uint a0 = 0x67452301, b0 = 0xefcdab89, c0 = 0x98badcfe, d0 = 0x10325476;
			Span<uint> words = stackalloc uint[16];

			// Whole 64-byte blocks straight from the input, then the padded tail: 0x80, zeroes, the bit length.
			int whole = input.Length / 64 * 64;
			for ( int block = 0; block < whole; block += 64 )
				Transform( input.Slice( block, 64 ), words, ref a0, ref b0, ref c0, ref d0 );

			int tailLength = input.Length - whole;
			var tail = new byte[tailLength + 9 <= 64 ? 64 : 128];
			input.Slice( whole ).CopyTo( tail );
			tail[tailLength] = 0x80;
			BinaryPrimitives.WriteUInt64LittleEndian( tail.AsSpan( tail.Length - 8 ), (ulong)input.Length * 8 );
			for ( int block = 0; block < tail.Length; block += 64 )
				Transform( tail.AsSpan( block, 64 ), words, ref a0, ref b0, ref c0, ref d0 );

			var digest = new byte[16];
			BinaryPrimitives.WriteUInt32LittleEndian( digest, a0 );
			BinaryPrimitives.WriteUInt32LittleEndian( digest.AsSpan( 4 ), b0 );
			BinaryPrimitives.WriteUInt32LittleEndian( digest.AsSpan( 8 ), c0 );
			BinaryPrimitives.WriteUInt32LittleEndian( digest.AsSpan( 12 ), d0 );
			return digest;
		}

		static void Transform( ReadOnlySpan<byte> block, Span<uint> words, ref uint a0, ref uint b0, ref uint c0, ref uint d0 )
		{
			for ( int i = 0; i < 16; i++ )
				words[i] = BinaryPrimitives.ReadUInt32LittleEndian( block.Slice( i * 4 ) );

			uint a = a0, b = b0, c = c0, d = d0;
			for ( int i = 0; i < 64; i++ )
			{
				uint f;
				int g;
				switch ( i >> 4 )
				{
					case 0: f = (b & c) | (~b & d); g = i; break;
					case 1: f = (d & b) | (~d & c); g = (5 * i + 1) & 15; break;
					case 2: f = b ^ c ^ d; g = (3 * i + 5) & 15; break;
					default: f = c ^ (b | ~d); g = (7 * i) & 15; break;
				}

				f += a + Sines[i] + words[g];
				a = d;
				d = c;
				c = b;
				b += BitOperations.RotateLeft( f, Shifts[i] );
			}

			a0 += a;
			b0 += b;
			c0 += c;
			d0 += d;
		}
	}
}
