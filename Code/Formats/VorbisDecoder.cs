namespace FoxEngine.Formats
{
	using System;
	using System.Collections.Generic;
	using System.IO;
	using System.Numerics;

	/// <summary>
	/// Decodes Ogg Vorbis to samples, for recordings the engine can't play itself: The Phantom Pain's backgrounds have four
	/// channels. Written after the Vorbis I specification; floor type 0, which no encoder of the last twenty years writes,
	/// isn't read.
	/// </summary>
	public sealed class VorbisDecoder
	{
		public int Channels { get; private set; }
		public int Rate { get; private set; }

		sealed class Book
		{
			public int Dimensions, Entries;

			/// <summary>The code tree: two children to a node; below zero a leaf holding ~entry; 0 nothing there.</summary>
			public int[] Tree;

			/// <summary>The first eight bits at once: entry * 32 + length, or -1 when the code is longer.</summary>
			public int[] Quick;
			public float[] Values;
		}

		sealed class Floor
		{
			public int[] PartitionClass, ClassDimensions, ClassSubclasses, ClassBook, X, Order, Low, High;
			public int[][] SubclassBooks;
			public int Multiplier;
		}

		sealed class Residue
		{
			public int Type, Begin, End, PartitionSize, Classes, ClassBook;
			public int[][] Books;
		}

		sealed class Mapping
		{
			public int[] Magnitude, Angle, Mux, Floors, Residues;
		}

		ref struct Bits
		{
			public ReadOnlySpan<byte> Data;
			public int At;

			/// <summary>Set once more was asked for than there is: the packet ends here, which is allowed.</summary>
			public bool Over;

			public uint Read( int count )
			{
				uint value = 0;
				for ( int got = 0; got < count; )
				{
					int index = At >> 3, bit = At & 7;
					if ( index >= Data.Length )
					{
						Over = true;
						return value;
					}
					int take = Math.Min( 8 - bit, count - got );
					value |= (uint)(Data[index] >> bit & (1 << take) - 1) << got;
					got += take;
					At += take;
				}
				return value;
			}

			public bool Flag() => Read( 1 ) != 0;
		}

		Book[] books;
		Floor[] floors;
		Residue[] residues;
		Mapping[] mappings;
		(bool Long, int Mapping)[] modes;
		readonly int[] sizes = new int[2];
		readonly Transform[] transforms = new Transform[2];
		float[][] tail;
		int tailLength;

		/// <summary>The samples of all channels in turn, -1 to 1.</summary>
		public static float[] Decode( byte[] ogg, out int channels, out int rate )
		{
			var decoder = new VorbisDecoder();
			var packets = Packets( ogg, out long length );
			if ( packets.Count < 3 ) throw new InvalidDataException( "not a Vorbis stream" );
			decoder.ReadHeader( packets[0] );
			decoder.ReadSetup( packets[2] );
			channels = decoder.Channels;
			rate = decoder.Rate;
			var result = new List<float[]>();
			long total = 0;
			for ( int i = 3; i < packets.Count; i++ )
				if ( decoder.ReadAudio( packets[i] ) is { } block )
				{
					result.Add( block );
					total += block.Length;
				}
			if ( length > 0 ) total = Math.Min( total, length * channels );
			var all = new float[total];
			long at = 0;
			foreach ( var block in result )
			{
				int count = (int)Math.Min( block.Length, total - at );
				Array.Copy( block, 0, all, at, count );
				at += count;
			}
			return all;
		}

		static List<byte[]> Packets( byte[] ogg, out long length )
		{
			var result = new List<byte[]>();
			var packet = new List<byte>();
			length = 0;
			for ( int at = 0; at + 27 <= ogg.Length; )
			{
				if ( ogg[at] != 'O' || ogg[at + 1] != 'g' || ogg[at + 2] != 'g' || ogg[at + 3] != 'S' ) throw new InvalidDataException( "an Ogg page is broken" );
				long granule = BitConverter.ToInt64( ogg, at + 6 );
				if ( granule > 0 ) length = granule;
				int segments = ogg[at + 26], body = at + 27 + segments;
				if ( body > ogg.Length ) throw new InvalidDataException( "an Ogg page is cut short" );
				for ( int s = 0; s < segments; s++ )
				{
					int size = ogg[at + 27 + s];
					if ( body + size > ogg.Length ) throw new InvalidDataException( "an Ogg page is cut short" );
					packet.AddRange( new ArraySegment<byte>( ogg, body, size ) );
					body += size;
					if ( size == 255 ) continue;
					result.Add( packet.ToArray() );
					packet.Clear();
				}
				at = body;
			}
			return result;
		}

		void ReadHeader( byte[] packet )
		{
			if ( packet.Length < 30 || packet[0] != 1 ) throw new InvalidDataException( "no Vorbis header" );
			Channels = packet[11];
			Rate = BitConverter.ToInt32( packet, 12 );
			sizes[0] = 1 << (packet[28] & 15);
			sizes[1] = 1 << (packet[28] >> 4);
			if ( Channels == 0 || Rate <= 0 || sizes[0] < 64 || sizes[1] < sizes[0] || sizes[1] > 8192 ) throw new InvalidDataException( "the Vorbis header makes no sense" );
			for ( int i = 0; i < 2; i++ ) transforms[i] = new Transform( sizes[i] );
		}

		static int Log( int value )
		{
			int bits = 0;
			for ( ; value > 0; value >>= 1 ) bits++;
			return bits;
		}

		void ReadSetup( byte[] packet )
		{
			if ( packet.Length < 8 || packet[0] != 5 ) throw new InvalidDataException( "no Vorbis setup" );
			var bits = new Bits { Data = packet, At = 7 * 8 };
			books = new Book[bits.Read( 8 ) + 1];
			for ( int i = 0; i < books.Length; i++ ) books[i] = ReadBook( ref bits );
			for ( int i = (int)bits.Read( 6 ) + 1; i > 0; i-- ) bits.Read( 16 );

			floors = new Floor[bits.Read( 6 ) + 1];
			for ( int i = 0; i < floors.Length; i++ ) floors[i] = ReadFloor( ref bits );

			residues = new Residue[bits.Read( 6 ) + 1];
			for ( int i = 0; i < residues.Length; i++ )
			{
				var residue = residues[i] = new Residue { Type = (int)bits.Read( 16 ), Begin = (int)bits.Read( 24 ), End = (int)bits.Read( 24 ), PartitionSize = (int)bits.Read( 24 ) + 1, Classes = (int)bits.Read( 6 ) + 1, ClassBook = (int)bits.Read( 8 ) };
				if ( residue.Type > 2 || residue.ClassBook >= books.Length ) throw new InvalidDataException( "a Vorbis residue isn't known" );
				var cascade = new int[residue.Classes];
				for ( int c = 0; c < cascade.Length; c++ )
				{
					cascade[c] = (int)bits.Read( 3 );
					if ( bits.Flag() ) cascade[c] |= (int)bits.Read( 5 ) << 3;
				}
				residue.Books = new int[residue.Classes][];
				for ( int c = 0; c < cascade.Length; c++ )
				{
					residue.Books[c] = new int[8];
					for ( int pass = 0; pass < 8; pass++ ) residue.Books[c][pass] = (cascade[c] >> pass & 1) != 0 ? Check( (int)bits.Read( 8 ), books.Length ) : -1;
				}
			}

			mappings = new Mapping[bits.Read( 6 ) + 1];
			for ( int i = 0; i < mappings.Length; i++ )
			{
				if ( bits.Read( 16 ) != 0 ) throw new InvalidDataException( "a Vorbis mapping isn't known" );
				var mapping = mappings[i] = new Mapping { Mux = new int[Channels] };
				int submaps = bits.Flag() ? (int)bits.Read( 4 ) + 1 : 1, steps = bits.Flag() ? (int)bits.Read( 8 ) + 1 : 0, wide = Log( Channels - 1 );
				mapping.Magnitude = new int[steps];
				mapping.Angle = new int[steps];
				for ( int s = 0; s < steps; s++ )
				{
					mapping.Magnitude[s] = Check( (int)bits.Read( wide ), Channels );
					mapping.Angle[s] = Check( (int)bits.Read( wide ), Channels );
				}
				bits.Read( 2 );
				if ( submaps > 1 ) for ( int c = 0; c < Channels; c++ ) mapping.Mux[c] = Check( (int)bits.Read( 4 ), submaps );
				mapping.Floors = new int[submaps];
				mapping.Residues = new int[submaps];
				for ( int s = 0; s < submaps; s++ )
				{
					bits.Read( 8 );
					mapping.Floors[s] = Check( (int)bits.Read( 8 ), floors.Length );
					mapping.Residues[s] = Check( (int)bits.Read( 8 ), residues.Length );
				}
			}

			modes = new (bool, int)[bits.Read( 6 ) + 1];
			for ( int i = 0; i < modes.Length; i++ )
			{
				bool longer = bits.Flag();
				bits.Read( 32 );
				modes[i] = (longer, Check( (int)bits.Read( 8 ), mappings.Length ));
			}
			if ( bits.Over ) throw new InvalidDataException( "the Vorbis setup is cut short" );
			tail = new float[Channels][];
			for ( int c = 0; c < Channels; c++ ) tail[c] = new float[sizes[1]];
		}

		static int Check( int value, int count ) => value < count ? value : throw new InvalidDataException( "the Vorbis setup points nowhere" );

		static Book ReadBook( ref Bits bits )
		{
			if ( bits.Read( 24 ) != 0x564342 ) throw new InvalidDataException( "a Vorbis codebook is broken" );
			var book = new Book { Dimensions = (int)bits.Read( 16 ), Entries = (int)bits.Read( 24 ) };
			var lengths = new byte[book.Entries];
			if ( bits.Flag() )
			{
				int length = (int)bits.Read( 5 ) + 1;
				for ( int at = 0; at < book.Entries; length++ )
				{
					int count = (int)bits.Read( Log( book.Entries - at ) );
					if ( at + count > book.Entries || length > 32 ) throw new InvalidDataException( "a Vorbis codebook is broken" );
					for ( int i = 0; i < count; i++ ) lengths[at++] = (byte)length;
				}
			}
			else
			{
				bool sparse = bits.Flag();
				for ( int i = 0; i < book.Entries; i++ ) if ( !sparse || bits.Flag() ) lengths[i] = (byte)(bits.Read( 5 ) + 1);
			}
			BuildTree( book, lengths );

			uint lookup = bits.Read( 4 );
			if ( lookup > 2 ) throw new InvalidDataException( "a Vorbis codebook isn't known" );
			if ( lookup == 0 ) return book;
			float lowest = Packed( bits.Read( 32 ) ), step = Packed( bits.Read( 32 ) );
			int wide = (int)bits.Read( 4 ) + 1;
			bool running = bits.Flag();
			int many = book.Entries * book.Dimensions;
			if ( lookup == 1 )
				for ( many = 1; Power( many + 1, book.Dimensions ) <= book.Entries; ) many++;
			var steps = new uint[many];
			for ( int i = 0; i < many; i++ ) steps[i] = bits.Read( wide );
			book.Values = new float[book.Entries * book.Dimensions];
			for ( int e = 0; e < book.Entries; e++ )
			{
				float last = 0;
				long divisor = 1;
				for ( int d = 0; d < book.Dimensions; d++ )
				{
					uint value = lookup == 1 ? steps[e / divisor % many] : steps[e * book.Dimensions + d];
					float v = value * step + lowest + last;
					if ( running ) last = v;
					book.Values[e * book.Dimensions + d] = v;
					divisor *= many;
				}
			}
			return book;
		}

		static long Power( long value, int times )
		{
			long result = 1;
			for ( int i = 0; i < times && result < int.MaxValue; i++ ) result *= value;
			return result;
		}

		static float Packed( uint value )
		{
			float mantissa = value & 0x1fffff;
			return ((value & 0x80000000) != 0 ? -mantissa : mantissa) * MathF.Pow( 2, (int)(value >> 21 & 0x3ff) - 788 );
		}

		static void BuildTree( Book book, byte[] lengths )
		{
			var tree = new List<int> { 0, 0 };
			var free = new uint[33];
			bool first = true;
			for ( int e = 0; e < lengths.Length; e++ )
			{
				int length = lengths[e];
				if ( length == 0 ) continue;
				// Each code is the lowest one still free, as the specification hands them out
				uint code;
				if ( first )
				{
					first = false;
					code = 0;
					for ( int i = 1; i <= length; i++ ) free[i] = 1u << 32 - i;
				}
				else
				{
					int z = length;
					while ( z > 0 && free[z] == 0 ) z--;
					if ( z == 0 ) throw new InvalidDataException( "a Vorbis codebook has too many codes" );
					code = free[z];
					free[z] = 0;
					for ( int y = length; y > z; y-- ) free[y] = code + (1u << 32 - y);
				}
				int node = 0;
				for ( int i = 0; i < length; i++ )
				{
					int side = node + (int)(code >> 31 - i & 1);
					if ( i == length - 1 ) tree[side] = ~e;
					else
					{
						if ( tree[side] <= 0 )
						{
							tree[side] = tree.Count;
							tree.Add( 0 );
							tree.Add( 0 );
						}
						node = tree[side];
					}
				}
			}
			book.Tree = tree.ToArray();
			book.Quick = new int[256];
			for ( int i = 0; i < 256; i++ )
			{
				int node = 0, length = 0;
				book.Quick[i] = -1;
				while ( length < 8 )
				{
					int next = book.Tree[node + (i >> length++ & 1)];
					if ( next < 0 ) book.Quick[i] = ~next * 32 + length;
					if ( next <= 0 ) break;
					node = next;
				}
			}
		}

		/// <returns>The entry, or -1 at the packet's end.</returns>
		static int Next( Book book, ref Bits bits )
		{
			int index = bits.At >> 3;
			if ( index + 1 < bits.Data.Length )
			{
				int quick = book.Quick[(bits.Data[index] | bits.Data[index + 1] << 8) >> (bits.At & 7) & 255];
				if ( quick >= 0 )
				{
					bits.At += quick & 31;
					return quick >> 5;
				}
			}
			for ( int node = 0; ; )
			{
				int next = book.Tree[node + (int)bits.Read( 1 )];
				if ( bits.Over || next == 0 ) return -1;
				if ( next < 0 ) return ~next;
				node = next;
			}
		}

		Floor ReadFloor( ref Bits bits )
		{
			if ( bits.Read( 16 ) != 1 ) throw new InvalidDataException( "a Vorbis floor isn't known" );
			var floor = new Floor { PartitionClass = new int[bits.Read( 5 )] };
			int classes = 0;
			for ( int i = 0; i < floor.PartitionClass.Length; i++ ) classes = Math.Max( classes, (floor.PartitionClass[i] = (int)bits.Read( 4 )) + 1 );
			floor.ClassDimensions = new int[classes];
			floor.ClassSubclasses = new int[classes];
			floor.ClassBook = new int[classes];
			floor.SubclassBooks = new int[classes][];
			for ( int c = 0; c < classes; c++ )
			{
				floor.ClassDimensions[c] = (int)bits.Read( 3 ) + 1;
				floor.ClassSubclasses[c] = (int)bits.Read( 2 );
				if ( floor.ClassSubclasses[c] > 0 ) floor.ClassBook[c] = Check( (int)bits.Read( 8 ), books.Length );
				floor.SubclassBooks[c] = new int[1 << floor.ClassSubclasses[c]];
				for ( int s = 0; s < floor.SubclassBooks[c].Length; s++ ) floor.SubclassBooks[c][s] = Check( (int)bits.Read( 8 ) - 1, books.Length );
			}
			floor.Multiplier = (int)bits.Read( 2 ) + 1;
			int range = (int)bits.Read( 4 );
			var x = new List<int> { 0, 1 << range };
			foreach ( int c in floor.PartitionClass )
				for ( int d = 0; d < floor.ClassDimensions[c]; d++ ) x.Add( (int)bits.Read( range ) );
			floor.X = x.ToArray();
			floor.Order = new int[x.Count];
			for ( int i = 0; i < x.Count; i++ ) floor.Order[i] = i;
			Array.Sort( x.ToArray(), floor.Order );
			floor.Low = new int[x.Count];
			floor.High = new int[x.Count];
			for ( int i = 2; i < x.Count; i++ )
			{
				int low = 0, high = 1;
				for ( int j = 0; j < i; j++ )
				{
					if ( x[j] < x[i] && x[j] > x[low] ) low = j;
					if ( x[j] > x[i] && x[j] < x[high] ) high = j;
				}
				floor.Low[i] = low;
				floor.High[i] = high;
			}
			return floor;
		}

		static readonly int[] Ranges = { 256, 128, 86, 64 };
		static readonly float[] Decibels = MakeDecibels();

		static float[] MakeDecibels()
		{
			// Even steps of the logarithm from the specification's first value up to 1
			var table = new float[256];
			for ( int i = 0; i < 256; i++ ) table[i] = (float)Math.Exp( Math.Log( 1.0649863e-07 ) * (255 - i) / 255 );
			return table;
		}

		/// <summary>The floor's heights at its points; null when the channel is silent.</summary>
		int[] ReadHeights( Floor floor, ref Bits bits )
		{
			if ( !bits.Flag() ) return null;
			var y = new int[floor.X.Length];
			int wide = Log( Ranges[floor.Multiplier - 1] - 1 );
			y[0] = (int)bits.Read( wide );
			y[1] = (int)bits.Read( wide );
			int at = 2;
			foreach ( int c in floor.PartitionClass )
			{
				int sub = floor.ClassSubclasses[c], value = 0;
				if ( sub > 0 && (value = Next( books[floor.ClassBook[c]], ref bits )) < 0 ) return null;
				for ( int d = 0; d < floor.ClassDimensions[c]; d++, at++ )
				{
					int book = floor.SubclassBooks[c][value & (1 << sub) - 1];
					value >>= sub;
					if ( book >= 0 && (y[at] = Next( books[book], ref bits )) < 0 ) return null;
				}
			}
			return bits.Over ? null : y;
		}

		static void ApplyFloor( Floor floor, int[] y, float[] spectrum, int count )
		{
			int range = Ranges[floor.Multiplier - 1];
			var used = new bool[y.Length];
			used[0] = used[1] = true;
			for ( int i = 2; i < y.Length; i++ )
			{
				int low = floor.Low[i], high = floor.High[i], value = y[i];
				int expected = Along( floor.X[low], y[low], floor.X[high], y[high], floor.X[i] );
				int above = range - expected, below = expected, room = 2 * Math.Min( above, below );
				if ( value == 0 )
				{
					y[i] = expected;
					continue;
				}
				used[low] = used[high] = used[i] = true;
				if ( value >= room ) y[i] = above > below ? value - below + expected : expected - value + above - 1;
				else y[i] = (value & 1) != 0 ? expected - (value + 1) / 2 : expected + value / 2;
			}

			int fromX = 0, fromY = y[0] * floor.Multiplier;
			for ( int i = 1; i < y.Length; i++ )
			{
				int point = floor.Order[i];
				if ( !used[point] ) continue;
				int toX = floor.X[point], toY = y[point] * floor.Multiplier;
				Line( fromX, fromY, toX, toY, spectrum, count );
				(fromX, fromY) = (toX, toY);
			}
			for ( int x = fromX; x < count; x++ ) spectrum[x] *= Decibels[Math.Clamp( fromY, 0, 255 )];
		}

		static int Along( int x0, int y0, int x1, int y1, int x )
		{
			int dy = y1 - y0, off = Math.Abs( dy ) * (x - x0) / (x1 - x0);
			return dy < 0 ? y0 - off : y0 + off;
		}

		static void Line( int x0, int y0, int x1, int y1, float[] spectrum, int count )
		{
			int dy = y1 - y0, dx = x1 - x0;
			if ( dx <= 0 ) return;
			int slope = dy / dx, rest = Math.Abs( dy ) - Math.Abs( slope * dx ), y = y0, error = 0, way = dy < 0 ? slope - 1 : slope + 1;
			for ( int x = x0; x < x1 && x < count; x++ )
			{
				if ( x > x0 )
				{
					error += rest;
					if ( error >= dx )
					{
						error -= dx;
						y += way;
					}
					else y += slope;
				}
				spectrum[x] *= Decibels[Math.Clamp( y, 0, 255 )];
			}
		}

		void ReadResidue( Residue residue, List<float[]> spectra, List<bool> silent, int half, ref Bits bits )
		{
			int channels = spectra.Count;
			if ( residue.Type == 2 )
			{
				// All channels in one, sample by sample
				if ( !silent.Contains( false ) ) return;
				var one = new float[half * channels];
				ReadPartitions( residue, new List<float[]> { one }, new List<bool> { false }, half * channels, 1, ref bits );
				for ( int i = 0, at = 0; i < half; i++ ) for ( int c = 0; c < channels; c++ ) spectra[c][i] = one[at++];
			}
			else ReadPartitions( residue, spectra, silent, half, residue.Type, ref bits );
		}

		void ReadPartitions( Residue residue, List<float[]> spectra, List<bool> silent, int length, int type, ref Bits bits )
		{
			int begin = Math.Min( residue.Begin, length ), end = Math.Min( residue.End, length ), size = residue.PartitionSize, partitions = (end - begin) / size;
			if ( partitions <= 0 ) return;
			var classBook = books[residue.ClassBook];
			int words = classBook.Dimensions;
			var classes = new int[spectra.Count][];
			for ( int c = 0; c < classes.Length; c++ ) classes[c] = new int[partitions + words];
			for ( int pass = 0; pass < 8; pass++ )
				for ( int p = 0; p < partitions; )
				{
					if ( pass == 0 )
						for ( int c = 0; c < spectra.Count; c++ )
						{
							if ( silent[c] ) continue;
							int word = Next( classBook, ref bits );
							if ( word < 0 ) return;
							for ( int i = words - 1; i >= 0; i-- )
							{
								classes[c][p + i] = word % residue.Classes;
								word /= residue.Classes;
							}
						}
					for ( int i = 0; i < words && p < partitions; i++, p++ )
						for ( int c = 0; c < spectra.Count; c++ )
						{
							if ( silent[c] ) continue;
							int number = residue.Books[classes[c][p]][pass];
							if ( number < 0 ) continue;
							var book = books[number];
							if ( book.Values == null ) throw new InvalidDataException( "a Vorbis residue has no values" );
							var into = spectra[c];
							int at = begin + p * size, wide = book.Dimensions;
							if ( type == 0 )
							{
								int step = size / wide;
								for ( int s = 0; s < step; s++ )
								{
									int entry = Next( book, ref bits );
									if ( entry < 0 ) return;
									for ( int d = 0; d < wide; d++ ) into[at + s + d * step] += book.Values[entry * wide + d];
								}
							}
							else
								for ( int s = 0; s < size; )
								{
									int entry = Next( book, ref bits );
									if ( entry < 0 ) return;
									for ( int d = 0; d < wide && s < size; d++, s++ ) into[at + s] += book.Values[entry * wide + d];
								}
						}
				}
		}

		/// <summary>One packet's samples, all channels in turn; null for the first, which only starts the overlap.</summary>
		float[] ReadAudio( byte[] packet )
		{
			var bits = new Bits { Data = packet };
			if ( packet.Length == 0 || bits.Flag() ) return null;
			int mode = (int)bits.Read( Log( modes.Length - 1 ) );
			if ( mode >= modes.Length ) return null;
			var (longer, number) = modes[mode];
			int size = sizes[longer ? 1 : 0], half = size / 2;
			bool before = !longer || bits.Flag(), after = !longer || bits.Flag();
			var mapping = mappings[number];

			var heights = new int[Channels][];
			var spectra = new float[Channels][];
			var silent = new bool[Channels];
			for ( int c = 0; c < Channels; c++ )
			{
				heights[c] = ReadHeights( floors[mapping.Floors[mapping.Mux[c]]], ref bits );
				spectra[c] = new float[half];
				silent[c] = heights[c] == null;
			}
			for ( int s = 0; s < mapping.Magnitude.Length; s++ )
				if ( !silent[mapping.Magnitude[s]] || !silent[mapping.Angle[s]] ) silent[mapping.Magnitude[s]] = silent[mapping.Angle[s]] = false;

			for ( int m = 0; m < mapping.Residues.Length; m++ )
			{
				var part = new List<float[]>();
				var quiet = new List<bool>();
				for ( int c = 0; c < Channels; c++ )
				{
					if ( mapping.Mux[c] != m ) continue;
					part.Add( spectra[c] );
					quiet.Add( silent[c] );
				}
				if ( part.Count > 0 ) ReadResidue( residues[mapping.Residues[m]], part, quiet, half, ref bits );
			}

			for ( int s = mapping.Magnitude.Length - 1; s >= 0; s-- )
			{
				float[] magnitude = spectra[mapping.Magnitude[s]], angle = spectra[mapping.Angle[s]];
				for ( int i = 0; i < half; i++ )
				{
					float m = magnitude[i], a = angle[i];
					if ( m > 0 )
					{
						if ( a > 0 ) angle[i] = m - a;
						else (magnitude[i], angle[i]) = (m + a, m);
					}
					else if ( a > 0 ) angle[i] = m + a;
					else (magnitude[i], angle[i]) = (m - a, m);
				}
			}

			// Windows of two lengths meet in the middle of the longer one
			int left = before ? size : sizes[0], right = after ? size : sizes[0];
			int leftStart = size / 4 - left / 4, rightStart = size * 3 / 4 - right / 4;
			int count = tailLength > 0 ? rightStart - leftStart : 0;
			var result = count > 0 ? new float[count * Channels] : null;
			for ( int c = 0; c < Channels; c++ )
			{
				if ( heights[c] != null ) ApplyFloor( floors[mapping.Floors[mapping.Mux[c]]], heights[c], spectra[c], half );
				else Array.Clear( spectra[c], 0, half );
				var wave = transforms[longer ? 1 : 0].Inverse( spectra[c] );
				var rise = transforms[left == sizes[1] ? 1 : 0].Window;
				var fall = transforms[right == sizes[1] ? 1 : 0].Window;
				if ( result != null )
					for ( int i = 0; i < count; i++ )
					{
						float value = wave[leftStart + i];
						if ( i < left / 2 ) value = value * rise[i] + (i < tailLength ? tail[c][i] : 0);
						result[i * Channels + c] = value;
					}
				for ( int i = 0; i < right / 2; i++ ) tail[c][i] = wave[rightStart + i] * fall[right / 2 - 1 - i];
			}
			tailLength = right / 2;
			return result;
		}

		/// <summary>The inverse cosine transform of one block length, by a Fourier transform a quarter as long.</summary>
		sealed class Transform
		{
			readonly int size;
			readonly float[] cos, sin, turnCos, turnSin;
			readonly int[] order;
			readonly float[] re, im, wave;

			/// <summary>The window's rising half.</summary>
			public readonly float[] Window;

			public Transform( int size )
			{
				this.size = size;
				int quarter = size / 4;
				cos = new float[quarter];
				sin = new float[quarter];
				turnCos = new float[quarter / 2];
				turnSin = new float[quarter / 2];
				order = new int[quarter];
				re = new float[quarter];
				im = new float[quarter];
				wave = new float[size];
				Window = new float[size / 2];
				int bits = Log( quarter ) - 1;
				for ( int i = 0; i < quarter; i++ )
				{
					double angle = 2 * Math.PI * (i + 0.125) / size;
					cos[i] = (float)Math.Cos( angle );
					sin[i] = (float)Math.Sin( angle );
					for ( int b = 0; b < bits; b++ ) if ( (i >> b & 1) != 0 ) order[i] |= 1 << bits - 1 - b;
				}
				for ( int i = 0; i < quarter / 2; i++ )
				{
					turnCos[i] = (float)Math.Cos( 2 * Math.PI * i / quarter );
					turnSin[i] = (float)Math.Sin( 2 * Math.PI * i / quarter );
				}
				for ( int i = 0; i < size / 2; i++ ) Window[i] = (float)Math.Sin( Math.PI / 2 * Math.Pow( Math.Sin( (i + 0.5) * Math.PI / size ), 2 ) );
			}

			/// <summary>The same array each time.</summary>
			public float[] Inverse( float[] spectrum )
			{
				int half = size / 2, quarter = size / 4, eighth = size / 8;
				for ( int k = 0; k < quarter; k++ )
				{
					float a = spectrum[k * 2], b = spectrum[half - 1 - k * 2];
					re[order[k]] = b * cos[k] - a * sin[k];
					im[order[k]] = b * sin[k] + a * cos[k];
				}
				for ( int length = 2; length <= quarter; length *= 2 )
				{
					int middle = length / 2, step = quarter / length;
					for ( int start = 0; start < quarter; start += length )
						for ( int i = 0; i < middle; i++ )
						{
							float c = turnCos[i * step], s = turnSin[i * step];
							int p = start + i, q = p + middle;
							float x = re[q] * c - im[q] * s, y = re[q] * s + im[q] * c;
							re[q] = re[p] - x;
							im[q] = im[p] - y;
							re[p] += x;
							im[p] += y;
						}
				}
				for ( int k = 0; k < eighth; k++ )
				{
					int a = eighth - 1 - k, b = eighth + k;
					float r0 = im[a] * sin[a] - re[a] * cos[a], i1 = im[a] * cos[a] + re[a] * sin[a];
					float r1 = im[b] * sin[b] - re[b] * cos[b], i0 = im[b] * cos[b] + re[b] * sin[b];
					wave[quarter + a * 2] = -r0;
					wave[quarter + a * 2 + 1] = -i0;
					wave[quarter + b * 2] = -r1;
					wave[quarter + b * 2 + 1] = -i1;
				}
				for ( int k = 0; k < quarter; k++ )
				{
					wave[k] = -wave[half - 1 - k];
					wave[size - 1 - k] = wave[half + k];
				}
				return wave;
			}
		}
	}
}
