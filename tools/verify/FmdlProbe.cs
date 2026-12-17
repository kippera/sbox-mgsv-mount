using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Offline checks of every .fmdl model in a game (all live inside fpk/fpkd packages). Enabled with FMDL=1.
///   FMDL=1            parse every fmdl in every package: counts, failures, versions, vertex layouts, vertex/triangle
///                     totals, histograms of shaders, techniques, texture roles, parameter roles and mesh group names,
///                     mesh flags, LOD spans, triangle winding against the stored normals, and how many texture
///                     references resolve to an .ftex in the file index
///   FMDL_DICT=path    extra name dictionary (one name per line, e.g. mgsv-lookup-strings FmdlTool/fmdl_dictionary.txt)
///                     for TPP's hashed bone, mesh group and material names
///   FMDL_TOP=n        histogram length (default 40)
///   FMDL_LIST=text    print every distinct fmdl path containing the text ("/" lists all), with its mesh and vertex counts
///   FMDL_DUMP=a,b,..  also write each fmdl whose path contains one of the texts as Wavefront OBJ (raw Fox Engine
///                     coordinates, uv0, normals, one group per mesh) plus a .txt describing groups, flags and materials
///                     with resolved texture paths, into FMDL_OUT (default ./fmdl_dump). FMDL_LOD=n dumps level of detail n
///                     instead of the highest (file name gets "_lodN").
/// </summary>
public static class FmdlProbe
{
	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "FMDL" ) != "1" ) return 0;

		var fmdlNames = FmdlNames.CreateDefault();
		var dictPath = Environment.GetEnvironmentVariable( "FMDL_DICT" );
		if ( !string.IsNullOrEmpty( dictPath ) )
			using ( var reader = File.OpenText( dictPath ) ) fmdlNames.Load( reader );
		int top = int.TryParse( Environment.GetEnvironmentVariable( "FMDL_TOP" ), out var t ) ? t : 40;
		var dumps = (Environment.GetEnvironmentVariable( "FMDL_DUMP" ) ?? "").Split( new[] { ',' }, StringSplitOptions.RemoveEmptyEntries );
		var dumpDir = Environment.GetEnvironmentVariable( "FMDL_OUT" ) ?? "fmdl_dump";
		var list = Environment.GetEnvironmentVariable( "FMDL_LIST" );
		var listed = new ConcurrentBag<string>();
		Console.WriteLine( $"{game}: fmdl: {fmdlNames.Count} names known" );

		var watch = Stopwatch.StartNew();
		var stats = new Stats();
		var packages = index.Files.Where( f => f.Entry.Extension == "fpk" || f.Entry.Extension == "fpkd" ).ToList();
		var seen = new ConcurrentDictionary<string, bool>();
		var dumped = new ConcurrentDictionary<string, bool>();

		Parallel.ForEach( packages, new ParallelOptions { MaxDegreeOfParallelism = 8 }, package =>
		{
			FpkFile fpk;
			try
			{
				fpk = FpkFile.Read( package.Read() );
				fpk.ResolveNames( names );
			}
			catch ( Exception e )
			{
				stats.Error( $"{package.Entry.Name}: package: {e.Message}" );
				return;
			}

			foreach ( var entry in fpk.Entries )
			{
				if ( entry.Extension != "fmdl" ) continue;
				Interlocked.Increment( ref stats.Instances );
				string key = entry.Name ?? BitConverter.ToString( entry.Md5 );
				if ( !seen.TryAdd( key, true ) ) continue;

				FmdlFile model;
				try
				{
					model = FmdlFile.Read( fpk.GetData( entry ).Span, fmdlNames );
				}
				catch ( Exception e )
				{
					Interlocked.Increment( ref stats.Failed );
					stats.Error( $"{package.Entry.Name}:{entry.Name ?? entry.StoredName}: {e.Message}" );
					continue;
				}

				stats.Add( model, index );

				if ( list != null && entry.Name != null && entry.Name.IndexOf( list, StringComparison.OrdinalIgnoreCase ) >= 0 )
				{
					var b = model.Bounds;
					listed.Add( $"{entry.Name}  meshes {model.Meshes.Count} verts {model.Meshes.Sum( m => m.VertexCount )} bones {model.Bones.Count}"
						+ (b != null ? $" size {b.Max.X - b.Min.X:0.00} x {b.Max.Y - b.Min.Y:0.00} x {b.Max.Z - b.Min.Z:0.00}" : "") );
				}

				if ( entry.Name != null && dumps.Any( d => entry.Name.IndexOf( d, StringComparison.OrdinalIgnoreCase ) >= 0 ) && dumped.TryAdd( entry.Name, true ) )
					Dump( model, entry.Name, index, fmdlNames, dumpDir );
			}
		} );

		foreach ( var line in listed.OrderBy( x => x ) ) Console.WriteLine( $"{game}: {line}" );
		stats.Print( game, top, watch.Elapsed.TotalSeconds );
		return stats.Failed;
	}

	sealed class Stats
	{
		public int Instances, Failed, Models, Meshes, Groups, Bones, Materials, Skinned, EightWeight;
		public long Vertices, Triangles, LowerLodTriangles;
		public long WindingAgree, WindingDisagree, OutsideBounds;
		public int LodSpanMatchesMain, LodSpanDiffers, UnnamedNames, NamedNames;
		public int TextureRefs, TextureResolved, TextureMissingWithOtherExtension, BonesConsistent, BonesInconsistent, DefaultHidden;
		readonly ConcurrentDictionary<string, int> versions = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> layouts = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> shaders = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> techniques = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> textureRoles = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> parameterRoles = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> groupNames = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> flags = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> lodCounts = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> uvSets = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> heights = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, int> skipHints = new ConcurrentDictionary<string, int>();
		readonly ConcurrentDictionary<string, string> noGroup = new ConcurrentDictionary<string, string>();
		readonly ConcurrentBag<string> badBones = new ConcurrentBag<string>();
		readonly ConcurrentDictionary<string, string> unresolved = new ConcurrentDictionary<string, string>();
		readonly ConcurrentBag<string> errors = new ConcurrentBag<string>();
		readonly object sync = new object();

		Dictionary<ulong, string> pathHashes;
		readonly ConcurrentDictionary<string, int> unresolvedTypes = new ConcurrentDictionary<string, int>();

		// Every visible file's path hash without its extension bits -> the extensions stored under it, to tell
		// "missing" from "stored under another type"
		Dictionary<ulong, string> PathHashes( FileIndex index )
		{
			lock ( sync )
				return pathHashes ??= index.Files.GroupBy( f => f.Entry.Hash & 0x7FFFFFFFFFFFF )
					.ToDictionary( g => g.Key, g => string.Join( "+", g.Select( f => f.Entry.Extension ?? "?" ).OrderBy( x => x ) ) );
		}

		static void Count( ConcurrentDictionary<string, int> map, string key ) => map.AddOrUpdate( key ?? "(null)", 1, ( _, n ) => n + 1 );

		public void Error( string text ) { if ( errors.Count < 200 ) errors.Add( text ); }

		public void Add( FmdlFile model, FileIndex index )
		{
			Count( versions, model.Version.ToString( "0.00", CultureInfo.InvariantCulture ) );
			Count( lodCounts, model.LodCount.ToString() );
			var b = model.Bounds;
			if ( b != null ) Count( heights, $"{Math.Round( b.Max.Y - b.Min.Y )} m tall" );

			long verts = 0, tris = 0, lower = 0, agree = 0, disagree = 0, outside = 0;
			int lodMain = 0, lodDiff = 0, skinned = 0, eight = 0;
			foreach ( var mesh in model.Meshes )
			{
				verts += mesh.VertexCount;
				tris += mesh.Indices.Length / 3;
				for ( int l = 1; l < mesh.LodIndices.Length; l++ ) lower += mesh.LodIndices[l].Length / 3;
				Count( layouts, mesh.Layout );
				Count( flags, FlagText( mesh ) );
				Count( uvSets, string.Join( "", Enumerable.Range( 0, 4 ).Select( i => mesh.Uvs[i] != null ? i.ToString() : "-" ) ) );
				if ( mesh.BoneWeights != null ) skinned++;
				if ( mesh.BoneWeights2 != null ) eight++;
				if ( mesh.LodIndices[0].AsSpan().SequenceEqual( mesh.Indices ) ) lodMain++; else lodDiff++;

				// Winding: does (b - a) x (c - a) point the way the stored normals do? (counter-clockwise front faces)
				if ( mesh.Normals != null )
				{
					var p = mesh.Positions; var n = mesh.Normals; var ix = mesh.Indices;
					for ( int i = 0; i + 2 < ix.Length; i += 3 )
					{
						var face = Vector3.Cross( p[ix[i + 1]] - p[ix[i]], p[ix[i + 2]] - p[ix[i]] );
						if ( face.LengthSquared() < 1e-14f ) continue;
						float d = Vector3.Dot( face, n[ix[i]] + n[ix[i + 1]] + n[ix[i + 2]] );
						if ( d > 0 ) agree++; else if ( d < 0 ) disagree++;
					}
				}

				if ( b != null )
					foreach ( var v in mesh.Positions )
						if ( v.X < b.Min.X - 0.01f || v.Y < b.Min.Y - 0.01f || v.Z < b.Min.Z - 0.01f || v.X > b.Max.X + 0.01f || v.Y > b.Max.Y + 0.01f || v.Z > b.Max.Z + 0.01f ) outside++;
			}

			// What marks meshes that shouldn't be drawn: shadow proxies, hidden variants, LOD-like names
			foreach ( var mesh in model.Meshes )
			{
				var material = model.Materials[mesh.Material];
				bool shadowShader = material.ShaderHash == FmdlNames.Hash( "fox_3dndw_shadow" );
				bool shadowOnly = mesh.Has( FmdlMeshFlags.ShadowOnly );
				if ( shadowShader || shadowOnly ) Count( skipHints, $"mesh shadow: shader fox_3dndw_shadow={shadowShader} ShadowOnly flag={shadowOnly}" );
				var group = mesh.MeshGroup >= 0 ? model.MeshGroups[mesh.MeshGroup] : null;
				if ( group != null && group.Invisible ) Count( skipHints, "mesh in an invisible group" );
				if ( group == null ) { Count( skipHints, "mesh in no group" ); if ( noGroup.Count < 5 ) noGroup.TryAdd( model.GetHashCode().ToString(), $"{model.Meshes.Count} meshes, groups " + string.Join( " ", model.MeshGroups.Select( g => g.Meshes.Count.ToString() ) ) ); }
				if ( mesh.Has( FmdlMeshFlags.NoDepthWrite ) && !mesh.Has( FmdlMeshFlags.Blend ) ) Count( skipHints, "mesh NoDepthWrite without Blend (decal-like)" );
			}
			foreach ( var group in model.MeshGroups )
			{
				string name = group.Name ?? "";
				bool iv = name.EndsWith( "_IV", StringComparison.Ordinal ) || name.Contains( "_IV_" );
				if ( iv || group.Invisible ) Count( skipHints, $"group name has _IV={iv}, Invisible flag={group.Invisible}" );
				foreach ( var tag in new[] { "LOD", "NDW", "sh_", "shadow", "COL", "col_", "_bre", "BRE" } )
					if ( name.IndexOf( tag, StringComparison.Ordinal ) >= 0 ) Count( skipHints, $"group name contains '{tag}' (Invisible={group.Invisible})" );
			}

			// Is a bone's world position its parent's world position plus its local position?
			int bonesOk = 0, bonesBad = 0, hidden = 0;
			foreach ( var bone in model.Bones )
			{
				var parent = bone.Parent >= 0 ? model.Bones[bone.Parent].WorldPosition : Vector4.Zero;
				var expect = new Vector3( parent.X + bone.LocalPosition.X, parent.Y + bone.LocalPosition.Y, parent.Z + bone.LocalPosition.Z );
				if ( Vector3.Distance( expect, new Vector3( bone.WorldPosition.X, bone.WorldPosition.Y, bone.WorldPosition.Z ) ) < 1e-3f ) bonesOk++;
				else
				{
					bonesBad++;
					if ( badBones.Count < 12 ) badBones.Add( $"{bone.Name ?? bone.NameHash.ToString( "x12" )} parent {bone.Parent} local {bone.LocalPosition} world {bone.WorldPosition} parentWorld {parent} (model with {model.Bones.Count} bones, version {model.Version})" );
				}
			}
			foreach ( var mesh in model.Meshes ) if ( !model.IsVisibleByDefault( mesh ) ) hidden++;

			int named = 0, unnamed = 0;
			foreach ( var group in model.MeshGroups ) { Count( groupNames, group.Name ?? "#" + group.NameHash.ToString( "x12" ) ); if ( group.Name != null ) named++; else unnamed++; }
			foreach ( var bone in model.Bones ) { if ( bone.Name != null ) named++; else unnamed++; }
			foreach ( var material in model.Materials )
			{
				if ( material.Name != null ) named++; else unnamed++;
				Count( shaders, material.Shader ?? "#" + material.ShaderHash.ToString( "x12" ) );
				Count( techniques, material.Technique ?? "#" + material.TechniqueHash.ToString( "x12" ) );
				foreach ( var slot in material.Textures ) Count( textureRoles, slot.Role ?? "#" + slot.RoleHash.ToString( "x12" ) );
				foreach ( var parameter in material.Parameters ) Count( parameterRoles, parameter.Role ?? "#" + parameter.RoleHash.ToString( "x12" ) );
			}

			int refs = 0, resolved = 0, otherExtension = 0;
			foreach ( var texture in model.Textures )
			{
				refs++;
				if ( FmdlTextureResolver.TryResolve( texture, index, out _ ) ) { resolved++; continue; }
				string key = texture.PathHash != 0 ? texture.PathHash.ToString( "x16" ) : texture.FtexPath;
				if ( unresolved.Count < 30 ) unresolved.TryAdd( key, texture.FileName );
				if ( texture.PathHash != 0 && PathHashes( index ).TryGetValue( texture.PathHash & 0x7FFFFFFFFFFFF, out var others ) )
				{
					otherExtension++;
					Count( unresolvedTypes, others );
				}
				else Count( unresolvedTypes, "nothing" );
			}

			lock ( sync )
			{
				Models++; Meshes += model.Meshes.Count; Groups += model.MeshGroups.Count; Bones += model.Bones.Count; Materials += model.Materials.Count;
				Vertices += verts; Triangles += tris; LowerLodTriangles += lower; WindingAgree += agree; WindingDisagree += disagree; OutsideBounds += outside;
				LodSpanMatchesMain += lodMain; LodSpanDiffers += lodDiff; Skinned += skinned; EightWeight += eight;
				NamedNames += named; UnnamedNames += unnamed; BonesConsistent += bonesOk; BonesInconsistent += bonesBad; DefaultHidden += hidden;
				TextureRefs += refs; TextureResolved += resolved; TextureMissingWithOtherExtension += otherExtension;
			}
		}

		static string FlagText( FmdlMesh mesh )
		{
			var parts = new List<string>();
			foreach ( FmdlMeshFlags flag in Enum.GetValues( typeof( FmdlMeshFlags ) ) )
				if ( flag != FmdlMeshFlags.None && mesh.Has( flag ) ) parts.Add( flag.ToString() );
			if ( mesh.Has( FmdlMeshFlags.Blend ) ) parts.Add( "mode" + mesh.BlendMode );
			uint other = mesh.Flags & ~0x67FFu & ~0xFu;
			if ( other != 0 ) parts.Add( "other=" + other.ToString( "x" ) );
			return parts.Count == 0 ? "opaque" : string.Join( "+", parts );
		}

		static string Pct( long part, long whole ) => whole == 0 ? "-" : (100.0 * part / whole).ToString( "0.0", CultureInfo.InvariantCulture ) + "%";

		static void Histogram( string game, string title, ConcurrentDictionary<string, int> map, int top )
		{
			Console.WriteLine( $"{game}: fmdl {title} ({map.Count} distinct): " + string.Join( ", ", map.OrderByDescending( x => x.Value ).Take( top ).Select( x => $"{x.Key} {x.Value}" ) ) );
		}

		public void Print( string game, int top, double seconds )
		{
			Console.WriteLine( $"{game}: fmdl: {Instances} fmdl entries in packages, {Models + Failed} distinct, {Models} parsed, {Failed} failed ({seconds:0.0} s)" );
			Console.WriteLine( $"{game}: fmdl: {Meshes} meshes, {Groups} mesh groups, {Bones} bones, {Materials} materials; {Vertices} vertices, {Triangles} LOD0 triangles, {LowerLodTriangles} lower-LOD triangles" );
			Console.WriteLine( $"{game}: fmdl: {Skinned} meshes skinned, {EightWeight} with a second weight set; LOD0 span == main span for {LodSpanMatchesMain}, differs {LodSpanDiffers}" );
			Console.WriteLine( $"{game}: fmdl: winding vs normals: {WindingAgree} agree (counter-clockwise front), {WindingDisagree} disagree ({Pct( WindingAgree, WindingAgree + WindingDisagree )} agree); {OutsideBounds} vertices outside the model box" );
			Console.WriteLine( $"{game}: fmdl: bones with world == parent world + local: {BonesConsistent}, not: {BonesInconsistent}; meshes hidden by default (shadow-only or invisible group): {DefaultHidden}" );
			Console.WriteLine( $"{game}: fmdl: names: {NamedNames} known, {UnnamedNames} unknown ({Pct( NamedNames, NamedNames + UnnamedNames )})" );
			Console.WriteLine( $"{game}: fmdl: texture references: {TextureRefs}, resolved to an ftex in the file index {TextureResolved} ({Pct( TextureResolved, TextureRefs )}); unresolved with the same path under another extension: {TextureMissingWithOtherExtension}" );
			Histogram( game, "versions", versions, top );
			Histogram( game, "LOD counts", lodCounts, top );
			Histogram( game, "model heights", heights, 12 );
			Histogram( game, "vertex layouts (stream:usage/type)", layouts, top );
			Histogram( game, "uv sets", uvSets, top );
			Histogram( game, "mesh flags", flags, top );
			Histogram( game, "shaders", shaders, top );
			Histogram( game, "techniques", techniques, top );
			Histogram( game, "texture roles", textureRoles, top );
			Histogram( game, "parameter roles", parameterRoles, top );
			Histogram( game, "mesh group names", groupNames, top );
			Histogram( game, "skip hints", skipHints, top );
			foreach ( var item in badBones ) Console.WriteLine( $"{game}: fmdl: bone: {item}" );
			foreach ( var item in noGroup ) Console.WriteLine( $"{game}: fmdl: mesh in no group: {item.Value}" );
			Histogram( game, "unresolved textures: what the index holds under the same path", unresolvedTypes, top );
			foreach ( var item in unresolved.Take( 15 ) ) Console.WriteLine( $"{game}: fmdl: unresolved texture {item.Key} ({item.Value})" );
			foreach ( var error in errors.Take( 40 ) ) Console.WriteLine( $"{game}: fmdl ! {error}" );
		}
	}

	/// <summary>Writes a model as OBJ (raw coordinates) plus a description, for offline renders.</summary>
	static void Dump( FmdlFile model, string path, FileIndex index, FmdlNames names, string dir )
	{
		Directory.CreateDirectory( dir );
		int lod = int.TryParse( Environment.GetEnvironmentVariable( "FMDL_LOD" ), out var l ) ? l : 0;
		string stem = Path.GetFileNameWithoutExtension( path ) + (lod > 0 ? "_lod" + lod : "");
		var inv = CultureInfo.InvariantCulture;
		var obj = new StringBuilder();
		var info = new StringBuilder();
		info.AppendLine( $"path {path}" );
		info.AppendLine( $"version {model.Version.ToString( inv )} lods {model.LodCount} bones {model.Bones.Count}" );
		var bb = model.Bounds;
		if ( bb != null ) info.AppendLine( $"bounds min {bb.Min.X.ToString( inv )} {bb.Min.Y.ToString( inv )} {bb.Min.Z.ToString( inv )} max {bb.Max.X.ToString( inv )} {bb.Max.Y.ToString( inv )} {bb.Max.Z.ToString( inv )}" );
		for ( int g = 0; g < model.MeshGroups.Count; g++ )
		{
			var group = model.MeshGroups[g];
			info.AppendLine( $"group {g} {group.Name ?? group.NameHash.ToString( "x12" )} parent {group.Parent} flags {group.Flags} meshes {string.Join( ",", group.Meshes )}" );
		}
		for ( int m = 0; m < model.Materials.Count; m++ )
		{
			var material = model.Materials[m];
			info.AppendLine( $"material {m} {material.Name ?? material.NameHash.ToString( "x12" )} shader {material.Shader ?? material.ShaderHash.ToString( "x12" )} technique {material.Technique ?? material.TechniqueHash.ToString( "x12" )}" );
			foreach ( var slot in material.Textures )
			{
				var texture = model.Textures[slot.Texture];
				FmdlTextureResolver.TryResolve( texture, index, out var location );
				info.AppendLine( $"  texture {slot.Role ?? slot.RoleHash.ToString( "x12" )} = {texture.FtexPath ?? texture.PathHash.ToString( "x16" )} {(location != null ? "[" + location.Archive.Name + "]" : "(missing)")}" );
			}
			foreach ( var p in material.Parameters )
				info.AppendLine( $"  param {p.Role ?? p.RoleHash.ToString( "x12" )} = {p.Value.X.ToString( inv )} {p.Value.Y.ToString( inv )} {p.Value.Z.ToString( inv )} {p.Value.W.ToString( inv )}" );
		}
		foreach ( var bone in model.Bones.Take( 400 ) )
			info.AppendLine( $"bone {bone.Name ?? bone.NameHash.ToString( "x12" )} parent {bone.Parent} world {bone.WorldPosition.X.ToString( inv )} {bone.WorldPosition.Y.ToString( inv )} {bone.WorldPosition.Z.ToString( inv )}" );

		int baseVertex = 1;
		foreach ( var mesh in model.Meshes )
		{
			var group = mesh.MeshGroup >= 0 ? model.MeshGroups[mesh.MeshGroup] : null;
			info.AppendLine( $"mesh {mesh.Index} group {mesh.MeshGroup} material {mesh.Material} flags {mesh.Flags:x} verts {mesh.VertexCount} tris {mesh.Indices.Length / 3} lods {string.Join( "/", mesh.LodIndices.Select( l => l.Length / 3 ) )} layout {mesh.Layout}" );
			obj.AppendLine( $"o mesh{mesh.Index}_{(group?.Name ?? "g" + mesh.MeshGroup)}_m{mesh.Material}_f{mesh.Flags:x}" );
			foreach ( var p in mesh.Positions ) obj.AppendLine( $"v {p.X.ToString( inv )} {p.Y.ToString( inv )} {p.Z.ToString( inv )}" );
			var uv = mesh.Uvs[0];
			for ( int i = 0; i < mesh.VertexCount; i++ ) obj.AppendLine( uv != null ? $"vt {uv[i].X.ToString( inv )} {uv[i].Y.ToString( inv )}" : "vt 0 0" );
			for ( int i = 0; i < mesh.VertexCount; i++ )
			{
				var n = mesh.Normals != null ? mesh.Normals[i] : Vector3.UnitY;
				obj.AppendLine( $"vn {n.X.ToString( inv )} {n.Y.ToString( inv )} {n.Z.ToString( inv )}" );
			}
			var indices = mesh.LodIndices[Math.Min( lod, mesh.LodIndices.Length - 1 )];
			for ( int i = 0; i + 2 < indices.Length; i += 3 )
			{
				int a = indices[i] + baseVertex, b = indices[i + 1] + baseVertex, c = indices[i + 2] + baseVertex;
				obj.AppendLine( $"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}" );
			}
			baseVertex += mesh.VertexCount;
		}
		File.WriteAllText( Path.Combine( dir, stem + ".obj" ), obj.ToString() );
		File.WriteAllText( Path.Combine( dir, stem + ".txt" ), info.ToString() );
	}
}
