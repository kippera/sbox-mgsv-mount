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
					if ( size == 0 ) continue;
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
	/// A Wwise bank as the Fox Engine games ship it: The Phantom Pain and Ground Zeroes use bank version 88 (Wwise 2013),
	/// Survive version 118 (Wwise 2016). Holds the object hierarchy (events, actions, sounds and the containers between
	/// them), the dialogue events (which pick a line by speaker and label) and, when built from a whole package, where each
	/// sound's audio (a RIFF "wem") lives: the bank's own DATA chunk or the package's streamed "stp" part. Survive's sounds
	/// often keep their audio in another bank (see <see cref="SoundLibrary"/>). Every id is <see cref="Fnv1Lower"/> of a name.
	/// </summary>
	public sealed class WwiseBank
	{
		/// <summary>Wwise's feedback (controller rumble) node, a v88 container child with no sound of its own.</summary>
		public const byte FeedbackNodeType = 17;

		public const byte ActionType = 3, EventType = 4, SoundType = 2, RandomSequenceType = 5, SwitchType = 6, ActorMixerType = 7, LayerType = 9, DialogueEventType = 15;

		/// <summary>The play action's type (u16): "play" (0x03) on the object it targets (0x04).</summary>
		public const ushort PlayAction = 0x0403;

		/// <summary>From this bank version on a sound's stream type is one byte, so its source id sits at +5 rather than +8.</summary>
		public const uint ShortStreamTypeVersion = 112;

		readonly byte[] data;
		public readonly Dictionary<uint, WwiseObject> Objects = new Dictionary<uint, WwiseObject>();
		readonly Dictionary<uint, (int Offset, int Size)> memoryWems = new Dictionary<uint, (int, int)>();
		readonly Dictionary<uint, int> streamedWems = new Dictionary<uint, int>();
		public uint Version { get; private set; }

		/// <summary>The bank's own id (<see cref="Fnv1Lower"/> of its name), from its header.</summary>
		public uint BankId { get; private set; }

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

		WwiseBank( byte[] data, uint version, uint bankId )
		{
			this.data = data;
			Version = version;
			BankId = bankId;
		}

		/// <summary>
		/// A bank from its hierarchy alone: the HIRC chunk's body, its version and id (the media is found elsewhere,
		/// <see cref="SoundLibrary"/>). <paramref name="hirc"/> may be null or empty (a bank with no objects).
		/// </summary>
		public static WwiseBank FromHierarchy( byte[] hirc, uint version, uint bankId )
		{
			var bank = new WwiseBank( hirc ?? Array.Empty<byte>(), version, bankId );
			if ( bank.data.Length >= 4 ) bank.ReadHierarchy( 0, bank.data.Length );
			return bank;
		}

		/// <summary>
		/// A whole package's bank. A package with no "bnk" part (Survive's 16-byte stubs) gives an empty bank; its
		/// "stp" part, when there is one, is still indexed.
		/// </summary>
		public WwiseBank( SoundPackage package )
		{
			data = package.Data;
			int dataChunk = -1, didx = -1, didxSize = 0;
			if ( package.TryGetPart( "bnk", out int bnk, out int bnkSize ) )
			{
				int end = bnk + bnkSize, p = bnk;
				while ( p + 8 <= end )
				{
					string id = Encoding.ASCII.GetString( data, p, 4 );
					int size = (int)BitConverter.ToUInt32( data, p + 4 );
					int body = p + 8;
					if ( size < 0 || body + size > end ) break;
					if ( id == "BKHD" && size >= 8 ) { Version = BitConverter.ToUInt32( data, body ); BankId = BitConverter.ToUInt32( data, body + 4 ); }
					else if ( id == "DIDX" ) { didx = body; didxSize = size; }
					else if ( id == "DATA" ) dataChunk = body;
					else if ( id == "HIRC" ) ReadHierarchy( body, size );
					p = body + size;
				}
			}
			if ( didx >= 0 && dataChunk >= 0 )
				for ( int i = 0; i + 12 <= didxSize; i += 12 )
					memoryWems[BitConverter.ToUInt32( data, didx + i )] = (dataChunk + (int)BitConverter.ToUInt32( data, didx + i + 4 ), (int)BitConverter.ToUInt32( data, didx + i + 8 ));

			// stp: "STP?", u16 count, u16 version; entries of (wem id, offset[, extra]) - 12 bytes in TPP (version 1), 8 in GZ (0)
			if ( package.TryGetPart( "stp", out int stp, out int stpSize ) && stpSize >= 8 )
			{
				int count = BitConverter.ToUInt16( data, stp + 4 ), version = BitConverter.ToUInt16( data, stp + 6 );
				int stride = StreamTableStride( version );
				for ( int i = 0; i < count; i++ )
				{
					int at = stp + 8 + i * stride;
					if ( at + 8 > stp + stpSize ) break;
					uint wem = BitConverter.ToUInt32( data, at ), offset = BitConverter.ToUInt32( data, at + 4 );
					if ( offset + 8 <= stpSize ) streamedWems[wem] = stp + (int)offset;
				}
			}
		}

		/// <summary>Bytes per entry of an "stp" part's table: 12 from version 1 (TPP, Survive), 8 before (GZ).</summary>
		public static int StreamTableStride( int version ) => version >= 1 ? 12 : 8;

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
				if ( objectSize < 4 || p + 5 + objectSize > end ) break;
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

		/// <summary>A sound's source (wem) id; 0 when the object is too short to hold one.</summary>
		uint SoundWem( WwiseObject sound ) => TryGetSource( sound, out _, out _, out uint wem ) ? wem : 0;

		/// <summary>
		/// A sound object's source: its codec plugin id (0x10001 PCM, 0x20001 IMA ADPCM, 0x40001 Vorbis; others are
		/// source plugins with no file), its stream type (0 in memory, 1 prefetched, 2 streamed) and its source (wem) id.
		/// Version 88 stores the stream type as a u32 (source id at +8), version 118 as one byte (source id at +5).
		/// </summary>
		public bool TryGetSource( WwiseObject sound, out uint plugin, out int streamType, out uint wem )
		{
			plugin = 0; streamType = 0; wem = 0;
			if ( sound.Type != SoundType ) return false;
			bool shortType = Version >= ShortStreamTypeVersion;
			if ( sound.Size < ( shortType ? 9 : 12 ) ) return false;
			plugin = BitConverter.ToUInt32( data, sound.Body );
			streamType = shortType ? data[sound.Body + 4] : (int)BitConverter.ToUInt32( data, sound.Body + 4 );
			wem = BitConverter.ToUInt32( data, sound.Body + ( shortType ? 5 : 8 ) );
			return true;
		}

		/// <summary>The codec plugins whose sources are wem files the mount can decode (PCM, IMA ADPCM, Vorbis).</summary>
		public static bool IsFilePlugin( uint plugin ) => plugin == 0x10001 || plugin == 0x20001 || plugin == 0x40001;

		static bool IsNode( byte type ) => type == SoundType || type == RandomSequenceType || type == SwitchType || type == ActorMixerType || type == LayerType;

		/// <summary>Resolves child ids for <see cref="Children"/>: by default this bank's own objects.</summary>
		public Func<uint, byte> TypeOf;

		byte NodeType( uint id )
		{
			if ( Objects.TryGetValue( id, out var o ) ) return o.Type;
			return TypeOf != null ? TypeOf( id ) : (byte)0;
		}

		/// <summary>
		/// A container's child list. Child lists come after the node's parameters, whose length varies with what they hold,
		/// so the list is found rather than walked to: in Survive's banks (v118) the first count whose ids are audio nodes
		/// (no actor-mixer posing as a child: that is a parent) and whose container layout after it ends the object exactly
		/// (<see cref="Plausible"/>), else, for a switch or random/sequence container, such a count of any ids (children
		/// in banks the library doesn't index, or none: v118 splits a container across banks, each listing only its own
		/// children); in the MGSV banks (v88) <see cref="LegacyChildren"/>.
		/// </summary>
		public List<uint> Children( WwiseObject obj ) => Children( obj, out _ );

		/// <summary>The child list, and where its count sits in <see cref="Data"/> (-1 when there is none).</summary>
		public List<uint> Children( WwiseObject obj, out int at )
		{
			at = -1;
			int end = obj.Body + obj.Size;
			if ( Version < ShortStreamTypeVersion ) return LegacyChildren( obj, out at );
			// Children all known audio nodes first; then, for the containers whose layout after the list proves its place,
			// children this library hasn't indexed (they live in banks it leaves out)
			for ( int pass = 0; pass < 2; pass++ )
			{
				if ( pass == 1 && obj.Type != SwitchType && obj.Type != RandomSequenceType ) break;
				for ( int p = obj.Body; p + 4 <= end; p++ )
				{
					var children = ChildrenAt( obj, p, pass == 1 );
					if ( children == null || !Plausible( obj, p, children ) ) continue;
					at = p;
					return children;
				}
			}
			return new List<uint>();
		}

		/// <summary>
		/// The MGSV banks' (v88) child list, found as the mount always has: the first count of 1-600 ids that are all audio
		/// nodes of this bank (their containers keep their children in the one bank, and the voice banks rely on this). A
		/// feedback node (<see cref="FeedbackNodeType"/>: the controller rumble TPP's footstep switches hold beside their
		/// sounds) counts as a child too; nothing plays it.
		/// </summary>
		List<uint> LegacyChildren( WwiseObject obj, out int at )
		{
			at = -1;
			var children = new List<uint>();
			int end = obj.Body + obj.Size;
			for ( int p = obj.Body; p + 8 <= end; p++ )
			{
				uint n = BitConverter.ToUInt32( data, p );
				if ( n < 1 || n > 600 || p + 4 + 4 * (long)n > end ) continue;
				bool all = true;
				for ( int i = 0; i < n && all; i++ )
					all = Objects.TryGetValue( BitConverter.ToUInt32( data, p + 4 + 4 * i ), out var c ) && ( IsNode( c.Type ) || c.Type == FeedbackNodeType );
				if ( !all ) continue;
				for ( int i = 0; i < n; i++ ) children.Add( BitConverter.ToUInt32( data, p + 4 + 4 * i ) );
				at = p;
				return children;
			}
			return children;
		}

		/// <summary>The ids at <paramref name="p"/> when they read as a child list of <paramref name="obj"/>: a count, then that many audio nodes.</summary>
		List<uint> ChildrenAt( WwiseObject obj, int p, bool anyIds )
		{
			int end = obj.Body + obj.Size;
			uint n = BitConverter.ToUInt32( data, p );
			// An empty list only where the layout after it proves the place (a split container's share with no children of its own)
			bool exact = obj.Type == SwitchType || obj.Type == RandomSequenceType;
			if ( n < ( exact ? 0u : 1u ) || n > 2000 || p + 4 + 4 * (long)n > end ) return null;
			// Only actor-mixers hold actor-mixers: a container's own parent (often an actor-mixer, often in another bank) can't pose as a child
			bool mixer = obj.Type == ActorMixerType;
			for ( int i = 0; i < n; i++ )
			{
				uint id = BitConverter.ToUInt32( data, p + 4 + 4 * i );
				if ( id == 0 ) return null;
				if ( anyIds ) continue;
				byte type = NodeType( id );
				if ( !IsNode( type ) || ( type == ActorMixerType && !mixer ) ) return null;
			}
			var children = new List<uint>( (int)n );
			for ( int i = 0; i < n; i++ ) children.Add( BitConverter.ToUInt32( data, p + 4 + 4 * i ) );
			return children;
		}

		/// <summary>
		/// What follows a candidate child list must fit its container's layout: a switch's group type byte before it and its
		/// cases after it, a random/sequence container's playlist after it. Not that the cases name only the listed children:
		/// a bank lists only the children it holds itself, while the cases also name nodes other banks add (Survive's
		/// footstep switches gain the wanderers' cases from their own banks).
		/// </summary>
		bool Plausible( WwiseObject obj, int at, List<uint> children )
		{
			int end = obj.Body + obj.Size, p = at + 4 + 4 * children.Count;
			if ( obj.Type == SwitchType )
			{
				if ( at - 10 < obj.Body || data[at - 10] > 1 || p + 4 > end ) return false;
				uint count = BitConverter.ToUInt32( data, p );
				if ( count > 4096 ) return false;
				p += 4;
				for ( uint i = 0; i < count; i++ )
				{
					if ( p + 8 > end ) return false;
					uint n = BitConverter.ToUInt32( data, p + 4 );
					p += 8;
					if ( n > 2000 || p + 4L * n > end ) return false;
					p += 4 * (int)n;
				}
				// Then the per-node switch parameters (u32 count, 14 bytes each), which end the object
				if ( p + 4 > end ) return false;
				return p + 4 + 14L * BitConverter.ToUInt32( data, p ) == end;
			}
			if ( obj.Type == RandomSequenceType )
			{
				// The playlist ends the object
				if ( p + 2 > end ) return false;
				return p + 2 + 8L * BitConverter.ToUInt16( data, p ) == end;
			}
			return true;
		}

		/// <summary>An event's action ids (an event body is a u32 count and that many ids).</summary>
		public List<uint> EventActions( WwiseObject ev )
		{
			var actions = new List<uint>();
			if ( ev.Type != EventType || ev.Size < 4 ) return actions;
			// v88/v118: u32 count; later versions (not shipped by these games) use a u8 count
			uint n = BitConverter.ToUInt32( data, ev.Body );
			if ( 4 + 4 * (long)n > ev.Size ) return actions;
			for ( int i = 0; i < n; i++ ) actions.Add( BitConverter.ToUInt32( data, ev.Body + 4 + 4 * i ) );
			return actions;
		}

		/// <summary>An action's type (u16: e.g. <see cref="PlayAction"/>) and the object it targets.</summary>
		public bool TryGetAction( WwiseObject action, out ushort type, out uint target )
		{
			type = 0; target = 0;
			if ( action.Type != ActionType || action.Size < 6 ) return false;
			type = BitConverter.ToUInt16( data, action.Body );
			target = BitConverter.ToUInt32( data, action.Body + 2 );
			return true;
		}

		/// <summary>
		/// A random/sequence container's play mode and playlist. Before its child list come loop u16, loop min/max u16,
		/// three transition floats, avoid-repeat u16, transition mode u8, random mode u8, mode u8 (0 random, 1 sequence) and
		/// flags u8; after it the playlist: u16 count, then (child id u32, weight s32). Checked on v118 (4,522 of 4,555
		/// playlists match their children).
		/// </summary>
		public bool TryGetPlaylist( WwiseObject container, out bool sequence, out List<(uint Id, int Weight)> playlist ) =>
			TryGetPlaylist( container, out sequence, out _, out playlist );

		/// <summary>
		/// As above, plus whether the container plays its whole playlist each time (continuous: the flags byte's bit 3, as
		/// footsteps play a heel and a toe) rather than one entry per play (step).
		/// </summary>
		public bool TryGetPlaylist( WwiseObject container, out bool sequence, out bool continuous, out List<(uint Id, int Weight)> playlist )
		{
			sequence = false;
			continuous = false;
			playlist = new List<(uint, int)>();
			if ( container.Type != RandomSequenceType ) return false;
			var children = Children( container, out int at );
			if ( at < 0 ) return false;
			if ( at - 2 >= container.Body ) sequence = data[at - 2] == 1;
			if ( at - 1 >= container.Body ) continuous = ( data[at - 1] & 0x08 ) != 0;
			int p = at + 4 + 4 * children.Count, end = container.Body + container.Size;
			if ( p + 2 > end ) return true;
			int count = BitConverter.ToUInt16( data, p );
			p += 2;
			for ( int i = 0; i < count && p + 8 <= end; i++, p += 8 )
				playlist.Add( (BitConverter.ToUInt32( data, p ), BitConverter.ToInt32( data, p + 4 )) );
			return true;
		}

		/// <summary>
		/// A switch container's group (a switch group, or a state group when <paramref name="state"/>), its default value and
		/// its cases (value to the nodes it plays). The 10 bytes before the child list are: group type u8, group id u32,
		/// default value u32, continuous validation u8; after the children: u32 case count, then (value u32, u32 n, n ids).
		/// </summary>
		public bool TryGetSwitch( WwiseObject container, out bool state, out uint group, out uint defaultValue, out Dictionary<uint, List<uint>> cases )
		{
			state = false; group = 0; defaultValue = 0;
			cases = new Dictionary<uint, List<uint>>();
			if ( container.Type != SwitchType ) return false;
			var children = Children( container, out int at );
			if ( at < 0 || at - 10 < container.Body ) return false;
			state = data[at - 10] == 1;
			group = BitConverter.ToUInt32( data, at - 9 );
			defaultValue = BitConverter.ToUInt32( data, at - 5 );
			int p = at + 4 + 4 * children.Count, end = container.Body + container.Size;
			if ( p + 4 > end ) return true;
			uint count = BitConverter.ToUInt32( data, p );
			p += 4;
			for ( uint i = 0; i < count && p + 8 <= end; i++ )
			{
				uint value = BitConverter.ToUInt32( data, p );
				int n = (int)BitConverter.ToUInt32( data, p + 4 );
				p += 8;
				if ( n < 0 || p + 4L * n > end ) break;
				var nodes = new List<uint>( n );
				for ( int k = 0; k < n; k++ ) nodes.Add( BitConverter.ToUInt32( data, p + 4 * k ) );
				p += 4 * n;
				cases[value] = nodes;
			}
			return true;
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
		public ushort Codec, Channels, BitsPerSample, BlockAlign;
		public uint Rate;
		public int FmtOffset, FmtSize, DataOffset, DataSize;
		public string Label;
		public byte[] Bytes;

		public const ushort Pcm = 0x0001, ImaAdpcm = 0x0002, Extensible = 0xFFFE, Vorbis = 0xFFFF;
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
					riff.BlockAlign = BitConverter.ToUInt16( wem, body + 12 );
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
