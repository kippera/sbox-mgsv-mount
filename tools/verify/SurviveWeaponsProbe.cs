using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Survive's player weapons (stage S5), built as the mount builds them. Enabled with SURVIVE_WEAPONS=1 (GAME=survive).
///   SURVIVE_WEAPONS=1       every weapon of SurviveWeapons: its name (the game's lang), model (parts, package and form
///                           variation found; assembled by WeaponAssembly: meshes, points the weapon code uses, effects),
///                           numbers (melee combo and charged damage, reach; gun rate, magazine, round damage; arrows;
///                           support weapon type and blast), the Wwise events it plays found in Survive's banks, and the
///                           clips of its class found in SsdPlayer_layers.mtar with the frame counts the table says
///   SURVIVE_WEAPONS_FILTER=t  only weapons whose id or code contains t
///   SURVIVE_WEAPONS_QUIET=1   one line per weapon
/// Fails on a weapon whose parts, package or variation isn't found, that builds no mesh, that has no damage (melee, bow,
/// gun) or no ammunition (gun, bow), on a clip missing from the archive or of another length, and on a weapon none of
/// whose swing or fire events is in the banks. Unknown names, missing optional events and effects are listed, not failed.
/// </summary>
public static class SurviveWeaponsProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "SURVIVE_WEAPONS" ) != "1" || game != "survive" ) return 0;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		var variations = new FormVariationLibrary( index, packages );
		variations.EnsureLoaded();
		var modelNames = FmdlNames.CreateDefault();
		string filter = Env( "SURVIVE_WEAPONS_FILTER" );
		bool quiet = Env( "SURVIVE_WEAPONS_QUIET" ) == "1";
		int failures = 0;
		void Fail( string message ) { failures++; Console.WriteLine( $"{game}: survive weapons: ! {message}" ); }

		byte[] Read( string path )
		{
			if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
			return index.TryGet( path, out var location ) ? location.Read() : null;
		}
		bool Exists( string path ) => path != null && ( packages.TryGet( path, out _ ) || index.TryGet( path, out _ ) );

		// Names: the production lang tables
		var langs = new List<LangFile>();
		foreach ( var path in SurviveWeapons.NamePaths )
		{
			var data = Read( path );
			if ( data == null ) { Console.WriteLine( $"{game}: survive weapons: {path} not found" ); continue; }
			langs.Add( LangFile.Read( data ) );
		}
		string Title( SurviveWeapon w ) => langs.Select( l => w.LangHash != 0 ? l.Get( w.LangHash ) : l.Get( w.NameKey ) ).FirstOrDefault( t => t != null );

		// Sounds: Survive's banks
		var library = SoundLibrary.Build( SurviveSounds.Sources( index ) );
		Console.WriteLine( $"{game}: survive weapons: sound banks {library.PackageCount}, {library.EventCount} events ({watch.ElapsedMilliseconds} ms)" );
		string First( IEnumerable<string> candidates ) => candidates.FirstOrDefault( n => library.HasEvent( WwiseBank.Fnv1Lower( n ) ) );

		// Clips: the player archive
		var archive = Read( SurviveWeaponClips.Archive );
		MtarFile mtar = archive != null ? MtarFile.Read( archive ) : null;
		if ( mtar == null ) Fail( $"{SurviveWeaponClips.Archive} not found" );
		else Console.WriteLine( $"{game}: survive weapons: {SurviveWeaponClips.Archive}: {mtar.Entries.Count} clips" );
		var clipChecked = new Dictionary<ulong, string>();
		string CheckClip( SurviveClip clip )
		{
			if ( mtar == null || clip == null ) return "-";
			if ( clipChecked.TryGetValue( clip.Hash, out var known ) ) return known;
			int at = mtar.Entries.FindIndex( e => e.PathHash == clip.Hash );
			string result;
			if ( at < 0 ) { Fail( $"clip {clip.Hash:x16} not in the archive" ); result = "missing"; }
			else
			{
				int frames = mtar.ReadClip( at ).FrameCount;
				if ( frames != clip.Frames ) { Fail( $"clip {clip.Hash:x16}: {frames} frames, the table says {clip.Frames}" ); result = $"#{at} {frames} f (table {clip.Frames})"; }
				else result = $"#{at}";
				foreach ( var frame in clip.Hits.Concat( clip.Cores ) )
					if ( frame < 0 || frame > clip.Frames ) { Fail( $"clip {clip.Hash:x16}: hit frame {frame} outside its {clip.Frames} frames" ); break; }
			}
			clipChecked[clip.Hash] = result;
			return result;
		}
		foreach ( var type in new[] { SurviveWeaponClass.OneHanded, SurviveWeaponClass.TwoHanded, SurviveWeaponClass.Spear, SurviveWeaponClass.Hammer } )
		{
			var clips = SurviveWeaponClips.For( type );
			foreach ( var clip in clips.All ) CheckClip( clip );
			Console.WriteLine( $"{game}: survive weapons: clips {type}: combo {string.Join( ", ", clips.Combo.Select( c => c.ToString() ) )}; charged {clips.ChargedStrike}; "
				+ $"draw {clips.Draw.Seconds:0.00} s, idle {clips.Idle.Seconds:0.00} s; {clips.All.Count()} clips found {clips.All.Count( c => CheckClip( c ).StartsWith( "#" ) )}" );
		}
		foreach ( var clip in SurviveWeaponClips.Bow.All ) CheckClip( clip );
		Console.WriteLine( $"{game}: survive weapons: clips Bow: draw {SurviveWeaponClips.Bow.Draw}, release {SurviveWeaponClips.Bow.Release}; found {SurviveWeaponClips.Bow.All.Count( c => CheckClip( c ).StartsWith( "#" ) )} of {SurviveWeaponClips.Bow.All.Count()}" );

		// The move sets
		for ( int s = 0; s < SurviveWeapons.MeleeSets.Length; s++ )
		{
			var set = SurviveWeapons.MeleeSets[s];
			if ( set.Length != 21 ) Fail( $"melee set {s}: {set.Length} moves, not 21" );
			if ( !quiet ) Console.WriteLine( $"{game}: survive weapons: melee set {s}: " + string.Join( "; ", set.Where( m => m.Kind.StartsWith( "COMBO" ) || m.Kind == "STRONG_1" )
				.Select( m => $"{m.Kind} +{m.DamageRate:0.##} r {m.Radius} l {m.Length} step {m.Step}" ) ) );
		}

		int built = 0, named = 0;
		var counts = new Dictionary<SurviveWeaponClass, int>();
		foreach ( var weapon in SurviveWeapons.All )
		{
			if ( filter != null && weapon.Id.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) < 0 && ( weapon.Code ?? "" ).IndexOf( filter, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
			counts[weapon.Class] = counts.TryGetValue( weapon.Class, out int c ) ? c + 1 : 1;
			string title = Title( weapon );
			if ( title != null ) named++;
			var line = new List<string> { $"{weapon.Id} \"{title ?? weapon.FallbackTitle + "*"}\" {weapon.Class} {weapon.Code}" };

			// Files
			if ( !Exists( weapon.Parts ) ) Fail( $"{weapon.Id}: {weapon.Parts} not found" );
			if ( weapon.Package != null && !Exists( weapon.Package ) && !packages.TryGetPackage( weapon.Package, out _ ) ) Fail( $"{weapon.Id}: package {weapon.Package} not found" );
			if ( weapon.Fova != null && !Exists( weapon.Fova ) ) Fail( $"{weapon.Id}: variation {weapon.Fova} not found" );

			// Model
			var recipe = SurviveWeapons.Recipe( weapon, "weapons/" + weapon.Id, title ?? weapon.FallbackTitle );
			WeaponGeometry model = null;
			try { model = WeaponAssembly.Build( recipe, packages, modelNames, variations ); }
			catch ( Exception e ) { Fail( $"{weapon.Id}: {e.GetType().Name}: {e.Message}" ); }
			if ( model != null )
			{
				if ( model.Geometry.Batches.Count == 0 ) Fail( $"{weapon.Id}: nothing drawn: {string.Join( "; ", model.Problems )}" );
				else built++;
				string P( string point ) => model.Points.TryGetValue( point, out var p ) ? $"{point} ({p.Position.X:0.0}, {p.Position.Y:0.0}, {p.Position.Z:0.0})" : null;
				line.Add( $"{model.Geometry.TriangleCount} tris, bounds ({model.Geometry.Min.X:0}, {model.Geometry.Min.Y:0}, {model.Geometry.Min.Z:0})-({model.Geometry.Max.X:0}, {model.Geometry.Max.Y:0}, {model.Geometry.Max.Z:0})"
					+ ( model.Pieces.FirstOrDefault()?.Variation != null ? ", dressed" : "" ) );
				if ( !quiet ) line.Add( string.Join( " ", new[] { "right_hand", "left_hand", "dmgp_a", "dmgp_b", "fx_top", "muzzle", "ammo", "blood_point" }.Select( P ).Where( p => p != null ) ) );
				if ( !quiet && model.Effects.Count > 0 ) line.Add( "fx " + string.Join( ", ", model.Effects.Select( e => $"{e.Name}={Path.GetFileNameWithoutExtension( e.Effect ?? "" )}@{e.Point}{( Exists( e.Effect ) ? "" : "(missing)" )}" ) ) );
				foreach ( var problem in model.Problems.Take( 3 ) ) line.Add( "problem: " + problem );
			}

			// Numbers and sounds
			if ( weapon.IsMelee )
			{
				if ( weapon.Attack == null || weapon.Attack.Total <= 0 ) Fail( $"{weapon.Id}: no damage" );
				var clips = SurviveWeaponClips.For( weapon.Class );
				var combo = new[] { "COMBO_1", "COMBO_2", "COMBO_3" }.Select( k => weapon.Move( k ) ).ToList();
				if ( combo.Any( m => m == null ) ) Fail( $"{weapon.Id}: move set {weapon.MeleeSet} lacks a combo move" );
				line.Add( $"{weapon.Attack} → combo {string.Join( "/", combo.Select( m => weapon.MoveDamage( m ).ToString( "0" ) ) )}, charged {weapon.MoveDamage( weapon.Move( "STRONG_1" ) ):0}"
					+ ( weapon.Attack2 != null ? $"; second {weapon.Attack2}" : "" ) + $"; hit radius {combo[0]?.Radius} m; swing at {clips.Combo[0].HitStart / 60f:0.00} s" );
				string swing = First( SurviveWeaponSoundNames.Swing( weapon ) ), hit = First( SurviveWeaponSoundNames.Hit( weapon ) ), charge = First( SurviveWeaponSoundNames.Charge( weapon ) );
				if ( swing == null ) Fail( $"{weapon.Id}: no swing sound in the banks" );
				var ids = new[] { ("hold", weapon.SfxHoldStart), ("put away", weapon.SfxHoldEnd), ("recoil", weapon.SfxRecoil), ("scrape", weapon.SfxScrape) };
				line.Add( $"sounds swing {swing ?? "-"}, hit {hit ?? "-"}, charge {charge ?? "-"}, " + string.Join( ", ", ids.Where( x => x.Item2 != 0 ).Select( x => $"{x.Item1} {x.Item2}{( library.HasEvent( x.Item2 ) ? "" : " (not in the banks)" )}" ) ) + $", material {weapon.Material}" );
			}
			else if ( weapon.Class == SurviveWeaponClass.Bow )
			{
				var arrows = weapon.Ammo;
				if ( weapon.Attack == null || weapon.Attack.Total <= 0 ) Fail( $"{weapon.Id}: no damage" );
				if ( arrows.Length == 0 ) Fail( $"{weapon.Id}: no arrows" );
				foreach ( var arrow in arrows.Where( a => a.ShellParts != null && !Exists( a.ShellParts ) ) ) Fail( $"{weapon.Id}: arrow model {arrow.ShellParts} not found" );
				if ( arrows.FirstOrDefault()?.ShellParts is { } arrowParts && Exists( arrowParts ) )
				{
					// The arrow drawn in view and in flight: its model as the mount builds it (it should lie along +X, nock near 0)
					var arrowRecipe = new WeaponRecipe { Id = "arrow", Source = arrowParts };
					arrowRecipe.Parts.Add( new WeaponPartRef { Slot = WeaponSlot.Receiver, Parts = arrowParts } );
					var arrowModel = WeaponAssembly.Build( arrowRecipe, packages, modelNames, variations );
					if ( arrowModel.Geometry.Batches.Count == 0 ) Fail( $"{weapon.Id}: arrow {arrowParts} builds nothing" );
					else line.Add( $"arrow model {arrowModel.Geometry.TriangleCount} tris, bounds ({arrowModel.Geometry.Min.X:0.0}, {arrowModel.Geometry.Min.Y:0.0}, {arrowModel.Geometry.Min.Z:0.0})-({arrowModel.Geometry.Max.X:0.0}, {arrowModel.Geometry.Max.Y:0.0}, {arrowModel.Geometry.Max.Z:0.0})" );
				}
				line.Add( $"{weapon.Attack}; arrows " + string.Join( ", ", arrows.Select( a => $"{a.Id} {weapon.RoundDamage( a ):0} at {a.ShellSpeed} m/s{( a.BlastNear > 0 ? $" blast {a.BlastNear} m" : "" )}" ) ) );
				string fire = First( SurviveWeaponSoundNames.BowFire ), draw = First( SurviveWeaponSoundNames.BowDraw ), arrowHit = First( SurviveWeaponSoundNames.ArrowHit );
				if ( fire == null ) Fail( $"{weapon.Id}: no fire sound in the banks" );
				line.Add( $"sounds draw {draw ?? "-"}, fire {fire ?? "-"}, hit {arrowHit ?? "-"}, hold {weapon.SfxHoldStart}{( library.HasEvent( weapon.SfxHoldStart ) ? "" : " (not in the banks)" )}" );
			}
			else if ( weapon.IsGun )
			{
				var ammo = weapon.Ammo;
				if ( ammo.Length == 0 ) Fail( $"{weapon.Id}: no ammunition" );
				if ( weapon.Rpm <= 0 || weapon.Capacity <= 0 ) Fail( $"{weapon.Id}: no rate or magazine" );
				float damage = weapon.RoundDamage();
				if ( damage <= 0 && ammo.FirstOrDefault()?.Round != SurviveRound.Sling ) Fail( $"{weapon.Id}: no damage" );
				var round = ammo.FirstOrDefault();
				line.Add( $"{weapon.Trigger} {weapon.Rpm} rpm, {weapon.Capacity} rounds, {damage:0} a round ({round?.Round}, {round?.Speed} m/s, falloff {round?.FalloffStart}-{round?.FalloffEnd} m to {round?.FalloffRate}), "
					+ $"effective {weapon.Effective} m, wobble {weapon.WobbleMin}-{weapon.WobbleMax}°, spread {weapon.Spread}, reticle {weapon.Reticle}, {ammo.Length} round kinds" );
				if ( round?.ShellParts != null && !Exists( round.ShellParts ) ) Fail( $"{weapon.Id}: shell {round.ShellParts} not found" );
				if ( round?.Round == SurviveRound.Sling && !Exists( weapon.MagazineModel ) ) line.Add( $"stone model {weapon.MagazineModel} not found (a ball instead)" );
				string fire = First( SurviveWeaponSoundNames.Fire( weapon.SoundCode ) ), reload = First( SurviveWeaponSoundNames.Reload( weapon.SoundCode ) );
				if ( fire == null ) Fail( $"{weapon.Id}: no fire sound for {weapon.SoundCode} in the banks" );
				line.Add( $"sounds fire {fire ?? "-"}, reload {reload ?? "-"}" );
			}
			else
			{
				line.Add( $"{weapon.SupportType}: {weapon.Attack?.ToString() ?? "no damage"}{( weapon.Attack2 != null ? $" + {weapon.Attack2}" : "" )}, blast {weapon.BlastNear}/{weapon.BlastFar} m, values {weapon.Value1}/{weapon.Value2}/{weapon.Value3}" );
			}
			Console.WriteLine( $"{game}: survive weapons: " + string.Join( quiet ? "; " : "\n    ", line ) );
		}
		Console.WriteLine( $"{game}: survive weapons: {SurviveWeapons.All.Length} weapons (" + string.Join( ", ", counts.OrderBy( k => k.Key ).Select( k => $"{k.Key} {k.Value}" ) )
			+ $"), {built} built, {named} named by the game, {clipChecked.Count} clips checked in {watch.ElapsedMilliseconds} ms: {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}
}
