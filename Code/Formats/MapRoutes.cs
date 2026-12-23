using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>Something a soldier stops for at a point of his route.</summary>
	public struct MapRouteStop
	{
		public float Seconds;

		/// <summary>He stays for good.</summary>
		public bool Forever;

		/// <summary>The way he faces, in s&amp;box degrees (0 is +X, 90 is +Y).</summary>
		public float Yaw;

		/// <summary>He works the searchlight he stands at.</summary>
		public bool Searchlight;

		/// <summary>What he shines it on, one after the other, round and round, and how long on each; null when it only points his way.</summary>
		public List<MapSweepPoint> Sweep;
	}

	/// <summary>A place a searchlight dwells on as it sweeps.</summary>
	public struct MapSweepPoint
	{
		/// <summary>In s&amp;box space, about a foot above the ground.</summary>
		public Vector3 Position;
		public float Seconds;
	}

	/// <summary>One point of a route.</summary>
	public sealed class MapRouteNode
	{
		/// <summary>In s&amp;box space, about a foot above the ground.</summary>
		public Vector3 Position;

		/// <summary>What he does on reaching it, in turn; empty when he walks on.</summary>
		public readonly List<MapRouteStop> Stops = new List<MapRouteStop>();

		/// <summary>He runs from here to the next point instead of walking.</summary>
		public bool Run;
	}

	/// <summary>
	/// Where soldiers walk (.frt, Ground Zeroes' version 2 and The Phantom Pain's 3): routes by the StrCode32 of their name, each a string of points
	/// with what to do on the way to the next ("edge") and on reaching it ("node").
	/// <para>
	/// "ROUT", u16 version, u16 routes; at 0x10 the origin; at 0x20 where the ids, routes, points, event tables and events
	/// start, and the file's size. A route is 16 bytes: where its points, event table and events are, from itself, and how
	/// many. A point is x, y, z in 22, 20 and 22 bits, in 1/1024 m from the origin. Its table entry says how many events it
	/// has and which is first. An event is 48 bytes: its kind (StrCode32), whether it is a node's, what it aims at, whether it
	/// goes on for ever, its length in 60ths of a second and the way he faces; at 16, for one that aims along a route, that
	/// route's id. Version 3 has no origin, so everything after the counts is 24 bytes earlier, and its points are three floats.
	/// </para>
	/// </summary>
	public static class RouteFile
	{
		const int Head = 0x38, RouteSize = 16, EventSize = 48;

		/// <summary>
		/// Working a searchlight. Its name isn't known, but everyone with it stands at one, aiming along a route of a few
		/// points on the ground its light can reach.
		/// </summary>
		const uint WorksSearchlight = 0x6e1ad487;

		/// <summary>What an event aims at: another route.</summary>
		const byte AimsAtRoute = 3;

		static readonly HashSet<uint> Running = new HashSet<uint> { Id( "StandDash" ), Id( "RouteMoveRun" ), Id( "CautionStandRunAim" ) };

		/// <summary>The number a route's name is stored as.</summary>
		public static uint Id( string name ) => (uint)Hashing.HashFileNameLegacy( name, removeExtension: false );

		public static Dictionary<uint, List<MapRouteNode>> Read( ReadOnlySpan<byte> data )
		{
			if ( data.Length < Head || !data.Slice( 0, 4 ).SequenceEqual( new[] { (byte)'R', (byte)'O', (byte)'U', (byte)'T' } ) ) throw new InvalidDataException( "Not a route file" );
			int version = U16( data, 4 ), count = U16( data, 6 );
			if ( version != 2 && version != 3 ) throw new InvalidDataException( $"Route file version {version}" );
			bool plain = version == 3;
			int pointSize = plain ? 12 : 8;
			var origin = plain ? default : new Vector3( F32( data, 0x10 ), F32( data, 0x14 ), F32( data, 0x18 ) );
			long ids = U32( data, plain ? 8 : 0x20 ), routes = U32( data, plain ? 12 : 0x24 );
			if ( ids + count * 4L > data.Length || routes + count * (long)RouteSize > data.Length ) throw new InvalidDataException( $"{count} routes don't fit the file" );

			var result = new Dictionary<uint, List<MapRouteNode>>();
			var sweeps = new List<(List<MapRouteStop> Stops, int Stop, uint Along)>();
			for ( int r = 0; r < count; r++ )
			{
				long at = routes + r * RouteSize;
				long points = at + U32( data, (int)at ), table = at + U32( data, (int)at + 4 ), events = at + U32( data, (int)at + 8 );
				int nodes = U16( data, (int)at + 12 ), eventCount = U16( data, (int)at + 14 );
				if ( points + nodes * (long)pointSize > data.Length || table + nodes * 4L > data.Length || events + eventCount * (long)EventSize > data.Length ) throw new InvalidDataException( $"Route {r} doesn't fit the file" );
				var route = new List<MapRouteNode>();
				for ( int n = 0; n < nodes; n++ )
				{
					int from = (int)points + n * pointSize;
					long bits = plain ? 0 : BinaryPrimitives.ReadInt64LittleEndian( data.Slice( from ) );
					var place = plain ? new Vector3( F32( data, from ), F32( data, from + 4 ), F32( data, from + 8 ) ) : origin + new Vector3( (bits << 42) >> 42, (bits << 22) >> 44, bits >> 42 ) / 1024;
					var node = new MapRouteNode { Position = FmdlCoordinates.Position( place ) };
					int here = U16( data, (int)table + n * 4 ), first = U16( data, (int)table + n * 4 + 2 );
					if ( first + here > eventCount ) throw new InvalidDataException( $"Route {r}, point {n}: no such events" );
					for ( int e = first; e < first + here; e++ )
					{
						var record = data.Slice( (int)events + e * EventSize, EventSize );
						if ( record[4] == 0 )
						{
							node.Run = Running.Contains( U32( record, 0 ) );
							continue;
						}
						bool searchlight = U32( record, 0 ) == WorksSearchlight;
						if ( searchlight && record[5] == AimsAtRoute ) sweeps.Add( (node.Stops, node.Stops.Count, U32( record, 16 )) );
						// Fox turns from +Z towards +X, which are s&box's +X and +Y
						node.Stops.Add( new MapRouteStop { Searchlight = searchlight, Seconds = (U16( record, 8 ) + 1) / 59.94f, Forever = record[7] != 0, Yaw = BinaryPrimitives.ReadInt16LittleEndian( record.Slice( 10 ) ) * 180f / 32768 } );
					}
					route.Add( node );
				}
				result[U32( data, (int)ids + r * 4 )] = route;
			}
			foreach ( var (stops, at, along) in sweeps )
			{
				// One names a route the file hasn't got
				if ( !result.TryGetValue( along, out var way ) || way.Count == 0 ) continue;
				var stop = stops[at];
				stop.Sweep = new List<MapSweepPoint>();
				foreach ( var point in way )
				{
					float seconds = 0;
					foreach ( var pause in point.Stops ) seconds += pause.Seconds;
					stop.Sweep.Add( new MapSweepPoint { Position = point.Position, Seconds = seconds } );
				}
				stops[at] = stop;
			}
			return result;
		}

		static int U16( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at ) );
		static uint U32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( at ) );
		static float F32( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.Slice( at ) );
	}

	/// <summary>A soldier a mission puts in a level.</summary>
	public sealed class MapSoldier
	{
		public string Name;

		/// <summary>Where he stands at first (s&amp;box space) and the way he faces (degrees).</summary>
		public Vector3 Position;
		public float Yaw;

		/// <summary>The game's weapon ("WP_ar00_v01").</summary>
		public string Weapon;

		/// <summary>The route he walks and the point of it he starts at; null when he only stands.</summary>
		public string RouteName;
		public List<MapRouteNode> Route;
		public int Start;
	}

	/// <summary>
	/// Gives a mission's soldiers their routes. The mission's own script does it by name; every soldier stands on his route
	/// to begin with, though, so taking the nearest pairs first gives the same.
	/// </summary>
	public static class MapRouting
	{
		/// <summary>Further from it than this, inches, a soldier isn't on a route.</summary>
		const float Furthest = 15 * FmdlCoordinates.Scale;

		/// <summary>What starting part way costs against starting at a route's first point.</summary>
		const float PartWay = 1 * FmdlCoordinates.Scale;

		/// <summary>
		/// And taking a route that leads off to somewhere else: those are for later, and nobody walks one round and round.
		/// </summary>
		const float Leaving = 2 * FmdlCoordinates.Scale, LeavingGap = 15 * FmdlCoordinates.Scale;

		static bool Leaves( List<MapRouteNode> route )
		{
			float length = 0, gap = Vector3.Distance( route[0].Position, route[route.Count - 1].Position );
			for ( int n = 1; n < route.Count; n++ ) length += Vector3.Distance( route[n].Position, route[n - 1].Position );
			return gap > LeavingGap && gap * (route.Count - 1) > 3 * length;
		}

		/// <param name="set">The names of the routes in use; one listed twice has room for two.</param>
		public static void Assign( List<MapSoldier> soldiers, List<string> set, Dictionary<uint, List<MapRouteNode>> routes )
		{
			var room = new Dictionary<string, int>();
			foreach ( var name in set )
				if ( !IsVariant( name ) && routes.TryGetValue( RouteFile.Id( name ), out var route ) && route.Count > 0 ) room[name] = (room.TryGetValue( name, out int more ) ? more : 0) + 1;

			var pairs = new List<(float Cost, int Soldier, string Name, int Node)>();
			for ( int s = 0; s < soldiers.Count; s++ )
				foreach ( var name in room.Keys )
				{
					var route = routes[RouteFile.Id( name )];
					int node = 0;
					float cost = float.MaxValue;
					for ( int n = 0; n < route.Count; n++ )
					{
						float distance = Vector3.Distance( route[n].Position, soldiers[s].Position ) + (n > 0 ? PartWay : 0);
						if ( distance >= cost ) continue;
						cost = distance;
						node = n;
					}
					if ( Leaves( route ) ) cost += Leaving;
					if ( cost < Furthest ) pairs.Add( (cost, s, name, node) );
				}
			// By name last, so that every run gives the same
			pairs.Sort( ( a, b ) => a.Cost != b.Cost ? a.Cost.CompareTo( b.Cost ) : a.Soldier != b.Soldier ? a.Soldier.CompareTo( b.Soldier ) : string.CompareOrdinal( a.Name, b.Name ) );
			foreach ( var (_, s, name, node) in pairs )
			{
				if ( soldiers[s].Route != null || room[name] == 0 ) continue;
				room[name]--;
				soldiers[s].RouteName = name;
				soldiers[s].Route = routes[RouteFile.Id( name )];
				soldiers[s].Start = node;
			}
		}

		/// <summary>
		/// Routes for later turns of a mission (someone taken along, an escape) are named after a plain one with an ending
		/// ("..._0001_S", "..._0000_Escape"), and are off at first.
		/// </summary>
		static bool IsVariant( string name )
		{
			int bar = name.LastIndexOf( '_' );
			return bar >= 5 && bar < name.Length - 1 && char.IsLetter( name[bar + 1] ) && name[bar - 5] == '_' && int.TryParse( name.Substring( bar - 4, 4 ), out _ );
		}
	}
}
