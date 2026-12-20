// Ported from Atvaark/GzsTool (MIT): GzsTool.Core/Qar/QarFile.cs (DecryptSectionList), GzsTool.Core/Crypto/Decrypt1Stream.cs,
// GzsTool.Core/Crypto/Decrypt2Stream.cs and GzsTool.Core/Crypto/Cryptography.cs. Rewritten to work on whole buffers.

using System;
using System.Buffers.Binary;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The XOR scrambling used by QAR archives. None of it is real cryptography:
	/// <list type="bullet">
	/// <item>The header and entry table words are XORed with four fixed masks.</item>
	/// <item>Every file's bytes are XORed with a fixed eight-word table, picked per 8-byte block from the file's hash and
	/// the block's position ("layer 1").</item>
	/// <item>Some files (lua scripts, for example) carry a second layer: a small header with a key, then the data XORed
	/// with a running linear-congruential keystream ("layer 2").</item>
	/// </list>
	/// </summary>
	internal static class QarCrypto
	{
		/// <summary>The masks the header, entry table and entry headers are XORed with.</summary>
		public const uint Mask1 = 0x41441043;
		public const uint Mask2 = 0x11C22050;
		public const uint Mask3 = 0xD05608C3;
		public const uint Mask4 = 0x532C7319;

		/// <summary>First word of a layer 2 header with 8 bytes (magic, key).</summary>
		public const uint Layer2Magic1 = 0xA0F8EFE6;

		/// <summary>First word of a layer 2 header with 16 bytes (magic, key, size, size).</summary>
		public const uint Layer2Magic2 = 0xE3F8EFE6;

		static readonly uint[] TableMasks = { Mask1, Mask2, Mask3, Mask4 };

		static readonly uint[] Layer1Table =
		{
			0xBB8ADEDB, 0x65229958, 0x08453206, 0x88121302, 0x4C344955, 0x2C02F10C, 0x4887F823, 0xF3818583
		};

		/// <summary>Header size of a layer 2 magic, or 0 when the word isn't one.</summary>
		public static int Layer2HeaderSize( uint magic )
		{
			if ( magic == Layer2Magic1 )
				return 8;
			if ( magic == Layer2Magic2 )
				return 16;
			return 0;
		}

		/// <summary>
		/// Decodes the entry table: one 64-bit word per file. Each 32-bit half is XORed with one of the four masks, chosen
		/// by the word's index and byte offset. Version 2 archives also chain a running XOR through the table.
		/// </summary>
		public static ulong[] DecryptTable( byte[] data, int count, uint version )
		{
			var result = new ulong[count];
			uint chain = 0xA2C18EC3;
			for ( int i = 0; i < count; i++ )
			{
				int offset1 = i * 8;
				int offset2 = offset1 + 4;
				uint raw1 = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( offset1 ) );
				uint raw2 = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( offset2 ) );

				if ( version != 2 )
				{
					uint low = raw1 ^ TableMasks[(i + offset1 / 5) % 4];
					uint high = raw2 ^ TableMasks[(i + offset2 / 5) % 4];
					result[i] = (ulong)high << 32 | low;
				}
				else
				{
					uint low = raw1 ^ TableMasks[(chain + (uint)(offset1 / 5)) % 4];
					uint high = raw2 ^ TableMasks[(chain + (uint)(offset2 / 5)) % 4];
					result[i] = (ulong)high << 32 | low;

					int rotation = (int)(high / 256) % 19;
					chain ^= (low >> rotation) | (low << (32 - rotation));
				}
			}
			return result;
		}

		/// <summary>
		/// Removes layer 1 in place from <paramref name="count"/> bytes of a file's data starting at
		/// <paramref name="offset"/> in <paramref name="buffer"/>; the bytes must start at the beginning of the file's data.
		/// <paramref name="hashLow"/> is the low half of the entry's hash and <paramref name="dataHash"/> its stored MD5.
		/// </summary>
		public static void DecryptLayer1( byte[] buffer, int offset, int count, uint version, uint hashLow, byte[] dataHash )
		{
			// Version 2 also XORs with one half of the stored MD5, picked by the hash's lowest bit.
			ulong seed = version == 2 ? BinaryPrimitives.ReadUInt64LittleEndian( dataHash.AsSpan( (int)(hashLow % 2) * 8 ) ) : 0;
			uint seedLow = (uint)seed;
			uint seedHigh = (uint)(seed >> 32);

			// Each 8-byte block uses one pair of table words: pair = (hashLow [+ seed] + blockOffset / 11) % 4.
			int block = 0;
			for ( ; block + 8 <= count; block += 8 )
			{
				int pair = Layer1Pair( version, hashLow, seed, block );
				var span = buffer.AsSpan( offset + block );
				uint u1 = BinaryPrimitives.ReadUInt32LittleEndian( span ) ^ Layer1Table[pair] ^ seedLow;
				uint u2 = BinaryPrimitives.ReadUInt32LittleEndian( span.Slice( 4 ) ) ^ Layer1Table[pair + 1] ^ seedHigh;
				BinaryPrimitives.WriteUInt32LittleEndian( span, u1 );
				BinaryPrimitives.WriteUInt32LittleEndian( span.Slice( 4 ), u2 );
			}

			// A short last block uses the same words byte by byte.
			if ( block < count )
			{
				int pair = Layer1Pair( version, hashLow, seed, block );
				ulong mask = (ulong)(Layer1Table[pair + 1] ^ seedHigh) << 32 | (Layer1Table[pair] ^ seedLow);
				for ( int i = 0; block + i < count; i++ )
					buffer[offset + block + i] ^= (byte)(mask >> (8 * i));
			}
		}

		static int Layer1Pair( uint version, uint hashLow, ulong seed, int blockOffset )
		{
			ulong sum = (ulong)hashLow + (ulong)(blockOffset / 11);
			if ( version == 2 )
				sum += seed;
			return 2 * (int)(sum % 4);
		}

		/// <summary>
		/// Removes layer 2 in place from <paramref name="count"/> bytes at <paramref name="offset"/> (the data after the
		/// layer 2 header). Each 32-bit word is XORed with a keystream word, which then steps as
		/// k = 278 * key + 48828125 * k. The last 0-3 bytes are left as they are.
		/// </summary>
		public static void DecryptLayer2( byte[] buffer, int offset, int count, uint key )
		{
			uint step = 278 * key;
			uint blockKey = key | ((key ^ 25974) << 16);
			for ( int i = 0; i + 4 <= count; i += 4 )
			{
				var span = buffer.AsSpan( offset + i, 4 );
				BinaryPrimitives.WriteUInt32LittleEndian( span, BinaryPrimitives.ReadUInt32LittleEndian( span ) ^ blockKey );
				blockKey = step + 48828125 * blockKey;
			}
		}

		/// <summary>Layer 2's keystream word <paramref name="steps"/> words after <paramref name="key"/> (k = step + 48828125 * k, n times).</summary>
		public static uint JumpLayer2Key( uint key, uint step, long steps )
		{
			// k -> a * k + c, raised to the n-th power by squaring
			uint a = 1, c = 0, ba = 48828125, bc = step;
			while ( steps > 0 )
			{
				if ( ( steps & 1 ) != 0 ) { c = ba * c + bc; a = ba * a; }
				bc = ba * bc + bc;
				ba = ba * ba;
				steps >>= 1;
			}
			return a * key + c;
		}
	}
}
