using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using FoxEngine.Formats;

/// <summary>
/// Part of MAP=1: a level's background sounds (every event in the banks, all of it read, decoded and heard where it
/// should be) and its effects (every one there and playing). MAP_HEAR="x,y,z;..." lists what is heard at places (Fox metres).
/// </summary>
static class MapSoundProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	static SoundLibrary library;

	public static void Check( MapEntry map, FileIndex index, PackageIndex packages, FoxDataNames names, Action<bool, string> expect, Vector3? start = null )
	{
		CheckSounds( map, index, packages, names, expect, start ?? map.Start );
		CheckEffects( map, index, packages, names, expect );
	}

	static void CheckSounds( MapEntry map, FileIndex index, PackageIndex packages, FoxDataNames names, Action<bool, string> expect, Vector3 start )
	{
		var ambience = MapAmbience.Read( map, packages, names );
		if ( ambience == null ) return;
		library ??= SoundLibrary.Build( map.Partial ? SurviveSounds.Sources( index ) : TppSounds.Sources( index ) );
		var nodes = new WwiseNodes( library );
		var events = ambience.Events().ToDictionary( e => e, e => AmbientEvent.Read( library, nodes, e ) );
		expect( ambience.Problems.Count == 0 && (ambience.Cells > 0 || map.SoundGrid == null) && ambience.Areas.Count > 0 && (ambience.Sources.Count > 0 && ambience.Situation != null || map.SoundGrid == null),
			$"sounds: {ambience.Situation}, {ambience.Ground.Count( g => g != null )} kinds of ground on {ambience.Cells} cells, {ambience.Areas.Count} areas, {ambience.Sources.Count} sources at {ambience.Sources.Sum( s => s.Shapes.Count )} places; {string.Join( "; ", ambience.Problems )}" );
		if ( Env( "MAP_TREE" ) is { } tree && events.TryGetValue( tree, out var shown ) && shown != null )
		{
			void Show( WwiseNode node, uint id, int depth )
			{
				library.TryGetObject( id, out _, out var obj );
				Console.WriteLine( $"     {new string( ' ', depth * 2 )}{id} type {obj.Type} {(node == null ? "not read" : $"wem {node.Wem} volume {node.Volume} continuous {node.Continuous} rounds {node.Rounds} endless {node.Endless} curves {string.Join( " ", node.Curves.Select( c => $"{c.Parameter:x}>{c.Target}[{string.Join( ";", c.Points.Select( p => $"{p.X:0.#}:{p.Y:0.##}" ) )}]" ) )}")}" );
				if ( node != null && depth < 6 ) foreach ( var child in node.Children ) Show( nodes.Get( child ), child, depth + 1 );
			}
			foreach ( var part in shown.Parts ) { foreach ( var above in part.Chain.Skip( 1 ) ) Console.WriteLine( $"     in {above.Id} volume {above.Volume} curves {string.Join( " ", above.Curves.Select( c => $"{c.Parameter:x}>{c.Target}*{c.Scaling}[{string.Join( ";", c.Points.Select( p => $"{p.X:0.#}:{p.Y:0.##}" ) )}]" ) )}" ); Show( part.Target, part.Target.Id, 0 ); }
		}
		var none = events.Where( e => e.Value == null ).Select( e => e.Key ).ToList();
		if ( map.Partial ) CheckNodes( expect );
		using var stream = File.OpenRead( Path.Combine( Program.GameDir( "gz" ), VoiceLines.Executable( true ) ) );
		var books = new WwiseCodebooks( WwiseCodebooks.Find( stream, out _ ) );
		var bad = new List<string>();
		var wems = new HashSet<(uint, int)>();
		long bytes = 0;
		int packed = 0, made = 0;
		var lengths = new Dictionary<uint, float>();
		float Length( uint wem ) => lengths.TryGetValue( wem, out float seconds ) ? seconds : 1;
		var random = new Random( 1 );
		// Nothing but what Wwise makes itself
		bool Made( WwiseNode node ) => node == null || (node.Type == WwiseBank.SoundType ? node.Wem == 0 : node.Children.All( c => Made( nodes.Get( c ) ) ));
		foreach ( var (name, ev) in events )
			foreach ( var part in ev?.Parts ?? new List<AmbientPart>() )
			{
				if ( part.Target.Type == WwiseBank.RandomSequenceType && !part.Repeats ) Console.WriteLine( $"     {name}: {part.Target.Id} plays once ({part.Target.Rounds} rounds, continuous {part.Target.Continuous})" );
				bool played = false;
				if ( part.Target.Type == WwiseBank.SoundType && part.Target.Wem == 0 ) made++;
				for ( int i = 0; i < 60; i++ )
				{
					var shots = part.Choose( nodes, random, Length, out _ );
					if ( shots.Count == 0 && part.Target.Type != WwiseBank.SoundType && i == 59 && !played ) { if ( Made( part.Target ) ) { made++; break; } bad.Add( $"{name}: {part.Target.Id} plays nothing" ); break; }
					played |= shots.Count > 0;
					foreach ( var shot in shots )
					{
						if ( !wems.Add( (shot.Wem, (int)shot.LowPass) ) ) continue;
						string problem = "not in the archives";
						var clip = library.ReadWem( shot.Wem ) is { } data ? WwiseAudio.Decode( data, name, books, 2, out problem ) : null;
						if ( clip == null ) { bad.Add( $"{name}: {shot.Wem} doesn't decode: {problem}" ); continue; }
						bytes += clip.Data.Length;
						lengths[shot.Wem] = clip.Seconds;
						if ( !clip.Pcm ) packed++;
						if ( clip.Pcm && clip.Bits == 16 && shot.LowPass > 0 )
						{
							float Loud( byte[] pcm ) { double sum = 0; for ( int k = 0; k + 1 < pcm.Length; k += 2 ) sum += Math.Pow( BitConverter.ToInt16( pcm, k ), 2 ); return (float)Math.Sqrt( sum / Math.Max( pcm.Length / 2, 1 ) ); }
							float was = Loud( clip.Data ), now = Loud( AmbientFilter.LowPass( clip.Data, clip.Channels, clip.Rate, shot.LowPass ) );
							if ( !(now <= was * 1.02f) ) bad.Add( $"{name}: {shot.Wem} filtered got louder ({was} to {now})" );
						}
					}
				}
			}
		expect( none.Count * (map.Partial ? 2 : 10) < events.Count && bad.Count == 0, $"sounds: {events.Count} events, {wems.Count} recordings of {bytes / 1048576f:0.0} MB decoded, {packed} not plain, {made} made by Wwise left out; without: {string.Join( ", ", none )}; {string.Join( "; ", bad.Take( 6 ) )}" );

		// What one hears: by the first checkpoint's cliffs, in the open middle, inside the boiler room
		var values = new AmbientValues();
		values.Set( MapAmbience.Rain, map.Lighting.Night ? 100 : 0 );
		values.Set( MapAmbience.Wind, map.Lighting.Night ? 10 : ambience.Breeze );
		values.Set( MapAmbience.Clock, ambience.Quarter );
		var places = new List<Vector3> { start };
		if ( map.Location == "gntn" ) places.AddRange( new[] { new Vector3( -60, 30, 100 ), new Vector3( -136.5f, 24, -18 ) } );
		if ( Env( "MAP_HEAR" ) is { } more ) places.AddRange( more.Split( ';' ).Select( p => p.Split( ',' ).Select( float.Parse ).ToArray() ).Select( p => new Vector3( p[0], p[1], p[2] ) ) );
		foreach ( var place in places )
		{
			var area = ambience.AreaAt( place );
			var (first, second, share) = ambience.GroundAt( place );
			values.Set( MapAmbience.Height, place.Y );
			float ground = ambience.GroundInOut[first] * (1 - share) + ambience.GroundInOut[second] * share;
			var heard = new List<(float, string)>();
			void Hear( string name, float loud, float inOut, float metres )
			{
				if ( name == null || events[name] is not { } ev ) return;
				values.Set( MapAmbience.InOut, inOut );
				foreach ( var part in ev.Parts )
				{
					var (gain, _, dull) = values.Of( part.Chain );
					if ( metres >= 0 ) gain *= part.Fading != null ? 1 + part.Fading.At( metres ) : 1;
					var shot = part.Choose( nodes, random, Length, out _ ).FirstOrDefault();
					if ( shot == null ) continue;
					gain *= loud * values.Of( shot.Chain ).Gain;
					if ( gain > 0.02f ) heard.Add( (gain, $"{name}/{shot.Wem} {gain:0.00}{( dull > 1 ? $" dull {dull:0}" : "" )}{( metres >= 0 ? $" at {metres:0} m" : "" )}" ) );
				}
			}
			float inOut = area?.ObjectInOut ?? ground;
			Hear( ambience.Situation, 1, inOut, -1 );
			values.Set( MapAmbience.Loudness, ambience.GroundLoudness );
			Hear( ambience.Ground[first], MathF.Sqrt( 1 - share ), inOut, -1 );
			if ( share > 0 ) Hear( ambience.Ground[second], MathF.Sqrt( share ), inOut, -1 );
			values.Set( MapAmbience.Loudness, 1 );
			if ( area != null ) Hear( area.Event, 1, area.AmbientInOut, -1 );
			foreach ( var source in ambience.Sources )
			{
				float metres = source.Shapes.Min( s => Vector3.Distance( s.Nearest( place ), place ) );
				if ( metres < source.Range ) Hear( source.Event, 1, inOut, metres );
			}
			expect( heard.Count > 0, $"heard at {place} ({area?.Name ?? $"open, ground {first}/{second} {share:0.0}"}, in_out {inOut:0}): {string.Join( ", ", heard.OrderByDescending( h => h.Item1 ).Take( 14 ).Select( h => h.Item2 ) )}" );
		}
	}

	/// <summary>Whether all of every node of the later banks is understood: its settings end where its children, or it, do.</summary>
	static void CheckNodes( Action<bool, string> expect )
	{
		int nodes = 0, fadings = 0;
		var odd = new Dictionary<string, int>();
		foreach ( var bank in library.Banks.Where( b => b.Version == WwiseNodes.Later ) )
			foreach ( var (id, obj) in bank.Objects )
			{
				if ( obj.Type is not (WwiseBank.SoundType or WwiseBank.RandomSequenceType or WwiseBank.SwitchType or WwiseBank.ActorMixerType or WwiseBank.LayerType) ) continue;
				nodes++;
				string wrong = null;
				try { WwiseNodes.ReadLater( library, bank, obj, id, out int left ); if ( left != 0 ) wrong = $"type {obj.Type} {left} left"; }
				catch ( Exception e ) { wrong = $"type {obj.Type} {e.GetType().Name}"; }
				if ( wrong != null && !odd.TryAdd( wrong, 1 ) ) odd[wrong]++;
			}
		var all = new WwiseNodes( library );
		foreach ( var id in library.Banks.SelectMany( b => b.Objects ).Where( o => o.Value.Type == 14 ).Select( o => o.Key ).Distinct() )
		{
			fadings++;
			if ( all.Attenuation( id ) is not { } curve || curve.Points.Length < 2 || curve.Points.Zip( curve.Points.Skip( 1 ) ).Any( p => p.Second.X < p.First.X ) || curve.Points.Any( p => p.Y is < -1.01f or > 1.01f ) ) odd["fading"] = odd.GetValueOrDefault( "fading" ) + 1;
		}
		expect( odd.Values.Sum() * 200 <= nodes, $"sounds: {nodes} nodes and {fadings} fadings of the banks read to their ends but for {odd.Values.Sum()}: {string.Join( ", ", odd.OrderByDescending( o => o.Value ).Take( 12 ).Select( o => $"{o.Value} {o.Key}" ) )}" );
	}

	static void Describe( FileIndex index, PackageIndex packages, string of, string texture )
	{
		var dds = new TextureLibrary( index, packages ).ToDds( VfxCatalog.FindTexture( index, packages, texture ), 1024, out _ );
		var rgba = DdsDecoder.Decode( dds, out int width, out int height );
		string Channel( int c ) { double sum = 0; int most = 0; for ( int i = c; i < rgba.Length; i += 4 ) { sum += rgba[i]; most = Math.Max( most, rgba[i] ); } return $"{sum * 4 / rgba.Length:0}/{most}"; }
		Console.WriteLine( $"     {of} texture {width}x{height}: mean/most r {Channel( 0 )} g {Channel( 1 )} b {Channel( 2 )} a {Channel( 3 )}" );
		if ( Env( "FMDL_OUT" ) is { } folder ) File.WriteAllBytes( Path.Combine( folder, $"{of}_{width}x{height}_{texture.GetHashCode():x}.rgba" ), rgba );
	}

	static void CheckEffects( MapEntry map, FileIndex index, PackageIndex packages, FoxDataNames names, Action<bool, string> expect )
	{
		var effects = MapEffects.Read( map, packages, names );
		if ( effects == null ) return;
		var catalog = new VfxCatalog( packages );
		var wrong = new List<string>( effects.Problems );
		var kinds = effects.Placed.GroupBy( e => e.Name ).ToDictionary( g => g.Key, g => g.Count() );
		if ( effects.Rain != null )
			expect( effects.Lens is { } lens && index.TryGet( lens.Texture, out _ ) && lens.SizeFrom > 0 && lens.LifeTo > 0, $"drops on the lens: {effects.Lens?.Texture}, {effects.Lens?.SizeFrom}-{effects.Lens?.SizeTo} large, {effects.Lens?.LifeFrom}-{effects.Lens?.LifeTo} s, every {effects.Lens?.Wait} s, from {effects.Lens?.Appear} to {effects.Lens?.All} degrees up" );
		foreach ( var extra in new[] { effects.Rain, effects.Splash, effects.Spray } ) if ( extra != null ) kinds.TryAdd( extra, 0 );
		foreach ( var name in kinds.Keys )
		{
			try
			{
				if ( catalog.Load( name ) is not { } effect ) { wrong.Add( $"no {name}" ); continue; }
				if ( effect.Sounds.Count > 0 ) Console.WriteLine( $"     {name}: {effect.Seconds:0.0} s, sounds {string.Join( ", ", effect.Sounds.Select( s => $"{s.Event}{( library.HasEvent( WwiseBank.Fnv1Lower( s.Event ?? "" ) ) ? "" : " (none)" )} (to end: {s.StopEvent})" ) )}" );
				if ( Env( "MAP_FX" ) != null )
					foreach ( var shape in effect.Shapes )
					{
						Console.WriteLine( $"     {name}: {shape} {shape.Material?.Type} add {shape.Material?.Additive} lit {shape.Material?.Lit} normal {shape.Material?.NormalMap} {shape.Columns}x{shape.Rows} {shape.CellMode} {shape.Note}" );
						if ( shape.Material?.Texture is { } used && VfxCatalog.FindTexture( index, packages, used ) != null ) Describe( index, packages, name, used );
					}
				foreach ( var shape in effect.Shapes )
					if ( shape.Kind is VfxShapeKind.Sprite or VfxShapeKind.Plane && VfxCatalog.FindTexture( index, packages, shape.Material?.Texture ) == null ) wrong.Add( $"{name}: a texture is missing" );
			}
			catch ( InvalidDataException e ) { wrong.Add( $"{name}: {e.Message}" ); }
		}
		expect( wrong.Count == 0 && effects.Placed.Count > 0, $"effects: {effects.Placed.Count} of {kinds.Count( k => k.Value > 0 )} kinds, {effects.Placed.Count( e => e.Glare )} glares: {string.Join( ", ", kinds.OrderByDescending( k => k.Value ).Select( k => $"{k.Key} {k.Value}" ) )}; {string.Join( "; ", wrong.Take( 5 ) )}" );
		if ( Env( "MAP_TEXTURES" ) is { } textures )
			foreach ( var texture in textures.Split( ',' ) ) Describe( index, packages, Path.GetFileNameWithoutExtension( texture ), texture );
		if ( effects.Thunder is { } storm )
		{
			var nodes = new WwiseNodes( library );
			var sounds = storm.Effects.SelectMany( e => catalog.Load( e )?.Sounds ?? new List<VfxSound>() ).Select( s => s.Event ).Distinct().ToList();
			var heard = sounds.Select( s => (Name: s, Event: AmbientEvent.Read( library, nodes, s )) ).ToList();
			expect( heard.Any( h => h.Event != null ), $"lightning: probability {storm.Probability}, {storm.Shortest}-{storm.Longest} s, thunder {string.Join( ", ", heard.Select( h => h.Event == null ? $"{h.Name} (silent)" : $"{h.Name} ({string.Join( "+", h.Event.Parts[0].Recordings( nodes ).Select( r => $"{r.Wem}, dull {r.LowPass:0}, {(library.ReadWem( r.Wem ) != null ? "read" : "missing")}" ) )})" ) )}" );
		}
		else expect( !map.Rainy, "no lightning" );
		if ( effects.Rain == null ) { expect( !map.Rainy, "no rain" ); return; }
		var layers = RainLayer.From( catalog.Load( effects.Rain ) );
		foreach ( var texture in layers.Select( l => l.Shape.Material.Texture ).Distinct() )
		{
			Describe( index, packages, "rain", texture );
		}
		foreach ( var l in layers ) Console.WriteLine( $"     rain: {l.Count} streaks {l.SizeFrom}-{l.SizeTo} m, box {l.Half} at {l.Centre}, {l.SpeedFrom.Y:0} to {l.SpeedTo.Y:0} m/s, {l.Shape.Columns}x{l.Shape.Rows} cells" );
		expect( layers.Count == 6 && layers.All( l => l.Count > 0 && l.SpeedTo.Y < 0 && l.SizeFrom.X > 0 ), $"rain of {layers.Sum( l => l.Count )} streaks in {layers.Count} layers" );
	}
}
