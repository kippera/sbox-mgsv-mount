using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Where The Phantom Pain keeps the sound banks its effects' events play from: every .sbp in /Assets/tpp/sound/asset/
	/// (not the per-language voice folders below it), unnamed packages after the named ones. Spoken voice banks (vox_*,
	/// read by <see cref="VoiceLines"/>) and music (bgm) are left out. Bank version 88. Engine-neutral, shared by the mount
	/// and the verify tool.
	/// </summary>
	public static class TppSounds
	{
		public const string AssetFolder = "/Assets/tpp/sound/asset/";

		public static bool IsEffectBank( ArchiveEntry entry )
		{
			if ( entry.Extension != "sbp" ) return false;
			var name = entry.Name;
			if ( name == null ) return true;
			if ( !name.StartsWith( AssetFolder, StringComparison.OrdinalIgnoreCase ) ) return false;
			var file = name.Substring( AssetFolder.Length );
			if ( file.IndexOf( '/' ) >= 0 ) return false;
			return !file.StartsWith( "vox_", StringComparison.OrdinalIgnoreCase ) && !file.StartsWith( "bgm", StringComparison.OrdinalIgnoreCase )
				&& !file.StartsWith( "tpp_bgm", StringComparison.OrdinalIgnoreCase );
		}

		/// <summary>TPP's anim event registrations (the same 11 as Survive's) and the soldiers' own anim event sounds.</summary>
		public const string SetupPath = "/Assets/tpp/sound/scripts/motion/setup.lua", SoldierPath = "/Assets/tpp/sound/scripts/chara/SoundTppSoldier.lua";

		/// <summary>
		/// The switch values a soldier's anim event sounds take, as SoundTppSoldier.lua sets them and the banks name them:
		/// <c>soldier_type_switch</c> "nom" (a plain soldier), <c>soldier_foot_switch</c> the surface symbol and the step
		/// ("SOILA_Wk", "ROCKA_Rn", "SOILA_WkC" ...), <c>soldier_suit_switch</c> the step alone. Steps: Wk walk, WkC crouched
		/// walk, Rn run, RnC crouched run, Dh dash.
		/// </summary>
		public static WwiseSwitches SoldierSwitches( string surface, string step )
		{
			var switches = new WwiseSwitches();
			switches.Set( "soldier_type_switch", "nom" );
			switches.Set( "soldier_foot_switch", ( surface ?? Soil ) + "_" + step );
			switches.Set( "soldier_suit_switch", step );
			switches.Set( "soldier_chest_switch", ( surface ?? Soil ) + "_hitwall" );
			return switches;
		}

		public const string Soil = "SOILA", Rock = "ROCKA", Grass = "GRASA", Gravel = "GRAVA", Wood = "WOODA", Iron = "IRONA", Tin = "TIN_A", Cloth = "CLOTA";

		/// <summary>
		/// The footstep surface symbol for a ground material named <paramref name="material"/> (an s&amp;box surface's
		/// name: "metal", "wood", "grass", "concrete" ...); soil when nothing matches, the game's commonest ground.
		/// </summary>
		public static string SurfaceFor( string material )
		{
			if ( string.IsNullOrEmpty( material ) ) return Soil;
			var m = material.ToLowerInvariant();
			if ( m.Contains( "sheet" ) || m.Contains( "tin" ) || m.Contains( "vent" ) ) return Tin;
			if ( m.Contains( "metal" ) || m.Contains( "iron" ) || m.Contains( "steel" ) || m.Contains( "grate" ) || m.Contains( "pipe" ) ) return Iron;
			if ( m.Contains( "wood" ) || m.Contains( "plank" ) || m.Contains( "plastic" ) || m.Contains( "paper" ) || m.Contains( "cardboard" ) ) return Wood;
			if ( m.Contains( "grass" ) || m.Contains( "foliage" ) || m.Contains( "leaf" ) || m.Contains( "turf" ) ) return Grass;
			if ( m.Contains( "gravel" ) || m.Contains( "pebble" ) ) return Gravel;
			if ( m.Contains( "cloth" ) || m.Contains( "carpet" ) || m.Contains( "fabric" ) || m.Contains( "rug" ) ) return Cloth;
			if ( m.Contains( "concrete" ) || m.Contains( "rock" ) || m.Contains( "stone" ) || m.Contains( "brick" ) || m.Contains( "tile" )
				|| m.Contains( "glass" ) || m.Contains( "asphalt" ) || m.Contains( "rubber" ) || m.Contains( "ceramic" ) || m.Contains( "marble" ) ) return Rock;
			return Soil;
		}

		/// <summary>The packages <see cref="IsEffectBank"/> picks, named ones first (by name), as library sources.</summary>
		public static List<SoundPackageSource> Sources( FileIndex files )
		{
			var named = new List<SoundPackageSource>();
			var unnamed = new List<SoundPackageSource>();
			foreach ( var file in files.InPriorityOrder )
			{
				if ( !IsEffectBank( file.Entry ) ) continue;
				var location = file;
				var source = new SoundPackageSource
				{
					Name = file.Entry.Name ?? file.Entry.Hash.ToString( "X16" ),
					ReadRange = ( offset, count ) => FileIndex.ReadRange( location, offset, count ),
				};
				( file.Entry.Name != null ? named : unnamed ).Add( source );
			}
			named.Sort( ( a, b ) => string.CompareOrdinal( a.Name, b.Name ) );
			named.AddRange( unnamed );
			return named;
		}
	}
}
