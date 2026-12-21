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
///                           arms), the hands' connection points; then every melee class and the bow: its first-person
///                           clips (SurviveFirstPerson) baked, each checked: the names and lengths the weapons play, the
///                           hands on their targets, nothing within 4 in of the eyes, the pose carried from clip to clip,
///                           and each weapon of the class in the hand: in view at rest and clear of the crosshair, the
///                           off hand on the weapon's own left_hand point, every blow fastest and crossing the view in its
///                           hit window, the charge and the full draw in view, the bow's arrow ahead and its nock drawn;
///                           every gun family a Survive gun uses: its clips (Survive's pl_rcvr archives, the slingshot's
///                           own), the barrel along the view and the gun at rest in view
///   SURVIVE_ARMS_SEX=m|f    one survivor only
///   SURVIVE_ARMS_ONLY=kind  one kind only (OneHanded, TwoHanded, Spear, Hammer, Bow, Gun, or a gun family "hg00")
///   SURVIVE_ARMS_TRACK=clip[/step],...  the weapon's grip, the hands and the weapon's tip in view through clips
///   SURVIVE_ARMS_OUT=dir    untextured OBJs of the arms with the weapon in hand, in view space (camera at the origin
///                           looking down +X, up +Z), for QA renders outside the project:
///   SURVIVE_ARMS_FRAMES=a,b clip:frame or clip:first-last/step per kind (default idle:0, each blow's hit, the holds);
///                           "all" for every 10th frame of every clip, "all/5" every 5th
/// Fails on a missing model, bone or clip, a clip the weapons play missing or of another length, a hand more than 1 in
/// from its target, an arm or weapon within 4 in of the eyes, a clip that starts or ends away from the pose it follows or
/// leads into (the hands, or the elbows more than 1.25 in), an off hand far from its grip on a two-handed weapon, a weapon
/// not in view at rest or over the crosshair, a blow fastest outside its hit window or not crossing the view in it,
/// neither weapon nor hand in view at a blow's hit or through a held charge or full draw, the bow's arrow not ahead or its
/// nock not drawn, a gun family with no clips, a barrel not along the view, or a gun out of view in its reload.
/// </summary>
public static class SurviveArmsProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;
	static string V( Vector3 v ) => $"({v.X:0.0}, {v.Y:0.0}, {v.Z:0.0})";

	/// <summary>Weapons whose own left_hand point isn't where their class's is (<see cref="SurviveFirstPerson.OffGrip"/>): reported, not failed.</summary>
	static readonly HashSet<string> OffHandOutliers = new HashSet<string> { "bl18" };

	/// <summary>How far (inches) the off hand may be from the weapon's own grip for it, on any frame.</summary>
	const float OffHandTolerance = 1.5f;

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

			// Melee classes and the bow: their first-person clips
			foreach ( var kind in new[] { SurviveArmsKind.OneHanded, SurviveArmsKind.TwoHanded, SurviveArmsKind.Spear, SurviveArmsKind.Hammer, SurviveArmsKind.Bow } )
			{
				if ( only != null && !string.Equals( only, kind.ToString(), StringComparison.OrdinalIgnoreCase ) ) continue;
				Kind( who, kind, geometry, archive, rig, rightPoint, leftPoint, Weapon, Fail, Say, outDir, frameList );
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

	/// <summary>The clips the weapons play for a kind and their lengths (frames), as the game's clips run (the draws as cut before).</summary>
	static IEnumerable<(string Name, int Frames)> Expected( SurviveArmsKind kind )
	{
		if ( kind == SurviveArmsKind.Bow )
		{
			var b = SurviveWeaponClips.Bow;
			return new[] { (SurviveArms.Names.Idle, 1), (SurviveArms.Names.Draw, b.Ready.Frames - 14), (SurviveArms.Names.BowDraw, b.Draw.Frames), (SurviveArms.Names.BowHold, b.Hold.Frames), (SurviveArms.Names.BowRelease, b.Release.Frames), (SurviveArms.Names.BowRecover, b.Recover.Frames) };
		}
		var c = SurviveFirstPerson.ClipsOf( kind );
		int cut = kind switch { SurviveArmsKind.OneHanded => 16, SurviveArmsKind.TwoHanded => 34, SurviveArmsKind.Hammer => 36, _ => 0 };
		return new[]
		{
			(SurviveArms.Names.Idle, c.Idle.Frames), (SurviveArms.Names.Draw, c.Draw.Frames - cut), (SurviveArms.Names.Holster, c.Holster.Frames),
			(SurviveArms.Names.ChargeStart, c.ChargeStart.Frames), (SurviveArms.Names.ChargeLoop, c.ChargeLoop.Frames), (SurviveArms.Names.ChargeHold, c.ChargeHold.Frames),
			(SurviveArms.Names.ChargeCancel, c.ChargeCancel.Frames), (SurviveArms.Names.Charged, c.ChargedStrike.Frames),
			(SurviveArms.Names.Combo1, c.Combo[0].Frames), (SurviveArms.Names.Combo2, c.Combo[1].Frames), (SurviveArms.Names.Combo3, c.Combo[2].Frames),
		};
	}

	/// <summary>Where a clip's pose must meet another's: (clip, frame, clip, frame); -1 is the last frame.</summary>
	static IEnumerable<(string, int, string, int)> Joins( SurviveArmsKind kind, Dictionary<string, SurviveFpBaked> clips )
	{
		string idle = SurviveArms.Names.Idle;
		if ( kind == SurviveArmsKind.Bow )
			return new[] { (SurviveArms.Names.Draw, -1, idle, 0), (idle, 0, SurviveArms.Names.BowDraw, 0), (SurviveArms.Names.BowDraw, -1, SurviveArms.Names.BowHold, 0), (SurviveArms.Names.BowHold, -1, SurviveArms.Names.BowHold, 0),
				(SurviveArms.Names.BowHold, 0, SurviveArms.Names.BowRelease, 0), (SurviveArms.Names.BowRelease, -1, SurviveArms.Names.BowRecover, 0), (SurviveArms.Names.BowRecover, -1, idle, 0) };
		var list = new List<(string, int, string, int)>
		{
			(SurviveArms.Names.Draw, -1, idle, 0), (idle, -1, idle, 0), (idle, 0, SurviveArms.Names.Holster, 0), (idle, 0, SurviveArms.Names.ChargeStart, 0),
			(SurviveArms.Names.ChargeStart, -1, SurviveArms.Names.ChargeHold, 0), (SurviveArms.Names.ChargeHold, -1, SurviveArms.Names.ChargeHold, 0), (SurviveArms.Names.ChargeLoop, -1, SurviveArms.Names.ChargeLoop, 0),
			(SurviveArms.Names.ChargeHold, 0, SurviveArms.Names.ChargeCancel, 0), (SurviveArms.Names.ChargeCancel, -1, idle, 0), (SurviveArms.Names.ChargeHold, 0, SurviveArms.Names.Charged, 0),
		};
		foreach ( var blow in new[] { SurviveArms.Names.Combo1, SurviveArms.Names.Combo2, SurviveArms.Names.Combo3, SurviveArms.Names.Charged } )
		{
			if ( !clips.TryGetValue( blow, out var b ) ) continue;
			if ( blow != SurviveArms.Names.Charged ) list.Add( (idle, 0, blow, 0) );
			// Back in the idle by the time the weapon goes back to it (the hit's end and 0.3 s)
			list.Add( (blow, Math.Min( b.Clip.Frames - 1, b.Clip.HitEnd + 22 ), idle, 0) );
		}
		return list;
	}

	/// <summary>
	/// A melee class's or the bow's first-person arms: the clips baked (SurviveFirstPerson) and checked, then each weapon
	/// of the class in the hand.
	/// </summary>
	static void Kind( string who, SurviveArmsKind kind, CharacterGeometry geometry, MtarFile archive, FoxRig rig, BoneTransform rightPoint, BoneTransform leftPoint,
		Func<SurviveWeapon, WeaponGeometry> weaponOf, Action<string> fail, Action<string> say, string outDir, string frameList )
	{
		bool bow = kind == SurviveArmsKind.Bow;
		string label = $"{who} {kind}";
		var (rightClip, leftClip) = SurviveFirstPerson.FingerClips( kind );
		var rightFingers = SurviveArms.Decode( archive, rig, geometry, rightClip, "fingers" );
		var leftFingers = SurviveArms.Decode( archive, rig, geometry, leftClip, "fingers" );
		if ( rightFingers == null || leftFingers == null ) fail( $"{label}: the fingers' clips not found" );
		var baked = SurviveFirstPerson.Bake( kind, geometry, rightPoint, leftPoint, rightFingers, leftFingers );
		if ( baked.Count == 0 ) { fail( $"{label}: nothing baked (the arms' bones?)" ); return; }
		var clips = baked.ToDictionary( b => b.Clip.Name, StringComparer.Ordinal );
		int rh = geometry.FindBone( PlayerArms.RightHand ), lh = geometry.FindBone( PlayerArms.LeftHand );
		var models = baked.ToDictionary( b => b.Clip.Name, b => b.Locals.Select( l => CharacterPose.ToModel( geometry, l ) ).ToArray(), StringComparer.Ordinal );

		// The names and lengths the weapons play
		foreach ( var (name, frames) in Expected( kind ) )
		{
			if ( !clips.TryGetValue( name, out var b ) ) fail( $"{label}: no clip {name}" );
			else if ( b.Clip.Frames != frames ) fail( $"{label}: {name} has {b.Clip.Frames} frames, the weapons play {frames}" );
		}
		// The hands on their targets; how far the shoulders slid, the wrists bent and twisted
		foreach ( var b in baked )
			if ( b.RightMiss > 1f || b.LeftMiss > 1f ) fail( $"{label}: {b.Clip.Name}: a hand {Math.Max( b.RightMiss, b.LeftMiss ):0.0} in from its target" );
		say( $"{label}: {baked.Count} clips: " + string.Join( "; ", baked.Select( b => $"{b.Clip.Name} {b.Clip.Frames} f miss {Math.Max( b.RightMiss, b.LeftMiss ):0.00} slide {b.Slide:0.0} wrist {b.Bend:0}/{b.Twist:0}°" ) ) );
		// Each clip starts where the one before it leaves the hands and elbows, and ends where the next takes them
		var joins = new List<string>();
		int re = geometry.FindBone( "SKL_022_RFARM" ), le = geometry.FindBone( "SKL_012_LFARM" );
		foreach ( var (from, fromFrame, to, toFrame) in Joins( kind, clips ) )
		{
			if ( !models.TryGetValue( from, out var a ) || !models.TryGetValue( to, out var c ) ) continue;
			var pa = a[fromFrame < 0 ? a.Length - 1 : Math.Min( fromFrame, a.Length - 1 )];
			var pc = c[toFrame < 0 ? c.Length - 1 : Math.Min( toFrame, c.Length - 1 )];
			float jump = Math.Max( Vector3.Distance( pa[rh].Position, pc[rh].Position ), Vector3.Distance( pa[lh].Position, pc[lh].Position ) );
			// The elbows too: the IK can settle an elbow two ways for the same hand
			float elbows = Math.Max( Vector3.Distance( pa[re].Position, pc[re].Position ), Vector3.Distance( pa[le].Position, pc[le].Position ) );
			if ( jump > 0.75f ) fail( $"{label}: {from}:{fromFrame} to {to}:{toFrame}: the hands jump {jump:0.0} in" );
			if ( elbows > ElbowJumpAllowed ) fail( $"{label}: {from}:{fromFrame} to {to}:{toFrame}: the elbows jump {elbows:0.0} in" );
			joins.Add( $"{from}>{to} {jump:0.0}/{elbows:0.0}" );
		}
		say( $"{label}: joins (inches, hands/elbows): {string.Join( ", ", joins )}" );
		// Nothing of the arms within 4 in of the eyes (every other frame)
		float nearest = float.MaxValue;
		string nearAt = "";
		foreach ( var b in baked )
			for ( int f = 0; f < b.Clip.Frames; f += 2 )
			{
				var (skin, _) = CharacterPose.Skin( geometry, models[b.Clip.Name][f] );
				foreach ( var batch in skin ) foreach ( var v in batch ) { float d = v.Length(); if ( d < nearest ) { nearest = d; nearAt = $"{b.Clip.Name}:{f} at {V( v )}"; } }
			}
		say( $"{label}: the arms come {nearest:0.0} in from the eyes at nearest ({nearAt})" );
		if ( nearest < NearestAllowed ) fail( $"{label}: the arms come {nearest:0.0} in from the eyes ({nearAt})" );

		// Each weapon of the class in the hand
		var weaponClass = kind switch { SurviveArmsKind.OneHanded => SurviveWeaponClass.OneHanded, SurviveArmsKind.TwoHanded => SurviveWeaponClass.TwoHanded, SurviveArmsKind.Spear => SurviveWeaponClass.Spear, SurviveArmsKind.Hammer => SurviveWeaponClass.Hammer, _ => SurviveWeaponClass.Bow };
		var rightGrip = SurviveFirstPerson.RightGrip( rightPoint, kind );
		var leftGrip = SurviveFirstPerson.LeftGrip( leftPoint );
		var bowGrip = SurviveFirstPerson.BowGrip( leftPoint );
		var members = SurviveWeapons.All.Where( w => w.Class == weaponClass ).ToList();
		bool exported = false;
		foreach ( var w in members )
		{
			var g = weaponOf( w );
			if ( g == null ) continue;
			string hand = bow ? "left_hand" : "right_hand";
			if ( !Has( g, hand ) ) say( $"{label}: {w.Id} {w.Code}: no {hand} point (held at its origin)" );
			var onHand = bow ? bowGrip.Then( new BoneTransform( -PointOf( g, hand ).Position, Quaternion.Identity ) ) : rightGrip.Then( PlayerArms.Inverse( PointOf( g, hand ) ) );
			int holding = bow ? lh : rh;
			BoneTransform Place( string clip, int f ) => models[clip][Math.Clamp( f, 0, models[clip].Length - 1 )][holding].Then( onHand );
			var grip = PointOf( g, hand ).Position;
			var tip = g.Points.TryGetValue( bow ? "muzzle" : "dmgp_a", out var tipPoint ) ? tipPoint.Position : new Vector3( g.Geometry.Max.X, 0, 0 );
			bool Seen( BoneTransform at ) => Enumerable.Range( 0, 9 ).Any( i => InView( at.Apply( Vector3.Lerp( grip, tip, i / 8f ) ) ) );
			bool HandSeen( string clip, int f ) => InView( models[clip][Math.Clamp( f, 0, models[clip].Length - 1 )][holding].Then( bow ? leftGrip : rightGrip ).Position );
			var notes = new List<string>();

			// The off hand on the handle (two-handed classes): on the line through the weapon's right_hand and
			// left_hand points, between them (or as far up it as the class's hands slide), through every clip
			if ( SurviveFirstPerson.OffGrip.ContainsKey( kind ) && Has( g, "left_hand" ) )
			{
				var a = PointOf( g, "right_hand" ).Position;
				var b = PointOf( g, "left_hand" ).Position;
				float worst = 0f, sum = 0f;
				int count = 0;
				foreach ( var pair in models )
					foreach ( var model in pair.Value )
					{
						var at = PlayerArms.Inverse( model[rh].Then( onHand ) ).Apply( model[lh].Then( leftGrip ).Position );
						float d = Vector3.Distance( at, ClosestOn( a, b, at ) );
						worst = Math.Max( worst, d );
						sum += d;
						count++;
					}
				notes.Add( $"off hand {sum / count:0.0} in from the handle (worst {worst:0.0})" );
				if ( worst > OffHandTolerance && OffHandOutliers.Contains( w.Code ) ) notes.Add( "a known outlier (its left_hand point isn't where the class's is)" );
				else if ( worst > OffHandTolerance ) fail( $"{label}: {w.Id}: the left hand is {worst:0.0} in off the handle" );
			}

			// At rest: in view on every frame of the idle, not over the crosshair
			string idle = SurviveArms.Names.Idle;
			var rest = Place( idle, 0 );
			int restSeen = Enumerable.Range( 0, models[idle].Length ).Count( f => Seen( Place( idle, f ) ) );
			notes.Add( $"at rest grip {V( rest.Apply( grip ) )}, tip {V( rest.Apply( tip ) )}, in view on {restSeen}/{models[idle].Length}" );
			if ( restSeen < models[idle].Length ) fail( $"{label}: {w.Id}: not in view at rest" );
			if ( Covers( g, rest ) ) fail( $"{label}: {w.Id}: over the crosshair at rest" );

			// The blows: fastest in the hit window, crossing the middle of the view there, in view (or its hand) at the hit
			foreach ( var b in baked.Where( b => b.Clip.HitStart >= 0 ) )
			{
				string name = b.Clip.Name;
				int hs = b.Clip.HitStart, he = Math.Min( b.Clip.HitEnd, b.Clip.Frames - 1 );
				var tips = Enumerable.Range( 0, b.Clip.Frames ).Select( f => Place( name, f ).Apply( tip ) ).ToArray();
				// The blow's fastest frame (up to just after the hit); the way back to the ready pose no faster
				int after = Math.Min( tips.Length - 1, he + 4 );
				float Speed( int f ) => Vector3.Distance( tips[f], tips[f - 1] ) * SurviveClip.FramesPerSecond / 39.37f;
				int fastest = Enumerable.Range( 1, after ).OrderByDescending( Speed ).First();
				float speed = Speed( fastest );
				float back = Enumerable.Range( after + 1, Math.Max( 0, tips.Length - after - 1 ) ).Select( Speed ).DefaultIfEmpty( 0f ).Max();
				if ( back > speed ) fail( $"{label}: {w.Id}: {name}: the way back ({back:0.0} m/s) faster than the blow ({speed:0.0} m/s)" );
				float closest = Enumerable.Range( hs, he - hs + 1 ).Min( f => Enumerable.Range( 0, 9 ).Min( i => FromMiddle( Place( name, f ).Apply( Vector3.Lerp( grip, tip, i / 8f ) ) ) ) );
				int middle = ( hs + he ) / 2;
				bool shown = Seen( Place( name, middle ) ) || HandSeen( name, middle );
				notes.Add( $"{name} hit {hs}-{he}: fastest at {fastest} ({speed:0.0} m/s, back {back:0.0}), {closest:0}° from the middle{( shown ? "" : ", NOT IN VIEW" )}" );
				if ( fastest < hs - 1 || fastest > he + 1 ) fail( $"{label}: {w.Id}: {name}: fastest at frame {fastest}, outside its hit window {hs}-{he}" );
				if ( closest > CrossWithin ) fail( $"{label}: {w.Id}: {name}: comes no nearer than {closest:0}° to the middle of the view in its hit window" );
				if ( !shown ) fail( $"{label}: {w.Id}: {name}: neither the weapon nor its hand in view at the hit (frame {middle})" );
			}
			// Held: the charge, the full draw: the weapon or its hand in view on every frame
			foreach ( var held in new[] { SurviveArms.Names.ChargeHold, SurviveArms.Names.ChargeLoop, SurviveArms.Names.BowHold } )
			{
				if ( !models.ContainsKey( held ) ) continue;
				int seen = Enumerable.Range( 0, models[held].Length ).Count( f => Seen( Place( held, f ) ) || HandSeen( held, f ) );
				notes.Add( $"{held} in view on {seen}/{models[held].Length}" );
				if ( seen < models[held].Length ) fail( $"{label}: {w.Id}: neither the weapon nor its hand in view on {models[held].Length - seen} frames of {held}" );
			}
			if ( bow )
			{
				// The arrow ahead at full draw, its head by the crosshair; the nock drawn by the string hand, at rest otherwise
				var full = Place( SurviveArms.Names.BowHold, 0 );
				var arrow = full.ApplyDirection( Vector3.UnitX );
				float head = FromMiddle( full.Apply( tip ) );
				var stringRest = g.Points.TryGetValue( "ammo", out var ammo ) ? ammo.Position : PointOf( g, "right_hand" ).Position;
				float Drawn( string clip, int f )
				{
					var at = Place( clip, f );
					var handInBow = PlayerArms.Inverse( at ).Apply( models[clip][Math.Clamp( f, 0, models[clip].Length - 1 )][rh].Then( rightGrip ).Position );
					return stringRest.X - SurviveArms.Nock( stringRest, handInBow, 26f, 6f ).X;
				}
				float drawn = Drawn( SurviveArms.Names.BowHold, 0 ), atRest = Drawn( idle, 0 );
				float loosed = Enumerable.Range( 6, Math.Max( 0, models[SurviveArms.Names.BowRelease].Length - 6 ) ).Select( f => Drawn( SurviveArms.Names.BowRelease, f ) ).DefaultIfEmpty( 0f ).Max();
				notes.Add( $"arrow along ({arrow.X:0.00}, {arrow.Y:0.00}, {arrow.Z:0.00}), its head {head:0}° from the middle; nock drawn {drawn:0.0} in at full draw, {atRest:0.0} at rest, {loosed:0.0} once loosed" );
				if ( arrow.X < 0.95f ) fail( $"{label}: {w.Id}: the arrow points ({arrow.X:0.00}, {arrow.Y:0.00}, {arrow.Z:0.00}), not ahead" );
				if ( head > 15f ) fail( $"{label}: {w.Id}: the arrow's head {head:0}° from the crosshair at full draw" );
				if ( Covers( g, full ) ) notes.Add( "over the crosshair at full draw" );
				if ( drawn < 6f ) fail( $"{label}: {w.Id}: the nock isn't drawn at full draw" );
				if ( atRest > 0f || loosed > 0f ) fail( $"{label}: {w.Id}: the nock drawn at rest or after the release" );
			}
			// Nothing of the weapon within 4 in of the eyes (the class's first weapon, every other frame)
			if ( w == members.First() )
			{
				float near = float.MaxValue;
				string at = "";
				foreach ( var b in baked )
					for ( int f = 0; f < b.Clip.Frames; f += 2 )
					{
						var place = Place( b.Clip.Name, f );
						foreach ( var batch in g.Geometry.Batches ) foreach ( var v in batch.Positions ) { float d = place.Apply( v ).Length(); if ( d < near ) { near = d; at = $"{b.Clip.Name}:{f}"; } }
					}
				notes.Add( $"the weapon {near:0.0} in from the eyes at nearest ({at})" );
				if ( near < NearestAllowed ) fail( $"{label}: {w.Id}: the weapon comes {near:0.0} in from the eyes ({at})" );
			}
			say( $"{label}: {w.Id} {w.Code}: " + string.Join( "; ", notes ) );
			if ( Env( "SURVIVE_ARMS_TRACK" ) is { } trackList && w == members.First() ) Trace( label, models, trackList, rh, lh, ( c, f ) => Place( c, f ), tip );
			if ( outDir != null && !exported )
			{
				exported = true;
				Export( outDir, $"{who}_{kind}", geometry, baked, models, g, onHand, holding, frameList );
			}
		}
	}

	/// <summary>How far (inches) the elbows may move where one clip hands over to the next.</summary>
	const float ElbowJumpAllowed = 1.25f;

	/// <summary>How near (inches) the arms or the weapon may come to the eyes.</summary>
	const float NearestAllowed = 4f;

	/// <summary>How near (degrees) to the middle of the view a blow's weapon must come in its hit window.</summary>
	const float CrossWithin = 20f;

	static BoneTransform PointOf( WeaponGeometry g, string name ) => g != null && g.Points.TryGetValue( name, out var p ) ? new BoneTransform( p.Position, p.Rotation ) : BoneTransform.Identity;
	static bool Has( WeaponGeometry g, string name ) => g != null && g.Points.ContainsKey( name );

	/// <summary>The point of the segment a-b nearest <paramref name="p"/>.</summary>
	static Vector3 ClosestOn( Vector3 a, Vector3 b, Vector3 p )
	{
		var ab = b - a;
		float t = ab.LengthSquared() < 1e-6f ? 0f : Math.Clamp( Vector3.Dot( p - a, ab ) / ab.LengthSquared(), 0f, 1f );
		return a + ab * t;
	}

	/// <summary>The angle (degrees) of a view-space point from the middle of the view (180 behind the eyes).</summary>
	static float FromMiddle( Vector3 p ) => MathF.Acos( Math.Clamp( p.X / Math.Max( p.Length(), 1e-4f ), -1f, 1f ) ) * 180f / MathF.PI;

	/// <summary>Whether the weapon, placed in view, covers the crosshair (a triangle in front of the eyes over the middle, or within 1.5° of it).</summary>
	static bool Covers( WeaponGeometry g, BoneTransform place )
	{
		const float Margin = 0.026f;
		var probes = new[] { Vector2.Zero, new Vector2( Margin, 0 ), new Vector2( -Margin, 0 ), new Vector2( 0, Margin ), new Vector2( 0, -Margin ) };
		foreach ( var batch in g.Geometry.Batches )
		{
			var points = batch.Positions.Select( v => place.Apply( v ) ).ToArray();
			for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
			{
				var a = points[batch.Indices[t]]; var b = points[batch.Indices[t + 1]]; var c = points[batch.Indices[t + 2]];
				if ( a.X < 1f || b.X < 1f || c.X < 1f ) continue;
				var pa = new Vector2( a.Y / a.X, a.Z / a.X ); var pb = new Vector2( b.Y / b.X, b.Z / b.X ); var pc = new Vector2( c.Y / c.X, c.Z / c.X );
				foreach ( var q in probes ) if ( Inside( q, pa, pb, pc ) ) return true;
			}
		}
		return false;
	}

	static bool Inside( Vector2 p, Vector2 a, Vector2 b, Vector2 c )
	{
		float Side( Vector2 u, Vector2 v, Vector2 w ) => ( v.X - u.X ) * ( w.Y - u.Y ) - ( v.Y - u.Y ) * ( w.X - u.X );
		float d1 = Side( a, b, p ), d2 = Side( b, c, p ), d3 = Side( c, a, p );
		bool negative = d1 < 0 || d2 < 0 || d3 < 0, positive = d1 > 0 || d2 > 0 || d3 > 0;
		return !( negative && positive );
	}

	/// <summary>SURVIVE_ARMS_TRACK=clip[/step],...: each clip's weapon grip and tip and the two hands in view space every few frames.</summary>
	static void Trace( string label, Dictionary<string, BoneTransform[][]> models, string list, int rh, int lh, Func<string, int, BoneTransform> place, Vector3 tip )
	{
		foreach ( var item in list.Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var parts = item.Split( '/' );
			int step = parts.Length > 1 && int.TryParse( parts[1], out int s ) && s > 0 ? s : 5;
			if ( !models.TryGetValue( parts[0], out var frames ) ) continue;
			for ( int f = 0; f < frames.Length; f += step )
			{
				var w = place( parts[0], f );
				Console.WriteLine( $"{label} {parts[0]} {f,3}: weapon {V( w.Position )} tip {V( w.Apply( tip ) )} right {V( frames[f][rh].Position )} left {V( frames[f][lh].Position )}" );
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
	static void Export( string outDir, string stem, CharacterGeometry geometry, List<SurviveFpBaked> baked, Dictionary<string, BoneTransform[][]> models,
		WeaponGeometry weapon, BoneTransform onHand, int handBone, string frameList )
	{
		var picks = new List<(string Clip, int Frame)>();
		if ( frameList != null && frameList.StartsWith( "all" ) )
		{
			int step = frameList.Length > 4 && int.TryParse( frameList.Substring( 4 ), out int s ) && s > 0 ? s : 10;
			foreach ( var b in baked ) for ( int f = 0; f < b.Clip.Frames; f += step ) picks.Add( (b.Clip.Name, f) );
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
			foreach ( var b in baked.Where( b => b.Clip.HitStart >= 0 ) ) picks.Add( (b.Clip.Name, ( b.Clip.HitStart + b.Clip.HitEnd ) / 2) );
			foreach ( var held in new[] { SurviveArms.Names.ChargeHold, SurviveArms.Names.BowHold } ) picks.Add( (held, 0) );
		}
		Directory.CreateDirectory( outDir );
		foreach ( var (name, frame) in picks )
		{
			if ( !models.TryGetValue( name, out var frames ) ) continue;
			int f = Math.Clamp( frame, 0, frames.Length - 1 );
			WriteObj( Path.Combine( outDir, $"{stem}_{name}_{f:000}.obj" ), geometry, frames[f], weapon, onHand, handBone );
		}
	}
}
