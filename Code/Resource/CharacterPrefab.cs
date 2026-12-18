using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A person or animal as an entry on the spawn menu's NPCs page (under the game): a prefab tagged "npc".
/// <list type="bullet">
/// <item>A character whose model carries an "idle" animation (see <see cref="CharacterLoader"/>) spawns standing and
/// playing it in a loop, with no animation graph (as the Fallout 3 mount plays its creatures). A box around it, on a
/// rigid body that stays upright, lets it be pushed, shot and stood on. The first hit turns it into its ragdoll
/// (<see cref="CharacterRagdollSwitch"/>), which falls from the pose it was in. There is no behaviour yet: it doesn't walk,
/// turn or react.</item>
/// <item>A character without one (no motion set: rats, birds, the whale; or its clips didn't decode) spawns its
/// "ragdoll.vmdl" with <see cref="ModelPhysics"/>, standing in its bind pose, and falls, as before.</item>
/// </list>
/// The standing model (the prefab's PreviewModel) sizes the spawn preview and stands the character on the floor.
/// </summary>
/// <param name="recipe">The character.</param>
/// <param name="modelPath">Its registered model, "mount://&lt;ident&gt;/&lt;id&gt;.vmdl".</param>
internal sealed class CharacterPrefab( CharacterRecipe recipe, string modelPath ) : ResourceLoader<FoxMount>
{
	/// <summary>The animation a standing character loops (<see cref="MotionRoles.Idle"/>).</summary>
	const string Idle = MotionRoles.Idle;

	protected override object Load()
	{
		var title = recipe.Title ?? System.IO.Path.GetFileName( recipe.Id );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", recipe.Group ?? Host.Title ).WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var standing = Model.Load( modelPath );
			var ragdoll = Model.Load( $"{modelPath}/ragdoll.vmdl" );
			if ( standing is { IsError: false } && HasAnimation( standing, Idle ) ) Standing( go, standing, ragdoll );
			else if ( ragdoll is { IsError: false } ) Ragdoll( go, ragdoll );
			else Log.Warning( $"{Host.LogName}: character {recipe.Id}: its ragdoll model didn't load; the NPC entry spawns nothing" );
		}

		return builder.Create();
	}

	/// <summary>Standing and playing its idle; a box on an upright rigid body; turns into the ragdoll when hurt.</summary>
	static void Standing( GameObject go, Model model, Model ragdoll )
	{
		var bounds = model.Bounds;
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = Idle;
		renderer.Sequence.Looping = true;

		// The box stands on the floor at the feet, a little inside the outline so it doesn't catch on doorways. The model's
		// bounds cover every baked frame (a run reaches far ahead), so only a share of their width is used
		float height = Math.Clamp( bounds.Maxs.z, 4f, 200f );
		var box = go.AddComponent<BoxCollider>();
		box.Center = new Vector3( bounds.Center.x, bounds.Center.y, height * 0.5f );
		box.Scale = new Vector3( Math.Max( bounds.Size.x * 0.6f, 4f ), Math.Max( bounds.Size.y * 0.6f, 4f ), height );
		box.Surface = Surface.FindByName( "flesh" );

		var body = go.AddComponent<Rigidbody>();
		body.Locking = new() { Pitch = true, Roll = true };
		body.EnableImpactDamage = false;

		if ( ragdoll is { IsError: false } )
		{
			var swap = go.AddComponent<CharacterRagdollSwitch>();
			swap.Renderer = renderer;
			swap.RagdollModel = ragdoll;
		}
	}

	/// <summary>The jointed model, simulated from its bind pose (characters with no idle).</summary>
	static void Ragdoll( GameObject go, Model model )
	{
		go.Tags.Add( "ragdoll" );
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;

		var physics = go.AddComponent<ModelPhysics>();
		physics.Model = model;
		physics.Renderer = renderer;
	}

	static bool HasAnimation( Model model, string name )
	{
		for ( int i = 0; i < model.AnimationCount; i++ )
			if ( string.Equals( model.GetAnimationName( i ), name, StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}
}
