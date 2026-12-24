using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Weapons (stage 5). Enabled with WEAPONS=1 or one of the options:
///   WEAPONS=1             read the weapon tables (WeaponTables), build the spawnable list (WeaponCatalog) and every
///                         weapon in it (WeaponAssembly): counts per group, failures, parts not found, muzzles found
///   WEAPONS_FIND=text     list package inner paths containing text (any type), with their package, and stop
///   WEAPONS_LIST=text     one line per catalogue weapon whose id, title or source contains text ("/" lists all), with its name and icon
///   WEAPONS_ICONS=1       decode every weapon's menu icon; list the weapons without a name or icon
///   WEAPONS_SHOW=text     the first catalogue weapon matching text: every part, where it is hung, its connection points
///                         and the resulting attachments
///   WEAPONS_GUNS=text     the gunBasic rows whose id contains text ("/" for all), each part with its .parts file
///   WEAPONS_RENDER=a,b    write each catalogue weapon whose id or source contains one of the texts as OBJ + PNG into
///   WEAPONS_OUT=dir       WEAPONS_OUT (as PROPS_RENDER: for viewing outside the project, never into it);
///   WEAPONS_PAINT=n       with the n-th paint (material group) applied
///   WEAPONS_PAINTS=n      offer n paints (default 12, as the mount)
///   WEAPONS_HIDDEN=1      census of the mesh groups parts hide by default, with guessed names
///   WEAPONS_STATS=text    the raw stat rows of the gunBasic weapons whose id contains text (receiver, its pools, barrel,
///                         magazine, bullet, damage) and the GunStats made of them; WEAPONS=1 adds a census of every gun's
///                         stats
///   WEAPONS_EQUIP=1       the equip menu's facts each weapon prefab gets (MgsvEquipInfo: slot, grade, damage tag,
///                         suppressor, name and description ids and whether the game has their text); =text also lists those matching
///   WEAPONS_PHYSICS=1     every weapon's collision (pieces, hull points, mass); without it only those with no hull
/// Returns the number of weapons that failed to build.
/// </summary>
public static class WeaponProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	/// <summary>
	/// WEAPONS_ARMS=family|1: first-person arms (PlayerArms) per gun family: its archive, the shot and reload picked and
	/// their lengths, how many triangles of Snake are arm, and where the gun sits from the eyes once placed (the barrel
	/// must point along +X). Families no gun uses are skipped; failures count.
	/// </summary>
	static int Arms( string game, WeaponCatalog catalog, WeaponTables tables, PackageIndex packages, FormVariationLibrary variations, Func<string, byte[]> read, string only )
	{
		var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() );
		var geometry = builder.Build( PlayerArms.Recipe() );
		int before = geometry.TriangleCount, kept = PlayerArms.KeepArms( geometry );
		var twins = PlayerArms.Twins( geometry );
		Console.WriteLine( $"{game}: weapons: arms: Snake {before} triangles, {kept} kept as arms in {geometry.Batches.Count} meshes; {geometry.Bones.Count} bones; "
			+ $"{twins.Count} bionic finger bones follow the left hand's; problems: {string.Join( "; ", geometry.Problems.Take( 4 ) )}" );
		int failures = kept < 500 ? 1 : 0;
		var families = catalog.Recipes.GroupBy( r => PlayerArms.Family( r ) ?? "-" ).OrderBy( g => g.Key ).ToList();
		foreach ( var family in families )
		{
			if ( only != "1" && family.Key != only ) continue;
			bool cocking = family.Any( r => r.WeaponId != null && GunStats.For( tables, r.WeaponId ) is { Trigger: GunTrigger.Cocking } );
			var problems = new List<string>();
			PlayerArmClips clips = null;
			try { clips = family.Key == "-" ? null : PlayerArms.Clips( family.Key, cocking, read, geometry, problems ); }
			catch ( Exception e ) { problems.Add( e.GetType().Name + ": " + e.Message ); failures++; }
			string line = $"{game}: weapons: arms {family.Key} ({family.Count()} guns{( cocking ? ", cocking" : "" )}): ";
			if ( clips == null ) { Console.WriteLine( line + "no clips " + string.Join( "; ", problems ) ); continue; }
			// The sounds the clips post (Snake's reload sounds), with their Wwise events
			if ( PlayerArms.Pick( family.Key, cocking, read ) is { } soundPicks )
			{
				var fireSounds = PlayerArms.Sounds( soundPicks, new[] { soundPicks.Fire } );
				var reloadSounds = PlayerArms.Sounds( soundPicks, soundPicks.Reload );
				var emptySounds = PlayerArms.Sounds( soundPicks, soundPicks.ReloadEmpty );
				Console.WriteLine( $"{game}: weapons: arms {family.Key}: sounds fire {fireSounds.Length}, reload {reloadSounds.Length}, empty reload {emptySounds.Length}: {string.Join( ",", fireSounds.Concat( reloadSounds ).Concat( emptySounds ).Select( x => x.Event ).Distinct() )}" );
			}
			if ( Env( "WEAPONS_ARMS_GRIP" ) == "1" )
			{
				// Where the fist is in gun space (barrel +X, top +Z, left +Y; the grip at the origin), and where the clip's ASR root is
				var model0 = new CharacterPose( geometry, clips.Fire, CharacterPose.RootMotion.Keep ).Model( 0 );
				var (skin0, _) = CharacterPose.Skin( geometry, model0 );
				int rh = geometry.FindBone( PlayerArms.RightHand );
				var gunAt = model0[rh].Then( PlayerArms.GunInHand );
				var toGun = PlayerArms.Inverse( gunAt );
				var handBones = new HashSet<int> { rh };
				for ( int b = 0; b < geometry.Bones.Count; b++ ) if ( geometry.Bones[b].Parent >= 0 && handBones.Contains( geometry.Bones[b].Parent ) ) handBones.Add( b );
				var pts = new List<System.Numerics.Vector3>();
				for ( int bi = 0; bi < geometry.Batches.Count; bi++ )
				{
					var batch = geometry.Batches[bi];
					for ( int v = 0; v < skin0[bi].Count; v++ )
					{
						float w = 0;
						for ( int k = 0; k < 4; k++ ) if ( handBones.Contains( batch.Bones[v * 4 + k] ) ) w += batch.Weights[v * 4 + k];
						if ( w >= 0.5f ) pts.Add( toGun.Apply( skin0[bi][v] ) );
					}
				}
				var handTurn = model0[rh];
				foreach ( var (label, axis) in new[] { ("+X", System.Numerics.Vector3.UnitX), ("-Y", -System.Numerics.Vector3.UnitY), ("+Z", System.Numerics.Vector3.UnitZ) } )
				{
					var d = handTurn.ApplyDirection( axis );
					Console.WriteLine( $"    grip {family.Key}: hand {label} in the model: ({d.X:0.00}, {d.Y:0.00}, {d.Z:0.00})" );
				}
				if ( pts.Count > 0 )
				{
					var c = pts.Aggregate( System.Numerics.Vector3.Zero, ( a, b ) => a + b ) / pts.Count;
					var mn = pts.Aggregate( ( a, b ) => System.Numerics.Vector3.Min( a, b ) );
					var mx = pts.Aggregate( ( a, b ) => System.Numerics.Vector3.Max( a, b ) );
					Console.WriteLine( $"    grip {family.Key}: right fist in gun space centre ({c.X:0.00}, {c.Y:0.00}, {c.Z:0.00}) from ({mn.X:0.0}, {mn.Y:0.0}, {mn.Z:0.0}) to ({mx.X:0.0}, {mx.Y:0.0}, {mx.Z:0.0}), {pts.Count} points" );
				}
				for ( int b = 0; b < geometry.Bones.Count; b++ )
					if ( geometry.Bones[b].Name.Contains( "ASR" ) || geometry.Bones[b].Name.Contains( "WP" ) )
					{
						var at = toGun.Then( model0[b] );
						Console.WriteLine( $"    grip {family.Key}: {geometry.Bones[b].Name} in gun space at ({at.Position.X:0.00}, {at.Position.Y:0.00}, {at.Position.Z:0.00}), "
							+ $"its X along ({at.ApplyDirection( System.Numerics.Vector3.UnitX ).X:0.00}, {at.ApplyDirection( System.Numerics.Vector3.UnitX ).Y:0.00}, {at.ApplyDirection( System.Numerics.Vector3.UnitX ).Z:0.00}); "
							+ $"tracked {clips.Fire.Tracks.ContainsKey( geometry.Bones[b].NameHash )}" );
					}
			}
			foreach ( var clip in clips.All )
			{
				var place = PlayerArms.ViewPlace( geometry, clip, PlayerArms.GunInHand, out var gun );
				var barrel = gun.ApplyDirection( System.Numerics.Vector3.UnitX );
				if ( barrel.X < 0.999f ) failures++;
				line += $"{clip.Name} {clip.Source.Substring( clip.Source.IndexOf( '#' ) + 1 )} {clip.FrameCount} frames, gun at {gun.Position.X:0.0} {gun.Position.Y:0.0} {gun.Position.Z:0.0} in, barrel {barrel.X:0.000}; ";
			}
			Console.WriteLine( line + string.Join( "; ", problems ) );
			// WEAPONS_ARMS_OUT=dir: the arms at a clip's frame (WEAPONS_ARMS_FRAME=clip:frame, default the shot's first) and
			// the family's first gun in the hand, as one untextured OBJ in view space (eyes at the origin, looking down +X)
			if ( Env( "WEAPONS_ARMS_OUT" ) is { } outDir && only != "1" )
			{
				var at = ( Env( "WEAPONS_ARMS_FRAME" ) ?? "fire:0" ).Split( ':' );
				var clip = at[0] == "reload" && clips.Reload != null ? clips.Reload : at[0] == "empty" && clips.ReloadEmpty != null ? clips.ReloadEmpty : clips.Fire;
				int frame = at.Length > 1 && int.TryParse( at[1], out int f ) ? f : 0;
				// WEAPONS_ARMS_NUDGE=forward,left,up: try another GripNudge (inches)
				var nudge = PlayerArms.GripNudge;
				if ( Env( "WEAPONS_ARMS_NUDGE" ) is { } nudged && nudged.Split( ',' ) is { Length: 3 } n3 )
					nudge = new System.Numerics.Vector3( float.Parse( n3[0], System.Globalization.CultureInfo.InvariantCulture ), float.Parse( n3[1], System.Globalization.CultureInfo.InvariantCulture ), float.Parse( n3[2], System.Globalization.CultureInfo.InvariantCulture ) );
				var centred = PlayerArms.GripInHand( geometry, clips.Fire, out float sideways );
				var grip = PlayerArms.GripInHand( geometry, clips.Fire, nudge, out _ );
				Console.WriteLine( $"{game}: weapons: arms {family.Key}: grip {sideways:0.00} in left of the hand's line, nudged {nudge}" );
				PlayerArms.ViewPlace( geometry, clips.Fire, centred, out var resting );
				// WEAPONS_ARMS_REST=forward,left,up: try another resting place (inches from the eyes)
				var restAt = PlayerArms.RestingGripFor( family.Key );
				if ( Env( "WEAPONS_ARMS_REST" ) is { } rest && rest.Split( ',' ) is { Length: 3 } r3 )
					restAt = new System.Numerics.Vector3( float.Parse( r3[0], System.Globalization.CultureInfo.InvariantCulture ), float.Parse( r3[1], System.Globalization.CultureInfo.InvariantCulture ), float.Parse( r3[2], System.Globalization.CultureInfo.InvariantCulture ) );
				var place = PlayerArms.ViewShift( resting, restAt ).Then( PlayerArms.ClipPlace( geometry, family.Key, clip, clips.Fire, centred ) );
				var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
				var locals = new BoneTransform[geometry.Bones.Count];
				PlayerArms.Frame( pose, frame, place, PlayerArms.Twins( geometry ), locals );
				var model = CharacterPose.ToModel( geometry, locals );
				var (skin, _) = CharacterPose.Skin( geometry, model );
				var sb = new System.Text.StringBuilder();
				int based = 1;
				void Add( IList<System.Numerics.Vector3> points, IList<int> indices, Func<System.Numerics.Vector3, System.Numerics.Vector3> move )
				{
					foreach ( var v in points ) { var w = move( v ); sb.Append( $"v {w.X:0.###} {w.Y:0.###} {w.Z:0.###}\n" ); }
					for ( int t = 0; t + 2 < indices.Count; t += 3 ) sb.Append( $"f {indices[t] + based} {indices[t + 1] + based} {indices[t + 2] + based}\n" );
					based += points.Count;
				}
				var hand = model[geometry.FindBone( PlayerArms.RightHand )].Then( grip );
				// WEAPONS_ARMS_GUNSPACE=1: everything in the gun's own space instead (grip at the origin, barrel +X), for close-ups of the grip
				var view = Env( "WEAPONS_ARMS_GUNSPACE" ) == "1" ? PlayerArms.Inverse( hand ) : BoneTransform.Identity;
				for ( int b = 0; b < geometry.Batches.Count; b++ ) Add( skin[b], geometry.Batches[b].Mesh.Indices, view.Apply );
				// The gun posed by its own clip at the same frame (its parts, the magazine in the left hand); WEAPONS_ARMS_GUN=<id> picks the gun
				var gunRecipe = Env( "WEAPONS_ARMS_GUN" ) is { } gunId ? catalog.Recipes.First( r => r.Id == gunId ) : family.FirstOrDefault( r => r.WeaponId != null ) ?? family.First();
				var weapon = WeaponAssembly.Build( gunRecipe, packages, FmdlNames.CreateDefault(), variations, null, null, withBones: true );
				var rig = GunRig.Build( weapon );
				var row = GunMotionTable.Read( read ).For( gunRecipe.Source, tables.Gun( gunRecipe.WeaponId )?.Receiver );
				var reloadHand = clips.Reload != null && PlayerArms.HandsMagazineOut( family.Key ) ? PlayerArms.HandInGun( geometry, clips.Reload, grip ) : null;
				var fireShift = Env( "WEAPONS_ARMS_NOSHIFT" ) == "1" || !cocking ? null : PlayerArms.GunShift( geometry, clips.Fire, grip, out _ );
				BoneTransform[] reloadShift = null;
				var emptyHand = clips.ReloadEmpty != null && PlayerArms.HandsMagazineOut( family.Key ) ? PlayerArms.HandInGun( geometry, clips.ReloadEmpty, grip ) : null;
				var emptyShift = Env( "WEAPONS_ARMS_NOSHIFT" ) == "1" || !cocking || clips.ReloadEmpty == null ? null : PlayerArms.GunShift( geometry, clips.ReloadEmpty, grip, out _ );
				var baked = GunMotion.Clips( rig, row, PlayerArms.Pick( family.Key, cocking, read ), read, out var matched, reloadHand: reloadHand, fireShift: fireShift, reloadShift: reloadShift, emptyHand: emptyHand, emptyShift: emptyShift, spentRound: PlayerArms.SpendsRound( family.Key ) );
				var gunFrames = baked[clip == clips.Reload && baked.ContainsKey( "reload" ) ? "reload" : clip == clips.ReloadEmpty && baked.ContainsKey( GunMotion.ReloadEmpty ) ? GunMotion.ReloadEmpty : "fire"];
				var posed = PosedGun( weapon, rig, gunFrames[Math.Clamp( frame, 0, gunFrames.Length - 1 )] );
				// The gun moved off the hand as MgsvGun moves it in play (the clips no longer carry it in their root)
				var gunMove = clip == clips.Fire ? fireShift : clip == clips.ReloadEmpty ? emptyShift : null;
				var gunTo = view.Then( hand );
				if ( gunMove != null && gunMove.Length > 0 ) gunTo = gunTo.Then( gunMove[Math.Clamp( frame, 0, gunMove.Length - 1 )] );
				for ( int b = 0; b < weapon.Geometry.Batches.Count; b++ ) Add( posed[b], weapon.Geometry.Batches[b].Indices, gunTo.Apply );
				Console.WriteLine( $"{game}: weapons: arms {family.Key}: gun {gunRecipe.Id}: {matched}; magazine bones {rig.Magazines.Count}" );
				// WEAPONS_ARMS_SHIFT=1: how much the left hand holds the gun, each clip (one digit a frame, 0-9)
				if ( Env( "WEAPONS_ARMS_SHIFT" ) == "1" )
					foreach ( var shifted in new[] { clips.Fire, clips.Reload, clips.ReloadEmpty } )
					{
						if ( shifted == null ) continue;
						var moves = PlayerArms.GunShift( geometry, shifted, grip, out var held );
						Console.WriteLine( $"{game}: weapons: arms {family.Key}: left hand holds the gun in {shifted.Name}: " + ( moves == null ? "never" : string.Concat( held.Select( x => (char)( '0' + (int)MathF.Round( x * 9 ) ) ) ) ) );
					}
				// WEAPONS_ARMS_MAGAZINE=1: how far the magazine would be from home, held from the first magazine event on
				if ( Env( "WEAPONS_ARMS_MAGAZINE" ) == "1" && reloadHand != null && PlayArmPicksFirst( family.Key, cocking, read ) is { } window )
				{
					var inv = PlayerArms.Inverse( reloadHand[window.Out] );
					var sbm = new System.Text.StringBuilder();
					for ( int k = window.Out; k < reloadHand.Length; k += 3 )
					{
						var m = reloadHand[k].Then( inv );
						float d = ( m.Apply( rig.MagazineCentre ) - rig.MagazineCentre ).Length();
						float ang = 2f * MathF.Acos( Math.Min( 1f, Math.Abs( m.Rotation.W ) ) ) * 180f / MathF.PI;
						sbm.Append( $"{k}:{d:0.0}/{ang:0} " );
					}
					Console.WriteLine( $"{game}: weapons: arms {family.Key}: magazine out at {window.Out} (event again at {window.In}); from home (in/deg): {sbm}" );
				}
				Directory.CreateDirectory( outDir );
				File.WriteAllText( Path.Combine( outDir, $"arms_{family.Key}.obj" ), sb.ToString() );
				Console.WriteLine( $"{game}: weapons: arms {family.Key}: wrote {Path.Combine( outDir, $"arms_{family.Key}.obj" )} ({clip.Name} frame {frame}, gun {family.First().Id})" );
			}
		}
		Console.WriteLine( $"{game}: weapons: arms {( failures == 0 ? "OK" : failures + " FAILURES" )}" );
		return failures;
	}

	static (int Out, int In)? PlayArmPicksFirst( string family, bool cocking, Func<string, byte[]> read )
	{
		var picks = PlayerArms.Pick( family, cocking, read );
		return picks == null || picks.Reload.Count == 0 ? null : picks.MagazineFrames( picks.Reload[0] );
	}

	/// <summary>A weapon built with bones, each batch's vertices moved by the rig's bones at <paramref name="locals"/> (places on their parents).</summary>
	static List<System.Numerics.Vector3>[] PosedGun( WeaponGeometry weapon, GunRig rig, BoneTransform[] locals )
	{
		var model = new BoneTransform[rig.Bones.Count];
		for ( int b = 0; b < model.Length; b++ ) model[b] = rig.Bones[b].Parent >= 0 ? model[rig.Bones[b].Parent].Then( locals[b] ) : locals[b];
		var result = new List<System.Numerics.Vector3>[weapon.Geometry.Batches.Count];
		for ( int batch = 0; batch < result.Length; batch++ )
		{
			var g = weapon.Geometry.Batches[batch];
			var bones = rig.VertexBones[batch];
			result[batch] = new List<System.Numerics.Vector3>( g.Positions.Count );
			for ( int v = 0; v < g.Positions.Count; v++ )
			{
				var bone = rig.Bones[bones[v]];
				var rest = System.Numerics.Vector3.Transform( g.Positions[v] - bone.Position, System.Numerics.Quaternion.Inverse( bone.Rotation ) );
				result[batch].Add( model[bones[v]].Apply( rest ) );
			}
		}
		return result;
	}

	/// <summary>
	/// WEAPONS_GUNBONES=family (or a recipe id): each part's bones of the family's first gun (name, StrCode32, parent, where,
	/// vertices led by it), and every clip of the family's gun archives: frames, and per unit the bone and its curves' range.
	/// </summary>
	/// <summary>
	/// WEAPONS_ARMSCLIPS=family: every clip in Snake's archive for the family, its length, and the name it has where a
	/// guess (any family's prefix with the known endings, WEAPONS_ARMSCLIPS_NAMES=a,b more) hashes to it.
	/// </summary>
	static int ArmsClips( string game, PackageIndex packages, FormVariationLibrary variations, Func<string, byte[]> read, string family )
	{
		string path = PlayerArms.ArchiveFor( family, p => read( p ) != null );
		if ( path == null ) { Console.WriteLine( $"{game}: weapons: arms clips {family}: no archive" ); return 1; }
		var archive = MtarFile.Read( read( path ) );
		var families = new List<string>();
		foreach ( var kind in new[] { "am", "ar", "gl", "hg", "mg", "ms", "pt", "sd", "sg", "sm", "sr", "ss", "tr" } )
			for ( int n = 0; n < 21; n++ ) families.Add( $"{kind}{n:00}" );
		var bodies = new[] { "", "_1", "_2", "_aw0", "_aw1", "_aw2", "_main0", "_main1" };
		var endings = new List<string> { "_s_fre", "_s_fre1", "_s_fre2", "_s_fre3", "_s_fre_rld", "_s_fre_emp_rld", "_s_fre_rld_mag", "_s_fre_rld_st", "_s_fre_rld_lp",
			"_s_fre_rld_ed", "_s_fre_rld_1", "_s_fre_rld_2", "_s_fre_rld_3", "_s_fre_rld_4", "_s_fre_rld_5", "_s_fre_rld_6", "_s_fre_rld_cyl", "_s_fre_rld_emp",
			"_s_fre_rld_st1", "_s_fre_rld_lp1", "_s_fre_rld_ed1", "_s_fre_rld_spd", "_s_fre_rld_one", "_s_fre_rld_all", "_s_fre_emp_rld_st", "_s_fre_emp_rld_lp",
			"_s_fre_emp_rld_ed", "_s_fre_rld_lp2", "_s_fre_rld_lp3", "_s_fre_rld_lp4", "_s_fre_rld_lp5", "_s_fre_rld_lp6", "_s_fre_rld_s", "_s_fre_rld_e",
			"_s_fre_rld_l", "_s_fre_cock", "_s_fre_ckg", "_s_rld", "_s_idl", "_s_rdy", "_s_hld", "_s_aim", "_s_fre_trn", "_s_fre_rot", "_s_fre_spn" };
		endings.AddRange( ( Env( "WEAPONS_ARMSCLIPS_NAMES" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) );
		var known = new Dictionary<ulong, string>();
		foreach ( var f in families )
			foreach ( var body in bodies )
				foreach ( var ending in endings )
				{
					string name = "snap" + f + body + ending;
					known.TryAdd( MtarFile.ClipKey( MtarFile.HashClipPath( PlayerArms.ClipPath( name ), false ), false ), name );
				}
		Console.WriteLine( $"{game}: weapons: arms clips {family}: {path}, {archive.Entries.Count} clips" );
		for ( int i = 0; i < archive.Entries.Count; i++ )
		{
			var key = MtarFile.ClipKey( archive.Entries[i].PathHash, false );
			int frames;
			try { frames = archive.ReadClip( i ).FrameCount; } catch ( Exception ) { frames = -1; }
			Console.WriteLine( $"    [{i}] {archive.Entries[i].PathHash:x16} {frames} frames {( known.TryGetValue( key, out var name ) ? name : "?" )}" );
			try
			{
				foreach ( var unit in MotionEvents.Read( archive.Data, archive.Entries[i].EventsOffset ) )
					Console.WriteLine( $"        {unit.Category:x8}/{unit.Name:x8} at {string.Join( ",", unit.Sections.Select( x => x.Start ) )} ints {string.Join( ",", unit.Ints.Select( x => x.ToString( "x" ) ) )}" );
			}
			catch ( Exception e ) { Console.WriteLine( $"        events: {e.Message}" ); }
		}
		// WEAPONS_ARMSCLIPS_JOIN=1: how far apart the hands are from one clip's last frame to each clip's first (inches), to put pieces in order
		if ( Env( "WEAPONS_ARMSCLIPS_JOIN" ) == "1" )
		{
			var geometry = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault() ).Build( PlayerArms.Recipe() );
			var rig = FoxRig.Read( read( PlayerArms.Rig ) );
			int left = geometry.FindBone( PlayerArms.LeftHand ), right = geometry.FindBone( PlayerArms.RightHand );
			var ends = new List<(System.Numerics.Vector3 L, System.Numerics.Vector3 R)>[archive.Entries.Count];
			var first = new (System.Numerics.Vector3 L, System.Numerics.Vector3 R)[archive.Entries.Count];
			var last = new (System.Numerics.Vector3 L, System.Numerics.Vector3 R)[archive.Entries.Count];
			var ok = new bool[archive.Entries.Count];
			for ( int i = 0; i < archive.Entries.Count; i++ )
			{
				var clip = MotionDecoder.Decode( archive.ReadClip( i ), rig, geometry, path + "#" + i );
				if ( clip == null ) continue;
				var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
				var m0 = pose.Model( 0 );
				var m1 = pose.Model( pose.FrameCount - 1 );
				first[i] = (m0[left].Position - m0[right].Position, m0[right].Position);
				last[i] = (m1[left].Position - m1[right].Position, m1[right].Position);
				ok[i] = true;
			}
			Console.WriteLine( "    join: row = from the end of, column = to the start of: left hand from the right | right hand" );
			for ( int i = 0; i < ok.Length; i++ )
			{
				if ( !ok[i] ) continue;
				var line = $"    [{i}]";
				for ( int j = 0; j < ok.Length; j++ )
					line += ok[j] ? $" {System.Numerics.Vector3.Distance( last[i].L, first[j].L ),5:0.0}|{System.Numerics.Vector3.Distance( last[i].R, first[j].R ),-5:0.0}" : "   -  ";
				Console.WriteLine( line );
			}
		}
		return 0;
	}

	/// <summary>WEAPONS_BELT=1|text: every weapon with both ammo-belt points (bandolier_body, bandolier_ammo): where they are and which way they face.</summary>
	static int Belts( string game, WeaponCatalog catalog, PackageIndex packages, string only )
	{
		string Axes( System.Numerics.Quaternion q )
		{
			var f = System.Numerics.Vector3.Transform( System.Numerics.Vector3.UnitX, q );
			var l = System.Numerics.Vector3.Transform( System.Numerics.Vector3.UnitY, q );
			var u = System.Numerics.Vector3.Transform( System.Numerics.Vector3.UnitZ, q );
			return $"x→({f.X:0.00},{f.Y:0.00},{f.Z:0.00}) y→({l.X:0.00},{l.Y:0.00},{l.Z:0.00}) z→({u.X:0.00},{u.Y:0.00},{u.Z:0.00})";
		}
		int with = 0, without = 0;
		foreach ( var recipe in catalog.Recipes )
		{
			if ( only != "1" && !recipe.Id.Contains( only, StringComparison.OrdinalIgnoreCase ) ) continue;
			var weapon = WeaponAssembly.Build( recipe, packages, FmdlNames.CreateDefault(), null, null, null );
			bool body = weapon.Points.TryGetValue( "bandolier_body", out var b ), ammo = weapon.Points.TryGetValue( "bandolier_ammo", out var a );
			if ( !body && !ammo ) { without++; continue; }
			with++;
			Console.WriteLine( $"{game}: weapons: belt {recipe.Id}: body {( body ? $"{b.Position} {Axes( b.Rotation )} ({b.Slot})" : "-" )}; ammo {( ammo ? $"{a.Position} {Axes( a.Rotation )} ({a.Slot})" : "-" )}" );
		}
		Console.WriteLine( $"{game}: weapons: belt points on {with} weapons, none on {without}" );
		return 0;
	}

	static int GunBones( string game, WeaponCatalog catalog, PackageIndex packages, FormVariationLibrary variations, Func<string, byte[]> read, string only )
	{
		var recipe = catalog.Recipes.FirstOrDefault( r => r.Id == only ) ?? catalog.Recipes.FirstOrDefault( r => PlayerArms.Family( r ) == only );
		if ( recipe == null ) { Console.WriteLine( $"{game}: weapons: gun bones: no gun {only}" ); return 1; }
		string family = PlayerArms.Family( recipe );
		var weapon = WeaponAssembly.Build( recipe, packages, FmdlNames.CreateDefault(), variations, null, null );
		Console.WriteLine( $"{game}: weapons: gun bones {recipe.Id} ({family}): {weapon.Pieces.Count} parts" );
		var byCode = new Dictionary<uint, string>();
		foreach ( var piece in weapon.Pieces )
		{
			var model = piece.File;
			var led = new int[model.Bones.Count];
			foreach ( var mesh in model.Meshes )
			{
				if ( mesh.BoneIndices == null || mesh.BoneWeights == null ) { if ( model.Bones.Count > 0 ) led[0] += mesh.VertexCount; continue; }
				for ( int v = 0; v < mesh.VertexCount; v++ )
				{
					int best = 0;
					for ( int k = 1; k < 4; k++ ) if ( mesh.BoneWeights[v * 4 + k] > mesh.BoneWeights[v * 4 + best] ) best = k;
					int bone = mesh.BoneIndices[v * 4 + best];
					if ( bone < led.Length ) led[bone]++;
				}
			}
			Console.WriteLine( $"  {piece} at {piece.Position} turn {piece.Rotation}: {Path.GetFileName( piece.Model )}, {model.Bones.Count} bones, {model.Meshes.Count} meshes" );
			foreach ( var mesh in model.Meshes )
			{
				if ( mesh.Positions == null ) continue;
				var lo = new System.Numerics.Vector3( float.MaxValue ); var hi = new System.Numerics.Vector3( float.MinValue );
				foreach ( var v in mesh.Positions ) { var e = FmdlCoordinates.Position( v ); lo = System.Numerics.Vector3.Min( lo, e ); hi = System.Numerics.Vector3.Max( hi, e ); }
				Console.WriteLine( $"    mesh {mesh.Index} group {mesh.MeshGroup} {mesh.VertexCount} vertices, {lo} .. {hi}" );
			}
			if ( Env( "WEAPONS_GUNBONES_NAMEFILE" ) is { } groupNames && File.Exists( groupNames ) )
				foreach ( var name in File.ReadLines( groupNames ) )
					foreach ( var group in model.MeshGroups )
						if ( ( FmdlNames.Hash( name ) & 0xFFFFFFFFFFFFUL ) == ( group.NameHash & 0xFFFFFFFFFFFFUL ) ) Console.WriteLine( $"    group {group.NameHash:x} is {name}" );
			for ( int g = 0; g < model.MeshGroups.Count; g++ )
				Console.WriteLine( $"    group {g} {model.MeshGroups[g].Name ?? model.MeshGroups[g].NameHash.ToString( "x" )} parent {model.MeshGroups[g].Parent} meshes [{string.Join( ",", model.MeshGroups[g].Meshes )}] {( model.MeshGroups[g].Invisible ? "hidden" : "" )}" );
			for ( int b = 0; b < model.Bones.Count; b++ )
			{
				var bone = model.Bones[b];
				byCode[(uint)bone.NameHash] = bone.Name;
				Console.WriteLine( $"    bone {b} {bone.Name} {(uint)bone.NameHash:x8} parent {bone.Parent} at ({bone.WorldPosition.X:0.000}, {bone.WorldPosition.Y:0.000}, {bone.WorldPosition.Z:0.000}) leads {led[b]} vertices" );
			}
		}
		foreach ( var path in new[] { $"/Assets/tpp/motion/mtar/equip/chimera/receiver/{family}_default.mtar", $"/Assets/tpp/motion/mtar/equip/chimera/assemble/{family}_asm.mtar" } )
		{
			byte[] data;
			try { data = read( path ); } catch { data = null; }
			if ( data == null ) { Console.WriteLine( $"  {path}: none" ); continue; }
			var mtar = MtarFile.Read( data );
			for ( int c = 0; c < mtar.Entries.Count; c++ )
			{
				var clip = mtar.ReadClip( c );
				Console.WriteLine( $"  {Path.GetFileName( path )}#{c} {clip.PathHash:x16}: {clip.FrameCount} frames" );
				foreach ( var unit in clip.Units )
				{
					string name = byCode.TryGetValue( unit.NameHash, out var n ) ? n : "?";
					var parts = new List<string>();
					foreach ( var curve in unit.Curves )
					{
						if ( curve == null ) { parts.Add( "-" ); continue; }
						if ( curve.IsRotation )
						{
							float most = 0; var at = System.Numerics.Quaternion.Identity;
							for ( int k = 0; k < curve.KeyCount; k++ ) { var q = curve.RotationKey( k ); float a = 2 * MathF.Acos( Math.Min( 1f, Math.Abs( q.W ) ) ) * 180 / MathF.PI; if ( a > most ) { most = a; at = q; } }
							parts.Add( $"rot {curve.KeyCount} keys, most {most:0.0} deg at ({at.X:0.00},{at.Y:0.00},{at.Z:0.00},{at.W:0.00})" );
						}
						else
						{
							var lo = new System.Numerics.Vector3( float.MaxValue ); var hi = new System.Numerics.Vector3( float.MinValue );
							for ( int k = 0; k < curve.KeyCount; k++ ) { var v = curve.VectorKey( k ); lo = System.Numerics.Vector3.Min( lo, v ); hi = System.Numerics.Vector3.Max( hi, v ); }
							parts.Add( $"vec {curve.KeyCount} keys, {lo} .. {hi}" );
						}
					}
					Console.WriteLine( $"    {unit.NameHash:x8} {name} {unit.Flags}: {string.Join( "; ", parts )}" );
				}
			}
		}
		return 0;
	}

	/// <summary>
	/// WEAPONS_GUNMOTION=family|recipe id|1: a gun's own motion in first person (GunMotion) for the family's first gun (1: each
	/// family's): its rig, its receiver's moves, and the gun clips matched to Snake's shot and reload. With
	/// WEAPONS_GUNMOTION_OUT=dir, OBJs of the gun posed at frames of WEAPONS_GUNMOTION_FRAMES (fire:n,reload:n,...).
	/// </summary>
	static int GunMotionOf( string game, WeaponCatalog catalog, WeaponTables tables, PackageIndex packages, FormVariationLibrary variations, Func<string, byte[]> read, string only )
	{
		var motions = GunMotionTable.Read( read );
		Console.WriteLine( $"{game}: weapons: gun motion: {motions.ByReceiver.Count} receivers, {motions.ArchiveByEquip.Count} equips with an archive; problems: {string.Join( "; ", motions.Problems )}" );
		var recipes = only == "1"
			? catalog.Recipes.Where( r => r.WeaponId != null ).GroupBy( r => PlayerArms.Family( r ) ?? "-" ).OrderBy( g => g.Key ).Select( g => g.First() ).ToList()
			: catalog.Recipes.Where( r => r.Id == only || ( r.WeaponId != null && PlayerArms.Family( r ) == only ) ).Take( 1 ).ToList();
		int failures = 0;
		foreach ( var recipe in recipes )
		{
			string family = PlayerArms.Family( recipe );
			bool cocking = GunStats.For( tables, recipe.WeaponId ) is { Trigger: GunTrigger.Cocking };
			var row = motions.For( recipe.Source, tables.Gun( recipe.WeaponId )?.Receiver );
			var weapon = WeaponAssembly.Build( recipe, packages, FmdlNames.CreateDefault(), variations, null, null, withBones: true );
			var rig = GunRig.Build( weapon );
			var clips = GunMotion.Archive( row.Archives, read );
			var picks = family == null ? null : PlayerArms.Pick( family, cocking, read );
			string line = $"{game}: weapons: gun motion {recipe.Id} ({family}, receiver {tables.Gun( recipe.WeaponId )?.Receiver}): {rig.Bones.Count} bones "
				+ $"({string.Join( ", ", rig.Bones.Where( b => b.Code != 0 ).Select( b => b.Name.Substring( b.Name.IndexOf( '_' ) + 1 ) ) )}); "
				+ $"archive {System.IO.Path.GetFileName( row.Archive ?? "-" )} ({clips.Count} clips: {string.Join( ",", clips.Select( c => c.FrameCount ) )}); "
				+ $"shot [{string.Join( "; ", row.Shot.Select( m => m.ToString() ) )}] last [{string.Join( "; ", row.LastShot.Select( m => m.ToString() ) )}] "
				+ $"ready [{string.Join( "; ", row.Ready.Select( m => m.ToString() ) )}] empty [{string.Join( "; ", row.Empty.Select( m => m.ToString() ) )}]";
			int driven = 0;
			foreach ( var m in row.Shot.Concat( row.Ready ) ) if ( rig.Named( m.Code ).Any() ) driven++;
			line += $"; {driven}/{row.Shot.Length + row.Ready.Length} moves find their bone";
			if ( picks != null )
			{
				int fire = picks.Frames( picks.Fire );
				line += $"; Snake's shot {fire} frames: {( GunMotion.Matching( clips, fire ) is { } c ? "gun clip " + c.PathHash.ToString( "x" ) : "no gun clip" )}";
				line += "; reload " + string.Join( " + ", picks.Reload.Select( n => { int k = picks.Frames( n ); return $"{k} frames: " + ( GunMotion.Matching( clips, k ) is { } m ? "gun clip" : "none" ); } ) );
			}
			GunMotion.Clips( rig, row, picks, read, out var matched, spentRound: PlayerArms.SpendsRound( family ) );
			line += $"; baked: {matched}";
			// WEAPONS_GUNMOTION_CLIPS=1: each gun clip's bones and how far each turns (degrees) or slides (inches), sampled every 6 frames
			if ( Env( "WEAPONS_GUNMOTION_CLIPS" ) == "1" )
				foreach ( var gc in clips )
				{
					Console.WriteLine( $"    clip {gc.PathHash:x16} {gc.FrameCount} frames, {gc.Units.Count} units" );
					foreach ( var unit in gc.Units )
						foreach ( var curve in unit.Curves )
						{
							if ( curve == null || curve.KeyCount == 0 ) continue;
							var samples = new List<string>();
							for ( int f = 0; f < gc.FrameCount; f += 6 )
							{
								if ( curve.IsRotation )
								{
									var q = curve.SampleRotation( f );
									samples.Add( $"{2 * MathF.Acos( Math.Clamp( MathF.Abs( q.W ), 0f, 1f ) ) * 180f / MathF.PI:0}" );
								}
								else samples.Add( $"{curve.SampleVector( f ).Length() * 39.37f:0.0}" );
							}
							Console.WriteLine( $"      {unit.NameHash:x8} {( curve.IsRotation ? "turn" : "slide" )}: {string.Join( " ", samples )}" );
						}
				}
			if ( rig.Bones.Count > 255 ) { line += " TOO MANY BONES"; failures++; }
			Console.WriteLine( line );
			if ( Env( "WEAPONS_GUNMOTION_OUT" ) is { } outDir && picks != null )
			{
				Directory.CreateDirectory( outDir );
				foreach ( var spec in ( Env( "WEAPONS_GUNMOTION_FRAMES" ) ?? "fire:0,fire:3,reload:0,reload:60" ).Split( ',' ) )
				{
					var kv = spec.Split( ':' );
					int at = int.Parse( kv[1] );
					var baked = GunMotion.Clips( rig, row, picks, read, out _, spentRound: PlayerArms.SpendsRound( family ) )[kv[0]];
					var locals = baked[Math.Clamp( at, 0, baked.Length - 1 )];
					var model = new BoneTransform[rig.Bones.Count];
					for ( int b = 0; b < model.Length; b++ ) model[b] = rig.Bones[b].Parent >= 0 ? model[rig.Bones[b].Parent].Then( locals[b] ) : locals[b];
					// Bind inverse: vertices are in the gun's space at rest
					var sb = new System.Text.StringBuilder();
					int based = 1;
					for ( int batch = 0; batch < weapon.Geometry.Batches.Count; batch++ )
					{
						var g = weapon.Geometry.Batches[batch];
						var bones = rig.VertexBones[batch];
						for ( int v = 0; v < g.Positions.Count; v++ )
						{
							var bone = rig.Bones[bones[v]];
							var rest = System.Numerics.Vector3.Transform( g.Positions[v] - bone.Position, System.Numerics.Quaternion.Inverse( bone.Rotation ) );
							var p = model[bones[v]].Apply( rest );
							sb.Append( $"v {p.X:0.###} {p.Y:0.###} {p.Z:0.###}\n" );
						}
						for ( int t = 0; t + 2 < g.Indices.Count; t += 3 ) sb.Append( $"f {g.Indices[t] + based} {g.Indices[t + 1] + based} {g.Indices[t + 2] + based}\n" );
						based += g.Positions.Count;
					}
					string file = Path.Combine( outDir, $"gun_{family}_{kv[0]}_{at}.obj" );
					File.WriteAllText( file, sb.ToString() );
					Console.WriteLine( $"{game}: weapons: gun motion: wrote {file} ({baked.Length} frames)" );
				}
			}
		}
		return failures;
	}

	/// <summary>WEAPONS_ARMSEVENTS=family[,cocking]: the motion events of Snake's shot and reload clips for the family (category, name, frames, values), names guessed.</summary>
	static int ArmsEvents( string game, string spec, Func<string, byte[]> read )
	{
		var parts = spec.Split( ',' );
		var picks = PlayerArms.Pick( parts[0], parts.Length > 1, read );
		if ( picks == null ) { Console.WriteLine( $"{game}: weapons: arms events: no clips for {parts[0]}" ); return 1; }
		var guesses = new Dictionary<uint, string>();
		var guessList = ( Env( "WEAPONS_ARMSEVENTS_NAMES" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ).Concat( new[] {
			"sd", "fx", "vo", "mg", "wp", "eq", "Magazine", "magazine", "MAGAZINE", "Mag", "mag", "Attach", "attach", "Detach", "detach", "LeftHand",
			"Weapon", "weapon", "Equip", "equip", "Ammo", "ammo", "Reload", "reload", "Hide", "Show", "hide", "show", "cnp", "CNP_LEFT_HAND", "CNP_AMMO",
			"SKL_013_LHAND", "SKL_023_RHAND", "MagazineAttach", "MagazineDetach", "AttachMagazine", "DetachMagazine", "ChangeMagazine", "Ik", "IK", "ik",
			"Fx", "Se", "se", "Sound", "Effect", "Hand", "hand", "Grip", "grip", "Visible", "visible", "Shell", "shell", "Cartridge", "Bullet", "bullet" } );
		if ( Env( "WEAPONS_ARMSEVENTS_NAMEFILE" ) is { } nameFile && File.Exists( nameFile ) ) guessList = guessList.Concat( File.ReadLines( nameFile ) );
		foreach ( var g in guessList ) guesses.TryAdd( MotionEvents.StrCode32( g ), g );
		string Name( uint h ) => guesses.TryGetValue( h, out var n ) ? n : h.ToString( "x8" );
		foreach ( var name in new[] { picks.Fire }.Concat( picks.Reload ) )
		{
			int index = picks.Find( name );
			var units = MotionEvents.Read( picks.File.Data, picks.File.Entries[index].EventsOffset );
			Console.WriteLine( $"{game}: weapons: arms events {name} ({picks.Frames( name )} frames): {units.Count} units" );
			foreach ( var u in units )
				Console.WriteLine( $"    {Name( u.Category )} {Name( u.Name )} sections [{string.Join( " ", u.Sections.Select( x => $"{x.Start}-{x.End}" ) )}] ints [{string.Join( " ", u.Ints.Select( i => Name( i ) ) )}] floats [{string.Join( " ", u.Floats )}] strings [{string.Join( " ", u.Strings.Select( x => x.ToString( "x12" ) ) )}]" );
		}
		return 0;
	}

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "WEAPONS" ) != "1" && Env( "WEAPONS_FIND" ) == null && Env( "WEAPONS_LIST" ) == null && Env( "WEAPONS_SHOW" ) == null
			&& Env( "WEAPONS_RENDER" ) == null && Env( "WEAPONS_GUNS" ) == null && Env( "WEAPONS_STATS" ) == null && Env( "WEAPONS_ARMS" ) == null && Env( "WEAPONS_GUNBONES" ) == null && Env( "WEAPONS_GUNMOTION" ) == null && Env( "WEAPONS_ARMSEVENTS" ) == null && Env( "WEAPONS_BELT" ) == null && Env( "WEAPONS_ARMSCLIPS" ) == null && Env( "WEAPONS_UIF" ) == null && Env( "UI_TEX" ) == null && Env( "UI_FONT" ) == null && Env( "WEAPONS_LANG" ) == null && Env( "WEAPONS_ICONS" ) == null && Env( "WEAPONS_EQUIP" ) == null ) return 0;
		paints = null;
		var watch = Stopwatch.StartNew();
		var packages = PackageScanner.Build( index, game == "gz" ? names : null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		Console.WriteLine( $"{game}: weapons: package index {watch.ElapsedMilliseconds} ms" );

		// WEAPONS_UIF=text: the HUD layouts (.uif) whose path contains text, drawn as the mount draws them; with
		// WEAPONS_UIF_OUT=dir each is written there as <name>.rgba (1920 x 1080 RGBA rows, for looking at outside the project)
		if ( Env( "WEAPONS_UIF" ) is { } uifOf )
		{
			var textures = new UifTextures( new TextureLibrary( index, packages ) );
			foreach ( var file in packages.Files.Where( f => f.Path.EndsWith( ".uif", StringComparison.OrdinalIgnoreCase ) && f.Path.Contains( uifOf, StringComparison.OrdinalIgnoreCase ) ).GroupBy( f => f.Path ).Select( g => g.First() ).Take( 80 ) )
			{
				var layout = UifFile.Read( packages.Read( file ) );
				bool reveal = file.Path.Contains( "lkon", StringComparison.OrdinalIgnoreCase );
				var drawables = layout.Drawables( reveal );
				if ( drawables.Count == 0 ) drawables = layout.Drawables( true );
				var timer = Stopwatch.StartNew();
				var picture = UifRaster.Draw( drawables, 1920, 1080, 0f, 0f, 15f, h => textures.Get( h, file.Package ) );
				int covered = 0;
				for ( int i = 3; i < picture.Length; i += 4 ) if ( picture[i] > 8 ) covered++;
				var branches = drawables.Select( d => d.Branch ).Distinct().Count();
				Console.WriteLine( $"{game}: weapons: uif {Path.GetFileNameWithoutExtension( file.Path )}: {layout.Nodes.Count} nodes, {drawables.Count} sprites in {branches} branches, {covered} px covered, drawn in {timer.ElapsedMilliseconds} ms" );
				if ( UifRaster.Frame( drawables, 512, h => textures.Get( h, file.Package ), out float holeX, out float holeY ) is { } frame )
				{
					Console.WriteLine( $"{game}: weapons: uif   lens frame: hole {holeX:0.000} x {holeY:0.000} of its square" );
					if ( Env( "WEAPONS_UIF_OUT" ) is { } frameOut ) File.WriteAllBytes( Path.Combine( frameOut, Path.GetFileNameWithoutExtension( file.Path ) + ".frame512.rgba" ), frame );
				}
				if ( Env( "WEAPONS_UIF_OUT" ) is { } uifOut )
				{
					Directory.CreateDirectory( uifOut );
					File.WriteAllBytes( Path.Combine( uifOut, Path.GetFileNameWithoutExtension( file.Path ) + ".rgba" ), picture );
				}
			}
			foreach ( var problem in textures.Problems.Distinct().Take( 20 ) ) Console.WriteLine( $"{game}: weapons: uif {problem}" );
			return 0;
		}

		// UI_TEX=text: the UI layouts under /Assets/tpp/ui/ModelAsset/ whose path contains text, as the mount's UI textures
		// draw them (UifTextureLoader, ui/<folder>/<layout>.vtex): the picture at rest and with everything, then each
		// named node that draws (its name hash, the child path, its sprites, how far it reaches); UI_TEX_OUT=dir writes
		// each picture there as a PNG (<layout>.png, <layout>.all.png, <layout>.<hash>.png)
		if ( Env( "UI_TEX" ) is { } texOf )
		{
			var textures = new UifTextures( new TextureLibrary( index, packages ), names == null ? null : h => names.TryGetQarName( h, out var named ) ? named : null );
			var uiOut = Env( "UI_TEX_OUT" );
			if ( uiOut != null ) Directory.CreateDirectory( uiOut );
			int layouts = 0, unreadable = 0;
			void Save( string name, byte[] rgba, int w, int h )
			{
				if ( uiOut == null || rgba == null ) return;
				var image = new PropProbe.Rgba( w, h );
				Buffer.BlockCopy( rgba, 0, image.Pixels, 0, rgba.Length );
				image.WritePng( Path.Combine( uiOut, name + ".png" ) );
			}
			static int Covered( byte[] rgba ) { int n = 0; if ( rgba != null ) for ( int i = 3; i < rgba.Length; i += 4 ) if ( rgba[i] > 8 ) n++; return n; }
			foreach ( var file in packages.Files.Where( f => f.Named && f.Path.EndsWith( ".uif", StringComparison.OrdinalIgnoreCase ) && f.Path.StartsWith( "/Assets/tpp/ui/ModelAsset/", StringComparison.OrdinalIgnoreCase ) && f.Path.Contains( texOf, StringComparison.OrdinalIgnoreCase ) ).GroupBy( f => f.Path ).Select( g => g.First() ).Take( uiOut != null ? 60 : int.MaxValue ) )
			{
				layouts++;
				string stem = Path.GetFileNameWithoutExtension( file.Path );
				UifFile uif;
				try { uif = UifFile.Read( packages.Read( file ) ); }
				catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException ) { Console.WriteLine( $"{game}: ui: {file.Path}: ! unreadable: {e.Message}" ); unreadable++; continue; }
				RasterTexture Tex( ulong h ) => textures.Get( h, file.Package );
				var rest = UifPieces.Pick( uif, null, false, out var restProblem );
				var restPicture = UifPieces.Draw( rest, Tex, out int rw, out int rh );
				var all = UifPieces.Pick( uif, null, true, out _ );
				var allPicture = UifPieces.Draw( all, Tex, out int aw, out int ah );
				Console.WriteLine( $"{game}: ui: {file.Path}: {uif.Nodes.Count} nodes; at rest {rest.Count} sprites {rw}x{rh} px ({Covered( restPicture )} covered){( restProblem != null ? " - " + restProblem : "" )}; all {all.Count} sprites {aw}x{ah} px" );
				Save( stem, restPicture, rw, rh );
				Save( stem + ".all", allPicture, aw, ah );
				var seen = new HashSet<uint>();
				foreach ( var node in uif.Nodes )
				{
					if ( node.Type == 0 || node.Id >= uif.Names.Length || !seen.Add( uif.Names[node.Id] ) ) continue;
					uint hash = uif.Names[node.Id];
					var picked = UifPieces.Pick( uif, hash, false, out _ );
					if ( picked.Count == 0 ) continue;
					var picture = UifPieces.Draw( picked, Tex, out int w, out int h );
					var b = UifRaster.Bounds( picked );
					string reach = b is { } r ? $"x {r.L:0.#}..{r.R:0.#}, y {r.B:0.#}..{r.T:0.#}" : "-";
					Console.WriteLine( $"{game}: ui:   {stem}.vtex/{hash:x8}.vtex: {( node.Type == 1 ? "group" : "sprite" )}, {picked.Count} sprites, {w}x{h} px, {Covered( picture )} covered, reaches {reach}{( picked.All( d => d.Hidden ) ? ", hidden at rest" : "" )}" );
					Save( $"{stem}.{hash:x8}", picture, w, h );
				}
			}
			foreach ( var problem in textures.Problems.Distinct().Take( 20 ) ) Console.WriteLine( $"{game}: ui: {problem}" );
			Console.WriteLine( $"{game}: ui: {layouts} layouts{( unreadable > 0 ? $", {unreadable} unreadable" : "" )}" );
			return unreadable;
		}

		// UI_FONT=1: the UI fonts as the mount registers them (UiFontCatalog, FntFile): each font's table, atlas, size and
		// spacing, and whether it has the digits and / x % : . + -; UI_FONT_TEXT=text (default "0123456789 / x %") with
		// UI_FONT_OUT=dir lays the text out in each font at the table's own size (the pen stepping by each glyph's
		// advance, as MgsvHudFonts gives it, before the font's scale) and writes <font>.png there
		if ( Env( "UI_FONT" ) != null )
		{
			byte[] ReadFile( string path ) => packages.TryGet( path, out var packaged ) ? packages.Read( packaged ) : index.TryGet( path, out var location ) ? location.Read() : null;
			var fontCatalog = UiFontCatalog.Read( ReadFile );
			var fontLibrary = new TextureLibrary( index, packages );
			var fontOut = Env( "UI_FONT_OUT" );
			var sample = Env( "UI_FONT_TEXT" ) ?? "0123456789 / x %";
			if ( fontOut != null ) Directory.CreateDirectory( fontOut );
			int bad = 0;
			var fontTables = new Dictionary<string, FntFile>( StringComparer.OrdinalIgnoreCase );
			var atlases = new Dictionary<string, (byte[] Rgba, int W, int H)>( StringComparer.OrdinalIgnoreCase );
			foreach ( var font in fontCatalog.Fonts.Values.OrderBy( f => f.Name ) )
			{
				if ( !fontTables.TryGetValue( font.Table, out var table ) )
				{
					try { table = ReadFile( font.Table ) is { } data ? FntFile.Read( data ) : null; }
					catch ( InvalidDataException e ) { Console.WriteLine( $"{game}: ui font: ! {font.Table}: {e.Message}" ); }
					fontTables[font.Table] = table;
				}
				if ( table == null ) { Console.WriteLine( $"{game}: ui font: ! {font.Name}: no table {font.Table}" ); bad++; continue; }
				if ( !atlases.TryGetValue( font.Texture, out var atlas ) )
				{
					var source = fontLibrary.Find( new FmdlTexture { FtexPath = font.Texture }, null );
					int aw = 0, ah = 0;
					var rgba = source == null ? null : DdsDecoder.Decode( fontLibrary.ToDds( source, 0, out _ ), out aw, out ah );
					atlas = (rgba, aw, ah);
					atlases[font.Texture] = atlas;
				}
				if ( Env( "UI_FONT_INK" ) != null && atlas.Rgba != null )
					foreach ( char c in "0147/x%Wi" )
					{
						if ( !table.Glyphs.TryGetValue( c, out var g ) ) continue;
						int lo = int.MaxValue, hi = -1, top = int.MaxValue, bottom = -1;
						for ( int y = 0; y < table.CellY; y++ )
							for ( int x = 0; x < Math.Max( table.CellX, table.SizeX ); x++ )
							{
								int sx = g.CellLeft + x, sy = g.CellTop + y;
								if ( sx >= atlas.W || sy >= atlas.H ) continue;
								int at = ( sy * atlas.W + sx ) * 4;
								if ( atlas.Rgba[at] < 128 || atlas.Rgba[at + 3] < 128 ) continue;
								lo = Math.Min( lo, x ); hi = Math.Max( hi, x ); top = Math.Min( top, y ); bottom = Math.Max( bottom, y );
							}
						Console.WriteLine( $"{game}: ui font: ink {Path.GetFileName( font.Texture )} '{c}': insets {g.Left}/{g.Right}, ink columns {lo}..{hi} rows {top}..{bottom} of the cell; size-based width {table.SizeX - g.Left - g.Right} (ends {table.SizeX - g.Right}), cell-based {table.CellX - g.Left - g.Right} (ends {table.CellX - g.Right})" );
					}
				string missing = new string( "0123456789/x%:.+-".Where( c => !table.Glyphs.ContainsKey( c ) ).ToArray() );
				var seven = table.Glyphs.TryGetValue( '7', out var g7 ) ? UiFontCatalog.Layout( font, table, g7 ) : default;
				Console.WriteLine( $"{game}: ui font: {font.Name}: {Path.GetFileName( font.Table )} ({table.Glyphs.Count} glyphs, nominal {table.SizeX}x{table.SizeY}, cell {table.CellX}x{table.CellY}) on {Path.GetFileName( font.Texture )} ({( atlas.Rgba == null ? "NOT FOUND" : atlas.W + "x" + atlas.H )}), size {font.Width}x{font.Height}, spacing {font.TextSpace}; '7' box {seven.X:0.0},{seven.Y:0.0} {seven.Width:0.0}x{seven.Height:0.0} advance {seven.Advance:0.00}{( missing.Length > 0 ? "; lacks " + missing : "" )}" );
				if ( atlas.Rgba == null ) bad++;
				if ( fontOut == null || atlas.Rgba == null ) continue;
				// The sample at the table's own size (scale 1), on grey so the halo shows
				int pen = 4, width = 8 + (int)sample.Sum( c => table.Glyphs.TryGetValue( c, out var g ) ? table.Width( g ) + font.TextSpace : 0 ) + table.CellX, height = table.CellY + 8;
				var image = new PropProbe.Rgba( Math.Max( 8, width ), height );
				for ( int i = 0; i < image.Pixels.Length; i += 4 ) { image.Pixels[i] = 90; image.Pixels[i + 1] = 110; image.Pixels[i + 2] = 90; image.Pixels[i + 3] = 255; }
				float penX = pen;
				foreach ( char c in sample )
				{
					if ( !table.Glyphs.TryGetValue( c, out var g ) ) continue;
					int ox = (int)MathF.Round( penX - g.Left );
					for ( int y = 0; y < table.CellY; y++ )
						for ( int x = 0; x < table.CellX; x++ )
						{
							int sx = g.CellLeft + x, sy = g.CellTop + y, dx = ox + x, dy = 4 + y;
							if ( sx < 0 || sy < 0 || sx >= atlas.W || sy >= atlas.H || dx < 0 || dx >= image.Width || dy >= image.Height ) continue;
							int s = ( sy * atlas.W + sx ) * 4, d = ( dy * image.Width + dx ) * 4;
							float a = atlas.Rgba[s + 3] / 255f;
							for ( int k = 0; k < 3; k++ ) image.Pixels[d + k] = (byte)( image.Pixels[d + k] * ( 1 - a ) + atlas.Rgba[s + k] * a );
						}
					penX += table.Width( g ) + font.TextSpace;
				}
				image.WritePng( Path.Combine( fontOut, font.Name + ".png" ) );
			}
			foreach ( var problem in fontCatalog.Problems ) Console.WriteLine( $"{game}: ui font: {problem}" );
			Console.WriteLine( $"{game}: ui font: {fontCatalog.Fonts.Count} fonts, {fontTables.Count( t => t.Value != null )} fontTables, {atlases.Count( a => a.Value.Rgba != null )} atlases" );
			return bad;
		}

		// WEAPONS_LANG=text: the English lang entries (every *.eng.lng2) whose text contains text, with their id hashes;
		// WEAPONS_LANG_KEYS=a,b,...: which of those lang ids the tables hold (for finding a naming pattern)
		if ( Env( "WEAPONS_LANG" ) is { } langOf )
		{
			var keys = ( Env( "WEAPONS_LANG_KEYS" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries );
			foreach ( var file in packages.Files.Where( f => f.Path.EndsWith( ".eng.lng2", StringComparison.OrdinalIgnoreCase ) ).GroupBy( f => f.Path ).Select( g => g.First() ) )
			{
				LangFile langFile;
				try { langFile = LangFile.Read( packages.Read( file ) ); } catch { continue; }
				foreach ( var entry in langFile.Entries.Where( e => langOf == "*" || langOf.Length > 0 && e.Value.Contains( langOf, StringComparison.OrdinalIgnoreCase ) ).Take( int.TryParse( Env( "WEAPONS_LANG_MAX" ), out int most ) ? most : 60 ) )
					Console.WriteLine( $"{game}: weapons: lang {Path.GetFileName( file.Path )} {entry.Key:x8} {entry.Value}" );
				foreach ( var key in keys )
					if ( langFile.Get( key ) is { } text ) Console.WriteLine( $"{game}: weapons: lang {Path.GetFileName( file.Path )} {key} = {text}" );
			}
			return 0;
		}

		if ( Env( "WEAPONS_FIND" ) is { } find )
		{
			int shown = 0;
			foreach ( var file in packages.Files )
			{
				// pkg:<text> matches the package instead
				if ( find.StartsWith( "pkg:" ) ? file.Package.Label.IndexOf( find[4..], StringComparison.OrdinalIgnoreCase ) < 0 : file.Path.IndexOf( find, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
				Console.WriteLine( $"{game}: weapons: {file.Path}  {file.Size} bytes  [{file.Package.Label}]" );
				// WEAPONS_FIND_OUT=dir: write each match there (for looking at outside the project, never into it)
				if ( Env( "WEAPONS_FIND_OUT" ) is { } findOut )
				{
					Directory.CreateDirectory( findOut );
					File.WriteAllBytes( Path.Combine( findOut, Path.GetFileName( file.Path ) ), packages.Read( file ) );
				}
				if ( ++shown >= 400 ) break;
			}
			return 0;
		}

		byte[] Read( string path )
		{
			if ( packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
			return index.TryGet( path, out var location ) ? location.Read() : null;
		}

		watch.Restart();
		WeaponCatalog catalog;
		WeaponTables tables = null;
		int suppressorFaults = 0;
		if ( game == "gz" )
		{
			catalog = WeaponCatalog.ForGroundZeroes( packages.WithExtension( "parts" ).Select( f => f.Path ) );
			// Names and icons as WeaponModels gives them (the lang file, the collectible table, the EquipIcon folder)
			const string iconFolder = "/Assets/tpp/ui/texture/EquipIcon/ui_wp_";
			var gzLangData = Read( "/Assets/tpp/lang/ui/gz/gz_weapon.lng#eng" );
			var gzLang = gzLangData != null ? LangFile.Read( gzLangData ) : null;
			var collectibles = Read( "/Tpp/Scripts/NewCollectibles/CollectibleIdTable.lua" );
			var gzIcons = index.InPriorityOrder.Where( f => f.Entry.Extension == "ftex" && f.Entry.Name != null && f.Entry.Name.StartsWith( iconFolder, StringComparison.OrdinalIgnoreCase ) )
				.Select( f => f.Entry.Name ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
			Console.WriteLine( $"{game}: weapons: names: {( gzLang == null ? "not found" : gzLang.Count + " entries" )}, collectible table {( collectibles == null ? "not found" : collectibles.Length + " bytes" )}, {gzIcons.Count} icons" );
			string GzIcon( string id )
			{
				if ( id == null || id.Length < 4 ) return null;
				foreach ( var stem in new[] { id.Substring( 3 ), id.Substring( 3 ).TrimEnd( 'a', 'b', 'c', 'd' ) } )
				{
					string start = iconFolder + stem.ToLowerInvariant();
					var exact = gzIcons.FirstOrDefault( p => p.Equals( start + "_alp.ftex", StringComparison.OrdinalIgnoreCase ) );
					if ( exact != null ) return exact;
					var like = gzIcons.Where( p => p.StartsWith( start + "_", StringComparison.OrdinalIgnoreCase ) ).OrderBy( p => p.Length ).FirstOrDefault();
					if ( like != null ) return like;
				}
				return null;
			}
			if ( Env( "WEAPONS_ICONS" ) == "1" ) Console.WriteLine( $"{game}: weapons: icon files: {string.Join( " ", gzIcons.Select( Path.GetFileNameWithoutExtension ) )}" );
			if ( collectibles != null ) WeaponCatalog.NameGroundZeroes( catalog, System.Text.Encoding.UTF8.GetString( collectibles ), gzLang, GzIcon );
		}
		else
		{
			tables = WeaponTables.Read( Read );
			Console.WriteLine( $"{game}: weapons: tables read in {watch.ElapsedMilliseconds} ms: {tables.Equips.Count} equip weapons, {tables.GunBasic.Count} gunBasic rows, "
				+ $"{tables.PartFiles.Count} part files, {tables.Paints.Count} paints, {tables.Develop.Count} R&D weapons; part tables: "
				+ string.Join( ", ", tables.PartRows.Select( p => $"{p.Key} {p.Value.Count}" ) ) );
			foreach ( var problem in tables.Problems ) Console.WriteLine( $"{game}: weapons: table problem: {problem}" );
			if ( Env( "WEAPONS_GUNS" ) is { } guns )
				foreach ( var gun in tables.GunBasic.Values.Where( g => guns == "/" || g.WeaponId.Contains( guns ) ) )
					Console.WriteLine( $"{game}: weapons: {gun.WeaponId} grade {gun.Grade}: " + string.Join( " ", gun.Parts.Where( p => p != null )
						.Select( p => p + "=" + ( tables.PartFiles.TryGetValue( p, out var f ) ? Path.GetFileNameWithoutExtension( f.Parts ) : "-" ) ) ) );

			Console.WriteLine( $"{game}: weapons: damage rows {tables.Damage.Count}" );
			if ( Env( "WEAPONS_STATS" ) is { } supportOf )
				foreach ( var equip in tables.Equips.Where( e => e.WeaponId != null && e.WeaponId.StartsWith( "SWP_", StringComparison.Ordinal ) && e.WeaponId.Contains( supportOf ) ) )
					Console.WriteLine( $"{game}: weapons: support {equip.EquipId} ({equip.Type}): {SupportWeaponStats.For( tables, equip.WeaponId, equip.Type )?.ToString() ?? "not used"}" );
			if ( Env( "WEAPONS_STATS" ) is { } statsOf )
				foreach ( var gun in tables.GunBasic.Values.Where( g => g.WeaponId.Contains( statsOf ) ) )
				{
					string Show( object[] row ) => row == null ? "-" : "{" + string.Join( ", ", row.Select( v => v?.ToString() ?? "nil" ) ) + "}";
					object[] Pool( string list, object[] row, int column ) =>
						row != null && column < row.Length && LuaData.Int( row[column] ) is int i && tables.PartLists.TryGetValue( list, out var l ) && i >= 0 && i < l.Count ? l[i] : null;
					var rc = tables.Row( "receiver", gun.Receiver );
					var ba = tables.Row( "barrel", gun.Barrel );
					var am = tables.Row( "magazine", gun.Magazine );
					Console.WriteLine( $"{game}: weapons: stats {gun.WeaponId}: receiver {Show( rc )}" );
					Console.WriteLine( $"    base {Show( Pool( "receiverParamSetsBase", rc, 2 ) )}  wobble {Show( Pool( "receiverParamSetsWobbling", rc, 3 ) )}" );
					Console.WriteLine( $"    system {Show( Pool( "receiverParamSetsSystem", rc, 4 ) )}  sound {Show( Pool( "receiverParamSetsSound", rc, 5 ) )}" );
					Console.WriteLine( $"    barrel {Show( ba )} base {Show( Pool( "barrelParamSetsBase", ba, 1 ) )}" );
					Console.WriteLine( $"    under barrel {Show( tables.Row( "underBarrel", gun.Receiver ) )} (gunBasic's {gun.UnderBarrel ?? "-"}: {Show( tables.Row( "underBarrel", gun.UnderBarrel ) )}); magazine rows like it: "
						+ string.Join( " ", tables.PartRows.GetValueOrDefault( "magazine" )?.Keys.Where( k => k.Contains( statsOf ) ) ?? Array.Empty<string>() ) );
					Console.WriteLine( $"    magazine {Show( am )}  stock {Show( tables.Row( "stock", gun.Stock ) )}  sight {Show( tables.Row( "sight", gun.Sight1 ) )}" );
					if ( am != null && am.Length > 4 && am[4] is string bl )
					{
						var bullet = tables.Row( "bullet", bl );
						Console.WriteLine( $"    bullet {Show( bullet )} base {Show( Pool( "bulletParamSetsBase", bullet, 1 ) )}" );
					}
					if ( rc != null && rc.Length > 1 && rc[1] is string atk ) Console.WriteLine( $"    damage {Show( tables.Damage.GetValueOrDefault( atk ) )}" );
					Console.WriteLine( $"    = {GunStats.For( tables, gun.WeaponId )?.ToString() ?? "no stats"}" );
				}
			if ( Env( "WEAPONS" ) == "1" )
			{
				// Every gun's stats as the player's guns take them: how many have them, and the spread of each figure
				var all = tables.GunBasic.Keys.Select( id => GunStats.For( tables, id ) ).Where( g => g != null ).ToList();
				var suppressed = all.Where( g => tables.IsSuppressed( g.WeaponId ) ).ToList();
				Console.WriteLine( $"{game}: weapons: suppressed {suppressed.Count}, sounding as {string.Join( " ", suppressed.Select( g => g.SoundRoot ).Distinct().OrderBy( r => r ) )}" );
				if ( suppressed.Count == 0 || suppressed.Any( g => g.SoundRoot != null && !g.SoundRoot.EndsWith( WeaponTables.SuppressedSound ) ) ) { suppressorFaults++; Console.WriteLine( $"{game}: weapons: FAIL suppressed guns without their sound" ); }
				Console.WriteLine( $"{game}: weapons: stats for {all.Count} of {tables.GunBasic.Count} gunBasic rows; "
					+ $"no rate {all.Count( g => g.Rpm <= 0 )}, no clip {all.Count( g => g.Clip <= 0 )}, no damage {all.Count( g => g.Lethal <= 0 && g.Stamina <= 0 && g.Sleep <= 0 )}, "
					+ $"non-lethal {all.Count( g => !g.IsLethal )}, no sound {all.Count( g => g.SoundRoot == null )}; triggers "
					+ string.Join( ", ", all.GroupBy( g => g.Trigger ).Select( g => $"{g.Key} {g.Count()}" ) ) + "; rounds "
					+ string.Join( ", ", all.GroupBy( g => g.Round ).Select( g => $"{g.Key} {g.Count()}" ) ) );
			}


			LangFile lang = null;
			var langData = Read( WeaponCatalog.NamesPath );
			if ( langData != null ) lang = LangFile.Read( langData );
			Console.WriteLine( $"{game}: weapons: names: {( lang == null ? "not found" : lang.Count + " entries" )}" );
			catalog = WeaponCatalog.ForPhantomPain( tables, id => lang?.Get( id ), path => packages.TryGet( path, out _ ) );
			var itemData = Read( WeaponCatalog.ItemNamesPath );
			var items = itemData != null ? LangFile.Read( itemData ) : null;
			catalog.NameAndIcon( tables, id => lang?.Get( id ) ?? items?.Get( id ), path => index.TryGet( path, out _ ) || packages.TryGet( path, out _ ) );
			paints = WeaponCatalog.PaintChoices( tables, int.TryParse( Env( "WEAPONS_PAINTS" ), out int count ) ? count : 12, id => items?.Get( id ) );
			Console.WriteLine( $"{game}: weapons: paints offered: {string.Join( ", ", paints.Select( p => p.Name ) )}" );
			catalog.AddItems( tables, id => items?.Get( id ) ?? lang?.Get( id ), path => index.TryGet( path, out _ ) || packages.TryGet( path, out _ ) );
		}
		Console.WriteLine( $"{game}: weapons: catalogue in {watch.ElapsedMilliseconds} ms: {catalog.Recipes.Count} weapons ("
			+ string.Join( ", ", catalog.Recipes.GroupBy( r => r.Group ).OrderBy( g => g.Key ).Select( g => $"{g.Key} {g.Count()}" ) ) + $"), {catalog.Recipes.Count( r => r.Customised )} customised" );
		foreach ( var problem in catalog.Problems.Take( 20 ) ) Console.WriteLine( $"{game}: weapons: catalogue problem: {problem}" );

		// WEAPONS_EQUIP=1: the equip menu's facts each weapon prefab gets (MgsvEquipInfo), as the prefabs work them out;
		// WEAPONS_EQUIP=text also lists the weapons matching text
		if ( Env( "WEAPONS_EQUIP" ) is { } equipOf )
		{
			var text = LangTables.Load( packages, game == "gz", "eng" );
			var rows = new List<(WeaponRecipe Recipe, EquipCategory? Category, int Grade, EquipDamage Damage, int Shots)>();
			foreach ( var recipe in catalog.Recipes )
			{
				// (Ground Zeroes' guns: their slot only; in s&box they take their tag and suppressor from The Phantom Pain's gun
				// of their family, GzGunPrefab, which needs that game mounted)
				if ( game == "gz" ) { rows.Add( (recipe, EquipRules.CategoryOf( null, recipe.Group ), 0, EquipDamage.None, 0) ); continue; }
				if ( recipe.WeaponId != null && GunStats.For( tables, recipe.WeaponId ) is { Rpm: > 0f } gun )
					rows.Add( (recipe, EquipRules.CategoryOf( gun.EquipType, recipe.Group ), gun.Grade, gun.Damage, gun.SuppressorShots) );
				else if ( !recipe.Customised && recipe.WeaponId != null && SupportWeaponStats.For( tables, recipe.WeaponId, recipe.EquipType ) is { } support )
					rows.Add( (recipe, EquipCategory.Support, support.Grade, support.Damage, 0) );
				else if ( !recipe.Customised && recipe.Group == "Shields" )
					rows.Add( (recipe, EquipCategory.PrimaryBack, recipe.Grade, EquipDamage.None, 0) );
			}
			Console.WriteLine( $"{game}: weapons: equip: {rows.Count} weapons; by slot " + string.Join( ", ", rows.GroupBy( r => r.Category?.ToString() ?? "none" ).OrderBy( g => g.Key ).Select( g => $"{g.Key} {g.Count()}" ) )
				+ "; damage " + string.Join( ", ", rows.GroupBy( r => r.Damage ).OrderBy( g => g.Key ).Select( g => $"{g.Key} {g.Count()}" ) )
				+ "; suppressors " + string.Join( ", ", rows.Where( r => r.Shots != 0 ).GroupBy( r => r.Shots ).OrderBy( g => g.Key ).Select( g => $"{( g.Key < 0 ? "lasting" : g.Key + " shots" )} {g.Count()}" ) )
				+ "; grades " + string.Join( " ", rows.GroupBy( r => r.Grade ).OrderBy( g => g.Key ).Select( g => $"{g.Key}:{g.Count()}" ) ) );
			int noName = rows.Count( r => r.Recipe.NameId == null ), nameMissing = rows.Count( r => r.Recipe.NameId != null && !text.ContainsKey( LangTables.HashOf( r.Recipe.NameId ) ) );
			int noInfo = rows.Count( r => r.Recipe.DescriptionId == null ), infoMissing = rows.Count( r => r.Recipe.DescriptionId != null && !text.ContainsKey( LangTables.HashOf( r.Recipe.DescriptionId ) ) );
			Console.WriteLine( $"{game}: weapons: equip: name ids {rows.Count - noName} ({nameMissing} without text), description ids {rows.Count - noInfo} ({infoMissing} without text)" );
			// The items (ItemPrefab): each with its grades, count, model and icon
			foreach ( var item in catalog.Items )
				Console.WriteLine( $"{game}: weapons: equip: item {item.Recipe.Id}  {item.Kind}  {item.Recipe.Source}  grades {string.Join( ",", item.Grades )}  count {item.Count}"
					+ $"  \"{item.Recipe.Title}\" ({( item.Recipe.NameId != null && text.TryGetValue( LangTables.HashOf( item.Recipe.NameId ), out var shown ) ? "has text" : "NO TEXT" )})"
					+ $"  {item.Recipe.NameId ?? "-"} {item.Recipe.DescriptionId ?? "-"}{( item.Recipe.DescriptionId != null && !text.ContainsKey( LangTables.HashOf( item.Recipe.DescriptionId ) ) ? " (NO TEXT)" : "" )}"
					+ $"  model {( item.Recipe.Parts.Count > 0 ? item.Recipe.Parts[0].Parts + " " + ( item.Recipe.Parts[0].DefaultVariation ?? "" ) : "-" )}  icon {item.Recipe.Icon ?? "-"}" );
			foreach ( var r in rows.Where( r => equipOf != "1" && Matches( r.Recipe, equipOf ) ) )
				Console.WriteLine( $"{game}: weapons: equip:   {r.Recipe.Id}  {r.Category}  {r.Recipe.Source}  grade {r.Grade}  {r.Damage}  suppressor {r.Shots}  \"{EquipRules.BaseName( r.Recipe.DisplayName ?? r.Recipe.Title )}\"  {r.Recipe.NameId ?? "-"} {r.Recipe.DescriptionId ?? "-"}" );
		}

		bool Matches( WeaponRecipe r, string text ) => text == "/" || r.Id.Contains( text, StringComparison.OrdinalIgnoreCase )
			|| ( r.Title ?? "" ).Contains( text, StringComparison.OrdinalIgnoreCase ) || ( r.Source ?? "" ).Contains( text, StringComparison.OrdinalIgnoreCase )
			|| ( r.WeaponId ?? "" ).Equals( text, StringComparison.OrdinalIgnoreCase );
		if ( Env( "WEAPONS_LIST" ) is { } list )
			foreach ( var recipe in catalog.Recipes.Where( r => Matches( r, list ) ) )
				Console.WriteLine( $"{game}: weapons: {recipe.Id}  \"{recipe.Title}\"  {recipe.Source} {recipe.WeaponId}: "
					+ string.Join( " + ", recipe.Parts.Select( p => Path.GetFileNameWithoutExtension( p.Parts ) ) )
					+ $"  sound {tables?.FireSoundRoot( recipe.WeaponId ) ?? "-"}  name \"{recipe.DisplayName ?? "-"}\" icon {recipe.Icon ?? "-"}" );

		// WEAPONS_ICONS=1: every menu icon decoded (as the mount's texture loader does), its sizes, and the weapons without a name or icon
		if ( Env( "WEAPONS_ICONS" ) == "1" )
		{
			var iconLibrary = new TextureLibrary( index, packages );
			var sizes = new Dictionary<string, int>();
			var failed = new List<string>();
			int decoded = 0;
			foreach ( var icon in catalog.Recipes.Select( r => r.Icon ).Where( i => i != null ).Distinct( StringComparer.OrdinalIgnoreCase ) )
			{
				try
				{
					FtexSource source = index.TryGet( icon, out var location ) ? TextureLibrary.FromArchive( location )
						: packages.TryGet( icon, out var packaged ) ? TextureLibrary.FromPackage( packaged ) : null;
					if ( source == null ) { failed.Add( icon + " (no file)" ); continue; }
					var dds = iconLibrary.ToDds( source, 0, out var ftex );
					if ( dds == null ) { failed.Add( icon + " (no dds)" ); continue; }
					string size = $"{ftex.Width}x{ftex.Height}";
					sizes[size] = sizes.TryGetValue( size, out int had ) ? had + 1 : 1;
					decoded++;
				}
				catch ( Exception e ) { failed.Add( $"{icon} ({e.Message})" ); }
			}
			Console.WriteLine( $"{game}: weapons: icons: {decoded} decoded, sizes {{{string.Join( ", ", sizes.Select( s => $"{s.Key}: {s.Value}" ) )}}}, failed: {( failed.Count == 0 ? "none" : string.Join( "; ", failed ) )}" );
			foreach ( var recipe in catalog.Recipes.Where( r => r.Icon == null || r.DisplayName == null ) )
				Console.WriteLine( $"{game}: weapons: without {( recipe.Icon == null ? recipe.DisplayName == null ? "name or icon" : "icon" : "name" )}: {recipe.Id} {recipe.Source}" );
		}

		FormVariationLibrary variations = game == "tpp" ? new FormVariationLibrary( index, packages ) : null;
		if ( Env( "WEAPONS_ARMS" ) is { } armsOf && game == "tpp" ) return Arms( game, catalog, tables, packages, variations, Read, armsOf );
		if ( Env( "WEAPONS_ARMSCLIPS" ) is { } clipsOf ) return ArmsClips( game, packages, variations, Read, clipsOf );
		if ( Env( "WEAPONS_BELT" ) is { } beltOf ) return Belts( game, catalog, packages, beltOf );
		if ( Env( "WEAPONS_GUNBONES" ) is { } bonesOf && game == "tpp" ) return GunBones( game, catalog, packages, variations, Read, bonesOf );
		if ( Env( "WEAPONS_ARMSEVENTS" ) is { } eventsOf && game == "tpp" ) return ArmsEvents( game, eventsOf, Read );
		if ( Env( "WEAPONS_GUNMOTION" ) is { } motionOf && game == "tpp" ) return GunMotionOf( game, catalog, tables, packages, variations, Read, motionOf );
		FoxDataNames partsNames = null;
		if ( game == "gz" ) { partsNames = new FoxDataNames(); partsNames.AddKnownPaths( index, packages ); }
		var modelNames = FmdlNames.CreateDefault();
		var library = new TextureLibrary( index, packages );
		var renders = ( Env( "WEAPONS_RENDER" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries );
		string outDir = Env( "WEAPONS_OUT" );
		int paintIndex = int.TryParse( Env( "WEAPONS_PAINT" ), out int n ) ? n : -1;

		if ( Env( "WEAPONS_SHOW" ) is { } show )
		{
			var recipe = catalog.Recipes.FirstOrDefault( r => Matches( r, show ) );
			if ( recipe == null ) Console.WriteLine( $"{game}: weapons: nothing matches \"{show}\"" );
			else Show( game, WeaponAssembly.Build( recipe, packages, modelNames, variations, paints, partsNames ) );
		}

		if ( Env( "WEAPONS" ) != "1" && renders.Length == 0 ) return 0;
		watch.Restart();
		int failures = suppressorFaults, problems = 0, noMuzzle = 0, painted = 0;
		var counts = new ConcurrentDictionary<string, int>();
		var results = new WeaponGeometry[catalog.Recipes.Count];
		var errors = new string[catalog.Recipes.Count];
		var hulls = new PropPhysics[catalog.Recipes.Count];
		Parallel.For( 0, catalog.Recipes.Count, i =>
		{
			var recipe = catalog.Recipes[i];
			if ( Env( "WEAPONS" ) != "1" && !renders.Any( r => Matches( recipe, r ) ) ) return;
			// (an item the game has no model for, a stealth camo or a drug: the mount builds none either)
			if ( recipe.Parts.Count == 0 || recipe.ModelOf != null ) return;
			try
			{
				results[i] = WeaponAssembly.Build( recipe, packages, modelNames, variations, paints, partsNames );
				hulls[i] = PropPhysics.Build( results[i].Geometry, recipe.Id );
			}
			catch ( Exception e )
			{
				errors[i] = $"{recipe.Id}: {e.GetType().Name}: {e.Message}";
			}
		} );
		for ( int i = 0; i < results.Length; i++ )
		{
			if ( errors[i] != null ) { failures++; Console.WriteLine( $"{game}: weapons: ! {errors[i]}" ); continue; }
			var weapon = results[i];
			if ( weapon == null ) continue;
			if ( weapon.Geometry.Batches.Count == 0 ) { failures++; Console.WriteLine( $"{game}: weapons: ! {weapon.Recipe.Id}: nothing drawn: {string.Join( "; ", weapon.Problems )}" ); continue; }
			if ( weapon.Problems.Count > 0 )
			{
				problems++;
				if ( problems <= 40 ) Console.WriteLine( $"{game}: weapons: {weapon.Recipe.Id}: {string.Join( "; ", weapon.Problems )}" );
			}
			if ( weapon.Muzzle?.ConnectPoint == null ) noMuzzle++;
			if ( weapon.Paints.Count > 0 ) painted++;
			foreach ( var effect in weapon.Effects ) counts.AddOrUpdate( $"{effect.Name} = {Path.GetFileNameWithoutExtension( effect.Effect )} at {effect.Point}", 1, ( _, c ) => c + 1 );

			if ( outDir != null && renders.Any( r => Matches( weapon.Recipe, r ) ) )
			{
				var geometry = weapon.Geometry;
				if ( paintIndex >= 0 && paintIndex < weapon.Paints.Count )
				{
					// Draw the paint: the group's swaps on copies of the surfaces
					foreach ( var swap in weapon.Paints[paintIndex].Swaps )
					{
						var batch = geometry.Batches[swap.Batch];
						var surface = batch.Surface.Copy();
						surface.Overrides = surface.Overrides == null ? new Dictionary<string, FtexSource>() : new Dictionary<string, FtexSource>( surface.Overrides );
						surface.Overrides[swap.Role] = swap.Source;
						batch.Surface = surface;
					}
				}
				string stem = Path.GetFileName( weapon.Recipe.Id ) + ( paintIndex >= 0 ? $"_p{paintIndex}" : "" );
				PropProbe.Export( stem, weapon.Recipe.Id, geometry, b => weapon.BatchPackages[b], library, outDir );
				File.WriteAllLines( Path.Combine( outDir, stem + ".points.txt" ), weapon.Points.Values.Select( p =>
					string.Format( System.Globalization.CultureInfo.InvariantCulture, "{0} {1} {2} {3}", p.Name, p.Position.X, p.Position.Y, p.Position.Z ) ) );
				Console.WriteLine( $"{game}: weapons: wrote {stem}.obj ({weapon.Recipe.Id})" );
			}
		}
		if ( Env( "WEAPONS_HIDDEN" ) == "1" ) HiddenCensus( game, results );
		PhysicsCensus( game, results, hulls );
		Console.WriteLine( $"{game}: weapons: built {results.Count( r => r != null )} in {watch.ElapsedMilliseconds} ms: {failures} failed, {problems} with problems, "
			+ $"{noMuzzle} without a muzzle point, {painted} with paints" );
		foreach ( var pair in counts.OrderByDescending( p => p.Value ).Take( 30 ) ) Console.WriteLine( $"{game}: weapons: effect {pair.Value,4}  {pair.Key}" );
		return failures;
	}

	/// <summary>Collision per weapon: pieces, hull points and mass; the ones without a solid hull listed.</summary>
	static void PhysicsCensus( string game, WeaponGeometry[] results, PropPhysics[] hulls )
	{
		int none = 0, slabs = 0, sliced = 0, solid = 0;
		for ( int i = 0; i < results.Length; i++ )
		{
			if ( results[i] == null || hulls[i] == null ) continue;
			var physics = hulls[i];
			var size = results[i].Geometry.Max - results[i].Geometry.Min;
			string kind = physics.Pieces.Count == 0 ? "none" : physics.Sliced ? "sliced" : physics.HullVolume > 0 ? "hull" : "slab";
			if ( kind == "none" ) none++; else if ( kind == "sliced" ) sliced++; else if ( kind == "slab" ) slabs++; else solid++;
			if ( kind != "hull" || Env( "WEAPONS_PHYSICS" ) == "1" )
				Console.WriteLine( $"{game}: weapons: physics {results[i].Recipe.Id}: {kind}, {physics.Pieces.Count} pieces ({string.Join( ",", physics.Pieces.Select( p => p.Count ) )} points), "
					+ $"{physics.HullVolume * 1e6:0} cm3, {physics.Mass:0.##} kg, surface {physics.Surface}, size {size}, solid points {results[i].Geometry.SolidPoints.Count}" );
		}
		Console.WriteLine( $"{game}: weapons: physics: {solid} hulls, {slabs} slabs, {sliced} sliced, {none} without" );
	}

	static List<(string Name, string Variation)> paints;

	/// <summary>
	/// WEAPONS_HIDDEN=1: every mesh group a part's model hides by default, by name hash and slot: how many built weapons
	/// have it, its box (Fox space), and how many of those also carry each other slot, to tell which part shows it.
	/// </summary>
	static void HiddenCensus( string game, WeaponGeometry[] results )
	{
		var stats = new Dictionary<string, (int Count, Dictionary<WeaponSlot, int> With, string Example)>();
		foreach ( var weapon in results )
		{
			if ( weapon == null || !weapon.Recipe.Customised ) continue;
			var slots = weapon.Pieces.Select( p => p.Part.Slot ).ToHashSet();
			foreach ( var piece in weapon.Pieces )
				foreach ( var group in piece.File.MeshGroups.Where( g => g.Invisible ) )
				{
					string key = $"{piece.Part.Slot} {group.NameHash:x12} {group.Name}";
					if ( !stats.TryGetValue( key, out var entry ) ) entry = (0, new Dictionary<WeaponSlot, int>(), Path.GetFileNameWithoutExtension( piece.Model ));
					entry.Count++;
					foreach ( var slot in slots ) entry.With[slot] = entry.With.GetValueOrDefault( slot ) + 1;
					stats[key] = entry;
				}
		}
		// The names found for the hashes (by trying likely words with "MESH_" and "_IV" round them)
		var known = new[] { "MESH_RAIL_IV", "MESH_RAIL_SHORT_IV", "MESH_RAIL_LONG_IV", "MESH_RAIL_OPTION_IV", "MESH_IRON_SIGHT_IV", "MESH_GRIP_IV", "MESH_AMMO_IV",
			"MESH_HANDGUARD_IV", "MESH_DOT_IV", "MESH_SHIELD_IV", "MESH_OPEN_IV", "MESH_SELECTOR_IV" };
		var targets = new HashSet<ulong>( stats.Keys.Select( k => Convert.ToUInt64( k.Split( ' ' )[1], 16 ) & 0xffffffffffffUL ) );
		foreach ( var name in known )
			Console.WriteLine( $"{game}: weapons: hidden name: {FmdlNames.Hash( name ) & 0xffffffffffffUL:x12} = {name}{( targets.Contains( FmdlNames.Hash( name ) & 0xffffffffffffUL ) ? "" : " (not seen)" )}" );
		Console.WriteLine( $"{game}: weapons: hidden: root check {FmdlNames.Hash( "MESH_ROOT" ) & 0xffffffffffff:x12}" );
		foreach ( var pair in stats.OrderBy( p => p.Key ) )
			Console.WriteLine( $"{game}: weapons: hidden {pair.Key}: {pair.Value.Count} (e.g. {pair.Value.Example}); with "
				+ string.Join( ", ", pair.Value.With.Where( w => w.Key != WeaponSlot.Receiver ).OrderBy( w => w.Key ).Select( w => $"{w.Key} {w.Value}" ) ) );
	}

	static void Show( string game, WeaponGeometry weapon )
	{
		var r = weapon.Recipe;
		Console.WriteLine( $"{game}: weapons: {r.Id} \"{r.Title}\" ({r.Group}) {r.Source} {r.WeaponId}" );
		foreach ( var piece in weapon.Pieces )
		{
			Console.WriteLine( $"{game}: weapons:   {piece}  at {piece.Position} turn {piece.Rotation}  [{piece.Package?.Label}] batches {piece.FirstBatch}-{piece.EndBatch}"
				+ $"  variation {piece.Variation?.Variation?.Path ?? "-"} ({piece.Variation?.Textures.Count ?? 0} swaps)" );
			foreach ( var point in piece.Points.Values ) Console.WriteLine( $"{game}: weapons:     {point.ConnectPoint} {point.Position}" );
		}
		foreach ( var point in weapon.Points.Values.OrderBy( p => p.Name ) ) Console.WriteLine( $"{game}: weapons:   point {point}" );
		foreach ( var effect in weapon.Effects ) Console.WriteLine( $"{game}: weapons:   effect {effect} ({effect.Slot})" );
		foreach ( var paint in weapon.Paints.Take( 5 ) ) Console.WriteLine( $"{game}: weapons:   paint {paint}" );
		Console.WriteLine( $"{game}: weapons:   {weapon.Paints.Count} paints; size {weapon.Geometry.Max - weapon.Geometry.Min}, {weapon.Geometry.TriangleCount} triangles" );
		foreach ( var problem in weapon.Problems ) Console.WriteLine( $"{game}: weapons:   problem: {problem}" );
	}
}
