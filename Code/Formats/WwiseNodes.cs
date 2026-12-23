using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>One value of a sound that follows something in the game: a curve from the game's parameter to the value.</summary>
	public sealed class WwiseCurve
	{
		/// <summary>What the parameter sets.</summary>
		public const uint Volume = 0, Pitch = 2, LowPass = 3;

		/// <summary>FNV-1 hash of the parameter's name in lower case ("rain_volume").</summary>
		public uint Parameter;
		public uint Target;

		/// <summary>2: the curve's value v is the gain 1 + v (0 as it is, -1 silent). 0: it is added.</summary>
		public byte Scaling;
		public (float X, float Y)[] Points = Array.Empty<(float, float)>();

		public float At( float x )
		{
			var p = Points;
			if ( p.Length == 0 ) return 0;
			if ( x <= p[0].X ) return p[0].Y;
			for ( int i = 1; i < p.Length; i++ )
				if ( x < p[i].X ) return p[i - 1].Y + (p[i].Y - p[i - 1].Y) * (x - p[i - 1].X) / Math.Max( p[i].X - p[i - 1].X, 1e-6f );
			return p[p.Length - 1].Y;
		}
	}

	/// <summary>A sound or a group of sounds as a bank describes it: how loud, how high, how dull, and what these follow.</summary>
	public sealed class WwiseNode
	{
		public uint Id, Parent, Wem;
		public byte Type;

		/// <summary>Decibels, cents, and how dull (0 clear to 100), with the range a random part is picked from.</summary>
		public float Volume, Pitch, LowPass, VolumeFrom, VolumeTo, PitchFrom, PitchTo;

		/// <summary>
		/// A sound that Wwise makes itself instead of playing a recording has no <see cref="Wem"/>: a pause of this many
		/// seconds (0 for anything else: Camp Omega's wind has some layers of noise made so, which aren't played here).
		/// </summary>
		public float Pause;

		/// <summary>Goes on for ever.</summary>
		public bool Endless;

		/// <summary>How it fades with distance (<see cref="WwiseNodes.Attenuation"/>); 0 when it doesn't.</summary>
		public uint Attenuation;

		public readonly List<WwiseCurve> Curves = new List<WwiseCurve>();
		public List<uint> Children = new List<uint>();

		/// <summary>
		/// A container that plays its children one after another, at random or in turn: <see cref="Gap"/> seconds after each
		/// ended, or after each began when <see cref="Rate"/>, give or take. One that doesn't plays a single one.
		/// </summary>
		public bool Continuous, Random, Rate;
		public float Gap, GapFrom, GapTo;

		/// <summary>How often it goes through its children; 0 for ever.</summary>
		public int Rounds = 1;
	}

	/// <summary>
	/// Reads what <see cref="WwiseBank"/> leaves out of a sound: its volume, pitch and filter, the game parameters these
	/// follow, its place among its groups, and its fading with distance. Bank versions 88 (Ground Zeroes and The Phantom Pain;
	/// the layout is written down in docs/STAGE4_MAPS_RESEARCH.md) and 118 (Metal Gear Survive; docs/SURVIVE_AUDIO.md). Reads
	/// on demand and keeps what it read.
	/// </summary>
	public sealed class WwiseNodes
	{
		const byte Attenuations = 14;

		/// <summary>Metal Gear Survive's bank version.</summary>
		public const uint Later = 118;
		const uint Silence = 0x00650002;
		readonly SoundLibrary library;
		readonly Dictionary<uint, WwiseNode> nodes = new Dictionary<uint, WwiseNode>();
		readonly Dictionary<uint, WwiseCurve> attenuations = new Dictionary<uint, WwiseCurve>();

		public WwiseNodes( SoundLibrary library ) { this.library = library; }

		/// <summary>The node, or null when there is none or it doesn't add up.</summary>
		public WwiseNode Get( uint id )
		{
			lock ( nodes )
			{
				if ( nodes.TryGetValue( id, out var known ) ) return known;
				WwiseNode node = null;
				if ( id != 0 && library.TryGetObject( id, out var bank, out var obj ) && bank.Version is 88 or Later && obj.Type is WwiseBank.SoundType or WwiseBank.RandomSequenceType or WwiseBank.SwitchType or WwiseBank.ActorMixerType or WwiseBank.LayerType )
				{
					try { node = bank.Version == Later ? ReadLater( library, bank, obj, id, out _ ) : Read( library, bank, obj, id ); }
					catch ( Exception e ) when ( e is IndexOutOfRangeException or ArgumentException ) { }
				}
				return nodes[id] = node;
			}
		}

		/// <summary>The node and the groups it is in, innermost first.</summary>
		public List<WwiseNode> Chain( uint id )
		{
			var chain = new List<WwiseNode>();
			for ( var node = Get( id ); node != null && chain.Count < 16; node = Get( node.Parent ) ) chain.Add( node );
			return chain;
		}

		/// <summary>The gain (as a <see cref="WwiseCurve"/> of scaling 2) over metres; null when there is none.</summary>
		public WwiseCurve Attenuation( uint id )
		{
			lock ( nodes )
			{
				if ( attenuations.TryGetValue( id, out var known ) ) return known;
				WwiseCurve curve = null;
				if ( id != 0 && library.TryGetObject( id, out var bank, out var obj ) && obj.Type == Attenuations )
				{
					try
					{
						var r = new Reader( bank.Data, obj );
						if ( r.U8() != 0 ) r.Skip( 20 ); // A cone
						int first = r.U8();
						// Which curve is for what: five kinds, later seven
						r.Skip( bank.Version == Later ? 6 : 4 );
						int count = r.U8();
						for ( int i = 0; i < count; i++ )
						{
							var c = new WwiseCurve { Scaling = r.U8() };
							c.Points = r.Points( r.U16() );
							if ( i == first ) curve = c;
						}
					}
					catch ( Exception e ) when ( e is IndexOutOfRangeException or ArgumentException ) { curve = null; }
				}
				return attenuations[id] = curve;
			}
		}

		struct Reader
		{
			readonly byte[] data;
			readonly int end;
			public int At;

			public Reader( byte[] data, WwiseObject obj ) { this.data = data; At = obj.Body; end = obj.Body + obj.Size; }

			public int Left => end - At;

			public void Skip( long count )
			{
				if ( count < 0 || count > Left ) throw new IndexOutOfRangeException();
				At += (int)count;
			}

			public byte U8() { Skip( 1 ); return data[At - 1]; }
			public ushort U16() { Skip( 2 ); return BitConverter.ToUInt16( data, At - 2 ); }
			public uint U32() { Skip( 4 ); return BitConverter.ToUInt32( data, At - 4 ); }
			public float F32() { Skip( 4 ); return BitConverter.ToSingle( data, At - 4 ); }

			public (float, float)[] Points( int count )
			{
				if ( count * 12 > Left ) throw new IndexOutOfRangeException();
				var points = new (float, float)[count];
				for ( int i = 0; i < count; i++ )
				{
					points[i] = (F32(), F32());
					Skip( 4 ); // How it bends between two points; straight is near enough
				}
				return points;
			}
		}

		/// <summary>
		/// A node of a version 118 bank. <paramref name="left"/>: bytes between where its settings end and its children (or the
		/// object's end) begin, 0 when all of it was understood.
		/// </summary>
		public static WwiseNode ReadLater( SoundLibrary library, WwiseBank bank, WwiseObject obj, uint id, out int left )
		{
			var node = new WwiseNode { Id = id, Type = obj.Type };
			var r = new Reader( bank.Data, obj );
			if ( obj.Type == WwiseBank.SoundType )
			{
				uint plugin = r.U32();
				r.U8();
				node.Wem = r.U32();
				r.Skip( 5 );
				if ( (plugin & 0xF) == 2 )
				{
					r.Skip( r.U32() );
					node.Pause = plugin == Silence && library.TryGetObject( node.Wem, out var other, out var settings ) && settings.Size >= 12 ? Math.Clamp( BitConverter.ToSingle( other.Data, settings.Body + 8 ), 0, 60 ) : 0;
					node.Wem = 0;
				}
			}
			r.U8();
			int effects = r.U8();
			if ( effects > 0 ) r.Skip( 1 + 7 * effects );
			r.U8();
			r.U32();
			node.Parent = r.U32();
			r.U8();

			int count = r.U8();
			var ids = new byte[count];
			for ( int i = 0; i < count; i++ ) ids[i] = r.U8();
			foreach ( byte property in ids )
			{
				if ( property == 0x3A ) { node.Endless = r.U32() == 0; continue; }
				float value = r.F32();
				if ( property == 0 ) node.Volume = value;
				else if ( property == 2 ) node.Pitch = value;
				else if ( property == 3 ) node.LowPass = value;
			}
			count = r.U8();
			ids = new byte[count];
			for ( int i = 0; i < count; i++ ) ids[i] = r.U8();
			foreach ( byte property in ids )
			{
				float from = r.F32(), to = r.F32();
				if ( property == 0 ) (node.VolumeFrom, node.VolumeTo) = (from, to);
				else if ( property == 2 ) (node.PitchFrom, node.PitchTo) = (from, to);
			}

			// Where it is heard from: its own say, and in the world
			if ( (r.U8() & 9) == 9 )
			{
				int how = r.U8();
				node.Attenuation = r.U32();
				if ( (how & 3) != 1 )
				{
					// It moves along a path of its own
					r.Skip( 5 );
					r.Skip( r.U32() * 16L );
					uint paths = r.U32();
					r.Skip( paths * 8L );
					r.Skip( paths * 12L );
				}
			}
			if ( (r.U8() & 8) != 0 ) r.Skip( 16 );
			r.Skip( 6 );
			uint groups = r.U32();
			for ( uint i = 0; i < groups; i++ )
			{
				r.Skip( 5 );
				r.Skip( r.U16() * 8 );
			}
			count = r.U16();
			for ( int i = 0; i < count; i++ )
			{
				var curve = new WwiseCurve { Parameter = r.U32() };
				r.Skip( 2 );
				curve.Target = r.U8();
				r.U32();
				curve.Scaling = r.U8();
				curve.Points = r.Points( r.U16() );
				node.Curves.Add( curve );
			}
			r.U32();

			node.Children = bank.Children( obj, out int at );
			int end = obj.Type == WwiseBank.SoundType || at < 0 ? obj.Body + obj.Size : obj.Type == WwiseBank.SwitchType ? at - 10 : at;
			if ( obj.Type == WwiseBank.RandomSequenceType )
			{
				node.Rounds = r.U16();
				r.Skip( 4 );
				(node.Gap, node.GapFrom, node.GapTo) = (r.F32() / 1000f, r.F32() / 1000f, r.F32() / 1000f);
				r.Skip( 2 );
				node.Rate = r.U8() == 5;
				r.U8();
				node.Random = r.U8() == 0;
				node.Continuous = (r.U8() & 8) != 0;
			}
			left = end - r.At;
			// A bank lists only the children it holds itself
			foreach ( var (other, same) in library.Definitions( id ) )
				if ( other != bank && same.Type == obj.Type )
					foreach ( uint child in other.Children( same ) ) if ( !node.Children.Contains( child ) ) node.Children.Add( child );
			return node;
		}

		static WwiseNode Read( SoundLibrary library, WwiseBank bank, WwiseObject obj, uint id )
		{
			var node = new WwiseNode { Id = id, Type = obj.Type };
			var r = new Reader( bank.Data, obj );
			if ( obj.Type == WwiseBank.SoundType )
			{
				uint plugin = r.U32();
				// Read from its own file as it plays, it has no place and size in the bank
				bool streamed = r.U32() == 1;
				node.Wem = r.U32();
				r.Skip( streamed ? 5 : 13 );
				if ( (plugin & 0xF) == 2 )
				{
					r.Skip( r.U32() );
					node.Pause = plugin == Silence && library.TryGetObject( node.Wem, out var other, out var settings ) && settings.Size >= 12 ? Math.Clamp( BitConverter.ToSingle( other.Data, settings.Body + 8 ), 0, 60 ) : 0;
					node.Wem = 0;
				}
			}
			r.U8();
			int effects = r.U8();
			if ( effects > 0 ) r.Skip( 1 + 7 * effects );
			r.U32();
			node.Parent = r.U32();
			r.Skip( 2 );

			int count = r.U8();
			var ids = new byte[count];
			for ( int i = 0; i < count; i++ ) ids[i] = r.U8();
			foreach ( byte property in ids )
			{
				if ( property == 7 ) { node.Endless = r.U32() == 0; continue; }
				float value = r.F32();
				if ( property == 0 ) node.Volume = value;
				else if ( property == 2 ) node.Pitch = value;
				else if ( property == 3 ) node.LowPass = value;
			}
			count = r.U8();
			ids = new byte[count];
			for ( int i = 0; i < count; i++ ) ids[i] = r.U8();
			foreach ( byte property in ids )
			{
				float from = r.F32(), to = r.F32();
				if ( property == 0 ) (node.VolumeFrom, node.VolumeTo) = (from, to);
				else if ( property == 2 ) (node.PitchFrom, node.PitchTo) = (from, to);
			}

			if ( r.U8() != 0 ) // Where it is heard from
			{
				r.U8();
				if ( r.U8() == 0 ) r.U8();
				else
				{
					uint kind = r.U32();
					node.Attenuation = r.U32();
					r.U8();
					if ( kind == 0 )
					{
						r.Skip( 10 );
						r.Skip( r.U32() * 16L );
						r.Skip( r.U32() * 16L );
					}
					else r.U8();
				}
			}
			r.Skip( 3 );
			if ( r.U8() != 0 ) r.Skip( 16 );
			r.Skip( 13 );
			uint groups = r.U32();
			for ( uint i = 0; i < groups; i++ )
			{
				r.Skip( 5 );
				r.Skip( r.U16() * 8 );
			}
			count = r.U16();
			for ( int i = 0; i < count; i++ )
			{
				var curve = new WwiseCurve { Parameter = r.U32(), Target = r.U32() };
				r.U32();
				curve.Scaling = r.U8();
				curve.Points = r.Points( r.U16() );
				node.Curves.Add( curve );
			}
			r.U32();

			if ( obj.Type == WwiseBank.RandomSequenceType )
			{
				node.Rounds = r.U16();
				r.Skip( 4 );
				(node.Gap, node.GapFrom, node.GapTo) = (r.F32() / 1000f, r.F32() / 1000f, r.F32() / 1000f);
				r.Skip( 2 );
				node.Rate = r.U8() == 5;
				r.U8();
				node.Random = r.U8() == 0;
				r.Skip( 3 );
				node.Continuous = r.U8() != 0;
				r.U8();
			}
			node.Children = bank.Children( obj );
			return node;
		}
	}
}
