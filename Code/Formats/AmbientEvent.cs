using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>The values of the game parameters sounds follow, by the hash of their names.</summary>
	public sealed class AmbientValues
	{
		readonly Dictionary<uint, float> values = new Dictionary<uint, float>();

		public AmbientValues()
		{
			// Set by the game's code, their names not known; what they do is seen in the curves that follow them
			values[0x426f6ef0] = 0; // Turns everything down as it rises
			values[0x91086b61] = 1; // Slows and lowers below 1: the speed of time
			values[0xd0b253d4] = 1; // The wind over the whole level, on or off
			values[0x19ec4c4a] = 1; // The rain over the whole level, on or off
			values[MapAmbience.Clock] = 0;
			Set( MapAmbience.Loudness, 1 );
			Set( MapAmbience.InOut, MapAmbience.Outdoors );
		}

		public void Set( string name, float value ) => values[WwiseBank.Fnv1Lower( name )] = value;

		public void Set( uint parameter, float value ) => values[parameter] = value;

		public float this[uint parameter] => values.TryGetValue( parameter, out float value ) ? value : 0;

		/// <summary>How loud nodes in one another are together (1 as recorded), and what is added to pitch (cents) and dullness (0-100).</summary>
		public (float Gain, float Pitch, float LowPass) Of( List<WwiseNode> chain )
		{
			float decibels = 0, gain = 1, pitch = 0, dull = 0;
			foreach ( var node in chain )
			{
				decibels += node.Volume;
				pitch += node.Pitch;
				foreach ( var curve in node.Curves )
				{
					float value = curve.At( this[curve.Parameter] );
					if ( curve.Target == WwiseCurve.Volume )
					{
						if ( curve.Scaling == 2 ) gain *= Math.Clamp( 1 + value, 0, 4 );
						else decibels += value;
					}
					else if ( curve.Target == WwiseCurve.Pitch ) pitch += value;
					else if ( curve.Target == WwiseCurve.LowPass ) dull += value;
				}
			}
			return (gain * MathF.Pow( 10, decibels / 20 ), pitch, dull);
		}
	}

	/// <summary>One sound to play now, with the nodes from it up to the one its event plays (that one not included).</summary>
	public sealed class AmbientShot
	{
		public uint Wem;
		public bool Endless;

		/// <summary>Seconds after the first of what its part plays this time.</summary>
		public float Delay;
		public readonly List<WwiseNode> Chain = new List<WwiseNode>();

		/// <summary>Picked for this time: decibels and cents.</summary>
		public float Volume, Pitch;

		/// <summary>How dull it is always (0-100), so that it can be made so once.</summary>
		public float LowPass;
	}

	/// <summary>One thing an event plays: a sound that goes on, or a group that plays one sound after another.</summary>
	public sealed class AmbientPart
	{
		public WwiseNode Target;

		/// <summary>The target and the groups it is in.</summary>
		public List<WwiseNode> Chain;

		/// <summary>Its gain over metres; null when it is heard alike everywhere.</summary>
		public WwiseCurve Fading;

		/// <summary>Plays again and again.</summary>
		public bool Repeats => Target.Type == WwiseBank.RandomSequenceType && Target.Continuous && Target.Rounds == 0;

		/// <summary>The farthest it is heard, metres; endless without <see cref="Fading"/>.</summary>
		public float Reach => Fading == null || Fading.Points.Length == 0 ? float.PositiveInfinity : Fading.Points[Fading.Points.Length - 1].X;

		/// <summary>Every recording it may play, with how dull each always is.</summary>
		public List<(uint Wem, float LowPass)> Recordings( WwiseNodes nodes )
		{
			var found = new List<(uint, float)>();
			var seen = new HashSet<uint>();
			float above = 0;
			for ( int i = 1; i < Chain.Count; i++ ) above += Chain[i].LowPass;
			void Visit( WwiseNode node, float dull, int depth )
			{
				if ( node == null || depth > 8 || !seen.Add( node.Id ) ) return;
				dull += node.LowPass;
				if ( node.Wem != 0 && !found.Contains( (node.Wem, dull) ) ) found.Add( (node.Wem, dull) );
				foreach ( uint child in node.Children ) Visit( nodes.Get( child ), dull, depth + 1 );
			}
			Visit( Target, above, 0 );
			return found;
		}

		readonly Dictionary<uint, int> last = new Dictionary<uint, int>();

		/// <summary>
		/// What it plays this time, and how long that takes in all (<paramref name="length"/>). <paramref name="lengthOf"/>
		/// gives a recording's seconds.
		/// </summary>
		public List<AmbientShot> Choose( WwiseNodes nodes, Random random, Func<uint, float> lengthOf, out float length )
		{
			var shots = new List<AmbientShot>();
			length = Choose( nodes, Target, new List<WwiseNode>(), random, lengthOf, 0, shots );
			return shots;
		}

		/// <summary>Adds what a node plays from <paramref name="at"/> on; returns when it ends.</summary>
		float Choose( WwiseNodes nodes, WwiseNode node, List<WwiseNode> above, Random random, Func<uint, float> lengthOf, float at, List<AmbientShot> shots )
		{
			if ( node == null || above.Count > 8 || shots.Count > 32 ) return at;
			above = new List<WwiseNode>( above ) { node };
			if ( node.Type == WwiseBank.SoundType )
			{
				if ( node.Wem == 0 ) return at + node.Pause;
				var shot = new AmbientShot { Wem = node.Wem, Endless = node.Endless, Delay = at };
				foreach ( var n in above )
				{
					shot.Volume += n.VolumeFrom + (n.VolumeTo - n.VolumeFrom) * (float)random.NextDouble();
					shot.Pitch += n.PitchFrom + (n.PitchTo - n.PitchFrom) * (float)random.NextDouble();
					shot.LowPass += n.LowPass;
					if ( n != Target ) shot.Chain.Add( n );
				}
				foreach ( var n in Chain ) if ( n != Target ) shot.LowPass += n.LowPass;
				shots.Add( shot );
				return at + lengthOf( node.Wem );
			}
			if ( node.Type == WwiseBank.LayerType || node.Type == WwiseBank.ActorMixerType )
			{
				float end = at;
				foreach ( var child in node.Children ) end = Math.Max( end, Choose( nodes, nodes.Get( child ), above, random, lengthOf, at, shots ) );
				return end;
			}
			int count = node.Children.Count;
			if ( count == 0 ) return at;
			// One of the part itself is played again and again by whoever plays it, one child at a time
			bool all = node.Continuous && !(node == Target && Repeats);
			float over = at;
			for ( int i = 0; i < (all ? count * Math.Clamp( node.Rounds, 1, 8 ) : 1); i++ )
			{
				int pick = 0;
				bool before = last.TryGetValue( node.Id, out int previous );
				if ( node.Random )
				{
					pick = random.Next( count );
					// Never the same twice running
					if ( before && count > 1 && pick == previous ) pick = (pick + 1 + random.Next( count - 1 )) % count;
				}
				else if ( before ) pick = (previous + 1) % count;
				last[node.Id] = pick;
				float ended = Choose( nodes, nodes.Get( node.Children[pick] ), above, random, lengthOf, at, shots );
				over = Math.Max( over, ended );
				at = Math.Max( node.Rate ? at + Gap( node, random ) : ended + Gap( node, random ), at + 0.02f );
			}
			return over;
		}

		static float Gap( WwiseNode node, Random random ) => node.Gap + node.GapFrom + (node.GapTo - node.GapFrom) * (float)random.NextDouble();

		/// <summary>Seconds from the start of what it plays now to the next.</summary>
		public float Next( float length, Random random )
			=> Math.Max( Gap( Target, random ) + (Target.Rate ? 0 : length), 0.05f );
	}

	/// <summary>A sound event of a level's surroundings with all that shapes it.</summary>
	public sealed class AmbientEvent
	{
		public string Name;
		public readonly List<AmbientPart> Parts = new List<AmbientPart>();

		/// <summary>Null when the banks have no such event, or it plays nothing.</summary>
		public static AmbientEvent Read( SoundLibrary library, WwiseNodes nodes, string name )
		{
			if ( !library.TryGetObject( WwiseBank.Fnv1Lower( name ), out var bank, out var ev ) || ev.Type != WwiseBank.EventType ) return null;
			var result = new AmbientEvent { Name = name };
			foreach ( var id in bank.EventActions( ev ) )
			{
				if ( !library.TryGetObject( id, out var actions, out var action ) || !actions.TryGetAction( action, out ushort type, out uint target ) || type != WwiseBank.PlayAction ) continue;
				var chain = nodes.Chain( target );
				if ( chain.Count == 0 ) continue;
				var part = new AmbientPart { Target = chain[0], Chain = chain };
				foreach ( var node in chain )
					if ( (part.Fading = nodes.Attenuation( node.Attenuation )) != null ) break;
				result.Parts.Add( part );
			}
			return result.Parts.Count > 0 ? result : null;
		}
	}

	/// <summary>Makes a sound duller, as the banks ask for: 0 leaves it be, 100 leaves only a rumble.</summary>
	public static class AmbientFilter
	{
		/// <summary>Roughly what Wwise's own scale comes to.</summary>
		public static float Cutoff( float dullness ) => 20000f * MathF.Pow( 2, -6.6f * Math.Clamp( dullness, 0, 100 ) / 100 );

		/// <summary>A filtered copy of 16-bit sound (Butterworth, two poles). It goes round twice, so that a loop still joins up.</summary>
		public static byte[] LowPass( byte[] pcm, int channels, int rate, float dullness )
		{
			float cutoff = Math.Min( Cutoff( dullness ), rate * 0.45f );
			var result = new byte[pcm.Length];
			float k = MathF.Tan( MathF.PI * cutoff / rate ), norm = 1 / (1 + MathF.Sqrt( 2 ) * k + k * k);
			float b0 = k * k * norm, a1 = 2 * (k * k - 1) * norm, a2 = (1 - MathF.Sqrt( 2 ) * k + k * k) * norm;
			int frames = pcm.Length / 2 / channels;
			for ( int c = 0; c < channels; c++ )
			{
				float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
				// The lead-in: the last second or so
				for ( int i = Math.Max( 0, frames - rate ) - frames; i < frames; i++ )
				{
					int at = ((i < 0 ? i + frames : i) * channels + c) * 2;
					float x = BitConverter.ToInt16( pcm, at );
					float y = b0 * (x + 2 * x1 + x2) - a1 * y1 - a2 * y2;
					(x2, x1, y2, y1) = (x1, x, y1, y);
					if ( i < 0 ) continue;
					short s = (short)Math.Clamp( y, short.MinValue, short.MaxValue );
					result[at] = (byte)s;
					result[at + 1] = (byte)(s >> 8);
				}
			}
			return result;
		}
	}
}
