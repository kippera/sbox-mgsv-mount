using System.Threading.Tasks;
using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A level's own effects (<see cref="MapEffects"/>) round the camera of this machine: water running off roofs, smoke, the
/// glare of lamps, sparks; and its rain, which falls in boxes ahead of the camera as the game's does, but only where
/// nothing is above. Nothing of it is saved or goes over the network.
/// </summary>
[Title( "MGSV Map Effects" ), Category( "Metal Gear Solid V" ), Icon( "water_drop" )]
public sealed class MgsvMapEffects : Component
{
	[ConVar( "mgsv_map_effects", ConVarFlags.Saved, Help = "Effects placed in MGSV maps (dripping water, smoke, sparks, the glare of lamps): 1 on, 0 off" )]
	public static bool Effects { get; set; } = true;

	[ConVar( "mgsv_map_rain", ConVarFlags.Saved, Help = "How clearly rain is seen on MGSV maps' rainy nights: 1 as made, more or less to taste, 0 none" )]
	public static float Rain { get; set; } = 1;

	const float Metre = FmdlCoordinates.Scale;

	/// <summary>Metres: how near an effect starts, how far it goes on, how many at once. What is seen from farther isn't worth its particles.</summary>
	const float Near = 40, Far = 48;
	const int Most = 24;

	/// <summary>The same where fires burn on platforms far off, each no more than two large sprites.</summary>
	const float FilmedNear = 350, FilmedFar = 380;
	const int FilmedMost = 160;
	bool filmed;

	/// <summary>How much of what is behind it a streak hides at the most.</summary>
	const float Clarity = 0.14f;

	/// <summary>Metres: nearer than the first a streak isn't seen, from the second on fully; right before the camera one would be a broad smear.</summary>
	const float Blurred = 0.8f, Sharp = 3.5f;

	[ConVar( "mgsv_map_lens", ConVarFlags.Saved, Help = "How clearly drops are seen on the camera's lens in the rain of MGSV maps: 1 as made, 0 none" )]
	public static float Lens { get; set; } = 1;

	/// <summary>The storm's lightning and the sounds of its thunder, once read; null without.</summary>
	internal (MapThunder Storm, string[] Sounds)? Thunder => loaded?.Map.Thunder is { } storm ? (storm, loaded.Thunder) : null;

	sealed class Placed
	{
		public string Name, Sound;
		public Vector3 At;
		public Rotation Turn;
		public Light Lamp;
		public FoxEffect Effect;
		public MgsvMapSounds.Held Held;
		public float Length;
		public RealTimeUntil NextSound;
	}

	/// <summary>All of it, read on a worker.</summary>
	sealed class Loaded
	{
		public MapEffects Map;
		public List<RainLayer> Layers = new();
		public List<byte[]> Streaks = new();
		public int StreakWidth, StreakHeight;

		/// <summary>The four drops of the lens, one picture each, and pixels across one.</summary>
		public readonly List<byte[]> Drops = new();
		public int DropSize;
		public string[] Thunder = Array.Empty<string>();
		public readonly Dictionary<string, (string Event, float Seconds)> Sounds = new();
	}

	struct Streak
	{
		public int Layer, Picture;
		public Vector3 At, Speed;
		public Vector2 Size;
		public Particle Particle;
	}

	FoxMount mount;
	FileIndex files;
	Task<Loaded> loading;
	Loaded loaded;
	bool failed;
	readonly List<Placed> placed = new();
	RealTimeUntil nextLook;

	Streak[] streaks;
	ParticleEffect[] pictures;
	GameObject rainRoot;
	/// <summary>A drop on the lens; its place and size are of the screen.</summary>
	struct Drop
	{
		public int Picture;
		public Vector2 At;
		public float Size, Life;
		public RealTimeSince Age;
	}

	readonly List<Drop> drops = new();
	Texture[] dropPictures;
	RealTimeUntil nextDrop;

	readonly FoxEffect[] splashes = new FoxEffect[4];
	FoxEffect spray;

	protected override void OnUpdate()
	{
		if ( failed || Application.IsDedicatedServer || loaded is null && !Load() ) return;
		if ( mount.Files != files )
		{
			Clear();
			loaded = null;
			return;
		}
		if ( Scene.Camera is not { } camera ) return;
		if ( nextLook )
		{
			nextLook = 0.25f;
			Look( camera.WorldPosition );
		}
		if ( loaded.Map.Rain is null ) return;
		if ( Rain <= 0 )
		{
			StopRain();
			return;
		}
		Fall( camera );
		Splash( camera );
		if ( loaded.Map.Lens is { } lens && loaded.Drops.Count > 0 ) Wet( camera, lens );
	}

