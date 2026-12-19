using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>The Fox Engine games the mounts read.</summary>
	public enum FoxGame { Tpp, Gz, Survive }

	/// <summary>
	/// Where a game keeps its content: the asset roots its files are looked up under, its own first. The Phantom Pain
	/// and Ground Zeroes keep everything under /Assets/tpp/; Metal Gear Survive keeps its own assets under /Assets/ssd/
	/// and ships many of The Phantom Pain's again under /Assets/tpp/. The readers keep their "/Assets/tpp/..." names and
	/// look them up through <see cref="Locate"/> and <see cref="Under"/>; neither changes anything for The Phantom Pain
	/// or Ground Zeroes, whose archives hold no /Assets/ssd/ path.
	/// </summary>
	public sealed class FoxContent
	{
		public const string TppRoot = "/Assets/tpp/", SsdRoot = "/Assets/ssd/";

		/// <summary>Every root any game uses, for checks that only read a path's shape (<see cref="SoldierTables.CharaFolder"/>).</summary>
		public static readonly IReadOnlyList<string> AllRoots = new[] { TppRoot, SsdRoot };

		public static readonly FoxContent Tpp = new FoxContent( FoxGame.Tpp, TppRoot );
		public static readonly FoxContent Gz = new FoxContent( FoxGame.Gz, TppRoot );
		public static readonly FoxContent Survive = new FoxContent( FoxGame.Survive, SsdRoot, TppRoot );

		/// <summary>
		/// Bumped when only Survive's character rules change: it goes into the stamp Survive's saved character list is
		/// checked against (<see cref="CatalogStamp"/>), so the other games' saved lists stay valid.
		/// </summary>
		public const int SurviveCatalogRevision = 1;

		public readonly FoxGame Game;

		/// <summary>The roots, the game's own first.</summary>
		public readonly IReadOnlyList<string> Roots;

		FoxContent( FoxGame game, params string[] roots )
		{
			Game = game;
			Roots = roots;
		}

		public static FoxContent For( FoxGame game ) => game == FoxGame.Gz ? Gz : game == FoxGame.Survive ? Survive : Tpp;

		/// <summary>"tpp", "gz" or "survive" (the verify tool's game names); anything else is The Phantom Pain.</summary>
		public static FoxContent FromName( string game ) => game == "gz" ? Gz : game == "survive" ? Survive : Tpp;

		/// <summary>Whether the mount reads form variations (GZ's variation paths are scrambled and no GZ model needs one).</summary>
		public bool UsesFormVariations => Game != FoxGame.Gz;

		public bool IsSurvive => Game == FoxGame.Survive;

		/// <summary>
		/// A "/Assets/tpp/..." path moved to the first root where <paramref name="exists"/> is true; the path itself when
		/// none is (so The Phantom Pain and Ground Zeroes get their argument back, found or not).
		/// </summary>
		public string Locate( string tppPath, Func<string, bool> exists )
		{
			if ( tppPath == null || !tppPath.StartsWith( TppRoot, StringComparison.OrdinalIgnoreCase ) ) return tppPath;
			foreach ( var root in Roots )
			{
				string path = root == TppRoot ? tppPath : root + tppPath.Substring( TppRoot.Length );
				if ( exists( path ) ) return path;
			}
			return tppPath;
		}

		/// <summary><see cref="Locate(string, Func{string, bool})"/> in the archives.</summary>
		public string Locate( string tppPath, FileIndex index ) => Locate( tppPath, p => index.TryGet( p, out _ ) );

		/// <summary>True when <paramref name="path"/> is under <paramref name="tppPrefix"/> ("/Assets/tpp/parts/chara/") moved to any of the roots.</summary>
		public bool Under( string path, string tppPrefix )
		{
			if ( path == null ) return false;
			if ( path.StartsWith( tppPrefix, StringComparison.OrdinalIgnoreCase ) ) return true;
			if ( !tppPrefix.StartsWith( TppRoot, StringComparison.OrdinalIgnoreCase ) ) return false;
			string rest = tppPrefix.Substring( TppRoot.Length );
			foreach ( var root in Roots )
				if ( root != TppRoot && path.StartsWith( root, StringComparison.OrdinalIgnoreCase )
					&& string.Compare( path, root.Length, rest, 0, rest.Length, StringComparison.OrdinalIgnoreCase ) == 0 ) return true;
			return false;
		}

		/// <summary>True for a path under the game's own root when that isn't The Phantom Pain's (Survive's /Assets/ssd/).</summary>
		public bool IsOwn( string path ) => Roots[0] != TppRoot && path != null && path.StartsWith( Roots[0], StringComparison.OrdinalIgnoreCase );

		/// <summary>The stamp a game's saved character list is kept under: the index stamp, plus Survive's own revision.</summary>
		public string CatalogStamp( string indexStamp ) => indexStamp == null || Game != FoxGame.Survive ? indexStamp : indexStamp + "+ssd" + SurviveCatalogRevision;

		public override string ToString() => Game.ToString();
	}
}
