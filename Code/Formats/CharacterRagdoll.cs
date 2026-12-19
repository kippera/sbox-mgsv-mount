using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// One physics body of a ragdoll: a capsule (or a sphere when <see cref="A"/> equals <see cref="B"/>) carried by a
	/// bone. Points are in the bone's space, which (bind rotations being the identity) is model space moved to the bone:
	/// s&amp;box units, Z up.
	/// </summary>
	public sealed class RagdollBody
	{
		/// <summary>Index into <see cref="CharacterGeometry.Bones"/>.</summary>
		public int Bone;

		/// <summary>What the body is ("pelvis", "thigh_l", ...), or "part" for one picked by the skeleton's shape alone.</summary>
		public string Role;

		/// <summary>The capsule's end centres and radius, relative to the bone.</summary>
		public Vector3 A, B;
		public float Radius;

		/// <summary>Kilograms.</summary>
		public float Mass;

		/// <summary>The body this one hangs from (index into <see cref="CharacterRagdoll.Bodies"/>), or -1 for the root body.</summary>
		public int Parent = -1;

		/// <summary>
		/// The joint to <see cref="Parent"/>: it sits at this body's bone. Its twist axis is <see cref="JointAxis"/> (unit, in
		/// model space: along the limb, away from the parent); swing is a cone of <see cref="Swing"/> degrees around it,
		/// twist runs from <see cref="TwistMin"/> to <see cref="TwistMax"/> degrees.
		/// </summary>
		public Vector3 JointAxis = Vector3.UnitZ;
		public float Swing, TwistMin, TwistMax;

		/// <summary>How many vertices the capsule was fitted to.</summary>
		public int Points;

		public override string ToString() => $"{Role} on bone {Bone}, {Mass:0.#} kg";
	}

	/// <summary>
	/// A ragdoll laid out for a character from its skeleton and skin, as the Fallout 3 mount's creatures have, but made
	/// up here because MGSV's own ragdoll setups live in separate physics files the mount doesn't read yet.
	/// <list type="bullet">
	/// <item><b>Bodies:</b> MGSV names its bones the same way for people and animals ("SKL_000_WAIST", "SKL_011_LUARM",
	/// a bear's front legs are its arms), so the main ones are picked by name hash: pelvis, spine, chest, neck (only when
	/// it is long, as on a bear), head, upper arms, forearms, hands, thighs, calves and feet. A skeleton that doesn't use
	/// those names (fewer than six found, or one of Survive's own creature rigs) falls back to its shape: every bone whose skin spans at least an eighth of the
	/// model's size is a body, and smaller ones join their parent's.</item>
	/// <item><b>Shapes:</b> each vertex belongs to its strongest bone, and through it to the nearest body at or above that
	/// bone (fingers to the hand, face bones and hair to the head, shoulders to the chest). A capsule is fitted to each
	/// body's vertices: from joint to joint where the skeleton says where the part runs (limbs to the next joint, spine
	/// to chest, chest to neck or head, pelvis from hip to hip), as thick as the median vertex beside it; the head, hands,
	/// feet and shape-picked parts run along the direction their points spread most, as wide as 60% of them and as
	/// long as 90%.</item>
	/// <item><b>Mass:</b> a total from the body's size (75 kg for a person 1.75 m tall, scaled by the cube of the
	/// height; for anything that isn't upright, 1000 kg/m³ times the volume its solid skin encloses), split by the share
	/// each part has of a human body (Winter's tables) for people, else by capsule volume. At least 1 kg per body; at most
	/// 2 t in all, except for anything whose size says more (a whale, Survive's kaiju and machines: up to 50 t, each body
	/// at least a thirtieth of the heaviest). A person with something above their head is judged by the head bone.</item>
	/// <item><b>Joints:</b> a limited ball joint from each body to the nearest body above it, at the child's bone, with
	/// limits per part (necks and spines bend little, shoulders and hips a lot, knees and elbows hardly twist).</item>
	/// </list>
	/// Engine-neutral.
	/// </summary>
	public sealed class CharacterRagdoll
	{
		/// <summary>The bodies, parents before children; body 0 is the root (usually the pelvis).</summary>
		public readonly List<RagdollBody> Bodies = new List<RagdollBody>();

		/// <summary>Kilograms, the sum of every body's mass.</summary>
		public float TotalMass;

		/// <summary>Cubic metres enclosed by the solid surface (0 when not worked out: upright characters' mass comes from height).</summary>
		public float SkinVolume;

		/// <summary>True when the bodies were picked by bone name; false when by the skeleton's shape.</summary>
		public bool Named;

		/// <summary>Bodies smaller than this share of the model's size join their parent's (shape fallback only).</summary>
		const float SmallestPart = 0.12f;

		/// <summary>Inches: no capsule is thinner than this.</summary>
		const float ThinnestRadius = 0.75f;

		const float InchesPerMetre = FmdlCoordinates.Scale;

		/// <summary>A body part MGSV names consistently, the bones that can carry it, its share of a human's mass and its joint limits.</summary>
		sealed class Role
		{
			public string Name;
			public string[] Bones;
			public float Share;
			public float Swing, Twist;

			/// <summary>The role whose bone ends this part (its capsule runs from its own bone to that one), or null.</summary>
			public string Towards;

			/// <summary>Two roles whose bones the capsule runs between instead (the pelvis: from hip to hip), or null.</summary>
			public string[] Across;

			public Role( string name, float share, float swing, float twist, string towards, params string[] bones )
			{
				Name = name;
				Share = share;
				Swing = swing;
				Twist = twist;
				Towards = towards;
				Bones = bones;
			}
		}

		// Shares of body mass in percent: Winter, "Biomechanics and Motor Control of Human Movement" (thorax and abdomen
		// for chest and spine); the head share covers the neck unless the neck is a body of its own
		static readonly Role[] Roles =
		{
			new Role( "pelvis", 14.2f, 20, 10, null, "SKL_000_WAIST" ) { Across = new[] { "thigh_l", "thigh_r" } },
			new Role( "spine", 13.9f, 20, 15, "chest", "SKL_001_SPINE" ),
			new Role( "chest", 21.6f, 20, 15, "neck", "SKL_002_CHEST" ),
			new Role( "neck", 2.0f, 30, 20, "head", "SKL_003_NECKA", "SKL_003_NECK" ),
			new Role( "head", 6.1f, 40, 40, null, "SKL_005_HEAD", "SKL_004_HEAD" ),
			new Role( "upperarm_l", 2.8f, 75, 40, "forearm_l", "SKL_011_LUARM" ),
			new Role( "forearm_l", 1.6f, 70, 10, "hand_l", "SKL_012_LFARM" ),
			new Role( "hand_l", 0.6f, 45, 20, null, "SKL_013_LHAND" ),
			new Role( "upperarm_r", 2.8f, 75, 40, "forearm_r", "SKL_021_RUARM" ),
			new Role( "forearm_r", 1.6f, 70, 10, "hand_r", "SKL_022_RFARM" ),
			new Role( "hand_r", 0.6f, 45, 20, null, "SKL_023_RHAND" ),
			new Role( "thigh_l", 10.0f, 60, 20, "calf_l", "SKL_030_LTHIGH" ),
			new Role( "calf_l", 4.65f, 70, 5, "foot_l", "SKL_031_LLEG" ),
			new Role( "foot_l", 1.45f, 30, 10, null, "SKL_032_LFOOT" ),
			new Role( "thigh_r", 10.0f, 60, 20, "calf_r", "SKL_040_RTHIGH" ),
			new Role( "calf_r", 4.65f, 70, 5, "foot_r", "SKL_041_RLEG" ),
			new Role( "foot_r", 1.45f, 30, 10, null, "SKL_042_RFOOT" ),
		};

		/// <summary>
		/// Names of MGSV's main skeleton bones (shared by people and animals), so skeletons read without a name dictionary
		/// still get readable bone names. From kapuragu/mgsv-lookup-strings' fmdl dictionary (engine identifiers only).
		/// </summary>
		static readonly string[] KnownNames =
		{
			"SKL_000_WAIST", "SKL_001_SPINE", "SKL_002_CHEST", "SKL_003_NECK", "SKL_003_NECKA", "SKL_004_NECKB", "SKL_004_HEAD",
			"SKL_005_HEAD", "SKL_010_LSHLD", "SKL_011_LUARM", "SKL_012_LFARM", "SKL_013_LHAND", "SKL_020_RSHLD", "SKL_021_RUARM",
			"SKL_022_RFARM", "SKL_023_RHAND", "SKL_030_LTHIGH", "SKL_031_LLEG", "SKL_032_LFOOT", "SKL_033_LTOE", "SKL_040_RTHIGH",
			"SKL_041_RLEG", "SKL_042_RFOOT", "SKL_043_RTOE", "SKL_300_ASRROOT", "SKL_399_HAIRDRC", "SKL_400_HEADROOT",
			"SKL_401_MOUTHROOT", "SKL_402_EYELROOT", "SKL_403_EYERROOT", "SKL_404_JAWS", "SKL_430_EYEL", "SKL_431_EYER",
		};

		static readonly Dictionary<ulong, string> knownByHash = new Dictionary<ulong, string>();

		static CharacterRagdoll()
		{
			foreach ( var name in KnownNames ) knownByHash[FmdlNames.Hash( name )] = name;
		}

		/// <summary>The name of one of MGSV's main skeleton bones by its StrCode64.</summary>
		public static bool TryGetKnownName( ulong hash, out string name ) => knownByHash.TryGetValue( hash, out name );

		/// <summary>Lays out a ragdoll for a built character. Empty when the character draws nothing.</summary>
		public static CharacterRagdoll Build( CharacterGeometry geometry )
		{
			var ragdoll = new CharacterRagdoll();
			var bones = geometry.Bones;
			if ( geometry.IsEmpty || bones.Count == 0 ) return ragdoll;

			// Every vertex to its strongest bone
			var skin = new List<Vector3>[bones.Count];
			for ( int i = 0; i < skin.Length; i++ ) skin[i] = new List<Vector3>();
			// The default outfit only: gear a body group can switch on doesn't make the capsules fatter
			foreach ( var batch in geometry.Batches )
				for ( int v = 0; v < ( batch.DrawnByDefault ? batch.Mesh.Positions.Count : 0 ); v++ )
				{
					int bone = batch.Bones[v * 4];
					if ( bone >= 0 && bone < bones.Count ) skin[bone].Add( batch.Mesh.Positions[v] );
				}

			// Bodies by name
			var roleOf = new Role[bones.Count];
			int named = 0;
			foreach ( var role in Roles )
				foreach ( var name in role.Bones )
				{
					int bone = geometry.FindBone( name );
					if ( bone < 0 || roleOf[bone] != null ) continue;
					roleOf[bone] = role;
					named++;
					break;
				}
			// Names alone aren't enough for Survive's own creatures: the Mimic borrows a few human bone names for parts that
			// carry almost nothing (its "thighs" have 27 of its 3,986 vertices), and its scythe arms would get no body
			ragdoll.Named = named >= 6 && !OwnCreatureRig( geometry.Recipe?.Rig );
			var isBody = new bool[bones.Count];
			if ( ragdoll.Named )
				for ( int b = 0; b < bones.Count; b++ ) isBody[b] = roleOf[b] != null;
			else
				PickByShape( geometry, skin, isBody );

			// The root bone always carries a body, so every vertex has one to go to
			int rootBody = -1;
			for ( int b = 0; b < bones.Count && rootBody < 0; b++ ) if ( isBody[b] ) rootBody = b;
			if ( rootBody < 0 ) { isBody[0] = true; rootBody = 0; }

			// Each vertex to the nearest body at or above its bone
			var cloud = new List<Vector3>[bones.Count];
			for ( int b = 0; b < bones.Count; b++ )
			{
				if ( skin[b].Count == 0 ) continue;
				int owner = -1;
				foreach ( int at in geometry.Ancestry( b ) ) if ( isBody[at] ) { owner = at; break; }
				if ( owner < 0 ) owner = rootBody;
				( cloud[owner] ??= new List<Vector3>() ).AddRange( skin[b] );
			}

			// A short neck (a person's) belongs to the head
			int neck = FindRole( geometry, roleOf, "neck" ), head = FindRole( geometry, roleOf, "head" );
			if ( neck >= 0 && head >= 0 && Vector3.Distance( bones[neck].Position, bones[head].Position ) < 0.06f * Height( geometry ) )
			{
				isBody[neck] = false;
				if ( cloud[neck] != null ) ( cloud[head] ??= new List<Vector3>() ).AddRange( cloud[neck] );
				cloud[neck] = null;
			}

			// The bodies, parents first (bones already are)
			var bodyOfBone = new int[bones.Count];
			for ( int b = 0; b < bones.Count; b++ ) bodyOfBone[b] = -1;
			for ( int b = 0; b < bones.Count; b++ )
			{
				if ( !isBody[b] || cloud[b] == null || cloud[b].Count < 4 ) continue;
				var role = ragdoll.Named ? roleOf[b] : null;
				var body = new RagdollBody { Bone = b, Role = role?.Name ?? "part", Points = cloud[b].Count };
				// Between joints where the skeleton says where the part runs (the next joint, or hip to hip); else by the points
				int from = -1, to = -1;
				if ( role?.Across != null ) { from = FindRole( geometry, roleOf, role.Across[0] ); to = FindRole( geometry, roleOf, role.Across[1] ); }
				else if ( role?.Towards != null )
				{
					from = b;
					to = FindRole( geometry, roleOf, role.Towards );
					// A neck too short to be a body of its own: the chest runs to the head instead
					if ( role.Towards == "neck" && ( to < 0 || !isBody[to] ) ) to = FindRole( geometry, roleOf, "head" );
				}
				if ( from >= 0 && to >= 0 && Vector3.Distance( bones[from].Position, bones[to].Position ) > 1f )
					FitSegment( cloud[b], bones[from].Position, bones[to].Position, bones[b].Position, body );
				else
					Fit( cloud[b], bones[b].Position, body );

				int parent = -1;
				foreach ( int at in geometry.Ancestry( bones[b].Parent ) ) if ( bodyOfBone[at] >= 0 ) { parent = bodyOfBone[at]; break; }
				body.Parent = parent;
				if ( parent >= 0 )
				{
					var axis = ( body.A + body.B ) * 0.5f;
					body.JointAxis = axis.LengthSquared() > 1e-6f ? Vector3.Normalize( axis ) : Vector3.UnitZ;
					body.Swing = role?.Swing ?? 35;
					body.TwistMin = -( role?.Twist ?? 15 );
					body.TwistMax = role?.Twist ?? 15;
				}
				bodyOfBone[b] = ragdoll.Bodies.Count;
				ragdoll.Bodies.Add( body );
			}
			// Bodies that hang from nothing (a second root) hang from the first
			for ( int i = 1; i < ragdoll.Bodies.Count; i++ ) if ( ragdoll.Bodies[i].Parent < 0 ) ragdoll.Bodies[i].Parent = 0;

			SplitMass( ragdoll, geometry );
			return ragdoll;
		}

		/// <summary>
		/// True for a rig of Survive's own creatures (/Assets/ssd/rig/.../ssd_mimic.frig, ssd_kaiju ...): their bodies go by
		/// shape whatever their bones are called. The Phantom Pain's animals name their legs as arms and thighs and keep
		/// going by name; Survive's people use human rigs.
		/// </summary>
		static bool OwnCreatureRig( string rig ) =>
			rig != null && rig.StartsWith( FoxContent.SsdRoot, StringComparison.OrdinalIgnoreCase ) && SoldierTables.Stem( rig ).IndexOf( "human", StringComparison.OrdinalIgnoreCase ) < 0;

		static int FindRole( CharacterGeometry geometry, Role[] roleOf, string name )
		{
			for ( int b = 0; b < roleOf.Length; b++ ) if ( roleOf[b] != null && roleOf[b].Name == name ) return b;
			return -1;
		}

		/// <summary>Model height in inches (the drawn box's Z size).</summary>
		static float Height( CharacterGeometry geometry ) => MathF.Max( geometry.Max.Z - geometry.Min.Z, 1f );

		/// <summary>Bodies by shape: a bone whose skin (with its small children's) spans an eighth of the model's size.</summary>
		static void PickByShape( CharacterGeometry geometry, List<Vector3>[] skin, bool[] isBody )
		{
			var bones = geometry.Bones;
			float smallest = MathF.Max( Vector3.Distance( geometry.Min, geometry.Max ) * SmallestPart, 4f );
			var merged = new List<Vector3>[bones.Count];
			for ( int b = 0; b < bones.Count; b++ ) merged[b] = new List<Vector3>( skin[b] );
			// Children come after parents, so walking backwards hands small parts up before their parents are judged
			for ( int b = bones.Count - 1; b > 0; b-- )
			{
				if ( merged[b].Count == 0 ) continue;
				if ( Span( merged[b] ) >= smallest ) continue;
				int parent = bones[b].Parent >= 0 ? bones[b].Parent : 0;
				merged[parent].AddRange( merged[b] );
				merged[b].Clear();
			}
			for ( int b = 0; b < bones.Count; b++ ) isBody[b] = merged[b].Count >= 4;
		}

		static float Span( List<Vector3> points )
		{
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			foreach ( var p in points ) { min = Vector3.Min( min, p ); max = Vector3.Max( max, p ); }
			return Vector3.Distance( min, max );
		}

		/// <summary>Fits a capsule to points (model space) for a body at <paramref name="origin"/>, along the direction the points spread furthest.</summary>
		static void Fit( List<Vector3> points, Vector3 origin, RagdollBody body )
		{
			var center = Vector3.Zero;
			foreach ( var p in points ) center += p;
			center /= points.Count;

			// Power iteration on the covariance: the direction the points spread furthest
			var axis = Vector3.Normalize( new Vector3( 0.3f, 0.2f, 1f ) );
			for ( int i = 0; i < 24; i++ )
			{
				var next = Vector3.Zero;
				foreach ( var p in points ) next += ( p - center ) * Vector3.Dot( p - center, axis );
				if ( next.LengthSquared() < 1e-12f ) break;
				axis = Vector3.Normalize( next );
			}

			var along = new float[points.Count];
			var across = new float[points.Count];
			for ( int i = 0; i < points.Count; i++ )
			{
				var d = points[i] - center;
				float t = Vector3.Dot( d, axis );
				along[i] = t;
				across[i] = ( d - axis * t ).Length();
			}
			Array.Sort( along );
			Array.Sort( across );
			float radius = MathF.Max( Percentile( across, 0.6f ), ThinnestRadius );
			float start = Percentile( along, 0.05f ) + radius, end = Percentile( along, 0.95f ) - radius;
			if ( start > end ) start = end = ( start + end ) * 0.5f;
			body.A = center + axis * start - origin;
			body.B = center + axis * end - origin;
			body.Radius = radius;
		}

		/// <summary>
		/// A capsule from joint <paramref name="from"/> to joint <paramref name="to"/> (model space), as thick as the median
		/// distance of the points beside the segment, its ends pulled in by half the radius so neighbours overlap little.
		/// </summary>
		static void FitSegment( List<Vector3> points, Vector3 from, Vector3 to, Vector3 origin, RagdollBody body )
		{
			var axis = to - from;
			float length = axis.Length();
			axis /= length;
			var distances = new List<float>( points.Count );
			foreach ( var p in points )
			{
				float t = Vector3.Dot( p - from, axis );
				if ( t < 0 || t > length ) continue;
				distances.Add( ( p - from - axis * t ).Length() );
			}
			var sorted = distances.ToArray();
			Array.Sort( sorted );
			float radius = sorted.Length >= 4 ? Percentile( sorted, 0.5f ) : length * 0.15f;
			radius = Math.Clamp( radius, ThinnestRadius, MathF.Max( length * 0.6f, ThinnestRadius ) );
			float inset = MathF.Min( radius * 0.5f, length * 0.25f );
			body.A = from + axis * inset - origin;
			body.B = to - axis * inset - origin;
			body.Radius = radius;
		}

		static float Percentile( float[] sorted, float share ) => sorted.Length == 0 ? 0 : sorted[(int)( ( sorted.Length - 1 ) * share )];

		/// <summary>Capsule volume in cubic metres.</summary>
		static float Volume( RagdollBody body )
		{
			float r = body.Radius / InchesPerMetre, length = Vector3.Distance( body.A, body.B ) / InchesPerMetre;
			return MathF.PI * r * r * ( length + r * 4f / 3f );
		}

		/// <summary>
		/// The volume the solid triangles enclose, in cubic metres (the divergence theorem: the sum of each triangle's signed
		/// tetrahedron with the origin). Exact for a closed surface; open seams make it a little off.
		/// </summary>
		static float EnclosedVolume( CharacterGeometry geometry )
		{
			double sum = 0;
			var points = geometry.SolidPoints;
			var indices = geometry.SolidIndices;
			var origin = ( geometry.Min + geometry.Max ) * 0.5f;
			for ( int i = 0; i + 2 < indices.Count; i += 3 )
			{
				var a = points[indices[i]] - origin;
				var b = points[indices[i + 1]] - origin;
				var c = points[indices[i + 2]] - origin;
				sum += Vector3.Dot( a, Vector3.Cross( b, c ) ) / 6.0;
			}
			double cubic = InchesPerMetre * (double)InchesPerMetre * InchesPerMetre;
			return (float)( Math.Abs( sum ) / cubic );
		}

		/// <summary>Kilograms: the most an ordinary ragdoll weighs, and the most a huge one does (above the first).</summary>
		const float HeavyMass = 2000f, HugeMass = 50000f;

		/// <summary>A huge ragdoll's bodies weigh at least the heaviest's share of this (joint solvers dislike large mass ratios).</summary>
		const float MassRatio = 30f;

		/// <summary>Inches from the head bone to the top of the head.</summary>
		const float HeadTop = 5f;

		/// <summary>The total from the character's size, split by human mass shares (named) or capsule volume.</summary>
		static void SplitMass( CharacterRagdoll ragdoll, CharacterGeometry geometry )
		{
			if ( ragdoll.Bodies.Count == 0 ) return;
			float volume = 0;
			foreach ( var body in ragdoll.Bodies ) volume += Volume( body );

			// Upright: the head well above the pelvis, at the top of the model
			var bones = geometry.Bones;
			int head = -1, pelvis = -1;
			for ( int i = 0; i < ragdoll.Bodies.Count; i++ )
			{
				if ( ragdoll.Bodies[i].Role == "head" ) head = ragdoll.Bodies[i].Bone;
				if ( ragdoll.Bodies[i].Role == "pelvis" ) pelvis = ragdoll.Bodies[i].Bone;
			}
			float height = Height( geometry );
			bool upright = head >= 0 && pelvis >= 0 && bones[head].Position.Z - bones[pelvis].Position.Z > 0.25f * height;
			float metres = height / InchesPerMetre;
			// Also upright: something carried above the head (Survive's Bomber and its sac) makes the model taller than the
			// person; judged from the head instead, with the head roughly over the pelvis (a horse's head is far ahead of
			// its hips), and weighed by the height to the top of the head
			if ( !upright && head >= 0 && pelvis >= 0 )
			{
				var h = bones[head].Position;
				var p = bones[pelvis].Position;
				float rise = h.Z - p.Z, toHead = h.Z - geometry.Min.Z, aside = new Vector2( h.X - p.X, h.Y - p.Y ).Length();
				if ( rise > 0.25f * toHead && aside < rise && toHead > 0.5f * height )
				{
					upright = true;
					metres = MathF.Min( height, toHead + HeadTop ) / InchesPerMetre;
				}
			}
			// Not upright: the water-weight of what the solid skin encloses (closed meshes; fur cards aren't solid), or of the
			// capsules when the skin encloses nothing sensible (their overlaps make that an overestimate)
			ragdoll.SkinVolume = EnclosedVolume( geometry );
			float total = upright ? 75f * MathF.Pow( metres / 1.75f, 3 ) : 1000f * ( ragdoll.SkinVolume > 0.01f * volume ? ragdoll.SkinVolume : volume );
			// Huge things (a whale, Survive's kaiju, bosses and machines) weigh more than the 2 t a person-sized ragdoll is
			// capped at; their light bodies are raised to a share of the heaviest so the joints between them stay stable
			bool huge = total > HeavyMass;
			total = Math.Clamp( total, 5f, huge ? HugeMass : HeavyMass );

			float shares = 0;
			foreach ( var body in ragdoll.Bodies ) shares += Share( body, upright );
			float heaviest = 0;
			foreach ( var body in ragdoll.Bodies )
			{
				float share = Share( body, upright );
				body.Mass = MathF.Max( shares > 0 ? total * share / shares : total / ragdoll.Bodies.Count, 1f );
				heaviest = MathF.Max( heaviest, body.Mass );
			}
			foreach ( var body in ragdoll.Bodies )
			{
				if ( huge ) body.Mass = MathF.Max( body.Mass, heaviest / MassRatio );
				ragdoll.TotalMass += body.Mass;
			}
			// Raising the light bodies can push a huge one past the cap (Shagohod: 57 t); scale it back, ratios kept
			if ( huge && ragdoll.TotalMass > HugeMass )
			{
				float scale = HugeMass / ragdoll.TotalMass;
				ragdoll.TotalMass = 0;
				foreach ( var body in ragdoll.Bodies )
				{
					body.Mass *= scale;
					ragdoll.TotalMass += body.Mass;
				}
			}

			float Share( RagdollBody body, bool human )
			{
				if ( human )
					foreach ( var role in Roles )
						if ( role.Name == body.Role ) return role.Share;
				return Volume( body ) + 1e-6f;
			}
		}
	}
}
