using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's enemy UAV on the spawn menu's NPCs page (stage 3e): an <see cref="MgsvUav"/> on the engine's NPC
/// parts, flown by a <see cref="FlyingLayer"/>, showing its model (<see cref="UavLoader"/>) with one weapon. Its hull
/// is on a child tagged "playercontroller" as the soldiers' is, so the sandbox's guns trace past it onto the model's
/// metal hitboxes.
/// </summary>
internal sealed class UavPrefab( string modelPath ) : ResourceLoader<FoxMount>
{
	/// <summary>The NPC entry's resource path (no extension).</summary>
	public const string ResourcePath = "npcs/machines/uav";

	const string Title = "UAV";

	/// <summary>
	/// Registers the UAV's model and its NPC entry with <paramref name="context"/> (the Phantom Pain only); returns the
	/// prefab and model paths for the mount's icon cache, or null when the paths were taken.
	/// </summary>
	internal static (string Prefab, string Model)? Register( MountContext context, string ident, HashSet<string> taken )
	{
		if ( !taken.Add( UavLoader.ResourcePath + ".vmdl" ) || !taken.Add( ResourcePath + ".prefab" ) ) return null;
		context.Add( ResourceType.Model, UavLoader.ResourcePath, new UavLoader() );
		string model = $"mount://{ident}/{UavLoader.ResourcePath}.vmdl";
		var loader = new UavPrefab( model );
		loader.Tags.Add( "npc" );
		context.Add( ResourceType.PrefabFile, ResourcePath, loader );
		return ($"mount://{ident}/{ResourcePath}.prefab", model);
	}

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Title )
			.WithMetadata( "Group", "Machines" ).WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host.LogName}: the UAV model didn't load; its NPC entry spawns nothing" );
			else Uav( go, model );
		}
		return builder.Create();
	}

	static void Uav( GameObject go, Model model )
	{
		// Round the body in its idle, a little inside it: the box the duct ring and legs make
		var bounds = CharacterStances.Of( model );
		var hullObject = new GameObject( go, true, "Hull" );
		hullObject.Tags.Add( "playercontroller" );
		var hull = hullObject.AddComponent<BoxCollider>();
		hull.Center = bounds.Center;
		hull.Scale = new Vector3( Math.Max( bounds.Size.x * 0.85f, 16f ), Math.Max( bounds.Size.y * 0.85f, 16f ), Math.Max( bounds.Size.z * 0.9f, 16f ) );
		hull.Surface = Surface.FindByName( "metal" );

		var body = go.AddComponent<Rigidbody>();
		body.Gravity = false;
		body.Locking = new() { Pitch = true, Roll = true };
		body.EnableImpactDamage = false;

		var flying = go.AddComponent<FlyingLayer>();
		flying.HoverHeight = UavSettings.Height * SoldierSettings.Metre;
		flying.Bounds = FlyingLayer.FlyingBounds.AirOnly;
		flying.Acceleration = 300f;
		flying.WalkSpeed = UavSettings.Speed * SoldierSettings.Metre;
		flying.RunSpeed = UavSettings.Speed * 2f * SoldierSettings.Metre;
		go.AddComponent<AnimationLayer>();

		// As the soldiers': the engine's senses only bring in disturbances; the UAV looks through its own camera
		var hearing = go.AddComponent<SensesLayer>();
		hearing.SightRange = 1f;
		hearing.FieldOfView = 1f;
		hearing.HearingRange = 60f * SoldierSettings.Metre;
		hearing.QuietSpeed = 100000f;
		hearing.Targets = SensesLayer.SenseTargets.Players;

		// On the root, so the inspector shows the weapon and colour dropdowns
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = UavModel.Idle;
		renderer.Sequence.Looping = true;

		var hitboxes = go.AddComponent<ModelHitboxes>();
		hitboxes.Renderer = renderer;
		hitboxes.Target = go;

		var uav = go.AddComponent<MgsvUav>();
		uav.DisplayName = Title;
		uav.Faction = Factions.Enemy;
		uav.Renderer = renderer;
		uav.EyeHeight = Math.Max( bounds.Maxs.z * 0.5f, 8f );
		uav.Health = uav.MaxHealth = UavSettings.Health;
	}
}
