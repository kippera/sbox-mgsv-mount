using System;
using System.Collections.Generic;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A Fox Engine sound-bank package (.sbp, magic "SBPL"): a Wwise bank ("bnk"), a small "sab" part and the streamed
	/// sounds ("stp"), back to back. Only the parts table is read here; the parts stay slices of the package bytes.
	/// </summary>
	public sealed class SoundPackage
	{
		public const uint Magic = 0x4C504253; // "SBPL"

		public readonly byte[] Data;
		public readonly Dictionary<string, (int Offset, int Size)> Parts = new Dictionary<string, (int, int)>();

		SoundPackage( byte[] data ) { Data = data; }

		/// <summary>Reads the parts table; a plain Wwise bank (no SBPL header) becomes a package with only "bnk".</summary>
		public static SoundPackage Read( byte[] data )
		{
			var package = new SoundPackage( data );
			if ( data.Length >= 8 && BitConverter.ToUInt32( data, 0 ) == Magic )
			{
				int count = data[4];
				for ( int i = 0; i < count; i++ )
				{
					int at = 8 + i * 12;
					if ( at + 12 > data.Length ) break;
					string ext = Encoding.ASCII.GetString( data, at, 4 ).TrimEnd( '\0' );
					uint offset = BitConverter.ToUInt32( data, at + 4 ), size = BitConverter.ToUInt32( data, at + 8 );
					if ( offset + (long)size > data.Length ) throw new InvalidOperationException( $"sbp part {ext} runs past the end" );
					package.Parts[ext] = ((int)offset, (int)size);
				}
			}
			else package.Parts["bnk"] = (0, data.Length);
			return package;
		}

		public bool TryGetPart( string ext, out int offset, out int size )
		{
			if ( Parts.TryGetValue( ext, out var part ) ) { offset = part.Offset; size = part.Size; return true; }
			offset = size = 0;
			return false;
		}
	}

	/// <summary>One Wwise object of a bank's HIRC chunk: its type and its body (after the id) as a slice of the package.</summary>
	public readonly struct WwiseObject
	{
		public readonly byte Type;
		public readonly int Body, Size;
		public WwiseObject( byte type, int body, int size ) { Type = type; Body = body; Size = size; }
	}

	/// <summary>
	/// A Wwise bank as the MGSV games ship it (bank version 88, Wwise 2013): its object hierarchy, its dialogue events
	/// (which pick a line by speaker and label) and where each sound's audio (a RIFF "wem") lives, in the bank's own
	/// DATA chunk or in the package's streamed "stp" part. Every id is <see cref="Fnv1Lower"/> of a name.
	/// </summary>
	public sealed class WwiseBank
	{
		public const byte SoundType = 2, RandomSequenceType = 5, SwitchType = 6, ActorMixerType = 7, LayerType = 9, DialogueEventType = 15;

		readonly byte[] data;
		public readonly Dictionary<uint, WwiseObject> Objects = new Dictionary<uint, WwiseObject>();
		readonly Dictionary<uint, (int Offset, int Size)> memoryWems = new Dictionary<uint, (int, int)>();
		readonly Dictionary<uint, int> streamedWems = new Dictionary<uint, int>();
		public uint Version { get; private set; }

		public byte[] Data => data;
		public int StreamedCount => streamedWems.Count;
		public int MemoryCount => memoryWems.Count;

		/// <summary>FNV-1 (multiply, then xor) 32-bit of the lower-cased name: how Wwise turns names into ids.</summary>
		public static uint Fnv1Lower( string name )
		{
			uint h = 2166136261;
			foreach ( char c in name.ToLowerInvariant() )
			{
				h *= 16777619;
				h ^= (byte)c;
			}
			return h;
		}

		public WwiseBank( SoundPackage package )
		{
			data = package.Data;
			if ( !package.TryGetPart( "bnk", out int bnk, out int bnkSize ) ) throw new InvalidOperationException( "no bnk part" );
			int end = bnk + bnkSize, p = bnk, dataChunk = -1, didx = -1, didxSize = 0;
			while ( p + 8 <= end )
			{
				string id = Encoding.ASCII.GetString( data, p, 4 );
				int size = (int)BitConverter.ToUInt32( data, p + 4 );
				int body = p + 8;
				if ( body + size > end ) break;
				if ( id == "BKHD" ) Version = BitConverter.ToUInt32( data, body );
				else if ( id == "DIDX" ) { didx = body; didxSize = size; }
				else if ( id == "DATA" ) dataChunk = body;
				else if ( id == "HIRC" ) ReadHierarchy( body, size );
				p = body + size;
			}
			if ( didx >= 0 && dataChunk >= 0 )
				for ( int i = 0; i + 12 <= didxSize; i += 12 )
					memoryWems[BitConverter.ToUInt32( data, didx + i )] = (dataChunk + (int)BitConverter.ToUInt32( data, didx + i + 4 ), (int)BitConverter.ToUInt32( data, didx + i + 8 ));

			// stp: "STP?", u16 count, u16 version; entries of (wem id, offset[, extra]) - 12 bytes in TPP (version 1), 8 in GZ (0)
			if ( package.TryGetPart( "stp", out int stp, out int stpSize ) && stpSize >= 8 )
			{
				int count = BitConverter.ToUInt16( data, stp + 4 ), version = BitConverter.ToUInt16( data, stp + 6 );
				int stride = version >= 1 ? 12 : 8;
				for ( int i = 0; i < count; i++ )
				{
					int at = stp + 8 + i * stride;
					if ( at + 8 > stp + stpSize ) break;
					uint wem = BitConverter.ToUInt32( data, at ), offset = BitConverter.ToUInt32( data, at + 4 );
					if ( offset + 8 <= stpSize ) streamedWems[wem] = stp + (int)offset;
				}
			}
		}

		void ReadHierarchy( int body, int size )
		{
			int end = body + size;
			uint count = BitConverter.ToUInt32( data, body );
			int p = body + 4;
			for ( uint i = 0; i < count && p + 9 <= end; i++ )
			{
				byte type = data[p];
				int objectSize = (int)BitConverter.ToUInt32( data, p + 1 );
				uint id = BitConverter.ToUInt32( data, p + 5 );
				if ( p + 5 + objectSize > end ) break;
				Objects[id] = new WwiseObject( type, p + 9, objectSize - 4 );
				p += 5 + objectSize;
			}
		}

		/// <summary>
		/// The audio node a dialogue event picks for an argument path (e.g. [speaker, label] hashes); 0 when none. A key the
		/// tree doesn't have falls back to its wildcard (0); with <paramref name="anyFirst"/> an unknown first key (the speaker)
		/// falls back to the first speaker that has the rest of the path, so a bank whose speaker names are unknown still speaks.
		/// </summary>
		public uint ResolveDialogue( uint eventId, uint[] path, bool anyFirst = false )
		{
			if ( !Objects.TryGetValue( eventId, out var ev ) || ev.Type != DialogueEventType ) return 0;
			int p = ev.Body, end = ev.Body + ev.Size;
			if ( p + 5 > end ) return 0;
			int depth = (int)BitConverter.ToUInt32( data, p + 1 );
			p += 5 + depth * 5; // probability u8, depth u32, then the argument ids (u32 each) and their group types (u8 each)
			if ( depth <= 0 || depth > 8 || p + 5 > end ) return 0;
			int treeSize = (int)BitConverter.ToUInt32( data, p );
			int nodes = p + 5, nodeCount = treeSize / 12;
			if ( nodes + treeSize > end || nodeCount == 0 ) return 0;
			return Walk( nodes, nodeCount, 0, 0, depth, path, anyFirst );
		}

		uint Walk( int nodes, int nodeCount, int index, int level, int depth, uint[] path, bool anyFirst )
		{
			uint value = BitConverter.ToUInt32( data, nodes + index * 12 + 4 );
			if ( level == depth ) return value;
			int first = (int)( value & 0xFFFF ), count = (int)( value >> 16 );
			if ( first + count > nodeCount ) return 0;
			uint want = level < path.Length ? path[level] : 0;
			int wildcard = -1;
			for ( int i = first; i < first + count; i++ )
			{
				uint key = BitConverter.ToUInt32( data, nodes + i * 12 );
				if ( key == want ) { uint found = Walk( nodes, nodeCount, i, level + 1, depth, path, anyFirst ); if ( found != 0 ) return found; }
				else if ( key == 0 ) wildcard = i;
			}
			if ( wildcard >= 0 ) { uint found = Walk( nodes, nodeCount, wildcard, level + 1, depth, path, anyFirst ); if ( found != 0 ) return found; }
			if ( anyFirst && level == 0 )
				for ( int i = first; i < first + count; i++ )
				{
					uint found = Walk( nodes, nodeCount, i, level + 1, depth, path, false );
					if ( found != 0 ) return found;
				}
			return 0;
		}

		/// <summary>
		/// The choices under an audio node, each as the wem ids it plays: a random/sequence container gives one choice per
		/// child (the variants the game picks between); a lone sound gives one. Nested containers are flattened per child.
		/// </summary>
		public List<List<uint>> Variants( uint node )
		{
			var result = new List<List<uint>>();
			if ( !Objects.TryGetValue( node, out var obj ) ) return result;
			if ( obj.Type == SoundType ) { var w = SoundWem( obj ); if ( w != 0 ) result.Add( new List<uint> { w } ); return result; }
			foreach ( var child in Children( obj ) )
			{
				var wems = new List<uint>();
				Collect( child, wems, 0 );
				if ( wems.Count > 0 ) result.Add( wems );
			}
			return result;
		}

		void Collect( uint node, List<uint> wems, int depth )
		{
			if ( depth > 8 || !Objects.TryGetValue( node, out var obj ) ) return;
			if ( obj.Type == SoundType ) { var w = SoundWem( obj ); if ( w != 0 && !wems.Contains( w ) ) wems.Add( w ); return; }
			foreach ( var child in Children( obj ) ) Collect( child, wems, depth + 1 );
		}

		/// <summary>A sound's source: its bank source data is plugin id (u32), stream type (u32), then the source (wem) id.</summary>
		uint SoundWem( WwiseObject sound ) => sound.Size >= 12 ? BitConverter.ToUInt32( data, sound.Body + 8 ) : 0;

		static bool IsNode( byte type ) => type == SoundType || type == RandomSequenceType || type == SwitchType || type == ActorMixerType || type == LayerType;

		/// <summary>
		/// A container's child list: the first u32 count whose ids that follow are all audio nodes of this bank. Child lists
		/// come after the node's parameters, whose length varies with what they hold, so the list is found rather than
		/// walked to; a node's own id or its parent's can't pose as one since a list must be wholly made of known nodes.
		/// </summary>
		List<uint> Children( WwiseObject obj )
		{
			var children = new List<uint>();
			int end = obj.Body + obj.Size;
			for ( int p = obj.Body; p + 8 <= end; p++ )
			{
				uint n = BitConverter.ToUInt32( data, p );
				if ( n < 1 || n > 600 || p + 4 + 4 * (long)n > end ) continue;
				bool all = true;
				for ( int i = 0; i < n && all; i++ )
					all = Objects.TryGetValue( BitConverter.ToUInt32( data, p + 4 + 4 * i ), out var c ) && IsNode( c.Type );
				if ( !all ) continue;
				for ( int i = 0; i < n; i++ ) children.Add( BitConverter.ToUInt32( data, p + 4 + 4 * i ) );
				return children;
			}
			return children;
		}

		/// <summary>Where a wem's RIFF starts and how long it is (from its RIFF header), or false when the bank lacks it.</summary>
		public bool TryGetWem( uint wem, out int offset, out int size )
		{
			if ( memoryWems.TryGetValue( wem, out var m ) ) { offset = m.Offset; size = m.Size; return true; }
			if ( streamedWems.TryGetValue( wem, out offset ) && offset + 8 <= data.Length && BitConverter.ToUInt32( data, offset ) == 0x46464952 )
			{
				size = (int)Math.Min( BitConverter.ToUInt32( data, offset + 4 ) + 8L, data.Length - offset );
				return true;
			}
			offset = size = 0;
			return false;
		}

		public byte[] ReadWem( uint wem )
		{
			if ( !TryGetWem( wem, out int offset, out int size ) ) return null;
			var copy = new byte[size];
			Buffer.BlockCopy( data, offset, copy, 0, size );
			return copy;
		}
	}

	/// <summary>A wem's RIFF/WAVE chunks: format, the LIST label the games keep, and the data.</summary>
	public sealed class WwiseRiff
	{
		public ushort Codec, Channels, BitsPerSample;
		public uint Rate;
		public int FmtOffset, FmtSize, DataOffset, DataSize;
		public string Label;
		public byte[] Bytes;

		public const ushort Pcm = 0x0001, Extensible = 0xFFFE, Vorbis = 0xFFFF;
		public bool IsPcm => Codec == Pcm || Codec == Extensible;

		public static WwiseRiff Read( byte[] wem )
		{
			if ( wem == null || wem.Length < 12 || BitConverter.ToUInt32( wem, 0 ) != 0x46464952 || BitConverter.ToUInt32( wem, 8 ) != 0x45564157 )
				throw new InvalidOperationException( "not a RIFF/WAVE wem" );
			var riff = new WwiseRiff { Bytes = wem, FmtOffset = -1, DataOffset = -1 };
			int end = (int)Math.Min( BitConverter.ToUInt32( wem, 4 ) + 8L, wem.Length ), p = 12;
			while ( p + 8 <= end )
			{
				string id = Encoding.ASCII.GetString( wem, p, 4 );
				int size = (int)BitConverter.ToUInt32( wem, p + 4 );
				int body = p + 8;
				if ( body + size > end ) size = end - body;
				if ( id == "fmt " && size >= 16 )
				{
					riff.FmtOffset = body; riff.FmtSize = size;
					riff.Codec = BitConverter.ToUInt16( wem, body );
					riff.Channels = BitConverter.ToUInt16( wem, body + 2 );
					riff.Rate = BitConverter.ToUInt32( wem, body + 4 );
					riff.BitsPerSample = BitConverter.ToUInt16( wem, body + 14 );
				}
				else if ( id == "data" ) { riff.DataOffset = body; riff.DataSize = size; }
				else if ( id == "LIST" && size > 16 )
				{
					int text = body + 16, stop = text;
					while ( stop < body + size && wem[stop] != 0 ) stop++;
					riff.Label = Encoding.ASCII.GetString( wem, text, stop - text );
				}
				p = body + size + ( size & 1 );
			}
			if ( riff.FmtOffset < 0 || riff.DataOffset < 0 ) throw new InvalidOperationException( "wem without fmt or data" );
			return riff;
		}
	}
}
