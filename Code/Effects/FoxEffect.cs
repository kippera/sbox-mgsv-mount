using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine.Effects;

/// <summary>
/// One playing Fox Engine effect (.vfx), drawn with s&amp;box particles. Its emission and every particle's values come
/// from <see cref="VfxPlayback"/>, worked out on the main thread each frame; the engine's particle effects only draw them
/// (their own simulation is left idle: no velocity, no lifetime, no shape or colour of their own). The engine particle
/// effects are shared by every effect playing (<see cref="FoxEffectRenderers"/>): one sprite renderer per texture cell
/// (s&amp;box picks no flipbook cell per particle, so a particle moves to the next cell's renderer as its cell changes),
/// one light renderer, one model renderer per debris model. Particles are born at the effect's transform as it is then
/// and stay in the world (or move with it, <see cref="FollowOrigin"/>); those farther than 40 m from it aren't drawn.
/// <para>
/// Local only: never networked (no object of it exists on a dedicated server). It removes itself when it has played
/// out, when <see cref="Stop"/> has been called and its last particle died, or with whatever it is parented to.
/// When it starts it posts the Wwise events the effect names at its position, through the creature sound player.
/// </para>
/// </summary>
[Title( "Fox Effect" ), Category( "Metal Gear Survive" ), Icon( "auto_awesome" )]
public sealed class FoxEffect : Component
{
	/// <summary>The effect's name ("fx_ssd_expbomzom02_s5").</summary>
	[Property] public string EffectName { get; set; }

	/// <summary>Repeats until stopped.</summary>
	[Property] public bool Looping { get; set; }

	/// <summary>Particles move with the effect as it moves (a sight line, a beam); otherwise they stay where they were born (lights always move with it).</summary>
	[Property] public bool FollowOrigin { get; set; }

	/// <summary>
	/// Values passed to the effect by name (its FxReceiveVectorNode inputs: "Range" for a sight line's length, "Color"
	/// ...); read every frame, so changing one changes the particles alive.
	/// </summary>
	public Dictionary<string, System.Numerics.Vector4> Inputs { get; } = new();

	/// <summary>Seconds to wait for the effect to load before giving up (a first play loads it).</summary>
	const float LoadWait = 3f;

	/// <summary>
	/// The farthest from its origin a particle is drawn, metres (farther ones are hidden: effects meant for the game's far
	/// camera), the largest sprite, and the longest plane (a beam).
	/// </summary>
	const float MaxReach = 40f, MaxSize = 25f, MaxPlane = 100f;

	/// <summary>Particles alive in every effect now.</summary>
	static int live;

	FoxMount mount;
	FoxEffectLibrary.Prepared prepared;
	VfxPlayback playback;
	TimeSince waiting;
	bool stopRequested;
	float stopAfter = -1f;
	readonly Dictionary<VfxShape, ShapeView> views = new();
	readonly List<SoundHandle> sounds = new();

	sealed class ShapeView
	{
		public VfxShape Shape;
		public FoxEffectLibrary.Cells Cells;
		public Model Model;
		/// <summary>Renderer slots: one per texture cell for sprites and planes.</summary>
		public int Slots;
	}

	sealed class Handle
	{
		public Transform Origin;
		/// <summary>An along-motion plane's last place and way (Fox axes, metres), its way kept while it stands still.</summary>
		public Vector3? LastAt, Way;
		public Particle Particle;
		public ParticleEffect Owner;
	}

	/// <summary>
	/// Plays <paramref name="name"/> from <paramref name="mount"/> at <paramref name="at"/> (its +X is the effect's
	/// forward). <paramref name="parent"/> (optional) carries it along and removes it with itself. Null on a dedicated
	/// server, with effects off, or when the game isn't mounted.
	/// </summary>
	public static FoxEffect Play( Scene scene, FoxMount mount, string name, Transform at, bool looping = false, GameObject parent = null )
	{
		if ( Application.IsDedicatedServer || !FoxEffectSettings.Enabled || scene is null || mount is null || string.IsNullOrEmpty( name ) ) return null;
		var go = scene.CreateObject( true );
		go.Name = "fx " + name;
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldTransform = at;
		if ( parent.IsValid() ) go.SetParent( parent, true );
		var effect = go.AddComponent<FoxEffect>();
		effect.mount = mount;
		effect.EffectName = name;
		effect.Looping = looping;
		return effect;
	}

