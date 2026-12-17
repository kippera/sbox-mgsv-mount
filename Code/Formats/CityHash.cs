// Ported from Atvaark/CityHash (MIT; CityHash 1.0.3 by Geoff Pike and Jyrki Alakuijala, Copyright (c) 2011 Google, Inc.,
// C# port Copyright (c) 2014 Atvaark): CityHash/CityHash.cs. Only the 64-bit hash is kept.

using System;
using System.Buffers.Binary;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Google's CityHash64, version 1.0.3. Fox Engine names files by a CityHash of their path; the exact version matters,
	/// because later CityHash releases changed the short-string paths and give different results.
	/// </summary>
	internal static class CityHash
	{
		// Some primes between 2^63 and 2^64.
		const ulong K0 = 0xc3a5c85c97cb3127;
		const ulong K1 = 0xb492b66fbe98f273;
		const ulong K2 = 0x9ae16a3b2f90404f;
		const ulong K3 = 0xc949d7c7509e6557;
		const ulong KMul = 0x9ddfea08eb382d69;

		/// <summary>CityHash64 of the bytes, with two seeds mixed into the result.</summary>
		public static ulong Hash64WithSeeds( byte[] s, ulong seed0, ulong seed1 )
		{
			return HashLen16( Hash64( s ) - seed0, seed1 );
		}

		/// <summary>Plain CityHash64 of the bytes.</summary>
		public static ulong Hash64( byte[] s )
		{
			int len = s.Length;
			if ( len <= 32 )
				return len <= 16 ? HashLen0To16( s ) : HashLen17To32( s );
			if ( len <= 64 )
				return HashLen33To64( s );

			// Over 64 bytes: hash the end first, then walk 64-byte chunks keeping 56 bytes of state.
			ulong x = Fetch64( s, len - 40 );
			ulong y = Fetch64( s, len - 16 ) + Fetch64( s, len - 56 );
			ulong z = HashLen16( Fetch64( s, len - 48 ) + (ulong)len, Fetch64( s, len - 24 ) );
			WeakHashLen32WithSeeds( s, len - 64, (ulong)len, z, out ulong vLow, out ulong vHigh );
			WeakHashLen32WithSeeds( s, len - 32, y + K1, x, out ulong wLow, out ulong wHigh );
			x = x * K1 + Fetch64( s, 0 );

			int remaining = (len - 1) & ~63;
			int offset = 0;
			do
			{
				x = Rotate( x + y + vLow + Fetch64( s, offset + 8 ), 37 ) * K1;
				y = Rotate( y + vHigh + Fetch64( s, offset + 48 ), 42 ) * K1;
				x ^= wHigh;
				y += vLow + Fetch64( s, offset + 40 );
				z = Rotate( z + wLow, 33 ) * K1;
				WeakHashLen32WithSeeds( s, offset, vHigh * K1, x + wLow, out vLow, out vHigh );
				WeakHashLen32WithSeeds( s, offset + 32, z + wHigh, y + Fetch64( s, offset + 16 ), out wLow, out wHigh );
				ulong swap = z;
				z = x;
				x = swap;
				offset += 64;
				remaining -= 64;
			} while ( remaining != 0 );

			return HashLen16( HashLen16( vLow, wLow ) + ShiftMix( y ) * K1 + z, HashLen16( vHigh, wHigh ) + x );
		}

		static ulong Fetch64( byte[] s, int index ) => BinaryPrimitives.ReadUInt64LittleEndian( s.AsSpan( index, 8 ) );

		static uint Fetch32( byte[] s, int index ) => BinaryPrimitives.ReadUInt32LittleEndian( s.AsSpan( index, 4 ) );

		static ulong Rotate( ulong value, int shift ) => shift == 0 ? value : (value >> shift) | (value << (64 - shift));

		static ulong ShiftMix( ulong value ) => value ^ (value >> 47);

		static ulong HashLen16( ulong u, ulong v ) => HashLen16( u, v, KMul );

		static ulong HashLen16( ulong u, ulong v, ulong mul )
		{
			ulong a = (u ^ v) * mul;
			a ^= a >> 47;
			ulong b = (v ^ a) * mul;
			b ^= b >> 47;
			return b * mul;
		}

		static ulong HashLen0To16( byte[] s )
		{
			int len = s.Length;
			if ( len > 8 )
			{
				ulong a = Fetch64( s, 0 );
				ulong b = Fetch64( s, len - 8 );
				// 1.0.3 rotates by the length itself (always at least 1 here).
				return HashLen16( a, Rotate( b + (ulong)len, len ) ) ^ b;
			}
			if ( len >= 4 )
			{
				ulong a = Fetch32( s, 0 );
				return HashLen16( (ulong)len + (a << 3), Fetch32( s, len - 4 ) );
			}
			if ( len > 0 )
			{
				uint a = s[0];
				uint b = s[len >> 1];
				uint c = s[len - 1];
				uint y = a + (b << 8);
				uint z = (uint)len + (c << 2);
				return ShiftMix( y * K2 ^ z * K3 ) * K2;
			}
			return K2;
		}

		static ulong HashLen17To32( byte[] s )
		{
			int len = s.Length;
			ulong a = Fetch64( s, 0 ) * K1;
			ulong b = Fetch64( s, 8 );
			ulong c = Fetch64( s, len - 8 ) * K2;
			ulong d = Fetch64( s, len - 16 ) * K0;
			return HashLen16( Rotate( a - b, 43 ) + Rotate( c, 30 ) + d, a + Rotate( b ^ K3, 20 ) - c + (ulong)len );
		}

		static ulong HashLen33To64( byte[] s )
		{
			int len = s.Length;
			ulong z = Fetch64( s, 24 );
			ulong a = Fetch64( s, 0 ) + ((ulong)len + Fetch64( s, len - 16 )) * K0;
			ulong b = Rotate( a + z, 52 );
			ulong c = Rotate( a, 37 );
			a += Fetch64( s, 8 );
			c += Rotate( a, 7 );
			a += Fetch64( s, 16 );
			ulong vf = a + z;
			ulong vs = b + Rotate( a, 31 ) + c;
			a = Fetch64( s, 16 ) + Fetch64( s, len - 32 );
			z = Fetch64( s, len - 8 );
			b = Rotate( a + z, 52 );
			c = Rotate( a, 37 );
			a += Fetch64( s, len - 24 );
			c += Rotate( a, 7 );
			a += Fetch64( s, len - 16 );
			ulong wf = a + z;
			ulong ws = b + Rotate( a, 31 ) + c;
			ulong r = ShiftMix( (vf + ws) * K2 + (wf + vs) * K0 );
			return ShiftMix( r * K0 + vs ) * K2;
		}

		// A quick 16-byte hash of s[offset .. offset + 31] plus two seeds.
		static void WeakHashLen32WithSeeds( byte[] s, int offset, ulong a, ulong b, out ulong low, out ulong high )
		{
			ulong w = Fetch64( s, offset );
			ulong x = Fetch64( s, offset + 8 );
			ulong y = Fetch64( s, offset + 16 );
			ulong z = Fetch64( s, offset + 24 );
			a += w;
			b = Rotate( b + a + z, 21 );
			ulong c = a;
			a += x;
			a += y;
			b += Rotate( a, 44 );
			low = a + z;
			high = b + c;
		}
	}
}
