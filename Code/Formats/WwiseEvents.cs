using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Switch values one emitter sets (Wwise switch group id to value id), as the game sets them per character: Survive's
	/// wanderers set <c>zmb_movement</c> to their kind (zmb, zmb1 ...), soldiers <c>soldier_type_switch</c>, footsteps the
	/// surface. Names are hashed with <see cref="WwiseBank.Fnv1Lower"/>.
	/// </summary>
	public sealed class WwiseSwitches
	{
		readonly Dictionary<uint, uint> values = new Dictionary<uint, uint>();

		public WwiseSwitches Set( string group, string value )
		{
			values[WwiseBank.Fnv1Lower( group )] = WwiseBank.Fnv1Lower( value );
			return this;
		}

		public bool TryGet( uint group, out uint value ) => values.TryGetValue( group, out value );

		public int Count => values.Count;

		public static readonly WwiseSwitches None = new WwiseSwitches();
	}

	/// <summary>One sound an event plays: its wem and the sound object that plays it.</summary>
	public readonly struct WwisePlay
	{
		public readonly uint Wem, Sound;
		public WwisePlay( uint wem, uint sound ) { Wem = wem; Sound = sound; }
	}

	/// <summary>
	/// Plays Wwise events the way the sound engine would for one-shots: an event's Play actions, down through the
	/// containers they target to sounds. A random container picks one child by its playlist weights, a sequence container
	/// the next child in turn (per container), a layer every child, a switch container the case for the emitter's value
	/// of its group (else its default case, else its first case that plays anything). Actions other than Play (stop, pause,
	/// volume, pitch, state and switch changes), music objects and source plugins (no file) are skipped. Never throws on
	/// odd data: it returns what it could resolve. Thread-safe (sequence positions are locked).
	/// </summary>
	public sealed class WwiseEventPlayer
	{
		readonly SoundLibrary library;
		readonly Dictionary<uint, int> sequencePositions = new Dictionary<uint, int>();

		public WwiseEventPlayer( SoundLibrary library ) { this.library = library; }

		/// <summary>The sounds one posting of <paramref name="eventId"/> plays (empty when the event isn't known or plays nothing).</summary>
		public List<WwisePlay> Resolve( uint eventId, WwiseSwitches switches, Random random )
		{
			var result = new List<WwisePlay>();
			Walk( eventId, switches ?? WwiseSwitches.None, random ?? new Random(), result, false );
			return result;
		}

		/// <summary>Every sound the event could ever play: every child of every container, every switch case.</summary>
		public List<WwisePlay> All( uint eventId )
		{
			var result = new List<WwisePlay>();
			Walk( eventId, WwiseSwitches.None, new Random( 0 ), result, true );
			return result;
		}

		void Walk( uint eventId, WwiseSwitches switches, Random random, List<WwisePlay> result, bool all )
		{
			try
			{
				if ( !library.TryGetObject( eventId, out var bank, out var ev ) || ev.Type != WwiseBank.EventType ) return;
				foreach ( var actionId in bank.EventActions( ev ) )
				{
					if ( !library.TryGetObject( actionId, out var actionBank, out var action ) ) continue;
					if ( !actionBank.TryGetAction( action, out ushort type, out uint target ) || type != WwiseBank.PlayAction ) continue;
					Node( target, switches, random, result, all, 0 );
				}
			}
			catch ( Exception e ) when ( e is ArgumentException || e is IndexOutOfRangeException || e is InvalidOperationException )
			{
				// Odd data: whatever resolved so far plays
			}
		}

		void Node( uint id, WwiseSwitches switches, Random random, List<WwisePlay> result, bool all, int depth )
		{
			if ( depth > 16 || result.Count > 512 ) return;
			var definitions = library.Definitions( id );
			if ( definitions.Count == 0 ) return;
			var (bank, obj) = definitions[0];
			switch ( obj.Type )
			{
				case WwiseBank.SoundType:
					if ( bank.TryGetSource( obj, out uint plugin, out _, out uint wem ) && WwiseBank.IsFilePlugin( plugin ) && wem != 0 )
						result.Add( new WwisePlay( wem, id ) );
					return;
				case WwiseBank.LayerType:
					foreach ( var child in Children( definitions ) ) Node( child, switches, random, result, all, depth + 1 );
					return;
				case WwiseBank.RandomSequenceType:
				{
					var children = Children( definitions );
					if ( all ) { foreach ( var child in children ) Node( child, switches, random, result, all, depth + 1 ); return; }
					if ( children.Count == 0 ) return;
					// Every bank's share of the playlist, in bank order
					bool sequence = false, continuous = false;
					var playlist = new List<(uint Id, int Weight)>();
					foreach ( var (b, o) in definitions )
					{
						if ( !b.TryGetPlaylist( o, out bool s, out bool c, out var part ) ) continue;
						sequence |= s;
						continuous |= c;
						foreach ( var item in part ) if ( !playlist.Exists( x => x.Id == item.Id ) ) playlist.Add( item );
					}
					if ( playlist.Count == 0 ) foreach ( var child in children ) playlist.Add( (child, 50000) );
					// A feedback node (controller rumble, TPP's footstep containers list some) plays nothing: never picked
					playlist.RemoveAll( x => library.TryGetObject( x.Id, out _, out var o ) && o.Type == WwiseBank.FeedbackNodeType );
					if ( playlist.Count == 0 ) return;
					// A continuous container plays its whole list (one after another in the game; together here)
					if ( continuous )
					{
						foreach ( var item in playlist ) Node( item.Id, switches, random, result, all, depth + 1 );
						return;
					}
					uint pick;
					if ( sequence )
					{
						lock ( sequencePositions )
						{
							sequencePositions.TryGetValue( id, out int at );
							pick = playlist[at % playlist.Count].Id;
							sequencePositions[id] = ( at + 1 ) % playlist.Count;
						}
					}
					else pick = Weighted( playlist, random );
					Node( pick, switches, random, result, all, depth + 1 );
					return;
				}
				case WwiseBank.SwitchType:
				{
					// Every bank's cases, merged
					uint group = 0, fallback = 0;
					bool found = false;
					var cases = new Dictionary<uint, List<uint>>();
					foreach ( var (b, o) in definitions )
					{
						if ( !b.TryGetSwitch( o, out _, out uint g, out uint d, out var part ) ) continue;
						if ( !found ) { group = g; fallback = d; found = true; }
						foreach ( var pair in part )
						{
							if ( !cases.TryGetValue( pair.Key, out var nodes ) ) cases[pair.Key] = nodes = new List<uint>();
							foreach ( var n in pair.Value ) if ( !nodes.Contains( n ) ) nodes.Add( n );
						}
					}
					if ( !found ) return;
					if ( all )
					{
						foreach ( var nodes in cases.Values ) foreach ( var node in nodes ) Node( node, switches, random, result, all, depth + 1 );
						return;
					}
					int before = result.Count;
					if ( switches.TryGet( group, out uint value ) && cases.TryGetValue( value, out var chosen ) )
						foreach ( var node in chosen ) Node( node, switches, random, result, all, depth + 1 );
					if ( result.Count > before ) return;
					if ( cases.TryGetValue( fallback, out var defaults ) )
						foreach ( var node in defaults ) Node( node, switches, random, result, all, depth + 1 );
					if ( result.Count > before ) return;
					foreach ( var nodes in cases.Values )
					{
						foreach ( var node in nodes ) Node( node, switches, random, result, all, depth + 1 );
						if ( result.Count > before ) return;
					}
					return;
				}
				default:
					// Actor-mixers aren't played; music objects (10-13) need the music engine
					return;
			}
		}

		static List<uint> Children( List<(WwiseBank Bank, WwiseObject Object)> definitions )
		{
			if ( definitions.Count == 1 ) return definitions[0].Bank.Children( definitions[0].Object );
			var children = new List<uint>();
			foreach ( var (b, o) in definitions )
				foreach ( var c in b.Children( o ) ) if ( !children.Contains( c ) ) children.Add( c );
			return children;
		}

		static uint Weighted( List<(uint Id, int Weight)> playlist, Random random )
		{
			long total = 0;
			foreach ( var item in playlist ) total += Math.Max( 0, item.Weight );
			if ( total <= 0 ) return playlist[random.Next( playlist.Count )].Id;
			long roll = (long)( random.NextDouble() * total );
			foreach ( var item in playlist )
			{
				roll -= Math.Max( 0, item.Weight );
				if ( roll < 0 ) return item.Id;
			}
			return playlist[playlist.Count - 1].Id;
		}
	}
}
