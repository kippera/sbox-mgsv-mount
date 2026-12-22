using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// Snake's arms for one gun family in first person (stage 5c, <see cref="PlayerArms"/>): his body and bionic arm cut down
/// to the arms and hands, with the family's own clips baked in ("idle": the aim, the shot's first frame held; "fire";
/// "reload" when it has one), each placed so his eyes are at the model's origin looking down +X along the barrel. The
/// gun goes on the right hand at <see cref="SoldierArms.HandOffset"/> (<see cref="Npc.MgsvGun"/> does that).
/// Registered as player/arms_&lt;family&gt;.vmdl for every family a player gun uses and the game has clips for.
/// </summary>
internal sealed class PlayerArmsLoader( string family, bool cocking ) : ResourceLoader<FoxMount>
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

	public const string Idle = "idle", Fire = "fire", Reload = "reload";

	/// <summary>The resource path of a family's arms (under the mount).</summary>
	public static string PathFor( string family ) => $"player/arms_{family}.vmdl";

	/// <summary>Where the gun sits in each arms model at rest (its idle), by model path: the view raises it to the eye from there.</summary>
	static readonly Dictionary<string, (Transform Resting, Transform InHand)> restingGuns = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Snake's left hand in the gun's space on each frame of a family's reload, once its arms are built: where the magazine goes.</summary>
	static readonly Dictionary<string, BoneTransform[]> reloadHands = new( StringComparer.OrdinalIgnoreCase ), emptyHands = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>How the gun moves off the right hand (the left holding it) through a family's shot and reload, once its arms are built.</summary>
	static readonly Dictionary<string, (BoneTransform[] Fire, BoneTransform[] Reload, BoneTransform[] ReloadEmpty)> gunShifts = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The gun's moves off the right hand in the family's shot and reloads (<see cref="PlayerArms.GunShift"/>; null where it stays on it).</summary>
	public static (BoneTransform[] Fire, BoneTransform[] Reload, BoneTransform[] ReloadEmpty) GunShifts( string family )
	{
		lock ( gunShifts ) return family is not null && gunShifts.TryGetValue( family, out var shifts ) ? shifts : (null, null, null);
	}

	/// <summary>The gun's move off the right hand each frame of a clip ("fire", "reload_empty"), by arms model path and clip name.</summary>
	static readonly Dictionary<string, Dictionary<string, Transform[]>> gunMoves = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Where the gun goes from the right hand each frame of one of a loaded arms model's clips (the left hand holding it
	/// while the right works the bolt); null where it stays in the right hand.
	/// </summary>
	public static Transform[] GunMovesOf( string modelPath, string clip )
	{
		lock ( gunMoves ) return modelPath is not null && clip is not null && gunMoves.TryGetValue( modelPath, out var byClip ) && byClip.TryGetValue( clip, out var moves ) ? moves : null;
	}

	/// <summary>
	/// The left hand's place in the gun's space through the family's reload (<see cref="PlayerArms.HandInGun"/>; its reload
	/// from empty with <paramref name="empty"/>), or null before its arms are built.
	/// </summary>
	public static BoneTransform[] ReloadHand( string family, bool empty = false )
	{
		var hands = empty ? emptyHands : reloadHands;
		lock ( hands ) return family is not null && hands.TryGetValue( family, out var hand ) ? hand : null;
	}

	/// <summary>
	/// The gun's place in a loaded arms model at rest, from the eyes (forward, left, up; inches), and on the right hand
	/// bone (<see cref="PlayerArms.GripInHand"/>: the soldiers' grip, centred in Snake's fist).
	/// </summary>
	/// <summary>The sounds Snake's clips post (seconds into the clip at its own speed, Wwise event), by arms model path and clip name.</summary>
	static readonly Dictionary<string, Dictionary<string, (float Seconds, uint Event)[]>> clipSounds = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The sounds of one of a loaded arms model's clips ("fire", "reload"), in time order; empty when none.</summary>
	public static (float Seconds, uint Event)[] SoundsOf( string modelPath, string clip )
	{
		lock ( clipSounds ) return modelPath is not null && clipSounds.TryGetValue( modelPath, out var byClip ) && byClip.TryGetValue( clip, out var sounds ) ? sounds : Array.Empty<(float, uint)>();
	}

	/// <summary>The lengths of a loaded arms model's clips (seconds at their own speed), by model path and clip name.</summary>
	static readonly Dictionary<string, Dictionary<string, float>> clipLengths = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>How long one of a loaded arms model's clips runs at its own speed, in seconds; 0 when it has no such clip.</summary>
	public static float LengthOf( string modelPath, string clip )
	{
		lock ( clipLengths ) return modelPath is not null && clipLengths.TryGetValue( modelPath, out var byClip ) && byClip.TryGetValue( clip, out var seconds ) ? seconds : 0f;
	}

	public static bool TryGetGun( string modelPath, out Transform resting, out Transform inHand )
	{
		lock ( restingGuns )
		{
			bool found = restingGuns.TryGetValue( modelPath, out var gun );
			(resting, inHand) = gun;
			return found;
		}
	}

	/// <summary>Registers the arms of every family among <paramref name="families"/> that has the game's clips; returns them by family.</summary>
	internal static Dictionary<string, string> Register( FoxMount host, MountContext context, HashSet<string> taken, IEnumerable<(string Family, bool Cocking)> families )
	{
		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var group in families.Where( f => f.Family != null ).GroupBy( f => f.Family, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( PlayerArms.ArchiveFor( group.Key, p => Exists( host, p ) ) is null ) continue;
			string path = PathFor( group.Key );
			if ( !taken.Add( path ) ) continue;
			// A family whose guns mostly cycle by hand shows the shot that works the bolt
			bool cocking = group.Count( f => f.Cocking ) * 2 > group.Count();
			context.Add( ResourceType.Model, path, new PlayerArmsLoader( group.Key, cocking ) { Flags = ResourceFlags.DeveloperOnly } );
			result[group.Key] = $"mount://{host.Ident}/{path}";
		}
		return result;
	}

	static bool Exists( FoxMount host, string path ) => host.Packages?.TryGet( path, out _ ) == true || host.Files?.TryGet( path, out _ ) == true;

	byte[] Read( string path )
	{
		if ( Host.Packages is { } packages && packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return Host.Files is { } files && files.TryGet( path, out var location ) ? location.Read() : null;
	}

	protected override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var builder = Model.Builder.WithName( Path );
		CharacterGeometry geometry;
		PlayerArmClips clips;
		var problems = new List<string>();
		try
		{
			geometry = CharacterLoader.Builders.For( Host ).Build( PlayerArms.Recipe() );
			PlayerArms.KeepArms( geometry );
			clips = PlayerArms.Clips( family, cocking, Read, geometry, problems );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{Host.LogName}: Snake's arms for {family}: couldn't build them; first person shows the gun alone" );
			return builder.Create();
		}
		if ( geometry.IsEmpty || clips?.Fire is null || geometry.Bones.Count > CharacterBuilder.MaxBones )
		{
			Log.Warning( $"{Host.LogName}: Snake's arms for {family}: nothing to show ({string.Join( "; ", problems.Concat( geometry.Problems ).Take( 4 ) )}); first person shows the gun alone" );
			return builder.Create();
		}

		foreach ( var bone in geometry.Bones )
			builder.AddBone( bone.Name, ToEngine( bone.Position ), Rotation.Identity, bone.Parent >= 0 ? geometry.Bones[bone.Parent].Name : null );

		// In front of the eyes whatever they do: never culled
		var bounds = new BBox( new Vector3( -60f ), new Vector3( 60f ) );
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

		// The aim (the shot's first frame, held) first, so it's what plays by default
		var idle = PlayerArms.Append( clips.Fire, clips.Fire );
		MotionLibrary.Hold( idle, 0 );
		idle.Name = Idle;
		var placed = new List<string>();
		var twins = PlayerArms.Twins( geometry );
		// The arms are placed by where the hand puts the gun; then the gun alone moves by the nudge
		var centred = PlayerArms.GripInHand( geometry, idle, out float sideways );
		PlayerArms.ViewPlace( geometry, idle, centred, out var unmoved );
		var shift = PlayerArms.ViewShift( unmoved, PlayerArms.RestingGripFor( family ) );
		var grip = PlayerArms.GripInHand( geometry, idle, PlayerArms.GripNudge, out _ );
		PlayerArms.ViewPlace( geometry, idle, grip, out var resting );
		lock ( restingGuns ) restingGuns[$"mount://{Host.Ident}/{PathFor( family )}"] = (AnimationBaker.ToEngine( shift.Then( resting ) ), AnimationBaker.ToEngine( grip ));
		// A bolt worked after the shot: the right hand leaves the grip and the left holds the gun (only there: elsewhere the
		// left hand takes a gun in a grip of its own, as a revolver's reload does, and the right hand keeps it)
		var fireShift = cocking ? PlayerArms.GunShift( geometry, clips.Fire, grip, out _ ) : null;
		// The sounds the clips post (the magazine out and in, the slide let go, the bolt worked)
		if ( PlayerArms.Pick( family, cocking, Read ) is { } picks )
		{
			var byClip = new Dictionary<string, (float, uint)[]>( StringComparer.Ordinal )
			{
				[Fire] = PlayerArms.Sounds( picks, new[] { picks.Fire } ),
				[Reload] = PlayerArms.Sounds( picks, picks.Reload ),
				[GunMotion.ReloadEmpty] = PlayerArms.Sounds( picks, picks.ReloadEmpty ),
			};
			lock ( clipSounds ) clipSounds[$"mount://{Host.Ident}/{PathFor( family )}"] = byClip;
		}
		// The reload from empty works the bolt too
		var emptyShift = cocking && clips.ReloadEmpty is not null ? PlayerArms.GunShift( geometry, clips.ReloadEmpty, grip, out _ ) : null;
		lock ( gunShifts ) gunShifts[family] = (fireShift, null, emptyShift);
		var moves = new Dictionary<string, Transform[]>( StringComparer.Ordinal );
		if ( fireShift is not null ) moves[Fire] = fireShift.Select( AnimationBaker.ToEngine ).ToArray();
		if ( emptyShift is not null ) moves[GunMotion.ReloadEmpty] = emptyShift.Select( AnimationBaker.ToEngine ).ToArray();
		lock ( gunMoves ) gunMoves[$"mount://{Host.Ident}/{PathFor( family )}"] = moves;
		if ( clips.Reload is not null && PlayerArms.HandsMagazineOut( family ) && PlayerArms.HandInGun( geometry, clips.Reload, grip ) is { } hand )
			lock ( reloadHands ) reloadHands[family] = hand;
		if ( clips.ReloadEmpty is not null && PlayerArms.HandsMagazineOut( family ) && PlayerArms.HandInGun( geometry, clips.ReloadEmpty, grip ) is { } emptyHand )
			lock ( emptyHands ) emptyHands[family] = emptyHand;
		var lengths = new Dictionary<string, float>( StringComparer.Ordinal );
		foreach ( var clip in clips.All ) lengths[clip.Name] = clip.FrameCount / 60f;
		lock ( clipLengths ) clipLengths[$"mount://{Host.Ident}/{PathFor( family )}"] = lengths;
		foreach ( var clip in new[] { idle, clips.Fire, clips.Reload, clips.ReloadEmpty } )
		{
			if ( clip is null ) continue;
			var place = shift.Then( PlayerArms.ClipPlace( geometry, family, clip, idle, grip ) );
			Bake( builder, geometry, clip, place, twins );
			placed.Add( $"{clip.Name} = {clip.Source.Substring( clip.Source.IndexOf( '#' ) + 1 )} ({clip.FrameCount} frames)" );
		}

		var result = builder.Create();
		Log.Info( $"{Host.LogName}: Snake's arms for {family} in {timer.ElapsedMilliseconds} ms: {geometry.TriangleCount} triangles, grip {sideways:0.0} in left of the hand's line, {string.Join( ", ", placed )}" );
		foreach ( var problem in problems.Distinct().Take( 6 ) ) Log.Warning( $"{Host.LogName}: Snake's arms for {family}: {problem}" );
		return result;
	}

	/// <summary>The clip as a model animation, every root moved by <paramref name="place"/> (the eyes to the origin, then the view's shift), the bionic fingers following.</summary>
	static void Bake( ModelBuilder builder, CharacterGeometry geometry, AnimationClip clip, BoneTransform place, Dictionary<int, int> twins )
	{
		var pose = new CharacterPose( geometry, clip, CharacterPose.RootMotion.Keep );
		var locals = new BoneTransform[geometry.Bones.Count];
		var frame = new Transform[geometry.Bones.Count];
		var animation = builder.AddAnimation( clip.Name, clip.FrameRate > 0 ? clip.FrameRate : 60 ).WithLooping( clip.Name == Idle );
		int frames = Math.Max( pose.FrameCount, 2 );
		for ( int f = 0; f < frames; f++ )
		{
			PlayerArms.Frame( pose, f, place, twins, locals );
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
