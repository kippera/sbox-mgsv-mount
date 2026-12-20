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
