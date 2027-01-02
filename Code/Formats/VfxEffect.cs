using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>What a shape draws, as far as the runtime goes.</summary>
	public enum VfxShapeKind
	{
		/// <summary>A camera-facing quad (FxSpriteRotShapeNode, FxSpriteShapeNode).</summary>
		Sprite,
		/// <summary>A flat quad in the particle's XY plane (facing +Z), turned by its rotation (FxPlaneRotShapeNode, FxPlaneShapeNode).</summary>
		Plane,
		/// <summary>A point light (FxPointLightShapeNode).</summary>
		Light,
		/// <summary>A model per particle (FxModelShapeNode, FxCloneShapeNode): debris.</summary>
		Model,
		/// <summary>Anything else (trails, ribbons, decals, lens flares, distortion ...): left out.</summary>
		Unsupported,
	}

	/// <summary>When and how many particles a shape gives off, in frames (see <see cref="VfxEffect.FramesPerSecond"/>).</summary>
	public sealed class VfxEmitter
	{
		public string Kind;
		/// <summary>First emission frame.</summary>
		public int Delay;
		/// <summary>Frames between emissions (0: every frame).</summary>
		public int Interval;
		/// <summary>Frames after the delay during which it emits; 0 emits once, at the delay.</summary>
		public int Length;
		public int MinCount = 1, MaxCount = 1;
		/// <summary>Chance of each emission happening, 0..1.</summary>
		public float Probability = 1f;
		/// <summary>Only in the effect's first run (a looping effect doesn't repeat it).</summary>
		public bool FirstLoopOnly;
		/// <summary>Why this emitter is approximated, or null.</summary>
		public string Note;

		/// <summary>True when frame <paramref name="frame"/> of a run is an emission frame.</summary>
		public bool EmitsAt( int frame )
		{
			int since = frame - Delay;
			if ( since < 0 ) return false;
			if ( Length <= 0 ) return since == 0;
			if ( since >= Length ) return false;
			return Interval <= 1 || since % Interval == 0;
		}
	}

	/// <summary>Where a shape's sprite comes from in its texture: one fixed cell, a random cell, or cells played over its life.</summary>
	public enum VfxCellMode { Fixed, Random, Animated }

	/// <summary>The texture and how a shape is blended (from its material node).</summary>
	public sealed class VfxMaterial
	{
		public string Type;
		/// <summary>The .ftex path, or null.</summary>
		public string Texture;
		public bool Additive;
		/// <summary>Lit by the scene (FxLightInfluenceMaterialNode and kin) rather than glowing.</summary>
		public bool Lit;
		/// <summary>Colour multiplier for glowing materials (inferred from FxDynamicLuminanceMaterialNode's luminance).</summary>
		public float Brightness = 1f;
		/// <summary>The flipbook grid the material declares (1 x 1: none).</summary>
		public int Columns = 1, Rows = 1;
		/// <summary>
		/// FxDynamicLuminanceMaterialNode's flipbook rate (property 12, a float: 1 on every single-cell material, 0.06 to 8 on
		/// grids; its unit is unknown). Above 0 on a grid, the material plays its cells (over the particle's life here).
		/// </summary>
		public float AnimationRate;
		/// <summary>
		/// The texture is a tangent-space normal map (TppLiquidMaterial2Node's liquids): its colour isn't meant to be seen,
		/// only its alpha (the runtime draws it white, tinted by the particle's colour).
		/// </summary>
		public bool NormalMap;
		public string Note;
	}

	/// <summary>One shape of an effect, with the nodes that feed each of its inputs (-1: none).</summary>
	public sealed class VfxShape
	{
		public VfxNode Node;
		public VfxShapeKind Kind;
		public VfxEmitter Emitter;
		/// <summary>Particle life in frames (from the life node), with a random spread; -1: lives as long as the effect.</summary>
		public int LifeFrames = 60, LifeSpread;
		public VfxMaterial Material;
		public int Position = -1, Scale = -1, Rotation = -1, Colour = -1, Uv = -1, Intensity = -1, Range = -1;
		/// <summary>The model (PathCode64 of an .fmdl) for model particles.</summary>
		public ulong Model;
		public VfxCellMode CellMode;
		/// <summary>The texture grid used to cut cells (1 x 1: the whole texture) and the fixed cell or the number of cells played.</summary>
		public int Columns = 1, Rows = 1, Cell, CellCount = 1;
		/// <summary>
		/// Planes: the point of the quad the particle's position is, in texture coordinates (0..1, V down; 0.5, 0.5 the
		/// middle). A sight line or beam has its pivot at one end (0.5, 1).
		/// </summary>
		public float PivotX = 0.5f, PivotY = 0.5f;
		/// <summary>
		/// Planes: a streak along the way the particle moves (FxPlaneRotShapeNode property 1 = 7, property 2 "Direction":
		/// the muzzle flashes' fire streaks), its texture's top at the pivot and its length ahead, turned about its length to
		/// face the camera. Inferred: drawn as a plain plane it hung under the muzzle.
		/// </summary>
		public bool AlongMotion;
		/// <summary>
		/// Planes: turned about one of the effect's axes to face the camera (FxPlaneRotShapeNode property 1: 2 Y, 3 Z, the
		/// forward, and so 1 X, which none has; 0 here for none): a searchlight's beam, a muzzle flash's flame.
		/// **Inferred**: a plane's long side lies along that axis in every one that has a fixed rotation.
		/// </summary>
		public int FacingAxis;
		/// <summary>Why the shape is left out or approximated, or null.</summary>
		public string Note;

		public override string ToString() => $"{Node.Index} {Node.TypeName} ({Kind})";
	}

	/// <summary>A Wwise event the effect posts when it starts (FxSoundCallProgramEffectNode), and the one it posts when stopped.</summary>
	public sealed class VfxSound
	{
		public string Event;
		public string StopEvent;
	}

	/// <summary>
	/// An effect made ready to play: its shapes with their emitters, lives, materials and input nodes, its sounds, and a
	/// general evaluator for the value nodes (each class worked out once, see docs/SURVIVE_EFFECTS.md). Engine-neutral:
	/// values come out in Fox Engine effect space (metres, Y up, +Z forward), sizes in metres, rotations in degrees,
	/// colours as RGBA. Unsupported nodes are skipped with a note, never thrown on.
	/// </summary>
	public sealed class VfxEffect
	{
		/// <summary>Frames per second of the effect's frame counts (emitter delays and intervals, lives, effect length). An assumption.</summary>
		public const float FramesPerSecond = 60f;

		public string Name;
		public VfxFile File;

		/// <summary>The effect's length in frames (FxModuleGraph's first property).</summary>
		public int Frames;
		public float Seconds => Frames / FramesPerSecond;

		/// <summary>
		/// The frames that repeat while it is kept going: it plays in up to <see cref="LoopEnd"/>, goes round from
		/// <see cref="LoopStart"/>, and plays out from <see cref="LoopEnd"/> when it is stopped (a wormhole opens, stays open
		/// and shuts). Both 0: the whole of it repeats.
		/// </summary>
		public int LoopStart, LoopEnd;

		public readonly List<VfxShape> Shapes = new List<VfxShape>();
		public readonly List<VfxSound> Sounds = new List<VfxSound>();

		/// <summary>Each shape's most particles alive at once in an uncapped run (see <see cref="VfxPlayback.MeasurePeaks"/>), once measured.</summary>
		public int[] ShapePeaks;

		/// <summary>What was left out or approximated, one line each (for logs and the probe).</summary>
		public readonly List<string> Notes = new List<string>();

		// Per node: the source node feeding each input port (-1: none), and the operation it evaluates as
		int[][] inputs;
		Op[] ops;

		enum Op
		{
			Zero, Pass, Const, Color, Random, Composition, Multiply, TimeScale, Keyframe, DragTime, Velocity, VelocityTime,
			Accel, AccelTime, Verlet, Spread, Line, Receive, GameTime, Flicker, Product, Lod, CameraAngle,
		}

		/// <summary>Makes an effect ready to play. Never throws on content it doesn't know: that is left out with a note.</summary>
		public static VfxEffect Build( VfxFile file, string name )
		{
			var effect = new VfxEffect { Name = name, File = file };
			int n = file.Nodes.Count;
			effect.inputs = new int[n][];
			for ( int i = 0; i < n; i++ ) effect.inputs[i] = Array.Empty<int>();
			foreach ( var edge in file.Edges )
			{
				var list = effect.inputs[edge.To];
				if ( list.Length <= edge.ToPort )
				{
					var grown = new int[edge.ToPort + 1];
					for ( int k = 0; k < grown.Length; k++ ) grown[k] = k < list.Length ? list[k] : -1;
					effect.inputs[edge.To] = list = grown;
				}
				list[edge.ToPort] = edge.From;
			}
			effect.ops = new Op[n];
			for ( int i = 0; i < n; i++ ) effect.ops[i] = OpOf( file.Nodes[i] );

			var graph = file.Graph;
			if ( graph == null )
			{
				effect.Notes.Add( "no FxModuleGraph: nothing to play" );
				return effect;
			}
			effect.Frames = Math.Max( 1, graph.Int( 0 ) );
			// Properties 7, 8: the range; 9: how it plays (2: in, round the range, out). A range of one frame (a hold) is left
			if ( graph.Int( 9 ) == 2 && graph.Int( 7 ) is >= 0 and var loopStart && graph.Int( 8 ) is var loopEnd && loopEnd > loopStart && loopEnd <= effect.Frames )
				(effect.LoopStart, effect.LoopEnd) = (loopStart, loopEnd);
			foreach ( int source in effect.inputs[graph.Index] )
			{
				if ( source < 0 ) continue;
				var node = file.Nodes[source];
				if ( node.Role == VfxNodeRole.Shape ) effect.Shapes.Add( effect.BuildShape( node ) );
				else if ( node.TypeName == "FxSoundCallProgramEffectNode" )
				{
					string play = node.String( 11 ), stop = node.String( 12 );
					if ( !string.IsNullOrEmpty( play ) || !string.IsNullOrEmpty( stop ) )
						effect.Sounds.Add( new VfxSound { Event = string.IsNullOrEmpty( play ) ? null : play, StopEvent = string.IsNullOrEmpty( stop ) ? null : stop } );
				}
				else effect.Notes.Add( $"{node}: not played (program effect)" );
			}
			foreach ( var shape in effect.Shapes )
				if ( shape.Note != null ) effect.Notes.Add( $"{shape}: {shape.Note}" );
			for ( int i = 0; i < n; i++ )
				if ( effect.ops[i] == Op.Pass && file.Nodes[i].Role is VfxNodeRole.Vector or VfxNodeRole.Unknown && !PassThroughByDesign( file.Nodes[i].TypeName ) )
					effect.Notes.Add( $"{file.Nodes[i]}: evaluated as a pass-through" );
			return effect;
		}

		static bool PassThroughByDesign( string type ) =>
			type == "FxCameraCorrectionVectorNode" || type == "FxUVMapVectorNode" || type == "FxUVMapRandomVectorNode" || type == "FxUVAnimeIntervalVectorNode";

		static Op OpOf( VfxNode node )
		{
			switch ( node.TypeName )
			{
				case "FxConstVectorNode": return Op.Const;
				case "FxColorVectorNode": return Op.Color;
				case "FxRandomVectorNode": return Op.Random;
				case "FxCompositionVectorNode": return Op.Composition;
				case "FxMultiplyVectorNode": return Op.Multiply;
				case "FxTimeScaleVectorNode": return Op.TimeScale;
				case "FxKeyframeVectorNode": return Op.Keyframe;
				case "FxDragTimeVectorNode": return Op.DragTime;
				case "FxUniformVelocityVectorNode": return Op.Velocity;
				case "FxUniformVelocityTimeVectorNode": return Op.VelocityTime;
				case "FxUniformAccelVectorNode": return Op.Accel;
				case "FxVelocityVerletVectorNode": return Op.Verlet;
				case "FxUniformAccelTimeVectorNode": return Op.AccelTime;
				case "FxSpreadVectorNode": return Op.Spread;
				case "FxInterpolateLineVectorNode": return Op.Line;
				case "FxReceiveVectorNode": return Op.Receive;
				case "FxGameTimeVectorNode": return Op.GameTime;
				case "FxLodVectorNode": return Op.Lod;
				case "FxCameraAngleVectorNode": return Op.CameraAngle;
				case "Unnamed_a19c5ab35d73": return Op.Flicker;
				case "Unnamed_c562fcbd414e": return Op.Product;
				default: return node.Role is VfxNodeRole.Vector or VfxNodeRole.Unknown ? Op.Pass : Op.Zero;
			}
		}

		int Input( int node, int port ) => port < inputs[node].Length ? inputs[node][port] : -1;

		VfxShape BuildShape( VfxNode node )
		{
			var shape = new VfxShape { Node = node };
			int i = node.Index;
			switch ( node.TypeName )
			{
				case "FxSpriteRotShapeNode":
				case "FxPlaneRotShapeNode":
					shape.Kind = node.TypeName == "FxPlaneRotShapeNode" ? VfxShapeKind.Plane : VfxShapeKind.Sprite;
					shape.Position = Input( i, 3 ); shape.Scale = Input( i, 4 ); shape.Rotation = Input( i, 5 ); shape.Uv = Input( i, 6 ); shape.Colour = Input( i, 7 );
					if ( shape.Kind == VfxShapeKind.Plane ) { shape.PivotX = node.Float( 6, 0, 0.5f ); shape.PivotY = node.Float( 7, 0, 0.5f ); shape.AlongMotion = node.String( 2 ) == "Direction"; if ( node.Int( 1 ) is >= 1 and <= 3 and var axis ) shape.FacingAxis = axis; }
					break;
				case "FxSpriteShapeNode":
				case "FxPlaneShapeNode":
					shape.Kind = node.TypeName == "FxPlaneShapeNode" ? VfxShapeKind.Plane : VfxShapeKind.Sprite;
					shape.Position = Input( i, 3 ); shape.Scale = Input( i, 4 ); shape.Uv = Input( i, 5 ); shape.Colour = Input( i, 6 );
					if ( shape.Kind == VfxShapeKind.Plane ) { shape.PivotX = node.Float( 4, 0, 0.5f ); shape.PivotY = node.Float( 5, 0, 0.5f ); }
					break;
				case "FxPointLightShapeNode":
					shape.Kind = VfxShapeKind.Light;
					shape.Position = Input( i, 2 ); shape.Colour = Input( i, 3 ); shape.Intensity = Input( i, 4 ); shape.Range = Input( i, 5 );
					break;
				case "FxModelShapeNode":
				case "FxCloneShapeNode":
					shape.Kind = VfxShapeKind.Model;
					shape.Model = node.TypeName == "FxModelShapeNode" ? node.UInt64( 8 ) : node.UInt64( 7 );
					shape.Position = Input( i, 2 ); shape.Scale = Input( i, 3 ); shape.Rotation = Input( i, 4 ); shape.Colour = Input( i, 5 );
					break;
				default:
					shape.Kind = VfxShapeKind.Unsupported;
					shape.Note = "shape type not drawn";
					break;
			}
			shape.Emitter = BuildEmitter( Input( i, 0 ) );
			BuildLife( shape, Input( i, 1 ) );
			if ( shape.Kind is VfxShapeKind.Sprite or VfxShapeKind.Plane )
			{
				int material = Input( i, 2 );
				shape.Material = material >= 0 ? BuildMaterial( File.Nodes[material] ) : new VfxMaterial { Type = "none", Note = "no material" };
				if ( shape.Material.Note != null ) shape.Note = shape.Material.Note;
				if ( shape.Material.Type == "FxDistortionMaterialNode" ) shape.Kind = VfxShapeKind.Unsupported;
				BuildCells( shape );
			}
			if ( shape.Emitter.Note != null ) shape.Note = shape.Note == null ? shape.Emitter.Note : shape.Note + "; " + shape.Emitter.Note;
			return shape;
		}

		VfxEmitter BuildEmitter( int index, int depth = 0 )
		{
			if ( index < 0 ) return new VfxEmitter { Kind = "none", Note = "no emitter: one particle at the start" };
			var node = File.Nodes[index];
			// Modifiers wrap the emitter on their input 0: FxNumLodEmitNode scales its counts by distance (played at the
			// near level, 100 %), FxFirstLoopOnlyEmitNode lets it emit in the effect's first run only
			if ( node.TypeName is "FxNumLodEmitNode" or "FxFirstLoopOnlyEmitNode" )
			{
				int inner = Input( index, 0 );
				if ( inner >= 0 && depth < 8 )
				{
					var wrapped = BuildEmitter( inner, depth + 1 );
					wrapped.Kind = $"{node.TypeName}({wrapped.Kind})";
					if ( node.TypeName == "FxFirstLoopOnlyEmitNode" ) wrapped.FirstLoopOnly = true;
					return wrapped;
				}
			}
			var e = new VfxEmitter { Kind = node.TypeName };
			switch ( node.TypeName )
			{
				case "FxIntervalProbabilityEmitNode":
					e.Delay = node.Int( 0 ); e.Interval = node.Int( 5 ); e.Length = node.Int( 6 );
					e.MaxCount = node.Int( 8 ); e.MinCount = node.Int( 9 );
					e.Probability = Math.Clamp( node.Float( 10, 0, 100f ) / 100f, 0f, 1f );
					break;
				case "FxDelayNumEmitNode":
					e.Delay = node.Int( 0 ); e.MinCount = node.Int( 2 ); e.MaxCount = node.Int( 3 );
					break;
				case "FxFirstLoopOnlyEmitNode":
					e.FirstLoopOnly = true;
					e.Note = "FxFirstLoopOnlyEmitNode wraps no emitter: one particle at the start";
					break;
				default:
					e.Note = $"{node.TypeName}: emits one particle at the start";
					break;
			}
			if ( e.MinCount > e.MaxCount ) (e.MinCount, e.MaxCount) = (e.MaxCount, e.MinCount);
			e.MinCount = Math.Clamp( e.MinCount, 0, 1000 );
			e.MaxCount = Math.Clamp( e.MaxCount, 0, 1000 );
			return e;
		}

		void BuildLife( VfxShape shape, int index )
		{
			if ( index < 0 ) return;
			var node = File.Nodes[index];
			switch ( node.TypeName )
			{
				case "FxConstLifeNode": shape.LifeFrames = Math.Max( 1, node.Int( 0 ) ); break;
				case "FxRandomLifeNode": shape.LifeFrames = Math.Max( 1, node.Int( 0 ) ); shape.LifeSpread = Math.Max( 0, node.Int( 1 ) ); break;
				default: shape.LifeFrames = -1; break; // FxInfinityLifeNode, FxReceiveLifeNode: as long as the effect
			}
		}

		VfxMaterial BuildMaterial( VfxNode node )
		{
			var m = Material( node );
			// Ground Zeroes' play all over a level by night: water and smoke of their own brightness would glow in the dark
			if ( File.Version == 0 && !m.Additive && ( m.NormalMap || node.TypeName is "FxDynamicLuminanceMaterialNode" or "FxScrollAnimationMaterialNode" ) ) m.Lit = true;
			return m;
		}

		static VfxMaterial Material( VfxNode node )
		{
			var m = new VfxMaterial { Type = node.TypeName };
			foreach ( var s in node.AllStrings() )
				if ( s.EndsWith( ".ftex", StringComparison.OrdinalIgnoreCase ) ) m.Texture = s;
			switch ( node.TypeName )
			{
				case "FxDynamicLuminanceMaterialNode":
					m.Additive = node.Int( 0 ) == 1;
					m.Brightness = MathF.Sqrt( Math.Clamp( node.Float( 6, 0, 1f ), 0.05f, 30f ) );
					m.Rows = Math.Clamp( node.Int( 13 ), 1, 16 );
					m.Columns = Math.Clamp( node.Int( 14 ), 1, 16 );
					m.AnimationRate = node.Float( 12 );
					break;
				case "TppLiquidMaterial2Node":
				case "TppLiquidMaterialNode":
					m.NormalMap = true;
					break;
				case "FxDistortionMaterialNode":
					m.Note = "distortion (heat haze) isn't drawn";
					break;
				case "FxLightInfluenceMaterialNode":
				case "TppSpecularLightInfluenceMaterialNode":
				case "TppSmokeMaterialNode":
				case "Unnamed_1dd3880501ec":
				case "TppRainMaterialNode":
					m.Lit = true;
					break;
			}
			if ( m.Texture == null && m.Note == null ) m.Note = $"{node.TypeName}: no texture";
			return m;
		}

		void BuildCells( VfxShape shape )
		{
			var m = shape.Material;
			shape.Columns = m.Columns;
			shape.Rows = m.Rows;
			var uv = shape.Uv >= 0 ? File.Nodes[shape.Uv] : null;
			switch ( uv?.TypeName )
			{
				case "FxUVMapRandomVectorNode":
					shape.Rows = Math.Clamp( uv.Int( 0 ), 1, 16 );
					shape.Columns = Math.Clamp( uv.Int( 1 ), 1, 16 );
					shape.CellMode = VfxCellMode.Random;
					shape.CellCount = shape.Columns * shape.Rows;
					return;
				case "FxUVAnimeIntervalVectorNode":
					shape.Rows = Math.Clamp( uv.Int( 2 ), 1, 16 );
					shape.Columns = Math.Clamp( uv.Int( 3 ), 1, 16 );
					shape.CellMode = VfxCellMode.Animated;
					shape.CellCount = shape.Columns * shape.Rows;
					return;
				case "FxUVMapVectorNode":
				{
					var rect = uv.Vector( 4 );
					if ( rect.Z > 0 && rect.W > 0 )
					{
						shape.Columns = Math.Clamp( (int)MathF.Round( 1f / rect.Z ), 1, 16 );
						shape.Rows = Math.Clamp( (int)MathF.Round( 1f / rect.W ), 1, 16 );
						shape.Cell = (int)MathF.Round( rect.Y / rect.W ) * shape.Columns + (int)MathF.Round( rect.X / rect.Z );
					}
					break;
				}
			}
			// A flipbook material that plays its cells (a positive rate on a grid), shown from one cell or whole: animate over life
			if ( m.AnimationRate > 0 && shape.Columns * shape.Rows > 1 )
			{
				shape.CellMode = VfxCellMode.Animated;
				shape.Cell = 0;
				shape.CellCount = shape.Columns * shape.Rows;
			}
			else shape.CellCount = 1;
		}

		/// <summary>A stable pseudo-random number in [0, 1) for a particle, a node and a slot.</summary>
		public static float Random( uint seed, int node, int slot )
		{
			uint h = seed ^ ( (uint)node * 0x9E3779B1u ) ^ ( (uint)slot * 0x85EBCA77u );
			h ^= h >> 16; h *= 0x7FEB352Du; h ^= h >> 15; h *= 0x846CA68Bu; h ^= h >> 16;
			return ( h >> 8 ) * ( 1f / 16777216f );
		}

		/// <summary>What a value node sees of its particle.</summary>
		public struct Sample
		{
			public uint Seed;
			/// <summary>Seconds since the particle was born.</summary>
			public float Age;
			/// <summary>Its life so far, 0..1.</summary>
			public float Life;
			/// <summary>Seconds since the effect started.</summary>
			public float EffectTime;
			/// <summary>Values the owner passes in by name (FxReceiveVectorNode, e.g. "Color"); may be null.</summary>
			public IReadOnlyDictionary<string, Vector4> Inputs;
			/// <summary>Metres from the camera to the effect (FxLodVectorNode); 0 when unknown.</summary>
			public float CameraDistance;
			/// <summary>
			/// The way from the effect to the camera, a unit vector in the effect's own axes (Fox: Y up, +Z forward), for
			/// FxCameraAngleVectorNode; zero when unknown (then the camera counts as side on).
			/// </summary>
			public Vector3 CameraDirection;
		}

		/// <summary>The value of node <paramref name="node"/> for a particle (zero for -1).</summary>
		public Vector4 Evaluate( int node, in Sample s ) => Evaluate( node, s, 0 );

		static float Lerp( float a, float b, float t ) => a + ( b - a ) * t;

		static Vector4 Masked( Vector4 changed, Vector4 kept, VfxNode node )
		{
			// Properties 1..4 keep W, X, Y, Z of the first input unchanged
			if ( node.Bool( 1 ) ) changed.W = kept.W;
			if ( node.Bool( 2 ) ) changed.X = kept.X;
			if ( node.Bool( 3 ) ) changed.Y = kept.Y;
			if ( node.Bool( 4 ) ) changed.Z = kept.Z;
			return changed;
		}

		Vector4 Evaluate( int index, in Sample s, int depth )
		{
			if ( index < 0 || depth > 64 ) return Vector4.Zero;
			var node = File.Nodes[index];
			int a = Input( index, 0 ), b = Input( index, 1 );
			switch ( ops[index] )
			{
				case Op.Const:
					return node.Vector( 2 ) * node.Float( 0, 0, 1f );
				case Op.Color:
					return node.Vector( 0 );
				case Op.Random:
				{
					Vector4 max = node.Vector( 5 ), min = node.Vector( 6 );
					bool uniform = node.Bool( 8 );
					float r0 = Random( s.Seed, index, 0 );
					var r = uniform ? new Vector4( r0 ) : new Vector4( Random( s.Seed, index, 1 ), Random( s.Seed, index, 2 ), Random( s.Seed, index, 3 ), r0 );
					return ( min + ( max - min ) * r ) * node.Float( 0, 0, 1f );
				}
				case Op.Composition:
				{
					var x = Evaluate( a, s, depth + 1 );
					if ( b < 0 ) return x;
					return Masked( x + Evaluate( b, s, depth + 1 ) * node.Float( 0 ), x, node );
				}
				case Op.Multiply:
				{
					var x = Evaluate( a, s, depth + 1 );
					if ( b < 0 ) return x;
					return Masked( x * Evaluate( b, s, depth + 1 ), x, node );
				}
				case Op.TimeScale:
				{
					var x = a >= 0 ? Evaluate( a, s, depth + 1 ) : Vector4.One;
					return Masked( x * Lerp( node.Float( 5 ), node.Float( 0 ), s.Life ), x, node );
				}
				case Op.Keyframe:
				{
					if ( a >= 0 && ops[a] == Op.CameraAngle )
					{
						// Fed a camera angle, the curve is read at that angle (radians; keys such as 0, 1.3, 3.14 to 0, 1, 0
						// show a muzzle's side flame side on and hide it seen down the barrel), not over the particle's life
						float angle = Evaluate( a, s, depth + 1 ).X;
						return new Vector4( CurveAt( node, 1, angle ), CurveAt( node, 2, angle ), CurveAt( node, 3, angle ), CurveAt( node, 0, angle ) );
					}
					var curve = new Vector4( Curve( node, 1, s ), Curve( node, 2, s ), Curve( node, 3, s ), Curve( node, 0, s ) );
					return a >= 0 ? Evaluate( a, s, depth + 1 ) * curve : curve;
				}
				case Op.DragTime:
				{
					float k = node.Float( 0 ), scale = node.Float( 2, 0, 1f );
					float t = k > 1e-4f ? ( 1f - MathF.Exp( -k * s.Age ) ) / k : s.Age;
					return new Vector4( t * ( scale == 0 ? 1f : scale ) );
				}
				case Op.Velocity:
					return Evaluate( a, s, depth + 1 ) * s.Age;
				case Op.VelocityTime:
					return Evaluate( a, s, depth + 1 ) * ( b >= 0 ? Evaluate( b, s, depth + 1 ) : new Vector4( s.Age ) );
				case Op.Accel:
				{
					// Port 0 the starting velocity (a spread, an upward push), port 1 the acceleration (mostly gravity)
					var result = Evaluate( a, s, depth + 1 ) * s.Age;
					if ( b >= 0 ) result += Evaluate( b, s, depth + 1 ) * ( 0.5f * s.Age * s.Age );
					return result;
				}
				case Op.AccelTime:
				{
					// As Accel, the velocity's time given on port 2 (a drag time) when there is one
					int time = Input( index, 2 );
					var result = Evaluate( a, s, depth + 1 ) * ( time >= 0 ? Evaluate( time, s, depth + 1 ) : new Vector4( s.Age ) );
					if ( b >= 0 ) result += Evaluate( b, s, depth + 1 ) * ( 0.5f * s.Age * s.Age );
					return result;
				}
				case Op.Verlet:
				{
					// The other way round: port 0 the acceleration (it points down in every use), port 1 the starting velocity
					var result = Evaluate( a, s, depth + 1 ) * ( 0.5f * s.Age * s.Age );
					if ( b >= 0 ) result += Evaluate( b, s, depth + 1 ) * s.Age;
					return result;
				}
				case Op.Spread:
				{
					// A direction in a cone about +Y (property 0: its full angle, degrees), turned by property 10's quaternion,
					// at a speed between properties 2 and 1
					float cone = Math.Clamp( node.Float( 0 ), 0f, 360f ) * ( MathF.PI / 360f );
					float around = ( node.Float( 9, 0, 360f ) == 0 ? 360f : node.Float( 9, 0, 360f ) ) * ( MathF.PI / 180f );
					float cosMin = MathF.Cos( cone );
					float cosT = Lerp( 1f, cosMin, Random( s.Seed, index, 0 ) );
					float sinT = MathF.Sqrt( MathF.Max( 0f, 1f - cosT * cosT ) );
					float phi = around * Random( s.Seed, index, 1 );
					var dir = new Vector3( sinT * MathF.Cos( phi ), cosT, sinT * MathF.Sin( phi ) );
					var q = node.Vector( 10 );
					var rotation = new Quaternion( q.X, q.Y, q.Z, q.W );
					if ( rotation.LengthSquared() > 0.5f ) dir = Vector3.Transform( dir, Quaternion.Normalize( rotation ) );
					float speed = Lerp( node.Float( 2 ), node.Float( 1 ), Random( s.Seed, index, 2 ) );
					var result = new Vector4( dir * speed, 0f );
					return a >= 0 ? result * Evaluate( a, s, depth + 1 ) : result;
				}
				case Op.Line:
				{
					var result = Vector4.Lerp( node.Vector( 0 ), node.Vector( 1 ), Random( s.Seed, index, 0 ) );
					return a >= 0 ? result * Evaluate( a, s, depth + 1 ) : result;
				}
				case Op.Receive:
				{
					string name = node.String( 9 );
					if ( name != null && s.Inputs != null && s.Inputs.TryGetValue( name, out var given ) ) return given;
					return node.Vector( 1 );
				}
				case Op.GameTime:
					return new Vector4( s.EffectTime );
				case Op.Flicker:
				{
					int step = (int)( s.EffectTime * 20f );
					var result = Vector4.Lerp( node.Vector( 4 ), node.Vector( 3 ), Random( s.Seed + (uint)step * 7919u, index, 0 ) );
					return a >= 0 ? result * Evaluate( a, s, depth + 1 ) : result;
				}
				case Op.Product:
				{
					var x = Evaluate( a, s, depth + 1 );
					return b >= 0 ? x * Evaluate( b, s, depth + 1 ) : x;
				}
				case Op.Lod:
				{
					// A scale by distance from the camera, with no inputs: property 1 at property 3's distance, property 0
					// at property 2's, in between straight, held beyond either end (a muzzle flash x1 near grows to x2 at
					// 100 m, so it stays visible far off). Property 4 is left out: it reads as the value for another
					// setting (it is 0 where property 1 is 1 and the other way round in TPP's far lamp flares). **Inferred.**
					float far = node.Float( 0 ), near = node.Float( 1 ), farAt = node.Float( 2 ), nearAt = node.Float( 3 );
					float t = farAt != nearAt ? Math.Clamp( ( s.CameraDistance - nearAt ) / ( farAt - nearAt ), 0f, 1f ) : 0f;
					return new Vector4( Lerp( near, far, t ) );
				}
				case Op.CameraAngle:
				{
					// The angle, radians 0 to pi, between one of the effect's axes (property 0: 0 X, 1 Y, 2 Z, its forward)
					// and the way to the camera. Property 1 (a flag, set in most) is left out. **Inferred** from the curves
					// it feeds (keyed 0 to 3.14) and the muzzle flashes' look; side on when the camera is unknown.
					var axis = node.Int( 0 ) switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
					var toCamera = s.CameraDirection;
					float angle = toCamera.LengthSquared() > 1e-6f ? MathF.Acos( Math.Clamp( Vector3.Dot( axis, Vector3.Normalize( toCamera ) ), -1f, 1f ) ) : MathF.PI / 2f;
					return new Vector4( angle );
				}
				case Op.Pass:
					return a >= 0 ? Evaluate( a, s, depth + 1 ) : Vector4.Zero;
				default:
					return Vector4.Zero;
			}
		}

		/// <summary>
		/// One channel of a keyframe node (0 W, 1 X, 2 Y, 3 Z): property 1 + channel is its key count, 7 + 2 channel its
		/// times, 8 + 2 channel its values. Times up to 1 are a share of the particle's life; longer ones are frames.
		/// A channel with no keys is 1.
		/// </summary>
		/// <summary>One channel of a keyframe node read at <paramref name="t"/> in its keys' own units (a camera angle).</summary>
		static float CurveAt( VfxNode node, int channel, float t )
		{
			int count = Math.Min( node.Int( 1 + channel ), Math.Min( node.Count( 7 + 2 * channel ), node.Count( 8 + 2 * channel ) ) );
			if ( count <= 0 ) return 1f;
			int timeProperty = 7 + 2 * channel, valueProperty = 8 + 2 * channel;
			if ( t <= node.Float( timeProperty, 0 ) ) return node.Float( valueProperty, 0 );
			for ( int k = 1; k < count; k++ )
			{
				float t1 = node.Float( timeProperty, k );
				if ( t > t1 ) continue;
				float t0 = node.Float( timeProperty, k - 1 );
				return Lerp( node.Float( valueProperty, k - 1 ), node.Float( valueProperty, k ), t1 > t0 ? ( t - t0 ) / ( t1 - t0 ) : 1f );
			}
			return node.Float( valueProperty, count - 1 );
		}

		static float Curve( VfxNode node, int channel, in Sample s )
		{
			int count = Math.Min( node.Int( 1 + channel ), Math.Min( node.Count( 7 + 2 * channel ), node.Count( 8 + 2 * channel ) ) );
			if ( count <= 0 ) return 1f;
			int timeProperty = 7 + 2 * channel, valueProperty = 8 + 2 * channel;
			float last = node.Float( timeProperty, count - 1 );
			float t = last > 1.0001f ? s.Age * FramesPerSecond : s.Life;
			if ( t <= node.Float( timeProperty, 0 ) ) return node.Float( valueProperty, 0 );
			for ( int k = 1; k < count; k++ )
			{
				float t1 = node.Float( timeProperty, k );
				if ( t > t1 ) continue;
				float t0 = node.Float( timeProperty, k - 1 );
				float f = t1 > t0 ? ( t - t0 ) / ( t1 - t0 ) : 1f;
				return Lerp( node.Float( valueProperty, k - 1 ), node.Float( valueProperty, k ), f );
			}
			return node.Float( valueProperty, count - 1 );
		}
	}
}
