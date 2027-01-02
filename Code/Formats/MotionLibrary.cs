using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>
	/// Loads the core clips (<see cref="MotionCatalog"/>) for built characters, one game at a time. The expensive parts are
	/// shared: each .mtar and .frig is read once, and each clip's curves (<see cref="GaniClip"/>) are decoded once, then
	/// kept for every character on that rig. Only the last step runs per character: <see cref="MotionDecoder"/> evaluates
	/// the rig against that character's skeleton (IK needs its bone lengths), which takes a few milliseconds a clip.
	/// An archive's bytes are dropped once every catalogue clip in it is decoded. Thread-safe; synchronous (model loads are).
	/// </summary>
	public sealed class MotionLibrary
	{
		readonly Func<string, byte[]> read;
		readonly FoxGame game;
		readonly bool groundZeroes;
		readonly object gate = new object();
		readonly Dictionary<string, MtarFile> archives = new Dictionary<string, MtarFile>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, FoxRig> rigs = new Dictionary<string, FoxRig>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, GaniClip> clips = new Dictionary<string, GaniClip>( StringComparer.OrdinalIgnoreCase );
		readonly Dictionary<string, List<ClipSoundEvent>> clipSounds = new Dictionary<string, List<ClipSoundEvent>>( StringComparer.OrdinalIgnoreCase );
		AnimEventMap animEvents;

		/// <summary>The game's anim event registrations (setup.lua), read on first use; the built-in list when it can't be read.</summary>
		public AnimEventMap AnimEvents
		{
			get
			{
				lock ( gate )
				{
					if ( animEvents != null ) return animEvents;
					string lua = null;
					try
					{
						var bytes = read( AnimEventMap.SetupPath );
						if ( bytes != null ) lua = System.Text.Encoding.UTF8.GetString( bytes );
					}
					catch ( Exception e ) when ( e is System.IO.InvalidDataException || e is System.IO.IOException ) { }
					return animEvents = AnimEventMap.Parse( lua );
				}
			}
		}

		/// <param name="read">Reads a game file by path ("/Assets/tpp/..."), from packages or archives; null when missing.</param>
		/// <param name="groundZeroes">Ground Zeroes (its clip names hash the older way, its sets differ).</param>
		public MotionLibrary( Func<string, byte[]> read, bool groundZeroes ) : this( read, groundZeroes ? FoxGame.Gz : FoxGame.Tpp ) { }

		/// <param name="read">Reads a game file by path, from packages or archives; null when missing.</param>
		/// <param name="game">Which game's sets characters get (<see cref="MotionCatalog.SetsFor"/>); Ground Zeroes also hashes clip names the older way.</param>
		public MotionLibrary( Func<string, byte[]> read, FoxGame game )
		{
			this.read = read ?? throw new ArgumentNullException( nameof( read ) );
			this.game = game;
			groundZeroes = game == FoxGame.Gz;
		}

		/// <summary>Milliseconds spent reading archives and decoding curves (shared work), for logs.</summary>
		public long SharedMs { get; private set; }

		/// <summary>
		/// The character's core clips, idle first, each named by its role ("idle", "walk", "run", "crouch_idle", "aim_idle",
		/// "fly"), its <see cref="AnimationClip.Source"/> the game's "&lt;mtar&gt;#&lt;clip name&gt;". Empty when the character
		/// has no set. A set with no rig (rats, birds) decodes each clip on a rig made from it (<see cref="SkeletonRig"/>).
		/// Clips that fail are left out and explained in <paramref name="problems"/>.
		/// </summary>
		public List<AnimationClip> ClipsFor( CharacterRecipe recipe, CharacterGeometry geometry, List<string> problems = null )
			=> ClipsFor( MotionCatalog.SetFor( recipe, game ), geometry, problems );

		/// <summary><see cref="ClipsFor(CharacterRecipe, CharacterGeometry, List{string})"/> from a set named outright (a vehicle's: D-Horse's ridden set).</summary>
		public List<AnimationClip> ClipsFor( MotionSet set, CharacterGeometry geometry, List<string> problems = null )
		{
			var result = new List<AnimationClip>();
			if ( set == null || geometry == null || geometry.Bones.Count == 0 ) return result;
			// A person's own set (Ocelot) names no rig of its own only through its base; every human set is human_finger
			// No rig at all (rats, birds): each clip brings its own (SkeletonRig)
			var rigPath = set.Rig ?? MotionCatalog.Find( set.Base )?.Rig;

			bool animal = rigPath == null || !rigPath.EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase );
			foreach ( var reference in MotionCatalog.Resolve( set ) )
			{
				try
				{
					var clip = Load( reference, rigPath, geometry, animal, PlayerRoles.IsPlayerSet( set.Name ) );
					if ( clip == null ) { problems?.Add( $"animation {reference.Role} ({reference.Source}) drives none of the character's bones" ); continue; }
					result.Add( clip );
				}
				catch ( Exception e ) when ( e is System.IO.InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException || e is KeyNotFoundException )
				{
					problems?.Add( $"animation {reference.Role} ({reference.Source}): {e.Message}" );
				}
			}
			return result;
		}

		/// <summary>
		/// One clip decoded for a character, named by its role; null when it drives none of its bones. Throws when missing.
		/// With no <paramref name="rigPath"/> the clip's archive has no rig (rats, birds): one is made from the clip (<see cref="SkeletonRig"/>).
		/// </summary>
		public AnimationClip Load( MotionClipRef reference, string rigPath, CharacterGeometry geometry, bool animal, bool forPlayerSet = false )
		{
			GaniClip gani;
			FoxRig rig;
			List<ClipSoundEvent> sounds;
			var map = AnimEvents;
			lock ( gate )
			{
				var watch = Stopwatch.StartNew();
				rig = rigPath != null ? Rig( rigPath ) : null;
				gani = Gani( reference, map, forPlayerSet );
				clipSounds.TryGetValue( reference.Mtar + "#" + reference.Clip, out sounds );
				SharedMs += watch.ElapsedMilliseconds;
			}

			bool ownRig = rig == null;
			rig ??= SkeletonRig.For( gani, geometry.Bones, out _, out _ );

			// Animals' clips place the waist behind the model origin; recentring keeps them over their bounds and ragdoll
			// (close combat's halves keep their own place and way over the ground: their path is taken out of it below)
			var options = new MotionDecodeOptions { RecentreRoot = animal, ApplyRootTranslation = reference.Carry != null, Scale = animal || reference.OwnSize ? 1 : SizeScale( geometry ) };
			var report = new MotionDecodeReport();
			var clip = MotionDecoder.Decode( gani, rig, geometry, reference.Source, options, report );
			if ( clip == null ) return null;
			if ( ownRig ) SkeletonRig.MirrorMissing( clip, geometry.Bones );
			clip.RootTravel = report.RootTravel;
			clip.RootPath = report.RootPath;
			clip.Name = reference.Role;
			if ( reference.IsRange ) Cut( clip, reference.RangeStart, reference.RangeEnd );
			if ( reference.FaceForward ) FaceForward( geometry, clip );
			reference.Carry?.TakeOut( clip, geometry.Bones, reference.CarryPlayer, options.Scale );
			if ( reference.HeldFrame >= 0 ) Hold( clip, reference.HeldFrame );
			if ( reference.SeatAt is { } seat )
			{
				FromSeat( geometry, clip, seat, reference.SeatPitch, reference.SeatYaw );
				if ( reference.SeatSteady ) HoldRoots( geometry, clip );
			}
			// Hovering and hanging creatures: stand the first frame on the floor the character was spawned on. Not the
			// Mimic's buried clips: their body belongs under the floor, with only the lure showing
			if ( animal && !reference.AsAuthored ) CharacterPose.LiftAboveFloor( geometry, clip );
			// The game's clips that are marked to loop all are; the catalogue only lists loops
			clip.Looping = clip.Looping || reference.Looping;
			// The sounds its motion events post, fitted to what was baked and placed on this character's bones
			clip.Sounds = MotionEvents.Fit( sounds, clip.FrameCount, reference.RangeStart, reference.RangeEnd, reference.HeldFrame >= 0 );
			foreach ( var sound in clip.Sounds ) sound.Bone = MotionEvents.BoneFor( sound.Locator, sound.AnimEvent, geometry );
			return clip;
		}

		/// <summary>
		/// Moves the clip's roots into the frame of a seat at <paramref name="seat"/> (Fox metres) leaning forward by
		/// <paramref name="pitch"/> degrees, the body turned <paramref name="yaw"/> degrees to the left about the seat.
		/// </summary>
		static void FromSeat( CharacterGeometry geometry, AnimationClip clip, System.Numerics.Vector3 seat, float pitch, float yaw = 0f )
		{
			// (Fox: X left, Y up, Z ahead; a turn about Y takes ahead toward the left)
			var turn = System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitY, yaw * MathF.PI / 180f )
				* System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitX, -pitch * MathF.PI / 180f );
			// Roots are stored without the ground lift they're placed with: it turns about the seat too
			var lift = System.Numerics.Vector3.UnitY * ( geometry.GroundOffset / FmdlCoordinates.Scale );
			foreach ( var bone in geometry.Bones )
			{
				if ( bone.Parent >= 0 || !clip.Tracks.TryGetValue( bone.NameHash, out var track ) ) continue;
				if ( track.Positions != null )
					for ( int f = 0; f < track.Positions.Length; f++ ) track.Positions[f] = System.Numerics.Vector3.Transform( track.Positions[f] + lift - seat, turn ) - lift;
				if ( track.Rotations != null )
					for ( int f = 0; f < track.Rotations.Length; f++ ) track.Rotations[f] = System.Numerics.Quaternion.Normalize( turn * track.Rotations[f] );
			}
		}

		/// <summary>Holds the clip's roots at their average place (their turns still play).</summary>
		static void HoldRoots( CharacterGeometry geometry, AnimationClip clip )
		{
			foreach ( var bone in geometry.Bones )
			{
				if ( bone.Parent >= 0 || !clip.Tracks.TryGetValue( bone.NameHash, out var track ) || track.Positions is not { Length: > 1 } positions ) continue;
				var mean = System.Numerics.Vector3.Zero;
				foreach ( var p in positions ) mean += p;
				mean /= positions.Length;
				for ( int f = 0; f < positions.Length; f++ ) positions[f] = mean;
			}
		}

		/// <summary>
		/// Leg length (hip joint to ankle, metres) of the common human the shared human clips were made for: every soldier,
		/// survivor and wanderer model, men and women, measures 0.869 m (POSE_LEGS=all).
		/// </summary>
		public const float HumanLegLength = 0.869f;

		/// <summary>
		/// How much bigger than the common human a character on the human rig is: its leg length (thigh to knee to ankle,
		/// the mean of both legs, from its own skeleton) over <see cref="HumanLegLength"/>; 1 within 3 % (every ordinary
		/// man and woman, the Skulls' wmu0 and wmu1, Skull Face, Quiet: played exactly as before) or when the legs are
		/// missing. The decoder scales the clip's root-space positions by it (<see cref="MotionDecodeOptions.Scale"/>), so
		/// a big character stands at its own hip height with its knees as straight as the clip's, and a small one keeps its
		/// feet on the floor: Survive's Shell 1.41, the armoured Skull wmu3 1.20, child soldiers 0.77. Leg length rather
		/// than hip height above the floor: some models (the player avatars) don't stand their bind pose on their origin.
		/// </summary>
		public static float SizeScale( CharacterGeometry geometry )
		{
			if ( geometry == null ) return 1;
			float left = Leg( geometry, "SKL_030_LTHIGH", "SKL_031_LLEG", "SKL_032_LFOOT" );
			float right = Leg( geometry, "SKL_040_RTHIGH", "SKL_041_RLEG", "SKL_042_RFOOT" );
			if ( !( left > 0 ) || !( right > 0 ) ) return 1;
			float scale = ( left + right ) / 2 / HumanLegLength;
			return Math.Abs( scale - 1 ) <= 0.03f ? 1 : scale;
		}

		/// <summary>Bind length of a thigh-shin chain in metres (Fox positions), or 0 when a bone is missing.</summary>
		static float Leg( CharacterGeometry geometry, string thigh, string knee, string ankle )
		{
			int a = geometry.FindBone( thigh ), b = geometry.FindBone( knee ), c = geometry.FindBone( ankle );
			if ( a < 0 || b < 0 || c < 0 ) return 0;
			var bones = geometry.Bones;
			return Vector3.Distance( bones[a].FoxPosition, bones[b].FoxPosition ) + Vector3.Distance( bones[b].FoxPosition, bones[c].FoxPosition );
		}

		/// <summary>
		/// Cuts <paramref name="clip"/> down to one frame (<paramref name="frame"/>, clamped to its last), a still pose that
		/// loops (<see cref="MotionClipRef.HeldFrame"/>). The root keeps where that frame puts it: played in place, a
		/// one-frame clip has no travel to take out.
		/// </summary>
		public static void Hold( AnimationClip clip, int frame )
		{
			if ( clip.FrameCount <= 0 ) return;
			int at = Math.Min( frame, clip.FrameCount - 1 );
			foreach ( var track in clip.Tracks.Values )
			{
				if ( track == null ) continue;
				if ( track.Rotations is { Length: > 0 } rotations ) track.Rotations = new[] { rotations[Math.Min( at, rotations.Length - 1 )] };
				if ( track.Positions is { Length: > 0 } positions ) track.Positions = new[] { positions[Math.Min( at, positions.Length - 1 )] };
			}
			clip.FrameCount = 1;
			clip.Looping = true;
			clip.RootPath = null;
		}

		/// <summary>
		/// The root's travel as text: <paramref name="count"/> samples "seconds:ahead/left" in units of
		/// <paramref name="unitsPerMetre"/> (39.37: inches), or null when it doesn't travel.
		/// </summary>
		public static string TravelText( AnimationClip clip, int count, float unitsPerMetre )
		{
			var samples = Travel( clip, count );
			if ( samples.Count == 0 ) return null;
			var end = samples[samples.Count - 1];
			if ( MathF.Sqrt( end.Ahead * end.Ahead + end.Left * end.Left ) * unitsPerMetre < 1f && samples.All( t => MathF.Abs( t.Ahead ) * unitsPerMetre < 1f && MathF.Abs( t.Left ) * unitsPerMetre < 1f ) ) return null;
			// (rounded first, and plus zero, so a hair behind the start shows as 0, not -0)
			float Inches( float metres ) => MathF.Round( metres * unitsPerMetre ) + 0f;
			return string.Join( " ", samples.Select( t => FormattableString.Invariant( $"{t.Seconds:0.00}s:{Inches( t.Ahead ):0}/{Inches( t.Left ):0}" ) ) );
		}

		/// <summary>
		/// The root's travel across the ground at <paramref name="count"/> evenly spaced times from the clip's start to its
		/// end (seconds; metres ahead and to the left, Fox's level plane, from where it starts), from <see cref="AnimationClip.RootPath"/>;
		/// empty when it isn't known.
		/// </summary>
		public static List<(float Seconds, float Ahead, float Left)> Travel( AnimationClip clip, int count )
		{
			var samples = new List<(float, float, float)>();
			var path = clip.RootPath;
			if ( path is not { Length: > 1 } || count < 2 || clip.FrameRate <= 0 ) return samples;
			int last = path.Length - 1;
			for ( int i = 0; i < count; i++ )
			{
				float at = last * i / (float)( count - 1 );
				int f = Math.Min( (int)at, last - 1 );
				var p = Vector3.Lerp( path[f], path[f + 1], at - f );
				samples.Add( (at / clip.FrameRate, p.Z, p.X) );
			}
			return samples;
		}

		/// <summary>
		/// How fast a clip's root crosses the ground, metres a second (Fox's level plane), and which way (Fox X left, Z
		/// ahead, unit length; zero when it doesn't travel): its root's travel from the first frame to the last, over the clip.
		/// The pace its feet keep, for playing it in place at a mover's own speed.
		/// </summary>
		public static float GroundSpeed( CharacterGeometry geometry, AnimationClip clip, out Vector3 direction )
		{
			direction = Vector3.Zero;
			if ( clip.FrameCount < 2 || clip.Duration <= 0 ) return 0;
			// The root's stored motion (a clip decoded in place keeps it here)
			var stored = new Vector3( clip.RootTravel.X, 0, clip.RootTravel.Z );
			if ( stored.Length() > 1e-3f )
			{
				direction = stored / stored.Length();
				return stored.Length() / ( ( clip.FrameCount - 1 ) / Math.Max( clip.FrameRate, 1f ) );
			}
			for ( int b = 0; b < geometry.Bones.Count; b++ )
			{
				if ( geometry.Bones[b].Parent >= 0 || !clip.Tracks.TryGetValue( geometry.Bones[b].NameHash, out var track ) || track?.Positions is not { Length: > 1 } positions ) continue;
				var travel = positions[positions.Length - 1] - positions[0];
				var level = new Vector3( travel.X, 0, travel.Z );
				float length = level.Length();
				if ( length < 1e-4f ) return 0;
				direction = level / length;
				return length / ( ( positions.Length - 1 ) / Math.Max( clip.FrameRate, 1f ) );
			}
			return 0;
		}

		/// <summary>
		/// Cuts <paramref name="clip"/> down to frames <paramref name="start"/> up to (not including) <paramref name="end"/>
		/// (<see cref="MotionClipRef.RangeStart"/>), both clamped to the clip: a loop found inside a longer clip, whose
		/// frame <paramref name="end"/> repeats the pose of <paramref name="start"/>. Each track keeps its own samples there.
		/// </summary>
		public static void Cut( AnimationClip clip, int start, int end )
		{
			start = Math.Max( 0, Math.Min( start, clip.FrameCount - 1 ) );
			end = Math.Max( start + 1, Math.Min( end, clip.FrameCount ) );
			int count = end - start;
			foreach ( var track in clip.Tracks.Values )
			{
				if ( track == null ) continue;
				track.Rotations = Slice( track.Rotations, start, count );
				track.Positions = Slice( track.Positions, start, count );
			}
			if ( clip.RootPath is { } path && path.Length > end )
			{
				var cut = new Vector3[count + 1];
				for ( int f = 0; f <= count; f++ ) cut[f] = path[start + f] - path[start];
				clip.RootPath = cut;
			}
			else clip.RootPath = null;
			clip.FrameCount = count;
		}

		static T[] Slice<T>( T[] samples, int start, int count )
		{
			if ( samples == null || samples.Length == 0 ) return samples;
			var result = new T[count];
			for ( int i = 0; i < count; i++ ) result[i] = samples[Math.Min( start + i, samples.Length - 1 )];
			return result;
		}

		/// <summary>
		/// Turns <paramref name="clip"/>'s root bones about the vertical (Fox +Y) so that their mean heading over the clip
		/// (where the root's front, Fox +Z, points on the level) is the model's front (<see cref="MotionClipRef.FaceForward"/>);
		/// the root's position turns with it, so the body turns about the model's origin. Returns the degrees turned
		/// (positive is to the model's left), 0 when the clip doesn't turn its root.
		/// </summary>
		public static float FaceForward( CharacterGeometry geometry, AnimationClip clip )
		{
			float turned = 0;
			for ( int b = 0; b < geometry.Bones.Count; b++ )
			{
				if ( geometry.Bones[b].Parent >= 0 || !clip.Tracks.TryGetValue( geometry.Bones[b].NameHash, out var track ) || track?.Rotations is not { Length: > 0 } rotations ) continue;
				float heading = Heading( rotations );
				if ( Math.Abs( heading ) < 1e-4f ) continue;
				var turn = Quaternion.CreateFromAxisAngle( Vector3.UnitY, -heading );
				for ( int f = 0; f < rotations.Length; f++ ) rotations[f] = Quaternion.Normalize( turn * rotations[f] );
				if ( track.Positions != null )
					for ( int f = 0; f < track.Positions.Length; f++ ) track.Positions[f] = Vector3.Transform( track.Positions[f], turn );
				turned = -heading * 180f / MathF.PI;
			}
			return turned;
		}

		/// <summary>
		/// The mean heading of a root's rotations, radians about Fox +Y from the model's front (+Z) toward its left (+X):
		/// where each frame's front points on the level, averaged as directions.
		/// </summary>
		public static float Heading( Quaternion[] rotations )
		{
			float x = 0, z = 0;
			foreach ( var rotation in rotations )
			{
				var front = Vector3.Transform( Vector3.UnitZ, rotation );
				float level = MathF.Sqrt( front.X * front.X + front.Z * front.Z );
				if ( level < 1e-4f ) continue;
				x += front.X / level;
				z += front.Z / level;
			}
			return x * x + z * z < 1e-8f ? 0f : MathF.Atan2( x, z );
		}

		FoxRig Rig( string path )
		{
			if ( rigs.TryGetValue( path, out var rig ) ) return rig;
			var data = read( path ) ?? throw new KeyNotFoundException( $"rig {path} not found" );
			rig = FoxRig.Read( data );
			rigs[path] = rig;
			return rig;
		}

		GaniClip Gani( MotionClipRef reference, AnimEventMap map, bool forPlayer = false )
		{
			var key = reference.Mtar + "#" + reference.Clip;
			if ( clips.TryGetValue( key, out var clip ) ) return clip;
			if ( !archives.TryGetValue( reference.Mtar, out var archive ) )
			{
				var data = read( reference.Mtar ) ?? throw new KeyNotFoundException( $"archive {reference.Mtar} not found" );
				archive = MtarFile.Read( data );
				archives[reference.Mtar] = archive;
			}
			int index = archive.IndexOf( reference.ClipKey( groundZeroes ), groundZeroes );
			if ( index < 0 ) throw new KeyNotFoundException( $"clip {reference.Name} not in {reference.Mtar}" );
			clip = archive.ReadClip( index );
			clips[key] = clip;
			clipSounds[key] = archive.IsCompact ? MotionEvents.Sounds( MotionEvents.Read( archive.Data, archive.Entries[index].EventsOffset ), map ) : new List<ClipSoundEvent>();

			// Once every catalogue clip from this archive is decoded its bytes aren't needed again (Soldier_common is 15 MB)
			// The player sets (the player graph's, read only when an addon asks for one) count only while one of them is
			// being loaded: else the 9.5 MB player2_resident would stay for good after the unarmed set's four clips, or be
			// dropped and read again partway through a player set
			bool done = true;
			foreach ( var set in MotionCatalog.SetsFor( game ) )
				if ( forPlayer || !PlayerRoles.IsPlayerSet( set.Name ) )
				foreach ( var other in set.Clips )
					if ( string.Equals( other.Mtar, reference.Mtar, StringComparison.OrdinalIgnoreCase ) && !clips.ContainsKey( other.Mtar + "#" + other.Clip ) ) done = false;
			if ( done ) archives.Remove( reference.Mtar );
			return clip;
		}

		/// <summary>Archives held in memory now (each is dropped once all its catalogue clips are decoded).</summary>
		public int OpenArchives
		{
			get { lock ( gate ) return archives.Count; }
		}
	}
}
