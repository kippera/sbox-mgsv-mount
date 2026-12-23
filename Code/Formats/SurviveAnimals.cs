using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The animals of Metal Gear Survive's two whole lands (co-op's have none). Unlike The Phantom Pain's, the data sets with where
	/// they live don't say what they look like: "{land}_animal.lua" names for each area its kinds, and for a kind a package with it.
	/// </summary>
	public static class SurviveAnimals
	{
		/// <summary>The herds' kinds, whose packages name no model but have only its coat.</summary>
		static readonly Dictionary<string, string> Coats = new Dictionary<string, string>
		{
			["SsdSheep"] = "kkl0_main0_def_v00", ["SsdGoat"] = "csm0_main0_def_v00", ["SsdNubian"] = "nbn0_main0_def_v00", ["SsdBoer"] = "bor0_main0_def_v00",
			["SsdZebra"] = "zbr0_main0_def_v00", ["SsdDonkey"] = "dnk0_main0_def_v00", ["SsdOkapi"] = "okp0_main0_def_v00",
			["SsdWolf"] = "wlf0_main0_def_v00", ["SsdJackal"] = "jcl0_main0_def_v00", ["SsdLycaon"] = "lyc0_main0_def_v00",
		};

		const string Engine = "Tpp = {} ";

		public static List<MapAnimals> Read( MapEntry map, PackageIndex packages, FoxDataNames names, List<string> problems )
		{
			var all = new List<MapAnimals>();
			string script = $"/Assets/ssd/script/location/{map.Location}/{map.Location}_animal.lua";
			if ( !map.Partial || !packages.TryGet( $"/Assets/ssd/pack/location/{map.Location}/pack_common/{map.Location}_script.fpkd", script, out var file ) ) return all;
			try
			{
				var module = LuaData.Run( Engine + System.Text.Encoding.UTF8.GetString( FpkFile.ReadScript( packages.ReadMemory( file ).Span, script ) ) ).Module;
				var kinds = module?.Get( "animalInstancePackList" ) as LuaTable;
				if ( kinds == null || !(module.Get( "animalAreaSetting" ) is LuaTable areas) ) throw new InvalidDataException( "no list of animals" );
				foreach ( var area in areas.Array.OfType<LuaTable>() )
				{
					// Where there are several, the first is that of the story's later part
					if ( !((area.Get( "defines" ) as LuaTable)?.Array.OfType<LuaTable>().FirstOrDefault() is { } define) ) continue;
					var models = new Dictionary<string, string>( Coats );
					foreach ( var kind in (define.Get( "animal" ) as LuaTable)?.Array.OfType<string>() ?? Enumerable.Empty<string>() )
						if ( kinds.Get( kind ) is string package )
							foreach ( var set in Sets( package, packages, names ) )
								foreach ( var one in set.OfClass( "GameObject" ) )
									if ( one.GetString( "typeName" ) is { } type && one.GetEntity( "parameters" )?.GetString( "partsFile" ) is { Length: > 0 } parts )
										models[type] = Path.GetFileNameWithoutExtension( parts ).ToLowerInvariant();
					var places = define.Get( "locatorPack" );
					foreach ( var package in places is LuaTable several ? several.Array.OfType<string>() : new[] { places as string } )
						foreach ( var set in Sets( package, packages, names ) ) all.AddRange( MapAnimals.Read( set, models ) );
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is LuaDataException ) { problems.Add( $"the animals of {map.Location}: {e.Message}" ); }
			return all;
		}

		static IEnumerable<FoxDataSet> Sets( string package, PackageIndex packages, FoxDataNames names ) =>
			packages.WithExtension( "fox2" ).Where( f => f.Package.Path == package + "d" ).OrderBy( f => f.Path, StringComparer.Ordinal ).Select( f => FoxDataSet.Read( packages.ReadMemory( f ).Span, names ) );
	}
}
