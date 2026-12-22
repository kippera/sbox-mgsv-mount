using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// Everything needed to show a kind of <see cref="MapFixture"/>: how it looks off, on and broken, what is solid before and
	/// after, where its effects play, and the pieces it falls into.
	/// </summary>
	public sealed class MapFixtureModel
	{
		/// <summary>One of the pieces, drawn round its own middle, and where it is while the thing stands (s&amp;box space).</summary>
		public struct Piece
		{
			public PropGeometry Look;

			/// <summary>One hull round it, and its weight in kilograms.</summary>
			public List<Vector3> Hull;
			public float Mass;

			public Vector3 Position;
			public Quaternion Rotation;
		}

		/// <summary>The models of each <see cref="MapLook"/>. <see cref="MapLook.On"/> is null when it looks no different; broken may be none at all.</summary>
		public readonly List<MapModel>[] Looks = new List<MapModel>[3];

		/// <summary>Solid while whole, and once broken.</summary>
		public readonly List<GeomShape> Solid = new List<GeomShape>(), BrokenSolid = new List<GeomShape>();

		/// <summary>What <see cref="Solid"/> stops.</summary>
		public MapStops Stops;

		/// <summary>The game gives it no simple collision, so what is drawn is what is solid.</summary>
		public bool SolidAsDrawn;

		/// <summary>Where the effect of breaking plays (s&amp;box space).</summary>
		public readonly List<Vector3> EffectPoints = new List<Vector3>();

		public readonly List<Piece> Pieces = new List<Piece>();

		/// <summary>One part of something that turns: where its joint is while it points straight ahead, and its looks, drawn round the joint.</summary>
		public sealed class Joint
		{
			public Vector3 Position;
			public readonly List<MapModel.Part>[] Looks = { new List<MapModel.Part>(), new List<MapModel.Part>(), new List<MapModel.Part>() };
		}

		/// <summary>For what turns (<see cref="MapFixtureKind.Turns"/>): what stands still, what yaws on it and what pitches on that. Otherwise empty.</summary>
		public readonly List<Joint> Joints = new List<Joint>();

		/// <summary>The middle of the front of what pitches, from its joint: where a searchlight's light comes from.</summary>
		public Vector3 Front;

		/// <summary>The package the pieces' textures are looked up beside.</summary>
		public PackageInfo Package;

		/// <summary>Box round it while whole.</summary>
		public Vector3 Min, Max;

		/// <summary>Kilograms in a cubic metre of what falls apart: wood, as the tower's own file (.des) has it.</summary>
		const float Density = 500, CubicMetres = 1 / (FmdlCoordinates.Scale * FmdlCoordinates.Scale * FmdlCoordinates.Scale);

		const float LampMargin = 0.1f * FmdlCoordinates.Scale;

		public static MapFixtureModel Read( MapFixtureKind kind, PackageIndex packages, FmdlNames names )
		{
			var result = new MapFixtureModel();
			var whole = MapModel.Read( kind.Model, kind.Geom, MapLook.Off, packages, names );
			result.Package = whole.Package;
			result.Min = whole.Min;
			result.Max = whole.Max;
			result.Looks[(int)MapLook.Off] = new List<MapModel> { whole };
			var on = MapModel.Read( kind.Model, null, MapLook.On, packages, names );
			if ( !SameLook( whole, on ) ) result.Looks[(int)MapLook.On] = new List<MapModel> { on };
			result.Solid.AddRange( whole.Solid );
			result.Stops = whole.Stops;
			if ( whole.Solid.Count == 0 )
			{
				result.SolidAsDrawn = true;
				// Of a lamp, often only the glass in a housing that is scenery. The game aims at a box a little larger than it.
				if ( kind.Lamp ) result.Solid.Add( Box( whole.Min - new Vector3( LampMargin ), whole.Max + new Vector3( LampMargin ) ) );
				else foreach ( var part in whole.Parts ) result.Solid.Add( AsShape( part.Batch ) );
				result.Stops = kind.Lamp ? MapStops.Shots : MapStops.Everything;
			}

			var broken = result.Looks[(int)MapLook.Broken] = new List<MapModel>();
			foreach ( var path in kind.BrokenModels ) broken.Add( MapModel.Read( path, null, MapLook.Broken, packages, names ) );
			if ( broken.Count == 0 && whole.CanLookBroken )
			{
				broken.Add( MapModel.Read( kind.Model, null, MapLook.Broken, packages, names ) );
				if ( kind.BrokenGeoms.Count == 0 ) result.BrokenSolid.AddRange( result.Solid );
			}
			foreach ( var geom in kind.BrokenGeoms )
			{
				// It may share its model's vertices: the one of the same name, else the whole thing's
				var owner = kind.BrokenModels.Find( m => string.Equals( Path.GetFileNameWithoutExtension( m ), Path.GetFileNameWithoutExtension( geom ), StringComparison.OrdinalIgnoreCase ) ) ?? kind.Model;
				if ( !packages.TryGet( owner, out var file ) ) throw new FileNotFoundException( $"{owner} isn't in the archives" );
				var solid = new MapModel();
				solid.AddSolid( geom, packages.ReadMemory( file ).Span, packages );
				result.BrokenSolid.AddRange( solid.Solid );
			}

			if ( kind.EffectPoints.Count > 0 || kind.EffectBone != null || kind.Fragments )
			{
				packages.TryGet( kind.Model, out var file );
				var model = FmdlFile.Read( packages.ReadMemory( file ).Span, names );
				result.AddEffectPoints( kind, model, packages );
				if ( kind.Fragments ) result.AddPieces( kind, model, packages );
			}
			if ( result.EffectPoints.Count == 0 ) result.EffectPoints.Add( Vector3.Zero );
			if ( kind.Turns ) result.AddJoints( kind, packages, names );
			return result;
		}

		void AddJoints( MapFixtureKind kind, PackageIndex packages, FmdlNames names )
		{
			packages.TryGet( kind.Model, out var file );
			var model = FmdlFile.Read( packages.ReadMemory( file ).Span, names );
			// How deep a bone is says which part it moves
			int Part( int bone )
			{
				int depth = 0;
				while ( depth < 2 && bone >= 0 && bone < model.Bones.Count && model.Bones[bone].Parent >= 0 )
				{
					bone = model.Bones[bone].Parent;
					depth++;
				}
				return depth;
			}
			for ( int part = 0; part < 3; part++ )
			{
				int bone = model.Bones.FindIndex( b => Part( model.Bones.IndexOf( b ) ) == part );
				if ( bone < 0 ) throw new InvalidDataException( $"{kind.Model} has no bone to turn part {part}" );
				var at = model.Bones[bone].WorldPosition;
				Joints.Add( new Joint { Position = part == 0 ? Vector3.Zero : FmdlCoordinates.Position( new Vector3( at.X, at.Y, at.Z ) ) } );
			}
			foreach ( MapLook look in Enum.GetValues( typeof( MapLook ) ) )
				foreach ( var whole in MapModel.Read( kind.Model, null, look, packages, names, withBones: true ).Parts )
					for ( int part = 0; part < 3; part++ )
						if ( Cut( whole.Batch, bone => Part( bone ) == part, Joints[part].Position ) is { } piece ) Joints[part].Looks[(int)look].Add( new MapModel.Part { Batch = piece, Shadow = whole.Shadow } );
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			foreach ( var part in Joints[2].Looks[0] )
				foreach ( var p in part.Batch.Positions )
				{
					min = Vector3.Min( min, p );
					max = Vector3.Max( max, p );
				}
			Front = new Vector3( max.X, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2 );
		}

		/// <summary>The triangles of a batch moved by the bones wanted, drawn round a point; null when there are none.</summary>
		static PropBatch Cut( PropBatch whole, Predicate<int> wanted, Vector3 origin )
		{
			var result = new PropBatch { Surface = whole.Surface };
			var moved = new Dictionary<int, int>();
			for ( int i = 0; i + 2 < whole.Indices.Count; i += 3 )
			{
				if ( !wanted( whole.Bones[whole.Indices[i]] ) ) continue;
				for ( int k = i; k < i + 3; k++ )
				{
					int from = whole.Indices[k];
					if ( !moved.TryGetValue( from, out int to ) )
					{
						moved[from] = to = result.Positions.Count;
						result.Positions.Add( whole.Positions[from] - origin );
						result.Normals.Add( whole.Normals[from] );
						result.Tangents.Add( whole.Tangents[from] );
						result.Uvs.Add( whole.Uvs[from] );
						if ( from < whole.Uvs2.Count ) result.Uvs2.Add( whole.Uvs2[from] );
					}
					result.Indices.Add( to );
				}
			}
			return result.Indices.Count > 0 ? result : null;
		}

		static bool SameLook( MapModel a, MapModel b )
		{
			if ( a.Parts.Count != b.Parts.Count ) return false;
			for ( int i = 0; i < a.Parts.Count; i++ )
			{
				var (x, y) = (a.Parts[i].Batch, b.Parts[i].Batch);
				if ( x.Surface.Key != y.Surface.Key || x.Positions.Count != y.Positions.Count || x.Indices.Count != y.Indices.Count ) return false;
				for ( int k = 0; k < x.Positions.Count; k++ ) if ( x.Positions[k] != y.Positions[k] ) return false;
			}
			return true;
		}

		static GeomShape AsShape( PropBatch batch ) => new GeomShape
		{
			Points = batch.Positions.ToArray(), Indices = batch.Indices.ToArray(), Materials = new uint[batch.Indices.Count / 3],
		};

		/// <summary>A box, its triangles counter-clockwise from outside.</summary>
		static GeomShape Box( Vector3 min, Vector3 max )
		{
			var points = new Vector3[8];
			for ( int i = 0; i < 8; i++ ) points[i] = new Vector3( (i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z );
			return new GeomShape
			{
				Points = points, Materials = new uint[12],
				Indices = new[] { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 },
			};
		}

		void AddEffectPoints( MapFixtureKind kind, FmdlFile model, PackageIndex packages )
		{
			Vector3 Bone( Func<FmdlBone, bool> wanted )
			{
				foreach ( var bone in model.Bones )
					if ( wanted( bone ) ) return new Vector3( bone.WorldPosition.X, bone.WorldPosition.Y, bone.WorldPosition.Z );
				return Vector3.Zero;
			}
			if ( kind.EffectPoints.Count > 0 && kind.Points != null && packages.TryGet( kind.Points, out var file ) )
			{
				var points = ConnectPointFile.Read( packages.ReadMemory( file ).Span );
				foreach ( var name in kind.EffectPoints )
					if ( points.Find( name ) is { } point )
						EffectPoints.Add( FmdlCoordinates.Position( point.Translation + Bone( b => point.Parent != null ? b.Name == point.Parent : point.ParentHash != 0 && (uint)b.NameHash == point.ParentHash ) ) );
			}
			if ( EffectPoints.Count == 0 && kind.EffectBone != null ) EffectPoints.Add( FmdlCoordinates.Position( kind.EffectOffset + Bone( b => b.Name == kind.EffectBone ) ) );
		}

		void AddPieces( MapFixtureKind kind, FmdlFile model, PackageIndex packages )
		{
			if ( !FragmentFile.TryFind( kind.Model, packages, out var file ) ) throw new FileNotFoundException( $"the pieces of {kind.Model} aren't in the archives" );
			foreach ( var fragment in FragmentFile.Read( packages.ReadMemory( file ).Span ) )
			{
				var look = PropBuilder.Build( model, null, false, mesh => mesh.MeshGroup != fragment.MeshGroup );
				// One is a lone triangle, there to hold the rest up
				if ( look.TriangleCount < 4 ) continue;
				var m = fragment.Place;
				var turn = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( m ) );
				var hull = ConvexHull.Build( look.SolidPoints );
				Pieces.Add( new Piece
				{
					Look = look, Hull = hull.Points, Mass = Math.Clamp( hull.Volume * CubicMetres * Density, 1, 500 ),
					Position = FmdlCoordinates.Position( m.Translation ), Rotation = new Quaternion( turn.Z, turn.X, turn.Y, turn.W ),
				} );
			}
		}
	}
}
