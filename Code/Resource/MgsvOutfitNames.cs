using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's own names for the player's outfits, for player addons' menus: the R&amp;D menu's suit names read
/// from the game files (<see cref="OutfitNames"/>), by the outfit's stem (the last part of its model's path,
/// "sna2_main0_def_v00"). The outfits' NPC prefabs carry the same title in their "Title" metadata, but loading a prefab
/// builds the whole body; these read only names. Nothing to add to a scene: call the static methods.
/// </summary>
[Title( "MGSV Outfit Names" ), Category( "MGSV" ), Icon( "checkroom" )]
public sealed class MgsvOutfitNames : Component
{
	/// <summary>
	/// The outfit's name ("Sneaking Suit", "Battle Dress, female", "Olive Drab"), or null when The Phantom Pain isn't
	/// mounted, the stem isn't one of its player outfits, or the game names it nowhere (the hospital gown, the avatar).
	/// </summary>
	public static string NameOf( string stem ) => Look( stem ).Name;

	/// <summary>The spawn menu's title for the outfit, as its prefab's: its name and stem ("Sneaking Suit (sna4_main0_def_v00)"), or null as <see cref="NameOf"/>.</summary>
	public static string TitleOf( string stem ) => Look( stem ).Title;

	// Names by stem, for the character list they were found in (a remount makes a new one, and this starts again)
	static readonly Dictionary<string, (string Name, string Title)> known = new( StringComparer.OrdinalIgnoreCase );
	static object knownFor;

	static (string Name, string Title) Look( string stem )
	{
		if ( string.IsNullOrEmpty( stem ) || Effects.MgsvEffects.Mount is not { } mount || mount.Characters is not { } characters ) return default;
		lock ( known )
		{
			if ( knownFor != characters ) { known.Clear(); knownFor = characters; }
			if ( known.TryGetValue( stem, out var found ) ) return found;
			(string, string) result = default;
			foreach ( var recipe in characters.Recipes )
				if ( recipe.Group == "Player outfits" && string.Equals( System.IO.Path.GetFileName( recipe.Id ), stem, StringComparison.OrdinalIgnoreCase ) )
				{
					if ( WeaponModels.OutfitName( mount, recipe ) is { } name ) result = (name, OutfitNames.Title( name, System.IO.Path.GetFileName( recipe.Id ) ));
					break;
				}
			// A miss isn't kept: the names may not be read yet while the mount is still mounting
			if ( result.Item1 is not null ) known[stem] = result;
			return result;
		}
	}
}
