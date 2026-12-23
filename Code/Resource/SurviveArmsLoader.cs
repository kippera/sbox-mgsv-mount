using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The survivor's arms for one kind of Survive weapon in first person (stage S5, <see cref="SurviveArms"/>): the avatar
/// (male or female) cut down to the arms and hands, with the kind's clips baked in view space (the eyes at the model's
/// origin, looking down +X). Melee classes and the bow play first-person motion made for them
/// (<see cref="SurviveFirstPerson"/>: the weapon's grip keyed in view, the arms solved to it; "idle", "draw", "holster",
/// "combo1-3", "charge_start", "charge_loop", "charge_hold", "charge_cancel", "charged"; the bow's "idle", "draw",
/// "bow_draw", "bow_hold", "bow_release", "bow_recover"), the fingers closed as the game's own clips for the class close
/// them; a gun family plays the player gun clips Survive ships again from The Phantom Pain, through
/// <see cref="PlayerArms"/> as Snake's arms do ("idle", "fire", "reload", "reload_empty"). Built the first time a
/// weapon of the kind is taken in hand; what the weapon needs to sit in the hand (<see cref="InfoOf"/>) is kept by
/// model path. Anything missing gives an empty model, and the weapon shows alone. Registered as
/// player/survive_arms_&lt;m|f&gt;_&lt;kind or family&gt;.vmdl.
/// </summary>
internal sealed class SurviveArmsLoader( SurviveArmsKind kind, string family, bool cocking, bool female ) : ResourceLoader<FoxMount>
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	/// <summary>What a weapon needs to ride a built arms model: the hands' connection points, the bow's grip, the gun's place.</summary>
	public sealed class Info
	{
		/// <summary>
		/// Where a weapon's right_hand and left_hand points go on their hand bones (engine units, the bones' space): the
		/// body's CNP_RIGHT_HAND and CNP_LEFT_HAND, turned for a melee class as its weapons sit in the fist
		/// (<see cref="SurviveFirstPerson.RightGrip"/>).
		/// </summary>
		public Transform RightPoint, LeftPoint;

		/// <summary>The bow: where its left_hand point goes on the left hand bone and how it's turned (<see cref="SurviveFirstPerson.BowGrip"/>).</summary>
		public Transform BowGrip;

		/// <summary>A gun: where it sits in the model at rest (from the eyes) and on the right hand bone.</summary>
		public Transform RestingGun, GunInHand;

		/// <summary>
		/// A cocking gun's moves off the right hand (in the gun's own space) each frame of its shot and its reload from
		/// empty, by clip name: the right hand works the bolt and the left keeps the gun (<see cref="PlayerArms.GunShift"/>).
		/// </summary>
		public readonly Dictionary<string, Transform[]> GunShifts = new( StringComparer.Ordinal );

		/// <summary>The clips' lengths at their own speed (seconds), by name.</summary>
		public readonly Dictionary<string, float> Lengths = new( StringComparer.Ordinal );
	}

	static readonly Dictionary<string, Info> infos = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>What a loaded arms model's weapon needs (null before it's built, or when it couldn't be).</summary>
	public static Info InfoOf( string modelPath )
	{
		lock ( infos ) return modelPath is not null && infos.TryGetValue( modelPath, out var info ) ? info : null;
	}

	/// <summary>The resource path (under the mount) of a kind's arms; <paramref name="family"/> names a gun family's.</summary>
	public static string PathFor( SurviveArmsKind kind, string family, bool female ) =>
		$"player/survive_arms_{( female ? "f" : "m" )}_{( kind == SurviveArmsKind.Gun ? family : kind.ToString().ToLowerInvariant() )}.vmdl";

	/// <summary>
	/// Registers the male and female arms for every kind among <paramref name="weapons"/> that has its clips: by melee
	/// or bow kind ("OneHanded", ...) or gun family ("ar00"), the two mount paths (null where there are none).
	/// </summary>
	internal static Dictionary<string, (string Male, string Female)> Register( FoxMount host, MountContext context, HashSet<string> taken, IEnumerable<SurviveWeapon> weapons )
	{
		var result = new Dictionary<string, (string, string)>( StringComparer.OrdinalIgnoreCase );
		if ( !Exists( host, SurviveArms.Rig ) ) return result;
		bool[] sexes = { false, true };
		var withBodies = sexes.Where( f => SurviveArms.RecipeModels( f ).All( m => Exists( host, m ) ) ).ToHashSet();
		if ( withBodies.Count == 0 ) return result;
		var list = weapons.ToList();

		// Melee classes and the bow: Survive's own clips
		if ( Exists( host, SurviveWeaponClips.Archive ) )
			foreach ( var kind in list.Select( w => SurviveArms.KindOf( w.Class ) ).Where( k => k is not null ).Select( k => k.Value ).Distinct() )
				result[kind.ToString()] = Add( host, context, taken, withBodies, kind, null, false );

		// Gun families: The Phantom Pain's player clips (the slingshot's own)
		foreach ( var group in list.Where( w => w.IsGun ).GroupBy( SurviveArms.Family, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( group.Key is null ) continue;
			string clipFamily = SurviveArms.ClipFamily( group.Key, p => Exists( host, p ) ? Array.Empty<byte>() : null, out var probe );
			if ( PlayerArms.ArchiveFor( clipFamily, p => probe( p ) != null ) is null ) continue;
			bool cocks = group.Count( w => w.Trigger == SurviveTrigger.Cocking ) * 2 > group.Count();
			result[group.Key] = Add( host, context, taken, withBodies, SurviveArmsKind.Gun, group.Key, cocks );
		}
		return result;
	}

	static (string, string) Add( FoxMount host, MountContext context, HashSet<string> taken, HashSet<bool> withBodies, SurviveArmsKind kind, string family, bool cocks )
	{
		var paths = new string[2];
		for ( int i = 0; i < 2; i++ )
		{
			bool female = i == 1;
			string path = PathFor( kind, family, female );
			if ( !withBodies.Contains( female ) || !taken.Add( path ) ) continue;
			context.Add( ResourceType.Model, path, new SurviveArmsLoader( kind, family, cocks, female ) { Flags = ResourceFlags.DeveloperOnly } );
			paths[i] = $"mount://{host.Ident}/{path}";
		}
		return (paths[0], paths[1]);
	}

	static bool Exists( FoxMount host, string path ) => host.Packages?.TryGet( path, out _ ) == true || host.Files?.TryGet( path, out _ ) == true;

	byte[] Read( string path )
	{
		if ( Host.Packages is { } packages && packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return Host.Files is { } files && files.TryGet( path, out var location ) ? location.Read() : null;
	}

	string Who => $"the survivor's arms ({( female ? "female" : "male" )}) for {( kind == SurviveArmsKind.Gun ? family : kind.ToString() )}";

	protected override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var builder = Model.Builder.WithName( Path );
		var problems = new List<string>();
		var info = new Info();
		CharacterGeometry geometry;
		var baked = new List<Baked>();
		try
		{
			geometry = CharacterLoader.Builders.For( Host ).Build( SurviveArms.Recipe( female ) );
			SurviveArms.Trim( geometry, kind );
			if ( geometry.IsEmpty || geometry.Bones.Count > CharacterBuilder.MaxBones )
			{
				Log.Warning( $"{Host.LogName}: {Who}: nothing to show ({string.Join( "; ", geometry.Problems.Take( 4 ) )}); first person shows the weapon alone" );
				return builder.Create();
			}
			var (right, left) = SurviveArms.HandPoints( Read );
			bool gun = kind == SurviveArmsKind.Gun;
			info.RightPoint = AnimationBaker.ToEngine( gun ? right : SurviveFirstPerson.RightGrip( right, kind, geometry ) );
			info.LeftPoint = AnimationBaker.ToEngine( gun ? left : SurviveFirstPerson.LeftGrip( left, kind, geometry ) );
			if ( gun ) PlanGun( geometry, info, baked, problems );
			else PlanClips( geometry, right, left, info, baked, problems );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: {Who}: couldn't build them; first person shows the weapon alone" );
			return builder.Create();
		}
		if ( baked.Count == 0 )
		{
			Log.Warning( $"{Host.LogName}: {Who}: no clips ({string.Join( "; ", problems.Take( 4 ) )}); first person shows the weapon alone" );
			return builder.Create();
		}

		foreach ( var bone in geometry.Bones )
			builder.AddBone( bone.Name, ToEngine( bone.Position ), Rotation.Identity, bone.Parent >= 0 ? geometry.Bones[bone.Parent].Name : null );

		// In front of the eyes whatever they do: never culled
		var bounds = new BBox( new Vector3( -80f ), new Vector3( 80f ) );
		foreach ( var batch in geometry.Batches )
		{
			var source = batch.Mesh;
			var vertices = new Vertex[source.Positions.Count];
			for ( int i = 0; i < vertices.Length; i++ )
			{
				var t = source.Tangents[i];
				vertices[i] = new Vertex
				{
					Position = ToEngine( source.Positions[i] ),
					Normal = ToEngine( source.Normals[i] ),
					Tangent = new Vector4( t.X, t.Y, t.Z, t.W ),
					Uv = new Vector2( source.Uvs[i].X, source.Uvs[i].Y ),
					Uv2 = i < source.Uvs2.Count ? new Vector2( source.Uvs2[i].X, source.Uvs2[i].Y ) : Vector2.Zero,
				};
				(vertices[i].Bones, vertices[i].Weights) = Pack( batch, i );
			}
			var mesh = new Mesh( Host.GetMaterial( source.Surface, batch.Package, problems ) );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( source.Indices.Count, source.Indices );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}

		// The idle first: it plays by default
		foreach ( var clip in baked )
		{
			Bake( builder, geometry, clip );
			info.Lengths[clip.Name] = clip.Frames / clip.Rate;
		}
		var result = builder.Create();
		lock ( infos ) infos[$"mount://{Host.Ident}/{PathFor( kind, family, female )}"] = info;
		Log.Info( $"{Host.LogName}: {Who} in {timer.ElapsedMilliseconds} ms: {geometry.TriangleCount} triangles, {string.Join( ", ", baked.Select( b => $"{b.Name} ({b.Frames})" ) )}" );
		foreach ( var problem in problems.Distinct().Take( 6 ) ) Log.Warning( $"{Host.LogName}: {Who}: {problem}" );
		return result;
	}

	/// <summary>One clip to bake: its name, frames and rate, whether it loops, and each frame's local bone transforms.</summary>
	sealed record Baked( string Name, int Frames, float Rate, bool Looping, Action<int, BoneTransform[]> Frame );

	/// <summary>
	/// A melee class's or the bow's first-person clips (<see cref="SurviveFirstPerson"/>), the fingers closed as the class's
	/// own game clip closes them (SsdPlayer_layers.mtar; left open when it can't be read).
	/// </summary>
	void PlanClips( CharacterGeometry geometry, BoneTransform rightPoint, BoneTransform leftPoint, Info info, List<Baked> baked, List<string> problems )
	{
		AnimationClip rightFingers = null, leftFingers = null;
		try
		{
			var archive = Read( SurviveWeaponClips.Archive ) is { } data ? MtarFile.Read( data ) : null;
			var rig = Read( SurviveArms.Rig ) is { } rigData ? FoxRig.Read( rigData ) : null;
			var (right, left) = SurviveFirstPerson.FingerClips( kind );
			rightFingers = SurviveArms.Decode( archive, rig, geometry, right, "fingers" );
			leftFingers = SurviveArms.Decode( archive, rig, geometry, left, "fingers" );
		}
		catch ( Exception e ) when ( e is System.IO.InvalidDataException or InvalidOperationException ) { problems.Add( $"the fingers' clips: {e.Message}" ); }
		if ( rightFingers is null || leftFingers is null ) problems.Add( "the fingers' clips not found; the hands open" );
		if ( kind == SurviveArmsKind.Bow ) info.BowGrip = AnimationBaker.ToEngine( SurviveFirstPerson.BowGrip( leftPoint, geometry ) );
		foreach ( var clip in SurviveFirstPerson.Bake( kind, geometry, rightPoint, leftPoint, rightFingers, leftFingers, SwingMotion() ) )
		{
			var locals = clip.Locals;
			baked.Add( new Baked( clip.Clip.Name, clip.Clip.Frames, SurviveClip.FramesPerSecond, clip.Clip.Looping, ( f, into ) => Array.Copy( locals[Math.Clamp( f, 0, locals.Length - 1 )], into, into.Length ) ) );
		}
		if ( baked.Count == 0 ) problems.Add( "the arms' bones not found" );
	}

	static SurviveFpMotion swings;

	/// <summary>
	/// The swings of s&amp;box's own crowbar (<see cref="SurviveFpMotion"/>), sampled from its installed clips once; null where
	/// they aren't there (they come with the sandbox game), and the swung weapons then play the mount's keyed swings.
	/// The engine loads clips on the main thread only, so a weapon asks for them before it loads its arms.
	/// </summary>
	public static SurviveFpMotion SwingMotion()
	{
		if ( swings is not null ) return swings.Complete ? swings : null;
		var motion = new SurviveFpMotion();
		try
		{
			foreach ( var name in SurviveFpMotion.All )
			{
				var clip = Sandbox.Animation.Clip.Load( $"{SurviveFpMotion.Folder}{name}.anim" );
				if ( clip is null || clip.IsError || !clip.IsBound || clip.Skeleton is not { IsError: false } skeleton ) return null;
				var bones = skeleton.Bones.ToArray();
				Transform At( string bone, float time )
				{
					var at = bones.First( b => b.Name == bone );
					var place = clip.GetLocalTransform( time, at.Index );
					while ( at.ParentIndex >= 0 )
					{
						at = bones[at.ParentIndex];
						place = clip.GetLocalTransform( time, at.Index ).ToWorld( place );
					}
					return place;
				}
				var frames = new SurviveFpMotion.Moment[Math.Max( 1, clip.FrameCount )];
				for ( int f = 0; f < frames.Length; f++ )
				{
					float time = frames.Length < 2 ? 0f : f / ( frames.Length - 1f );
					var weapon = At( SurviveFpMotion.Weapon, time );
					frames[f] = SurviveFpMotion.Moment.From( new BoneTransform( weapon.Position, new System.Numerics.Quaternion( weapon.Rotation.x, weapon.Rotation.y, weapon.Rotation.z, weapon.Rotation.w ) ),
						At( SurviveFpMotion.Shoulder, time ).Position, At( SurviveFpMotion.Elbow, time ).Position );
				}
				motion.Add( name, frames, clip.Duration );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( e, "FoxEngine: s&box's crowbar swings couldn't be read; Survive's melee weapons play the mount's own" );
			return null;
		}
		swings = motion;
		Log.Info( $"FoxEngine: Survive's swung weapons move as s&box's crowbar ({motion.Seconds( SurviveFpMotion.Swings[0] ):0.00} s a swing)" );
		return motion.Complete ? motion : null;
	}

	/// <summary>A gun family's clips (The Phantom Pain's, Survive's copies; the slingshot's own) placed as Snake's are.</summary>
	void PlanGun( CharacterGeometry geometry, Info info, List<Baked> baked, List<string> problems )
	{
		string clipFamily = SurviveArms.ClipFamily( family, Read, out var reader );
		var clips = PlayerArms.Clips( clipFamily, cocking, reader, geometry, problems );
		if ( clips?.Fire is null ) return;
		// The aim (the shot's first frame, held) first; the arms placed by where the hand puts the gun, as PlayerArmsLoader does
		var idle = PlayerArms.Append( clips.Fire, clips.Fire );
		MotionLibrary.Hold( idle, 0 );
		idle.Name = PlayerArmsLoader.Idle;
		var centred = PlayerArms.GripInHand( geometry, idle, out _ );
		PlayerArms.ViewPlace( geometry, idle, centred, out var unmoved );
		var shift = PlayerArms.ViewShift( unmoved, SurviveArms.RestingGripFor( clipFamily ) );
		var grip = PlayerArms.GripInHand( geometry, idle, PlayerArms.GripNudge, out _ );
		PlayerArms.ViewPlace( geometry, idle, grip, out var resting );
		info.RestingGun = AnimationBaker.ToEngine( shift.Then( resting ) );
		info.GunInHand = AnimationBaker.ToEngine( grip );
		var twins = PlayerArms.Twins( geometry );
		var rest = shift.Then( resting ).Position;
		foreach ( var clip in new[] { idle, clips.Fire, clips.Reload, clips.ReloadEmpty } )
		{
			if ( clip is null ) continue;
			var place = shift.Then( PlayerArms.ClipPlace( geometry, clipFamily, clip, idle, grip ) );
			if ( clip == idle )
			{
				baked.Add( Placed( geometry, clip, _ => place, twins ) );
				continue;
			}
			// The shot and the reloads keep the gun in view (SurviveArms.GunPlaces)
			var (keep, free) = SurviveArms.GunHold( family, clip != clips.Fire );
			var places = SurviveArms.GunPlaces( geometry, clip, place, grip, rest, keep, free );
			baked.Add( Placed( geometry, clip, f => places[Math.Clamp( f, 0, places.Length - 1 )], twins ) );
			// A bolt worked (the shot, the reload from empty): the left hand keeps the gun, as Snake's arms do
			if ( cocking && ( clip == clips.Fire || clip == clips.ReloadEmpty ) && PlayerArms.GunShift( geometry, clip, grip, out _ ) is { } gunShift )
				info.GunShifts[clip.Name] = gunShift.Select( AnimationBaker.ToEngine ).ToArray();
		}
	}

	/// <summary>A game clip to bake, every root moved by its frame's place and the twins copied (<see cref="PlayerArms.Frame"/>).</summary>
	static Baked Placed( CharacterGeometry geometry, AnimationClip clip, Func<int, BoneTransform> placeAt, Dictionary<int, int> twins )
	{
		var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
		return new Baked( clip.Name, pose.FrameCount, clip.FrameRate > 0 ? clip.FrameRate : 60f, clip.Looping, ( f, locals ) =>
		{
			int at = Math.Min( f, pose.FrameCount - 1 );
			PlayerArms.Frame( pose, at, placeAt( at ), twins, locals );
		} );
	}

	/// <summary>A clip as a model animation (at least two frames).</summary>
	static void Bake( ModelBuilder builder, CharacterGeometry geometry, Baked clip )
	{
		var locals = new BoneTransform[geometry.Bones.Count];
		var frame = new Transform[geometry.Bones.Count];
		var animation = builder.AddAnimation( clip.Name, clip.Rate ).WithLooping( clip.Looping || clip.Name == SurviveArms.Names.Idle );
		int frames = Math.Max( clip.Frames, 2 );
		for ( int f = 0; f < frames; f++ )
		{
			clip.Frame( Math.Min( f, clip.Frames - 1 ), locals );
			for ( int b = 0; b < locals.Length; b++ ) frame[b] = AnimationBaker.ToEngine( locals[b] );
			animation.AddFrame( frame );
		}
	}

	/// <summary>A vertex's four influences as byte bone indices and byte weights summing to 255.</summary>
	static (Color32, Color32) Pack( CharacterBatch batch, int vertex )
	{
		Span<byte> index = stackalloc byte[4];
		Span<byte> weight = stackalloc byte[4];
		int sum = 0;
		for ( int k = 0; k < 4; k++ )
		{
			index[k] = (byte)Math.Clamp( batch.Bones[vertex * 4 + k], 0, 255 );
			weight[k] = (byte)MathF.Round( batch.Weights[vertex * 4 + k] * 255 );
			sum += weight[k];
		}
		weight[0] = (byte)Math.Clamp( weight[0] + 255 - sum, 0, 255 );
		return (new Color32( index[0], index[1], index[2], index[3] ), new Color32( weight[0], weight[1], weight[2], weight[3] ));
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}