	protected override void OnDisabled() => Clear();

	void Clear()
	{
		foreach ( var one in placed ) End( one );
		placed.Clear();
		StopRain();
	}

	bool Load()
	{
		if ( loading is null )
		{
			var environment = GetComponent<MgsvMapEnvironment>();
			mount = Sandbox.Mounting.Directory.Get( environment?.Mount ) as FoxMount;
			var map = MapCatalog.Find( environment?.Map );
			if ( mount is not { IsMounted: true, Files: not null } || map is null ) { failed = true; return false; }
			files = mount.Files;
			filmed = map.Filmed;
			loading = GameTask.RunInThreadAsync( () => Read( mount, map ) );
			return false;
		}
		if ( !loading.IsCompleted ) return false;
		var task = loading;
		loading = null;
		if ( task.IsFaulted || task.Result is null )
		{
			failed = true;
			Log.Warning( $"No effects on this level: {task.Exception?.InnerException?.Message ?? "it lists none"}" );
			return false;
		}
		loaded = task.Result;
		sinceLoaded = 0;
		var lamps = GetComponent<MgsvMapEnvironment>()?.Lamps;
		var lights = lamps.IsValid() ? lamps.GetComponentsInChildren<Light>( true ).Where( l => l is not DirectionalLight ).ToList() : new();
		foreach ( var effect in loaded.Map.Placed )
		{
			var one = new Placed { Name = effect.Name, At = new( effect.Position.X, effect.Position.Y, effect.Position.Z ), Turn = new( effect.Rotation.X, effect.Rotation.Y, effect.Rotation.Z, effect.Rotation.W ) };
			if ( loaded.Sounds.TryGetValue( effect.Name, out var sound ) ) (one.Sound, one.Length) = sound;
			// A lamp's glare goes out with it
			if ( effect.Glare && lights.MinBy( l => l.WorldPosition.DistanceSquared( one.At ) ) is { } lamp && lamp.WorldPosition.Distance( one.At ) < 3 * Metre ) one.Lamp = lamp;
			placed.Add( one );
		}
		MgsvMapSounds.Prepare( mount.Ident, loaded.Sounds.Values.Select( s => s.Event ).Distinct() );
		return true;
	}

	static Loaded Read( FoxMount mount, MapEntry map )
	{
		var names = new FoxDataNames();
		names.AddKnownPaths( mount.Files, mount.Packages );
		if ( MapEffects.Read( map, mount.Packages, names ) is not { } effects ) return null;
		foreach ( var problem in effects.Problems.Take( 5 ) ) Log.Warning( $"{mount.LogName}: {map.Title}: {problem}" );
		var result = new Loaded { Map = effects };
		var catalog = new VfxCatalog( mount.Packages );
		foreach ( var name in effects.Placed.Select( e => e.Name ).Distinct() )
			if ( catalog.Load( name )?.Sounds.FirstOrDefault( s => s.Event is not null ) is { } sound ) result.Sounds[name] = (sound.Event, MathF.Max( catalog.Load( name ).Seconds, 0.5f ));
		if ( effects.Thunder is { } storm ) result.Thunder = storm.Effects.SelectMany( e => catalog.Load( e )?.Sounds ?? new() ).Select( s => s.Event ).Where( e => e is not null ).Distinct().ToArray();
		if ( effects.Lens is { } lens && mount.Files.TryGet( lens.Texture, out var lensFile )
			&& DdsDecoder.Decode( new TextureLibrary( mount.Files, mount.Packages ).ToDds( TextureLibrary.FromArchive( lensFile ), 256, out _ ), out int across, out int down ) is { } sheet && across == down )
		{
			int size = result.DropSize = across / 2;
			for ( int i = 0; i < 4; i++ )
			{
				var one = new byte[size * size * 4];
				for ( int y = 0; y < size; y++ ) Array.Copy( sheet, ((y + i / 2 * size) * across + i % 2 * size) * 4, one, y * size * 4, size * 4 );
				result.Drops.Add( one );
			}
		}
		if ( effects.Rain is null || catalog.Load( effects.Rain ) is not { } rain ) return result;
		result.Layers = RainLayer.From( rain );

		// One picture does for every layer: the others' textures are the same streaks, smaller
		byte[] best = null;
		int columns = 1;
		foreach ( var shape in result.Layers.Select( l => l.Shape ) )
		{
			if ( VfxCatalog.FindTexture( mount.Files, mount.Packages, shape.Material?.Texture ) is not { } texture ) continue;
			var rgba = DdsDecoder.Decode( new TextureLibrary( mount.Files, mount.Packages ).ToDds( texture, 256, out _ ), out int width, out int height );
			if ( rgba is null || best is not null && rgba.Length <= best.Length ) continue;
			(best, columns) = (rgba, Math.Max( shape.Columns, 1 ));
			(result.StreakWidth, result.StreakHeight) = (width / columns, height);
		}
		if ( best is not null ) result.Streaks = RainLayer.Streaks( best, result.StreakWidth * columns, result.StreakHeight, columns );
		return result;
	}

