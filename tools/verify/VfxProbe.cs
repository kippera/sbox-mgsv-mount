using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// VFX=1: particle effects (.vfx). Every effect of the game is read (parse rate, node classes seen), made ready to play
/// (textures and models it names found or not, sound events known to the banks or not) and played headless; the
/// effects the mount hooks up (or VFX_EFFECTS=a,b) are listed one by one with their length, most particles alive at once,
/// extent, shapes and what is left out. VFX_PARTS=1 lists the EffectDescriptions of Survive's creature .parts files.
/// VFX_SIM=dir writes each listed effect's simulated particles per frame as CSV (for offline QA plots). VFX_SEED=n picks the run,
/// VFX_LOOP=seconds keeps each going that long before it is stopped.
/// VFX_DUMP=dir writes every .vfx out. VFX_NODES=1 prints each listed effect's nodes (properties as floats/ints) and links.
/// VFX_CLASS=FxLodVectorNode lists every distinct property set of that node class (raw bytes) and what it feeds.
/// </summary>
public static class VfxProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	/// <summary>The effects the mount hooks to Survive's creatures (see Code/Effects/SurviveEffects.cs).</summary>
	static readonly string[] Hooked =
	{
		"fx_ssd_chrzomhit04_s0", "fx_ssd_chrzomdst01_s0", "fx_ssd_expbomzom02_s5", "fx_ssd_chrbossmk05_s4", "fx_ssd_chrbosatk02_s5",
		"fx_ssd_smkchrkijbrt03_m1", "fx_ssd_chrkijfotsmk02_m1", "fx_ssd_mzfgg01_s0", "fx_ssd_mzfmsl01_s1", "fx_ssd_expmsl01_s4",
		"fx_ssd_exprexmsl01_s2", "fx_ssd_mchrexplscan01_l1", "fx_tpp_weplgtlinred01_s0",
	};

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "VFX" ) != "1" ) return 0;
		int failures = 0;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		var files = packages.WithExtension( "vfx" );
		Console.WriteLine( $"{game}: vfx: {files.Count} distinct paths ({watch.ElapsedMilliseconds} ms)" );
		if ( Env( "VFX_DUMP" ) is { } dir )
		{
			Directory.CreateDirectory( dir );
			foreach ( var f in files ) File.WriteAllBytes( Path.Combine( dir, Path.GetFileName( f.Path ) ), packages.Read( f ) );
		}

		// The class names in the table are the ones their hashes say
		int badNames = 0;
		foreach ( var type in VfxNodeTypes.All )
		{
			if ( type.Name.StartsWith( "Unnamed_", StringComparison.Ordinal ) ) continue;
			ulong hash = FmdlNames.Hash( type.Name ) & 0xFFFFFFFFFFFFUL;
			if ( hash != type.Hash ) { badNames++; Console.WriteLine( $"{game}: vfx: ! {type.Name} hashes to {hash:x12}, table says {type.Hash:x12}" ); }
		}
		int unnamed = VfxNodeTypes.All.Count( t => t.Role == VfxNodeRole.Unknown );
		Console.WriteLine( $"{game}: vfx: node classes known: {VfxNodeTypes.All.Count()} ({unnamed} by hash only), names checked against their hashes: {( badNames == 0 ? "all match" : badNames + " WRONG" )}" );
		failures += badNames;

		// Read everything
		watch.Restart();
		var effects = new Dictionary<string, VfxEffect>( StringComparer.OrdinalIgnoreCase );
		var census = new Dictionary<string, (int Files, int Nodes)>();
		int parsed = 0, notVfx = 0;
		var problems = new List<string>();
		foreach ( var f in files )
		{
			var bytes = packages.Read( f );
			if ( bytes.Length < 3 || bytes[0] != 'v' || bytes[1] != 'f' || bytes[2] != 'x' ) { notVfx++; continue; }
			try
			{
				var vfx = VfxFile.Read( bytes );
				parsed++;
				foreach ( var group in vfx.Nodes.GroupBy( n => n.TypeName ) )
				{
					census.TryGetValue( group.Key, out var c );
					census[group.Key] = (c.Files + 1, c.Nodes + group.Count());
				}
				var name = VfxCatalog.NameOf( f.Path );
				if ( !effects.ContainsKey( name ) ) effects[name] = VfxEffect.Build( vfx, name );
			}
			catch ( InvalidDataException e ) { problems.Add( $"{f.Path}: {e.Message}" ); }
		}
		int vfxCount = files.Count - notVfx;
		Console.WriteLine( $"{game}: vfx: parsed {parsed}/{vfxCount} to their last byte ({notVfx} files named .vfx aren't effects) in {watch.ElapsedMilliseconds} ms; "
			+ $"{census.Count} node classes in use, {census.Values.Sum( c => c.Nodes )} nodes" );
		foreach ( var p in problems.Take( 10 ) ) Console.WriteLine( $"{game}: vfx: ! {p}" );
		failures += problems.Count;
		if ( Env( "VFX_CLASS" ) is { } className )
		{
			// Every distinct property set of one node class, with how many effects use it and what its outputs feed
			var seen = new Dictionary<string, (int Count, string Example, HashSet<string> Feeds)>();
			foreach ( var (name, effect) in effects )
				foreach ( var node in effect.File.Nodes.Where( n => n.TypeName == className ) )
				{
					var key = string.Join( " ", node.Properties.Select( p => p.ElementSize == 0 ? "\"" + string.Join( "|", p.Strings ) + "\"" : Convert.ToHexString( p.Data ) ) );
					var feeds = effect.File.Edges.Where( e => e.From == node.Index ).Select( e => $"{effect.File.Nodes[e.To].TypeName}.{e.ToPort}" );
					if ( !seen.TryGetValue( key, out var entry ) ) entry = (0, name, new HashSet<string>());
					entry.Count++;
					entry.Feeds.UnionWith( feeds );
					seen[key] = entry;
				}
			foreach ( var (key, entry) in seen.OrderByDescending( x => x.Value.Count ) )
				Console.WriteLine( $"{game}: vfx: {className} x{entry.Count} [{key}] e.g. {entry.Example}, feeds {string.Join( ",", entry.Feeds )}" );
		}

		if ( Env( "VFX_CENSUS" ) == "1" )
			foreach ( var (type, c) in census.OrderByDescending( kv => kv.Value.Nodes ) )
				Console.WriteLine( $"{game}: vfx:   {type,-42} {c.Nodes,6} nodes in {c.Files,5} files" );

		// Shapes, textures, models and sounds over every effect
		var shapeKinds = new Dictionary<string, int>();
		var textures = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var models = new HashSet<ulong>();
		var events = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var effect in effects.Values )
			foreach ( var shape in effect.Shapes )
			{
				var key = shape.Kind == VfxShapeKind.Unsupported ? "left out: " + shape.Node.TypeName : shape.Kind.ToString();
				shapeKinds[key] = shapeKinds.TryGetValue( key, out var n ) ? n + 1 : 1;
				if ( shape.Material?.Texture != null ) textures.Add( shape.Material.Texture );
				if ( shape.Model != 0 ) models.Add( shape.Model );
			}
		foreach ( var effect in effects.Values )
			foreach ( var sound in effect.Sounds )
			{
				if ( sound.Event != null ) events.Add( sound.Event );
				if ( sound.StopEvent != null ) events.Add( sound.StopEvent );
			}
		Console.WriteLine( $"{game}: vfx: shapes: {string.Join( ", ", shapeKinds.OrderByDescending( kv => kv.Value ).Take( 14 ).Select( kv => $"{kv.Key} {kv.Value}" ) )}" );
		var missingTextures = textures.Where( t => !TextureExists( index, packages, t ) ).ToList();
		Console.WriteLine( $"{game}: vfx: textures named: {textures.Count}, found {textures.Count - missingTextures.Count}, missing {missingTextures.Count}" );
		foreach ( var t in missingTextures.Take( 5 ) ) Console.WriteLine( $"{game}: vfx:   missing texture {t}" );
		var catalog = new VfxCatalog( packages );
		var missingModels = models.Where( m => catalog.FindModel( m ) == null ).ToList();
		Console.WriteLine( $"{game}: vfx: models named: {models.Count}, found {models.Count - missingModels.Count}, missing {missingModels.Count}" );
		foreach ( var m in missingModels.Take( 5 ) ) Console.WriteLine( $"{game}: vfx:   missing model {m:x16}" );

		SoundLibrary library = null;
		if ( game == "survive" )
		{
			library = SoundLibrary.Build( SurviveSounds.Sources( index ) );
			int known = events.Count( e => library.HasEvent( WwiseBank.Fnv1Lower( e ) ) );
			Console.WriteLine( $"{game}: vfx: sound events named: {events.Count}, known to the banks {known}" );
		}

		// Every effect played headless
		watch.Restart();
		var summaries = new Dictionary<string, Summary>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, effect) in effects ) summaries[name] = Simulate( effect, null );
		var lengths = summaries.Values.Select( s => s.Seconds ).OrderBy( x => x ).ToList();
		var peaks = summaries.Values.Select( s => s.Peak ).OrderBy( x => x ).ToList();
		Console.WriteLine( $"{game}: vfx: played all {summaries.Count} headless in {watch.ElapsedMilliseconds} ms: length median {Median( lengths ):0.0} s (max {lengths.LastOrDefault():0.0}), "
			+ $"particles at once median {Median( peaks.Select( x => (float)x ).ToList() ):0}, max {peaks.LastOrDefault()}, effects that never end: {summaries.Values.Count( s => s.Endless )}" );

		// The effects the mount uses, one by one
		var listed = Env( "VFX_EFFECTS" )?.Split( ',' ) ?? ( game == "survive" ? Hooked : Array.Empty<string>() );
		string simDir = Env( "VFX_SIM" );
		if ( simDir != null ) Directory.CreateDirectory( simDir );
		var used = new HashSet<string>();
		var evaluated = new HashSet<string>();
		foreach ( var name in listed )
		{
			if ( !effects.TryGetValue( name, out var effect ) ) { Console.WriteLine( $"{game}: vfx: ! {name}: no such effect" ); failures++; continue; }
			StreamWriter csv = null;
			if ( simDir != null ) csv = new StreamWriter( Path.Combine( simDir, name + ".csv" ) );
			var s = Simulate( effect, csv );
			csv?.Dispose();
			foreach ( var node in effect.File.Nodes ) used.Add( node.TypeName );
			var kinds = string.Join( " ", effect.Shapes.GroupBy( x => x.Kind ).Select( g => $"{g.Key.ToString().ToLowerInvariant()} {g.Count()}" ) );
			var sounds = effect.Sounds.Count == 0 ? "" : " sounds " + string.Join( "/", effect.Sounds.Select( x => x.Event ?? x.StopEvent ) )
				+ ( library != null && effect.Sounds.Any( x => x.Event != null && !library.HasEvent( WwiseBank.Fnv1Lower( x.Event ) ) ) ? " (NOT ALL KNOWN)" : "" );
			Console.WriteLine( $"{game}: vfx: {name}: {effect.Frames} frames ({effect.Seconds:0.00} s), plays {s.Seconds:0.00} s, {s.Spawned} particles, at most {s.Peak} at once, "
				+ $"extent {s.Extent:0.0} m, largest {s.Largest:0.0} m; {effect.File.Nodes.Count} nodes; {kinds}{sounds}" );
			foreach ( var note in effect.Notes.Distinct().Take( 8 ) ) Console.WriteLine( $"{game}: vfx:     - {note}" );
			if ( Env( "VFX_NODES" ) == "1" ) DumpNodes( game, effect.File );
			if ( Env( "VFX_SHAPES" ) == "1" )
			{
				var shapePeaks = VfxPlayback.MeasurePeaks( effect );
				var shares = VfxPlayback.FairShares( effect, shapePeaks, 160 );
				for ( int k = 0; k < effect.Shapes.Count; k++ )
				{
					var shape = effect.Shapes[k];
					var e = shape.Emitter;
					Console.WriteLine( $"{game}: vfx:     {shape}: emit {e.Kind} delay {e.Delay} every {e.Interval} for {e.Length} x{e.MinCount}-{e.MaxCount} p{e.Probability:0.##}{( e.FirstLoopOnly ? " once" : "" )}; "
						+ $"peak {shapePeaks[k]}, share of 160 {( shares == null ? "all" : shares[k].ToString() )}; "
						+ $"life {shape.LifeFrames}+-{shape.LifeSpread}; cells {shape.CellMode} {shape.Columns}x{shape.Rows} #{shape.Cell}/{shape.CellCount}; {shape.Material?.Type} {( shape.Material?.Additive == true ? "add" : "blend" )} x{shape.Material?.Brightness:0.##} {shape.Material?.Texture}{( shape.Material?.NormalMap == true ? " (normal map)" : "" )}" );
				}
			}
		}
		if ( listed.Length > 0 )
		{
			var passed = used.Where( t => IsPassThrough( t ) ).ToList();
			Console.WriteLine( $"{game}: vfx: node classes in the listed effects: {used.Count}; worked out {used.Count - passed.Count}, passed through or left out {passed.Count}: {string.Join( ", ", passed )}" );
		}

		// The listed effects' textures, converted and cut into their cells as the runtime does
		if ( listed.Length > 0 )
		{
			var textureLibrary = new TextureLibrary( index, packages );
			int cut = 0, whole = 0, failed = 0, cellCount = 0, whitened = 0;
			var seen = new HashSet<string>();
			foreach ( var name in listed )
			{
				if ( !effects.TryGetValue( name, out var effect ) ) continue;
				foreach ( var shape in effect.Shapes )
				{
					var texture = shape.Material?.Texture;
					if ( texture == null || !seen.Add( texture + shape.Columns + "x" + shape.Rows + shape.Material.NormalMap ) ) continue;
					try
					{
						var source = VfxCatalog.FindTexture( index, packages, texture );
						var dds = source == null ? null : textureLibrary.ToDds( source, 1024, out _ );
						if ( dds == null ) { failed++; Console.WriteLine( $"{game}: vfx: ! texture {texture}: not found or not 2D" ); continue; }
						if ( shape.Material.NormalMap )
						{
							dds = DdsCells.WhiteWithAlpha( dds );
							if ( dds == null ) { failed++; Console.WriteLine( $"{game}: vfx: ! normal map {texture}: can't be whitened" ); continue; }
							whitened++;
						}
						int across = BitConverter.ToInt32( dds, 16 ) * shape.Rows, down = BitConverter.ToInt32( dds, 12 ) * shape.Columns;
						if ( across != down ) Console.WriteLine( $"{game}: vfx:   {name} {shape.Kind} {Path.GetFileNameWithoutExtension( texture )}: cells {(float)across / down:0.##} times as wide as high" );
						if ( shape.Columns * shape.Rows <= 1 ) { whole++; continue; }
						var cells = DdsCells.Cut( dds, shape.Columns, shape.Rows );
						if ( cells == null ) { failed++; Console.WriteLine( $"{game}: vfx: ! texture {texture}: can't cut {shape.Columns}x{shape.Rows}" ); continue; }
						cut++;
						cellCount += cells.Length;
						if ( Env( "VFX_CELLS" ) is { } cellDir )
						{
							Directory.CreateDirectory( cellDir );
							string stem = Path.GetFileNameWithoutExtension( texture );
							File.WriteAllBytes( Path.Combine( cellDir, stem + ".dds" ), dds );
							File.WriteAllBytes( Path.Combine( cellDir, stem + ".cell1.dds" ), cells[Math.Min( 1, cells.Length - 1 )] );
						}
					}
					catch ( Exception e ) { failed++; Console.WriteLine( $"{game}: vfx: ! texture {texture}: {e.Message}" ); }
				}
			}
			Console.WriteLine( $"{game}: vfx: listed effects' textures: {whole} whole, {cut} cut into {cellCount} cells ({whitened} normal maps whitened), {failed} failed" );
			failures += failed;
		}

		if ( Env( "VFX_PARTS" ) == "1" ) ListParts( game, packages );
		return failures;
	}

	/// <summary>Node classes the evaluator treats as pass-throughs or leaves out (mirrors VfxEffect's tables).</summary>
	static bool IsPassThrough( string type )
	{
		var t = VfxNodeTypes.Find( type );
		if ( t == null ) return true;
		switch ( t.Role )
		{
			case VfxNodeRole.Graph: case VfxNodeRole.Emit: case VfxNodeRole.Life: return type == "FxWindEmitNode" || type == "FxDistanceNumEmitNode" || type == "FxReceiveNumEmitNode";
			case VfxNodeRole.Material: return type == "FxDistortionMaterialNode";
			case VfxNodeRole.Program: return type != "FxSoundCallProgramEffectNode";
			case VfxNodeRole.Shape: return !( type is "FxSpriteRotShapeNode" or "FxSpriteShapeNode" or "FxPlaneRotShapeNode" or "FxPlaneShapeNode" or "FxPointLightShapeNode" or "FxModelShapeNode" or "FxCloneShapeNode" );
			default:
				return !( type is "FxConstVectorNode" or "FxColorVectorNode" or "FxRandomVectorNode" or "FxCompositionVectorNode" or "FxMultiplyVectorNode"
					or "FxTimeScaleVectorNode" or "FxKeyframeVectorNode" or "FxDragTimeVectorNode" or "FxUniformVelocityVectorNode" or "FxUniformVelocityTimeVectorNode"
					or "FxUniformAccelVectorNode" or "FxVelocityVerletVectorNode" or "FxUniformAccelTimeVectorNode" or "FxSpreadVectorNode" or "FxInterpolateLineVectorNode"
					or "FxReceiveVectorNode" or "FxGameTimeVectorNode" or "FxLodVectorNode" or "FxCameraAngleVectorNode" or "Unnamed_a19c5ab35d73" or "Unnamed_c562fcbd414e"
					or "FxUVMapVectorNode" or "FxUVMapRandomVectorNode" or "FxUVAnimeIntervalVectorNode" );
		}
	}

	sealed class Summary
	{
		public float Seconds, Extent, Largest;
		public int Peak, Spawned;
		public bool Endless;
	}

	static Summary Simulate( VfxEffect effect, StreamWriter csv )
	{
		var result = new Summary();
		float loop = float.TryParse( Env( "VFX_LOOP" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var kept ) ? kept : 0f;
		var playback = new VfxPlayback( effect, uint.TryParse( Env( "VFX_SEED" ), out var seed ) ? seed : 12345u, loop > 0, 512 );
		playback.Spawned = _ => result.Spawned++;
		const float step = 1f / VfxEffect.FramesPerSecond;
		int frame = 0;
		csv?.WriteLine( "frame,shape,kind,x,y,z,sx,sy,rot,r,g,b,a,cell,cols,rows,texture,additive" );
		while ( !playback.Finished )
		{
			if ( loop > 0 && frame * step >= loop ) playback.Stop();
			playback.Advance( frame == 0 ? 0f : step );
			result.Peak = Math.Max( result.Peak, playback.Particles.Count );
			foreach ( var p in playback.Particles )
			{
				var pos = new Vector3( p.Position.X, p.Position.Y, p.Position.Z );
				if ( float.IsFinite( pos.Length() ) ) result.Extent = Math.Max( result.Extent, pos.Length() );
				float size = MathF.Max( MathF.Abs( p.Size.X ), MathF.Abs( p.Size.Y ) );
				if ( float.IsFinite( size ) && p.Shape.Kind != VfxShapeKind.Light ) result.Largest = Math.Max( result.Largest, size );
				if ( csv != null )
				{
					var shape = p.Shape;
					csv.WriteLine( string.Join( ",", new object[] { frame, shape.Node.Index, shape.Kind, F( p.Position.X ), F( p.Position.Y ), F( p.Position.Z ),
						F( shape.Kind == VfxShapeKind.Light ? p.Range : p.Size.X ), F( p.Size.Y ), F( p.Rotation.X ),
						F( p.Colour.X * ( shape.Material?.Brightness ?? 1f ) ), F( p.Colour.Y * ( shape.Material?.Brightness ?? 1f ) ), F( p.Colour.Z * ( shape.Material?.Brightness ?? 1f ) ),
						F( p.Colour.W ), p.Cell, shape.Columns, shape.Rows, shape.Material?.Texture ?? "", shape.Material?.Additive == true ? 1 : 0 } ) );
				}
			}
			frame++;
			if ( frame > 60 * 30 ) { result.Endless = true; break; }
		}
		result.Seconds = frame * step;
		return result;
	}

	static string F( float value ) => float.IsFinite( value ) ? value.ToString( "0.####", CultureInfo.InvariantCulture ) : "0";

	static float Median( List<float> sorted ) => sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];

	static bool TextureExists( FileIndex index, PackageIndex packages, string path ) =>
		VfxCatalog.FindTexture( index, packages, path ) != null;

	/// <summary>Prints every node of <paramref name="file"/> with its properties and the links into it.</summary>
	static void DumpNodes( string game, VfxFile file )
	{
		foreach ( var node in file.Nodes )
		{
			var parts = new List<string>();
			for ( int i = 0; i < node.Properties.Length; i++ )
			{
				var p = node.Properties[i];
				if ( p.ElementSize == 0 ) { parts.Add( $"{i}:\"{string.Join( "|", p.Strings )}\"" ); continue; }
				var values = new List<string>();
				for ( int k = 0; k < Math.Min( p.Count, 8 ); k++ )
				{
					if ( p.ElementSize == 16 ) { var v = node.Vector( i, k ); values.Add( $"({v.X:0.###} {v.Y:0.###} {v.Z:0.###} {v.W:0.###})" ); }
					else if ( p.ElementSize == 4 ) { float f = node.Float( i, k ); int n = node.Int( i, k ); values.Add( float.IsFinite( f ) && MathF.Abs( f ) > 1e-6f && MathF.Abs( f ) < 1e7f ? f.ToString( "0.###", CultureInfo.InvariantCulture ) : n.ToString() ); }
					else if ( p.ElementSize == 1 ) values.Add( node.Bool( i, k ) ? "1" : "0" );
					else values.Add( node.UInt64( i, k ).ToString( "x" ) );
				}
				parts.Add( $"{i}:{string.Join( ",", values )}{( p.Count > 8 ? $"..({p.Count})" : "" )}" );
			}
			var ins = file.Edges.Where( e => e.To == node.Index ).Select( e => $"{e.ToPort}<-{e.From}.{e.FromPort}" );
			Console.WriteLine( $"{game}: vfx:   node {node.Index} {node.TypeName} [{string.Join( " ", parts )}] in {string.Join( " ", ins )}" );
		}
	}

	static void ListParts( string game, PackageIndex packages )
	{
		int count = 0;
		foreach ( var file in packages.WithExtension( "parts" ) )
		{
			if ( file.Path == null || !file.Path.StartsWith( "/Assets/ssd/parts/", StringComparison.OrdinalIgnoreCase ) ) continue;
			PartsFile parts;
			try { parts = PartsFile.Read( file.Path, packages.Read( file ) ); }
			catch ( Exception ) { continue; }
			var effects = parts.Data.OfClass( "EffectDescription" ).ToList();
			if ( effects.Count == 0 ) continue;
			count++;
			if ( Env( "VFX_PARTS_ALL" ) != "1" && count > 12 ) continue;
			Console.WriteLine( $"{game}: vfx: parts {file.Path}: {effects.Count} effects" );
			foreach ( var entity in effects.Take( 6 ) )
			{
				var props = entity.Properties.Where( p => p.Count > 0 ).Select( p => $"{p.Name}={string.Join( "|", p.Values.Take( 3 ).Select( v => v is FoxDataString s ? s.Text : v?.ToString() ) )}" );
				Console.WriteLine( $"{game}: vfx:     {string.Join( " ", props )}" );
			}
		}
		Console.WriteLine( $"{game}: vfx: .parts files with EffectDescriptions: {count}" );
	}
}