	/// <summary>Stops emitting (and stops a looping one); it goes away once its last particle dies.</summary>
	public void Stop()
	{
		// A kept-up one says so as it ends, when it has a sound for that (a wormhole shutting)
		if ( !stopRequested && Looping && playback is not null && prepared is not null ) PostSounds( prepared.Effect, ending: true );
		stopRequested = true;
		playback?.Stop();
	}

	/// <summary>Stops it <paramref name="seconds"/> from now (a looping effect meant to last a while).</summary>
	public void StopAfter( float seconds ) => stopAfter = MathF.Max( 0f, seconds );

	/// <summary>Moves where new particles are born (those alive stay where they are).</summary>
	public void MoveTo( Vector3 position, Rotation rotation ) => GameObject.WorldTransform = new Transform( position, rotation, GameObject.WorldScale );

	protected override void OnStart() => waiting = 0;

	protected override void OnUpdate()
	{
		if ( playback is null && !Begin() ) return;
		float dt = Time.Delta;
		if ( stopAfter >= 0 )
		{
			stopAfter -= dt;
			if ( stopAfter <= 0 ) { stopAfter = -1; Stop(); }
		}
		if ( Scene.Camera is { } camera )
		{
			var toCamera = camera.WorldPosition - WorldPosition;
			playback.CameraDistance = toCamera.Length / SoldierMetre;
			var local = WorldRotation.Inverse * toCamera.Normal; // s&box axes; in Fox's, X is s&box Y, Y is Z and Z is X
			playback.CameraDirection = new System.Numerics.Vector3( local.y, local.z, local.x );
		}
		playback.Advance( dt );
		foreach ( var p in playback.Particles ) Draw( p );
		if ( playback.Finished ) GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		if ( playback is not null )
		{
			live = Math.Max( 0, live - playback.Particles.Count );
			// Its particles live in the shared renderers: take them out
			foreach ( var p in playback.Particles )
				if ( p.Tag is Handle { Particle: { } particle } ) particle.Kill();
		}
		playback = null;
		foreach ( var sound in sounds )
			if ( sound.IsValid() && sound.IsPlaying && Looping ) sound.Stop( 0.2f );
	}

	/// <summary>Starts playing once the effect is loaded; false while it loads (or when it gave up and removed itself).</summary>
	bool Begin()
	{
		if ( !FoxEffectSettings.Enabled ) { GameObject.Destroy(); return false; }
		string problem = null;
		prepared ??= FoxEffectLibrary.Get( mount, EffectName, out problem );
		if ( prepared is null )
		{
			if ( problem is not null || waiting > LoadWait )
			{
				if ( FoxEffectSettings.Debug ) Log.Info( $"fox effect {EffectName}: not played ({problem ?? "still loading"})" );
				GameObject.Destroy();
			}
			return false;
		}

		var effect = prepared.Effect;
		playback = new VfxPlayback( effect, (uint)Game.Random.Int( 1, int.MaxValue - 1 ), Looping, FoxEffectSettings.MaxPerEffect )
		{
			MaySpawn = () => live < FoxEffectSettings.MaxTotal,
			Spawned = OnSpawned,
			Died = OnDied,
			Inputs = Inputs,
		};
		if ( stopRequested ) playback.Stop();
		foreach ( var shape in effect.Shapes )
		{
			if ( shape.Kind == VfxShapeKind.Unsupported || prepared.Hidden.Contains( shape ) ) continue;
			var view = new ShapeView { Shape = shape, Slots = Math.Max( 1, shape.Kind is VfxShapeKind.Sprite or VfxShapeKind.Plane ? shape.Columns * shape.Rows : 1 ) };
			prepared.Textures.TryGetValue( shape, out view.Cells );
			if ( shape.Kind == VfxShapeKind.Model ) view.Model = prepared.LoadModel( shape );
			views[shape] = view;
		}
		int posted = PostSounds( effect );
		if ( FoxEffectSettings.Debug )
		{
			Log.Info( $"fox effect {EffectName}: {effect.Seconds:0.00} s{( Looping ? " looping" : "" )}, {effect.Shapes.Count} shapes, {posted} sounds at {WorldPosition}" );
			foreach ( var note in effect.Notes.Distinct().Take( 12 ) ) Log.Info( $"fox effect {EffectName}:   {note}" );
		}
		return true;
	}