	/// <summary>Starts the effects that are near, ends those that aren't any more.</summary>
	void Look( Vector3 eye )
	{
		int playing = 0;
		float near = (filmed ? FilmedNear : Near) * Metre, far = (filmed ? FilmedFar : Far) * Metre;
		int most = filmed ? FilmedMost : Most;
		// Fires show from much farther than lamps
		float Rank( Placed p ) => p.At.Distance( eye ) * (filmed && p.Name.Contains( "_smkfir" ) ? 0.2f : 1);
		foreach ( var one in placed )
		{
			if ( one.Effect is null ) continue;
			if ( !one.Effect.IsValid() ) End( one );
			else if ( !Effects || !Burns( one ) || one.At.Distance( eye ) > far ) End( one );
			else playing++;
		}
		if ( !Effects ) return;
		if ( playing < most )
			foreach ( var one in placed.Where( p => p.Effect is null && Burns( p ) && p.At.DistanceSquared( eye ) < near * near ).OrderBy( Rank ).Take( most - playing ).ToList() )
				one.Effect = FoxEffect.Play( Scene, mount, one.Name, new global::Transform( one.At, one.Turn ), looping: true );
		foreach ( var one in placed )
		{
			if ( one.Sound is null || one.Effect is null || !one.NextSound || one.Held is not null || one.At.DistanceSquared( eye ) > 900 * Metre * Metre ) continue;
			one.NextSound = one.Length;
			one.Held = MgsvMapSounds.Play( mount.Ident, one.Sound, one.At, 20 );
		}
	}

	static bool Burns( Placed one ) => one.Lamp is null || one.Lamp.IsValid() && one.Lamp.Active;

	static void End( Placed one )
	{
		if ( one.Effect.IsValid() ) one.Effect.Stop();
		one.Effect = null;
		one.Held?.Stop();
		one.Held = null;
	}

	// ---- Rain

	/// <summary>Metres across a square of the map of what is under the sky; how high above and below the sea it is looked for; how many are looked at a frame.</summary>
	const float Square = 0.5f, Top = 160, Bottom = -2;
	const int LooksPerFrame = 160;

	/// <summary>How high the first solid thing under the sky is, by square; asked for as the rain gets there.</summary>
	readonly Dictionary<(int X, int Y), float> roofs = new();
	int looks;
	RealTimeSince sinceLoaded;

	/// <summary>False while it isn't known: no rain is drawn there yet.</summary>
	bool Roof( Vector3 at, out float height )
	{
		var square = ((int)MathF.Floor( at.x / (Square * Metre) ), (int)MathF.Floor( at.y / (Square * Metre) ));
		if ( roofs.TryGetValue( square, out height ) ) return true;
		if ( looks <= 0 ) return false;
		looks--;
		if ( roofs.Count > 300000 ) roofs.Clear();
		var middle = new Vector3( (square.Item1 + 0.5f) * Square * Metre, (square.Item2 + 0.5f) * Square * Metre );
		// Fences let it through
		var hit = Scene.Trace.Ray( middle.WithZ( Top * Metre ), middle.WithZ( Bottom * Metre ) ).WithTag( "world" ).WithoutTags( "playerclip" ).Run();
		height = hit.Hit ? hit.HitPosition.z : Bottom * Metre;
		// Nothing at all is the sea, or a level that isn't solid yet
		if ( hit.Hit || sinceLoaded > 10 ) roofs[square] = height;
		return hit.Hit || sinceLoaded > 10;
	}

	static Vector3 FromFox( System.Numerics.Vector3 v ) => new Vector3( v.Z, v.X, v.Y ) * Metre;

	/// <summary>The level's wind on its rainy night, from its own data (WindParameter), in inches a second.</summary>
	static readonly Vector3 Wind = FromFox( new( 8.19f, 0, 5.74f ) );

