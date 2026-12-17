using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Keeps the most recently read unpacked packages, so reading a model and then its textures from the same package
	/// unpacks it once. Bounded by a package count and a byte total; the least recently used package goes first.
	/// Safe from several threads. Two threads that miss on the same package at once both load it; the second result
	/// replaces the first, which costs time but never correctness.
	/// </summary>
	internal sealed class PackageBufferCache
	{
		sealed class Item
		{
			public PackageInfo Package;
			public byte[] Data;
		}

		readonly int maxCount;
		readonly long maxBytes;
		readonly object gate = new object();
		readonly LinkedList<Item> order = new LinkedList<Item>(); // most recent first
		readonly Dictionary<PackageInfo, LinkedListNode<Item>> items = new Dictionary<PackageInfo, LinkedListNode<Item>>();
		long bytes;

		public PackageBufferCache( int maxCount, long maxBytes )
		{
			this.maxCount = Math.Max( 1, maxCount );
			this.maxBytes = Math.Max( 1, maxBytes );
		}

		/// <summary>The cached data for <paramref name="package"/>, or what <paramref name="load"/> returns (then cached). <paramref name="load"/> runs outside the lock.</summary>
		public byte[] Get( PackageInfo package, Func<PackageInfo, byte[]> load )
		{
			lock ( gate )
			{
				if ( items.TryGetValue( package, out var node ) )
				{
					order.Remove( node );
					order.AddFirst( node );
					return node.Value.Data;
				}
			}

			var data = load( package );

			lock ( gate )
			{
				if ( items.TryGetValue( package, out var existing ) )
				{
					bytes -= existing.Value.Data.Length;
					order.Remove( existing );
					items.Remove( package );
				}

				items.Add( package, order.AddFirst( new Item { Package = package, Data = data } ) );
				bytes += data.Length;

				// Always keep the newest, even when it alone is over the byte limit.
				while ( order.Count > 1 && (order.Count > maxCount || bytes > maxBytes) )
				{
					var last = order.Last;
					order.RemoveLast();
					items.Remove( last.Value.Package );
					bytes -= last.Value.Data.Length;
				}
			}
			return data;
		}

		/// <summary>Drops everything.</summary>
		public void Clear()
		{
			lock ( gate )
			{
				order.Clear();
				items.Clear();
				bytes = 0;
			}
		}
	}
}
