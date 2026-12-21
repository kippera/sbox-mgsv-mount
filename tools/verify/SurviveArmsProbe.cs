using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Survive's first-person arms (stage S5, <see cref="SurviveArms"/>), built offline as the mount builds them. Enabled with
/// SURVIVE_ARMS=1 (GAME=survive).
///   SURVIVE_ARMS=1          for the male and female survivor: the arms model (base body, bare arm, sleeve; cut to the
///                           arms), the hands' connection points; then every melee class and the bow: each clip it bakes
///                           decoded, the view placed, and each weapon of the class in the hand (the off hand's grip
///                           against the weapon's own point for it), the weapon in view at rest and in the blow; every gun
///                           family a Survive gun uses: its clips (Survive's pl_rcvr archives, the slingshot's own),
///                           the barrel along the view and the gun at rest in view
///   SURVIVE_ARMS_SEX=m|f    one survivor only
///   SURVIVE_ARMS_ONLY=kind  one kind only (OneHanded, TwoHanded, Spear, Hammer, Bow, Gun, or a gun family "hg00")
///   SURVIVE_ARMS_FRAMING, SURVIVE_ARMS_STANCE  other framings and stance moves to try (see below)
///   SURVIVE_ARMS_TRACK=clip[/step],...  the hands and weapon tip in view through clips
///   SURVIVE_ARMS_OUT=dir    untextured OBJs of the arms with the weapon in hand, in view space (camera at the origin
///                           looking down +X, up +Z), for QA renders outside the project:
///   SURVIVE_ARMS_FRAMES=a,b clip:frame or clip:first-last/step per kind (default idle:0 and the blow's middle); "all"
///                           for every 10th frame of every clip, "all/5" every 5th
/// Fails on a missing model, bone or clip, a clip that drives no bone, an off hand far from its grip on a two-handed
/// weapon, a weapon not in view at rest or in the blow, neither weapon nor hand in view at any blow's hit (the middle
/// of its window), the hand out of view in a held charge, a weapon hand out of view through the whole idle, a gun
/// family with no clips, a barrel not along the view, or a gun out of view in its reload.
/// </summary>
public static class SurviveArmsProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;
	static string V( Vector3 v ) => $"({v.X:0.0}, {v.Y:0.0}, {v.Z:0.0})";

	/// <summary>How far (inches) the off hand may be from the weapon's own grip for it, on average over the idle.</summary>
	/// <summary>Weapons whose own left_hand point the clips' left hand doesn't reach (the model's, not the arms'): reported, not failed.</summary>
	static readonly HashSet<string> OffHandOutliers = new HashSet<string> { "bl18" };

	const float OffHandTolerance = 8f;

	/// <summary>Gun families whose reload takes the gun out of view even held in place (the revolver's cylinder swung out): reported, not failed.</summary>
	static readonly HashSet<string> ReloadOutliers = new HashSet<string> { "hg06" };

	/// <summary>The view's half-width (degrees) a point must be inside to count as in view (a 90° horizontal field, 16:9).</summary>
	const float HalfWide = 45f, HalfHigh = 29f;

	/// <summary>Whether a view-space point is inside the 90° view.</summary>
	static bool InView( Vector3 p ) => p.X > 1f && MathF.Abs( MathF.Atan2( p.Y, p.X ) ) < HalfWide * MathF.PI / 180f && MathF.Abs( MathF.Atan2( p.Z, p.X ) ) < HalfHigh * MathF.PI / 180f;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "SURVIVE_ARMS" ) != "1" || game != "survive" ) return 0;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		var variations = new FormVariationLibrary( index, packages );
		variations.EnsureLoaded();
		var modelNames = FmdlNames.CreateDefault();
		int failures = 0;
		void Fail( string message ) { failures++; Console.WriteLine( $"{game}: survive arms: ! {message}" ); }
		void Say( string message ) => Console.WriteLine( $"{game}: survive arms: {message}" );
		byte[] Read( string path )
		{
			if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
			return index.TryGet( path, out var location ) ? location.Read() : null;
		}
		bool Exists( string path ) => path != null && ( packages.TryGet( path, out _ ) || index.TryGet( path, out _ ) );

		string only = Env( "SURVIVE_ARMS_ONLY" );
		// SURVIVE_ARMS_REST=kind:forward,left,up[,roll,pitch,yaw];...  try other resting places
		foreach ( var item in ( Env( "SURVIVE_ARMS_REST" ) ?? "" ).Split( ';', StringSplitOptions.RemoveEmptyEntries ) )
			if ( item.Split( ':' ) is { Length: 2 } kv && Enum.TryParse<SurviveArmsKind>( kv[0], true, out var restKind ) )
			{
				var n = kv[1].Split( ',' ).Select( x => float.Parse( x, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray();
				SurviveArms.Resting[restKind] = (new Vector3( n[0], n[1], n[2] ), n.Length >= 6 ? new Vector3( n[3], n[4], n[5] ) : Vector3.Zero);
			}
		// SURVIVE_ARMS_FRAMING=kind:clip:eye|hand[:follow]:frame,forward,left,up,roll,pitch,yaw[,follow];frame,...|...  try other framings
		// (a clip with no keys: none); SURVIVE_ARMS_STANCE=kind:forward,left,up,roll,pitch,yaw;...  other stance moves
		foreach ( var item in ( Env( "SURVIVE_ARMS_FRAMING" ) ?? "" ).Split( '|', StringSplitOptions.RemoveEmptyEntries ) )
			if ( item.Split( ':' ) is { Length: 4 or 5 } kv && Enum.TryParse<SurviveArmsKind>( kv[0], true, out var framingKind ) )
			{
				var keys = kv[^1].Split( ';', StringSplitOptions.RemoveEmptyEntries ).Select( k => k.Split( ',' ).Select( x => float.Parse( x, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray() )
					.Select( n => ((int)n[0], new Vector3( n[1], n[2], n[3] ), new Vector3( n[4], n[5], n[6] ), n.Length > 7 ? n[7] : float.NaN) ).ToArray();
				if ( !SurviveArms.Framings.TryGetValue( framingKind, out var table ) ) SurviveArms.Framings[framingKind] = table = new Dictionary<string, SurviveArmsFraming>();
				table[kv[1]] = new SurviveArmsFraming { Pivot = kv[2] == "hand" ? SurviveArmsPivot.Hand : SurviveArmsPivot.Eye, Keys = kv.Length == 5 ? keys.Select( k => (k.Item1, k.Item2, k.Item3, float.IsNaN( k.Item4 ) ? float.Parse( kv[3], System.Globalization.CultureInfo.InvariantCulture ) : k.Item4) ).ToArray() : keys };
			}
		foreach ( var item in ( Env( "SURVIVE_ARMS_STANCE" ) ?? "" ).Split( ';', StringSplitOptions.RemoveEmptyEntries ) )
			if ( item.Split( ':' ) is { Length: 2 } kv && Enum.TryParse<SurviveArmsKind>( kv[0], true, out var stanceKind ) )
			{
				var n = kv[1].Split( ',' ).Select( x => float.Parse( x, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray();
				SurviveArms.Stance[stanceKind] = (new Vector3( n[0], n[1], n[2] ), new Vector3( n[3], n[4], n[5] ));
			}
		// SURVIVE_ARMS_LAUNCHER=forward,left,up  another resting place for launchers; SURVIVE_ARMS_RELOAD_KEEP=x  another reload keep
		if ( Env( "SURVIVE_ARMS_LAUNCHER" ) is { } launcher && launcher.Split( ',' ).Select( x => float.Parse( x, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray() is { Length: 3 } l )
			foreach ( var key in SurviveArms.LauncherGrips.Keys.ToList() ) SurviveArms.LauncherGrips[key] = new Vector3( l[0], l[1], l[2] );
		if ( Env( "SURVIVE_ARMS_RELOAD_KEEP" ) is { } keep ) SurviveArms.ReloadKeep = float.Parse( keep, System.Globalization.CultureInfo.InvariantCulture );
		string outDir = Env( "SURVIVE_ARMS_OUT" );
		string frameList = Env( "SURVIVE_ARMS_FRAMES" );
		var sexes = Env( "SURVIVE_ARMS_SEX" ) switch { "m" => new[] { false }, "f" => new[] { true }, _ => new[] { false, true } };

		var archiveData = Read( SurviveWeaponClips.Archive );
		if ( archiveData == null ) { Fail( $"{SurviveWeaponClips.Archive} not found" ); return failures; }
		var archive = MtarFile.Read( archiveData );
		var rigData = Read( SurviveArms.Rig );
		if ( rigData == null ) { Fail( $"{SurviveArms.Rig} not found" ); return failures; }
		var rig = FoxRig.Read( rigData );
		var (rightPoint, leftPoint) = SurviveArms.HandPoints( Read );
		Say( $"hand points: right {V( rightPoint.Position )} {rightPoint.Rotation}, left {V( leftPoint.Position )} {leftPoint.Rotation}" );

		// The weapons, built once (their points)
		var weapons = new Dictionary<string, WeaponGeometry>();
		WeaponGeometry Weapon( SurviveWeapon w )
		{
			if ( weapons.TryGetValue( w.Id, out var built ) ) return built;
			try { built = WeaponAssembly.Build( SurviveWeapons.Recipe( w, "weapons/" + w.Id, w.Id ), packages, modelNames, variations ); }
			catch ( Exception e ) { Fail( $"{w.Id}: {e.GetType().Name}: {e.Message}" ); }
			return weapons[w.Id] = built;
		}
		static BoneTransform PointOf( WeaponGeometry g, string name ) => g != null && g.Points.TryGetValue( name, out var p ) ? new BoneTransform( p.Position, p.Rotation ) : BoneTransform.Identity;
		static bool Has( WeaponGeometry g, string name ) => g != null && g.Points.ContainsKey( name );

		foreach ( bool female in sexes )
		{
			string who = female ? "female" : "male";
			foreach ( var model in SurviveArms.RecipeModels( female ) ) if ( !Exists( model ) ) Fail( $"{who}: {model} not found" );
			var builder = new CharacterBuilder( packages, variations, modelNames );
			var geometry = builder.Build( SurviveArms.Recipe( female ) );
			int before = geometry.TriangleCount, kept = PlayerArms.KeepArms( geometry );
			Say( $"{who}: {before} triangles, {kept} kept as arms in {geometry.Batches.Count} meshes; {geometry.Bones.Count} bones; problems: {string.Join( "; ", geometry.Problems.Take( 4 ) )}" );
			if ( kept < 500 ) Fail( $"{who}: only {kept} arm triangles" );
			if ( geometry.Bones.Count > CharacterBuilder.MaxBones ) Fail( $"{who}: {geometry.Bones.Count} bones" );
			foreach ( var bone in new[] { PlayerArms.RightHand, PlayerArms.LeftHand, "SKL_004_HEAD", "SKL_430_EYEL", "SKL_431_EYER" } )
				if ( geometry.FindBone( bone ) < 0 ) Fail( $"{who}: no bone {bone}" );
			int rh = geometry.FindBone( PlayerArms.RightHand ), lh = geometry.FindBone( PlayerArms.LeftHand );

			// Melee classes and the bow
			foreach ( var kind in new[] { SurviveArmsKind.OneHanded, SurviveArmsKind.TwoHanded, SurviveArmsKind.Spear, SurviveArmsKind.Hammer, SurviveArmsKind.Bow } )
			{
				if ( only != null && !string.Equals( only, kind.ToString(), StringComparison.OrdinalIgnoreCase ) ) continue;
				bool bow = kind == SurviveArmsKind.Bow;
				var weaponClass = kind switch { SurviveArmsKind.OneHanded => SurviveWeaponClass.OneHanded, SurviveArmsKind.TwoHanded => SurviveWeaponClass.TwoHanded, SurviveArmsKind.Spear => SurviveWeaponClass.Spear, SurviveArmsKind.Hammer => SurviveWeaponClass.Hammer, _ => SurviveWeaponClass.Bow };
				var plan = bow ? SurviveArms.BowClips( SurviveWeaponClips.Bow ) : SurviveArms.MeleeClips( SurviveWeaponClips.For( weaponClass ), kind );
				var clips = new Dictionary<string, AnimationClip>();
				foreach ( var item in plan )
				{
					var clip = SurviveArms.Decode( archive, rig, geometry, item );
					if ( clip == null ) { Fail( $"{who} {kind}: clip {item} missing or drives no bone" ); continue; }
					var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
					if ( pose.MatchedBones < 20 ) Fail( $"{who} {kind}: {item.Name} drives only {pose.MatchedBones} bones" );
					if ( item.Hold < 0 && clip.FrameCount != item.Clip.Frames - item.Start ) Fail( $"{who} {kind}: {item.Name} has {clip.FrameCount} frames, the table {item.Clip.Frames} less {item.Start}" );
					clips[item.Name] = clip;
				}
				if ( !clips.TryGetValue( SurviveArms.Names.Idle, out var idle ) ) { Fail( $"{who} {kind}: no idle" ); continue; }
				clips.TryGetValue( SurviveArms.Names.BowHold, out var hold );
				if ( bow && hold == null ) { Fail( $"{who} bow: no full-draw hold" ); continue; }
				var view = bow ? SurviveArms.BowView( geometry, idle, hold ) : SurviveArms.MeleeView( geometry, idle, kind, clips.GetValueOrDefault( SurviveArms.Names.Draw ) );
				float follow = view.Follow;
				var places = clips.ToDictionary( c => c.Key, c => SurviveArms.FollowPlaces( geometry, c.Value, view ) );
				// Eye drift: how far the camera would have gone with the eyes, and how far it goes
				var drift = clips.Select( c =>
				{
					var pose = new CharacterPose( geometry, c.Value, CharacterPose.RootMotion.Keep );
					float most = 0;
					for ( int f = 0; f < pose.FrameCount; f += 2 ) most = Math.Max( most, ( PlayerArms.Eye( geometry, pose.Model( f ) ) - view.RestEye - new Vector3( pose.Model( f )[0].Position.X, pose.Model( f )[0].Position.Y, 0 ) ).Length() );
					return (c.Key, most);
				} ).OrderByDescending( x => x.most ).First();
				Say( $"{who} {kind}: {clips.Count} clips ({string.Join( ", ", clips.Values.Select( c => $"{c.Name} {c.FrameCount} f" ) )}); eyes at rest {V( view.RestEye )}, most eye move {drift.most:0.0} in ({drift.Key}), the camera follows {follow:P0}; hand at rest {V( view.RestBone )} pulled {V( view.Pull )}{string.Concat( view.Anchors.Skip( 1 ).Select( a => $", in the stance {V( a.Rest )} pulled {V( a.Pull )}" ) )}" );

				// Each weapon of the class in the hand
				var members = SurviveWeapons.All.Where( w => w.Class == weaponClass ).ToList();
				foreach ( var w in members )
				{
					var g = Weapon( w );
					if ( g == null ) continue;
					string hand = bow ? "left_hand" : "right_hand";
					if ( !Has( g, hand ) ) { Say( $"{who} {kind}: {w.Id} {w.Code}: no {hand} point (held at its origin)" ); }
					var onHand = bow ? SurviveArms.BowOnHand( geometry, hold, leftPoint, PointOf( g, hand ) ) : SurviveArms.WeaponOnHand( rightPoint, PointOf( g, hand ) );
					var tip = g.Points.TryGetValue( bow ? "muzzle" : "dmgp_a", out var tipPoint ) ? tipPoint.Position : new Vector3( g.Geometry.Max.X, 0, 0 );
					var notes = new List<string>();
					// The off hand on its grip (two-handed weapons): the weapon's own point against the body's, through the idle
					string off = bow ? "right_hand" : "left_hand";
					if ( !bow && Has( g, off ) )
					{
						float sum = 0, worst = 0;
						var leftAt = SurviveArms.Track( geometry, idle, places[SurviveArms.Names.Idle], lh );
						var rightAt = SurviveArms.Track( geometry, idle, places[SurviveArms.Names.Idle], rh );
						for ( int f = 0; f < leftAt.Length; f++ )
						{
							var grip = rightAt[f].Then( onHand ).Then( PointOf( g, off ) ).Position;
							float d = Vector3.Distance( grip, leftAt[f].Then( leftPoint ).Position );
							sum += d;
							worst = Math.Max( worst, d );
						}
						float mean = sum / leftAt.Length;
						notes.Add( $"off hand {mean:0.0} in from its grip at rest (worst {worst:0.0})" );
						if ( mean > OffHandTolerance && kind != SurviveArmsKind.OneHanded && OffHandOutliers.Contains( w.Code ) ) notes.Add( "a known outlier (its left_hand point is up the haft, not where the clip's hand is)" );
						else if ( mean > OffHandTolerance && kind != SurviveArmsKind.OneHanded ) Fail( $"{who} {kind}: {w.Id}: the left hand is {mean:0.0} in from the weapon's left_hand point at rest" );
					}
					// In view: the weapon's grip or tip at rest, and its tip at the blow
					var restRight = SurviveArms.Track( geometry, idle, places[SurviveArms.Names.Idle], bow ? lh : rh );
					var restWeapon = restRight[0].Then( onHand );
					bool restSeen = Enumerable.Range( 0, 9 ).Any( i => InView( restWeapon.Apply( Vector3.Lerp( Vector3.Zero, tip, i / 8f ) ) ) );
					notes.Add( $"at rest grip {V( restWeapon.Position )}, tip {V( restWeapon.Apply( tip ) )}{( restSeen ? "" : " NOT IN VIEW" )}" );
					if ( !restSeen ) Fail( $"{who} {kind}: {w.Id}: not in view at rest" );
					// The hand holding it shows through the idle (else the weapon floats in view): its point in view on some frames
					int handSeen = restRight.Count( h => InView( h.Then( bow ? leftPoint : rightPoint ).Position ) );
					notes.Add( $"its hand in view on {handSeen} of {restRight.Length} idle frames" );
					if ( handSeen == 0 ) Fail( $"{who} {kind}: {w.Id}: the hand holding it is out of view through the idle (the weapon floats)" );
					var blowName = bow ? SurviveArms.Names.BowHold : SurviveArms.Names.Combo1;
					if ( clips.TryGetValue( blowName, out var blow ) )
					{
						var item = plan.First( p => p.Name == blowName ).Clip;
						// A blow is seen when the weapon is in view on some frame of the half second up to its hit's end (the
						// windup or the strike: a low blow leaves the view as it lands); the bow at full draw's first frame
						var blowTrack = SurviveArms.Track( geometry, blow, places[blowName], bow ? lh : rh );
						int last = bow ? 0 : Math.Clamp( item.HitEnd, 0, blow.FrameCount - 1 );
						int first = bow ? 0 : Math.Max( 0, Math.Min( item.HitStart, last ) - 30 );
						bool SeenAt( int f ) => Enumerable.Range( 0, 9 ).Any( i => InView( blowTrack[f].Then( onHand ).Apply( Vector3.Lerp( Vector3.Zero, tip, i / 8f ) ) ) );
						int at = bow ? 0 : Math.Max( 0, ( item.HitStart + item.HitEnd ) / 2 );
						int seenAt = Enumerable.Range( first, last - first + 1 ).Where( SeenAt ).DefaultIfEmpty( -1 ).First();
						if ( seenAt >= 0 && !bow ) at = SeenAt( Math.Min( at, blow.FrameCount - 1 ) ) ? at : seenAt;
						var blowHand = blowTrack[Math.Min( at, blow.FrameCount - 1 )].Then( onHand );
						bool seen = seenAt >= 0;
						notes.Add( $"{blowName} frame {at}: grip {V( blowHand.Position )}, tip {V( blowHand.Apply( tip ) )}{( seen ? "" : " NOT IN VIEW" )}" );
						if ( !seen ) Fail( $"{who} {kind}: {w.Id}: not in view in {blowName}" );
						if ( bow )
						{
							// The arrow along the view; the string hand at the nock
							var stringRest = PointOf( g, "ammo" ).Position;
							var draws = SurviveArms.StringDraw( SurviveArms.Track( geometry, blow, places[blowName], lh ), SurviveArms.Track( geometry, blow, places[blowName], rh ), onHand, rightPoint, stringRest, 40f, 8f );
							var arrow = blowHand.ApplyDirection( Vector3.UnitX );
							notes.Add( $"arrow along ({arrow.X:0.00}, {arrow.Y:0.00}, {arrow.Z:0.00}), string drawn {draws.Average():0.0} in at full draw" );
							if ( arrow.X < 0.9f ) Fail( $"{who} bow: {w.Id}: the arrow points ({arrow.X:0.00}, {arrow.Y:0.00}, {arrow.Z:0.00}), not ahead" );
							if ( draws.Average() < 6f ) Fail( $"{who} bow: {w.Id}: the right hand isn't at the string at full draw" );
							// The nock as the view puts it (the right hand's point in the bow's space): drawn back at full draw, at rest when idle
							var bowAt = blowHand;
							var handInBow = PlayerArms.Inverse( bowAt ).Apply( SurviveArms.Track( geometry, blow, places[blowName], rh )[0].Then( rightPoint ).Position );
							var nock = SurviveArms.Nock( stringRest, handInBow, 26f, 6f );
							var idleBow = restRight[0].Then( onHand );
							var idleHand = PlayerArms.Inverse( idleBow ).Apply( SurviveArms.Track( geometry, idle, places[SurviveArms.Names.Idle], rh )[0].Then( rightPoint ).Position );
							var idleNock = SurviveArms.Nock( stringRest, idleHand, 26f, 6f );
							notes.Add( $"nock drawn {stringRest.X - nock.X:0.0} in at full draw, {stringRest.X - idleNock.X:0.0} at rest" );
							if ( stringRest.X - nock.X < 6f ) Fail( $"{who} bow: {w.Id}: the nock isn't drawn at full draw" );
						}
					}
					// Every blow (the combo's and the charged strike) shows the weapon or its hand in view through its hit window
					if ( !bow )
						foreach ( var blowItem in plan.Where( p => p.Clip.HitStart >= 0 && clips.ContainsKey( p.Name ) ) )
						{
							var track = SurviveArms.Track( geometry, clips[blowItem.Name], places[blowItem.Name], rh );
							int hs = Math.Clamp( blowItem.Clip.HitStart, 0, track.Length - 1 ), he = Math.Clamp( blowItem.Clip.HitEnd, hs, track.Length - 1 );
							bool Shown( int f ) => InView( track[f].Then( rightPoint ).Position ) || Enumerable.Range( 0, 9 ).Any( i => InView( track[f].Then( onHand ).Apply( Vector3.Lerp( Vector3.Zero, tip, i / 8f ) ) ) );
							int shown = Enumerable.Range( hs, he - hs + 1 ).Count( Shown );
							notes.Add( $"{blowItem.Name} hit {hs}-{he} in view on {shown}/{he - hs + 1}" );
							if ( !Shown( ( hs + he ) / 2 ) ) Fail( $"{who} {kind}: {w.Id}: {blowItem.Name}: neither the weapon nor its hand in view at the hit (frame {( hs + he ) / 2})" );
						}
					// A held charge shows the weapon cocked back, or the hand holding it, on every frame
					if ( !bow && clips.TryGetValue( SurviveArms.Names.ChargeHold, out var chargeHold ) )
					{
						var track = SurviveArms.Track( geometry, chargeHold, places[SurviveArms.Names.ChargeHold], rh );
						int shown = track.Count( h => InView( h.Then( rightPoint ).Position ) || Enumerable.Range( 0, 9 ).Any( i => InView( h.Then( onHand ).Apply( Vector3.Lerp( Vector3.Zero, tip, i / 8f ) ) ) ) );
						notes.Add( $"in view through the charge hold on {shown}/{track.Length}" );
						if ( shown < track.Length ) Fail( $"{who} {kind}: {w.Id}: neither the weapon nor its hand in view on {track.Length - shown} frames of the charge hold" );
					}
					Say( $"{who} {kind}: {w.Id} {w.Code}: " + string.Join( "; ", notes ) );
					if ( Env( "SURVIVE_ARMS_TRACK" ) is { } trackList && w == members.First() ) Trace( who, kind, geometry, clips, places, view, onHand, tip, bow ? lh : rh, bow ? rh : lh, trackList, Has( g, off ) ? PointOf( g, off ).Position : (Vector3?)null, bow ? rightPoint : leftPoint );
					if ( outDir != null && w == members.First() ) Export( outDir, $"{who}_{kind}", geometry, clips, places, plan, g, onHand, bow ? lh : rh, frameList );
				}
			}

			// Guns: each family a Survive gun fires with
			foreach ( var family in SurviveWeapons.All.Where( w => w.IsGun ).GroupBy( w => SurviveArms.Family( w ) ).OrderBy( g => g.Key ) )
			{
				if ( only != null && !string.Equals( only, "Gun", StringComparison.OrdinalIgnoreCase ) && !string.Equals( only, family.Key, StringComparison.OrdinalIgnoreCase ) ) continue;
				bool cocking = family.Count( w => w.Trigger == SurviveTrigger.Cocking ) * 2 > family.Count();
				string clipFamily = SurviveArms.ClipFamily( family.Key, Read, out var reader );
				var problems = new List<string>();
				PlayerArmClips clips = null;
				try { clips = PlayerArms.Clips( clipFamily, cocking, reader, geometry, problems ); }
				catch ( Exception e ) { problems.Add( e.GetType().Name + ": " + e.Message ); }
				string line = $"{who} gun {family.Key}{( clipFamily != family.Key ? $" (as {clipFamily})" : "" )} ({family.Count()} guns: {string.Join( " ", family.Select( w => w.Code ).Distinct() )}{( cocking ? ", cocking" : "" )}): ";
				if ( clips == null ) { Fail( line + "no clips: " + string.Join( "; ", problems ) ); continue; }
				var idle = PlayerArms.Append( clips.Fire, clips.Fire );
				MotionLibrary.Hold( idle, 0 );
				var centred = PlayerArms.GripInHand( geometry, idle, out float sideways );
				PlayerArms.ViewPlace( geometry, idle, centred, out var unmoved );
				var shift = PlayerArms.ViewShift( unmoved, SurviveArms.RestingGripFor( clipFamily ) );
				var grip = PlayerArms.GripInHand( geometry, idle, PlayerArms.GripNudge, out _ );
				PlayerArms.ViewPlace( geometry, idle, grip, out var resting );
				var rest = shift.Then( resting );
				foreach ( var clip in clips.All )
				{
					PlayerArms.ViewPlace( geometry, clip, PlayerArms.GunInHand, out var gun );
					var barrel = gun.ApplyDirection( Vector3.UnitX );
					if ( barrel.X < 0.999f ) Fail( $"{who} gun {family.Key}: {clip.Name}: barrel along ({barrel.X:0.000}, {barrel.Y:0.000}, {barrel.Z:0.000})" );
					line += $"{clip.Name} {clip.Source.Substring( clip.Source.IndexOf( '#' ) + 1 )} {clip.FrameCount} f; ";
				}
				line += $"grip {sideways:0.0} in left of the hand's line, at rest {V( rest.Position )}";
				bool isLauncher = SurviveArms.LauncherGrips.ContainsKey( family.Key );
				// A reload keeps the gun in view (SurviveArms.GunPlaces): some of it, from its origin to its muzzle, on every frame
				var family0 = Weapon( family.First() );
				var muzzle = family0 != null && family0.Points.TryGetValue( "muzzle", out var muzzlePoint ) ? muzzlePoint.Position : new Vector3( family0?.Geometry.Max.X ?? 10f, 0, 0 );
				foreach ( var reload in new[] { clips.Reload, clips.ReloadEmpty }.Where( c => c != null ) )
				{
					var (reloadKeep, reloadFree) = SurviveArms.GunHold( family.Key, true );
					var reloadPlaces = SurviveArms.GunPlaces( geometry, reload, shift.Then( PlayerArms.ClipPlace( geometry, clipFamily, reload, idle, grip ) ), grip, rest.Position, reloadKeep, reloadFree );
					var reloadPose = new CharacterPose( geometry, reload, CharacterPose.RootMotion.Keep );
					bool GunSeen( int f ) { var gun = reloadPlaces[f].Then( reloadPose.Model( f )[rh] ).Then( grip ); return Enumerable.Range( 0, 9 ).Any( i => InView( gun.Apply( muzzle * ( i / 8f ) ) ) ); }
					int outside = Enumerable.Range( 0, reloadPose.FrameCount ).Count( f => !GunSeen( f ) );
					line += $"; {reload.Name} gun out of view on {outside}/{reloadPose.FrameCount}";
					// Launchers and the revolver are reported, not failed: their reloads swing the gun about the hand (inferred: the tube or cylinder turned to load)
					if ( outside > 0 && !isLauncher && !ReloadOutliers.Contains( family.Key ) ) Fail( $"{who} gun {family.Key}: {reload.Name}: the gun out of view on {outside} frames" );
				}
				float most = isLauncher ? 15f : 12f;
				if ( rest.Position.X < 4f || MathF.Abs( rest.Position.Y ) > most || MathF.Abs( rest.Position.Z ) > most ) Fail( line + " (not in front of the eyes)" );
				Say( line + ( problems.Count > 0 ? "; " + string.Join( "; ", problems.Distinct().Take( 3 ) ) : "" ) );
				// The arms as the mount bakes them (SurviveArmsLoader.PlanGun), the family's first gun on the right hand
				if ( outDir != null && Weapon( family.First() ) is { } gunGeometry )
				{
					idle.Name = SurviveArms.Names.Idle;
					var twins = PlayerArms.Twins( geometry );
					var gunClips = new Dictionary<string, AnimationClip>( StringComparer.Ordinal ) { [idle.Name] = idle };
					foreach ( var clip in clips.All ) gunClips[clip == clips.Fire ? "fire" : clip == clips.Reload ? "reload" : "reload_empty"] = clip;
					var gunPlaces = gunClips.ToDictionary( c => c.Key, c =>
					{
						var place = shift.Then( PlayerArms.ClipPlace( geometry, clipFamily, c.Value, idle, grip ) );
						if ( c.Value == idle ) return new[] { place };
						var (keep, free) = SurviveArms.GunHold( family.Key, c.Key != "fire" );
						return SurviveArms.GunPlaces( geometry, c.Value, place, grip, rest.Position, keep, free );
					} );
					// The bolt worked: the gun's moves off the right hand (SurviveArmsLoader.Info.GunShifts)
					var gunShifts = new Dictionary<string, BoneTransform[]>( StringComparer.Ordinal );
					if ( cocking )
						foreach ( var name in new[] { "fire", "reload_empty" } )
							if ( gunClips.TryGetValue( name, out var shiftClip ) && PlayerArms.GunShift( geometry, shiftClip, grip, out _ ) is { } gunShift ) gunShifts[name] = gunShift;
					ExportGun( outDir, $"{who}_Gun_{family.Key}", geometry, gunClips, gunPlaces, twins, gunGeometry, grip, rh, frameList, gunShifts );
				}
			}
		}
		Say( $"{( failures == 0 ? "OK" : failures + " FAILURES" )} in {watch.ElapsedMilliseconds} ms" );
		return failures;
	}

	/// <summary>
	/// SURVIVE_ARMS_TRACK=clip[/step],...: each clip's weapon hand, off hand and weapon tip in view space (forward, left,
	/// up) every few frames, with the eyes' move from rest and how much of the pull is on.
	/// </summary>
	static void Trace( string who, SurviveArmsKind kind, CharacterGeometry geometry, Dictionary<string, AnimationClip> clips, Dictionary<string, BoneTransform[]> places,
		SurviveArmsView view, BoneTransform onHand, Vector3 tip, int hand, int other, string list, Vector3? offGrip, BoneTransform offPoint )
	{
		int root = geometry.Bones.FindIndex( b => b.Parent < 0 );
		foreach ( var item in list.Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var parts = item.Split( '/' );
			int step = parts.Length > 1 && int.TryParse( parts[1], out int s ) && s > 0 ? s : 5;
			if ( !clips.TryGetValue( parts[0], out var clip ) ) continue;
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
			var a = SurviveArms.Track( geometry, clip, places[parts[0]], hand );
			var b = SurviveArms.Track( geometry, clip, places[parts[0]], other );
			for ( int f = 0; f < pose.FrameCount; f += step )
			{
				var model = pose.Model( f );
				var floor = new Vector3( model[root].Position.X, model[root].Position.Y, 0 );
				var eye = PlayerArms.Eye( geometry, model ) - floor - view.RestEye;
				var unpulled = view.Place( geometry, model, root );
				float away = Vector3.Distance( unpulled.Apply( model[view.Bone].Position ), view.RestBone );
				var w = a[f].Then( onHand );
				string grip = offGrip is { } og ? $" grip {Vector3.Distance( w.Apply( og ), b[f].Then( offPoint ).Position ):0.0}" : "";
				Console.WriteLine( $"{who} {kind} {parts[0]} {f,3}: hand {V( a[f].Position )} off {V( b[f].Position )} tip {V( w.Apply( tip ) )} eye {V( eye )} away {away:0.0}{grip}" );
			}
		}
	}

	/// <summary>
	/// OBJs of a gun family's arms (view space, as baked: each clip at its one place) with the gun on the right hand: by
	/// default the aim (idle), the shot's third frame and the middle of the reload; or SURVIVE_ARMS_FRAMES' pairs for the
	/// clips idle, fire, reload, reload_empty ("all": every 10th frame).
	/// </summary>
	static void ExportGun( string outDir, string stem, CharacterGeometry geometry, Dictionary<string, AnimationClip> clips, Dictionary<string, BoneTransform[]> places,
		Dictionary<int, int> twins, WeaponGeometry weapon, BoneTransform grip, int handBone, string frameList, Dictionary<string, BoneTransform[]> gunShifts )
	{
		var picks = new List<(string Clip, int Frame)>();
		if ( frameList != null && frameList.StartsWith( "all" ) )
		{
			foreach ( var pair in clips ) for ( int f = 0; f < pair.Value.FrameCount; f += 10 ) picks.Add( (pair.Key, f) );
		}
		else if ( frameList != null )
		{
			foreach ( var item in frameList.Split( ',' ) )
				if ( item.Split( ':' ) is { Length: 2 } parts && clips.ContainsKey( parts[0] ) )
				{
					if ( int.TryParse( parts[1], out int f ) ) picks.Add( (parts[0], f) );
					else if ( parts[1] == "mid" ) picks.Add( (parts[0], clips[parts[0]].FrameCount / 2) );
				}
		}
		if ( picks.Count == 0 )
		{
			picks.Add( (SurviveArms.Names.Idle, 0) );
			picks.Add( ("fire", 3) );
			if ( clips.TryGetValue( "reload", out var reload ) ) picks.Add( ("reload", reload.FrameCount / 2) );
		}
		Directory.CreateDirectory( outDir );
		var locals = new BoneTransform[geometry.Bones.Count];
		foreach ( var (name, frame) in picks )
		{
			var pose = new CharacterPose( geometry, clips[name], CharacterPose.RootMotion.Keep );
			int f = Math.Clamp( frame, 0, pose.FrameCount - 1 );
			PlayerArms.Frame( pose, f, places[name][Math.Min( f, places[name].Length - 1 )], twins, locals );
			var onHand = gunShifts.TryGetValue( name, out var shifts ) && shifts.Length > 0 ? grip.Then( shifts[Math.Min( f, shifts.Length - 1 )] ) : grip;
			WriteObj( Path.Combine( outDir, $"{stem}_{name}_{f:000}.obj" ), geometry, CharacterPose.ToModel( geometry, locals ), weapon, onHand, handBone );
		}
	}

	/// <summary>One posed frame as an OBJ: the arms' skin (group arms) and the weapon on the hand bone at <paramref name="onHand"/> (group weapon).</summary>
	static void WriteObj( string file, CharacterGeometry geometry, BoneTransform[] model, WeaponGeometry weapon, BoneTransform onHand, int handBone )
	{
		var (skin, _) = CharacterPose.Skin( geometry, model );
		var sb = new System.Text.StringBuilder();
		int based = 1;
		void Add( IList<Vector3> points, IList<int> indices, Func<Vector3, Vector3> move, string group )
		{
			sb.Append( $"g {group}\n" );
			foreach ( var v in points ) { var w = move( v ); sb.Append( $"v {w.X:0.###} {w.Y:0.###} {w.Z:0.###}\n" ); }
			for ( int t = 0; t + 2 < indices.Count; t += 3 ) sb.Append( $"f {indices[t] + based} {indices[t + 1] + based} {indices[t + 2] + based}\n" );
			based += points.Count;
		}
		for ( int b = 0; b < geometry.Batches.Count; b++ ) Add( skin[b], geometry.Batches[b].Mesh.Indices, v => v, "arms" );
		var held = model[handBone].Then( onHand );
		for ( int b = 0; b < weapon.Geometry.Batches.Count; b++ ) Add( weapon.Geometry.Batches[b].Positions, weapon.Geometry.Batches[b].Indices, held.Apply, "weapon" );
		File.WriteAllText( file, sb.ToString() );
	}

	/// <summary>OBJs of the arms and the weapon at a few frames, in view space.</summary>
	static void Export( string outDir, string stem, CharacterGeometry geometry, Dictionary<string, AnimationClip> clips, Dictionary<string, BoneTransform[]> places,
		List<SurviveArmsClip> plan, WeaponGeometry weapon, BoneTransform onHand, int handBone, string frameList )
	{
		var picks = new List<(string Clip, int Frame)>();
		if ( frameList != null && frameList.StartsWith( "all" ) )
		{
			int step = frameList.Length > 4 && int.TryParse( frameList.Substring( 4 ), out int s ) && s > 0 ? s : 10;
			foreach ( var clip in clips.Values ) for ( int f = 0; f < clip.FrameCount; f += step ) picks.Add( (clip.Name, f) );
		}
		else if ( frameList != null )
		{
			// clip:frame, or clip:first-last/step
			foreach ( var item in frameList.Split( ',' ) )
			{
				if ( item.Split( ':' ) is not { Length: 2 } parts ) continue;
				if ( int.TryParse( parts[1], out int f ) ) { picks.Add( (parts[0], f) ); continue; }
				var range = parts[1].Split( '/' );
				var ends = range[0].Split( '-' );
				int step = range.Length > 1 && int.TryParse( range[1], out int s ) && s > 0 ? s : 5;
				if ( ends.Length == 2 && int.TryParse( ends[0], out int a ) && int.TryParse( ends[1], out int b ) )
					for ( int g = a; g <= b; g += step ) picks.Add( (parts[0], g) );
			}
		}
		else
		{
			picks.Add( (SurviveArms.Names.Idle, 0) );
			foreach ( var item in plan.Where( p => p.Clip.HitStart >= 0 ) ) picks.Add( (item.Name, ( item.Clip.HitStart + item.Clip.HitEnd ) / 2) );
			if ( clips.ContainsKey( SurviveArms.Names.BowHold ) ) picks.Add( (SurviveArms.Names.BowHold, 0) );
			if ( clips.ContainsKey( SurviveArms.Names.ChargeHold ) ) picks.Add( (SurviveArms.Names.ChargeHold, 0) );
		}
		Directory.CreateDirectory( outDir );
		var locals = new BoneTransform[geometry.Bones.Count];
		foreach ( var (name, frame) in picks )
		{
			if ( !clips.TryGetValue( name, out var clip ) ) continue;
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
			int f = Math.Clamp( frame, 0, pose.FrameCount - 1 );
			SurviveArms.Frame( pose, f, places[name][f], locals );
			WriteObj( Path.Combine( outDir, $"{stem}_{name}_{f:000}.obj" ), geometry, CharacterPose.ToModel( geometry, locals ), weapon, onHand, handBone );
		}
	}
}