	bool StartRain()
	{
		if ( rainRoot.IsValid() ) return true;
		if ( loaded.Layers.Count == 0 || loaded.Streaks.Count == 0 ) return false;
		rainRoot = new GameObject( GameObject, true, "Rain" ) { NetworkMode = NetworkMode.Never };
		rainRoot.Flags |= GameObjectFlags.NotSaved;
		int count = loaded.Layers.Sum( l => l.Count );
		pictures = new ParticleEffect[loaded.Streaks.Count];
		for ( int i = 0; i < pictures.Length; i++ )
		{
			var go = new GameObject( rainRoot, true, $"Streak {i}" ) { NetworkMode = NetworkMode.Never };
			go.Flags |= GameObjectFlags.NotSaved;
			var effect = pictures[i] = go.AddComponent<ParticleEffect>();
			effect.MaxParticles = count;
			effect.Lifetime = 1000000f;
			effect.StartVelocity = 0f;
			effect.ApplyColor = effect.ApplyShape = effect.ApplyRotation = effect.ApplyAlpha = false;
			var sprite = go.AddComponent<ParticleSpriteRenderer>();
			sprite.Sprite = Sprite.FromTexture( Texture.Create( loaded.StreakWidth, loaded.StreakHeight ).WithData( loaded.Streaks[i] ).Finish() );
			sprite.Additive = false;
			// Seen where there is light, as at the lamps
			sprite.Lighting = true;
			sprite.Shadows = false;
			sprite.Scale = 1f;
			sprite.DepthFeather = 0f;
			sprite.SortMode = ParticleSpriteRenderer.ParticleSortMode.Unsorted;
			sprite.Alignment = ParticleSpriteRenderer.BillboardAlignment.Particle;
		}

		streaks = new Streak[count];
		int n = 0;
		for ( int l = 0; l < loaded.Layers.Count; l++ )
		{
			var layer = loaded.Layers[l];
			for ( int i = 0; i < layer.Count; i++ )
			{
				float size = Game.Random.Float();
				streaks[n++] = new Streak
				{
					Layer = l, Picture = Game.Random.Int( 0, pictures.Length - 1 ),
					At = FromFox( new( Game.Random.Float( -1, 1 ) * layer.Half.X, Game.Random.Float( -1, 1 ) * layer.Half.Y, Game.Random.Float( -1, 1 ) * layer.Half.Z ) ),
					Speed = Wind + FromFox( new( Game.Random.Float( layer.SpeedFrom.X, layer.SpeedTo.X ), Game.Random.Float( layer.SpeedFrom.Y, layer.SpeedTo.Y ), Game.Random.Float( layer.SpeedFrom.Z, layer.SpeedTo.Z ) ) ),
					Size = new Vector2( layer.SizeFrom.X + (layer.SizeTo.X - layer.SizeFrom.X) * size, layer.SizeFrom.Y + (layer.SizeTo.Y - layer.SizeFrom.Y) * size ) * Metre,
				};
			}
		}
		return true;
	}

	/// <summary>Where a streak is in its box once it has left it: back at the other side.</summary>
	static float Wrap( float at, float middle, float half )
	{
		float d = (at - middle + half) % (2 * half);
		return middle - half + (d < 0 ? d + 2 * half : d);
	}

	void Fall( CameraComponent camera )
	{
		if ( !StartRain() ) return;
		looks = LooksPerFrame;
		var eye = camera.WorldPosition;
		var ahead = camera.WorldRotation.Forward;
		float dt = Math.Min( Time.Delta, 0.1f ), aspect = (float)loaded.StreakWidth / loaded.StreakHeight;
		float alpha = Math.Clamp( Clarity * Rain, 0, 1 );
		for ( int i = 0; i < streaks.Length; i++ )
		{
			ref var streak = ref streaks[i];
			var layer = loaded.Layers[streak.Layer];
			var middle = eye + ahead * (layer.Centre.Z * Metre) + Vector3.Up * (layer.Centre.Y * Metre);
			var half = new Vector3( layer.Half.Z, layer.Half.X, layer.Half.Y ) * Metre;
			var at = streak.At + streak.Speed * dt;
			at = streak.At = new Vector3( Wrap( at.x, middle.x, half.x ), Wrap( at.y, middle.y, half.y ), Wrap( at.z, middle.z, half.z ) );

			var particle = streak.Particle;
			// Under something, or its lower end already in the ground
			if ( !Roof( at, out float roof ) || at.z - streak.Size.y * 0.3f < roof )
			{
				if ( particle is null ) continue;
				particle.Kill();
				streak.Particle = null;
				continue;
			}
			if ( particle is null )
			{
				particle = streak.Particle = pictures[streak.Picture].Emit( at, 0f );
				if ( particle is null ) continue;
				particle.Color = Color.White;
			}
			var axis = streak.Speed.Normal;
			var face = eye - at;
			face -= axis * Vector3.Dot( face, axis );
			particle.Position = at;
			particle.Velocity = Vector3.Zero;
			float clear = Math.Clamp( (at.Distance( eye ) / Metre - Blurred) / (Sharp - Blurred), 0, 1 );
			particle.Alpha = alpha * clear;
			// The engine draws a sprite this far to either side of its middle: half the streak
			particle.Size = new Vector3( streak.Size.x / aspect, streak.Size.y, streak.Size.x ) * 0.5f;
			particle.Angles = Rotation.LookAt( face.IsNearZeroLength ? ahead : face.Normal, -axis ).Angles();
		}
	}

