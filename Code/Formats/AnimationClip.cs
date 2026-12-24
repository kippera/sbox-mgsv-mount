using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	// Inside the namespace: under s&box a file-level using loses to Sandbox's global Vector3
	using System.Numerics;

	/// <summary>
	/// One decoded animation, engine-neutral: per bone, a local rotation and (optionally) a local position for every
	/// frame, in the game's own space (Fox: metres, Y up). Bones are keyed by the same 64-bit name hash the .fmdl
	/// skeletons use (<see cref="CharacterBone.NameHash"/>), so a clip can drive any merged character skeleton that
	/// has those bones. The decoder (.mtar/.gani + .frig rig units) fills it; the baker converts it to s&amp;box space,
	/// adds <see cref="CharacterGeometry.GroundOffset"/> to the root, and writes it into the model.
	/// </summary>
	public sealed class AnimationClip
	{
		/// <summary>Clip name as the game knows it (resolved from its hash when possible), e.g. "stand_idle".</summary>
		public string Name;

		/// <summary>Where it came from, for messages: "&lt;mtar path&gt;#&lt;clip index or name&gt;".</summary>
		public string Source;

		/// <summary>Frames per second. MGSV motion plays at 60 (the files don't store it; walk and run pace say 60).</summary>
		public float FrameRate = 60;

		/// <summary>Number of frames; every track holds exactly this many samples.</summary>
		public int FrameCount;

		/// <summary>Whether the clip is meant to loop (idles, walk and run cycles).</summary>
		public bool Looping;

		/// <summary>The animated bones, keyed by bone name hash. Bones not listed keep their rest pose.</summary>
		public readonly Dictionary<ulong, AnimationTrack> Tracks = new Dictionary<ulong, AnimationTrack>();

		/// <summary>
		/// The sounds the game's motion events post while the clip plays (frames of this clip, sorted; bones resolved for
		/// the character it was decoded for). Empty when it has none.
		/// </summary>
		public List<ClipSoundEvent> Sounds = new List<ClipSoundEvent>();

		/// <summary>The root's motion over the whole clip as the game stores it (metres, Fox space), whether or not it was applied; zero when unknown.</summary>
		public Vector3 RootTravel;

		/// <summary>
		/// The root's place at each frame and at the clip's end (<see cref="FrameCount"/> + 1 points) from where it starts
		/// (metres, Fox space: X left, Z ahead), as the game stores it, whether or not it was applied; null when unknown.
		/// </summary>
		public Vector3[] RootPath;

		public float Duration => FrameRate > 0 ? FrameCount / FrameRate : 0;

		public override string ToString() => $"{Name} ({FrameCount} frames at {FrameRate} fps, {Tracks.Count} bones, from {Source})";
	}

	/// <summary>One bone's motion in a clip, in its parent's space (Fox axes).</summary>
	public sealed class AnimationTrack
	{
		public ulong BoneHash;

		/// <summary>The bone's name when known, for messages.</summary>
		public string BoneName;

		/// <summary>Local rotation per frame (unit quaternions); null when the clip doesn't rotate this bone.</summary>
		public Quaternion[] Rotations;

		/// <summary>Local position per frame (metres, relative to the parent); null when the clip doesn't move this bone.</summary>
		public Vector3[] Positions;
	}
}
