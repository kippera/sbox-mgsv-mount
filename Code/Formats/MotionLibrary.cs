using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace FoxEngine.Formats
{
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
		/// has no set or the set has no rig (rats, birds: their archives aren't mapped to bones yet). Clips that fail are
		/// left out and explained in <paramref name="problems"/>.
		/// </summary>
		public List<AnimationClip> ClipsFor( CharacterRecipe recipe, CharacterGeometry geometry, List<string> problems = null )
		{
			var result = new List<AnimationClip>();
			var set = MotionCatalog.SetFor( recipe, game );
			if ( set == null || geometry == null || geometry.Bones.Count == 0 ) return result;
			// A person's own set (Ocelot) names no rig of its own only through its base; every human set is human_finger
			var rigPath = set.Rig ?? MotionCatalog.Find( set.Base )?.Rig;
			if ( rigPath == null ) { problems?.Add( $"motion set {set.Name} has no rig; no animations" ); return result; }

			bool animal = !rigPath.EndsWith( "human_finger.frig", StringComparison.OrdinalIgnoreCase );
			foreach ( var reference in MotionCatalog.Resolve( set ) )
			{
				try
				{
					var clip = Load( reference, rigPath, geometry, animal );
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

		/// <summary>One clip decoded for a character, named by its role; null when it drives none of its bones. Throws when missing.</summary>
		public AnimationClip Load( MotionClipRef reference, string rigPath, CharacterGeometry geometry, bool animal )
		{
			GaniClip gani;
			FoxRig rig;
			lock ( gate )
			{
				var watch = Stopwatch.StartNew();
				rig = Rig( rigPath );
				gani = Gani( reference );
				SharedMs += watch.ElapsedMilliseconds;
			}

			// Animals' clips place the waist behind the model origin; recentring keeps them over their bounds and ragdoll
			var options = new MotionDecodeOptions { RecentreRoot = animal };
			var clip = MotionDecoder.Decode( gani, rig, geometry, reference.Source, options );
			if ( clip == null ) return null;
			clip.Name = reference.Role;
			// Hovering and hanging creatures: stand the first frame on the floor the character was spawned on. Not the
			// Mimic's buried clips: their body belongs under the floor, with only the lure showing
			if ( animal && !reference.AsAuthored ) CharacterPose.LiftAboveFloor( geometry, clip );
			// The game's clips that are marked to loop all are; the catalogue only lists loops
			clip.Looping = clip.Looping || reference.Looping;
			return clip;
		}

		FoxRig Rig( string path )
		{
			if ( rigs.TryGetValue( path, out var rig ) ) return rig;
			var data = read( path ) ?? throw new KeyNotFoundException( $"rig {path} not found" );
			rig = FoxRig.Read( data );
			rigs[path] = rig;
			return rig;
		}

		GaniClip Gani( MotionClipRef reference )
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

			// Once every catalogue clip from this archive is decoded its bytes aren't needed again (Soldier_common is 15 MB)
			bool done = true;
			foreach ( var set in MotionCatalog.SetsFor( game ) )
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
