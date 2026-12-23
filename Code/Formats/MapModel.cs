using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>What a solid shape stops.</summary>
	public enum MapStops
	{
		Everything,

		/// <summary>People and vehicles, not shots: chain link and wire.</summary>
		People,

		/// <summary>Shots only: signs, lamps, cables and litter people walk through.</summary>
		Shots,
	}

	/// <summary>
	/// A model as a level uses it: what is drawn in one of its states, and what is solid. Things with states hold a set of
	/// meshes for each ("MESH_on", "MESH_off", "MESH_before", "MESH_break"), most marked visible, and the game picks.
	/// </summary>
	public sealed class MapModel
	{
		/// <summary>One look of the model and whether it casts a shadow.</summary>
		public struct Part
		{
			public PropBatch Batch;
			public bool Shadow;
		}

		public readonly List<Part> Parts = new List<Part>();

		/// <summary>The package it came from (its textures are looked up beside it).</summary>
		public PackageInfo Package;

		/// <summary>
		/// The solid shapes, in s&amp;box space, counter-clockwise from outside. The game has a light mesh for movement and an
		/// exact one for bullets; a level takes the light one for both, and the exact one only where there is no other.
		/// </summary>
		public readonly List<GeomShape> Solid = new List<GeomShape>();

		/// <summary>What <see cref="Solid"/> stops.</summary>
		public MapStops Stops;

		/// <summary>Box round everything drawn; empty (Min over Max) when nothing is.</summary>
		public Vector3 Min = new Vector3( float.MaxValue ), Max = new Vector3( float.MinValue );

		public int TriangleCount
		{
			get
			{
				int count = 0;
				foreach ( var part in Parts ) count += part.Batch.Indices.Count / 3;
				return count;
			}
		}

		/// <summary>The model has meshes for being broken.</summary>
		public bool CanLookBroken;

		public static MapModel Read( string path, string geomPath, MapLook look, PackageIndex packages, FmdlNames names, bool withBones = false, bool solidAsItLooks = false )
		{
			if ( !packages.TryGet( path, out var file ) ) throw new FileNotFoundException( $"{path} isn't in the archives" );
			var data = packages.ReadMemory( file );
			var model = FmdlFile.Read( data.Span, names );
			var result = new MapModel { Package = file.Package };

			// Broken parts are often in groups marked invisible
			var shown = new HashSet<ulong>();
			for ( int i = 0; i < model.MeshGroups.Count; i++ )
			{
				if ( !IsBroken( model.MeshGroups[i].Name ) ) continue;
				if ( model.Meshes.Exists( m => m.MeshGroup == i ) ) result.CanLookBroken = true;
				if ( look == MapLook.Broken ) shown.Add( model.MeshGroups[i].NameHash & 0xffffffffffffUL );
			}
			// Rubble is a model of its own, hidden until needed
			if ( look == MapLook.Broken && !result.CanLookBroken ) foreach ( var group in model.MeshGroups ) shown.Add( group.NameHash & 0xffffffffffffUL );
			foreach ( bool shadow in new[] { true, false } )
			{
				var geometry = PropBuilder.Build( model, shown, withBones, mesh => !IsDrawn( model, mesh.MeshGroup, look ) || mesh.Has( FmdlMeshFlags.NoShadow ) == shadow );
				if ( geometry.Batches.Count == 0 ) continue;
				foreach ( var batch in geometry.Batches ) result.Parts.Add( new Part { Batch = batch, Shadow = shadow } );
				result.Min = Vector3.Min( result.Min, geometry.Min );
				result.Max = Vector3.Max( result.Max, geometry.Max );
			}
			if ( geomPath != null ) result.AddSolid( geomPath, data.Span, packages );
			if ( solidAsItLooks ) result.SolidAsItLooks();
			return result;
		}

		/// <summary>For a level nobody walks in: what has nothing solid gets the triangles it is drawn with, and the rest stops people too.</summary>
		void SolidAsItLooks()
		{
			Stops = MapStops.Everything;
			if ( Solid.Count > 0 ) return;
			uint steel = GeomFile.MaterialHash( "MTR_IRON_A" );
			foreach ( var part in Parts )
			{
				if ( part.Batch.Surface.Blend is PropBlend.Translucent or PropBlend.Additive ) continue;
				var materials = new uint[part.Batch.Indices.Count / 3];
				Array.Fill( materials, steel );
				var indices = part.Batch.Indices.ConvertAll( i => (int)i );
				Solid.Add( new GeomShape { Tags = GeomTags.Character | GeomTags.Bullet, Points = part.Batch.Positions.ToArray(), Indices = indices.ToArray(), Materials = materials } );
			}
		}

		/// <summary>Meshes of the broken state: "MESH_break", "MESH_break_IV", "MESH_BODY_BRE_IV".</summary>
		static bool IsBroken( string group ) => group != null && (group.StartsWith( "MESH_break", StringComparison.Ordinal ) || group.EndsWith( "_BRE", StringComparison.Ordinal ) || group.EndsWith( "_BRE_IV", StringComparison.Ordinal ));

		/// <summary>Whether a mesh group, and every group it is in, belongs to a look.</summary>
		static bool IsDrawn( FmdlFile model, int group, MapLook look )
		{
			for ( int depth = 0; group >= 0 && group < model.MeshGroups.Count && depth < 64; depth++ )
			{
				string name = model.MeshGroups[group].Name ?? "";
				if ( IsBroken( name ) ? look != MapLook.Broken
					: name == "MESH_on" || name == "MESH_pon" ? look != MapLook.On
					: name == "MESH_off" || name == "MESH_poff" ? look != MapLook.Off
					: name.StartsWith( "MESH_before", StringComparison.Ordinal ) || name.EndsWith( "_DEF", StringComparison.Ordinal ) ? look == MapLook.Broken
					// The pieces of something that falls apart, all lying round the model's origin
					: name.Contains( "_FRAC_" ) ) return false;
				group = model.MeshGroups[group].Parent;
			}
			return true;
		}

		/// <summary>Adds what a .geom makes solid. <paramref name="model"/> is the .fmdl it belongs to, whose vertices it may share.</summary>
		public void AddSolid( string geomPath, ReadOnlySpan<byte> model, PackageIndex packages )
		{
			if ( !packages.TryGet( geomPath, out var geomFile ) ) throw new FileNotFoundException( $"{geomPath} isn't in the archives" );
			var shapes = GeomFile.Read( packages.ReadMemory( geomFile ).Span, GeomTags.Character | GeomTags.Bullet, GeomFile.ModelVertices( model ) ).Shapes;
			uint chainLink = GeomFile.MaterialHash( "MTR_FENC_A" ), wire = GeomFile.MaterialHash( "MTR_FENC_B" );
			bool people = false, shots = false, through = false;
			foreach ( var shape in shapes )
			{
				if ( (shape.Tags & GeomTags.Character) != 0 )
				{
					people = true;
					if ( Array.Exists( shape.Materials, m => m == chainLink || m == wire ) ) through = true;
				}
				else if ( (shape.Tags & GeomTags.ThroughLineOfFire) != 0 ) through = true;
				else shots = true;
			}
			if ( !people && !shots ) return;
			Stops = !people ? MapStops.Shots : through && !shots ? MapStops.People : MapStops.Everything;
			foreach ( var shape in shapes )
			{
				if ( (shape.Tags & GeomTags.Character) == 0 && (people || (shape.Tags & GeomTags.ThroughLineOfFire) != 0) ) continue;
				for ( int i = 0; i < shape.Points.Length; i++ ) shape.Points[i] = FmdlCoordinates.Position( shape.Points[i] );
				Solid.Add( shape );
			}
		}
	}
}