	void OnSpawned( VfxParticle p )
	{
		live++;
		p.Tag = new Handle { Origin = WorldTransform };
	}

	void OnDied( VfxParticle p )
	{
		live = Math.Max( 0, live - 1 );
		if ( p.Tag is Handle { Particle: { } particle } ) particle.Kill();
	}

	/// <summary>
	/// Moves the particle's engine particle to where its values say (to another cell's renderer when its cell changed);
	/// hides it while it is beyond <see cref="MaxReach"/>.
	/// </summary>
	void Draw( VfxParticle p )
	{
		if ( p.Tag is not Handle handle || !views.TryGetValue( p.Shape, out var view ) ) return;
		var shape = view.Shape;
		var at = new Vector3( Finite( p.Position.X ), Finite( p.Position.Y ), Finite( p.Position.Z ) ); // Fox axes, metres
		if ( at.Length > MaxReach )
		{
			Hide( handle );
			return;
		}
		int slot = Slot( view, p.Cell );
		var owner = FoxEffectRenderers.Get( Scene, shape, view.Cells, view.Model, slot );
		if ( owner is null ) return;
		// A light follows the effect wherever it goes: a long-lived light born where a moving thing caught fire would
		// stay there, while the sprites around it, born again and again, keep up with the thing
		if ( FollowOrigin || shape.Kind == VfxShapeKind.Light ) handle.Origin = WorldTransform;

		// A plane is placed by its pivot: its middle is off the particle's position by the pivot's offset, turned
		var rotation = FoxRotation( p.Rotation );
		float width = 0f, height = 0f;
		var way = new Vector3( 0f, 0f, 1f ); // Fox axes: the effect's forward
		if ( shape.Kind == VfxShapeKind.Plane )
		{
			width = Math.Clamp( MathF.Abs( Finite( p.Size.X ) ), 0f, MaxPlane );
			float tall = Finite( p.Size.Y );
			height = tall != 0 ? Math.Clamp( MathF.Abs( tall ), 0f, MaxPlane ) : width;
			if ( shape.AlongMotion )
			{
				// Its way: how it moved since the last frame; still, the way it last moved, else out from the effect's middle
				if ( handle.LastAt is { } last && ( at - last ).Length > 1e-4f ) handle.Way = ( at - last ).Normal;
				else if ( handle.Way is null && at.Length > 1e-4f ) handle.Way = at.Normal;
				handle.LastAt = at;
				way = handle.Way ?? way;
				at += way * ( ( 0.5f - shape.PivotY ) * height );
			}
			else
			{
				var middle = FromFox( FoxTurn( new Vector3( ( 0.5f - shape.PivotX ) * width, ( shape.PivotY - 0.5f ) * height, 0f ), p.Rotation ) );
				if ( shape.FacingAxis > 0 )
				{
					var spin = Facing( shape.FacingAxis, handle.Origin, FromFox( at ), rotation.Forward );
					rotation = spin * rotation;
					middle = spin * middle;
				}
				at += new Vector3( middle.y, middle.z, middle.x );
			}
		}
		var position = handle.Origin.PointToWorld( FromFox( at ) * SoldierMetre );

		if ( handle.Owner != owner || handle.Particle is null )
		{
			handle.Particle?.Kill();
			handle.Particle = owner.Emit( position, 0f );
			handle.Owner = owner;
			if ( handle.Particle is null ) { handle.Owner = null; return; } // the shared renderer is full: not drawn this frame
		}
		var particle = handle.Particle;
		particle.Position = position;
		particle.Velocity = Vector3.Zero;
		float brightness = shape.Material?.Brightness ?? 1f;
		var colour = new Color( Positive( p.Colour.X ), Positive( p.Colour.Y ), Positive( p.Colour.Z ), 1f );
		float alpha = Math.Clamp( Finite( p.Colour.W ), 0f, 1f );

		switch ( shape.Kind )
		{
			case VfxShapeKind.Light:
			{
				float intensity = Math.Clamp( Finite( p.Intensity ), 0f, 50f );
				particle.Size = new Vector3( Math.Clamp( Finite( p.Range ), 0f, 30f ) * SoldierMetre );
				particle.Color = colour * intensity;
				particle.Alpha = 1f;
				return;
			}
			case VfxShapeKind.Model:
				particle.Size = new Vector3( Math.Clamp( Finite( p.Size.X ), 0f, 10f ), Math.Clamp( Finite( p.Size.Y ), 0f, 10f ), Math.Clamp( Finite( p.Size.Z ), 0f, 10f ) );
				particle.Angles = ( handle.Origin.Rotation * rotation ).Angles();
				particle.Color = colour;
				particle.Alpha = alpha;
				return;
			case VfxShapeKind.Plane:
				// s&box draws a particle-aligned quad facing its rotation's forward, its size's X across and Y up it
				particle.Size = new Vector3( width / Aspect( view, slot ), height, width ) * SoldierMetre;
				if ( shape.AlongMotion )
				{
					// Its length along its way, its face turned about it to the camera; the texture's top back at the pivot
					var axis = handle.Origin.Rotation * FromFox( way );
					var toCamera = ( Scene.Camera?.WorldPosition ?? position ) - position;
					var face = toCamera - axis * Vector3.Dot( toCamera, axis );
					if ( face.IsNearZeroLength ) face = handle.Origin.Rotation.Up;
					particle.Angles = Rotation.LookAt( face.Normal, -axis ).Angles();
				}
				else particle.Angles = ( handle.Origin.Rotation * rotation ).Angles();
				particle.Color = colour * brightness;
				particle.Alpha = alpha;
				return;
			default:
			{
				float across = Math.Clamp( MathF.Abs( Finite( p.Size.X ) ), 0f, MaxSize );
				float tall = Finite( p.Size.Y );
				particle.Size = new Vector3( across / Aspect( view, slot ), tall != 0 ? Math.Clamp( MathF.Abs( tall ), 0f, MaxSize ) : across, across ) * SoldierMetre;
				particle.Color = colour * brightness;
				particle.Alpha = alpha;
				particle.Angles = new Angles( 0f, 0f, Finite( p.Rotation.X ) );
				return;
			}
		}
	}

