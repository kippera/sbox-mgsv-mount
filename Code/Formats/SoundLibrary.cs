using System;
using System.Collections.Generic;
using System.Text;

namespace FoxEngine.Formats
{
	/// <summary>One sound package (.sbp) the <see cref="SoundLibrary"/> may read from: its name and a way to read part of it.</summary>
	public sealed class SoundPackageSource
	{
		/// <summary>Path, or the archive hash in hex for an unnamed package; for messages.</summary>
		public string Name;

		/// <summary>Reads up to count bytes from offset (fewer at the end of the file).</summary>
		public Func<long, int, byte[]> ReadRange;
	}

	/// <summary>
	/// All of a game's sound banks as one: every bank's object hierarchy, and where every wem (Wwise audio file) lives across
	/// them. Survive's sounds often play audio kept in another bank (common_bank_01_add03's sounds use add01's and
	/// common_bank_01's media), so lookups are global: an object id finds the bank that holds it, a wem id the package
	/// slice that holds its bytes. Only the small parts are read up front (the parts table, each bank's header, hierarchy
	/// and media index, each streamed part's table); the audio itself is read a slice at a time when a sound is decoded,
	/// so the 100 MB banks never sit in memory. Engine-neutral; thread-safe once built.
	/// </summary>
	public sealed class SoundLibrary
	{
		sealed class Package
		{
			public SoundPackageSource Source;
			public WwiseBank Bank;
		}

		readonly List<Package> packages = new List<Package>();
		readonly Dictionary<uint, int> objectBank = new Dictionary<uint, int>();
		/// <summary>Objects more than one bank defines (each bank holds its own share of a container's children), all banks.</summary>
		readonly Dictionary<uint, List<int>> sharedObjects = new Dictionary<uint, List<int>>();
		readonly Dictionary<uint, int> eventBank = new Dictionary<uint, int>();
		/// <summary>Wem id to (package, absolute offset, size or -1 when it comes from a streamed part's table).</summary>
		readonly Dictionary<uint, (int Package, long Offset, int Size)> wems = new Dictionary<uint, (int, long, int)>();

		public readonly List<string> Problems = new List<string>();

		/// <summary>Packages read, banks with objects, objects, events, wems indexed; bytes of hierarchy held.</summary>
		public int PackageCount => packages.Count;
		public int ObjectCount => objectBank.Count;
		public int EventCount => eventBank.Count;
		public int WemCount => wems.Count;
		public long HierarchyBytes { get; private set; }
		public long BytesRead { get; private set; }

		/// <summary>Every package's bank, in the order read.</summary>
		public IEnumerable<WwiseBank> Banks { get { foreach ( var p in packages ) yield return p.Bank; } }

		/// <summary>The package names, in the order read.</summary>
		public IEnumerable<string> PackageNames { get { foreach ( var p in packages ) yield return p.Source.Name; } }

		/// <summary>
		/// Indexes <paramref name="sources"/> in order (first wins for a duplicate object or wem). A package that can't be
		/// read is skipped and noted in <see cref="Problems"/>.
		/// </summary>
		public static SoundLibrary Build( IEnumerable<SoundPackageSource> sources )
		{
			var library = new SoundLibrary();
			foreach ( var source in sources )
			{
				try { library.Add( source ); }
				catch ( Exception e ) when ( e is InvalidOperationException || e is ArgumentException || e is System.IO.IOException || e is IndexOutOfRangeException )
				{
					library.Problems.Add( $"{source.Name}: {e.Message}" );
				}
			}
			return library;
		}

		byte[] Read( SoundPackageSource source, long offset, int count )
		{
			var bytes = source.ReadRange( offset, count ) ?? Array.Empty<byte>();
			BytesRead += bytes.Length;
			return bytes;
		}

