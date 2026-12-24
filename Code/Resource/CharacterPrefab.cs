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
/// <item>Exceptions with a behaviour: an armed MGSV soldier (a "_soldier" set) becomes an <see cref="MgsvSoldier"/>, and
/// Survive's wanderers, the creatures that walk and the Siren camera (a set with a <see cref="WandererProfile"/>) a
/// <see cref="SurviveWanderer"/>.</item>
/// <item>The Phantom Pain's animals (a set with an <see cref="AnimalProfile"/>: grazers, predators, rats, birds, D-Dog)
/// become an <see cref="MgsvAnimal"/>.</item>
/// <item>A character without one (no motion set: the whale; or its clips didn't decode) spawns its
/// "ragdoll.vmdl" with <see cref="ModelPhysics"/>, standing in its bind pose, and falls, as before.</item>
/// <item>Except a huge one (taller than <see cref="HugeHeight"/>: the whale, Survive's kaiju, bosses and Metal Gears),
/// which would fold up under its own weight as a ragdoll and outgrow the standing box: it stands still, playing its idle
/// when it has one (else in its bind pose), until the first hit turns it into its ragdoll. It collides with boxes on its
/// bones that move with it (<see cref="CharacterBoneColliders"/>), so you can walk between its legs and shots hit only its
/// body.
/// Survive's Aerial and REX attack from where they stand (<see cref="SurviveBoss"/>); Gluttony and the Lord of Dust walk
/// (below). Survive's bosses don't drop at the first hit: Gluttony and Aerial have the game's life and drop when it runs
/// out, the Lord of Dust, REX and the Shagohod can't be hurt.</item>
/// <item>A creature that flies (<see cref="FlyerProfiles"/>: the Siren camera, Aerial) is baked as stored and gets a
/// <see cref="SurviveFlyer"/> that holds it in the air and flies it, with no navigation; its box sits about its body (Aerial,
/// huge, has the boxes on its bones instead).</item>
/// <item>One that moves by itself (<see cref="MachineProfiles"/>: Survive's Shagohod drives, Gluttony and the Lord of Dust
/// walk; all too big for the navigation mesh) is such a statue that moves: a <see cref="SurviveMover"/> takes it over open
/// ground, the Lord of Dust's other segments following its head (<see cref="SurviveChain"/>), and its
/// <see cref="SurviveBoss"/> attacks; where it can't move it stays a statue.</item>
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
		// A player outfit is titled in the game's own words (the R&D menu's suit name), its path kept from the mount's title
		var title = WeaponModels.OutfitTitle( Host, recipe ) ?? recipe.Title ?? System.IO.Path.GetFileName( recipe.Id );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", recipe.Group ?? Host.Title ).WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var standing = Model.Load( modelPath );
			var ragdoll = Model.Load( $"{modelPath}/ragdoll.vmdl" );
			var set = MotionCatalog.SetFor( recipe, Host.Game );
			bool soldier = set?.Name.EndsWith( "_soldier", StringComparison.Ordinal ) == true;
			var wanderer = WandererProfiles.Find( set?.Name );
			var animal = AnimalProfiles.Find( set?.Name );
			bool idle = standing is { IsError: false } && HasAnimation( standing, Idle );
			if ( soldier && idle ) Soldier( go, title, standing, ragdoll );
			// Huge ones first, animated or not: a standing box on a moving body is capped at a person's size. One that moves by
			// itself (Shagohod, Gluttony, Lord of Dust) is such a statue too, whatever its size
			else if ( standing is { IsError: false } && ragdoll is { IsError: false } && ( standing.Bounds.Size.z > HugeHeight || idle && MachineProfiles.Find( set?.Name ) is not null ) )
				Statue( go, standing, ragdoll, idle, recipe.Id, set?.Name, Host.Game == FoxGame.Survive ? SurviveVitals.Find( recipe ) : null );
			else if ( wanderer is not null && idle && ( wanderer.Kind == WandererKind.Sentinel || HasAnimation( standing, MotionRoles.Walk ) ) ) Wanderer( go, title, standing, ragdoll, wanderer );
			else if ( animal is not null && idle ) Animal( go, title, standing, ragdoll, animal );
			else if ( idle ) Standing( go, standing, ragdoll );
			else if ( ragdoll is { IsError: false } ) Ragdoll( go, ragdoll );
			else Log.Warning( $"{Host.LogName}: character {recipe.Id}: its ragdoll model didn't load; the NPC entry spawns nothing" );
			if ( Host.Game == FoxGame.Survive && idle && !soldier && animal is null ) Sounds( go, set?.Name );
		}

		return builder.Create();
	}

	/// <summary>
	/// A Survive character's own sounds from its clips (<see cref="CreatureSounds"/>), from every renderer it stands with
	/// (one, or a statue's segments).
	/// </summary>
	void Sounds( GameObject go, string set )
	{
		var parts = go.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ).ToList();
		if ( parts.Count == 0 ) return;
		var sounds = go.AddComponent<CreatureSounds>();
		sounds.Parts = parts;
		sounds.ProfileSet = set;
		sounds.ModelCode = SurviveSounds.ModelCode( recipe.Id );
	}

	/// <summary>Standing and playing its idle; a box on an upright rigid body; turns into the ragdoll when hurt.</summary>
	static void Standing( GameObject go, Model model, Model ragdoll )
	{
		var bounds = CharacterStances.Of( model );
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		// The model's default outfit: a renderer out of a prefab otherwise keeps "every choice on", and picking one
		// body-group choice then left all the others' choices showing
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = Idle;
		renderer.Sequence.Looping = true;

		// The box stands on the floor at the feet, round the body in its idle (CharacterStances), a little inside the
		// outline so it doesn't catch on doorways
		float height = Math.Clamp( bounds.Maxs.z, 4f, 200f );
		var box = go.AddComponent<BoxCollider>();
		box.Center = new Vector3( bounds.Center.x, bounds.Center.y, height * 0.5f );
		box.Scale = new Vector3( Math.Max( bounds.Size.x * 0.8f, 4f ), Math.Max( bounds.Size.y * 0.8f, 4f ), height );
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

	/// <summary>Inches (8 m): a character taller than this spawns standing still (<see cref="Statue"/>), animated or not, colliding with boxes on its bones.</summary>
	internal const float HugeHeight = 315f;

	/// <summary>
	/// A huge character on a box that stays put, playing its idle when it has one (else in its bind pose); turns into the
	/// ragdoll when hurt. One made of several copies of its model (<see cref="CharacterChains"/>, the Lord of Dust) stands
	/// them in a row behind the first, each on a child of its own with its own box, so a hit drops only that segment.
	/// One whose set has attacks (<see cref="BossProfiles"/>: Gluttony, Aerial, Lord of Dust, REX, Shagohod) gets a
	/// <see cref="SurviveBoss"/> on the root. One that moves (<see cref="MachineProfiles"/>) also gets a
	/// <see cref="SurviveMover"/> on the root, which moves it (a chain's head, and the rest with a <see cref="SurviveChain"/>);
	/// where it can't move, the mover parks it and the boss turns it as a statue. A boss with life (Gluttony, Aerial) takes
	/// the hits on its parts and dies when it runs out; one without (Lord of Dust, REX, Shagohod) can't be hurt: its parts'
	/// switches pass their hits to it rather than dropping (<see cref="SurviveBoss"/>'s Damage part).
	/// </summary>
	static void Statue( GameObject go, Model model, Model ragdoll, bool idle, string recipeId, string set, SurviveVitals vitals )
	{
		var chain = CharacterChains.Find( recipeId );
		var parts = new List<SkinnedModelRenderer>();
		if ( chain is not { Count: > 1 } chained ) parts.Add( StatuePart( go, model, ragdoll, idle ) );
		else
			for ( int i = 0; i < chained.Count; i++ )
			{
				var segment = new GameObject( go, true, $"Segment {i + 1}" );
				segment.LocalPosition = new Vector3( -i * chained.Spacing, 0f, 0f );
				parts.Add( StatuePart( segment, model, ragdoll, idle ) );
			}

		// A flyer (Aerial) is baked as stored, its body about the origin, which its flyer holds in the air (the prefab is
		// built with its scene off, so its components count as inactive: looked up with includeDisabled)
		var flyer = parts.Count == 1 ? FlyerProfiles.Find( set ) : null;
		if ( flyer is not null ) FlyerHull( parts[0].GetComponent<BoxCollider>( true ), CharacterStances.Of( model ), flyer );

		if ( BossProfiles.Find( set ) is null ) return;
		// A plain component, no collider or body: the parts' own switches still drop them one by one
		var boss = go.AddComponent<SurviveBoss>();
		boss.ProfileSet = set;
		boss.Parts = parts;
		// Its life (Gluttony, Aerial), or none: the Lord of Dust, REX and the Shagohod can't be hurt
		boss.VitalsId = vitals?.Id;
		if ( flyer is not null )
		{
			var flying = go.AddComponent<SurviveFlyer>();
			flying.ProfileSet = set;
			flying.Renderer = parts[0];
			return;
		}
		if ( !idle || MachineProfiles.Find( set ) is not { } machine ) return;
		boss.TurnRate = machine.PivotRate;
		var mover = go.AddComponent<SurviveMover>();
		mover.ProfileSet = machine.Set;
		mover.Renderer = parts[0];
		if ( parts.Count < 2 ) return;
		var follow = go.AddComponent<SurviveChain>();
		follow.Parts = parts;
		follow.Recipe = recipeId;
	}

	/// <summary>
	/// A flyer's box: about its body, from its profile's reach below and above the origin (the model's bounds also hold
	/// its bind pose, standing on the origin, so they reach far higher than the body ever does).
	/// </summary>
	static void FlyerHull( BoxCollider hull, BBox bounds, FlyerProfile flyer )
	{
		if ( !hull.IsValid() ) return;
		float metre = SoldierSettings.Metre, below = flyer.Below * metre, above = flyer.Above * metre;
		hull.Center = new Vector3( bounds.Center.x, bounds.Center.y, ( above - below ) * 0.5f );
		hull.Scale = new Vector3( Math.Max( bounds.Size.x * 0.8f, 8f ), Math.Max( bounds.Size.y * 0.8f, 8f ), Math.Max( ( above + below ) * 0.8f, 8f ) );
	}

	/// <summary>
	/// One standing model of a <see cref="Statue"/>: its renderer, its collision and its ragdoll switch. Its collision is the
	/// boxes on its bones (<see cref="CharacterBoneColliders"/>) when its model has them (every huge one measured), else one
	/// box round its idle on a body that doesn't move.
	/// </summary>
	static SkinnedModelRenderer StatuePart( GameObject go, Model model, Model ragdoll, bool idle )
	{
		// Round the body in its idle (CharacterStances): the model's bounds hold every clip's reach and sit off centre
		var bounds = CharacterStances.Of( model );
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		// The model's default outfit: a renderer out of a prefab otherwise keeps "every choice on", and picking one
		// body-group choice then left all the others' choices showing
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.UseAnimGraph = false;
		if ( idle )
		{
			renderer.Sequence.Name = Idle;
			renderer.Sequence.Looping = true;
		}

		if ( CharacterStances.ShapesOf( model ) is { Count: > 0 } )
		{
			// Boxes on its bones that move with it (CharacterBoneColliders), each with an animated body of its own: no rigid
			// body here, which would gather them into one. A hit on one reaches this segment's switch through its parents
			var colliders = go.AddComponent<CharacterBoneColliders>();
			colliders.Renderer = renderer;
		}
		else
		{
			var box = go.AddComponent<BoxCollider>();
			box.Center = bounds.Center;
			box.Scale = new Vector3( Math.Max( bounds.Size.x, 4f ), Math.Max( bounds.Size.y, 4f ), Math.Max( bounds.Size.z, 4f ) );
			box.Surface = Surface.FindByName( "flesh" );

			// A body per segment, so a hit lands on that segment's object and its own switch
			var body = go.AddComponent<Rigidbody>();
			body.EnableImpactDamage = false;
			body.MotionEnabled = false;
		}

		var swap = go.AddComponent<CharacterRagdollSwitch>();
		swap.Renderer = renderer;
		swap.RagdollModel = ragdoll;
		return renderer;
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

		var bounds = CharacterStances.Of( model );
		// A person's height (his idle's, capped) and a narrow box
		float height = Math.Clamp( bounds.Maxs.z, 40f, 80f );
		// The hull on a child tagged "playercontroller", as the sandbox's own NPCs have it: it blocks players and props,
		// but the sandbox's guns trace past it to the model's hitboxes (SoldierHitboxes), so a shot lands on a body part
		var hullObject = new GameObject( go, true, "Hull" );
		hullObject.Tags.Add( "playercontroller" );
		var hull = hullObject.AddComponent<BoxCollider>();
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

		// On the root, not a child: the sandbox inspector only reads the selected object's own components, so a child
		// renderer hid the body-group and skin dropdowns
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		// The model's default outfit: a renderer out of a prefab otherwise keeps "every choice on", and picking one
		// body-group choice then left all the others' choices showing
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = Idle;
		renderer.Sequence.Looping = true;
		renderer.Sequence.Blending = true;

		// Hit areas from the model (flesh, or metal under a helmet or armour), reported as hits on the soldier
		var hitboxes = go.AddComponent<ModelHitboxes>();
		hitboxes.Renderer = renderer;
		hitboxes.Target = go;

		var soldier = go.AddComponent<MgsvSoldier>();
		soldier.DisplayName = title;
		// Diamond Dogs (Mother Base staff) are on the player's side; everyone else in a soldier's kit is the enemy
		soldier.Faction = recipe.Group == "Mother Base staff" ? Factions.Ally : Factions.Enemy;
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

	/// <summary>
	/// One of Survive's wanderers or a creature that walks (<see cref="WandererProfiles"/>): a <see cref="SurviveWanderer"/>
	/// on the engine's NPC parts, as the soldier, with its profile's speeds. The Mimic starts buried, playing its lure.
	/// </summary>
	void Wanderer( GameObject go, string title, Model model, Model ragdoll, WandererProfile profile )
	{
		WandererSettings.Read( Host.Files, Host.Content, problem => Log.Warning( $"{Host.LogName}: {problem}" ) );

		var bounds = CharacterStances.Of( model );
		float metre = SoldierSettings.Metre;
		float walk = profile.Walk * metre, run = profile.PursuitSpeed * metre;
		float height, radius;
		// With hitboxes (SurviveHitboxes: its crystals and weak points) the hull goes on a child tagged "playercontroller", as
		// the soldier's: it blocks players and props, the sandbox's guns trace past it onto the hitboxes. Without (no weak
		// point: the Spider, the Mimic, the Siren camera), it is the hull that is shot, on the root as before
		bool hitboxes = SurviveHitboxes.For( model.ResourcePath ) is { Hitboxes: true };
		var hullObject = go;
		if ( hitboxes )
		{
			hullObject = new GameObject( go, true, "Hull" );
			hullObject.Tags.Add( "playercontroller" );
		}
		var hull = hullObject.AddComponent<BoxCollider>();
		if ( profile.Human )
		{
			// As the soldier: a person's height and a narrow box
			height = Math.Clamp( bounds.Maxs.z, 40f, 80f );
			radius = 12f;
			hull.Center = Vector3.Up * ( height * 0.5f );
			hull.Scale = new Vector3( 22f, 22f, height );
		}
		else
		{
			// A creature: most of its idle's box, as a standing character's
			height = Math.Clamp( bounds.Maxs.z, 8f, 200f );
			float across = MathF.Max( MathF.Min( bounds.Size.x, bounds.Size.y ) * 0.8f, 8f );
			radius = Math.Clamp( across * 0.5f, 8f, 40f );
			hull.Center = new Vector3( bounds.Center.x, bounds.Center.y, height * 0.5f );
			hull.Scale = new Vector3( Math.Max( bounds.Size.x * 0.8f, 8f ), Math.Max( bounds.Size.y * 0.8f, 8f ), height );
		}
		// A flyer (the Siren camera) is baked as stored, its body about the origin, which its flyer holds in the air
		var flyer = FlyerProfiles.Find( profile.Set );
		if ( flyer is not null ) FlyerHull( hull, bounds, flyer );
		hull.Surface = Surface.FindByName( "flesh" );

		var body = go.AddComponent<Rigidbody>();
		body.Locking = new() { Pitch = true, Roll = true };
		body.EnableImpactDamage = false;
		body.MotionEnabled = false;

		// No navigation for a flyer: it flies by its SurviveFlyer
		if ( flyer is null )
		{
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Height = Math.Clamp( height, 16f, 96f );
			agent.Radius = radius;
			// A lunge's travel (stage 3c) can be faster than its run
			agent.MaxSpeed = MathF.Max( MathF.Max( run, walk ), profile.FastestTravel * metre ) + 10f;
			agent.UpdateRotation = false;

			var navigation = go.AddComponent<NavigationLayer>();
			navigation.WalkSpeed = walk;
			navigation.RunSpeed = run;
		}
		go.AddComponent<AnimationLayer>();

		// As the soldier's, the engine's senses only bring in disturbances (gunshots): the wanderer looks and listens itself
		var hearing = go.AddComponent<SensesLayer>();
		hearing.SightRange = 1f;
		hearing.FieldOfView = 1f;
		hearing.HearingRange = 160f * metre;
		hearing.QuietSpeed = 100000f;
		// A crowd: with the default targets each one would scan every other NPC in that range, n squared for nothing
		hearing.Targets = SensesLayer.SenseTargets.Players;

		// On the root like the soldier's, so the sandbox inspector shows the body-group and skin dropdowns
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		// The model's default outfit: a renderer out of a prefab otherwise keeps "every choice on", and picking one
		// body-group choice then left all the others' choices showing
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.UseAnimGraph = false;
		// A burrower (the Mimic) spawns buried, its lure showing (SurviveWanderer's Burrow part shrinks its box to the lure)
		renderer.Sequence.Name = profile.Buried && HasAnimation( model, MotionRoles.Lure ) ? MotionRoles.Lure : Idle;
		renderer.Sequence.Looping = true;
		renderer.Sequence.Blending = true;

		if ( hitboxes )
		{
			var areas = go.AddComponent<ModelHitboxes>();
			areas.Renderer = renderer;
			areas.Target = go;
		}

		var wanderer = go.AddComponent<SurviveWanderer>();
		wanderer.DisplayName = title;
		wanderer.Faction = Factions.Monster;
		wanderer.Renderer = renderer;
		wanderer.ProfileSet = profile.Set;
		wanderer.WalkSpeed = walk;
		wanderer.RunSpeed = run;
		wanderer.TurnRate = profile.TurnRate;
		wanderer.WanderRadius = profile.WanderRadius * metre;
		wanderer.StopDistance = 1.5f * metre + ( profile.Human ? 0f : radius );
		wanderer.AttackDistance = profile.Approach * metre;
		wanderer.EyeHeight = profile.Human ? MathF.Max( height - 6f, 40f ) : MathF.Max( height * 0.85f, 8f );
		// The game's life (SurviveVitals) at level 1; the host sets it again at survive_npc_level as it spawns
		var vitals = Host.Game == FoxGame.Survive ? SurviveVitals.Find( recipe ) : null;
		wanderer.VitalsId = vitals?.Id;
		wanderer.Health = wanderer.MaxHealth = vitals is { Killable: true } ? vitals.LifeAt( 1 ) : 1000;
		if ( flyer is not null )
		{
			// It sees and fires from its body, about its origin
			wanderer.EyeHeight = 6f;
			var flying = go.AddComponent<SurviveFlyer>();
			flying.ProfileSet = profile.Set;
			flying.Renderer = renderer;
		}

		if ( ragdoll is { IsError: false } )
		{
			var swap = go.AddComponent<CharacterRagdollSwitch>();
			swap.Renderer = renderer;
			swap.RagdollModel = ragdoll;
			swap.ManualOnly = true;
			wanderer.Ragdoll = swap;
		}
	}

	/// <summary>
	/// One of The Phantom Pain's (or Ground Zeroes') animals (<see cref="AnimalProfiles"/>): an <see cref="MgsvAnimal"/> on
	/// the engine's NPC parts, a box most of its idle's size (a bird's flies with it), on the navigation mesh unless it is a
	/// bird (which flies by hand).
	/// </summary>
	static void Animal( GameObject go, string title, Model model, Model ragdoll, AnimalProfile profile )
	{
		var bounds = CharacterStances.Of( model );
		float metre = SoldierSettings.Metre;
		float height = Math.Clamp( bounds.Maxs.z, 4f, 160f );
		float across = MathF.Max( MathF.Min( bounds.Size.x, bounds.Size.y ) * 0.8f, 4f );
		float radius = Math.Clamp( across * 0.5f, 4f, 40f );
		var hull = go.AddComponent<BoxCollider>();
		hull.Center = new Vector3( bounds.Center.x, bounds.Center.y, height * 0.5f );
		hull.Scale = new Vector3( Math.Max( bounds.Size.x * 0.8f, 4f ), Math.Max( bounds.Size.y * 0.8f, 4f ), height );
		hull.Surface = Surface.FindByName( "flesh" );

		var body = go.AddComponent<Rigidbody>();
		body.Locking = new() { Pitch = true, Roll = true };
		body.EnableImpactDamage = false;
		body.MotionEnabled = false;

		bool bird = profile.Kind == AnimalKind.Bird;
		if ( !bird )
		{
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Height = Math.Clamp( height, 16f, 96f );
			agent.Radius = Math.Clamp( radius, 8f, 40f );
			// Its run is its gallop's own pace, up to 14.5 m/s (a horse); a companion catching up runs faster than its clip
			agent.MaxSpeed = MathF.Max( profile.Run, 15f ) * metre + 10f;
			agent.UpdateRotation = false;
			var navigation = go.AddComponent<NavigationLayer>();
			navigation.WalkSpeed = profile.Walk * metre;
			navigation.RunSpeed = profile.Run * metre;
		}
		go.AddComponent<AnimationLayer>();

		// The engine's senses only bring in disturbances (gunshots): the animal looks itself
		var hearing = go.AddComponent<SensesLayer>();
		hearing.SightRange = 1f;
		hearing.FieldOfView = 1f;
		hearing.HearingRange = 160f * metre;
		hearing.QuietSpeed = 100000f;
		hearing.Targets = SensesLayer.SenseTargets.Players;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = Idle;
		renderer.Sequence.Looping = true;
		renderer.Sequence.Blending = true;

		var animal = go.AddComponent<MgsvAnimal>();
		animal.DisplayName = title;
		animal.Faction = profile.Kind == AnimalKind.Companion ? Factions.Ally : Factions.Monster;
		animal.Renderer = renderer;
		animal.ProfileSet = profile.Set;
		animal.EyeHeight = MathF.Max( height * 0.85f, 3f );
		animal.Health = animal.MaxHealth = profile.Life;

		if ( ragdoll is { IsError: false } )
		{
			var swap = go.AddComponent<CharacterRagdollSwitch>();
			swap.Renderer = renderer;
			swap.RagdollModel = ragdoll;
			swap.ManualOnly = true;
			animal.Ragdoll = swap;
		}
	}

	/// <summary>The jointed model, simulated from its bind pose (characters with no idle).</summary>
	static void Ragdoll( GameObject go, Model model )
	{
		go.Tags.Add( "ragdoll" );
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		// The model's default outfit: a renderer out of a prefab otherwise keeps "every choice on", and picking one
		// body-group choice then left all the others' choices showing
		renderer.BodyGroups = model.Parts.DefaultMask;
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
