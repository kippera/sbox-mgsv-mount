using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>One live particle of a playing effect, with its values as of the last <see cref="VfxPlayback.Advance"/>.</summary>
	public sealed class VfxParticle
	{
		public VfxShape Shape;
		/// <summary>Its shape's index in <see cref="VfxEffect.Shapes"/>.</summary>
		public int ShapeIndex;
		public uint Seed;
		/// <summary>Seconds since birth, and its life in seconds (infinite: as long as the effect).</summary>
		public float Age, Life;
		public bool Infinite;
		public bool Dead;

		/// <summary>Position in effect space (metres, Fox axes), size (metres), rotation (degrees) and colour (RGBA).</summary>
		public Vector4 Position, Size, Rotation, Colour;
		/// <summary>The texture cell it shows (see <see cref="VfxShape.Columns"/>).</summary>
		public int Cell;
		/// <summary>For lights: brightness and reach (metres).</summary>
		public float Intensity, Range;

		/// <summary>Whatever the runtime keeps for it (its engine particle, where it was born).</summary>
		public object Tag;
	}

	/// <summary>
	/// Plays an effect without drawing it: emits particles frame by frame by each shape's emitter, ages them, works out
	/// their values (<see cref="VfxEffect.Evaluate"/>) and lets them die. The runtime draws what it holds; the verify tool
	/// runs it headless to measure effects. A looping playback repeats its emission until <see cref="Stop"/>; either kind
	/// stops emitting at <see cref="Stop"/> and finishes once its last particle dies. One with frames of its own to repeat
	/// (<see cref="VfxEffect.LoopEnd"/>) goes round those, and at <see cref="Stop"/> plays out its end first.
	/// <para>
	/// When the effect would have more than <see cref="MaxParticles"/> alive at once, each shape gets a fair share of them
	/// (max-min: a shape that needs fewer than an even share keeps what it needs, the rest split what is left), from the
	/// effect's measured peaks (<see cref="MeasurePeaks"/>), rather than the first shapes in the graph taking them all.
	/// </para>
	/// </summary>
	public sealed class VfxPlayback
	{
		/// <summary>Most particles a measuring run (<see cref="MeasurePeaks"/>) keeps, and how many frames it plays at most.</summary>
		const int MeasureLimit = 20000, MeasureFrames = 600;

		public readonly VfxEffect Effect;
		public readonly bool Looping;
		/// <summary>Particles alive at most at once (further emissions are dropped).</summary>
		public int MaxParticles;
		/// <summary>Asked before each emission; false drops it (a cap across every effect). May be null.</summary>
		public Func<bool> MaySpawn;
		public Action<VfxParticle> Spawned, Died;
		/// <summary>Values passed in by name for FxReceiveVectorNode (e.g. "Color").</summary>
		public Dictionary<string, Vector4> Inputs;
		/// <summary>Metres from the camera to the effect, for its distance scales (FxLodVectorNode); the owner keeps it current.</summary>
		public float CameraDistance;
		/// <summary>The way from the effect to the camera in the effect's axes (Fox), for FxCameraAngleVectorNode; zero: unknown.</summary>
		public Vector3 CameraDirection;

		public float Time { get; private set; }
		public bool Stopped { get; private set; }
		public IReadOnlyList<VfxParticle> Particles => particles;
		/// <summary>Particles dropped by the caps so far.</summary>
		public int Dropped { get; private set; }

		/// <summary>True once it no longer emits and every particle has died.</summary>
		public bool Finished => !Emitting && particles.Count == 0;

		/// <summary>True while it may still emit.</summary>
		public bool Emitting => Ranged ? Local( frame ) < Effect.Frames : !Stopped && ( Looping || frame < Effect.Frames );

		/// <summary>Kept going round some of its frames only (<see cref="VfxEffect.LoopStart"/>).</summary>
		bool Ranged => Looping && Effect.LoopEnd > Effect.LoopStart;

		/// <summary>The frame since its start from which a stopped one plays out its end.</summary>
		int leaveAt = int.MaxValue;

		/// <summary>Which of its own frames a <see cref="Ranged"/> one is at, <paramref name="at"/> frames after it started.</summary>
		float Local( float at )
		{
			int start = Effect.LoopStart, end = Effect.LoopEnd;
			if ( at >= leaveAt ) return end + ( at - leaveAt );
			return at < end ? at : start + ( at - start ) % ( end - start );
		}

		readonly List<VfxParticle> particles = new List<VfxParticle>();
		readonly uint seed;
		uint spawned;
		int frame; // the next frame to emit on
		readonly bool measuring;
		// Per shape: particles alive now, and the most it may have (worked out for budgetFor particles)
		readonly int[] alive;
		int[] budget;
		int budgetFor = -1;

		public VfxPlayback( VfxEffect effect, uint seed, bool looping, int maxParticles = 256 )
			: this( effect, seed, looping, maxParticles, false )
		{
		}

		VfxPlayback( VfxEffect effect, uint seed, bool looping, int maxParticles, bool measuring )
		{
			Effect = effect;
			this.seed = seed;
			Looping = looping;
			MaxParticles = maxParticles;
			this.measuring = measuring;
			alive = new int[effect.Shapes.Count];
		}

		/// <summary>
		/// The most particles each shape of <paramref name="effect"/> has alive at once in one uncapped run (index as
		/// <see cref="VfxEffect.Shapes"/>), measured once and kept on the effect. Thread-safe (a race measures twice).
		/// The runtime measures on its loading worker so the first play doesn't.
		/// </summary>
		public static int[] MeasurePeaks( VfxEffect effect )
		{
			var known = effect.ShapePeaks;
			if ( known != null ) return known;
			var peaks = new int[effect.Shapes.Count];
			var run = new VfxPlayback( effect, 0x5eedu, false, MeasureLimit, true );
			const float step = 1f / VfxEffect.FramesPerSecond;
			for ( int f = 0; f < MeasureFrames && !run.Finished; f++ )
			{
				run.Advance( f == 0 ? 0f : step );
				for ( int s = 0; s < peaks.Length; s++ ) peaks[s] = Math.Max( peaks[s], run.alive[s] );
			}
			effect.ShapePeaks = peaks;
			return peaks;
		}

		/// <summary>
		/// Each shape's share of <paramref name="max"/> particles given its peak (max-min fair: smallest needs first, each
		/// with a little slack for chance; what one doesn't need goes to the rest). Null when every peak fits together.
		/// </summary>
		public static int[] FairShares( VfxEffect effect, int[] peaks, int max )
		{
			int n = peaks.Length;
			var need = new int[n];
			long total = 0;
			var order = new List<int>();
			for ( int s = 0; s < n; s++ )
			{
				if ( effect.Shapes[s].Kind == VfxShapeKind.Unsupported ) continue;
				need[s] = Math.Max( 1, peaks[s] + peaks[s] / 4 + 1 );
				total += need[s];
				order.Add( s );
			}
			if ( total <= max ) return null;
			order.Sort( ( x, y ) => need[x].CompareTo( need[y] ) );
			var share = new int[n];
			int remaining = max, left = order.Count;
			foreach ( int s in order )
			{
				int even = Math.Max( 1, remaining / Math.Max( 1, left ) );
				share[s] = Math.Min( need[s], even );
				remaining = Math.Max( 0, remaining - share[s] );
				left--;
			}
			return share;
		}

		/// <summary>
		/// Stops emitting; particles that live as long as the effect die now, the rest run out their lives. One that goes round
		/// some of its frames plays on from their end instead, and stops there.
		/// </summary>
		public void Stop()
		{
			if ( Stopped ) return;
			Stopped = true;
			if ( Ranged )
			{
				leaveAt = Math.Max( frame, Effect.LoopEnd );
				return;
			}
			foreach ( var p in particles )
				if ( p.Infinite ) p.Dead = true;
			Sweep();
		}

		/// <summary>Moves on by <paramref name="seconds"/>: emits on each frame passed, then updates every particle.</summary>
		public void Advance( float seconds )
		{
			if ( seconds < 0 ) seconds = 0;
			Time += seconds;
			int until = (int)MathF.Floor( Time * VfxEffect.FramesPerSecond );
			while ( frame <= until && Emitting )
			{
				EmitFrame( frame );
				frame++;
			}
			if ( !Emitting && frame <= until ) frame = until + 1;

			float effectSeconds = Math.Max( Effect.Seconds, 1f / VfxEffect.FramesPerSecond );
			foreach ( var p in particles )
			{
				if ( p.Dead ) continue;
				p.Age += seconds;
				float life;
				if ( p.Infinite )
				{
					float at = Ranged ? Local( Time * VfxEffect.FramesPerSecond ) / Effect.Frames : 0f;
					if ( at >= 1f || !Looping && Time >= effectSeconds ) { p.Dead = true; continue; }
					life = Ranged ? at : Looping ? ( p.Age % effectSeconds ) / effectSeconds : p.Age / effectSeconds;
				}
				else
				{
					if ( p.Age >= p.Life ) { p.Dead = true; continue; }
					life = p.Age / p.Life;
				}
				Update( p, life );
			}
			Sweep();
		}

		void Sweep()
		{
			for ( int i = particles.Count - 1; i >= 0; i-- )
			{
				if ( !particles[i].Dead ) continue;
				var p = particles[i];
				particles.RemoveAt( i );
				alive[p.ShapeIndex]--;
				Died?.Invoke( p );
			}
		}

		void EmitFrame( int absolute )
		{
			int run = Math.Max( 1, Effect.Frames );
			int local = Ranged ? (int)Local( absolute ) : absolute % run;
			bool firstRun = absolute < ( Ranged ? Effect.LoopEnd : run );
			if ( !measuring && budgetFor != MaxParticles )
			{
				budgetFor = MaxParticles;
				budget = FairShares( Effect, MeasurePeaks( Effect ), MaxParticles );
			}
			for ( int s = 0; s < Effect.Shapes.Count; s++ )
			{
				var shape = Effect.Shapes[s];
				if ( shape.Kind == VfxShapeKind.Unsupported ) continue;
				var e = shape.Emitter;
				if ( ( e.FirstLoopOnly && !firstRun ) || !e.EmitsAt( local ) ) continue;
				uint key = seed ^ ( (uint)absolute * 2654435761u ) ^ ( (uint)s * 40503u );
				// A measuring run takes every chance and the most particles, so a peak is an upper bound (a muzzle flame
				// emitted 70% of the time measured as never would otherwise get no share under a cap)
				if ( !measuring && e.Probability < 1f && VfxEffect.Random( key, s, 1 ) >= e.Probability ) continue;
				int count = measuring ? e.MaxCount : e.MinCount + (int)( VfxEffect.Random( key, s, 2 ) * ( e.MaxCount - e.MinCount + 1 ) );
				count = Math.Min( count, e.MaxCount );
				for ( int k = 0; k < count; k++ ) Spawn( shape, s );
			}
		}

		void Spawn( VfxShape shape, int index )
		{
			if ( particles.Count >= MaxParticles || budget != null && alive[index] >= budget[index] || MaySpawn != null && !MaySpawn() )
			{
				Dropped++;
				return;
			}
			uint id = ++spawned;
			uint particleSeed = seed * 747796405u + id * 2891336453u;
			var p = new VfxParticle { Shape = shape, ShapeIndex = index, Seed = particleSeed };
			if ( shape.LifeFrames < 0 ) p.Infinite = true;
			else
			{
				float frames = shape.LifeFrames + ( shape.LifeSpread > 0 ? ( VfxEffect.Random( particleSeed, -1, 0 ) * 2f - 1f ) * shape.LifeSpread : 0f );
				p.Life = Math.Max( 1f, frames ) / VfxEffect.FramesPerSecond;
			}
			Update( p, 0f );
			particles.Add( p );
			alive[index]++;
			Spawned?.Invoke( p );
		}

		void Update( VfxParticle p, float life )
		{
			var shape = p.Shape;
			var sample = new VfxEffect.Sample { Seed = p.Seed, Age = p.Age, Life = life, EffectTime = Time, Inputs = Inputs, CameraDistance = CameraDistance, CameraDirection = CameraDirection };
			p.Position = shape.Position >= 0 ? Effect.Evaluate( shape.Position, sample ) : Vector4.Zero;
			p.Colour = shape.Colour >= 0 ? Effect.Evaluate( shape.Colour, sample ) : Vector4.One;
			if ( shape.Kind == VfxShapeKind.Light )
			{
				var intensity = shape.Intensity >= 0 ? Effect.Evaluate( shape.Intensity, sample ) : Vector4.One;
				p.Intensity = intensity.Z != 0 ? intensity.Z : intensity.X;
				var range = shape.Range >= 0 ? Effect.Evaluate( shape.Range, sample ) : new Vector4( 1f, 10f, 0f, 0f );
				p.Range = MathF.Max( range.X, range.Y );
				return;
			}
			p.Size = shape.Scale >= 0 ? Effect.Evaluate( shape.Scale, sample ) : Vector4.One;
			p.Rotation = shape.Rotation >= 0 ? Effect.Evaluate( shape.Rotation, sample ) : Vector4.Zero;
			switch ( shape.CellMode )
			{
				case VfxCellMode.Random:
					p.Cell = (int)( VfxEffect.Random( p.Seed, -2, 0 ) * shape.CellCount ) % Math.Max( 1, shape.CellCount );
					break;
				case VfxCellMode.Animated:
					p.Cell = Math.Min( shape.CellCount - 1, (int)( life * shape.CellCount ) );
					break;
				default:
					p.Cell = shape.Cell;
					break;
			}
		}
	}
}
