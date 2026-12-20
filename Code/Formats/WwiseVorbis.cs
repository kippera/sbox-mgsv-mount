using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The packed Vorbis codebooks Wwise (2013) leaves out of its streams and keeps in the game's executable: one library
	/// of codebooks stored back to back, each starting on a byte. Found by the 16 bytes it starts with.
	/// Written from the Vorbis I specification and the Wwise packing description; no third-party code.
	/// </summary>
	public sealed class WwiseCodebooks
	{
		public static readonly byte[] Magic = { 0x91, 0x00, 0x58, 0x53, 0x55, 0x75, 0x75, 0x00, 0x91, 0x01, 0x58, 0x00, 0x75, 0x75, 0x95, 0xB5 };
		public const int DefaultCount = 598;
		/// <summary>Bytes read after the magic: the library is about 70 KB.</summary>
		public const int Window = 200000;

		public readonly byte[] Blob;
		public readonly int[] Offsets;

		public WwiseCodebooks( byte[] blob, int count = DefaultCount )
		{
			Blob = blob;
			Offsets = new int[count + 1];
			for ( int i = 0; i < count; i++ )
			{
				var reader = new VorbisBitReader( blob, Offsets[i], blob.Length );
				WwiseVorbis.RebuildCodebook( reader, null );
				// the packer always ends a book inside a byte
				Offsets[i + 1] = (int)( reader.Position / 8 ) + 1;
			}
		}

		/// <summary>
		/// Scans an executable stream for the library (forward only, in blocks) and returns its bytes, or null. The offset
		/// is reported so a caller can cache it and read just the window next time.
		/// </summary>
		public static byte[] Find( Stream exe, out long offset )
		{
			offset = -1;
			const int block = 1 << 20;
			var buffer = new byte[block + Magic.Length];
			int carry = 0;
			long basePosition = 0;
			while ( true )
			{
				int read = ReadFully( exe, buffer, carry, block );
				int length = carry + read;
				int at = IndexOf( buffer, length );
				if ( at >= 0 )
				{
					offset = basePosition + at;
					var blob = new byte[Window];
					int have = Math.Min( length - at, Window );
					Buffer.BlockCopy( buffer, at, blob, 0, have );
					have += ReadFully( exe, blob, have, Window - have );
					if ( have < Window ) Array.Resize( ref blob, have );
					return blob;
				}
				if ( read == 0 ) return null;
				carry = Math.Min( Magic.Length - 1, length );
				Buffer.BlockCopy( buffer, length - carry, buffer, 0, carry );
				basePosition += length - carry;
			}
		}

		static int ReadFully( Stream s, byte[] buffer, int offset, int count )
		{
			int total = 0;
			while ( total < count )
			{
				int n = s.Read( buffer, offset + total, count - total );
				if ( n <= 0 ) break;
				total += n;
			}
			return total;
		}

		static int IndexOf( byte[] buffer, int length )
		{
			for ( int i = 0; i + Magic.Length <= length; i++ )
			{
				if ( buffer[i] != Magic[0] ) continue;
				int k = 1;
				while ( k < Magic.Length && buffer[i + k] == Magic[k] ) k++;
				if ( k == Magic.Length ) return i;
			}
			return -1;
		}
	}

	/// <summary>Vorbis bit order: least significant bit first.</summary>
	public sealed class VorbisBitReader
	{
		readonly byte[] data;
		readonly long end;
		public long Position;

		public VorbisBitReader( byte[] data, int start, int endByte ) { this.data = data; Position = start * 8L; end = endByte * 8L; }

		public long BitsLeft => end - Position;

		public uint Read( int bits )
		{
			if ( Position + bits > end ) throw new InvalidOperationException( "read past the end of a Vorbis packet" );
			uint value = 0;
			for ( int i = 0; i < bits; i++ )
			{
				int bit = ( data[Position >> 3] >> (int)( Position & 7 ) ) & 1;
				value |= (uint)bit << i;
				Position++;
			}
			return value;
		}
	}

	public sealed class VorbisBitWriter
	{
		readonly List<byte> bytes = new List<byte>();
		long count;

		public void Write( uint value, int bits )
		{
			for ( int i = 0; i < bits; i++ )
			{
				if ( ( count & 7 ) == 0 ) bytes.Add( 0 );
				if ( ( ( value >> i ) & 1 ) != 0 ) bytes[bytes.Count - 1] |= (byte)( 1 << (int)( count & 7 ) );
				count++;
			}
		}

		public byte[] ToArray() => bytes.ToArray();
	}

	/// <summary>
	/// Rebuilds a Wwise Vorbis wem (codec 0xFFFF, the 2013 layout with the "vorb" data inside a 0x42-byte fmt chunk,
	/// 2-byte packet headers, stripped headers and external codebooks) into a standard Ogg Vorbis stream that any Vorbis
	/// decoder (s&amp;box's SoundFile.FromOgg) plays. Our own implementation of the Vorbis I specification's header and
	/// packet layout and the Ogg page format.
	/// </summary>
	public static class WwiseVorbis
	{
		public sealed class Info
		{
			public int Channels, Rate, Samples, Packets;
			public override string ToString() => $"{Channels} ch, {Rate} Hz, {Samples} samples, {Packets} packets";
		}

		static int ILog( uint v ) { int r = 0; while ( v != 0 ) { r++; v >>= 1; } return r; }

		static int QuantValues( uint entries, uint dimensions )
		{
			int r = (int)Math.Round( Math.Pow( entries, 1.0 / dimensions ) );
			while ( Math.Pow( r + 1, dimensions ) <= entries ) r++;
			while ( r > 0 && Math.Pow( r, dimensions ) > entries ) r--;
			return r;
		}

		/// <summary>Reads one packed codebook and writes it as a full Vorbis codebook (writer null: just skip it).</summary>
		public static void RebuildCodebook( VorbisBitReader r, VorbisBitWriter w )
		{
			void W( uint v, int n ) { w?.Write( v, n ); }
			uint dimensions = r.Read( 4 ), entries = r.Read( 14 );
			W( 0x564342, 24 ); W( dimensions, 16 ); W( entries, 24 );
			uint ordered = r.Read( 1 ); W( ordered, 1 );
			if ( ordered != 0 )
			{
				W( r.Read( 5 ), 5 );
				uint current = 0;
				while ( current < entries )
				{
					int bits = ILog( entries - current );
					uint n = r.Read( bits ); W( n, bits );
					current += n;
				}
				if ( current > entries ) throw new InvalidOperationException( "codebook: ordered lengths overrun" );
			}
			else
			{
				int lengthBits = (int)r.Read( 3 );
				uint sparse = r.Read( 1 );
				if ( lengthBits == 0 || lengthBits > 5 ) throw new InvalidOperationException( "codebook: bad codeword length size" );
				W( sparse, 1 );
				for ( uint i = 0; i < entries; i++ )
				{
					uint present = 1;
					if ( sparse != 0 ) { present = r.Read( 1 ); W( present, 1 ); }
					if ( present != 0 ) W( r.Read( lengthBits ), 5 );
				}
			}
			uint lookup = r.Read( 1 ); W( lookup, 4 );
			if ( lookup == 1 )
			{
				W( r.Read( 32 ), 32 ); W( r.Read( 32 ), 32 );
				int valueBits = (int)r.Read( 4 ); W( (uint)valueBits, 4 );
				W( r.Read( 1 ), 1 );
				int values = QuantValues( entries, dimensions );
				for ( int i = 0; i < values; i++ ) W( r.Read( valueBits + 1 ), valueBits + 1 );
			}
		}

		/// <summary>The Ogg Vorbis rebuild of a Wwise Vorbis wem; throws on a layout this doesn't handle.</summary>
		public static byte[] ToOgg( WwiseRiff riff, WwiseCodebooks books, out Info info )
		{
			var b = riff.Bytes;
			if ( riff.Codec != WwiseRiff.Vorbis ) throw new InvalidOperationException( $"codec 0x{riff.Codec:X4} is not Wwise Vorbis" );
			if ( riff.FmtSize != 0x42 ) throw new InvalidOperationException( $"fmt size 0x{riff.FmtSize:X} (only the 0x42 'vorb in fmt' layout is handled)" );
			int channels = riff.Channels;
			int vorb = riff.FmtOffset + 0x18;
			int sampleCount = (int)BitConverter.ToUInt32( b, vorb );
			uint modSignal = BitConverter.ToUInt32( b, vorb + 4 );
			int setupOffset = (int)BitConverter.ToUInt32( b, vorb + 0x10 ), audioOffset = (int)BitConverter.ToUInt32( b, vorb + 0x14 );
			int blockSmall = b[vorb + 0x28], blockLarge = b[vorb + 0x29];
			bool modPackets = !( modSignal == 0x4A || modSignal == 0x4B || modSignal == 0x69 || modSignal == 0x70 );
			int data = riff.DataOffset, dataEnd = riff.DataOffset + riff.DataSize;

			// Setup header
			int setupSize = BitConverter.ToUInt16( b, data + setupOffset );
			var r = new VorbisBitReader( b, data + setupOffset + 2, data + setupOffset + 2 + setupSize );
			var w = new VorbisBitWriter();
			uint codebookCount = r.Read( 8 ) + 1; w.Write( codebookCount - 1, 8 );
			for ( int i = 0; i < codebookCount; i++ )
			{
				int id = (int)r.Read( 10 );
				if ( id >= books.Offsets.Length - 1 ) throw new InvalidOperationException( $"codebook {id} out of range" );
				RebuildCodebook( new VorbisBitReader( books.Blob, books.Offsets[id], books.Blob.Length ), w );
			}
			w.Write( 0, 6 ); w.Write( 0, 16 ); // one time-domain transform, type 0

			uint floors = r.Read( 6 ) + 1; w.Write( floors - 1, 6 );
			for ( int f = 0; f < floors; f++ )
			{
				w.Write( 1, 16 ); // floor type 1
				int partitions = (int)r.Read( 5 ); w.Write( (uint)partitions, 5 );
				var classOf = new int[partitions];
				int maxClass = -1;
				for ( int i = 0; i < partitions; i++ ) { classOf[i] = (int)r.Read( 4 ); w.Write( (uint)classOf[i], 4 ); maxClass = Math.Max( maxClass, classOf[i] ); }
				var classDimensions = new int[maxClass + 1];
				for ( int c = 0; c <= maxClass; c++ )
				{
					uint d = r.Read( 3 ); w.Write( d, 3 ); classDimensions[c] = (int)d + 1;
					uint sub = r.Read( 2 ); w.Write( sub, 2 );
					if ( sub != 0 ) w.Write( r.Read( 8 ), 8 );
					for ( int k = 0; k < ( 1 << (int)sub ); k++ ) w.Write( r.Read( 8 ), 8 );
				}
				w.Write( r.Read( 2 ), 2 );
				int rangeBits = (int)r.Read( 4 ); w.Write( (uint)rangeBits, 4 );
				for ( int i = 0; i < partitions; i++ )
					for ( int j = 0; j < classDimensions[classOf[i]]; j++ ) w.Write( r.Read( rangeBits ), rangeBits );
			}

			uint residues = r.Read( 6 ) + 1; w.Write( residues - 1, 6 );
			for ( int i = 0; i < residues; i++ )
			{
				w.Write( r.Read( 2 ), 16 );
				w.Write( r.Read( 24 ), 24 ); w.Write( r.Read( 24 ), 24 ); w.Write( r.Read( 24 ), 24 );
				uint classifications = r.Read( 6 ) + 1; w.Write( classifications - 1, 6 );
				w.Write( r.Read( 8 ), 8 );
				var cascade = new uint[classifications];
				for ( int c = 0; c < classifications; c++ )
				{
					uint low = r.Read( 3 ); w.Write( low, 3 );
					uint flag = r.Read( 1 ); w.Write( flag, 1 );
					uint high = 0;
					if ( flag != 0 ) { high = r.Read( 5 ); w.Write( high, 5 ); }
					cascade[c] = high * 8 + low;
				}
				for ( int c = 0; c < classifications; c++ )
					for ( int k = 0; k < 8; k++ )
						if ( ( cascade[c] & ( 1u << k ) ) != 0 ) w.Write( r.Read( 8 ), 8 );
			}

			uint mappings = r.Read( 6 ) + 1; w.Write( mappings - 1, 6 );
			for ( int m = 0; m < mappings; m++ )
			{
				w.Write( 0, 16 );
				uint flag = r.Read( 1 ); w.Write( flag, 1 );
				uint submaps = 1;
				if ( flag != 0 ) { submaps = r.Read( 4 ) + 1; w.Write( submaps - 1, 4 ); }
				uint square = r.Read( 1 ); w.Write( square, 1 );
				if ( square != 0 )
				{
					uint steps = r.Read( 8 ) + 1; w.Write( steps - 1, 8 );
					int bits = ILog( (uint)( channels - 1 ) );
					for ( int s = 0; s < steps; s++ ) { w.Write( r.Read( bits ), bits ); w.Write( r.Read( bits ), bits ); }
				}
				uint reserved = r.Read( 2 ); w.Write( reserved, 2 );
				if ( reserved != 0 ) throw new InvalidOperationException( "mapping reserved field set" );
				if ( submaps > 1 )
					for ( int c = 0; c < channels; c++ ) w.Write( r.Read( 4 ), 4 );
				for ( int s = 0; s < submaps; s++ ) { w.Write( r.Read( 8 ), 8 ); w.Write( r.Read( 8 ), 8 ); w.Write( r.Read( 8 ), 8 ); }
			}

			uint modes = r.Read( 6 ) + 1; w.Write( modes - 1, 6 );
			var blockFlag = new uint[modes];
			for ( int i = 0; i < modes; i++ )
			{
				blockFlag[i] = r.Read( 1 ); w.Write( blockFlag[i], 1 );
				w.Write( 0, 16 ); w.Write( 0, 16 );
				w.Write( r.Read( 8 ), 8 );
			}
			w.Write( 1, 1 ); // framing
			var setup = Prefix( 5, w.ToArray() );

			var identBody = new byte[23];
			BitConverter.GetBytes( 0u ).CopyTo( identBody, 0 );
			identBody[4] = (byte)channels;
			BitConverter.GetBytes( riff.Rate ).CopyTo( identBody, 5 );
			identBody[21] = (byte)( blockSmall | ( blockLarge << 4 ) );
			identBody[22] = 1;
			var ident = Prefix( 1, identBody );
			var vendor = System.Text.Encoding.ASCII.GetBytes( "FoxEngine mount" );
			var commentBody = new byte[4 + vendor.Length + 4 + 1];
			BitConverter.GetBytes( vendor.Length ).CopyTo( commentBody, 0 );
			vendor.CopyTo( commentBody, 4 );
			commentBody[commentBody.Length - 1] = 1;
			var comment = Prefix( 3, commentBody );

			// Audio packets: 2-byte size, then the packet
			var raw = new List<(int Offset, int Size)>();
			for ( int p = data + audioOffset; p + 2 <= dataEnd; )
			{
				int n = BitConverter.ToUInt16( b, p );
				if ( p + 2 + n > dataEnd ) break;
				raw.Add( (p + 2, n) );
				p += 2 + n;
			}
			int modeBits = ILog( modes - 1 );
			var packets = new List<byte[]>( raw.Count );
			var granules = new List<long>( raw.Count );
			uint previous = 0;
			long total = 0;
			int previousSize = -1;
			for ( int i = 0; i < raw.Count; i++ )
			{
				var (offset, size) = raw[i];
				byte[] packet;
				uint mode;
				if ( modPackets )
				{
					var pr = new VorbisBitReader( b, offset, offset + size );
					var pw = new VorbisBitWriter();
					pw.Write( 0, 1 ); // audio packet
					mode = pr.Read( modeBits ); pw.Write( mode, modeBits );
					if ( mode >= modes ) throw new InvalidOperationException( "audio packet with a bad mode" );
					if ( blockFlag[mode] != 0 )
					{
						uint next = 0;
						if ( i + 1 < raw.Count && raw[i + 1].Size > 0 )
						{
							uint nextMode = new VorbisBitReader( b, raw[i + 1].Offset, raw[i + 1].Offset + raw[i + 1].Size ).Read( modeBits );
							if ( nextMode < modes ) next = blockFlag[nextMode];
						}
						pw.Write( previous, 1 ); pw.Write( next, 1 );
					}
					previous = blockFlag[mode];
					while ( pr.BitsLeft > 0 ) { int k = (int)Math.Min( 32, pr.BitsLeft ); pw.Write( pr.Read( k ), k ); }
					packet = pw.ToArray();
				}
				else
				{
					packet = new byte[size];
					Buffer.BlockCopy( b, offset, packet, 0, size );
					mode = size > 0 ? new VorbisBitReader( b, offset, offset + size ).Read( 1 + modeBits ) >> 1 : 0;
					if ( mode >= modes ) mode = 0;
				}
				int blockSize = blockFlag[mode] != 0 ? 1 << blockLarge : 1 << blockSmall;
				if ( previousSize >= 0 ) total += previousSize / 4 + blockSize / 4;
				previousSize = blockSize;
				packets.Add( packet );
				granules.Add( Math.Min( total, sampleCount ) );
			}
			if ( granules.Count > 0 ) granules[granules.Count - 1] = sampleCount;

			info = new Info { Channels = channels, Rate = (int)riff.Rate, Samples = sampleCount, Packets = packets.Count };
			return OggWriter.Write( ident, new[] { comment, setup }, packets, granules );
		}

		static byte[] Prefix( byte type, byte[] body )
		{
			var packet = new byte[7 + body.Length];
			packet[0] = type;
			System.Text.Encoding.ASCII.GetBytes( "vorbis" ).CopyTo( packet, 1 );
			body.CopyTo( packet, 7 );
			return packet;
		}
	}

	/// <summary>Ogg pages (RFC 3533) with their CRC32 (polynomial 0x04C11DB7): one page per audio packet.</summary>
	public static class OggWriter
	{
		const uint Serial = 0x4D475356;
		static readonly uint[] Table = MakeTable();

		static uint[] MakeTable()
		{
			var t = new uint[256];
			for ( uint i = 0; i < 256; i++ )
			{
				uint r = i << 24;
				for ( int k = 0; k < 8; k++ ) r = ( r & 0x80000000 ) != 0 ? ( r << 1 ) ^ 0x04C11DB7 : r << 1;
				t[i] = r;
			}
			return t;
		}

		public static byte[] Write( byte[] first, IReadOnlyList<byte[]> headers, IReadOnlyList<byte[]> audio, IReadOnlyList<long> granules )
		{
			var output = new MemoryStream();
			uint sequence = 0;
			Page( output, new[] { first }, 0, 2, ref sequence );
			Page( output, headers, 0, 0, ref sequence );
			for ( int i = 0; i < audio.Count; i++ ) Page( output, new[] { audio[i] }, granules[i], i == audio.Count - 1 ? (byte)4 : (byte)0, ref sequence );
			return output.ToArray();
		}

		static void Page( MemoryStream output, IReadOnlyList<byte[]> packets, long granule, byte flags, ref uint sequence )
		{
			var lacing = new List<byte>();
			int bodyLength = 0;
			foreach ( var packet in packets )
			{
				int n = packet.Length;
				while ( n >= 255 ) { lacing.Add( 255 ); n -= 255; }
				lacing.Add( (byte)n );
				bodyLength += packet.Length;
			}
			if ( lacing.Count > 255 ) throw new InvalidOperationException( "Ogg page too large" );
			var page = new byte[27 + lacing.Count + bodyLength];
			page[0] = (byte)'O'; page[1] = (byte)'g'; page[2] = (byte)'g'; page[3] = (byte)'S';
			page[5] = flags;
			BitConverter.GetBytes( granule ).CopyTo( page, 6 );
			BitConverter.GetBytes( Serial ).CopyTo( page, 14 );
			BitConverter.GetBytes( sequence++ ).CopyTo( page, 18 );
			page[26] = (byte)lacing.Count;
			lacing.CopyTo( page, 27 );
			int at = 27 + lacing.Count;
			foreach ( var packet in packets ) { packet.CopyTo( page, at ); at += packet.Length; }
			uint crc = 0;
			foreach ( var x in page ) crc = ( crc << 8 ) ^ Table[( ( crc >> 24 ) ^ x ) & 0xFF];
			BitConverter.GetBytes( crc ).CopyTo( page, 22 );
			output.Write( page, 0, page.Length );
		}
	}
}
