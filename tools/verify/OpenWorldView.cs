using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Draws part of an open world with its textures, without s&amp;box, so that it can be looked at (never kept or passed on):
///   MAP=&lt;id&gt; FMDL_OUT=dir MAP_VIEW=x,z,metres a pixel[,tilt[,turn]]   from above at Fox x, z, or tilted (degrees from straight down), turned about the
///                 upright. Several views with ";" between.
///   MAP_VIEW_FAR=1 what stands for the blocks from afar instead of them
/// </summary>
static class OpenWorldView
{
	const int Width = 1600, Height = 1200;

	/// <summary>A picture with what it averages to.</summary>
	sealed class Picture
	{
		public byte[] Rgba;
		public int Across, Down;

		public Vector4 At( float u, float v )
		{
			int x = (int)((u - MathF.Floor( u )) * Across), y = (int)((v - MathF.Floor( v )) * Down);
			int i = (Math.Min( y, Down - 1 ) * Across + Math.Min( x, Across - 1 )) * 4;
			return new Vector4( Rgba[i], Rgba[i + 1], Rgba[i + 2], Rgba[i + 3] ) / 255;
		}
	}

	public static void Draw( string folder, MapEntry map, OpenWorld world, Func<int, MapPlacements> read, PackageIndex packages, FileIndex files )
	{
		var library = new TextureLibrary( files, packages );
		var pictures = new ConcurrentDictionary<string, Picture>();
		Picture Load( FtexSource source, int size ) => source == null ? null : pictures.GetOrAdd( source.Key, _ =>
		{
			try
			{
				var rgba = DdsDecoder.Decode( library.ToDds( source, size, out var _ ), out int across, out int down );
				return rgba == null ? null : new Picture { Rgba = rgba, Across = across, Down = down };
			}
			catch ( Exception e ) { Console.WriteLine( $"     {source}: {e.Message}" ); return null; }
		} );
		var known = FmdlNames.CreateDefault();
		var models = new ConcurrentDictionary<string, MapModel>( StringComparer.OrdinalIgnoreCase );
		var views = Environment.GetEnvironmentVariable( "MAP_VIEW" ) is { Length: > 0 } text ? text : $"{map.Start.X},{map.Start.Z},0.5";
		bool far = Environment.GetEnvironmentVariable( "MAP_VIEW_FAR" ) is { Length: > 0 };
		int number = 0;
		foreach ( var view in views.Split( ';' ) )
		{
			var v = view.Split( ',' ).Select( p => float.Parse( p, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray();
			float pixel = v[2] * FmdlCoordinates.Scale, tilt = (v.Length > 3 ? v[3] : 0) * MathF.PI / 180, turn = (v.Length > 4 ? v[4] : 0) * MathF.PI / 180;
			var middle = FmdlCoordinates.Position( new Vector3( v[0], world.Ground.HeightAt( v[0], v[1] ) ?? 0, v[1] ) );
			// East (s&box +Y) to the right, north (-X) up; tilted, one looks north
			var right = Vector3.Transform( Vector3.UnitY, Quaternion.CreateFromAxisAngle( Vector3.UnitZ, turn ) );
			var ahead = Vector3.Transform( -Vector3.UnitX, Quaternion.CreateFromAxisAngle( Vector3.UnitZ, turn ) );
			var up = ahead * MathF.Cos( tilt ) + Vector3.UnitZ * MathF.Sin( tilt );
			var back = Vector3.UnitZ * MathF.Cos( tilt ) - ahead * MathF.Sin( tilt );
			var depth = new float[Width * Height];
			var shade = new Vector3[Width * Height];
			Array.Fill( depth, float.MinValue );
			var sun = Vector3.Normalize( new Vector3( -0.45f, -0.55f, 0.75f ) );

			void Triangle( Vector3 a, Vector3 b, Vector3 c, Vector2 ta, Vector2 tb, Vector2 tc, Func<Vector2, Vector3, Vector4> colour, bool twoSided )
			{
				Vector3 P( Vector3 at ) => new Vector3( Vector3.Dot( at - middle, right ) / pixel + Width / 2f, Height / 2f - Vector3.Dot( at - middle, up ) / pixel, Vector3.Dot( at - middle, back ) );
				var (p, q, r) = (P( a ), P( b ), P( c ));
				int x0 = Math.Max( 0, (int)MathF.Floor( MathF.Min( p.X, MathF.Min( q.X, r.X ) ) ) ), x1 = Math.Min( Width - 1, (int)MathF.Ceiling( MathF.Max( p.X, MathF.Max( q.X, r.X ) ) ) );
				int y0 = Math.Max( 0, (int)MathF.Floor( MathF.Min( p.Y, MathF.Min( q.Y, r.Y ) ) ) ), y1 = Math.Min( Height - 1, (int)MathF.Ceiling( MathF.Max( p.Y, MathF.Max( q.Y, r.Y ) ) ) );
				if ( x0 > x1 || y0 > y1 ) return;
				var n = Vector3.Cross( b - a, c - a );
				float toward = Vector3.Dot( n, back );
				if ( toward <= 0 && !twoSided ) return;
				n = Vector3.Normalize( toward < 0 ? -n : n );
				if ( !float.IsFinite( n.X ) ) return;
				float light = 0.45f + 0.75f * MathF.Max( 0, Vector3.Dot( n, sun ) );
				float area = (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
				if ( MathF.Abs( area ) < 1e-6f ) return;
				for ( int y = y0; y <= y1; y++ )
					for ( int x = x0; x <= x1; x++ )
					{
						float px = x + 0.5f, py = y + 0.5f;
						float s = ((q.X - px) * (r.Y - py) - (q.Y - py) * (r.X - px)) / area, t = ((r.X - px) * (p.Y - py) - (r.Y - py) * (p.X - px)) / area, w = 1 - s - t;
						if ( s < 0 || t < 0 || w < 0 ) continue;
						float z = p.Z * s + q.Z * t + r.Z * w;
						int at = y * Width + x;
						if ( z <= depth[at] ) continue;
						var c4 = colour( ta * s + tb * t + tc * w, new Vector3( s, t, w ) );
						if ( c4.W < 0.5f ) continue;
						depth[at] = z;
						shade[at] = new Vector3( c4.X, c4.Y, c4.Z ) * light;
					}
			}

			// The land: fine with its materials near, the pictures from above beyond
			float reach = MathF.Sqrt( Width * Width + Height * Height ) / 2 * v[2] / MathF.Max( MathF.Cos( tilt ), 0.35f );
			var blocks = world.Blocks.Where( b => b.Cells.Count > 0 && b.DistanceTo( v[0], v[1] ) < reach ).ToList();
			var seen = new HashSet<int>();
			foreach ( var block in blocks.Where( b => b.Number < OpenWorld.FirstBase ) )
			{
				bool near = v[2] < 1.5f && !far;
				if ( near )
					foreach ( var (column, row) in block.Cells.Where( c => world.HasFine( c.X, c.Z ) ) )
						foreach ( var patch in world.Ground.Patches( column, row ) )
						{
							var looks = patch.Materials.Select( id => { seen.Add( id ); return id < world.Common.GroundMaterials.Length && world.Common.GroundMaterials[id] != null ? Load( MapCatalog.GroundTextures( map, world.Common, id, files )[0], 256 ) : null; } ).ToArray();
							for ( int t = 0; t < patch.GroundIndices; t += 3 )
							{
								int i = patch.Indices[t], j = patch.Indices[t + 1], k = patch.Indices[t + 2];
								Triangle( patch.Positions[i], patch.Positions[j], patch.Positions[k], patch.Uvs[i], patch.Uvs[j], patch.Uvs[k], ( uv, w ) =>
								{
									var sum = Vector4.Zero;
									for ( int m = 0; m < looks.Length; m++ )
									{
										float Of( int corner ) => m < 4 ? patch.Weights0[corner][m] : patch.Weights1[corner][m - 4];
										float share = Of( i ) * w.X + Of( j ) * w.Y + Of( k ) * w.Z;
										if ( share > 0.004f ) sum += (looks[m]?.At( uv.X, uv.Y ) ?? new Vector4( 1, 0, 1, 1 )) * share;
									}
									sum.W = 1;
									return sum;
								}, false );
							}
						}
				if ( !near || block.Cells.Any( c => !world.HasFine( c.X, c.Z ) ) )
				{
					// Under fine ground it only shows through where that is lower
					float under = near && block.Cells.Any( c => world.HasFine( c.X, c.Z ) ) ? 40 : 0;
					var land = world.FarGround( block );
					var picture = world.PictureAt( block.Cells[0].X, block.Cells[0].Z ) is { } one && files.TryGet( one.Path, out var location ) ? Load( TextureLibrary.FromArchive( location ), 1024 ) : null;
					for ( int t = 0; t < land.Indices.Length; t += 3 )
					{
						int i = land.Indices[t], j = land.Indices[t + 1], k = land.Indices[t + 2];
						Triangle( land.Positions[i] - Vector3.UnitZ * under, land.Positions[j] - Vector3.UnitZ * under, land.Positions[k] - Vector3.UnitZ * under, land.Uvs[i], land.Uvs[j], land.Uvs[k], ( uv, _ ) =>
						{
							// The picture ends where the next begins
							var at = picture?.At( Math.Clamp( uv.X, 0, 0.9999f ), Math.Clamp( uv.Y, 0, 0.9999f ) ) ?? new Vector4( 1, 0, 1, 1 );
							at.W = 1;
							return at;
						}, false );
					}
				}
			}

			// What stands on it, each kind's copies together
			var things = far ? world.Far.Where( f => f.Blocks.Count == 0 || f.Blocks.Any( b => blocks.Contains( world.Blocks[b] ) ) ).Select( f => f.Place ?? new MapPlacement { Model = f.Model } ).ToList() : blocks.SelectMany( b => read( b.Number ).Everything ).ToList();
			if ( !far && v[2] < 0.5f ) foreach ( var (column, row) in blocks.Where( b => b.Number < OpenWorld.FirstBase ).SelectMany( b => b.Cells ) ) things.AddRange( world.ReadPlants( column, row ).Models );
			if ( !far ) things.AddRange( world.Far.Where( f => f.Blocks.Count == 0 || f.Blocks.All( b => world.Blocks[b].Packages.Count == 0 ) ).Select( f => f.Place ?? new MapPlacement { Model = f.Model } ) );
			things.AddRange( world.Always );
			int drawn = 0, magenta = 0;
			foreach ( var copies in things.GroupBy( m => m.Model, StringComparer.OrdinalIgnoreCase ) )
			{
				var model = models.GetOrAdd( copies.Key, key => { try { return MapModel.Read( key, null, MapLook.Off, packages, known ); } catch ( Exception e ) { Console.WriteLine( $"     {key}: {e.Message}" ); return null; } } );
				if ( model == null ) continue;
				foreach ( var part in model.Parts )
				{
					var batch = part.Batch;
					var surface = batch.Surface;
					if ( surface.Blend == PropBlend.Additive ) continue;
					var picture = surface.Color == null ? null : Load( library.Find( surface.Color, model.Package ), 128 );
					var layer = surface.LayerMode == PropLayerMode.Multiply && surface.Layer != null ? Load( library.Find( surface.Layer, model.Package ), 128 ) : null;
					if ( surface.Color != null && picture == null ) { magenta++; Console.WriteLine( $"     {Path.GetFileNameWithoutExtension( copies.Key )} x {copies.Count()} has no picture" ); }
					Vector4 Colour( Vector2 uv, Vector3 _ )
					{
						var at = picture?.At( uv.X, uv.Y ) ?? new Vector4( 1, 0, 1, 1 );
						if ( surface.Blend == PropBlend.Opaque ) at.W = 1;
						if ( surface.Water > 0 ) at = new Vector4( 0.2f, 0.3f, 0.35f, 1 );
						return at;
					}
					foreach ( var copy in copies )
						for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
						{
							int i = batch.Indices[t], j = batch.Indices[t + 1], k = batch.Indices[t + 2];
							Triangle( copy.ToWorld( batch.Positions[i] ), copy.ToWorld( batch.Positions[j] ), copy.ToWorld( batch.Positions[k] ), batch.Uvs[i], batch.Uvs[j], batch.Uvs[k], Colour, surface.TwoSided );
						}
				}
				drawn += copies.Count();
			}
			Console.WriteLine( $"     view {number} of {view}: {blocks.Count} blocks, {drawn} things, {magenta} parts without their picture; ground of {string.Join( ", ", seen.OrderBy( s => s ).Select( id => id < world.Common.GroundMaterials.Length ? $"{id} {world.Common.GroundMaterials[id]?.Name ?? "-"}" : $"{id} ?" ) )}" );
			var bytes = new byte[Width * Height * 3];
			for ( int i = 0; i < shade.Length; i++ )
				for ( int c = 0; c < 3; c++ ) bytes[i * 3 + c] = (byte)Math.Clamp( shade[i][c] * 255, 0, 255 );
			using var stream = File.Create( Path.Combine( folder, $"{map.Id}_{number++}.ppm" ) );
			stream.Write( System.Text.Encoding.ASCII.GetBytes( $"P6 {Width} {Height} 255\n" ) );
			stream.Write( bytes );
		}
	}
}
