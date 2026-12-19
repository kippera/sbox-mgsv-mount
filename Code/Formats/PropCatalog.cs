using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// What the mounts register, and under which name. A game file "/Assets/tpp/x/y.fmdl" becomes the resource
	/// "Assets/tpp/x/y" (s&amp;box adds "mount://&lt;ident&gt;/" and ".vmdl"); an .ftex becomes a texture the same way.
	/// </summary>
	public static partial class PropCatalog
	{
		/// <summary>The resource path for a game path: no leading slash, no extension. Unnamed files (GZ) go under "unnamed/".</summary>
		public static string ResourcePath( string gamePath, bool named = true )
		{
			string path = Hashing.StripExtension( gamePath.Replace( '\\', '/' ) ).TrimStart( '/' );
			return named ? path : "unnamed/" + path;
		}

		/// <summary>
		/// True for models that are obviously not props, kept out of the spawn menu (still loadable by path): the game's
		/// shadow casters and collision helpers, which have nothing to draw (checked on every model in both games), and
		/// GZ's one model whose path is unknown. Everything else is listed, including characters and weapons, which load
		/// as static meshes in their bind pose until later stages give them skeletons.
		/// </summary>
		public static bool IsHidden( string gamePath, bool named )
		{
			if ( !named || gamePath == null ) return true;
			string path = gamePath.Replace( '\\', '/' ).ToLowerInvariant();
			string file = path.Substring( path.LastIndexOf( '/' ) + 1 );
			return path.Contains( "/shadow/" ) || path.Contains( "/collision/" ) || file.Contains( "_shdw" ) || file.Contains( "_coll" )
				|| NothingToDraw.Contains( gamePath )
				// Survive's two fog walls (untextured, opaque), and the distant-terrain tiles whose textures Survive
				// doesn't ship (they draw white)
				|| path.Contains( "/fog/" )
				|| ( path.StartsWith( "/assets/ssd/environ/stagelow/", StringComparison.Ordinal ) && ( path.Contains( "/large/" ) || file.StartsWith( "slow_", StringComparison.Ordinal ) ) );
		}

		/// <summary>
		/// Models that load with nothing to draw (every mesh hidden by default, or none at all) that the rules above miss:
		/// PropProbe's "listed but empty" lines for both games (TPP 7, Survive 16, two shared). Helpers, dummies, empty
		/// level-of-detail tiles and Survive's two base avatar bodies, which have 0 visible vertices (S2 dresses them).
		/// </summary>
		static readonly HashSet<string> NothingToDraw = new( StringComparer.OrdinalIgnoreCase )
		{
			"/Assets/ssd/chara/base/Scenes/bsf0_main0_def.fmdl",
			"/Assets/ssd/chara/base/Scenes/bsm0_main0_def.fmdl",
			"/Assets/ssd/environ/object/ssd_afgh/building/ssda_buld006/scenes/ssda_buld006_grid001.fmdl",
			"/Assets/ssd/environ/object/ssd_afgh/building/ssda_buld006/scenes/ssda_buld006_ndwp001.fmdl",
			"/Assets/ssd/environ/object/ssd_afgh/clod/ssda_clod007/scenes/ssda_clod007_vrtn002.fmdl",
			"/Assets/ssd/environ/object/ssd_afgh/dummy/ssda_dumy001/scenes/ssda_dumy001_camr001.fmdl",
			"/Assets/ssd/environ/object/ssd_afgh/dummy/ssda_dumy001/scenes/ssda_dumy001_wall001.fmdl",
			"/Assets/ssd/environ/stagelow/afgh/small/126/scenes/s_afgh_126_148_lod0_g8.fmdl",
			"/Assets/ssd/environ/stagelow/afgh/small/126/scenes/s_afgh_126_150_lod0_g8.fmdl",
			"/Assets/ssd/environ/stagelow/afgh/small/128/scenes/s_afgh_128_152_lod0_g8.fmdl",
			"/Assets/ssd/weapon/bul/Scenes/bu53_main0_def.fmdl",
			"/Assets/tpp/environ/object/cyprus/window/cypr_wndw002/scenes/cypr_wndw002_trsw001.fmdl",
			"/Assets/tpp/environ/object/middle_africa/cube/mafr_cube001/scenes/mafr_cube001.fmdl",
			"/Assets/tpp/environ/object/middle_africa/tree/mafr_tree017/scenes/mafr_tree017_vrtn001.fmdl",
			"/Assets/tpp/environ/object/mother_base/light/mtbs_lght003/scenes/mtbs_lght003_plan001.fmdl",
			"/Assets/tpp/environ/object/mother_base/light/mtbs_lght009/scenes/mtbs_lght009_dvsn009.fmdl",
			"/Assets/tpp/environ/object/old_mother_base/functional_object/ombs_fnco001/scenes/ombs_fnco001_fndt001.fmdl",
			"/Assets/tpp/environ/object/old_mother_base/functional_object/ombs_fnco001/scenes/ombs_fnco001_fndt002.fmdl",
			"/Assets/tpp/environ/object/old_mother_base/functional_object/ombs_fnco001/scenes/ombs_fnco001_lift001.fmdl",
			"/Assets/tpp/item/pra/Scenes/pra0_qhns0_def.fmdl",
			"/Assets/tpp/weapon/bld/Scenes/bl00_blod0_cov.fmdl",
		};

		/// <summary>
		/// True when Metal Gear Survive's model at this path is byte for byte The Phantom Pain's (2,185 of its 4,896 models,
		/// <see cref="SharedWithTpp"/>, generated offline). The Survive mount keeps these off its spawn menu when The Phantom
		/// Pain is installed, since its mount lists the same prop; they stay loadable by path.
		/// </summary>
		public static bool IsSharedWithTpp( string gamePath ) =>
			gamePath != null && Array.BinarySearch( SharedWithTpp, Hashing.HashFileName( gamePath.Replace( '\\', '/' ) ) ) >= 0;
	}
}
