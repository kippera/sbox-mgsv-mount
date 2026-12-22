using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>The clips a gun family's arms play, by name (<see cref="PlayerArms.Pick"/>), and their archive.</summary>
	public sealed class PlayerArmPicks
	{
		public string Archive;
		public MtarFile File;
		public string Fire;

		/// <summary>The reload as the pieces it plays in, one after another (most have one).</summary>
		public readonly List<string> Reload = new List<string>();

		/// <summary>The reload from an empty magazine when the family has one apart from <see cref="Reload"/> (<c>_s_fre_emp_rld</c>); else empty.</summary>
		public readonly List<string> ReloadEmpty = new List<string>();

		/// <summary>A clip's index in <see cref="File"/>, or -1. A name "#&lt;hex&gt;" is a clip known only by its path hash (<see cref="PlayerArms.UnnamedReloads"/>).</summary>
		public int Find( string name )
		{
			if ( name.StartsWith( '#' ) )
			{
				if ( !ulong.TryParse( name.AsSpan( 1 ), System.Globalization.NumberStyles.HexNumber, null, out ulong hash ) ) return -1;
				return File.Entries.FindIndex( e => e.PathHash == hash );
			}
			return File.IndexOf( MtarFile.HashClipPath( PlayerArms.ClipPath( name ), false ), false );
		}

		/// <summary>
		/// Where a clip's left hand takes the magazine out and puts it back (<see cref="PlayerArms.MagazineEvent"/>'s first and
		/// last frames), or null when it doesn't (fewer than two).
		/// </summary>
		public (int Out, int In)? MagazineFrames( string name )
		{
			int index = Find( name );
			if ( index < 0 ) return null;
			foreach ( var unit in MotionEvents.Read( File.Data, File.Entries[index].EventsOffset ) )
			{
				if ( unit.Name != PlayerArms.MagazineEvent ) continue;
				var frames = unit.Sections.Select( x => x.Start ).Where( x => x >= 0 ).OrderBy( x => x ).ToList();
				if ( frames.Count >= 2 && frames[^1] > frames[0] ) return (frames[0], frames[^1]);
			}
			return null;
		}

		/// <summary>A clip's length in frames (as decoded: frames 0 to the count less one).</summary>
		public int Frames( string name ) => Find( name ) is int index and >= 0 ? File.ReadClip( index ).FrameCount : 0;
	}

	/// <summary>The player's clips for one gun family, decoded for Snake (<see cref="PlayerArms.Clips"/>).</summary>
	public sealed class PlayerArmClips
	{
		/// <summary>The family's archive ("/Assets/tpp/motion/mtar/player2/Receiver/pl_rcvr_ar00.mtar").</summary>
		public string Archive;

		/// <summary>A shot (the recoil, and the bolt or pump of a gun that cycles by hand); its first frame is the aim.</summary>
		public AnimationClip Fire;

		/// <summary>The reload, one clip or the game's pieces of one played in a row; null when the family has none.</summary>
		public AnimationClip Reload;

		/// <summary>The reload from an empty magazine, when the family has its own (the slide let go, the bolt worked); else null.</summary>
		public AnimationClip ReloadEmpty;

		public IEnumerable<AnimationClip> All => new[] { Fire, Reload, ReloadEmpty }.Where( c => c != null );
	}

	/// <summary>
	/// Snake's own arms for first person (stage 5c): The Phantom Pain's first-person aim shows the player's full-body
	/// clips with the camera at his eyes, so the view keeps only his arms and hands (<see cref="KeepArms"/>) and plays his
	/// clips for the gun held, each placed so his eyes are at the origin looking down +X along the barrel
	/// (<see cref="ViewPlace"/>). The clips are each gun family's own: the receiver's model code names a player archive,
	/// /Assets/tpp/motion/mtar/player2/Receiver/pl_rcvr_&lt;family&gt;.mtar (ar00, hg01, sr02 ...), holding its shot
	/// (snap&lt;family&gt;_s_fre: the recoil; _s_fre2 also works a bolt or pump) and its reload (_s_fre_rld, or the game's
	/// pieces of one: start, a round at a time, end). A few families borrow another's clips, as their archives do.
	/// </summary>
	public static class PlayerArms
	{
		public const string Body = "/Assets/tpp/chara/sna/Scenes/sna0_main0_def.fmdl";
		public const string BionicArm = "/Assets/tpp/chara/sna/Scenes/sna0_arm0_cov.fmdl";
		public const string Rig = "/Assets/tpp/rig/frig/human_finger.frig";
		const string Archives = "/Assets/tpp/motion/mtar/player2/Receiver/pl_rcvr_";
		const string Clips_ = "/Assets/tpp/motion/SI_game/fani/bodies/snap/";

		public const string RightHand = "SKL_023_RHAND";

		/// <summary>The left hand: it takes the magazine out on a reload.</summary>
		public const string LeftHand = "SKL_013_LHAND";

		/// <summary>
		/// The motion event (StrCode32; its name isn't known) a reload clip carries twice: where the left hand takes the
		/// magazine out and where it puts it back (rifle 20 and 61 of 180 frames, handgun 11 and 45 of 105, machine gun
		/// 100 and 140 of 280); a shotgun's shell-by-shell pieces carry it once, at each shell.
		/// </summary>
		public const uint MagazineEvent = 0xec0ddeb1;

		/// <summary>
		/// Whether a family's reload takes the magazine out in the hand: not the launchers (their reload loads a fresh
		/// round from behind; the one drawn in the tube never comes out).
		/// </summary>
		/// <summary>A rocket launcher's round leaves the tube with the shot and comes back with the reload (the ms families).</summary>
		public static bool SpendsRound( string family ) => family is not null && family.StartsWith( "ms", StringComparison.OrdinalIgnoreCase );

		public static bool HandsMagazineOut( string family ) => family is not null && !family.StartsWith( "ms", StringComparison.OrdinalIgnoreCase );

		/// <summary>
		/// The hand's place in the gun's own space (the gun on the right hand at <paramref name="grip"/>) on each frame of
		/// <paramref name="clip"/>: where a magazine it holds goes.
		/// </summary>
		public static BoneTransform[] HandInGun( CharacterGeometry geometry, AnimationClip clip, BoneTransform grip, string hand = LeftHand )
		{
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
			int right = geometry.FindBone( RightHand ), held = geometry.FindBone( hand );
			if ( right < 0 || held < 0 ) return null;
			var result = new BoneTransform[pose.FrameCount];
			for ( int f = 0; f < result.Length; f++ )
			{
				var model = pose.Model( f );
				result[f] = Inverse( model[right].Then( grip ) ).Then( model[held] );
			}
			return result;
		}
		static readonly string[] ArmRoots = { "SKL_011_LUARM", "SKL_021_RUARM" };
		static readonly string[] Forearms = { "SKL_012_LFARM", "SKL_022_RFARM" };
		static readonly string[] Eyes = { "SKL_430_EYEL", "SKL_431_EYER" };

		/// <summary>
		/// The gun's place on the right hand: the soldiers' grip (SoldierArms.HandOffset and HandRotation, measured on the
		/// same skeleton): 3.15 in along the hand, barrel along the hand's -Y, top along its +X.
		/// </summary>
		public static readonly BoneTransform GunInHand = new BoneTransform( new Vector3( 0, -3.15f, 0 ), Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new Matrix4x4(
			0, -1, 0, 0,
			0, 0, -1, 0,
			1, 0, 0, 0,
			0, 0, 0, 1 ) ) ) );

		/// <summary>Where the eyes are from the head bone in Snake's bind pose (s&amp;box inches), when the eye bones are missing.</summary>
		static readonly Vector3 EyeFromHead = new Vector3( 4.17f, 0, 3.43f );

		/// <summary>Families whose archives hold another family's clips for some moves, tried after their own.</summary>
		/// <summary>
		/// Reloads in clips no known name hashes to, by path hash: start, one round, end. The Wu revolvers (hg06) have
		/// only their shot named; the rest of their archive is clips shared with hg02's (the same hashes in both, so their
		/// names don't carry the family), two sets of start, round and end, each in a stance of its own. This set holds
		/// the gun as the aim does (the left hand within 3 in of it, against 18 in for the other); its stance is moved,
		/// which the per-clip placement at the eyes takes out. Pieces told apart by their events (the start's 107b3aaa at
		/// frame 0, as hg02's named start has) and put in order by where one's last pose meets the next's first.
		/// </summary>
		public static readonly Dictionary<string, ulong[]> UnnamedReloads = new Dictionary<string, ulong[]>( StringComparer.OrdinalIgnoreCase )
		{
			["hg06"] = new[] { 0xfc52593dc2b4789dUL, 0xfc52d7357da28339UL, 0xfc51a0b94a4774a5UL },
		};

		static readonly Dictionary<string, string> Borrowed = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["ar03"] = "ar00", ["sr00"] = "ar00", ["sr03"] = "ar01", ["sg04"] = "ar01", ["hg10"] = "hg00", ["ms01"] = "ms04",
		};

		/// <summary>Snake's body and bionic arm: no head (the view never shows it).</summary>
		public static CharacterRecipe Recipe()
		{
			var recipe = new CharacterRecipe { Id = "player/snake_arms", Title = "Snake's arms", Group = "Player" };
			recipe.Models.Add( Body );
			recipe.Models.Add( BionicArm );
			return recipe;
		}

		/// <summary>The gun family of a weapon: its receiver model's code ("hg00" of hg00_main0_def.parts); null when none.</summary>
		public static string Family( WeaponRecipe weapon )
		{
			var receiver = weapon?.Parts.FirstOrDefault( p => p.Slot == WeaponSlot.Receiver )?.Parts;
			if ( string.IsNullOrEmpty( receiver ) ) return null;
			string name = System.IO.Path.GetFileNameWithoutExtension( receiver );
			int cut = name.IndexOf( '_' );
			string code = cut > 0 ? name.Substring( 0, cut ) : name;
			return code.Length == 4 && char.IsLetter( code[0] ) && char.IsLetter( code[1] ) && char.IsDigit( code[2] ) && char.IsDigit( code[3] ) ? code.ToLowerInvariant() : null;
		}

		/// <summary>
		/// Families with no clips of Snake's of their own, and the family whose clips they use: the standalone grenade
		/// launchers built on the underbarrel ones (ss00 on gl00, ss01 on gl04), and guns whose own gun clips are another's
		/// (sr06 sr04's, sr07 sr02's, hg12 hg01's, gl05 gl00's), the training rifle (an ar01) and Skull Face's pistol.
		/// </summary>
		public static readonly IReadOnlyDictionary<string, string> StandIns = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["ss00"] = "gl00", ["ss01"] = "gl04", ["sr06"] = "sr04", ["sr07"] = "sr02", ["hg12"] = "hg01", ["gl05"] = "gl00", ["ar99"] = "ar01", ["hg05"] = "hg00",
		};

		/// <summary>The family whose clips of Snake's a family plays: its own, or its stand-in's when it has none (<see cref="StandIns"/>).</summary>
		public static string ClipFamily( string family, Func<string, bool> exists )
		{
			if ( family == null ) return null;
			if ( OwnArchive( family, exists ) != null ) return family;
			return StandIns.TryGetValue( family, out var other ) && OwnArchive( other, exists ) != null ? other : family;
		}

		/// <summary>The family's archive, as the game names it (sg03's is sg03_v00), else its stand-in's; null when neither has one.</summary>
		public static string ArchiveFor( string family, Func<string, bool> exists ) => OwnArchive( ClipFamily( family, exists ), exists );

		static string OwnArchive( string family, Func<string, bool> exists )
		{
			if ( family == null ) return null;
			foreach ( var path in new[] { $"{Archives}{family}.mtar", $"{Archives}{family}_v00.mtar" } )
				if ( exists( path ) ) return path;
			return null;
		}

		public static string ClipPath( string name )
		{
			int cut = name.IndexOf( '_' );
			return Clips_ + ( cut > 0 ? name.Substring( 0, cut ) : name ) + "/" + name;
		}

		/// <summary>
		/// The family's shot and reload decoded for <paramref name="geometry"/> (Snake), named "fire" and "reload"; null when
		/// it has no archive or no shot. <paramref name="cocking"/> picks the shot that also works the bolt or pump.
		/// </summary>
		/// <summary>
		/// The clips a family plays, by name, from its archive (<see cref="ArchiveFor"/>): the shot, and the reload as the
		/// pieces it is played in (one for most). Null when there's no archive or no shot.
		/// </summary>
		public static PlayerArmPicks Pick( string family, bool cocking, Func<string, byte[]> read )
		{
			family = ClipFamily( family, p => read( p ) != null );
			string path = ArchiveFor( family, p => read( p ) != null );
			if ( path == null ) return null;
			var archive = MtarFile.Read( read( path ) );
			var prefixes = new List<string> { "snap" + family };
			if ( Borrowed.TryGetValue( family, out var other ) ) prefixes.Add( "snap" + other );

			int Find( string name ) => archive.IndexOf( MtarFile.HashClipPath( ClipPath( name ), false ), false );
			string First( params string[] patterns )
			{
				foreach ( var pattern in patterns )
					foreach ( var prefix in prefixes )
						if ( Find( prefix + pattern ) >= 0 ) return prefix + pattern;
				return null;
			}

			var picks = new PlayerArmPicks { Archive = path, File = archive };
			picks.Fire = ( cocking ? First( "_s_fre2", "_1_s_fre2" ) : null )
				?? First( "_s_fre", "_aw1_s_fre", "_aw0_s_fre", "_1_s_fre", "_s_fre1", "_1_s_fre1", "_s_fre2" );
			if ( picks.Fire == null ) return null;
			string reload = First( "_s_fre_rld", "_aw0_s_fre_rld", "_s_fre_emp_rld", "_1_s_fre_emp_rld", "_s_fre_rld_mag" );
			if ( reload != null )
			{
				picks.Reload.Add( reload );
				// A reload that goes on in numbered pieces (gl04's: a 6-frame start, then _2 and _3)
				if ( reload.EndsWith( "_s_fre_rld" ) )
					for ( int n = 2; n <= 6 && First( $"_s_fre_rld_{n}" ) is { } next; n++ ) picks.Reload.Add( next );
				if ( First( "_s_fre_emp_rld", "_1_s_fre_emp_rld" ) is { } empty && empty != reload ) picks.ReloadEmpty.Add( empty );
			}
			else
			{
				// The game's reload in pieces: a start, a round at a time, an end
				foreach ( var pieces in new[] { new[] { "_s_fre_rld_st", "_s_fre_rld_lp", "_s_fre_rld_ed" }, new[] { "_s_fre_rld_1", "_s_fre_rld_2", "_s_fre_rld_3", "_s_fre_rld_4" }, new[] { "_s_fre_rld_lp" }, new[] { "_s_fre_rld_2" } } )
				{
					var names = pieces.Select( p => First( p ) ).Where( n => n != null ).ToList();
					if ( names.Count == 0 ) continue;
					picks.Reload.AddRange( names );
					break;
				}
				// A variant's own reload (sm02's), after the pieces: sg03's is one shell of its variant
				if ( picks.Reload.Count == 0 && First( "_1_s_fre_rld" ) is { } variant ) picks.Reload.Add( variant );
				if ( picks.Reload.Count == 0 && UnnamedReloads.TryGetValue( family, out var hashes ) )
					foreach ( ulong hash in hashes )
						if ( picks.Find( $"#{hash:x16}" ) >= 0 ) picks.Reload.Add( $"#{hash:x16}" );
			}
			return picks;
		}

		/// <summary>
		/// The family's clips (<see cref="Pick"/>) decoded for Snake (<paramref name="geometry"/>): the shot and the reload,
		/// its pieces one after another. Null when there's no archive or no shot.
		/// </summary>
		public static PlayerArmClips Clips( string family, bool cocking, Func<string, byte[]> read, CharacterGeometry geometry, List<string> problems )
		{
			var picks = Pick( family, cocking, read );
			if ( picks == null ) { problems?.Add( $"{family}: no archive or no shot" ); return null; }
			var rig = FoxRig.Read( read( Rig ) ?? throw new System.IO.InvalidDataException( $"rig {Rig} missing" ) );
			AnimationClip Decode( string name, string role )
			{
				var clip = MotionDecoder.Decode( picks.File.ReadClip( picks.Find( name ) ), rig, geometry, picks.Archive + "#" + name );
				if ( clip == null ) { problems?.Add( $"{name} drives none of Snake's bones" ); return null; }
				clip.Name = role;
				clip.Looping = false;
				return clip;
			}

			var result = new PlayerArmClips { Archive = picks.Archive };
			result.Fire = Decode( picks.Fire, "fire" );
			if ( result.Fire == null ) return null;
			var decoded = picks.Reload.Select( n => Decode( n, "reload" ) ).Where( c => c != null ).ToList();
			if ( decoded.Count > 0 )
			{
				result.Reload = decoded[0];
				for ( int i = 1; i < decoded.Count; i++ ) result.Reload = Append( result.Reload, decoded[i] );
				result.Reload.Source = picks.Archive + "#" + string.Join( "+", picks.Reload );
			}
			if ( picks.ReloadEmpty.Count > 0 ) result.ReloadEmpty = Decode( picks.ReloadEmpty[0], GunMotion.ReloadEmpty );
			return result;
		}

		/// <summary>One clip after another, as one: each bone's samples in a row (a bone one clip leaves still keeps its last place).</summary>
		public static AnimationClip Append( AnimationClip first, AnimationClip second )
		{
			var result = new AnimationClip { Name = first.Name, Source = first.Source, FrameRate = first.FrameRate, FrameCount = first.FrameCount + second.FrameCount };
			foreach ( var hash in first.Tracks.Keys.Union( second.Tracks.Keys ) )
			{
				first.Tracks.TryGetValue( hash, out var a );
				second.Tracks.TryGetValue( hash, out var b );
				var track = new AnimationTrack { BoneHash = hash, BoneName = a?.BoneName ?? b?.BoneName };
				track.Rotations = Join( a?.Rotations, first.FrameCount, b?.Rotations, second.FrameCount );
				track.Positions = Join( a?.Positions, first.FrameCount, b?.Positions, second.FrameCount );
				result.Tracks[hash] = track;
			}
			return result;
		}

		static T[] Join<T>( T[] a, int aFrames, T[] b, int bFrames )
		{
			if ( ( a == null || a.Length == 0 ) && ( b == null || b.Length == 0 ) ) return null;
			var result = new T[aFrames + bFrames];
			for ( int f = 0; f < aFrames; f++ ) result[f] = a is { Length: > 0 } ? a[Math.Min( f, a.Length - 1 )] : b[0];
			for ( int f = 0; f < bFrames; f++ ) result[aFrames + f] = b is { Length: > 0 } ? b[Math.Min( f, b.Length - 1 )] : a[a.Length - 1];
			return result;
		}

		/// <summary>The bones of the arms: both upper arms and everything below them (hands, fingers, the bionic arm's own).</summary>
		public static bool[] ArmBones( CharacterGeometry geometry )
		{
			var arm = new bool[geometry.Bones.Count];
			foreach ( var name in ArmRoots )
			{
				int root = geometry.FindBone( name );
				if ( root >= 0 ) arm[root] = true;
			}
			// Parents come before children
			for ( int b = 0; b < arm.Length; b++ )
				if ( geometry.Bones[b].Parent >= 0 && arm[geometry.Bones[b].Parent] ) arm[b] = true;
			return arm;
		}

		/// <summary>
		/// How much of each upper arm stays, from the elbow up: the view is moved forward of the eyes (the hands sit in view,
		/// not under the chin), which brings the shoulders up to the camera, so they go.
		/// </summary>
		const float UpperArmKept = 0.15f;

		/// <summary>
		/// Drops every triangle that isn't mostly forearm and hand, or the lower part of an upper arm
		/// (<paramref name="upperKept"/> of it from the elbow; by default <see cref="UpperArmKept"/>), and every mesh left
		/// without one. Returns the triangles kept.
		/// </summary>
		public static int KeepArms( CharacterGeometry geometry, float upperKept = UpperArmKept )
		{
			var arm = ArmBones( geometry );
			// The upper arms, shoulder to elbow (bind positions), and every bone that moves with one but not with the forearm (twist helpers)
			var upperBones = new int[geometry.Bones.Count];
			for ( int b = 0; b < upperBones.Length; b++ ) upperBones[b] = -1;
			var uppers = new List<(int Bone, Vector3 Shoulder, Vector3 Elbow)>();
			for ( int side = 0; side < ArmRoots.Length; side++ )
			{
				int upper = geometry.FindBone( ArmRoots[side] ), elbow = geometry.FindBone( Forearms[side] );
				if ( upper < 0 || elbow < 0 ) continue;
				uppers.Add( (upper, geometry.Bones[upper].Position, geometry.Bones[elbow].Position) );
				upperBones[upper] = uppers.Count - 1;
			}
			for ( int b = 0; b < upperBones.Length; b++ )
			{
				int parent = geometry.Bones[b].Parent;
				if ( upperBones[b] < 0 && parent >= 0 && upperBones[parent] >= 0 && !Forearms.Contains( geometry.Bones[b].Name ) ) upperBones[b] = upperBones[parent];
			}
			int kept = 0;
			foreach ( var batch in geometry.Batches )
			{
				var indices = batch.Mesh.Indices;
				var before = EdgeCounts( batch.Mesh, indices );
				var keep = new List<int>( indices.Count );
				for ( int t = 0; t + 2 < indices.Count; t += 3 )
				{
					if ( !OnArm( batch, indices[t], arm, upperBones, uppers, upperKept ) || !OnArm( batch, indices[t + 1], arm, upperBones, uppers, upperKept ) || !OnArm( batch, indices[t + 2], arm, upperBones, uppers, upperKept ) ) continue;
					keep.Add( indices[t] );
					keep.Add( indices[t + 1] );
					keep.Add( indices[t + 2] );
				}
				indices.Clear();
				indices.AddRange( keep );
				kept += keep.Count / 3;
				CapCuts( batch, before, uppers, upperKept );
			}
			geometry.Batches.RemoveAll( b => b.Mesh.Indices.Count == 0 );
			return kept;
		}

		/// <summary>A vertex position as a key, so edges split along texture seams count as one.</summary>
		static (int, int, int) Weld( Vector3 v ) => ((int)MathF.Round( v.X * 20 ), (int)MathF.Round( v.Y * 20 ), (int)MathF.Round( v.Z * 20 ));

		static ((int, int, int), (int, int, int)) EdgeKey( PropBatch mesh, int a, int b )
		{
			var ka = Weld( mesh.Positions[a] );
			var kb = Weld( mesh.Positions[b] );
			return ka.CompareTo( kb ) <= 0 ? (ka, kb) : (kb, ka);
		}

		static Dictionary<((int, int, int), (int, int, int)), int> EdgeCounts( PropBatch mesh, List<int> indices )
		{
			var counts = new Dictionary<((int, int, int), (int, int, int)), int>();
			for ( int t = 0; t + 2 < indices.Count; t += 3 )
				for ( int e = 0; e < 3; e++ )
				{
					var key = EdgeKey( mesh, indices[t + e], indices[t + ( e + 1 ) % 3] );
					counts[key] = counts.GetValueOrDefault( key ) + 1;
				}
			return counts;
		}

		/// <summary>
		/// Closes where <see cref="KeepArms"/> cut an upper arm: the open sleeve faced the camera when the elbow comes close
		/// (a machine gun's left arm). Each cut edge (one the dropped triangles shared) is fanned to a point a little past
		/// the cut's middle toward the shoulder, a rounded end weighted like the ring around it.
		/// </summary>
		static void CapCuts( CharacterBatch batch, Dictionary<((int, int, int), (int, int, int)), int> before, List<(int Bone, Vector3 Shoulder, Vector3 Elbow)> uppers, float upperKept )
		{
			var mesh = batch.Mesh;
			var indices = mesh.Indices;
			var after = EdgeCounts( mesh, indices );
			var cuts = new List<(int A, int B)>[uppers.Count];
			for ( int t = 0; t + 2 < indices.Count; t += 3 )
				for ( int e = 0; e < 3; e++ )
				{
					int a = indices[t + e], b = indices[t + ( e + 1 ) % 3];
					var key = EdgeKey( mesh, a, b );
					if ( after[key] != 1 || before.GetValueOrDefault( key ) < 2 ) continue;
					// Which upper arm's cut: both ends near where it is cut
					for ( int u = 0; u < uppers.Count; u++ )
					{
						if ( !NearCut( mesh.Positions[a], uppers[u], upperKept ) || !NearCut( mesh.Positions[b], uppers[u], upperKept ) ) continue;
						( cuts[u] ??= new List<(int, int)>() ).Add( (a, b) );
						break;
					}
				}
			for ( int u = 0; u < uppers.Count; u++ )
			{
				if ( cuts[u] is not { Count: >= 3 } edges ) continue;
				var ring = edges.SelectMany( e => new[] { e.A, e.B } ).Distinct().ToList();
				var middle = ring.Aggregate( Vector3.Zero, ( s, v ) => s + mesh.Positions[v] ) / ring.Count;
				float radius = ring.Average( v => Vector3.Distance( mesh.Positions[v], middle ) );
				var up = Vector3.Normalize( uppers[u].Shoulder - uppers[u].Elbow );
				var tip = middle + up * radius * 0.6f;

				// The tip: weighted as the ring is on average, its strongest four bones
				var weights = new Dictionary<int, float>();
				foreach ( int v in ring )
					for ( int k = 0; k < 4; k++ )
						if ( batch.Weights[v * 4 + k] > 0 ) weights[batch.Bones[v * 4 + k]] = weights.GetValueOrDefault( batch.Bones[v * 4 + k] ) + batch.Weights[v * 4 + k];
				var strongest = weights.OrderByDescending( w => w.Value ).Take( 4 ).ToList();
				float total = strongest.Sum( w => w.Value );
				int first = ring[0];
				int at = mesh.Positions.Count;
				mesh.Positions.Add( tip );
				mesh.Normals.Add( up );
				if ( mesh.Tangents.Count > first ) mesh.Tangents.Add( mesh.Tangents[first] );
				if ( mesh.Uvs.Count > first ) mesh.Uvs.Add( mesh.Uvs[first] );
				if ( mesh.Uvs2.Count > first ) mesh.Uvs2.Add( mesh.Uvs2[first] );
				mesh.Bones?.Add( mesh.Bones[first] );
				mesh.Groups?.Add( mesh.Groups[first] );
				for ( int k = 0; k < 4; k++ )
				{
					batch.Bones.Add( k < strongest.Count ? strongest[k].Key : 0 );
					batch.Weights.Add( k < strongest.Count && total > 0 ? strongest[k].Value / total : 0 );
				}
				// Each edge the other way round from its triangle, so the cap faces out as the sleeve does
				foreach ( var (a, b) in edges )
				{
					indices.Add( b );
					indices.Add( a );
					indices.Add( at );
				}
			}
		}

		/// <summary>Whether a point is at an upper arm's cut (<paramref name="upperKept"/> of it from the elbow) and near the arm.</summary>
		static bool NearCut( Vector3 at, (int Bone, Vector3 Shoulder, Vector3 Elbow) u, float upperKept )
		{
			var along = u.Elbow - u.Shoulder;
			float t = Vector3.Dot( at - u.Shoulder, along ) / Math.Max( along.LengthSquared(), 1e-6f );
			return Math.Abs( t - ( 1 - upperKept ) ) < 0.12f && Vector3.Distance( at, u.Shoulder + along * t ) < along.Length();
		}

		static bool OnArm( CharacterBatch batch, int vertex, bool[] arm, int[] upperBones, List<(int Bone, Vector3 Shoulder, Vector3 Elbow)> uppers, float upperKept )
		{
			float on = 0, upper = 0;
			for ( int k = 0; k < 4; k++ )
			{
				int bone = batch.Bones[vertex * 4 + k];
				if ( bone < 0 || bone >= arm.Length || !arm[bone] ) continue;
				float weight = batch.Weights[vertex * 4 + k];
				on += weight;
				if ( upperBones[bone] >= 0 ) upper += weight;
			}
			if ( on < 0.5f ) return false;
			if ( on - upper >= 0.5f ) return true;
			// Mostly upper arm: only its lower part, toward the elbow
			var at = batch.Mesh.Positions[vertex];
			foreach ( var u in uppers )
			{
				var along = u.Elbow - u.Shoulder;
				float t = Vector3.Dot( at - u.Shoulder, along ) / Math.Max( along.LengthSquared(), 1e-6f );
				if ( t >= 1 - upperKept && Vector3.Distance( at, u.Shoulder + along * Math.Clamp( t, 0, 1 ) ) < along.Length() ) return true;
			}
			return false;
		}

		/// <summary>
		/// Where to put <paramref name="clip"/> (applied to every root bone, s&amp;box space) so its first frame has the eyes at
		/// the origin and the barrel along +X, the body upright. <paramref name="gunInHand"/> is the gun's place on the right
		/// hand (the soldiers' grip); <paramref name="gun"/> is then where the gun is at that frame.
		/// </summary>
		public static BoneTransform ViewPlace( CharacterGeometry geometry, AnimationClip clip, BoneTransform gunInHand, out BoneTransform gun )
		{
			var model = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep ).Model( 0 );
			int hand = geometry.FindBone( RightHand );
			var held = hand >= 0 ? model[hand].Then( gunInHand ) : BoneTransform.Identity;
			var eye = Eye( geometry, model );

			var forward = Vector3.Normalize( held.ApplyDirection( Vector3.UnitX ) );
			var up = Vector3.UnitZ - forward * Vector3.Dot( Vector3.UnitZ, forward );
			up = up.LengthSquared() < 1e-6f ? Vector3.UnitZ : Vector3.Normalize( up );
			var left = Vector3.Cross( up, forward );
			// Row-vector matrices: each row is where an axis goes
			var view = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new Matrix4x4(
				forward.X, forward.Y, forward.Z, 0,
				left.X, left.Y, left.Z, 0,
				up.X, up.Y, up.Z, 0,
				0, 0, 0, 1 ) ) );

			var place = Inverse( new BoneTransform( eye, view ) );
			gun = place.Then( held );
			return place;
		}

		/// <summary>
		/// The Wwise events a clip (its pieces one after another) posts, at 60 frames a second, in time order: Snake's
		/// reload sounds (StrCode32 "sd" events; all in common_bank_01 where checked).
		/// </summary>
		public static (float Seconds, uint Event)[] Sounds( PlayerArmPicks picks, IEnumerable<string> pieces )
		{
			var result = new List<(float, uint)>();
			int start = 0;
			foreach ( var name in pieces )
			{
				int index = name is null ? -1 : picks.Find( name );
				if ( index < 0 ) continue;
				foreach ( var sound in MotionEvents.Sounds( MotionEvents.Read( picks.File.Data, picks.File.Entries[index].EventsOffset ), null ) )
					if ( sound.WwiseEvent != 0 ) result.Add( ( ( start + sound.Frame ) / 60f, sound.WwiseEvent ) );
				start += picks.Frames( name );
			}
			return result.OrderBy( x => x.Item1 ).ToArray();
		}

		/// <summary>
		/// Where to put a clip of <paramref name="family"/> (as <see cref="ViewPlace"/>): by its eyes, as a rule; a reload
		/// from <see cref="UnnamedReloads"/> (a stance of its own) by its gun instead, its first frame's gun where
		/// <paramref name="aim"/>'s is, so it starts and ends without a jump.
		/// </summary>
		public static BoneTransform ClipPlace( CharacterGeometry geometry, string family, AnimationClip clip, AnimationClip aim, BoneTransform gunInHand )
		{
			var place = ViewPlace( geometry, clip, gunInHand, out _ );
			if ( clip == aim || clip.Name != "reload" || family is null || !UnnamedReloads.ContainsKey( family ) ) return place;
			ViewPlace( geometry, aim, gunInHand, out var aimed );
			var model = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep ).Model( 0 );
			int hand = geometry.FindBone( RightHand );
			return hand < 0 ? place : aimed.Then( Inverse( model[hand].Then( gunInHand ) ) );
		}

		/// <summary>
		/// Where the gun rests in view (forward, left, up from the eyes; inches): ahead of the eyes and a little right and
		/// below, so the hands and gun sit in the picture rather than under the chin as the game's camera-at-the-eyes has
		/// them. The arms move with it (<see cref="ViewShift"/>).
		/// </summary>
		public static readonly Vector3 RestingGrip = new Vector3( 14f, -2.5f, -6.5f );

		/// <summary>
		/// Where a long gun (rifle, machine gun, shotgun, sniper rifle, SMG, launcher) rests: closer and further right than
		/// a handgun, held to the shoulder rather than out in front.
		/// </summary>
		public static readonly Vector3 LongGunGrip = new Vector3( 8f, -6f, -6.5f );

		/// <summary>Where a machine gun rests: as a long gun, 2 in lower (the big receiver and the raised left arm filled the view).</summary>
		public static readonly Vector3 MachineGunGrip = new Vector3( 8f, -6f, -8.5f );

		/// <summary>
		/// Where a family's gun rests in view: <see cref="RestingGrip"/> for handguns, <see cref="MachineGunGrip"/> for
		/// machine guns, <see cref="LongGunGrip"/> for the rest.
		/// </summary>
		public static Vector3 RestingGripFor( string family )
		{
			if ( family is null ) return LongGunGrip;
			if ( family.StartsWith( "hg", StringComparison.OrdinalIgnoreCase ) ) return RestingGrip;
			return family.StartsWith( "mg", StringComparison.OrdinalIgnoreCase ) ? MachineGunGrip : LongGunGrip;
		}

		/// <summary>How far to move the whole view so a gun resting at <paramref name="gun"/> (from <see cref="ViewPlace"/>) rests at <paramref name="target"/>; never back.</summary>
		public static BoneTransform ViewShift( BoneTransform gun, Vector3 target )
			=> new BoneTransform( new Vector3( Math.Max( target.X - gun.Position.X, 0 ), target.Y - gun.Position.Y, target.Z - gun.Position.Z ), Quaternion.Identity );

		/// <summary>
		/// Bones a clip doesn't drive that should move like one it does: the bionic arm's fingers (its own bones, which the
		/// player's clips don't name) curl as the left hand's fingers do, each with the nearest finger at the same depth.
		/// </summary>
		public static Dictionary<int, int> Twins( CharacterGeometry geometry )
		{
			var twins = new Dictionary<int, int>();
			int hand = geometry.FindBone( "SKL_013_LHAND" );
			if ( hand < 0 ) return twins;
			int bodyPiece = geometry.Bones[hand].Piece;
			var bodyRoots = Enumerable.Range( 0, geometry.Bones.Count ).Where( b => geometry.Bones[b].Parent == hand && geometry.Bones[b].Piece == bodyPiece && HasChild( geometry, b ) ).ToList();
			if ( bodyRoots.Count == 0 ) return twins;
			foreach ( int root in Enumerable.Range( 0, geometry.Bones.Count ).Where( b => geometry.Bones[b].Parent == hand && geometry.Bones[b].Piece != bodyPiece ) )
			{
				int twin = bodyRoots.OrderBy( b => Vector3.DistanceSquared( geometry.Bones[b].Position, geometry.Bones[root].Position ) ).First();
				for ( int own = root; own >= 0 && twin >= 0; own = FirstChild( geometry, own ), twin = FirstChild( geometry, twin ) ) twins[own] = twin;
			}
			return twins;
		}

		static bool HasChild( CharacterGeometry geometry, int bone ) => FirstChild( geometry, bone ) >= 0;
		static int FirstChild( CharacterGeometry geometry, int bone ) => geometry.Bones.FindIndex( b => b.Parent == bone );

		/// <summary>One frame of a placed clip as local transforms (s&amp;box space): the roots moved by <paramref name="place"/>, the twins copied.</summary>
		public static void Frame( CharacterPose pose, int frame, BoneTransform place, Dictionary<int, int> twins, BoneTransform[] locals )
		{
			pose.Local( frame, locals );
			var bones = pose.Geometry.Bones;
			for ( int b = 0; b < locals.Length; b++ ) if ( bones[b].Parent < 0 ) locals[b] = place.Then( locals[b] );
			foreach ( var pair in twins ) locals[pair.Key].Rotation = locals[pair.Value].Rotation;
		}

		/// <summary>
		/// The gun's place on the right hand for <paramref name="clip"/>'s first frame: <see cref="GunInHand"/> (the game's
		/// CNP_RIGHT_HAND, 8 cm along the hand) moved sideways so the grip runs through the middle of the fist (the
		/// centre of the right hand's skin, across the gun). Without it the grip sits at the hand bone's line, about an inch
		/// right of the fingers' middle, which shows in first person. Returns <see cref="GunInHand"/> when it can't measure.
		/// </summary>
		public static BoneTransform GripInHand( CharacterGeometry geometry, AnimationClip clip, out float sideways ) => GripInHand( geometry, clip, Vector3.Zero, out sideways );

		/// <summary>
		/// The gun moved further in the hand than the game puts it (forward, left, up; inches, the gun's own axes), the
		/// arms staying where they are: first person shows the gun a little ahead and above where the hand alone puts it.
		/// </summary>
		public static readonly Vector3 GripNudge = new Vector3( 1.5f, 0f, 1f );

		/// <summary><see cref="GripInHand(CharacterGeometry, AnimationClip, out float)"/> plus <paramref name="nudge"/> along the gun's axes.</summary>
		public static BoneTransform GripInHand( CharacterGeometry geometry, AnimationClip clip, Vector3 nudge, out float sideways )
		{
			sideways = 0;
			int hand = geometry.FindBone( RightHand );
			if ( hand < 0 ) return GunInHand.Then( new BoneTransform( nudge, Quaternion.Identity ) );
			var model = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep ).Model( 0 );
			var toGun = Inverse( model[hand].Then( GunInHand ) );
			var handBones = new bool[geometry.Bones.Count];
			handBones[hand] = true;
			for ( int b = 0; b < handBones.Length; b++ ) if ( geometry.Bones[b].Parent >= 0 && handBones[geometry.Bones[b].Parent] ) handBones[b] = true;
			var (skin, _) = CharacterPose.Skin( geometry, model );
			double sum = 0;
			int count = 0;
			for ( int i = 0; i < geometry.Batches.Count; i++ )
			{
				var batch = geometry.Batches[i];
				for ( int v = 0; v < skin[i].Count; v++ )
				{
					float on = 0;
					for ( int k = 0; k < 4; k++ ) if ( batch.Bones[v * 4 + k] is int bone && bone >= 0 && bone < handBones.Length && handBones[bone] ) on += batch.Weights[v * 4 + k];
					if ( on < 0.5f ) continue;
					sum += toGun.Apply( skin[i][v] ).Y;
					count++;
				}
			}
			if ( count >= 50 ) sideways = Math.Clamp( (float)( sum / count ), -2f, 2f );
			// Along the gun's own axes (left is +Y), in the hand's space
			return GunInHand.Then( new BoneTransform( new Vector3( nudge.X, sideways + nudge.Y, nudge.Z ), Quaternion.Identity ) );
		}

		/// <summary>Between the eyes, in a model pose (s&amp;box space).</summary>
		public static Vector3 Eye( CharacterGeometry geometry, BoneTransform[] model )
		{
			int left = geometry.FindBone( Eyes[0] ), right = geometry.FindBone( Eyes[1] );
			if ( left >= 0 && right >= 0 ) return ( model[left].Position + model[right].Position ) / 2;
			int head = geometry.FindBone( "SKL_004_HEAD" );
			return head >= 0 ? model[head].Apply( EyeFromHead ) : Vector3.Zero;
		}

		/// <summary>
		/// Where the gun goes while a hand leaves it, as a turn and move in the gun's own space (the gun on the right hand
		/// at <paramref name="grip"/>), each frame of <paramref name="clip"/>; null when it never leaves. The gun hangs on
		/// the right hand, but the right hand works a bolt or a charging handle: then the gun stays with the left. Each
		/// frame the gun is placed both ways, by the right hand and by the left as it held it on the first frame; where the
		/// two part (a hand has left) and the left's keeps the gun nearer its first place in view (the hand that
		/// left carried the right's away), the left's wins. A left hand fetching a magazine or working a pump carries its
		/// own away instead, and the right hand keeps the gun. <paramref name="weights"/>: how much the left hand holds it. Used for
		/// a bolt worked after the shot: a left hand that takes the gun in a grip of its own (a revolver's reload) would put
		/// it in the wrong place.
		/// </summary>
		public static BoneTransform[] GunShift( CharacterGeometry geometry, AnimationClip clip, BoneTransform grip, out float[] weights )
		{
			weights = null;
			int right = geometry.FindBone( RightHand ), left = geometry.FindBone( LeftHand );
			if ( right < 0 || left < 0 ) return null;
			var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
			int frames = pose.FrameCount;
			var byRight = new BoneTransform[frames];
			var byLeft = new BoneTransform[frames];
			var raw = new float[frames];
			BoneTransform leftHold = default, aimed = default;
			static float Smooth( float x, float from, float to ) { float t = Math.Clamp( ( x - from ) / ( to - from ), 0f, 1f ); return t * t * ( 3 - 2 * t ); }
			for ( int f = 0; f < frames; f++ )
			{
				var model = pose.Model( f );
				byRight[f] = model[right].Then( grip );
				if ( f == 0 )
				{
					leftHold = Inverse( model[left] ).Then( byRight[0] );
					aimed = byRight[0];
				}
				byLeft[f] = model[left].Then( leftHold );
				// Against the clip's first frame, as the camera is (each clip is placed once, by its first frame)
				float apart = Vector3.Distance( byRight[f].Position, byLeft[f].Position );
				float offRight = Vector3.Distance( byRight[f].Position, aimed.Position );
				float offLeft = Vector3.Distance( byLeft[f].Position, aimed.Position );
				raw[f] = Smooth( apart, 0.75f, 2f ) * Smooth( offRight - offLeft, 0.75f, 2.5f );
			}
			// Steadied over a few frames, so the gun doesn't flick between hands
			weights = new float[frames];
			bool any = false;
			for ( int f = 0; f < frames; f++ )
			{
				float sum = 0;
				int n = 0;
				for ( int k = Math.Max( 0, f - 3 ); k <= Math.Min( frames - 1, f + 3 ); k++ ) { sum += raw[k]; n++; }
				weights[f] = sum / n;
				any |= weights[f] > 0.01f;
			}
			if ( !any ) return null;
			var result = new BoneTransform[frames];
			for ( int f = 0; f < frames; f++ )
			{
				float w = weights[f];
				var held = w <= 0 ? byRight[f] : new BoneTransform( Vector3.Lerp( byRight[f].Position, byLeft[f].Position, w ), Quaternion.Slerp( byRight[f].Rotation, byLeft[f].Rotation, w ) );
				result[f] = Inverse( byRight[f] ).Then( held );
			}
			return result;
		}

		public static BoneTransform Inverse( BoneTransform t )
		{
			var turn = Quaternion.Conjugate( t.Rotation );
			return new BoneTransform( -Vector3.Transform( t.Position, turn ), turn );
		}
	}
}
