using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// One of a soldier's sight cones: how far it reaches (metres) and how wide it is (degrees, the whole width, so half
	/// of it each side of where he looks).
	/// </summary>
	public readonly struct SightCone
	{
		public readonly float Distance, HorizontalAngle, VerticalAngle;

		public SightCone( float distance, float horizontal, float vertical )
		{
			Distance = distance;
			HorizontalAngle = horizontal;
			VerticalAngle = vertical;
		}

		public bool IsEmpty => Distance <= 0 || HorizontalAngle <= 0 || VerticalAngle <= 0;

		public override string ToString() => IsEmpty ? "none" : $"{Distance} m, {HorizontalAngle}x{VerticalAngle} deg";
	}

	/// <summary>
	/// How close a target is in a soldier's sight, from the game's four nested cones: discovery (seen at once),
	/// indistinct, dim, far. The order is closest first.
	/// </summary>
	public enum SightBand { Discovery, Indistinct, Dim, Far }

	/// <summary>One sight set of the game (base, night, combat ...): a cone per band.</summary>
	public sealed class SightSet
	{
		public readonly SightCone[] Cones = new SightCone[4];

		public SightCone this[SightBand band] => Cones[(int)band];

		public override string ToString() => string.Join( "; ", Cones );

		/// <summary>
		/// This set changed band by band as <paramref name="to"/> differs from <paramref name="from"/> (distance and
		/// angles by their ratios), for a set the game has no variant of: Survive's wanderers get a night sight from the
		/// soldier table's night set over its base set. A band empty in any of the three stays as it is.
		/// </summary>
		public SightSet ScaledLike( SightSet from, SightSet to )
		{
			var scaled = new SightSet();
			for ( int i = 0; i < 4; i++ )
			{
				SightCone cone = Cones[i], a = from.Cones[i], b = to.Cones[i];
				scaled.Cones[i] = cone.IsEmpty || a.IsEmpty || b.IsEmpty ? cone : new SightCone(
					cone.Distance * b.Distance / a.Distance, cone.HorizontalAngle * b.HorizontalAngle / a.HorizontalAngle,
					cone.VerticalAngle * b.VerticalAngle / a.VerticalAngle );
			}
			return scaled;
		}
	}

	/// <summary>
	/// The game's tuning for what soldiers see and hear, from TPP's Soldier2ParameterTables.lua (the table handed to
	/// TppSoldier2.ReloadSoldier2ParameterTables). Distances are metres. When the file can't be read (Ground Zeroes on
	/// its own), <see cref="Defaults"/> holds the same values as TPP 1.0.15 ships.
	/// </summary>
	public sealed class SoldierSenses
	{
		public const string Script = "/Assets/tpp/level_asset/chara/enemy/Soldier2ParameterTables.lua";
		const string Function = "TppSoldier2.ReloadSoldier2ParameterTables";

		/// <summary>
		/// Metal Gear Survive's table for its bosses and creatures (the same sight layout, no hearing: that falls back to
		/// the soldiers' ranges).
		/// </summary>
		public const string BossScript = "/Assets/ssd/level_asset/chara/boss/BossParameterTables.lua";
		public const string BossFunction = "SsdBoss.ReloadBossParameterTables";

		/// <summary>Sight sets by the game's name without "Sight": "base", "night", "combat", "observe", "sniping" ...</summary>
		public readonly Dictionary<string, SightSet> Sight = new Dictionary<string, SightSet>( StringComparer.OrdinalIgnoreCase );

		/// <summary>Weather multipliers by name ("sandstorm", "rain", "cloudy", "foggy"): distance rate, angle rate.</summary>
		public readonly Dictionary<string, (float Distance, float Angle)> Weather = new Dictionary<string, (float, float)>( StringComparer.OrdinalIgnoreCase );

		/// <summary>
		/// Hearing range (metres) per noise class ("ss", "hs", "s", "m", "l", "hll", "ll", "alert", "special"), by weather
		/// ("normal", "sandstorm", "rain"). Zero means that class isn't heard at all in that weather.
		/// </summary>
		public readonly Dictionary<string, Dictionary<string, float>> Hearing = new Dictionary<string, Dictionary<string, float>>( StringComparer.OrdinalIgnoreCase );

		/// <summary>The life table: maxLife, sleepRecoverSec, faintRecoverSec, dyingSec ...</summary>
		public readonly Dictionary<string, float> Life = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );

		/// <summary>Where the values came from: the script's path, or "defaults".</summary>
		public string Source = "defaults";

		/// <summary>A sight set, or the base set when the game has no such set.</summary>
		public SightSet SightFor( string name ) => Sight.TryGetValue( name, out var set ) ? set : Sight["base"];

		/// <summary>A hearing range in metres, or 0 for a class not heard in that weather (or not known).</summary>
		public float HearingRange( string noiseClass, string weather = "normal" )
		{
			if ( !Hearing.TryGetValue( weather ?? "normal", out var ranges ) && !Hearing.TryGetValue( "normal", out ranges ) ) return 0;
			return ranges.TryGetValue( noiseClass, out var range ) ? range : 0;
		}

		/// <summary>The weather's multipliers, or (1, 1) for clear weather and names the game doesn't list.</summary>
		public (float Distance, float Angle) WeatherRates( string weather ) =>
			weather != null && Weather.TryGetValue( weather, out var rates ) ? rates : (1f, 1f);

		/// <summary>Reads the game's table; null when the script is missing or doesn't call the function.</summary>
		public static SoldierSenses Read( FileIndex index, List<string> problems, FoxContent content = null ) =>
			Read( index, problems, content, Script, Function );

		/// <summary>
		/// Reads a table of the same layout handed to another function (Survive's <see cref="BossScript"/>); null when
		/// the script is missing or doesn't call it.
		/// </summary>
		public static SoldierSenses Read( FileIndex index, List<string> problems, FoxContent content, string scriptPath, string function )
		{
			if ( index == null ) return null;
			string script = ( content ?? FoxContent.Tpp ).Locate( scriptPath, index );
			if ( !index.TryGet( script, out var location ) ) return null;
			LuaChunk chunk;
			try { chunk = LuaData.Run( location.Read() ); }
			catch ( LuaDataException e ) { problems?.Add( $"{script}: {e.Message}" ); return null; }

			foreach ( var call in chunk.CallsTo( function ) )
				if ( call.Table is { } table )
				{
					var senses = FromTable( table, problems );
					senses.Source = script;
					return senses;
				}
			problems?.Add( $"{script}: no {function} call" );
			return null;
		}

		/// <summary>Builds the tables from the argument the game's script passes (see <see cref="Read"/>).</summary>
		public static SoldierSenses FromTable( LuaTable table, List<string> problems )
		{
			var senses = new SoldierSenses();
			var sight = table.Get( "sightFormParameter" ) as LuaTable;
			if ( sight != null )
				foreach ( var pair in Pairs( sight ) )
				{
					if ( !( pair.Value is LuaTable entry ) || !pair.Key.EndsWith( "Sight", StringComparison.Ordinal ) ) continue;
					string name = pair.Key.Substring( 0, pair.Key.Length - "Sight".Length );
					if ( entry.Get( "distanceRate" ) != null )
					{
						senses.Weather[name] = (Float( entry.Get( "distanceRate" ), 1 ), Float( entry.Get( "angleRate" ), 1 ));
						continue;
					}
					var set = new SightSet();
					set.Cones[(int)SightBand.Discovery] = Cone( entry.Get( "discovery" ) );
					set.Cones[(int)SightBand.Indistinct] = Cone( entry.Get( "indis" ) );
					set.Cones[(int)SightBand.Dim] = Cone( entry.Get( "dim" ) );
					set.Cones[(int)SightBand.Far] = Cone( entry.Get( "far" ) );
					senses.Sight[name] = set;
				}
			if ( !senses.Sight.ContainsKey( "base" ) ) problems?.Add( "soldier senses: no baseSight in sightFormParameter" );

			if ( table.Get( "hearingRangeParameter" ) is LuaTable hearing )
				foreach ( var pair in Pairs( hearing ) )
				{
					if ( !( pair.Value is LuaTable ranges ) ) continue;
					var byClass = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
					foreach ( var range in Pairs( ranges ) ) byClass[range.Key] = Float( range.Value, 0 );
					senses.Hearing[pair.Key] = byClass;
				}

			if ( table.Get( "lifeParameterTable" ) is LuaTable life )
				foreach ( var pair in Pairs( life ) ) senses.Life[pair.Key] = Float( pair.Value, 0 );

			if ( !senses.Sight.ContainsKey( "base" ) || senses.Hearing.Count == 0 )
			{
				var fallback = Defaults();
				foreach ( var pair in fallback.Sight ) if ( !senses.Sight.ContainsKey( pair.Key ) ) senses.Sight[pair.Key] = pair.Value;
				foreach ( var pair in fallback.Hearing ) if ( !senses.Hearing.ContainsKey( pair.Key ) ) senses.Hearing[pair.Key] = pair.Value;
			}
			return senses;
		}

		/// <summary>
		/// TPP's values (Soldier2ParameterTables.lua as TPP 1.0.15 ships it), for when the game's file can't be read:
		/// the sight sets soldiers use on foot, the weather rates and the hearing ranges.
		/// </summary>
		public static SoldierSenses Defaults()
		{
			var senses = new SoldierSenses();
			void Set( string name, SightCone discovery, SightCone indis, SightCone dim, SightCone far )
			{
				var set = new SightSet();
				set.Cones[0] = discovery; set.Cones[1] = indis; set.Cones[2] = dim; set.Cones[3] = far;
				senses.Sight[name] = set;
			}
			Set( "base", new SightCone( 10, 48, 36 ), new SightCone( 20, 80, 60 ), new SightCone( 45, 80, 60 ), new SightCone( 70, 8, 12 ) );
			Set( "night", new SightCone( 10, 40, 30 ), new SightCone( 15, 60, 60 ), new SightCone( 35, 60, 60 ), new SightCone( 0, 0, 0 ) );
			Set( "combat", new SightCone( 10, 60, 36 ), new SightCone( 25, 100, 60 ), new SightCone( 50, 100, 60 ), new SightCone( 70, 30, 30 ) );
			senses.Weather["sandstorm"] = (0.6f, 0.8f);
			senses.Weather["rain"] = (1f, 1f);
			senses.Weather["cloudy"] = (1f, 1f);
			senses.Weather["foggy"] = (0.5f, 0.6f);
			var normal = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase )
				{ ["zero"] = 0, ["ss"] = 4.5f, ["hs"] = 5.5f, ["s"] = 9, ["m"] = 15, ["l"] = 30, ["hll"] = 60, ["ll"] = 160, ["alert"] = 160, ["special"] = 500 };
			senses.Hearing["normal"] = normal;
			senses.Hearing["sandstorm"] = new Dictionary<string, float>( normal, StringComparer.OrdinalIgnoreCase ) { ["ss"] = 0, ["hs"] = 0, ["s"] = 0 };
			senses.Hearing["rain"] = new Dictionary<string, float>( normal, StringComparer.OrdinalIgnoreCase ) { ["ss"] = 0, ["hs"] = 0, ["s"] = 4.5f };
			senses.Life["maxLife"] = 2600;
			senses.Life["sleepRecoverSec"] = 300;
			senses.Life["faintRecoverSec"] = 50;
			senses.Life["dyingSec"] = 60;
			return senses;
		}

		public override string ToString() =>
			$"{Source}: {Sight.Count} sight sets ({string.Join( ", ", Sight.Keys )}), {Weather.Count} weather rates, hearing for {Hearing.Count} weathers";

		static SightCone Cone( object value ) => value is LuaTable t
			? new SightCone( Float( t.Get( "distance" ), 0 ), Float( t.Get( "horizontalAngle" ), 0 ), Float( t.Get( "verticalAngle" ), 0 ) )
			: new SightCone( 0, 0, 0 );

		static float Float( object value, float fallback ) => LuaData.Number( value ) is double d ? (float)d : fallback;

		static IEnumerable<KeyValuePair<string, object>> Pairs( LuaTable table )
		{
			foreach ( var key in table.Keys )
				if ( key is string name ) yield return new KeyValuePair<string, object>( name, table.Get( name ) );
		}
	}
}
