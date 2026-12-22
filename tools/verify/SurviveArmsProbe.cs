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
///   SURVIVE_ARMS_WEAPON=id  with SURVIVE_ARMS_OUT: the class's first weapon whose id has it (not its first)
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

	/// <summary>Whether a hand's palm (its connection point) is well inside the view (3° in from the edges): the hand reads, not a sliver of it.</summary>
	static bool Shown( Vector3 p ) => p.X > 1f && MathF.Abs( MathF.Atan2( p.Y, p.X ) ) < ( HalfWide - 3f ) * MathF.PI / 180f && MathF.Abs( MathF.Atan2( p.Z, p.X ) ) < ( HalfHigh - 3f ) * MathF.PI / 180f;

	/// <summary>Whether a view-space point is inside the 90° view.</summary>
	static bool InView( Vector3 p ) => p.X > 1f && MathF.Abs( MathF.Atan2( p.Y, p.X ) ) < HalfWide * MathF.PI / 180f && MathF.Abs( MathF.Atan2( p.Z, p.X ) ) < HalfHigh * MathF.PI / 180f;

	/// <summary>A palm in the view or just past its edge (5°), its forearm still showing the weapon held from there.</summary>
	static bool AtView( Vector3 p ) => p.X > 1f && MathF.Abs( MathF.Atan2( p.Y, p.X ) ) < ( HalfWide + 5f ) * MathF.PI / 180f && MathF.Abs( MathF.Atan2( p.Z, p.X ) ) < ( HalfHigh + 5f ) * MathF.PI / 180f;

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
		// A bow as its first-person model is built (its parts' bones, for the string) and its arrow (SurviveWeaponRegistry.RoundModel)
		BowView Bowed( SurviveWeapon w )
		{
			try
			{
				var bow = WeaponAssembly.Build( SurviveWeapons.Recipe( w, "weapons/" + w.Id, w.Id ), packages, modelNames, variations, withBones: true );
				WeaponGeometry arrow = null;
				if ( w.Ammo.FirstOrDefault()?.ShellParts is { Length: > 0 } shell )
				{
					var recipe = new WeaponRecipe { Id = "rounds/" + w.Id, Title = w.Id, Group = "Rounds", Source = shell };
					recipe.Parts.Add( new WeaponPartRef { Slot = WeaponSlot.Receiver, Parts = shell } );
					arrow = WeaponAssembly.Build( recipe, packages, modelNames, variations );
				}
				return BowView.Of( bow, arrow );
			}
			catch ( Exception e ) { Fail( $"{w.Id}: the bow's view model: {e.GetType().Name}: {e.Message}" ); return null; }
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
				Kind( who, kind, geometry, archive, rig, rightPoint, leftPoint, Weapon, Bowed, Fail, Say, outDir, frameList );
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
		Func<SurviveWeapon, WeaponGeometry> weaponOf, Func<SurviveWeapon, BowView> bowed, Action<string> fail, Action<string> say, string outDir, string frameList )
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
		float armsAllowed = bow ? NearestAllowed : ArmsNearestMelee;
		if ( nearest < armsAllowed ) fail( $"{label}: the arms come {nearest:0.0} in from the eyes ({nearAt}; at least {armsAllowed} in)" );

		// The hands: where each one's palm is (its connection point) on a frame
		Vector3 Palm( string clip, int f, bool right ) => models[clip][Math.Clamp( f, 0, models[clip].Length - 1 )][right ? rh : lh].Then( right ? rightPoint : leftPoint ).Position;
		// Wrists: the most either bends on a frame its hand is in view (the bends out of view, or of a hand at the edge, don't show)
		var wrists = new List<string>();
		float worstWrist = 0f;
		foreach ( var b in baked )
		{
			float most = 0f;
			int at = -1;
			for ( int f = 0; f < b.Clip.Frames; f++ )
				foreach ( bool right in new[] { true, false } )
				{
					float bend = right ? b.RightBend[f] : b.LeftBend[f];
					if ( bend > most && Shown( Palm( b.Clip.Name, f, right ) ) ) { most = bend; at = f * 2 + ( right ? 0 : 1 ); }
				}
			wrists.Add( $"{b.Clip.Name} {most:0}°{( at >= 0 ? $" ({( at % 2 == 0 ? "right" : "left" )} at {at / 2})" : "" )}" );
			if ( most > WristAllowed ) fail( $"{label}: {b.Clip.Name}: a wrist in view bends {most:0}° (frame {at / 2}, {( at % 2 == 0 ? "right" : "left" )})" );
			worstWrist = Math.Max( worstWrist, most );
		}
		say( $"{label}: wrists in view bend at most {worstWrist:0}°: {string.Join( ", ", wrists )}" );
		// ... and sideways (toward the little finger and the thumb), reported
		{
			float ulnar = 0f, radial = 0f;
			string ulnarAt = "", radialAt = "";
			foreach ( var b in baked )
				for ( int f = 0; f < b.Clip.Frames; f++ )
					foreach ( bool right in new[] { true, false } )
					{
						if ( !Shown( Palm( b.Clip.Name, f, right ) ) ) continue;
						float d = right ? b.RightDeviation[f] : b.LeftDeviation[f];
						if ( -d > ulnar ) { ulnar = -d; ulnarAt = $"{b.Clip.Name}:{f} {( right ? "right" : "left" )}"; }
						if ( d > radial ) { radial = d; radialAt = $"{b.Clip.Name}:{f} {( right ? "right" : "left" )}"; }
					}
			say( $"{label}: wrists in view bent sideways at most {ulnar:0}° toward the little finger ({ulnarAt}), {radial:0}° toward the thumb ({radialAt})" );
		}
		// Forearms: twisted no further than a forearm turns (supination -90° to 170° from the bind's palm down: palm out to palm up) on any
		// frame its palm is in view, or the skin corkscrews
		var twists = new List<string>();
		float[] seenLow = { float.MaxValue, float.MaxValue }, seenHigh = { float.MinValue, float.MinValue };
		foreach ( var b in baked )
		{
			float most = 0f;
			string at = "";
			for ( int f = 0; f < b.Clip.Frames; f++ )
				foreach ( bool right in new[] { true, false } )
				{
					float twist = right ? b.RightTwist[f] : b.LeftTwist[f];
					if ( Shown( Palm( b.Clip.Name, f, right ) ) )
					{
						int i = right ? 0 : 1;
						seenLow[i] = Math.Min( seenLow[i], twist );
						seenHigh[i] = Math.Max( seenHigh[i], twist );
					}
					float excess = twist > TwistMost ? twist - TwistMost : twist < TwistLeast ? TwistLeast - twist : 0f;
					if ( excess > most && Shown( Palm( b.Clip.Name, f, right ) ) ) { most = excess; at = $"{( right ? "right" : "left" )} {twist:0}° at {f}"; }
				}
			if ( most > 0f ) { twists.Add( $"{b.Clip.Name} {at}" ); fail( $"{label}: {b.Clip.Name}: a forearm in view twisted {at} (allowed {TwistLeast}° to {TwistMost}°)" ); }
		}
		float twistLow = baked.Min( b => Math.Min( b.RightTwist.Min(), b.LeftTwist.Min() ) ), twistHigh = baked.Max( b => Math.Max( b.RightTwist.Max(), b.LeftTwist.Max() ) );
		string TwistSeen( int i ) => seenLow[i] <= seenHigh[i] ? $"{seenLow[i]:0}° to {seenHigh[i]:0}°" : "never shown";
		say( $"{label}: forearm twists {twistLow:0}° to {twistHigh:0}° (any frame), right {TwistSeen( 0 )} and left {TwistSeen( 1 )} while its palm is shown{( twists.Count > 0 ? "; too far in view: " + string.Join( ", ", twists ) : "" )}" );
		// Elbows: the bare forearm ends at the elbow, so an elbow in the view shows as a lump (failed for the hammer and
		// the spear, whose two hands are out ahead, once it is 3° inside the view's edges, where the cut end shows whole;
		// reported for the others); and no elbow jumping inside a clip while its hand, in view, moves little (more than 2 in
		// a frame beyond the hand's move; a forearm swinging below the view shows nothing, and in the strike itself, from 3
		// frames before the hit window to its end, the elbow leads the whip)
		{
			var inView = new List<string>();
			var wellIn = new List<string>();
			float pop = 0f;
			string popAt = "";
			foreach ( var b in baked )
			{
				var m = models[b.Clip.Name];
				int seen = Enumerable.Range( 0, b.Clip.Frames ).Count( f => InView( m[f][re].Position ) || InView( m[f][le].Position ) );
				if ( seen > 0 ) inView.Add( $"{b.Clip.Name} {seen}/{b.Clip.Frames}" );
				int shown = Enumerable.Range( 0, b.Clip.Frames ).Count( f => Shown( m[f][re].Position ) || Shown( m[f][le].Position ) );
				if ( shown > 0 ) wellIn.Add( $"{b.Clip.Name} {shown}/{b.Clip.Frames}" );
				for ( int f = 1; f < b.Clip.Frames; f++ )
					foreach ( var (elbow, hand) in new[] { (re, rh), (le, lh) } )
					{
						if ( !InView( m[f][hand].Position ) || ( b.Clip.HitStart >= 0 && f >= b.Clip.HitStart - 3 && f <= b.Clip.HitEnd ) ) continue;
						float jerk = Vector3.Distance( m[f][elbow].Position, m[f - 1][elbow].Position ) - Vector3.Distance( m[f][hand].Position, m[f - 1][hand].Position );
						if ( jerk > pop ) { pop = jerk; popAt = $"{b.Clip.Name}:{f} {( elbow == re ? "right" : "left" )}"; }
					}
			}
			bool elbowsFail = kind == SurviveArmsKind.Hammer || kind == SurviveArmsKind.Spear;
			say( $"{label}: elbows in view: {( inView.Count == 0 ? "none" : string.Join( ", ", inView ) )} (3° inside its edges: {( wellIn.Count == 0 ? "none" : string.Join( ", ", wellIn ) )}); the most an elbow moves beyond its hand in a frame {pop:0.0} in ({popAt})" );
			if ( elbowsFail && wellIn.Count > 0 ) fail( $"{label}: an elbow 3° inside the view: {string.Join( ", ", wellIn )}" );
			if ( pop > ElbowPopAllowed ) fail( $"{label}: an elbow jumps {pop:0.0} in more than its hand in a frame ({popAt})" );
		}
		// The next combo blow can start once the last has landed (SurviveMelee: its hit's end and 0.05 s): how far the arms
		// jump there (the arms' sequences blend, so reported, not failed)
		if ( !bow )
		{
			var chains = new List<string>();
			foreach ( var (a, c) in new[] { (SurviveArms.Names.Combo1, SurviveArms.Names.Combo2), (SurviveArms.Names.Combo2, SurviveArms.Names.Combo3) } )
			{
				if ( !clips.TryGetValue( a, out var ba ) || !models.TryGetValue( c, out var mc ) ) continue;
				var pa = models[a][Math.Min( ba.Clip.Frames - 1, ba.Clip.HitEnd + 3 )];
				var pc = mc[0];
				chains.Add( $"{a}:{ba.Clip.HitEnd + 3}>{c}:0 hands {Math.Max( Vector3.Distance( pa[rh].Position, pc[rh].Position ), Vector3.Distance( pa[lh].Position, pc[lh].Position ) ):0.0} in" );
			}
			say( $"{label}: chained blows (blended in game): {string.Join( ", ", chains )}" );
		}
		// Both hands in view on a two-handed weapon: at rest and in each blow's hit window
		if ( SurviveFirstPerson.OffGrip.ContainsKey( kind ) )
		{
			var hands = new List<string>();
			var idleName = SurviveArms.Names.Idle;
			int restBoth = Enumerable.Range( 0, clips[idleName].Clip.Frames ).Count( f => Shown( Palm( idleName, f, true ) ) && Shown( Palm( idleName, f, false ) ) );
			hands.Add( $"at rest on {restBoth}/{clips[idleName].Clip.Frames}" );
			if ( restBoth < clips[idleName].Clip.Frames ) fail( $"{label}: both hands in view on only {restBoth}/{clips[idleName].Clip.Frames} frames at rest" );
			foreach ( var b in baked.Where( b => b.Clip.HitStart >= 0 ) )
			{
				// On some frame of the hit window, both palms well inside the view
				int both = Enumerable.Range( b.Clip.HitStart, Math.Min( b.Clip.HitEnd, b.Clip.Frames - 1 ) - b.Clip.HitStart + 1 ).Count( f => Shown( Palm( b.Clip.Name, f, true ) ) && Shown( Palm( b.Clip.Name, f, false ) ) );
				// The hammer's and spear's hands stay in view (palms inside the edges) from the hit's start to 10 frames after
				// its end: the weapon never flies on alone
				int through = Math.Min( b.Clip.HitEnd + 10, b.Clip.Frames - 1 );
				int missing = Enumerable.Range( b.Clip.HitStart, through - b.Clip.HitStart + 1 ).Count( f => !( InView( Palm( b.Clip.Name, f, true ) ) && InView( Palm( b.Clip.Name, f, false ) ) ) );
				hands.Add( $"{b.Clip.Name} on {both}/{b.Clip.HitEnd - b.Clip.HitStart + 1} of its hit, out on {missing} of {b.Clip.HitStart}-{through}" );
				if ( both == 0 ) fail( $"{label}: {b.Clip.Name}: the two hands never both in view in its hit window" );
				if ( missing > 0 && ( kind == SurviveArmsKind.Hammer || kind == SurviveArmsKind.Spear ) ) fail( $"{label}: {b.Clip.Name}: a hand out of view on {missing} frames of {b.Clip.HitStart}-{through}" );
			}
			say( $"{label}: both hands in view: {string.Join( ", ", hands )}" );
		}

		// Each weapon of the class in the hand
		var weaponClass = kind switch { SurviveArmsKind.OneHanded => SurviveWeaponClass.OneHanded, SurviveArmsKind.TwoHanded => SurviveWeaponClass.TwoHanded, SurviveArmsKind.Spear => SurviveWeaponClass.Spear, SurviveArmsKind.Hammer => SurviveWeaponClass.Hammer, _ => SurviveWeaponClass.Bow };
		var rightGrip = SurviveFirstPerson.RightGrip( rightPoint, kind, geometry );
		var leftGrip = SurviveFirstPerson.LeftGrip( leftPoint, kind, geometry );
		var bowGrip = SurviveFirstPerson.BowGrip( leftPoint, geometry );
		var members = SurviveWeapons.All.Where( w => w.Class == weaponClass ).ToList();
		bool exported = false;
		// The fists on their handles: each holding hand's worst over every weapon and frame (right, left)
		var holders = bow ? new[] { false } : SurviveFirstPerson.OffGrip.ContainsKey( kind ) ? new[] { true, false } : new[] { true };
		var fistBones = new[] { SurviveGrip.Find( geometry, rh, true ), SurviveGrip.Find( geometry, lh, false ) };
		var fistStats = new Dictionary<bool, FistStats>();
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
			// From where the right hand holds it (a hammer's by its butt) to its tip
			var gripped = bow ? grip : grip - new Vector3( SurviveFirstPerson.HandDown( kind ), 0f, 0f );
			bool Seen( BoneTransform at ) => Enumerable.Range( 0, 9 ).Any( i => InView( at.Apply( Vector3.Lerp( gripped, tip, i / 8f ) ) ) );
			// Its striking end: the top quarter from where the hand holds it to the tip (a hammer's or axe's head, a bat's
			// barrel, a blade's or spear's point); what must show and cross the middle, not any part of a long handle
			Vector3 HeadPoint( int i ) => Vector3.Lerp( gripped, tip, 0.75f + 0.25f * i / 4f );
			bool HeadSeen( BoneTransform at ) => bow ? Seen( at ) : Enumerable.Range( 0, 5 ).Any( i => InView( at.Apply( HeadPoint( i ) ) ) );
			float HeadFromMiddle( BoneTransform at ) => Enumerable.Range( 0, 5 ).Min( i => FromMiddle( at.Apply( HeadPoint( i ) ) ) );
			bool HandSeen( string clip, int f ) => InView( Palm( clip, f, !bow ) );
			var notes = new List<string>();
			// The fists closed on the handle: its line through the fist, the palm on it and the fingers round it, on every frame
			{
				var axisInWeapon = bow ? new BoneTransform( grip, Quaternion.CreateFromAxisAngle( Vector3.UnitY, -MathF.PI / 2 ) ) : PointOf( g, "right_hand" );
				var shape = new HandleShape( g, axisInWeapon, bow ? 2.5f : 1.5f );
				foreach ( bool right in holders )
				{
					var bones = fistBones[right ? 0 : 1];
					if ( bones == null ) { fail( $"{label}: the {( right ? "right" : "left" )} hand's fingers not found" ); continue; }
					if ( !fistStats.TryGetValue( right, out var stats ) ) fistStats[right] = stats = new FistStats();
					foreach ( var b in baked )
						for ( int f = 0; f < b.Clip.Frames; f++ )
							stats.Add( Measure( bones, models[b.Clip.Name][f], Place( b.Clip.Name, f ).Then( axisInWeapon ), shape ), $"{w.Code} {b.Clip.Name}:{f}", f == 0 && b == baked[0] );
				}
			}
			// Two hands on one handle kept a fist's width apart (palm to palm), or their meshes pass into each other
			if ( holders.Length == 2 && w == members.First() )
			{
				float least = float.MaxValue; string where = "";
				foreach ( var b in baked )
					for ( int f = 0; f < b.Clip.Frames; f++ )
					{
						var r = Palm( b.Clip.Name, f, true ); var l = Palm( b.Clip.Name, f, false );
						if ( !AtView( r ) && !AtView( l ) ) continue;
						float d = Vector3.Distance( r, l );
						if ( d < least ) { least = d; where = $"{b.Clip.Name}:{f}"; }
					}
				notes.Add( $"hands apart at least {least:0.0} in ({where})" );
				if ( least < HandsApartLeast ) fail( $"{label}: the two hands {least:0.0} in apart at {where} (at least {HandsApartLeast} in): the fists pass into each other" );
			}
			// A bow's nock (its space) where the string hand draws it, as SurviveBow places it
			var stringRest = g.Points.TryGetValue( "ammo", out var ammo ) ? ammo.Position : PointOf( g, "right_hand" ).Position;
			Vector3 HandInBow( string clip, int f ) => PlayerArms.Inverse( Place( clip, f ) ).Apply( models[clip][Math.Clamp( f, 0, models[clip].Length - 1 )][rh].Then( rightGrip ).Position );
			Vector3 NockAt( string clip, int f ) => SurviveArms.Nock( stringRest, HandInBow( clip, f ), BowMostDraw, BowStringReach );
			// The arrow shown as SurviveBow shows it: drawing or at full draw, with the hand on the string
			// The arrow's turn on the nock: past the riser's right side
			Quaternion ArrowTurn( Vector3 nock ) => Quaternion.CreateFromAxisAngle( Vector3.UnitZ, SurviveArms.ArrowYaw( nock, grip ) * MathF.PI / 180f );
			bool ArrowOn( string clip, int f ) => ( clip == SurviveArms.Names.BowDraw || clip == SurviveArms.Names.BowHold ) && SurviveArms.OnString( stringRest, HandInBow( clip, f ), BowMostDraw, BowStringReach );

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
			int restSeen = Enumerable.Range( 0, models[idle].Length ).Count( f => HeadSeen( Place( idle, f ) ) );
			notes.Add( $"at rest grip {V( rest.Apply( grip ) )}, tip {V( rest.Apply( tip ) )}, its head in view on {restSeen}/{models[idle].Length}; {g.Geometry.Min.X - grip.X:0} to {g.Geometry.Max.X - grip.X:0} in along it from the grip" );
			// Failed for the hammer and the spear (held out ahead, their heads in view at rest); a one-handed blade or a
			// two-handed bat or axe rests upright at the right, a long one's head above the view (reported)
			if ( restSeen < models[idle].Length && ( kind == SurviveArmsKind.Hammer || kind == SurviveArmsKind.Spear ) ) fail( $"{label}: {w.Id}: its head not in view at rest" );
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
				// The way back no faster than the blow; a hammer's and a spear's at most half as fast (a heavy head or a long
				// haft brought back, not a second blow)
				float backShare = kind == SurviveArmsKind.Hammer || kind == SurviveArmsKind.Spear ? BackShareHeavy : 1f;
				if ( back > speed * backShare ) fail( $"{label}: {w.Id}: {name}: the way back ({back:0.0} m/s) faster than {backShare:0.##} of the blow ({speed:0.0} m/s)" );
				// The head (not the handle) crosses near the middle in the hit window
				float closest = Enumerable.Range( hs, he - hs + 1 ).Min( f => HeadFromMiddle( Place( name, f ) ) );
				int middle = ( hs + he ) / 2;
				bool shown = Seen( Place( name, middle ) ) || HandSeen( name, middle );
				// The edge or face leads: the weapon's -Z against the tip's way at the fastest frame (across the weapon's line)
				string edgeNote = "";
				if ( kind != SurviveArmsKind.Spear )
				{
					var at = Place( name, fastest );
					var axis = Vector3.Normalize( at.Apply( tip ) - at.Apply( gripped ) );
					var way = tips[fastest] - tips[fastest - 1];
					way -= axis * Vector3.Dot( way, axis );
					if ( way.LengthSquared() > 1e-6f )
					{
						float edge = MathF.Acos( Math.Clamp( Vector3.Dot( Vector3.Normalize( at.ApplyDirection( -Vector3.UnitZ ) ), Vector3.Normalize( way ) ), -1f, 1f ) ) * 180f / MathF.PI;
						edgeNote = $", edge {edge:0}° off its way";
						if ( edge > EdgeWithin ) fail( $"{label}: {w.Id}: {name}: the edge or face {edge:0}° off the way it strikes (frame {fastest})" );
					}
				}
				notes.Add( $"{name} hit {hs}-{he}: fastest at {fastest} ({speed:0.0} m/s, back {back:0.0}), its head {closest:0}° from the middle{edgeNote}{( shown ? "" : ", NOT IN VIEW" )}" );
				if ( fastest < hs || fastest > he ) fail( $"{label}: {w.Id}: {name}: fastest at frame {fastest}, outside its hit window {hs}-{he}" );
				float crossWithin = kind == SurviveArmsKind.OneHanded || kind == SurviveArmsKind.TwoHanded ? CrossWithinSwung : CrossWithin;
				if ( closest > crossWithin ) fail( $"{label}: {w.Id}: {name}: its head comes no nearer than {closest:0}° to the middle of the view in its hit window" );
				if ( !shown ) fail( $"{label}: {w.Id}: {name}: neither the weapon nor its hand in view at the hit (frame {middle})" );
				// The wind-up: a hammer's head in view from the wind-up to the strike (cocked at the edge, not a lone fist)
				if ( b.Clip.WindFrom >= 0 && b.Clip.WindFrom < hs )
				{
					int hidden = Enumerable.Range( b.Clip.WindFrom, hs - b.Clip.WindFrom ).Count( f => !HeadSeen( Place( name, f ) ) );
					notes.Add( $"{name} wound up {b.Clip.WindFrom}-{hs - 1}, its head out of view on {hidden}" );
					if ( hidden > 0 && kind == SurviveArmsKind.Hammer ) fail( $"{label}: {w.Id}: {name}: the head out of view on {hidden} frames of its wind-up ({b.Clip.WindFrom}-{hs - 1})" );
				}
				// A thrust: driven over a few frames (not snapped in one), long (the point's reach along the view from where it
				// was cocked to its furthest in the window) and held out a moment
				if ( kind == SurviveArmsKind.Spear )
				{
					int cockedFrom = Math.Max( 1, hs - 8 );
					float far = Enumerable.Range( hs, he - hs + 1 ).Max( f => tips[f].X );
					// The reach: from where the point is drawn back furthest to where it gets in the window (an overhand
					// blow's point goes down as well as out)
					int cockedAt = Enumerable.Range( cockedFrom, hs - cockedFrom + 1 ).OrderBy( f => tips[f].X ).First();
					float reach = Enumerable.Range( hs, he - hs + 1 ).Max( f => Vector3.Distance( tips[f], tips[cockedAt] ) );
					float step = Enumerable.Range( cockedFrom, he - cockedFrom + 1 ).Max( f => tips[f].X - tips[f - 1].X );
					int heldOut = Enumerable.Range( hs, Math.Min( tips.Length - 1, he + 8 ) - hs + 1 ).Count( f => tips[f].X > far - 1.5f );
					notes.Add( $"{name} thrust {reach:0} in, at most {step:0.0} in a frame, held out {heldOut} f" );
					if ( speed < ThrustSpeedFloor ) fail( $"{label}: {w.Id}: {name}: the thrust's point at most {speed:0.0} m/s in its hit window (under {ThrustSpeedFloor} m/s)" );
					if ( reach < ThrustReachFloor ) fail( $"{label}: {w.Id}: {name}: the thrust reaches only {reach:0.0} in (under {ThrustReachFloor} in)" );
					if ( step > reach * ThrustStepShare ) fail( $"{label}: {w.Id}: {name}: the thrust snaps {step:0.0} of its {reach:0.0} in in one frame" );
					if ( heldOut < 3 ) fail( $"{label}: {w.Id}: {name}: the thrust held out only {heldOut} frames" );
				}
			}
			// Overhand spear blows (SurviveFirstPerson.Overhand): cocked with the rear palm above the eye line and in view,
			// the point angled down, then driven forward and down
			if ( kind == SurviveArmsKind.Spear && w == members.First() )
				foreach ( var name in SurviveFirstPerson.Overhand )
				{
					if ( !clips.TryGetValue( name, out var b ) ) { fail( $"{label}: no overhand clip {name}" ); continue; }
					int hs = b.Clip.HitStart, he = Math.Min( b.Clip.HitEnd, b.Clip.Frames - 1 ), cocked = Math.Max( 0, hs - 4 );
					var palm = Palm( name, cocked, true );
					var line = Place( name, cocked ).ApplyDirection( Vector3.UnitX );
					var from = Place( name, cocked ).Apply( tip );
					var to = Place( name, he ).Apply( tip );
					var palmHit = Palm( name, he, true );
					float palmUp = Elevation( palmHit ), drop = Elevation( from ) - Elevation( to );
					notes.Add( $"{name} overhand: rear palm {V( palm )} at {cocked}, {palmUp:0}° up at {he}, haft down {-line.Z:0.00}, point {V( from )} to {V( to )} (down {drop:0}°)" );
					if ( palmUp < OverhandPalmLeast ) fail( $"{label}: {name}: the rear palm dropped {-palmUp:0}° below the eye line by the hit's end (at least {OverhandPalmLeast}°): the blow ends low" );
					if ( drop < OverhandDropLeast ) fail( $"{label}: {name}: the point angled down only {drop:0}° through the blow (at least {OverhandDropLeast}°)" );
					if ( palm.Z < 0.5f || !Shown( palm ) ) fail( $"{label}: {name}: the rear palm at {V( palm )} when cocked, not raised above the eye line in view" );
					if ( line.Z > -0.1f ) fail( $"{label}: {name}: the point not angled down when cocked (haft {line.Z:0.00})" );
					if ( to.X < from.X + 10f || to.Z > from.Z - 2f ) fail( $"{label}: {name}: the point not driven forward and down ({V( from )} to {V( to )})" );
					// The head driven down beside the fists, not behind the right forearm (which runs from the fists to the lower right)
					for ( int f = hs; f <= he; f++ )
					{
						float head = Azimuth( Place( name, f ).Apply( tip ) ), fists = Math.Min( Azimuth( Palm( name, f, true ) ), Azimuth( Palm( name, f, false ) ) );
						if ( f == he ) notes.Add( $"{name} overhand: head {head:0}° across at {f}, the fists from {fists:0}°" );
						if ( head > fists - OverhandHeadClear ) { fail( $"{label}: {name}: the head at {head:0}° across hidden by the forearms (fists from {fists:0}°, at least {OverhandHeadClear}° left of them) at {f}" ); break; }
					}
				}
			if ( kind == SurviveArmsKind.Spear && w == members.First() && models.ContainsKey( SurviveArms.Names.ChargeHold ) )
			{
				int raised = Enumerable.Range( 0, models[SurviveArms.Names.ChargeHold].Length ).Count( f => Palm( SurviveArms.Names.ChargeHold, f, true ) is var p && p.Z > 0.5f && Shown( p ) );
				notes.Add( $"charge held raised on {raised}/{models[SurviveArms.Names.ChargeHold].Length}" );
				if ( raised < models[SurviveArms.Names.ChargeHold].Length ) fail( $"{label}: the held charge's rear palm not raised above the eye line in view" );
			}
			// No weapon in view with neither hand in it (or just past its edge) outside a hit window (a weapon floating on its own)
			if ( w == members.First() )
			{
				var floating = new List<string>();
				foreach ( var b in baked )
				{
					int n = Enumerable.Range( 0, b.Clip.Frames ).Count( f => ( b.Clip.HitStart < 0 || f < b.Clip.HitStart || f > b.Clip.HitEnd ) && Seen( Place( b.Clip.Name, f ) ) && !AtView( Palm( b.Clip.Name, f, true ) ) && !AtView( Palm( b.Clip.Name, f, false ) ) );
					if ( n > 0 ) floating.Add( $"{b.Clip.Name} {n}" );
				}
				notes.Add( $"weapon in view without a hand: {( floating.Count == 0 ? "never" : string.Join( ", ", floating ) )}" );
				if ( floating.Count > 0 ) fail( $"{label}: {w.Id}: the weapon in view with neither hand on {string.Join( ", ", floating )} frames" );
			}
			// Held: the charge, the full draw: the weapon or its hand in view on every frame
			foreach ( var held in new[] { SurviveArms.Names.ChargeHold, SurviveArms.Names.ChargeLoop, SurviveArms.Names.BowHold } )
			{
				if ( !models.ContainsKey( held ) ) continue;
				// A hammer's or spear's head itself (not a fist at the edge)
				bool headOnly = kind == SurviveArmsKind.Hammer || kind == SurviveArmsKind.Spear;
				int seen = Enumerable.Range( 0, models[held].Length ).Count( f => headOnly ? HeadSeen( Place( held, f ) ) : Seen( Place( held, f ) ) || HandSeen( held, f ) );
				notes.Add( $"{held} {( headOnly ? "head " : "" )}in view on {seen}/{models[held].Length}" );
				if ( seen < models[held].Length ) fail( $"{label}: {w.Id}: {( headOnly ? "the head" : "neither the weapon nor its hand" )} in view on only {seen} of {models[held].Length} frames of {held}" );
			}
			if ( bow )
			{
				// The arrow ahead at full draw, its head by the crosshair; the nock drawn by the string hand, at rest otherwise
				var full = Place( SurviveArms.Names.BowHold, 0 );
				var fullTurn = ArrowTurn( NockAt( SurviveArms.Names.BowHold, 0 ) );
				var arrow = full.ApplyDirection( Vector3.Transform( Vector3.UnitX, fullTurn ) );
				float head = FromMiddle( full.Apply( tip ) );
				float Drawn( string clip, int f ) => stringRest.X - NockAt( clip, f ).X;
				float drawn = Drawn( SurviveArms.Names.BowHold, 0 ), atRest = Drawn( idle, 0 );
				float loosed = Enumerable.Range( 6, Math.Max( 0, models[SurviveArms.Names.BowRelease].Length - 6 ) ).Select( f => Drawn( SurviveArms.Names.BowRelease, f ) ).DefaultIfEmpty( 0f ).Max();
				notes.Add( $"arrow along ({arrow.X:0.00}, {arrow.Y:0.00}, {arrow.Z:0.00}), its head {head:0}° from the middle; nock drawn {drawn:0.0} in at full draw, {atRest:0.0} at rest, {loosed:0.0} once loosed" );
				if ( arrow.X < 0.95f ) fail( $"{label}: {w.Id}: the arrow points ({arrow.X:0.00}, {arrow.Y:0.00}, {arrow.Z:0.00}), not ahead" );
				if ( head > 15f ) fail( $"{label}: {w.Id}: the arrow's head {head:0}° from the crosshair at full draw" );
				if ( Covers( g, full ) ) fail( $"{label}: {w.Id}: the bow over the crosshair at full draw" );
				// The bow at arm's length, canted (its top leaning left), its riser crossing the crosshair's height at the left
				var riser = full.Apply( grip );
				var up = full.ApplyDirection( Vector3.UnitZ );
				float cant = MathF.Atan2( up.Y, up.Z ) * 180f / MathF.PI;
				var level = Math.Abs( up.Z ) < 0.05f ? riser : riser + up * ( -riser.Z / up.Z );
				float riserSide = MathF.Atan2( level.Y, level.X ) * 180f / MathF.PI;
				notes.Add( $"riser {riser.Length():0} in out, canted {cant:0}°, {riserSide:0.0}° left of the crosshair at its height" );
				// How far the riser reaches to the right by the arrow rest (its space), on the side the arrow passes
				float face = g.Geometry.Batches.SelectMany( b => b.Positions ).Where( v => Math.Abs( v.X - grip.X ) < 2f && Math.Abs( v.Z - stringRest.Z ) < 2f ).Select( v => grip.Y - v.Y ).DefaultIfEmpty( 0f ).Max();
				notes.Add( $"the riser reaching {face:0.0} in right of its middle by the rest, the arrow passing {SurviveArms.ArrowSide:0.0} in" );
				if ( riser.Length() < BowOut.Least || riser.Length() > BowOut.Most ) fail( $"{label}: {w.Id}: the riser {riser.Length():0} in out at full draw" );
				if ( cant < BowCant.Least || cant > BowCant.Most ) fail( $"{label}: {w.Id}: the bow canted {cant:0}° at full draw" );
				if ( riserSide < RiserLeft ) fail( $"{label}: {w.Id}: the riser {riserSide:0.0}° left of the crosshair at full draw" );
				// On the release the string hand flies back through the view, and the bow comes off the crosshair
				var releaseName = SurviveArms.Names.BowRelease;
				int handShown = Enumerable.Range( 1, Math.Min( 10, models[releaseName].Length - 1 ) ).Count( f => InView( Palm( releaseName, f, true ) ) );
				int stillOver = Enumerable.Range( 8, Math.Max( 0, models[releaseName].Length - 8 ) ).Count( f => Covers( g, Place( releaseName, f ) ) );
				notes.Add( $"release: string hand in view on {handShown} of frames 1-10, bow over the crosshair on {stillOver} from frame 8" );
				if ( handShown == 0 ) fail( $"{label}: {w.Id}: the string hand never seen on the release" );
				if ( stillOver > 0 ) fail( $"{label}: {w.Id}: the bow over the crosshair on {stillOver} frames of the release after frame 8" );
				// The arrow nocked only once the string hand is on the string: never on the draw's first frames (the bow still
				// coming up), on every frame of the full draw
				var drawName = SurviveArms.Names.BowDraw;
				int firstOn = Enumerable.Range( 0, models[drawName].Length ).FirstOrDefault( f => ArrowOn( drawName, f ), -1 );
				int holdOn = Enumerable.Range( 0, models[SurviveArms.Names.BowHold].Length ).Count( f => ArrowOn( SurviveArms.Names.BowHold, f ) );
				notes.Add( $"arrow nocked from {drawName} frame {firstOn}, on {holdOn}/{models[SurviveArms.Names.BowHold].Length} of the hold" );
				if ( firstOn < ArrowNockedFrom ) fail( $"{label}: {w.Id}: the arrow shown from {drawName} frame {firstOn}, before the hand is on the string" );
				if ( holdOn < models[SurviveArms.Names.BowHold].Length ) fail( $"{label}: {w.Id}: the arrow off the string on {models[SurviveArms.Names.BowHold].Length - holdOn} frames of the full draw" );
				if ( drawn < 6f ) fail( $"{label}: {w.Id}: the nock isn't drawn at full draw" );
				if ( atRest > 0f || loosed > 0f ) fail( $"{label}: {w.Id}: the nock drawn at rest or after the release" );
				// From the model's own geometry at full draw: the string drawn to the nock by the string hand under the
				// cheek, the nocked arrow along the line of sight with its head by the crosshair
				if ( bowed( w ) is { } shape )
				{
					var nock = NockAt( SurviveArms.Names.BowHold, 0 );
					var nockSeen = full.Apply( nock );
					float handOff = Vector3.Distance( nockSeen, Palm( SurviveArms.Names.BowHold, 0, true ) );
					float stringBack = shape.HasString ? shape.String( nock ).Select( v => stringRest.X - v.X ).DefaultIfEmpty( 0f ).Max() : 0f;
					notes.Add( $"full draw: nock at {V( nockSeen )}, {handOff:0.0} in from the string hand, string drawn {stringBack:0.0} in" );
					if ( !shape.HasString ) fail( $"{label}: {w.Id}: no string bone in the bow's model" );
					else if ( stringBack < 6f ) fail( $"{label}: {w.Id}: the string drawn only {stringBack:0.0} in at full draw" );
					if ( handOff > 3f ) fail( $"{label}: {w.Id}: the nock {handOff:0.0} in from the string hand at full draw" );
					if ( nockSeen.X < 2f || nockSeen.Z > 0f || nockSeen.Length() > 12f ) fail( $"{label}: {w.Id}: the nock at {V( nockSeen )} at full draw, not under the cheek" );
					if ( shape.Arrow != null )
					{
						var arrowPoints = shape.Arrow.Geometry.Batches.SelectMany( b => b.Positions ).ToList();
						var headLocal = arrowPoints.OrderByDescending( v => v.X ).First();
						var headSeen = full.Apply( nock + Vector3.Transform( headLocal, fullTurn ) );
						var line = Vector3.Normalize( headSeen - nockSeen );
						float off = MathF.Acos( Math.Clamp( line.X, -1f, 1f ) ) * 180f / MathF.PI;
						float headOff = FromMiddle( headSeen );
						// Seen: its head not hidden behind the bow, and a length of it showing on screen
						bool headHidden = !InView( headSeen ) || Hides( g, full, headSeen );
						var shownAlong = Enumerable.Range( 0, 21 ).Select( i => Vector3.Lerp( nockSeen, headSeen, i / 20f ) ).Where( p => InView( p ) && !Hides( g, full, p ) ).ToList();
						float span = shownAlong.Count < 2 ? 0f : MathF.Acos( Math.Clamp( Vector3.Dot( Vector3.Normalize( shownAlong[0] ), Vector3.Normalize( shownAlong[^1] ) ), -1f, 1f ) ) * 180f / MathF.PI;
						notes.Add( $"arrow {headLocal.X:0} in, its head at {V( headSeen )} ({headOff:0.0}° from the crosshair{( headHidden ? ", HIDDEN" : "" )}), {off:0.0}° off the line of sight, {shownAlong.Count}/21 of it showing over {span:0}°" );
						if ( headOff > ArrowHeadWithin ) fail( $"{label}: {w.Id}: the arrow's head {headOff:0.0}° from the crosshair at full draw" );
						if ( off > ArrowLineWithin ) fail( $"{label}: {w.Id}: the arrow {off:0.0}° off the line of sight at full draw" );
						if ( headHidden ) fail( $"{label}: {w.Id}: the arrow's head hidden at full draw" );
						if ( span < ArrowShownSpan ) fail( $"{label}: {w.Id}: the arrow shows over only {span:0}° at full draw" );
					}
					else fail( $"{label}: {w.Id}: no arrow model" );
				}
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
				if ( near < WeaponNearestAllowed ) fail( $"{label}: {w.Id}: the weapon comes {near:0.0} in from the eyes ({at}; at least {WeaponNearestAllowed} in)" );
			}
			say( $"{label}: {w.Id} {w.Code}: " + string.Join( "; ", notes ) );
			if ( Env( "SURVIVE_ARMS_TRACK" ) is { } trackList && w == members.First() ) Trace( label, models, trackList, ( c, f ) => Palm( c, f, true ), ( c, f ) => Palm( c, f, false ), rh, lh, ( c, f ) => Place( c, f ), tip,
				( c, f ) => $"R {clips[c].RightBend[f]:0}/{clips[c].RightDeviation[f]:0}/{clips[c].RightTwist[f]:0} L {clips[c].LeftBend[f]:0}/{clips[c].LeftDeviation[f]:0}/{clips[c].LeftTwist[f]:0}" );
			if ( outDir != null && !exported && ( Env( "SURVIVE_ARMS_WEAPON" ) is not { } pick || w.Id.Contains( pick, StringComparison.OrdinalIgnoreCase ) ) )
			{
				exported = true;
				Export( outDir, $"{who}_{kind}", geometry, baked, models, g, onHand, holding, frameList, bow ? bowed( w ) : null, NockAt, ArrowOn, ArrowTurn );
			}
		}
		foreach ( var pair in fistStats.OrderByDescending( p => p.Key ) )
		{
			var stats = pair.Value;
			string hand = bow ? "bow hand" : pair.Key ? "right hand" : "left hand";
			say( $"{label}: {hand} on the handle over {members.Count} weapons and every frame: {stats}" );
			if ( stats.Out > 0 ) fail( $"{label}: the {hand} not closed on the handle on {stats.Out}/{stats.Frames} frames (first {string.Join( ", ", stats.OutAt )})" );
		}
	}

	/// <summary>SurviveBow's most draw of the nock and how far off the arrow's line the hand may be (inches).</summary>
	const float BowMostDraw = 26f, BowStringReach = 6f;

	/// <summary>How far (inches) the elbows may move where one clip hands over to the next.</summary>
	const float ElbowJumpAllowed = 1.25f;

	/// <summary>At full draw, how far the arrow's head may be from the crosshair and the arrow from the line of sight (degrees).</summary>
	const float ArrowHeadWithin = 6f, ArrowLineWithin = 10f;

	/// <summary>
	/// At full draw: how far out the bow's grip is (inches), how far its top leans left (degrees), and the least the
	/// riser is left of the crosshair where it crosses the crosshair's height (degrees).
	/// </summary>
	static readonly (float Least, float Most) BowOut = (24f, 28f), BowCant = (15f, 25f);
	const float RiserLeft = 5f;

	/// <summary>The first frame of the bow's draw the arrow may show from (the hand reaches the string later).</summary>
	const int ArrowNockedFrom = 10;

	/// <summary>
	/// A spear thrust's point: the least speed (m/s) at its fastest in the hit window, the least reach (inches) along the
	/// view, and the most of that reach it may make in one frame (a drive, not a snap).
	/// </summary>
	const float ThrustSpeedFloor = 7f, ThrustReachFloor = 16f, ThrustStepShare = 0.5f;

	/// <summary>How near (inches) the arms may come to the eyes (the bow's string hand anchors at the cheek), the melee arms, the weapon.</summary>
	const float NearestAllowed = 4f, ArmsNearestMelee = 5.5f, WeaponNearestAllowed = 8f;

	/// <summary>An overhand spear blow's rear palm at the hit's end no lower than this below the eye line (degrees; it
	/// drives the point down from above, not ending as an underarm thrust), and its point angled down by this much.</summary>
	const float OverhandPalmLeast = -5f, OverhandDropLeast = 6f;

	/// <summary>Degrees across the view, right positive (view space: left is +Y).</summary>
	static float Azimuth( Vector3 p ) => MathF.Atan2( -p.Y, p.X ) * 180f / MathF.PI;

	/// <summary>The two hands on one handle no nearer than this, palm to palm (inches; a fist is about 3.5 in wide).</summary>
	const float HandsApartLeast = 3.8f;

	/// <summary>An overhand spear blow's head at the hit at least this far left of both fists (degrees), clear of the right forearm.</summary>
	const float OverhandHeadClear = 6f;

	static float Elevation( Vector3 p ) => MathF.Atan2( p.Z, MathF.Sqrt( p.X * p.X + p.Y * p.Y ) ) * 180f / MathF.PI;

	/// <summary>A hammer's or spear's way back after a blow: at most this share of the blow's speed.</summary>
	const float BackShareHeavy = 0.5f;

	/// <summary>How far (degrees) a blade's edge or a hammer's face may be off the way it strikes, at the blow's fastest.</summary>
	const float EdgeWithin = 80f;

	/// <summary>The most a forearm in view may twist (degrees of supination from the bind's palm down).</summary>
	const float TwistLeast = -90f, TwistMost = 170f;

	/// <summary>The most an elbow may move beyond its hand's move in one frame (inches).</summary>
	const float ElbowPopAllowed = 2f;

	/// <summary>At full draw the arrow shows over at least this much of the view (degrees).</summary>
	const float ArrowShownSpan = 8f;

	/// <summary>The most a wrist in view may bend (degrees from the forearm's line).</summary>
	const float WristAllowed = 70f;

	/// <summary>How near (degrees) to the middle of the view a blow's weapon must come in its hit window.</summary>
	const float CrossWithin = 20f;

	/// <summary>
	/// The same for a one- or two-handed weapon's head: these cross with the hand low in the middle and the blade or bat
	/// up from it (pointed straight ahead the wrist bends past <see cref="WristAllowed"/>), so the head passes a little higher.
	/// </summary>
	const float CrossWithinSwung = 25f;

	/// <summary>
	/// How far (inches) a closed fist's palm skin and its index, middle and ring fingers' middle bones may be from a
	/// handle's surface (its line less its radius), and how near: the finger bones no nearer than the surface (a finger
	/// through the handle). The most a handle may slant across the knuckles' line and the least the fingers wrap round
	/// it from the palm (degrees).
	/// </summary>
	const float GripSlack = 0.6f, GripSlantMost = 20f, GripWrapLeast = 100f;

	/// <summary>
	/// A handle's cross-sections every quarter inch along its line (the weapon's triangles' edges crossing each plane
	/// square to it, within <c>near</c> of the line): each one's middle (off the line) and radius (the median of its
	/// crossings' distances from the middle).
	/// </summary>
	sealed class HandleShape
	{
		const float Step = 0.25f;
		readonly Dictionary<int, (Vector2 Centre, float Radius)> sections = new Dictionary<int, (Vector2, float)>();

		/// <summary><paramref name="axis"/>: the handle's line in the weapon's space (its +X).</summary>
		public HandleShape( WeaponGeometry g, BoneTransform axis, float near )
		{
			var toAxis = PlayerArms.Inverse( axis );
			var cuts = new Dictionary<int, List<Vector2>>();
			foreach ( var batch in g.Geometry.Batches )
			{
				var points = batch.Positions.Select( toAxis.Apply ).ToArray();
				for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
					for ( int e = 0; e < 3; e++ )
					{
						var p = points[batch.Indices[t + e]];
						var q = points[batch.Indices[t + ( e + 1 ) % 3]];
						float lo = Math.Min( p.X, q.X ), hi = Math.Max( p.X, q.X );
						if ( hi - lo < 1e-5f ) continue;
						for ( int k = (int)MathF.Ceiling( lo / Step ); k * Step <= hi; k++ )
						{
							float u = ( k * Step - p.X ) / ( q.X - p.X );
							var c = new Vector2( p.Y + ( q.Y - p.Y ) * u, p.Z + ( q.Z - p.Z ) * u );
							if ( c.Length() > near ) continue;
							if ( !cuts.TryGetValue( k, out var list ) ) cuts[k] = list = new List<Vector2>();
							list.Add( c );
						}
					}
			}
			foreach ( var pair in cuts )
			{
				var list = pair.Value;
				if ( list.Count < 6 ) continue;
				var centre = new Vector2( ( list.Min( c => c.X ) + list.Max( c => c.X ) ) / 2f, ( list.Min( c => c.Y ) + list.Max( c => c.Y ) ) / 2f );
				var radii = list.Select( c => Vector2.Distance( c, centre ) ).OrderBy( r => r ).ToList();
				sections[pair.Key] = (centre, radii[radii.Count / 2]);
			}
		}

		/// <summary>The section nearest <paramref name="along"/> (within 2 in), if any.</summary>
		public (Vector2 Centre, float Radius)? At( float along )
		{
			int k = (int)MathF.Round( along / Step );
			for ( int d = 0; d <= 8; d++ )
			{
				if ( sections.TryGetValue( k + d, out var s ) ) return s;
				if ( sections.TryGetValue( k - d, out s ) ) return s;
			}
			return null;
		}
	}

	/// <summary>
	/// One fist on its handle on a frame (inches off the surface, degrees): the palm's skin centre, the index, middle and
	/// ring fingers' middle bones (farthest and nearest), the handle's radius there, the thumb's pad against the palm
	/// round the handle (the cosine: below 0 is the far side of the handle from the palm, where a fist's thumb closes
	/// over the fingers), the handle's slant to the knuckles' line and how far round from the palm the fingers wrap.
	/// </summary>
	readonly struct Fist
	{
		public readonly float Palm, MidFar, MidNear, Radius, Thumb, Slant, Wrap;
		public Fist( float palm, float midFar, float midNear, float radius, float thumb, float slant, float wrap ) { Palm = palm; MidFar = midFar; MidNear = midNear; Radius = radius; Thumb = thumb; Slant = slant; Wrap = wrap; }
		public bool Out => Palm > GripSlack || MidFar > GripSlack || MidNear < 0f || Thumb > 0f || Slant > GripSlantMost || Wrap < GripWrapLeast;
		public override string ToString() => $"palm {Palm:0.00}, finger middles {MidNear:0.00} to {MidFar:0.00} off the surface (r {Radius:0.00}), thumb {Thumb:0.00}, slant {Slant:0}°, wrap {Wrap:0}°";
	}

	/// <summary>A hand's fists over many frames: each measure's worst and where, and the frames out of the fist.</summary>
	sealed class FistStats
	{
		public int Frames, Out;
		public readonly List<string> OutAt = new List<string>();
		readonly List<float> radii = new List<float>();
		(float Value, string At) palm = (float.MinValue, ""), far = (float.MinValue, ""), near = (float.MaxValue, ""), thumb = (float.MinValue, ""), slant = (float.MinValue, ""), wrap = (float.MaxValue, "");
		readonly List<float> palms = new List<float>(), mids = new List<float>();

		public void Add( Fist? measured, string at, bool first )
		{
			Frames++;
			if ( measured is not { } fist ) { Out++; if ( OutAt.Count < 3 ) OutAt.Add( at + " (off the handle's ends)" ); return; }
			if ( first ) radii.Add( fist.Radius );
			if ( fist.Out ) { Out++; if ( OutAt.Count < 3 ) OutAt.Add( $"{at}: {fist}" ); }
			palms.Add( fist.Palm );
			mids.Add( fist.MidFar );
			if ( fist.Palm > palm.Value ) palm = (fist.Palm, at);
			if ( fist.MidFar > far.Value ) far = (fist.MidFar, at);
			if ( fist.MidNear < near.Value ) near = (fist.MidNear, at);
			if ( fist.Thumb > thumb.Value ) thumb = (fist.Thumb, at);
			if ( fist.Slant > slant.Value ) slant = (fist.Slant, at);
			if ( fist.Wrap < wrap.Value ) wrap = (fist.Wrap, at);
		}

		static float Median( List<float> v ) => v.Count == 0 ? float.NaN : v.OrderBy( x => x ).ElementAt( v.Count / 2 );

		public override string ToString() => $"handle radius {( radii.Count == 0 ? "?" : $"{radii.Min():0.00}-{radii.Max():0.00}" )} in; off its surface (inches, median/worst) the palm {Median( palms ):0.00}/{palm.Value:0.00} ({palm.At}), " +
			$"the finger middles {Median( mids ):0.00}/{far.Value:0.00} ({far.At}), nearest {near.Value:0.00} ({near.At}); thumb against the palm at most {thumb.Value:0.00} ({thumb.At}); " +
			$"slant at most {slant.Value:0}° ({slant.At}); wrap at least {wrap.Value:0}° ({wrap.At}); out of the fist on {Out}/{Frames} frames";
	}

	/// <summary>A fist (<paramref name="hand"/>, posed as <paramref name="model"/>, view space) on a handle whose line is <paramref name="axis"/>'s +X (view space).</summary>
	static Fist? Measure( SurviveGrip.HandBones hand, BoneTransform[] model, BoneTransform axis, HandleShape shape )
	{
		var toAxis = PlayerArms.Inverse( axis );
		Vector3 P( int i ) => model[i].Position;
		var (palm, _) = SurviveGrip.Palm( hand, P );
		var palmLocal = toAxis.Apply( palm );
		if ( shape.At( palmLocal.X ) is not { } home ) return null;
		// Off the handle's middle where the point is along it
		(Vector2 Off, float Radius) Round( Vector3 p )
		{
			var l = toAxis.Apply( p );
			var s = shape.At( l.X ) ?? home;
			return (new Vector2( l.Y, l.Z ) - s.Centre, s.Radius);
		}
		var palmOff = Round( palm );
		var mids = hand.Fingers.Take( 3 ).Select( f => Round( ( P( f[1] ) + P( f[2] ) ) / 2f ) ).ToArray();
		var t = hand.Thumb;
		var thumb = Round( P( t[2] ) + ( P( t[2] ) - P( t[1] ) ) * 0.4f );
		var knuckles = Vector3.Normalize( P( hand.Fingers[0][0] ) - P( hand.Fingers[3][0] ) );
		float slant = MathF.Acos( Math.Clamp( MathF.Abs( Vector3.Dot( knuckles, axis.ApplyDirection( Vector3.UnitX ) ) ), 0f, 1f ) ) * 180f / MathF.PI;
		var wrapTo = mids.Aggregate( Vector2.Zero, ( sum, m ) => sum + Vector2.Normalize( m.Off ) );
		float Between( Vector2 a, Vector2 b ) => MathF.Acos( Math.Clamp( Vector2.Dot( Vector2.Normalize( a ), Vector2.Normalize( b ) ), -1f, 1f ) ) * 180f / MathF.PI;
		return new Fist( palmOff.Off.Length() - palmOff.Radius, mids.Max( m => m.Off.Length() - m.Radius ), mids.Min( m => m.Off.Length() - m.Radius ), palmOff.Radius,
			Vector2.Dot( Vector2.Normalize( thumb.Off ), Vector2.Normalize( palmOff.Off ) ), slant, Between( palmOff.Off, wrapTo ) );
	}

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

	/// <summary>Whether the weapon, placed in view, hides a view-space point (a triangle of it nearer, over the point on screen).</summary>
	static bool Hides( WeaponGeometry g, BoneTransform place, Vector3 point )
	{
		if ( point.X < 1f ) return false;
		var q = new Vector2( point.Y / point.X, point.Z / point.X );
		foreach ( var batch in g.Geometry.Batches )
		{
			var points = batch.Positions.Select( v => place.Apply( v ) ).ToArray();
			for ( int t = 0; t + 2 < batch.Indices.Count; t += 3 )
			{
				var a = points[batch.Indices[t]]; var b = points[batch.Indices[t + 1]]; var c = points[batch.Indices[t + 2]];
				if ( a.X < 1f || b.X < 1f || c.X < 1f || ( a.X + b.X + c.X ) / 3f > point.X - 0.5f ) continue;
				if ( Inside( q, new Vector2( a.Y / a.X, a.Z / a.X ), new Vector2( b.Y / b.X, b.Z / b.X ), new Vector2( c.Y / c.X, c.Z / c.X ) ) ) return true;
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

	/// <summary>SURVIVE_ARMS_TRACK=clip[/step],...: each clip's weapon grip and tip, the two palms and the elbows in view space every few frames.</summary>
	static void Trace( string label, Dictionary<string, BoneTransform[][]> models, string list, Func<string, int, Vector3> rightPalm, Func<string, int, Vector3> leftPalm, int rh, int lh, Func<string, int, BoneTransform> place, Vector3 tip, Func<string, int, string> wrists )
	{
		foreach ( var item in list.Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var parts = item.Split( '/' );
			int step = parts.Length > 1 && int.TryParse( parts[1], out int s ) && s > 0 ? s : 5;
			if ( !models.TryGetValue( parts[0], out var frames ) ) continue;
			for ( int f = 0; f < frames.Length; f += step )
			{
				var w = place( parts[0], f );
				Console.WriteLine( $"{label} {parts[0]} {f,3}: weapon {V( w.Position )} tip {V( w.Apply( tip ) )} right {V( rightPalm( parts[0], f ) )} left {V( leftPalm( parts[0], f ) )} elbows {V( frames[f][rh - 1].Position )} {V( frames[f][lh - 1].Position )} wrists {wrists( parts[0], f )}" );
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

	/// <summary>
	/// One posed frame as an OBJ: the arms' skin (group arms) and the weapon on the hand bone at <paramref name="onHand"/>
	/// (group weapon; <paramref name="vertex"/>: a vertex of it moved, as a bow's string drawn), and <paramref name="extra"/>
	/// (an arrow) at its own place in the weapon's space.
	/// </summary>
	static void WriteObj( string file, CharacterGeometry geometry, BoneTransform[] model, WeaponGeometry weapon, BoneTransform onHand, int handBone,
		Func<int, int, Vector3> vertex = null, (WeaponGeometry Geometry, BoneTransform Place)? extra = null, string note = null )
	{
		var (skin, _) = CharacterPose.Skin( geometry, model );
		var sb = new System.Text.StringBuilder();
		if ( note != null ) sb.Append( $"# {note}\n" );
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
		for ( int b = 0; b < weapon.Geometry.Batches.Count; b++ )
		{
			var batch = weapon.Geometry.Batches[b];
			var points = vertex == null ? batch.Positions : Enumerable.Range( 0, batch.Positions.Count ).Select( v => vertex( b, v ) ).ToList();
			Add( points, batch.Indices, held.Apply, "weapon" );
		}
		if ( extra is { } more )
		{
			var place = held.Then( more.Place );
			foreach ( var batch in more.Geometry.Geometry.Batches ) Add( batch.Positions, batch.Indices, place.Apply, "weapon_arrow" );
		}
		File.WriteAllText( file, sb.ToString() );
	}

	/// <summary>OBJs of the arms and the weapon at a few frames, in view space.</summary>
	static void Export( string outDir, string stem, CharacterGeometry geometry, List<SurviveFpBaked> baked, Dictionary<string, BoneTransform[][]> models,
		WeaponGeometry weapon, BoneTransform onHand, int handBone, string frameList, BowView bow = null, Func<string, int, Vector3> nockAt = null, Func<string, int, bool> arrowOn = null, Func<Vector3, Quaternion> arrowTurn = null )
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
			string file = Path.Combine( outDir, $"{stem}_{name}_{f:000}.obj" );
			var bakedClip = baked.First( b => b.Clip.Name == name );
			string note = $"wrists {bakedClip.RightBend[f]:0}/{bakedClip.LeftBend[f]:0}";
			if ( bow == null || nockAt == null ) { WriteObj( file, geometry, frames[f], weapon, onHand, handBone, note: note ); continue; }
			// A bow: its view model with the string drawn to the nock, and the arrow on the nock while drawing and at full draw
			var nock = nockAt( name, f );
			bool arrow = bow.Arrow != null && ( arrowOn?.Invoke( name, f ) ?? ( name == SurviveArms.Names.BowDraw || name == SurviveArms.Names.BowHold ) );
			WriteObj( file, geometry, frames[f], bow.Bow, onHand, handBone, ( b, v ) => bow.Vertex( b, v, nock ), arrow ? (bow.Arrow, new BoneTransform( nock, arrowTurn?.Invoke( nock ) ?? Quaternion.Identity )) : null, note );
		}
	}

	/// <summary>
	/// A bow as <c>SurviveBow</c> draws it in first person: its view model (<see cref="GunRig"/>: each vertex on one bone),
	/// the string's nock bone (<see cref="SurviveArms.StringBone"/>, and every vertex on it or under it) moved to the nock
	/// (SetBoneTransform, its turn kept), and the arrow (the shell's model) with its origin on the nock, unturned in the
	/// bow's space, shown while drawing and at full draw.
	/// </summary>
	sealed class BowView
	{
		public WeaponGeometry Bow, Arrow;

		/// <summary>Per batch of <see cref="Bow"/>, whether each vertex moves with the string's nock bone.</summary>
		public bool[][] OnString;

		/// <summary>The nock bone at rest (the bow's space); whether the model has it.</summary>
		public Vector3 Bone;
		public bool HasString;

		public static BowView Of( WeaponGeometry bow, WeaponGeometry arrow )
		{
			var rig = GunRig.Build( bow );
			int bone = rig.Bones.FindIndex( b => b.Name.EndsWith( SurviveArms.StringBone, StringComparison.OrdinalIgnoreCase ) );
			var under = new bool[rig.Bones.Count];
			for ( int b = 0; b < rig.Bones.Count; b++ ) under[b] = bone >= 0 && ( b == bone || rig.Bones[b].Parent >= 0 && rig.Bones[b].Parent < b && under[rig.Bones[b].Parent] );
			return new BowView
			{
				Bow = bow, Arrow = arrow, HasString = bone >= 0, Bone = bone >= 0 ? rig.Bones[bone].Position : Vector3.Zero,
				OnString = rig.VertexBones.Select( v => v.Select( b => b >= 0 && b < under.Length && under[b] ).ToArray() ).ToArray(),
			};
		}

		/// <summary>A vertex of the bow (its space) with the nock drawn to <paramref name="nock"/>.</summary>
		public Vector3 Vertex( int batch, int v, Vector3 nock ) => OnString[batch][v] ? Bow.Geometry.Batches[batch].Positions[v] + nock - Bone : Bow.Geometry.Batches[batch].Positions[v];

		/// <summary>The string's vertices (the bow's space) with the nock at <paramref name="nock"/>.</summary>
		public IEnumerable<Vector3> String( Vector3 nock )
		{
			for ( int b = 0; b < OnString.Length; b++ )
				for ( int v = 0; v < OnString[b].Length; v++ )
					if ( OnString[b][v] ) yield return Vertex( b, v, nock );
		}
	}
}
