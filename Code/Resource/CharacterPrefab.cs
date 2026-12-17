using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A person or animal as an entry on the spawn menu's NPCs page (under the game): a prefab tagged "npc" whose one
/// object draws the character's "ragdoll.vmdl" (see <see cref="CharacterLoader"/>) and simulates it with
/// <see cref="ModelPhysics"/>, so it spawns standing in its bind pose and falls as a ragdoll. There is no animation or
/// behaviour yet (stage 3): this is the way to get a whole, jointed person into the world. The standing model (the
/// prefab's PreviewModel) sizes the spawn preview and stands the ragdoll on the floor.
/// </summary>
/// <param name="recipe">The character.</param>
/// <param name="modelPath">Its registered model, "mount://&lt;ident&gt;/&lt;id&gt;.vmdl".</param>
internal sealed class CharacterPrefab( CharacterRecipe recipe, string modelPath ) : ResourceLoader<FoxMount>
{
	protected override object Load()
	{
		var title = recipe.Title ?? System.IO.Path.GetFileName( recipe.Id );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", recipe.Group ?? Host.Title ).WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "ragdoll" );

			if ( Model.Load( $"{modelPath}/ragdoll.vmdl" ) is { IsError: false } model )
			{
				var renderer = go.AddComponent<SkinnedModelRenderer>();
				renderer.Model = model;
				renderer.UseAnimGraph = false;

				var physics = go.AddComponent<ModelPhysics>();
				physics.Model = model;
				physics.Renderer = renderer;
			}
			else Log.Warning( $"{Host.LogName}: character {recipe.Id}: its ragdoll model didn't load; the NPC entry spawns nothing" );
		}

		return builder.Create();
	}
}
