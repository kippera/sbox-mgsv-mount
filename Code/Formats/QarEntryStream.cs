// The two scrambling layers follow Atvaark/GzsTool (MIT): GzsTool.Core/Crypto/Decrypt1Stream.cs and Decrypt2Stream.cs,
// which also work as streams. The arithmetic itself lives in QarCrypto.

using System;
using System.Buffers.Binary;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// One QAR entry's stored bytes, read front to back with layer 1 and (when present) layer 2 removed: the zlib stream
	/// for a compressed file, the file itself otherwise. Starts after any layer 2 header. Reads the archive in 16 KB
	/// pieces, so reading the first few KB of a large package costs one small read.
	/// <para>
	/// Layer 1 XORs each 8-byte block with a pair of table words picked by (hash + block offset / 11) % 4. That choice
	/// repeats every 88 bytes (8 and 44 both divide 88), so the whole keystream is one 88-byte pattern, made once by
	/// running <see cref="QarCrypto.DecryptLayer1"/> over zeros. Layer 2 is a running keystream over 32-bit words,
	/// carried from one piece to the next; the last 0-3 bytes of the file are left as stored, as in the archive.
	/// </para>
	/// </summary>
	internal sealed class QarEntryStream : Stream
	{
		const int Period = 88;
		const int PieceSize = 16384;

		readonly QarArchive archive;
		readonly QarEntry qar;
		readonly byte[] keystream = new byte[Period];
		readonly byte[] piece = new byte[PieceSize];

		// Positions within the stored data (0 = first byte after the entry header).
		readonly long start;
		readonly long end;
		long next;

		// Layer 2: words from start up to layer2End are XORed; the keystream steps once per word.
		readonly long layer2End;
		readonly uint layer2Step;
		uint layer2Key;

		int pieceOffset;
		int pieceLength;

		public QarEntryStream( QarArchive archive, QarEntry qar )
		{
			this.archive = archive;
			this.qar = qar;
			QarCrypto.DecryptLayer1( keystream, 0, Period, archive.Version, (uint)qar.Hash, qar.DataHash );

			end = qar.StoredSize;
			start = QarCrypto.Layer2HeaderSize( qar.Encryption );
			next = start;
			if ( start != 0 )
			{
				layer2End = start + (end - start) / 4 * 4;
				layer2Step = 278 * qar.Key;
				layer2Key = qar.Key | ((qar.Key ^ 25974) << 16);
			}
		}

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => end - start;

		public override long Position
		{
			get => next - start - (pieceLength - pieceOffset);
			set => throw new NotSupportedException();
		}

		public override int Read( byte[] buffer, int offset, int count )
		{
			if ( pieceOffset == pieceLength && !Fill() )
				return 0;

			int n = Math.Min( count, pieceLength - pieceOffset );
			Buffer.BlockCopy( piece, pieceOffset, buffer, offset, n );
			pieceOffset += n;
			return n;
		}

		/// <summary>Reads and unscrambles the next piece. Pieces start a multiple of 4 bytes after <see cref="start"/>.</summary>
		bool Fill()
		{
			int n = (int)Math.Min( PieceSize, end - next );
			if ( n <= 0 )
				return false;
			if ( archive.ReadAt( qar.DataOffset + next, piece, 0, n ) != n )
				throw new InvalidDataException( $"{archive.Name}: file {qar.Hash:x16} runs past the end of the archive" );

			for ( int i = 0; i < n; i++ )
				piece[i] ^= keystream[(next + i) % Period];

			if ( start != 0 )
			{
				for ( int i = 0; i + 4 <= n && next + i + 4 <= layer2End; i += 4 )
				{
					var word = piece.AsSpan( i, 4 );
					BinaryPrimitives.WriteUInt32LittleEndian( word, BinaryPrimitives.ReadUInt32LittleEndian( word ) ^ layer2Key );
					layer2Key = layer2Step + 48828125 * layer2Key;
				}
			}

			next += n;
			pieceOffset = 0;
			pieceLength = n;
			return true;
		}

		public override void Flush()
		{
		}

		public override long Seek( long offset, SeekOrigin origin ) => throw new NotSupportedException();
		public override void SetLength( long value ) => throw new NotSupportedException();
		public override void Write( byte[] buffer, int offset, int count ) => throw new NotSupportedException();
	}
}
