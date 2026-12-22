using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>
	/// One move of a gun's part (a bone of its model): along or about one of the part's own axes (Fox space). On a shot it
	/// runs from rest to <see cref="Amount"/> over <see cref="Duration"/> seconds after <see cref="Delay"/> and either back
	/// (<see cref="Round"/>: a slide or bolt cycling) or not (a hammer re-cocked, a cylinder turned, a slide locked back);
	/// as a pose it just holds <see cref="Amount"/>.
	/// </summary>
	public sealed class GunMove
	{
		public string Bone;

		/// <summary>StrCode32 of <see cref="Bone"/>.</summary>
		public uint Code;

		/// <summary>0, 1, 2: the part's Fox X, Y, Z.</summary>
		public int Axis;

		/// <summary>A turn (degrees) rather than a slide (metres).</summary>
		public bool Turn;

		public bool Round;
		public float Delay, Duration, Amount;

		public override string ToString() => $"{Bone} {( Turn ? "turn" : "slide" )} {"XYZ"[Axis]} {Amount}{( Duration > 0 ? $" over {Duration} s{( Round ? " and back" : "" )}" : "" )}";
	}

	/// <summary>What a receiver's parts do: on a shot, on the last shot, ready to fire and empty; and its clip archive.</summary>
	public sealed class GunMotionRow
	{
		public GunMove[] Shot = Array.Empty<GunMove>(), LastShot = Array.Empty<GunMove>(), Ready = Array.Empty<GunMove>(), Empty = Array.Empty<GunMove>();

		/// <summary>The gun's motion archive (.mtar of the gun's clips: reloads, bolts worked), or null.</summary>
		public string Archive;

		/// <summary>The receiver's own archive when the gun has another (a ready-assembled weapon's), clips sought there second.</summary>
		public string ReceiverArchive;

		/// <summary>Every archive to seek the gun's clips in, its own first.</summary>
		public IEnumerable<string> Archives => new[] { Archive, ReceiverArchive }.Where( a => a != null ).Distinct();
	}

	/// <summary>
	/// The Phantom Pain's gun motion tables, read as data: EquipMotionDataForChimera.lua (ReloadEquipMotionData2: per
	/// receiver id the procedural moves on a shot and the rest poses, by index into its own lists, and its archive) and
	/// EquipMotionData.lua (ReloadEquipMotionData: the ready-assembled weapons' archives by equip id).
	/// </summary>
	public sealed class GunMotionTable
	{
		public const string ChimeraPath = "/Assets/tpp/level_asset/weapon/ParameterTables/parts/EquipMotionDataForChimera.lua";
		public const string EquipPath = "/Tpp/Scripts/Equip/EquipMotionData.lua";

		public readonly Dictionary<string, GunMotionRow> ByReceiver = new Dictionary<string, GunMotionRow>( StringComparer.Ordinal );
		public readonly Dictionary<string, string> ArchiveByEquip = new Dictionary<string, string>( StringComparer.Ordinal );
		public readonly List<string> Problems = new List<string>();

		public static GunMotionTable Read( Func<string, byte[]> read )
		{
			var table = new GunMotionTable();
			if ( Call( table, read, ChimeraPath, "TppEquip.ReloadEquipMotionData2" ) is { } chimera ) table.ReadChimera( chimera );
			if ( Call( table, read, EquipPath, "TppEquip.ReloadEquipMotionData" ) is { } equips && equips.Get( "MotionDataTable" ) is LuaTable rows )
				foreach ( var item in rows.Array )
					if ( item is LuaTable row && row.Length >= 2 && WeaponTables.Id( row.Array[0] ) is { } equip && row.Array[1] is string archive )
						table.ArchiveByEquip[equip] = archive;
			return table;
		}

		/// <summary>A gun's motion: its receiver's row, its own archive taking over when it is a ready-assembled weapon with one.</summary>
		public GunMotionRow For( string equipId, string receiverId )
		{
			var row = receiverId != null && ByReceiver.TryGetValue( receiverId, out var found ) ? found : new GunMotionRow();
			if ( equipId != null && ArchiveByEquip.TryGetValue( equipId, out var archive ) )
				row = new GunMotionRow { Shot = row.Shot, LastShot = row.LastShot, Ready = row.Ready, Empty = row.Empty, Archive = archive, ReceiverArchive = row.Archive };
			return row;
		}

		static LuaTable Call( GunMotionTable table, Func<string, byte[]> read, string path, string function )
		{
			try
			{
				var data = read( path );
				if ( data == null ) { table.Problems.Add( $"{path}: not found" ); return null; }
				foreach ( var call in LuaData.Run( data, null, 20_000_000 ).CallsTo( function ) )
					if ( call.Table != null ) return call.Table;
				table.Problems.Add( $"{path}: no {function} call" );
			}
			catch ( Exception e ) when ( e is LuaDataException || e is InvalidCastException || e is IndexOutOfRangeException || e is ArgumentException || e is System.IO.IOException )
			{
				table.Problems.Add( $"{path}: {e.Message}" );
			}
			return null;
		}

		void ReadChimera( LuaTable table )
		{
			var moves = new List<GunMove>();
			if ( table.Get( "motions" ) is LuaTable motions )
				foreach ( var item in motions.Array ) moves.Add( item is LuaTable row ? Move( row, true ) : null );
			var poses = new List<GunMove>();
			if ( table.Get( "poses" ) is LuaTable poseRows )
				foreach ( var item in poseRows.Array ) poses.Add( item is LuaTable row ? Move( row, false ) : null );
			var archives = table.Get( "mtars" ) is LuaTable mtars ? mtars.Array.Select( a => a as string ).ToList() : new List<string>();
			if ( !( table.Get( "assignments" ) is LuaTable assignments ) ) { Problems.Add( $"{ChimeraPath}: no assignments" ); return; }

			// {receiver, shot, shot, last shot, last shot, ready pose, ready pose, empty pose, empty pose, archive, ...}: 1-based, 0 none
			GunMove[] Pick( LuaTable row, List<GunMove> from, params int[] columns )
			{
				var picked = new List<GunMove>();
				foreach ( int column in columns )
					if ( column < row.Length && LuaData.Int( row.Array[column] ) is int index && index >= 1 && index <= from.Count && from[index - 1] != null )
						picked.Add( from[index - 1] );
				return picked.ToArray();
			}
			foreach ( var item in assignments.Array )
			{
				if ( !( item is LuaTable row ) || row.Length < 10 || WeaponTables.Id( row.Array[0] ) is not { } receiver ) continue;
				int archive = LuaData.Int( row.Array[9] ) ?? 0;
				ByReceiver[receiver] = new GunMotionRow
				{
					Shot = Pick( row, moves, 1, 2 ), LastShot = Pick( row, moves, 3, 4 ),
					Ready = Pick( row, poses, 5, 6 ), Empty = Pick( row, poses, 7, 8 ),
					Archive = archive >= 1 && archive <= archives.Count ? archives[archive - 1] : null,
				};
			}
		}

		/// <summary>{bone, axis, [kind, delay, duration,] amount}: AXIS_&lt;X|Y|Z&gt;_&lt;TRANS|ROT&gt;, MOVE_ROUND or MOVE_ONEWAY.</summary>
		static GunMove Move( LuaTable row, bool timed )
		{
			if ( row.Length < ( timed ? 6 : 3 ) || !( row.Array[0] is string bone ) ) return null;
			string axis = WeaponTables.Id( row.Array[1] ) ?? "";
			var move = new GunMove
			{
				Bone = bone, Code = (uint)FmdlNames.Hash( bone ),
				Axis = axis.Contains( "_X_" ) ? 0 : axis.Contains( "_Y_" ) ? 1 : 2,
				Turn = axis.EndsWith( "ROT", StringComparison.Ordinal ),
			};
			if ( timed )
			{
				move.Round = WeaponTables.Id( row.Array[2] ) is { } kind && kind.EndsWith( "ROUND", StringComparison.Ordinal );
				move.Delay = (float)( LuaData.Number( row.Array[3] ) ?? 0 );
				move.Duration = (float)( LuaData.Number( row.Array[4] ) ?? 0 );
				move.Amount = (float)( LuaData.Number( row.Array[5] ) ?? 0 );
			}
			else move.Amount = (float)( LuaData.Number( row.Array[2] ) ?? 0 );
			return move;
		}
	}

	/// <summary>A bone of a gun whose parts move: where it sits in the gun (s&amp;box space and units) and on its parent.</summary>
	public sealed class GunBone
	{
		public string Name;

		/// <summary>StrCode32 of the part's bone name (SKL_001_SLIDE); 0 for the gun's root and each part's own root.</summary>
		public uint Code;

		public int Parent = -1;

		/// <summary>In the gun's space.</summary>
		public Vector3 Position;
		public Quaternion Rotation = Quaternion.Identity;

		/// <summary>On its parent, at rest.</summary>
		public Vector3 LocalPosition;
		public Quaternion LocalRotation = Quaternion.Identity;

		public override string ToString() => $"{Name} (parent {Parent}) at {Position}";
	}

	/// <summary>
	/// A gun's skeleton for first person (<see cref="GunMotion"/>): the gun's root at the grip, each part's root where it hangs,
	/// and under it the part's own bones (slide, bolt, hammer, cylinder, ...), with every vertex of the built weapon on the
	/// one bone leading it. Parts' bones carry positions only, as in the game.
	/// </summary>
	public sealed class GunRig
	{
		public readonly List<GunBone> Bones = new List<GunBone>();

		/// <summary>Per batch of the weapon's geometry, each vertex's bone (index into <see cref="Bones"/>).</summary>
		public readonly List<int[]> VertexBones = new List<int[]>();

		/// <summary>The bones carrying the magazine (a magazine part's root, or a bone of its own for a model's magazine mesh group).</summary>
		public readonly List<int> Magazines = new List<int>();

		/// <summary>
		/// The mesh group a ready-assembled gun's magazine is drawn in (its name's StrCode64; the name isn't known): the box
		/// or stick magazine under the receiver in every such model checked (rifles, SMGs, machine guns, snipers, handguns).
		/// </summary>
		public const ulong MagazineGroup = 0x41b84e943dfcUL;

		/// <summary>A machine-gun belt's round bones: belt0 (deepest in the box) to belt11 (at the feed tray).</summary>
		public const string BeltBone = "belt";

		/// <summary>The middle of the magazine's vertices at rest (the gun's space); zero without one.</summary>
		public Vector3 MagazineCentre;

		/// <summary>A bone's place in the gun's space at rest.</summary>
		public BoneTransform Rest( int bone ) => new BoneTransform( Bones[bone].Position, Bones[bone].Rotation );

		/// <summary>The rig of a weapon built with bones (<see cref="WeaponAssembly.Build"/> withBones).</summary>
		public static GunRig Build( WeaponGeometry weapon )
		{
			var rig = new GunRig();
			rig.Bones.Add( new GunBone { Name = "gun" } );
			var batchBones = new int[weapon.Geometry.Batches.Count][];
			for ( int p = 0; p < weapon.Pieces.Count; p++ )
			{
				var piece = weapon.Pieces[p];
				int part = rig.Bones.Count;
				rig.Bones.Add( new GunBone
				{
					Name = $"part{p}", Parent = 0, Position = piece.Position, Rotation = piece.Rotation,
					LocalPosition = piece.Position, LocalRotation = piece.Rotation,
				} );
				var model = piece.File;
				var map = new int[Math.Max( model.Bones.Count, 1 )];
				map[0] = part;
				if ( piece.Chain != null )
				{
					// A belt: a bone per round where it was laid, each straight under the belt's own (so one can go alone)
					for ( int b = 0; b < piece.Chain.Length && b < map.Length; b++ )
					{
						map[b] = rig.Bones.Count;
						rig.Bones.Add( new GunBone
						{
							Name = $"{BeltBone}{b}", Parent = part, Position = piece.Position + Vector3.Transform( piece.Chain[b], piece.Rotation ),
							Rotation = piece.Rotation, LocalPosition = piece.Chain[b],
						} );
					}
				}
				for ( int b = 1; b < model.Bones.Count && piece.Chain == null; b++ )
				{
					var bone = model.Bones[b];
					int parent = bone.Parent > 0 && bone.Parent < b ? map[bone.Parent] : part;
					var at = FmdlCoordinates.Position( new Vector3( bone.WorldPosition.X, bone.WorldPosition.Y, bone.WorldPosition.Z ) );
					var parentAt = bone.Parent > 0 && bone.Parent < b
						? FmdlCoordinates.Position( new Vector3( model.Bones[bone.Parent].WorldPosition.X, model.Bones[bone.Parent].WorldPosition.Y, model.Bones[bone.Parent].WorldPosition.Z ) )
						: Vector3.Zero;
					map[b] = rig.Bones.Count;
					rig.Bones.Add( new GunBone
					{
						Name = $"part{p}_{(uint)bone.NameHash:x8}", Code = (uint)bone.NameHash, Parent = parent,
						Position = piece.Position + Vector3.Transform( at, piece.Rotation ), Rotation = piece.Rotation,
						LocalPosition = at - parentAt,
					} );
				}
				if ( piece.Part.Slot == WeaponSlot.Magazine ) rig.Magazines.Add( part );
				// A magazine drawn in the part's own model: a bone of its own, at the part's root
				int magazine = -1;
				var magazineGroups = new HashSet<int>();
				for ( int g = 0; g < model.MeshGroups.Count; g++ )
					if ( ( model.MeshGroups[g].NameHash & 0xFFFFFFFFFFFFUL ) == MagazineGroup ) magazineGroups.Add( g );
				if ( magazineGroups.Count > 0 && piece.Part.Slot != WeaponSlot.Magazine )
				{
					magazine = rig.Bones.Count;
					rig.Bones.Add( new GunBone { Name = $"part{p}_magazine", Parent = part, Position = piece.Position, Rotation = piece.Rotation } );
					rig.Magazines.Add( magazine );
				}
				for ( int batch = piece.FirstBatch; batch < piece.EndBatch; batch++ )
				{
					var groups = weapon.Geometry.Batches[batch].Groups;
					var leading = weapon.Geometry.Batches[batch].Bones;
					var bones = new int[weapon.Geometry.Batches[batch].Positions.Count];
					for ( int v = 0; v < bones.Length; v++ )
					{
						int bone = leading != null && v < leading.Count ? leading[v] : 0;
						bones[v] = bone >= 0 && bone < map.Length ? map[bone] : part;
						if ( magazine >= 0 && groups != null && v < groups.Count && magazineGroups.Contains( groups[v] ) ) bones[v] = magazine;
					}
					batchBones[batch] = bones;
				}
			}
			for ( int b = 0; b < batchBones.Length; b++ ) rig.VertexBones.Add( batchBones[b] ?? new int[weapon.Geometry.Batches[b].Positions.Count] );
			var sum = Vector3.Zero;
			int count = 0;
			for ( int b = 0; b < rig.VertexBones.Count; b++ )
				for ( int v = 0; v < rig.VertexBones[b].Length; v++ )
					if ( rig.Magazines.Contains( rig.VertexBones[b][v] ) || rig.Magazines.Contains( rig.Bones[rig.VertexBones[b][v]].Parent ) ) { sum += weapon.Geometry.Batches[b].Positions[v]; count++; }
			if ( count > 0 ) rig.MagazineCentre = sum / count;
			return rig;
		}

		/// <summary>The bones a part's bone name drives (every part with a bone so named), by StrCode32.</summary>
		public IEnumerable<int> Named( uint code )
		{
			if ( code == 0 ) yield break;
			for ( int b = 0; b < Bones.Count; b++ )
				if ( Bones[b].Code == code ) yield return b;
		}
	}

	/// <summary>
	/// A gun's own motion in first person, baked frame by frame into its bones' local places (<see cref="GunRig"/>): the
	/// rest pose the receiver holds when ready, the game's gun clips (an .mtar of curves per bone, offsets from rest in
	/// the part's space) played where Snake's clip of the same length plays, and the procedural moves on a shot.
	/// </summary>
	public static class GunMotion
	{
		/// <summary>Every clip of the gun archives, each once (archives repeat some), in order; a missing archive is skipped.</summary>
		public static List<GaniClip> Archive( IEnumerable<string> paths, Func<string, byte[]> read )
		{
			var clips = new List<GaniClip>();
			var seen = new HashSet<ulong>();
			foreach ( var path in paths )
			{
				var data = path == null ? null : read( path );
				if ( data == null ) continue;
				var archive = MtarFile.Read( data );
				for ( int c = 0; c < archive.Entries.Count; c++ )
					if ( seen.Add( archive.Entries[c].PathHash ) ) clips.Add( archive.ReadClip( c ) );
			}
			return clips;
		}

		/// <summary>
		/// A gun's three clips for first person, by the arms' names ("idle", "fire", "reload"), each as long as Snake's
		/// (<paramref name="picks"/>; without them a 0.3 s shot and no reload): at rest ready to fire; the shot's moves over
		/// the gun clip as long as his shot (a bolt worked); the reload, piece by piece, each the gun clip as long as his.
		/// <paramref name="matched"/> names what each took from the game's clips.
		/// </summary>
		public static Dictionary<string, BoneTransform[][]> Clips( GunRig rig, GunMotionRow row, PlayerArmPicks picks, Func<string, byte[]> read,
			out string matched, float frameRate = 60, BoneTransform[] reloadHand = null, BoneTransform[] fireShift = null, BoneTransform[] reloadShift = null,
			BoneTransform[] emptyHand = null, BoneTransform[] emptyShift = null, bool spentRound = false )
		{
			var archive = Archive( row.Archives, read );
			var result = new Dictionary<string, BoneTransform[][]>( StringComparer.Ordinal );
			result["idle"] = Bake( rig, 2, frameRate, row.Ready );
			int fire = picks != null ? picks.Frames( picks.Fire ) : 0;
			if ( fire <= 0 ) fire = (int)( 0.3f * frameRate );
			var fireClip = Matching( archive, fire );
			result["fire"] = Bake( rig, fire, frameRate, row.Ready, new[] { (fireClip, fire) }, row.Shot );
			matched = $"shot {row.Shot.Length} moves{( fireClip != null ? " + gun clip" : "" )}";
			if ( Shift( result["fire"], fireShift ) is > 0 and var heldFire ) matched += $", in the left hand {heldFire} frames";
			// The last round: the receiver's last-shot moves (a slide that stays back), then held open until the reload
			spentRound &= rig.Magazines.Count > 0;
			if ( row.LastShot.Length > 0 || row.Empty.Length > 0 || spentRound )
			{
				result[LastShot] = Bake( rig, fire, frameRate, row.Ready, new[] { (fireClip, fire) }, row.LastShot.Length > 0 ? row.LastShot : row.Shot );
				Shift( result[LastShot], fireShift );
				result[Empty] = Bake( rig, 2, frameRate, row.Ready.Concat( row.Empty ).ToList() );
				// The last shot ends where the empty pose holds
				var last = result[LastShot][^1];
				var open = result[Empty][0];
				for ( int f = Math.Max( 0, fire - 6 ); f < fire; f++ )
				{
					float k = ( f - ( fire - 6 ) + 1 ) / 6f;
					for ( int b = 1; b < last.Length; b++ )
						result[LastShot][f][b] = new BoneTransform( Vector3.Lerp( result[LastShot][f][b].Position, open[b].Position, k ), Quaternion.Slerp( result[LastShot][f][b].Rotation, open[b].Rotation, k ) );
				}
				matched += $", last shot {row.LastShot.Length} moves, held open {row.Empty.Length}";
				// A launcher's round leaves with the shot
				if ( spentRound )
				{
					Spend( rig, result[LastShot], 1, fire );
					Spend( rig, result[Empty], 0, result[Empty].Length );
					matched += ", round spent";
				}
			}
			// Clips of other lengths only for pieces with none of their own, and never one that's another's exactly
			var claimed = new HashSet<GaniClip>();
			if ( fireClip != null ) claimed.Add( fireClip );
			if ( picks != null )
				foreach ( var name in picks.Reload.Concat( picks.ReloadEmpty ) )
					if ( Matching( archive, picks.Frames( name ) ) is { } exact ) claimed.Add( exact );
			if ( picks != null && BakeReload( rig, row, picks, picks.Reload, archive, claimed, frameRate, reloadHand, reloadShift, "reload", ref matched ) is { } reload )
			{
				if ( spentRound ) Spend( rig, reload, 0, RoundIn( picks, picks.Reload, reload.Length ) );
				result["reload"] = reload;
			}
			if ( picks != null && BakeReload( rig, row, picks, picks.ReloadEmpty, archive, claimed, frameRate, emptyHand, emptyShift, "empty reload", ref matched ) is { } emptyReload )
			{
				if ( spentRound ) Spend( rig, emptyReload, 0, RoundIn( picks, picks.ReloadEmpty, emptyReload.Length ) );
				result[ReloadEmpty] = emptyReload;
			}
			return result;
		}

		/// <summary>
		/// A reload of Snake's (<paramref name="names"/>, the pieces in a row) for the gun: the gun clips of the same lengths,
		/// moved by the left hand where it holds the gun, the magazine out in the left hand. Null when there's none.
		/// </summary>
		static BoneTransform[][] BakeReload( GunRig rig, GunMotionRow row, PlayerArmPicks picks, IReadOnlyList<string> names, List<GaniClip> archive, HashSet<GaniClip> claimed, float frameRate,
			BoneTransform[] hand, BoneTransform[] shift, string label, ref string matched )
		{
			if ( names == null || names.Count == 0 ) return null;
			var pieces = names.Select( ( n, i ) =>
			{
				int k = picks.Frames( n );
				return (Matching( archive, k ) ?? Near( archive, k, claimed ) ?? ( names.Count >= 2 ? ByRole( archive, i == 0 ? ClipRole.Start : i == names.Count - 1 ? ClipRole.End : ClipRole.Round, k, claimed ) : null ), k);
			} ).Where( p => p.k > 0 ).ToList();
			if ( pieces.Count == 0 ) return null;
			var reload = Bake( rig, pieces.Sum( p => p.k ), frameRate, row.Ready, pieces );
			int stretched = pieces.Count( p => p.Item1 != null && p.Item1.FrameCount != p.k );
			matched += $", {label} {pieces.Count( p => p.Item1 != null )}/{pieces.Count} gun clips{( stretched > 0 ? $" ({stretched} stretched)" : "" )}";
			if ( Shift( reload, shift ) is > 0 and var held ) matched += $" (in the left hand {held} frames)";
			// The magazine out in the left hand, from where the hand takes it to where it puts it back
			int start = 0, carried = 0;
			foreach ( var name in names )
			{
				int length = picks.Frames( name );
				if ( length <= 0 ) continue;
				if ( picks.MagazineFrames( name ) is { } window ) carried += InHand( rig, reload, hand, shift, start + window.Out, start + window.In, start + length );
				start += length;
			}
			if ( rig.Magazines.Count > 0 ) matched += carried > 0 ? $", magazine in the hand {carried} frames" : ", magazine stays in";
			return reload;
		}

		/// <summary>Where a spent round is put: far off over the gun, out of view (the bones carry no scale to hide it by).</summary>
		static readonly BoneTransform Gone = new BoneTransform( new Vector3( 0f, 0f, 5000f ), Quaternion.Identity );

		/// <summary>The magazine bones (a launcher's round) gone from frame <paramref name="from"/> until <paramref name="until"/>.</summary>
		static void Spend( GunRig rig, BoneTransform[][] frames, int from, int until )
		{
			for ( int f = Math.Max( from, 0 ); f < Math.Min( until, frames.Length ); f++ )
				foreach ( int m in rig.Magazines ) frames[f][m] = Gone;
		}

		/// <summary>
		/// The frame a reload puts the new round in: the second frame of its first magazine event (where the hand brings
		/// it), else a little past halfway.
		/// </summary>
		static int RoundIn( PlayerArmPicks picks, IReadOnlyList<string> names, int frames )
		{
			int start = 0;
			foreach ( var name in names )
			{
				if ( picks.MagazineFrames( name ) is { } window && window.In > 0 ) return start + window.In;
				start += picks.Frames( name );
			}
			return (int)( frames * 0.55f );
		}

		/// <summary>
		/// How many frames the gun moves off the right hand by <paramref name="shift"/> (<see cref="PlayerArms.GunShift"/>: the
		/// left hand holding it while the right works the action). The move itself is made in play by moving the gun
		/// (PlayerArmsLoader.GunMovesOf, MgsvGun): baked into the model's root bone, it was taken as the clip's root motion
		/// and never showed. The shift still places a magazine carried in the hand (<see cref="InHand"/>), from the gun moved.
		/// </summary>
		static int Shift( BoneTransform[][] frames, BoneTransform[] shift )
		{
			if ( shift == null ) return 0;
			int moved = 0;
			for ( int f = 0; f < frames.Length && f < shift.Length; f++ )
				if ( shift[f].Position.LengthSquared() > 1e-4f || Math.Abs( shift[f].Rotation.W ) < 0.99999f ) moved++;
			return moved;
		}

		/// <summary>The clips for the last round: the shot that leaves the action open, and the action held open (looping).</summary>
		public const string LastShot = "lastshot", Empty = "empty";

		/// <summary>The reload from an empty magazine (Snake's <c>_emp_rld</c>: the slide let go, the bolt worked), where the family has its own.</summary>
		public const string ReloadEmpty = "reload_empty";

		/// <summary>Frames over which the magazine eases from the hand into the gun as it goes back in.</summary>
		const int SeatFrames = 6;

		/// <summary>
		/// From frame <paramref name="taken"/> every magazine bone rides in the hand (<paramref name="hand"/>: its place in
		/// the gun's space each frame), held as it was when the hand took it, until the hand brings one back home: the frame,
		/// after it has been carried away, where it comes closest to its place in the gun before leaving again (a fresh one
		/// from the pouch goes in there; the event's second frame, <paramref name="fallback"/>, is the pouch). Over the last
		/// few frames it eases into place. Returns the frames carried.
		/// </summary>
		static int InHand( GunRig rig, BoneTransform[][] frames, BoneTransform[] hand, BoneTransform[] shift, int taken, int fallback, int end )
		{
			if ( hand == null || rig.Magazines.Count == 0 || taken < 0 || taken >= hand.Length ) return 0;
			end = Math.Min( Math.Min( end, hand.Length ), frames.Length );
			// The gun where it is each frame (moved when the left hand holds it); the magazine leaves from where it was
			BoneTransform Home( int f ) => shift != null && f < shift.Length ? shift[f] : BoneTransform.Identity;
			var fromHand = PlayerArms.Inverse( hand[taken] ).Then( Home( taken ) );
			var centre = rig.MagazineCentre;

			// Home again: the closest after being carried away (inches, and a twentieth of an inch a degree turned)
			int back = -1;
			float best = float.MaxValue, bestDistance = 0f;
			bool away = false;
			for ( int f = taken + 1; f < end; f++ )
			{
				var move = PlayerArms.Inverse( Home( f ) ).Then( hand[f].Then( fromHand ) );
				float distance = ( move.Apply( centre ) - centre ).Length();
				if ( !away ) { away = distance > 4f; continue; }
				if ( back >= 0 && best < 3f && distance > bestDistance + 3f ) break;
				float turned = 2f * MathF.Acos( Math.Min( 1f, Math.Abs( move.Rotation.W ) ) ) * 180f / MathF.PI;
				float score = distance + 0.05f * turned;
				if ( score < best ) { best = score; bestDistance = distance; back = f; }
			}
			if ( back < 0 || best > 6f ) back = Math.Min( fallback, end );

			int count = 0;
			for ( int f = taken; f < back; f++ )
			{
				var home = Home( f );
				var full = hand[f].Then( fromHand );
				var move = full;
				float seat = Math.Clamp( ( f - ( back - SeatFrames ) ) / (float)SeatFrames, 0f, 1f );
				// Eased home about the magazine's middle, so it doesn't swing round the grip
				if ( seat > 0f )
				{
					var turn = Quaternion.Slerp( full.Rotation, home.Rotation, seat );
					var at = Vector3.Lerp( full.Apply( centre ), home.Apply( centre ), seat );
					move = new BoneTransform( at - Vector3.Transform( centre, turn ), turn );
				}
				foreach ( int m in rig.Magazines )
				{
					int parent = rig.Bones[m].Parent;
					var parentRest = parent >= 0 ? rig.Rest( parent ) : BoneTransform.Identity;
					frames[f][m] = PlayerArms.Inverse( home.Then( parentRest ) ).Then( move ).Then( rig.Rest( m ) );
				}
				count++;
			}
			return count;
		}

		/// <summary>The gun clip as long as Snake's (<paramref name="frames"/>), the first such; null when none is.</summary>
		public static GaniClip Matching( IEnumerable<GaniClip> clips, int frames ) => frames <= 0 ? null : clips.FirstOrDefault( c => c.FrameCount == frames );

		/// <summary>What a gun clip does from rest: opens (a revolver's cylinder swung out), works while open (a round), closes, or all of it.</summary>
		public enum ClipRole { Start, Round, End, Whole }

		/// <summary>
		/// A clip's role from how far the gun is from rest on its first and last frames (every part's turn in degrees and
		/// slide in twentieths of an inch, summed): at rest then away, a start; away then nearer rest (a revolver's crane
		/// swung back, its cylinder left a chamber on), an end; away and no nearer, a round; at rest at both, the whole.
		/// </summary>
		public static ClipRole RoleOf( GaniClip clip )
		{
			float Away( int frame )
			{
				float sum = 0f;
				foreach ( var unit in clip.Units )
					foreach ( var curve in unit.Curves )
					{
						if ( curve == null || curve.KeyCount == 0 ) continue;
						sum += curve.IsRotation ? 2f * MathF.Acos( Math.Clamp( MathF.Abs( curve.SampleRotation( frame ).W ), 0f, 1f ) ) * 180f / MathF.PI
							: curve.SampleVector( frame ).Length() * 39.37f * 20f;
					}
				return sum;
			}
			float first = Away( 0 ), last = Away( Math.Max( clip.FrameCount - 1, 0 ) );
			const float rest = 10f;
			if ( first < rest ) return last < rest ? ClipRole.Whole : ClipRole.Start;
			return last < first - rest ? ClipRole.End : ClipRole.Round;
		}

		/// <summary>
		/// For a piece of Snake's reload in pieces that no gun clip matches by length: the gun clip doing that piece's part
		/// (<see cref="RoleOf"/>), the nearest in length, stretched to fit (hg06's own clips are longer than the pieces it
		/// borrows from hg02). Null when none does.
		/// </summary>
		public static GaniClip ByRole( IEnumerable<GaniClip> clips, ClipRole role, int frames, ICollection<GaniClip> claimed )
			=> clips.Where( c => !claimed.Contains( c ) && c.FrameCount > 1 && RoleOf( c ) == role ).OrderBy( c => Math.Abs( c.FrameCount - frames ) ).FirstOrDefault();

		/// <summary>
		/// The gun clip nearest <paramref name="frames"/> long, within 15%, that no other clip of Snake's matches exactly
		/// (<paramref name="claimed"/>: a bolt rifle's shot isn't its reload); stretched to fit. Null when none is.
		/// </summary>
		public static GaniClip Near( IEnumerable<GaniClip> clips, int frames, ICollection<GaniClip> claimed )
		{
			if ( frames <= 0 ) return null;
			// (nor one as long as another's: the archives hold each clip once per stance)
			return clips.Where( c => !claimed.Any( k => k.FrameCount == c.FrameCount ) && Math.Abs( c.FrameCount - frames ) <= frames * 0.15f )
				.OrderBy( c => Math.Abs( c.FrameCount - frames ) ).FirstOrDefault();
		}

		/// <summary>
		/// <paramref name="frames"/> frames of the gun at rest holding <paramref name="poses"/>, the clips laid one after another
		/// from frame 0 (a null clip leaves its stretch at rest), and <paramref name="moves"/> from frame 0, at
		/// <paramref name="frameRate"/> frames a second. Each frame holds every bone's place on its parent.
		/// </summary>
		public static BoneTransform[][] Bake( GunRig rig, int frames, float frameRate, IReadOnlyList<GunMove> poses,
			IReadOnlyList<(GaniClip Clip, int Frames)> clips = null, IReadOnlyList<GunMove> moves = null )
		{
			frames = Math.Max( frames, 1 );
			var result = new BoneTransform[frames][];
			// Per bone, its slide and turn on each axis (poses and moves), and a clip's offset and turn taking over when one drives it
			var slide = new float[rig.Bones.Count, 3];
			var turn = new float[rig.Bones.Count, 3];
			var clipOffset = new Vector3?[rig.Bones.Count];
			var clipTurn = new Quaternion?[rig.Bones.Count];
			for ( int f = 0; f < frames; f++ )
			{
				Array.Clear( slide, 0, slide.Length );
				Array.Clear( turn, 0, turn.Length );
				Array.Clear( clipOffset, 0, clipOffset.Length );
				Array.Clear( clipTurn, 0, clipTurn.Length );
				foreach ( var pose in poses ?? Array.Empty<GunMove>() )
					foreach ( int b in rig.Named( pose.Code ) ) ( pose.Turn ? turn : slide )[b, pose.Axis] = pose.Amount;

				// The clip playing at this frame
				if ( clips != null )
				{
					int start = 0;
					foreach ( var (clip, length) in clips )
					{
						// A clip of another length is stretched over its stretch
						int at = clip == null || clip.FrameCount == length ? f - start : (int)MathF.Round( ( f - start ) * ( clip.FrameCount - 1 ) / (float)Math.Max( length - 1, 1 ) );
						if ( f >= start && f < start + length && clip != null ) Sample( rig, clip, at, clipOffset, clipTurn );
						start += length;
					}
				}

				float time = f / frameRate;
				foreach ( var move in moves ?? Array.Empty<GunMove>() )
				{
					float t = time - move.Delay;
					if ( t < 0 ) continue;
					float u = move.Duration > 0 ? Math.Clamp( t / move.Duration, 0f, 1f ) : 1f;
					float amount = move.Amount * ( move.Round ? ( u < 0.5f ? 2f * u : 2f - 2f * u ) : u );
					foreach ( int b in rig.Named( move.Code ) ) ( move.Turn ? turn : slide )[b, move.Axis] = amount;
				}

				var frame = new BoneTransform[rig.Bones.Count];
				for ( int b = 0; b < rig.Bones.Count; b++ )
				{
					var bone = rig.Bones[b];
					var offset = clipOffset[b] ?? FmdlCoordinates.Position( new Vector3( slide[b, 0], slide[b, 1], slide[b, 2] ) );
					var rotation = clipTurn[b] ?? Turned( turn[b, 0], turn[b, 1], turn[b, 2] );
					frame[b] = new BoneTransform( bone.LocalPosition + offset, Quaternion.Normalize( bone.LocalRotation * rotation ) );
				}
				result[f] = frame;
			}
			return result;
		}

		/// <summary>A clip's curves at a frame onto the bones it names: a turn and an offset from rest, in the part's space.</summary>
		static void Sample( GunRig rig, GaniClip clip, int frame, Vector3?[] offsets, Quaternion?[] turns )
		{
			foreach ( var unit in clip.Units )
			{
				var bones = rig.Named( unit.NameHash ).ToList();
				if ( bones.Count == 0 ) continue;
				foreach ( var curve in unit.Curves )
				{
					if ( curve == null || curve.KeyCount == 0 ) continue;
					if ( curve.IsRotation )
					{
						var q = WeaponAssembly.ToSbox( curve.SampleRotation( frame ) );
						foreach ( int b in bones ) turns[b] = q;
					}
					else
					{
						var v = FmdlCoordinates.Position( curve.SampleVector( frame ) );
						foreach ( int b in bones ) offsets[b] = v;
					}
				}
			}
		}

		/// <summary>Turns about the part's Fox X, Y and Z (degrees), in s&amp;box space.</summary>
		static Quaternion Turned( float x, float y, float z )
		{
			var q = Quaternion.Identity;
			if ( x != 0 ) q *= Quaternion.CreateFromAxisAngle( Vector3.UnitX, x * MathF.PI / 180f );
			if ( y != 0 ) q *= Quaternion.CreateFromAxisAngle( Vector3.UnitY, y * MathF.PI / 180f );
			if ( z != 0 ) q *= Quaternion.CreateFromAxisAngle( Vector3.UnitZ, z * MathF.PI / 180f );
			return q.IsIdentity ? q : WeaponAssembly.ToSbox( q );
		}
	}
}
