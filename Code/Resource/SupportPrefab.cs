using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// A Phantom Pain support weapon as a spawnable sandbox weapon (stage 5), on the spawn menu's Weapons page beside the
/// guns: an <see cref="MgsvSupportWeapon"/> with the game's numbers (<see cref="SupportWeaponStats"/>: how many are
/// carried, the fuse, the blast and its damage) and the item's own effects, its 5a model in the hand and lying in the
/// world, and its count as an ammo type of its own.
/// </summary>
internal sealed class SupportPrefab( WeaponRecipe recipe, SupportWeaponStats stats, string modelPath, string ammoPath, bool modelEffects ) : ResourceLoader<FoxMount>
{
	/// <summary>Registers a prefab per usable support weapon under entities/weapons/; returns how many.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken, WeaponTables tables, IEnumerable<WeaponRecipe> recipes )
	{
		int count = 0;
		foreach ( var recipe in recipes )
		{
			if ( recipe.Customised || recipe.WeaponId is null ) continue;
			if ( SupportWeaponStats.For( tables, recipe.WeaponId, recipe.EquipType ) is not { } stats ) continue;
			string path = "entities/" + recipe.Id;
			if ( !taken.Add( path + ".prefab" ) ) continue;
			// Its own count: one ammo type per item
			string resource = $"ammo/mgsv_{recipe.WeaponId.Replace( "SWP_", "" ).ToLowerInvariant()}.ammo";
			string ammoPath = null;
			if ( taken.Add( resource ) )
			{
				context.Add( ResourceType.GameResource, resource, new AmmoLoader( recipe.Title ?? recipe.WeaponId ) );
				ammoPath = $"mount://{host.Ident}/{resource}";
			}
			// Drawn with another kind's model (the sleep grenade with the smoke grenade's): not that one's effects, its kind's own
			bool modelEffects = recipe.ModelOf is not { } owner || SupportWeaponStats.For( tables, owner.WeaponId, owner.EquipType )?.Kind == stats.Kind;
			var loader = new SupportPrefab( recipe, stats, $"mount://{host.Ident}/{recipe.ModelId}.vmdl", ammoPath, modelEffects );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, path, loader );
			count++;
		}
		return count;
	}

	protected override object Load()
	{
		string title = recipe.DisplayName ?? recipe.Title ?? recipe.Id;
		// The placed petrol bomb has no R&D row of its own and borrows the thrown one's name: ours, a trap that bursts when shot
		if ( stats.Kind == SupportKind.Fire && stats.Use == SupportUse.Placed ) title += " (PLACED)";
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", recipe.Group ?? "Weapons" ).WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host.LogName}: {recipe.Id}: its model didn't load; the item is invisible" );
			var info = WeaponLoader.InfoOf( model );

			var item = go.AddComponent<MgsvSupportWeapon>();
			item.ModelPath = modelPath;
			item.DisplayName = title;
			if ( WeaponIcons.ResourceOf( Host, recipe.Icon ) is { } icon ) go.AddComponent<MgsvWeaponIcon>().Path = icon;
			MgsvEquipInfo.Give( go, EquipCategory.Support, recipe.Source, stats.Grade, title, stats.Damage, 0, recipe.NameId, recipe.DescriptionId, PlayerHolds.Throw );
			item.Use = stats.Use;
			item.Kind = stats.Kind;
			item.Fuse = stats.Fuse;
			item.Lasting = stats.Lasting;
			item.HoldType = "pistol";
			item.PreferredSlot = 5;
			item.SlotOrder = (int)stats.Kind;
			item.DeployTime = 0.4f;
			item.PrimaryAutomatic = false;
			item.PrimaryDelay = stats.Use == SupportUse.Placed ? 0.8f : 1f;
			item.SecondaryDelay = 0.5f;

			// Carried: the game's count, one at a time
			// The empty magazine's supply is endless in the game: nothing to count
			item.UsesAmmo = !stats.Endless;
			item.UsesClips = false;
			item.StartingAmmo = Math.Max( stats.Carried, 1 );
			if ( ammoPath is not null && ( ResourceLibrary.Get<BaseAmmoResource>( ammoPath ) ?? GameResource.Load<BaseAmmoResource>( ammoPath ) ) is { } type )
				item.PrimaryAmmoType = type;

			// Its blast: the game's radius, its damage over the soldiers' scale (stamina for the stun kinds)
			item.BlastRadius = stats.BlastRadius * SoldierSettings.Metre;
			item.NonLethal = stats.NonLethal;
			item.BlastDamage = stats.NonLethal
				? MathF.Max( stats.Stamina, 1f ) / MathF.Max( SoldierSettings.MeleeStamina, 1f )
				: stats.Lethal / MathF.Max( SoldierSettings.DamageTaken, 1f );
			item.GameBlastDamage = stats.NonLethal ? MathF.Max( stats.Stamina, 1f ) : stats.Lethal;
			item.DamageScale = stats.NonLethal ? GameDamageScale.SoldierStamina : GameDamageScale.Soldier;
			item.GameFireDamage = stats.FireLethal;

			var active = modelEffects ? info?.Effects.FirstOrDefault( e => e.Name == "Active" )?.Effect : null;
			var lamp = info?.Effects.FirstOrDefault( e => e.Name == "ActiveLamp" );
			var broken = info?.Effects.FirstOrDefault( e => e.Name == "BreakGimmick" )?.Effect;
			item.BreakEffect = broken is not null ? System.IO.Path.GetFileNameWithoutExtension( broken ) : null;
			// A placed decoy: the table's second number is its durability (Durability Up by grade), not a time; it stands till shot down
			if ( stats.Kind == SupportKind.Decoy && stats.Use == SupportUse.Placed ) item.Durability = MathF.Max( stats.Fuse, 1f );
			item.ActiveEffect = active is not null ? System.IO.Path.GetFileNameWithoutExtension( active ) : null;
			// A placed decoy: put down folded (the equip table's pack), it inflates into the balloon on secondary, with the
			// balloon's puff (its Active effect) and pop (its BreakGimmick). The active decoy talks; the E-Stun one shocks
			if ( recipe.Inflated is { } balloon && stats.Kind == SupportKind.Decoy && stats.Use == SupportUse.Placed )
			{
				string balloonPath = $"mount://{Host.Ident}/{balloon.Id}.vmdl";
				var balloonInfo = WeaponLoader.InfoOf( Model.Load( balloonPath ) );
				item.InflatedModel = balloonPath;
				if ( balloonInfo?.Effects.FirstOrDefault( e => e.Name == "Active" )?.Effect is { } puff ) item.InflateEffect = System.IO.Path.GetFileNameWithoutExtension( puff );
				if ( balloonInfo?.Effects.FirstOrDefault( e => e.Name == "BreakGimmick" )?.Effect is { } pop ) item.BreakEffect = System.IO.Path.GetFileNameWithoutExtension( pop );
				string line = SupportWeaponStats.Split( recipe.WeaponId )?.Name;
				item.Talks = line == "ActiveDecoy";
				item.Shocks = line == "ShockDecoy";
				// The surge's reach (ours: the game's is in no file): 2 m, a metre more at each Effect Range Up grade (_G03, _G04)
				if ( item.Shocks ) item.SurgeRadius = ( 2f + Math.Max( 0, stats.Step - 2 ) ) * SoldierSettings.Metre;
			}
			if ( lamp?.Effect is not null )
			{
				item.LampEffect = System.IO.Path.GetFileNameWithoutExtension( lamp.Effect );
				if ( lamp.Point is not null && info.Points.TryGetValue( lamp.Point, out var point ) ) item.LampPoint = point.Position;
			}

			// Loose in the world: its model, falling on its own hull, picked up with use; hidden while held
			if ( model is { IsError: false } )
			{
				var dropped = new GameObject( go, true, "Dropped" );
				dropped.AddComponent<ModelRenderer>().Model = model;
				if ( model.Physics?.Parts?.Count > 0 ) go.AddComponent<ModelCollider>().Model = model;
				else
				{
					var box = go.AddComponent<BoxCollider>();
					box.Center = model.Bounds.Center;
					box.Scale = Vector3.Max( model.Bounds.Size, 2f );
				}
				go.AddComponent<Rigidbody>();
				item.Dropped = dropped;
			}
		}
		return builder.Create();
	}
}
