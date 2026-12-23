using System;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Turns a wem (a Wwise RIFF file) into something a sound engine plays: 16-bit PCM for PCM and Wwise IMA ADPCM wems,
	/// an Ogg Vorbis file for Vorbis ones (<see cref="WwiseVorbis.ToOgg"/>). PCM output is folded down to at most
	/// <c>maxChannels</c> (Survive keeps some ambience in 4 channels and music in 5.1). Engine-neutral; thread-safe.
	/// </summary>
	public static class WwiseAudio
	{
		/// <summary>
		/// Decodes <paramref name="wem"/> into a clip named <paramref name="name"/>; null with <paramref name="problem"/> set
		/// when it can't (unknown codec, broken header, Vorbis with more channels than allowed, no codebooks).
		/// </summary>
		public static VoiceClip Decode( byte[] wem, string name, WwiseCodebooks books, int maxChannels, out string problem )
		{
			problem = null;
			try
			{
				var riff = WwiseRiff.Read( wem );
				if ( riff.Channels == 0 || riff.Rate == 0 ) { problem = "no channels or rate"; return null; }
				short[] pcm;
				if ( riff.IsPcm )
				{
					if ( riff.BitsPerSample != 16 && riff.BitsPerSample != 0 ) { problem = $"{riff.BitsPerSample}-bit PCM"; return null; }
					pcm = new short[riff.DataSize / 2];
					Buffer.BlockCopy( wem, riff.DataOffset, pcm, 0, pcm.Length * 2 );
				}
				else if ( riff.Codec == WwiseRiff.ImaAdpcm ) pcm = DecodeIma( wem, riff );
				else if ( riff.Codec == WwiseRiff.Vorbis )
				{
					if ( books == null ) { problem = "no Vorbis codebook library"; return null; }
					var ogg = WwiseVorbis.ToOgg( riff, books, out var info );
					// The engine decodes Ogg itself, but only of one channel or two
					if ( riff.Channels > Math.Max( 2, maxChannels ) )
					{
						var samples = VorbisDecoder.Decode( ogg, out int many, out int rate );
						pcm = new short[samples.Length];
						for ( int i = 0; i < pcm.Length; i++ ) pcm[i] = (short)Math.Clamp( samples[i] * 32767, -32768, 32767 );
						int kept = Math.Max( 2, maxChannels );
						pcm = Downmix( pcm, many, kept );
						var folded = new byte[pcm.Length * 2];
						Buffer.BlockCopy( pcm, 0, folded, 0, folded.Length );
						return new VoiceClip { Name = name, Data = folded, Pcm = true, Channels = kept, Rate = rate, Bits = 16, Seconds = pcm.Length / (float)(kept * rate) };
					}
					return new VoiceClip { Name = name, Data = ogg, Channels = info.Channels, Rate = info.Rate, Bits = 16, Seconds = info.Samples / (float)Math.Max( 1, info.Rate ) };
				}
				else { problem = $"codec 0x{riff.Codec:X4}"; return null; }

				int channels = riff.Channels;
				if ( channels > maxChannels ) { pcm = Downmix( pcm, channels, maxChannels ); channels = maxChannels; }
				var bytes = new byte[pcm.Length * 2];
				Buffer.BlockCopy( pcm, 0, bytes, 0, bytes.Length );
				return new VoiceClip { Name = name, Data = bytes, Pcm = true, Channels = channels, Rate = (int)riff.Rate, Bits = 16,
					Seconds = pcm.Length / (float)Math.Max( 1, channels * (int)riff.Rate ) };
			}
			catch ( Exception e ) when ( e is InvalidOperationException || e is ArgumentException || e is IndexOutOfRangeException )
			{
				problem = e.Message;
				return null;
			}
		}

		static readonly int[] StepTable =
		{
			7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
			130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060,
			1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484,
			7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
		};

		static readonly int[] IndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };

		/// <summary>
		/// Wwise IMA ADPCM: blocks of <see cref="WwiseRiff.BlockAlign"/> bytes (36 per channel), each holding one block per
		/// channel back to back: s16 first sample, u8 step index, u8 reserved, then 32 bytes of 4-bit codes, low nibble
		/// first. 65 samples per channel per block. Output is interleaved 16-bit PCM.
		/// </summary>
		public static short[] DecodeIma( byte[] wem, WwiseRiff riff )
		{
			int channels = riff.Channels;
			int perChannel = riff.BlockAlign > 0 ? riff.BlockAlign / channels : 36;
			if ( perChannel < 5 ) throw new InvalidOperationException( $"IMA ADPCM block of {riff.BlockAlign} bytes" );
			int samplesPerBlock = 1 + ( perChannel - 4 ) * 2;
			int blocks = riff.DataSize / ( perChannel * channels );
			var output = new short[blocks * samplesPerBlock * channels];
			for ( int b = 0; b < blocks; b++ )
			{
				int blockStart = riff.DataOffset + b * perChannel * channels;
				int outBase = b * samplesPerBlock * channels;
				for ( int c = 0; c < channels; c++ )
				{
					int p = blockStart + c * perChannel;
					int predictor = BitConverter.ToInt16( wem, p );
					int index = Math.Min( (int)wem[p + 2], 88 );
					output[outBase + c] = (short)predictor;
					for ( int n = 0; n < samplesPerBlock - 1; n++ )
					{
						int code = ( wem[p + 4 + n / 2] >> ( ( n & 1 ) * 4 ) ) & 0xF;
						int step = StepTable[index];
						int diff = step >> 3;
						if ( ( code & 1 ) != 0 ) diff += step >> 2;
						if ( ( code & 2 ) != 0 ) diff += step >> 1;
						if ( ( code & 4 ) != 0 ) diff += step;
						if ( ( code & 8 ) != 0 ) diff = -diff;
						predictor = Math.Clamp( predictor + diff, short.MinValue, short.MaxValue );
						index = Math.Clamp( index + IndexTable[code], 0, 88 );
						output[outBase + ( n + 1 ) * channels + c] = (short)predictor;
					}
				}
			}
			return output;
		}

		/// <summary>
		/// Folds interleaved PCM of <paramref name="channels"/> channels down to <paramref name="target"/> (1 or 2). Wwise
		/// orders channels as WAVE does: front left, front right, then centre and LFE (5.1), then the rear or side pair.
		/// Centre and rears go to both sides at -3 dB, the LFE is dropped; each side is scaled back so it never clips.
		/// </summary>
		public static short[] Downmix( short[] pcm, int channels, int target )
		{
			if ( channels <= target || target < 1 ) return pcm;
			int frames = pcm.Length / channels;
			const float Side = 0.7071f;
			// Per input channel: weight into left, into right
			var left = new float[channels];
			var right = new float[channels];
			switch ( channels )
			{
				case 2: left[0] = 1; right[1] = 1; break;
				case 3: left[0] = 1; right[1] = 1; left[2] = right[2] = Side; break;
				case 4: left[0] = 1; right[1] = 1; left[2] = Side; right[3] = Side; break;
				case 6: left[0] = 1; right[1] = 1; left[2] = right[2] = Side; left[4] = Side; right[5] = Side; break;
				default:
					for ( int c = 0; c < channels; c++ ) { left[c] = c % 2 == 0 ? 1 : 0; right[c] = c % 2 == 1 ? 1 : 0; }
					break;
			}
			float leftSum = 0, rightSum = 0;
			for ( int c = 0; c < channels; c++ ) { leftSum += left[c]; rightSum += right[c]; }
			for ( int c = 0; c < channels; c++ ) { left[c] /= Math.Max( leftSum, 1e-3f ); right[c] /= Math.Max( rightSum, 1e-3f ); }

			var output = new short[frames * target];
			for ( int f = 0; f < frames; f++ )
			{
				float l = 0, r = 0;
				for ( int c = 0; c < channels; c++ )
				{
					float v = pcm[f * channels + c];
					l += v * left[c];
					r += v * right[c];
				}
				if ( target == 1 ) output[f] = Clamp( ( l + r ) * 0.5f );
				else { output[f * 2] = Clamp( l ); output[f * 2 + 1] = Clamp( r ); }
			}
			return output;
		}

		static short Clamp( float v ) => (short)Math.Clamp( (int)MathF.Round( v ), short.MinValue, short.MaxValue );
	}
}
