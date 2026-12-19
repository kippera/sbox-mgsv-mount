using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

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
/// <item>Except a huge one (taller than <see cref="HugeHeight"/>: the whale, Survive's kaiju, bosses and Metal Gears),
/// which would fold up under its own weight as soon as it spawned: it stands still in its bind pose, on a box that
/// doesn't move, until the first hit turns it into its ragdoll.</item>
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
			bool soldier = MotionCatalog.SetFor( recipe, Host.GroundZeroes )?.Name.EndsWith( "_soldier", StringComparison.Ordinal ) == true;
			if ( soldier && standing is { IsError: false } && HasAnimation( standing, Idle ) ) Soldier( go, title, standing, ragdoll );
			else if ( standing is { IsError: false } && HasAnimation( standing, Idle ) ) Standing( go, standing, ragdoll );
			else if ( standing is { IsError: false } && ragdoll is { IsError: false } && standing.Bounds.Size.z > HugeHeight ) Statue( go, standing, ragdoll );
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

	/// <summary>Inches (8 m): a character without animations taller than this spawns standing still rather than as a ragdoll.</summary>
	const float HugeHeight = 315f;

	/// <summary>A huge character in its bind pose on a box that stays put; turns into the ragdoll when hurt.</summary>
	static void Statue( GameObject go, Model model, Model ragdoll )
	{
		var bounds = model.Bounds;
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;

		var box = go.AddComponent<BoxCollider>();
		box.Center = bounds.Center;
		box.Scale = new Vector3( Math.Max( bounds.Size.x * 0.8f, 4f ), Math.Max( bounds.Size.y * 0.8f, 4f ), Math.Max( bounds.Size.z, 4f ) );
		box.Surface = Surface.FindByName( "flesh" );

		var body = go.AddComponent<Rigidbody>();
		body.EnableImpactDamage = false;
		body.MotionEnabled = false;

		var swap = go.AddComponent<CharacterRagdollSwitch>();
		swap.Renderer = renderer;
		swap.RagdollModel = ragdoll;
	}

	static bool sensesOffered;

	/// <summary>
	/// An armed soldier (the soldier motion set): an <see cref="MgsvSoldier"/> on the engine's NPC parts, a hull that
	/// walks the navigation mesh, the model on a child that turns with him, and the ragdoll he drops as when hit.
	/// </summary>
	void Soldier( GameObject go, string title, Model model, Model ragdoll )
	{
		if ( !sensesOffered )
		{
			sensesOffered = true;
			var problems = new List<string>();
			var senses = SoldierSenses.Read( Host.Files, problems, Host.Content );
			foreach ( var problem in problems ) Log.Warning( $"{Host.LogName}: {problem}" );
			SoldierSettings.Offer( senses );
		}

		var bounds = model.Bounds;
		// The bounds cover every baked frame, so the height is capped to a person's and the width kept narrow
		float height = Math.Clamp( bounds.Maxs.z, 40f, 80f );
		var hull = go.AddComponent<BoxCollider>();
		hull.Center = Vector3.Up * ( height * 0.5f );
		hull.Scale = new Vector3( 22f, 22f, height );
		hull.Surface = Surface.FindByName( "flesh" );

		var body = go.AddComponent<Rigidbody>();
		body.Locking = new() { Pitch = true, Roll = true };
		body.EnableImpactDamage = false;
		body.MotionEnabled = false;

		var agent = go.AddComponent<NavMeshAgent>();
		agent.Height = height;
		agent.Radius = 12f;
		agent.MaxSpeed = 200f;
		agent.UpdateRotation = false;

		var navigation = go.AddComponent<NavigationLayer>();
		navigation.WalkSpeed = 55f;
		navigation.RunSpeed = 180f;
		go.AddComponent<AnimationLayer>();

		// The engine's senses only bring in disturbances (gunshots) here: the soldier does his own looking and listening
		var hearing = go.AddComponent<SensesLayer>();
		hearing.SightRange = 1f;
		hearing.FieldOfView = 1f;
		hearing.HearingRange = 160f * SoldierSettings.Metre;
		hearing.QuietSpeed = 100000f;

		var visual = new GameObject( go, true, "Body" );
		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = Idle;
		renderer.Sequence.Looping = true;
		renderer.Sequence.Blending = true;

		var soldier = go.AddComponent<MgsvSoldier>();
		soldier.DisplayName = title;
		soldier.Faction = Factions.Enemy;
		soldier.Renderer = renderer;
		soldier.EyeHeight = MathF.Max( height - 6f, 40f );
		soldier.Health = soldier.MaxHealth = 2600;

		if ( ragdoll is { IsError: false } )
		{
			var swap = go.AddComponent<CharacterRagdollSwitch>();
			swap.Renderer = renderer;
			swap.RagdollModel = ragdoll;
			swap.ManualOnly = true;
			soldier.Ragdoll = swap;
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