	/// <summary>Splashes on what the rain hits near the camera, and spray blown past when it is out in it.</summary>
	void Splash( CameraComponent camera )
	{
		var eye = camera.WorldPosition;
		var ahead = camera.WorldRotation.Forward.WithZ( 0 ).Normal;
		if ( loaded.Map.Splash is { } splash )
			for ( int i = 0; i < splashes.Length; i++ )
			{
				// Nearer ones more often, as nearer ones are seen
				float distance = MathF.Pow( Game.Random.Float(), 1.5f ) * 9 * Metre;
				var at = eye + ahead * (3 * Metre) + Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * distance;
				if ( !Roof( at, out float height ) || MathF.Abs( height - eye.z ) > 8 * Metre ) continue;
				var place = at.WithZ( height );
				if ( splashes[i].IsValid() ) splashes[i].MoveTo( place, Rotation.Identity );
				else splashes[i] = FoxEffect.Play( Scene, mount, splash, new global::Transform( place ), looping: true );
			}
		if ( loaded.Map.Spray is not { } blown ) return;
		bool outside = Roof( eye, out float above ) && above < eye.z;
		if ( outside )
		{
			var turn = Rotation.FromYaw( camera.WorldRotation.Yaw() );
			if ( spray.IsValid() ) spray.MoveTo( eye, turn );
			else spray = FoxEffect.Play( Scene, mount, blown, new global::Transform( eye, turn ), looping: true );
		}
		else if ( spray.IsValid() )
		{
			spray.Stop();
			spray = null;
		}
	}

	/// <summary>
	/// Drops hit the lens while it is out in the rain, the more the further up it looks. The game bends the picture in them;
	/// here they are only a faint shine.
	/// </summary>
	void Wet( CameraComponent camera, MapLensDrops lens )
	{
		drops.RemoveAll( d => d.Age > d.Life );
		if ( Lens <= 0 ) return;
		float up = Math.Clamp( (-camera.WorldRotation.Pitch() - lens.Appear) / MathF.Max( lens.All - lens.Appear, 1f ), 0, 1 );
		if ( up > 0 && nextDrop && Roof( camera.WorldPosition, out float roof ) && roof < camera.WorldPosition.z )
		{
			nextDrop = lens.Wait / up;
			drops.Add( new Drop
			{
				Picture = Game.Random.Int( 0, loaded.Drops.Count - 1 ), At = new Vector2( Game.Random.Float(), Game.Random.Float() ), Age = 0,
				Size = Game.Random.Float( lens.SizeFrom, lens.SizeTo ) * 0.35f, Life = Game.Random.Float( lens.LifeFrom, lens.LifeTo ),
			} );
		}
		if ( drops.Count == 0 ) return;
		dropPictures ??= loaded.Drops.Select( d => Texture.Create( loaded.DropSize, loaded.DropSize ).WithData( d ).Finish() ).ToArray();
		using var painter = camera.BeginHud();
		foreach ( var drop in drops )
		{
			float share = drop.Age / drop.Life, size = drop.Size * Screen.Height * (0.8f + 0.2f * share);
			float alpha = MathF.Min( share * 8, 1 ) * (1 - share) * 0.16f * Lens;
			// Running down a little as they go
			var at = drop.At * Screen.Size + new Vector2( 0, share * share * size * 0.3f );
			painter.Texture( dropPictures[drop.Picture], new Rect( at - size / 2, new Vector2( size, size ) ), new Color( 0.62f, 0.7f, 0.82f, alpha ) );
		}
	}

	void StopRain()
	{
		drops.Clear();
		if ( dropPictures is not null ) foreach ( var picture in dropPictures ) picture.Dispose();
		dropPictures = null;
		for ( int i = 0; i < splashes.Length; i++ )
		{
			if ( splashes[i].IsValid() ) splashes[i].Stop();
			splashes[i] = null;
		}
		if ( spray.IsValid() ) spray.Stop();
		spray = null;
		streaks = null;
		if ( rainRoot.IsValid() ) rainRoot.Destroy();
		rainRoot = null;
		pictures = null;
	}
}