	/// <summary>s&amp;box widens a particle by its texture's width over its height; a Fox shape's size is the quad's own, whatever its texture.</summary>
	static float Aspect( ShapeView view, int slot ) =>
		view.Cells?.Get( slot ) is { Width: > 0, Height: > 0 } texture ? (float)texture.Width / texture.Height : 1f;

	/// <summary>
	/// The turn about an effect's axis (1 X, 2 Y, 3 Z, Fox's) that has a plane facing <paramref name="forward"/> face the
	/// camera (in the effect's space, s&amp;box axes; <paramref name="at"/> in metres). None for a plane lying across the axis.
	/// </summary>
	Rotation Facing( int which, Transform origin, Vector3 at, Vector3 forward )
	{
		if ( Scene.Camera is not { } camera ) return Rotation.Identity;
		var axis = FromFox( which switch { 1 => new Vector3( 1f, 0f, 0f ), 2 => new Vector3( 0f, 1f, 0f ), _ => new Vector3( 0f, 0f, 1f ) } );
		var toCamera = origin.PointToLocal( camera.WorldPosition ) - at * SoldierMetre;
		var from = forward - axis * Vector3.Dot( forward, axis );
		var to = toCamera - axis * Vector3.Dot( toCamera, axis );
		if ( from.Length < 0.5f || to.Length < 0.01f ) return Rotation.Identity;
		float degrees = MathF.Atan2( Vector3.Dot( Vector3.Cross( from, to ), axis ), Vector3.Dot( from, to ) ) * ( 180f / MathF.PI );
		return Rotation.FromAxis( axis, degrees );
	}

	/// <summary>Takes a particle's engine particle away until it is drawn again.</summary>
	static void Hide( Handle handle )
	{
		handle.Particle?.Kill();
		handle.Particle = null;
		handle.Owner = null;
	}

	static float Finite( float value ) => float.IsFinite( value ) ? value : 0f;

	static float Positive( float value ) => float.IsFinite( value ) ? MathF.Max( 0f, value ) : 0f;

	const float SoldierMetre = FmdlCoordinates.Scale;

	/// <summary>A Fox Engine vector (Y up, +Z forward) in s&amp;box axes (Z up, +X forward), as the models are converted.</summary>
	static Vector3 FromFox( Vector3 fox ) => new( fox.z, fox.x, fox.y );

