using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// A model's collision as convex hulls, one per loose piece of its mesh (panels, seats, the bed's floor and walls, the
	/// cab): every set of triangles sharing corners (welded by position) is a piece, its hull its points' hull. Close to
	/// the model's shape where one hull round it all fills it in (an open jeep's seats, a truck's bed). Pieces smaller than
	/// <see cref="MinSize"/> are left out, and past <see cref="MaxHulls"/> the smallest go. Engine-neutral.
	/// </summary>
	public static class PieceHulls
	{
		/// <summary>A piece's box diagonal under this (model units) makes no hull: bolts, badges, wipers.</summary>
		public const float MinSize = 10f;
		public const int MaxHulls = 64;
		/// <summary>How many times a hollow piece is halved at most (a truck's bed: floor, sides and tailboard apart).</summary>
		public const int MaxDepth = 4;
		/// <summary>A piece is hollow when more than this share of its surface lies deeper inside its hull than <see cref="Hollow"/>.</summary>
		public const float HollowShare = 0.12f;
		public const float Hollow = 2.5f;

		/// <summary>One mesh: its points (model space), triangle indices, and which points don't count (a wheel's, a rotor's).</summary>
		public readonly struct Mesh
		{
			public readonly IReadOnlyList<Vector3> Positions;
			public readonly IReadOnlyList<int> Indices;
			public readonly Func<int, bool> Skip;
			public Mesh( IReadOnlyList<Vector3> positions, IReadOnlyList<int> indices, Func<int, bool> skip = null )
			{
				Positions = positions;
				Indices = indices;
				Skip = skip;
			}
		}

		/// <summary>
		/// A wheeled or tracked vehicle's, a helicopter's or a fitted turret's hulls (s&amp;box space): what its wheels, rotors
		/// and gun barrels don't carry, and on wheels nothing below the axles.
		/// </summary>
		public static List<Vector3[]> ForVehicle( VehicleDef def, CharacterGeometry geometry )
		{
			if ( def.KeepUnder != null )
			{
				var kept = Kept( def, geometry );
				return Build( geometry, b => !kept[b], below: false );
			}
			var names = def.Wheels.Select( w => w.Bone ).Concat( def.Rotors )
				.Concat( def.Weapons.Concat( def.Attachments.SelectMany( a => a.Weapons ) ).Select( w => w.BarrelBone ) )
				.Where( n => !string.IsNullOrEmpty( n ) ).Select( n => FmdlNames.Hash( n ) & 0xFFFFFFFFFFFFUL ).ToHashSet();
			float floor = float.MinValue;
			if ( def.Wheels.Count > 0 )
			{
				var wheelHashes = def.Wheels.Select( w => FmdlNames.Hash( w.Bone ) & 0xFFFFFFFFFFFFUL ).ToHashSet();
				var axles = geometry.Bones.Where( b => wheelHashes.Contains( b.NameHash & 0xFFFFFFFFFFFFUL ) ).Select( b => b.Position.Z ).ToList();
				if ( axles.Count > 0 ) floor = axles.Min();
			}
			return Build( geometry, b => names.Contains( geometry.Bones[b].NameHash & 0xFFFFFFFFFFFFUL ), floor );
		}

		/// <summary>Which of the model's bones carry what is built (<see cref="VehicleDef.KeepUnder"/>).</summary>
		public static bool[] Kept( VehicleDef def, CharacterGeometry geometry )
		{
			ulong Hash( string name ) => FmdlNames.Hash( name ) & 0xFFFFFFFFFFFFUL;
			ulong top = Hash( def.KeepUnder );
			var not = def.KeepNot.Select( Hash ).ToHashSet();
			var kept = new bool[geometry.Bones.Count];
			for ( int b = 0; b < kept.Length; b++ )
			{
				ulong name = geometry.Bones[b].NameHash & 0xFFFFFFFFFFFFUL;
				int up = geometry.Bones[b].Parent;
				kept[b] = !not.Contains( name ) && (name == top || def.KeepUnder == VehicleDef.Root && up < 0 || up >= 0 && up < b && kept[up]);
			}
			return kept;
		}

		/// <summary>
		/// A built vehicle's hulls (s&amp;box space): its drawn meshes, leaving out what moves on its own (each vertex goes
		/// with its heaviest bone; <paramref name="moving"/> says which bones move: wheels, rotors, barrels, and every bone
		/// under one) and anything below <paramref name="floor"/> (the axles: what the wheels hold up mustn't touch the ground).
		/// Without <paramref name="below"/> the bones under a moving one aren't taken to move too.
		/// </summary>
		public static List<Vector3[]> Build( CharacterGeometry geometry, Func<int, bool> moving, float floor = float.MinValue, bool below = true )
		{
			var carried = new bool[geometry.Bones.Count];
			for ( int b = 0; b < carried.Length; b++ )
			{
				int up = geometry.Bones[b].Parent;
				carried[b] = moving( b ) || below && up >= 0 && up < b && carried[up];
			}
			var meshes = new List<Mesh>();
			foreach ( var batch in geometry.Batches )
			{
				if ( !batch.DrawnByDefault ) continue;
				var positions = batch.Mesh.Positions;
				var skip = new bool[positions.Count];
				for ( int i = 0; i < skip.Length; i++ )
				{
					int heaviest = 0;
					for ( int k = 1; k < 4 && i * 4 + k < batch.Weights.Count; k++ )
						if ( batch.Weights[i * 4 + k] > batch.Weights[i * 4 + heaviest] ) heaviest = k;
					int bone = i * 4 + heaviest < batch.Bones.Count ? batch.Bones[i * 4 + heaviest] : -1;
					skip[i] = bone >= 0 && bone < carried.Length && carried[bone] || positions[i].Z < floor;
				}
				meshes.Add( new Mesh( positions, batch.Mesh.Indices, i => skip[i] ) );
			}
			return Build( meshes );
		}

		/// <summary>
		/// A piece's hull, or (when the piece is hollow: a bed, an open tub, a cab with its seats) the hulls of its two
		/// halves, split across whichever axis leaves the least hull volume, each half again while it's hollow.
		/// </summary>
		static void Decompose( List<Vector3> triangles, int depth, List<(float, Vector3[])> into )
		{
			var hull = ConvexHull.Build( triangles );
			if ( hull == null || hull.Points.Count < 4 ) return;
			if ( depth <= 0 || triangles.Count < 24 || !IsHollow( hull, triangles ) )
			{
				into.Add( (hull.Volume, hull.Points.ToArray()) );
				return;
			}
			List<Vector3> bestA = null, bestB = null;
			float best = float.MaxValue;
			for ( int axis = 0; axis < 3; axis++ )
			{
				var centres = new List<float>( triangles.Count / 3 );
				for ( int t = 0; t < triangles.Count; t += 3 ) centres.Add( Axis( ( triangles[t] + triangles[t + 1] + triangles[t + 2] ) / 3f, axis ) );
				var sorted = centres.OrderBy( c => c ).ToList();
				float cut = sorted[sorted.Count / 2];
				if ( sorted[0] == sorted[sorted.Count - 1] ) continue;
				var a = new List<Vector3>();
				var b = new List<Vector3>();
				for ( int t = 0, n = 0; t < triangles.Count; t += 3, n++ )
				{
					var side = centres[n] < cut || centres[n] == cut && ( n & 1 ) == 0 ? a : b;
					side.Add( triangles[t] );
					side.Add( triangles[t + 1] );
					side.Add( triangles[t + 2] );
				}
				if ( a.Count == 0 || b.Count == 0 ) continue;
				float volume = ( ConvexHull.Build( a )?.Volume ?? 0f ) + ( ConvexHull.Build( b )?.Volume ?? 0f );
				if ( volume < best )
				{
					best = volume;
					bestA = a;
					bestB = b;
				}
			}
			// No halving helps: it stays whole
			if ( bestA == null || best > hull.Volume * 0.9f )
			{
				into.Add( (hull.Volume, hull.Points.ToArray()) );
				return;
			}
			Decompose( bestA, depth - 1, into );
			Decompose( bestB, depth - 1, into );
		}

		static float Axis( Vector3 v, int axis ) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

		/// <summary>More than <see cref="HollowShare"/> of the piece's surface (by area) sits deeper than <see cref="Hollow"/> inside its hull.</summary>
		static bool IsHollow( ConvexHull hull, List<Vector3> triangles )
		{
			var planes = new List<(Vector3 Normal, float Offset)>();
			var middle = hull.Points.Aggregate( Vector3.Zero, ( a, b ) => a + b ) / hull.Points.Count;
			for ( int t = 0; t + 2 < hull.Triangles.Count; t += 3 )
			{
				var p0 = hull.Points[hull.Triangles[t]];
				var n = Vector3.Cross( hull.Points[hull.Triangles[t + 1]] - p0, hull.Points[hull.Triangles[t + 2]] - p0 );
				float length = n.Length();
				if ( length < 1e-6f ) continue;
				n /= length;
				if ( Vector3.Dot( n, middle - p0 ) > 0f ) n = -n;
				planes.Add( (n, Vector3.Dot( n, p0 )) );
			}
			if ( planes.Count == 0 ) return false;
			float total = 0f, deep = 0f;
			for ( int t = 0; t < triangles.Count; t += 3 )
			{
				float area = Vector3.Cross( triangles[t + 1] - triangles[t], triangles[t + 2] - triangles[t] ).Length() * 0.5f;
				var c = ( triangles[t] + triangles[t + 1] + triangles[t + 2] ) / 3f;
				float depth = float.MaxValue;
				foreach ( var (n, offset) in planes ) depth = MathF.Min( depth, offset - Vector3.Dot( n, c ) );
				total += area;
				if ( depth > Hollow ) deep += area;
			}
			return total > 0f && deep / total > HollowShare;
		}

		/// <summary>The hulls (each its hull's corners), biggest first.</summary>
		public static List<Vector3[]> Build( IReadOnlyList<Mesh> meshes )
		{
			var keys = new Dictionary<(int, int, int), int>();
			var parent = new List<int>();
			var points = new List<Vector3>();
			var welded = new List<int[]>();
			foreach ( var mesh in meshes )
			{
				var ids = new int[mesh.Positions.Count];
				for ( int i = 0; i < ids.Length; i++ )
				{
					var p = mesh.Positions[i];
					var key = ((int)MathF.Round( p.X * 2f ), (int)MathF.Round( p.Y * 2f ), (int)MathF.Round( p.Z * 2f ));
					if ( !keys.TryGetValue( key, out int id ) )
					{
						id = parent.Count;
						keys[key] = id;
						parent.Add( id );
						points.Add( p );
					}
					ids[i] = id;
				}
				welded.Add( ids );
			}
			int Find( int a )
			{
				while ( parent[a] != a )
				{
					parent[a] = parent[parent[a]];
					a = parent[a];
				}
				return a;
			}
			for ( int m = 0; m < meshes.Count; m++ )
			{
				var mesh = meshes[m];
				var ids = welded[m];
				for ( int t = 0; t + 2 < mesh.Indices.Count; t += 3 )
				{
					int a = mesh.Indices[t], b = mesh.Indices[t + 1], c = mesh.Indices[t + 2];
					if ( mesh.Skip is { } skip && ( skip( a ) || skip( b ) || skip( c ) ) ) continue;
					int ra = Find( ids[a] ), rb = Find( ids[b] ), rc = Find( ids[c] );
					if ( ra != rb ) parent[ra] = rb;
					rc = Find( rc );
					rb = Find( rb );
					if ( rc != rb ) parent[rc] = rb;
				}
			}

			// Each piece's triangles
			var pieces = new Dictionary<int, List<Vector3>>();
			for ( int m = 0; m < meshes.Count; m++ )
			{
				var mesh = meshes[m];
				var ids = welded[m];
				for ( int t = 0; t + 2 < mesh.Indices.Count; t += 3 )
				{
					int a = mesh.Indices[t], b = mesh.Indices[t + 1], c = mesh.Indices[t + 2];
					if ( mesh.Skip is { } skip && ( skip( a ) || skip( b ) || skip( c ) ) ) continue;
					int root = Find( ids[a] );
					if ( !pieces.TryGetValue( root, out var list ) ) pieces[root] = list = new List<Vector3>();
					list.Add( mesh.Positions[a] );
					list.Add( mesh.Positions[b] );
					list.Add( mesh.Positions[c] );
				}
			}
			var found = new List<(float Volume, Vector3[] Corners)>();
			foreach ( var triangles in pieces.Values )
			{
				var min = triangles.Aggregate( Vector3.Min );
				var max = triangles.Aggregate( Vector3.Max );
				if ( ( max - min ).Length() < MinSize ) continue;
				Decompose( triangles, MaxDepth, found );
			}
			var hulls = new List<Vector3[]>();
			foreach ( var (_, corners) in found.OrderByDescending( h => h.Volume ).Take( MaxHulls ) ) hulls.Add( corners );
			return hulls;
		}
	}
}
