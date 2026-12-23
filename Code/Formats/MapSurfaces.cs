using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// The s&amp;box surface (footsteps, bullet marks, friction) for a surface named in the game's collision: "MTR_" and four
	/// letters for the material, then a letter for the sort. s&amp;box has no stone; its default surface is concrete.
	/// </summary>
	public static class MapSurfaces
	{
		static readonly (string Kind, string Surface)[] Kinds =
		{
			("IRON", "metal"), ("PIPE", "metal"), ("ALRM", "metal"), ("TIN", "metal.sheet"), ("FENC", "metal.sheet"),
			("WOOD", "wood"), ("PLNT", "wood"), ("SOIL", "dirt"), ("GRAV", "dirt"), ("SAND", "dirt"), ("MUD", "dirt"),
			("TURF", "grass"), ("RLEF", "grass"), ("CLOT", "fabric"), ("PAPE", "cardboard"), ("PLAS", "plastic"), ("VINL", "plastic"),
			("RUBB", "rubber"), ("GLAS", "glass"), ("WATE", "water"), ("CONC", "default"), ("TILE", "default"), ("BRIC", "default"), ("LEAF", "grass"), ("ROCK", "default"), ("NONE", "default"),
		};

		static readonly Dictionary<uint, string> byHash = Build();

		static Dictionary<uint, string> Build()
		{
			var result = new Dictionary<uint, string>();
			foreach ( var (kind, surface) in Kinds )
			{
				result[GeomFile.MaterialHash( "MTR_" + kind )] = surface;
				for ( char sort = 'A'; sort <= 'Z'; sort++ ) result[GeomFile.MaterialHash( $"MTR_{kind}_{sort}" )] = surface;
			}
			return result;
		}

		/// <summary>Whether a surface hash is one of the known names.</summary>
		public static bool Known( uint hash ) => hash == 0 || byHash.ContainsKey( hash );

		public static string Of( uint hash ) => byHash.TryGetValue( hash, out var surface ) ? surface : "default";

		public static string Of( string name ) => Of( GeomFile.MaterialHash( name ) );
	}
}
