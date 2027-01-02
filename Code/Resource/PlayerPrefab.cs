using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Player;

namespace FoxEngine.Resource;

/// <summary>
/// "MGSV Character" on the Entities page: spawning it opens the chooser of who to play as, for whoever spawned it. All it
/// carries is the script component that does (<see cref="PlayerScripts.Entry"/>). The Phantom Pain's mount lists it, or
/// Ground Zeroes' when that is the only one of the two installed: the chooser shows both games' people either way.
/// </summary>
internal sealed class PlayerPrefab( string preview ) : ResourceLoader<FoxMount>
{
	const string Title = "MGSV Character";
	const string ResourcePath = "entities/mgsv_character";

	/// <summary>Registers the entry; false when it isn't this mount's to list.</summary>
	internal static bool Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		bool lists = mount.Game == FoxGame.Tpp || mount.Game == FoxGame.Gz && Sandbox.Mounting.Directory.Get( "mgsvtpp" )?.IsInstalled != true;
		if ( !lists || !taken.Add( ResourcePath + ".prefab" ) ) return false;
		// Shown as Snake in his fatigues with the scarf (the plain ones have no entry of their own)
		var snake = mount.Characters.Recipes.FirstOrDefault( r => r.Id.Contains( "/sna0_main1_def", StringComparison.OrdinalIgnoreCase ) )
			?? mount.Characters.Recipes.FirstOrDefault( r => r.Id.Contains( "/player_outfits/", StringComparison.OrdinalIgnoreCase ) );
		string preview = snake is null ? null : $"mount://{mount.Ident}/{snake.Id}.vmdl";
		var loader = new PlayerPrefab( preview );
		loader.Tags.Add( "item" );
		context.Add( ResourceType.PrefabFile, ResourcePath, loader );
		if ( preview is not null ) mount.prefabIcons.Add( ($"mount://{mount.Ident}/{ResourcePath}.prefab", preview) );
		return true;
	}

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Title )
			.WithMetadata( "Group", "MGSV" ).WithMetadata( "Category", "MGSV" );
		if ( preview is not null ) builder = builder.WithMetadata( "PreviewModel", preview );
		PlayerScripts.Ensure();
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title ) { NetworkMode = NetworkMode.Object };
			if ( TypeLibrary.GetType( PlayerScripts.Entry ) is { } entry ) go.Components.Create( entry );
			else Log.Warning( $"{Host.LogName}: the MGSV character scripts aren't loaded, so \"{Title}\" spawns nothing" );
		}
		return builder.Create();
	}
}