		void Add( SoundPackageSource source )
		{
			var head = Read( source, 0, 8 + 12 * 8 );
			var parts = new Dictionary<string, (long Offset, long Size)>();
			if ( head.Length >= 8 && BitConverter.ToUInt32( head, 0 ) == SoundPackage.Magic )
			{
				int count = head[4];
				if ( 8 + 12 * count > head.Length ) head = Read( source, 0, 8 + 12 * count );
				for ( int i = 0; i < count; i++ )
				{
					int at = 8 + i * 12;
					if ( at + 12 > head.Length ) break;
					string ext = Encoding.ASCII.GetString( head, at, 4 ).TrimEnd( '\0' );
					uint offset = BitConverter.ToUInt32( head, at + 4 ), size = BitConverter.ToUInt32( head, at + 8 );
					if ( size > 0 ) parts[ext] = (offset, size);
				}
			}
			else if ( head.Length >= 4 && Encoding.ASCII.GetString( head, 0, 4 ) == "BKHD" ) parts["bnk"] = (0, long.MaxValue);
			else throw new InvalidOperationException( "not a sound package" );

			int index = packages.Count;
			var package = new Package { Source = source };
			uint version = 0, bankId = 0;
			byte[] hirc = null;
			long dataChunk = -1;
			byte[] didx = null;
			if ( parts.TryGetValue( "bnk", out var bnk ) )
			{
				long p = bnk.Offset, end = bnk.Size == long.MaxValue ? long.MaxValue : bnk.Offset + bnk.Size;
				while ( p + 8 <= end )
				{
					var header = Read( source, p, 8 );
					if ( header.Length < 8 ) break;
					string id = Encoding.ASCII.GetString( header, 0, 4 );
					uint size = BitConverter.ToUInt32( header, 4 );
					long body = p + 8;
					if ( body + size > end ) break;
					if ( id == "BKHD" && size >= 8 )
					{
						var bkhd = Read( source, body, 8 );
						version = BitConverter.ToUInt32( bkhd, 0 );
						bankId = BitConverter.ToUInt32( bkhd, 4 );
					}
					else if ( id == "DIDX" ) didx = Read( source, body, (int)size );
					else if ( id == "DATA" ) dataChunk = body;
					else if ( id == "HIRC" ) hirc = Read( source, body, (int)size );
					p = body + size;
				}
			}
			package.Bank = WwiseBank.FromHierarchy( hirc, version, bankId );
			package.Bank.TypeOf = TypeOf;
			HierarchyBytes += hirc?.Length ?? 0;
			packages.Add( package );

			foreach ( var pair in package.Bank.Objects )
			{
				if ( !objectBank.TryGetValue( pair.Key, out int first ) ) objectBank[pair.Key] = index;
				else
				{
					if ( !sharedObjects.TryGetValue( pair.Key, out var all ) ) sharedObjects[pair.Key] = all = new List<int> { first };
					all.Add( index );
				}
				if ( pair.Value.Type == WwiseBank.EventType && !eventBank.ContainsKey( pair.Key ) ) eventBank[pair.Key] = index;
			}

			// Streamed media first: a prefetched sound also has its first part in DIDX, but only the stp copy is whole
			if ( parts.TryGetValue( "stp", out var stp ) && stp.Size >= 8 )
			{
				var table = Read( source, stp.Offset, 8 );
				int count = BitConverter.ToUInt16( table, 4 ), stride = WwiseBank.StreamTableStride( BitConverter.ToUInt16( table, 6 ) );
				var entries = Read( source, stp.Offset + 8, count * stride );
				for ( int i = 0; i + 8 <= entries.Length && i / stride < count; i += stride )
				{
					uint wem = BitConverter.ToUInt32( entries, i ), offset = BitConverter.ToUInt32( entries, i + 4 );
					if ( offset + 8 > stp.Size ) continue;
					if ( !wems.TryGetValue( wem, out var known ) || known.Size >= 0 ) wems[wem] = (index, stp.Offset + offset, -1);
				}
			}
			if ( didx != null && dataChunk >= 0 )
				for ( int i = 0; i + 12 <= didx.Length; i += 12 )
				{
					uint wem = BitConverter.ToUInt32( didx, i );
					if ( !wems.ContainsKey( wem ) ) wems[wem] = (index, dataChunk + BitConverter.ToUInt32( didx, i + 4 ), (int)BitConverter.ToUInt32( didx, i + 8 ));
				}
		}

		byte TypeOf( uint id ) => objectBank.TryGetValue( id, out int b ) && packages[b].Bank.Objects.TryGetValue( id, out var o ) ? o.Type : (byte)0;

		/// <summary>The bank holding an object (any type), and the object.</summary>
		public bool TryGetObject( uint id, out WwiseBank bank, out WwiseObject obj )
		{
			if ( objectBank.TryGetValue( id, out int b ) && packages[b].Bank.Objects.TryGetValue( id, out obj ) ) { bank = packages[b].Bank; return true; }
			bank = null;
			obj = default;
			return false;
		}

		/// <summary>
		/// Every bank's definition of an object: Wwise splits a container across the banks that hold its children, each
		/// listing only its own children and cases, so a container's full set is the union of its definitions.
		/// </summary>
		public List<(WwiseBank Bank, WwiseObject Object)> Definitions( uint id )
		{
			var result = new List<(WwiseBank, WwiseObject)>();
			if ( sharedObjects.TryGetValue( id, out var all ) )
			{
				foreach ( int b in all )
					if ( packages[b].Bank.Objects.TryGetValue( id, out var o ) ) result.Add( (packages[b].Bank, o) );
			}
			else if ( TryGetObject( id, out var bank, out var obj ) ) result.Add( (bank, obj) );
			return result;
		}

		/// <summary>Objects defined by more than one bank.</summary>
		public int SharedCount => sharedObjects.Count;

		/// <summary>True when some bank holds the event.</summary>
		public bool HasEvent( uint id ) => eventBank.ContainsKey( id );

		/// <summary>The name of the package holding an object, for messages.</summary>
		public string PackageOf( uint id ) => objectBank.TryGetValue( id, out int b ) ? packages[b].Source.Name : null;

		/// <summary>Every event id of every bank.</summary>
		public IEnumerable<uint> Events => eventBank.Keys;

		/// <summary>True when the wem's bytes are in some package.</summary>
		public bool HasWem( uint wem ) => wems.ContainsKey( wem );

		/// <summary>A wem's whole RIFF file, read from its package; null when no package has it or its header is broken.</summary>
		public byte[] ReadWem( uint wem )
		{
			if ( !wems.TryGetValue( wem, out var at ) ) return null;
			var source = packages[at.Package].Source;
			int size = at.Size;
			if ( size < 0 )
			{
				var header = source.ReadRange( at.Offset, 8 );
				if ( header == null || header.Length < 8 || BitConverter.ToUInt32( header, 0 ) != 0x46464952 ) return null;
				size = (int)Math.Min( BitConverter.ToUInt32( header, 4 ) + 8L, int.MaxValue );
			}
			var bytes = source.ReadRange( at.Offset, size );
			return bytes != null && bytes.Length == size ? bytes : null;
		}
	}
}