	/// <summary>
	/// <paramref name="v"/> (Fox axes) turned by a Fox rotation in degrees: about X first, then Y, then Z (right-handed, so
	/// turning +90 about X takes +Y to +Z: a sight line's plane, up its Y, then points forward). The order is **inferred**:
	/// only so does a searchlight's beam (0, 90, 90, its pivot at the end of its X) run forward, as its light does.
	/// </summary>
	static Vector3 FoxTurn( Vector3 v, System.Numerics.Vector4 degrees )
	{
		float x = Finite( degrees.X ) * ( MathF.PI / 180f ), y = Finite( degrees.Y ) * ( MathF.PI / 180f ), z = Finite( degrees.Z ) * ( MathF.PI / 180f );
		float c = MathF.Cos( x ), s = MathF.Sin( x );
		v = new Vector3( v.x, v.y * c - v.z * s, v.y * s + v.z * c );
		c = MathF.Cos( y ); s = MathF.Sin( y );
		v = new Vector3( v.x * c + v.z * s, v.y, -v.x * s + v.z * c );
		c = MathF.Cos( z ); s = MathF.Sin( z );
		return new Vector3( v.x * c - v.y * s, v.x * s + v.y * c, v.z );
	}

	/// <summary>A Fox rotation (degrees, see <see cref="FoxTurn"/>) as an s&amp;box rotation in the effect's space.</summary>
	static Rotation FoxRotation( System.Numerics.Vector4 degrees )
	{
		if ( degrees.X == 0 && degrees.Y == 0 && degrees.Z == 0 ) return Rotation.Identity;
		var forward = FromFox( FoxTurn( new Vector3( 0f, 0f, 1f ), degrees ) );
		var up = FromFox( FoxTurn( new Vector3( 0f, 1f, 0f ), degrees ) );
		return Rotation.LookAt( forward, up );
	}

	/// <summary>The renderer slot a cell draws with: a long flipbook plays every n-th cell, a random pick picks among the first ones.</summary>
	static int Slot( ShapeView view, int cell )
	{
		var shape = view.Shape;
		if ( view.Slots <= 1 ) return 0;
		int count = Math.Max( 1, shape.CellCount );
		if ( shape.CellMode == VfxCellMode.Animated && count > FoxEffectSettings.MaxCells )
		{
			int step = ( count + FoxEffectSettings.MaxCells - 1 ) / FoxEffectSettings.MaxCells;
			cell = cell / step * step;
		}
		else if ( shape.CellMode == VfxCellMode.Random ) cell %= Math.Min( count, FoxEffectSettings.MaxCells );
		return Math.Clamp( cell, 0, view.Slots - 1 );
	}

	/// <summary>Posts the effect's Wwise events at its position (Survive's banks), those for its end when <paramref name="ending"/>; how many sounds started.</summary>
	int PostSounds( VfxEffect effect, bool ending = false )
	{
		if ( effect.Sounds.Count == 0 || mount.Game != FoxGame.Survive ) return 0;
		var bank = CreatureSoundLoader.BankFor( mount );
		if ( bank is null ) return 0;
		int played = 0;
		var random = new Random( Game.Random.Int( 0, int.MaxValue - 1 ) );
		foreach ( var sound in effect.Sounds )
		{
			if ( ( ending ? sound.StopEvent : sound.Event ) is not { } posted ) continue;
			List<WwisePlay> plays;
			try { plays = bank.Player.Resolve( WwiseBank.Fnv1Lower( posted ), null, random ); }
			catch ( Exception ) { continue; }
			foreach ( var play in plays )
			{
				var clip = CreatureSoundLoader.Clip( mount, bank, play.Wem );
				if ( clip is null ) continue;
				var file = CreatureSoundLoader.Sound( mount.Ident, clip );
				if ( file is null ) continue;
				var handle = Sound.PlayFile( file, Math.Clamp( SurviveEffects.Volume, 0f, 1f ), 1f );
				if ( handle is null || !handle.IsValid() ) continue;
				handle.Position = WorldPosition;
				handle.Distance = 120f * SoldierMetre;
				handle.MinDistance = 6f * SoldierMetre;
				sounds.Add( handle );
				played++;
			}
		}
		return played;
	}
}
