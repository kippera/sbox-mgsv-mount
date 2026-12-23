using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A line something huge walks along, in s&amp;box space.</summary>
	public sealed class MapRail
	{
		/// <summary>The StrCode32 of its name.</summary>
		public uint Id;

		/// <summary>Its points, which way it goes at each (length 1), and how far along it each is (inches).</summary>
		public Vector3[] Points = Array.Empty<Vector3>(), Ways = Array.Empty<Vector3>();
		public float[] Along = Array.Empty<float>();

		public float Length => Along.Length > 0 ? Along[Along.Length - 1] : 0;

		/// <summary>Where it is so far along, and which way it goes there; before its start and past its end straight on, level.</summary>
		public (Vector3 Place, Vector3 Way) At( float along )
		{
			int last = Points.Length - 1;
			if ( along <= 0 ) return (Points[0] + Level( Ways[0] ) * along, Level( Ways[0] ));
			if ( along >= Length ) return (Points[last] + Level( Ways[last] ) * (along - Length), Level( Ways[last] ));
			int i = Array.BinarySearch( Along, along );
			if ( i < 0 ) i = ~i - 1;
			i = Math.Clamp( i, 0, last - 1 );
			float span = MathF.Max( Along[i + 1] - Along[i], 0.01f ), t = (along - Along[i]) / span;
			Vector3 a = Points[i], b = Points[i + 1], u = Ways[i] * span, v = Ways[i + 1] * span;
			float t2 = t * t, t3 = t2 * t;
			var place = a * (2 * t3 - 3 * t2 + 1) + u * (t3 - 2 * t2 + t) + b * (3 * t2 - 2 * t3) + v * (t3 - t2);
			var way = a * (6 * t2 - 6 * t) + u * (3 * t2 - 4 * t + 1) + b * (6 * t - 6 * t2) + v * (3 * t2 - 2 * t);
			return (place, way.LengthSquared() > 1e-6f ? Vector3.Normalize( way ) : Ways[i]);
		}

		/// <summary>How far along it is nearest to a place, seen from above, and how far off that is.</summary>
		public (float Along, float Off) Nearest( Vector3 place )
		{
			float best = 0, off = float.MaxValue;
			for ( float along = 0; along <= Length; along += 2 * FmdlCoordinates.Scale )
			{
				var d = At( along ).Place - place;
				float away = MathF.Sqrt( d.X * d.X + d.Y * d.Y );
				if ( away < off ) (best, off) = (along, away);
			}
			return (best, off);
		}

		static Vector3 Level( Vector3 way ) => new Vector3( way.X, way.Y, 0 ) is var flat && flat.LengthSquared() > 1e-6f ? Vector3.Normalize( flat ) : Vector3.UnitX;
	}

	/// <summary>
	/// Metal Gear Survive's rails (.frl), and the StrCode32 of their names beside them (.frld: the same head, then an id each).
	/// <para>
	/// "RAIL", u16 version (2), u16 rails, 8 bytes; then 48 bytes a rail: the box round it (two points of four floats), where its
	/// points and two more tables are, u16 points, u16 entries of those tables. A point is 32 bytes: x, y, z, metres along the
	/// rail; which way it goes, not of length 1 (zero at the first), and its length. The tables (8 and 16 bytes an entry, four or so every 9 m, metres along
	/// and a place relative to there) look to be where feet come down; they aren't read.
	/// </para>
	/// </summary>
	public static class RailFile
	{
		const int Head = 16, RailSize = 48, PointSize = 32;

		public static List<MapRail> Read( ReadOnlySpan<byte> data, ReadOnlySpan<byte> names )
		{
			int count = Count( data );
			if ( Count( names ) != count || data.Length < Head + count * RailSize || names.Length < 8 + count * 4 ) throw new InvalidDataException( "Rails and their names don't fit each other" );
			var rails = new List<MapRail>();
			for ( int r = 0; r < count; r++ )
			{
				var head = data.Slice( Head + r * RailSize );
				long first = BinaryPrimitives.ReadUInt32LittleEndian( head.Slice( 32 ) );
				int points = BinaryPrimitives.ReadUInt16LittleEndian( head.Slice( 44 ) );
				if ( points < 2 || first + points * (long)PointSize > data.Length ) throw new InvalidDataException( $"Rail {r}: {points} points don't fit the file" );
				var rail = new MapRail { Id = BinaryPrimitives.ReadUInt32LittleEndian( names.Slice( 8 + r * 4 ) ), Points = new Vector3[points], Ways = new Vector3[points], Along = new float[points] };
				for ( int p = 0; p < points; p++ )
				{
					var point = data.Slice( (int)first + p * PointSize );
					rail.Points[p] = FmdlCoordinates.Position( new Vector3( F( point, 0 ), F( point, 4 ), F( point, 8 ) ) );
					rail.Along[p] = F( point, 12 ) * FmdlCoordinates.Scale;
					rail.Ways[p] = FmdlCoordinates.Position( new Vector3( F( point, 16 ), F( point, 20 ), F( point, 24 ) ) );
					if ( p > 0 && rail.Along[p] < rail.Along[p - 1] ) throw new InvalidDataException( $"Rail {r} goes back at point {p}" );
				}
				// Two of the Lord of Dust's end in a way that points nowhere and a stretch far longer than its ends are apart: a curl
				if ( rail.Along[points - 1] - rail.Along[points - 2] > 1.5f * Vector3.Distance( rail.Points[points - 1], rail.Points[points - 2] ) )
				{
					rail.Along[points - 1] = rail.Along[points - 2] + Vector3.Distance( rail.Points[points - 1], rail.Points[points - 2] );
					rail.Ways[points - 1] = Vector3.Zero;
				}
				for ( int p = 0; p < points; p++ )
				{
					if ( rail.Ways[p].LengthSquared() < 1e-6f ) rail.Ways[p] = p + 1 < points ? rail.Points[p + 1] - rail.Points[p] : rail.Points[p] - rail.Points[p - 1];
					rail.Ways[p] = rail.Ways[p].LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize( rail.Ways[p] );
				}
				rails.Add( rail );
			}
			return rails;
		}

		static int Count( ReadOnlySpan<byte> data )
		{
			if ( data.Length < 8 || !data.Slice( 0, 4 ).SequenceEqual( new[] { (byte)'R', (byte)'A', (byte)'I', (byte)'L' } ) ) throw new InvalidDataException( "Not a rail file" );
			int version = BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( 4 ) );
			return version == 2 ? BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( 6 ) ) : throw new InvalidDataException( $"Rail file version {version}" );
		}

		static float F( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.Slice( at ) );
	}
}
