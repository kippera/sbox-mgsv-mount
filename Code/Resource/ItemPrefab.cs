using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// One of the game's items (<see cref="WeaponCatalog.AddItems"/>: the cardboard boxes, the NVG, the stealth camos, the
/// Phantom Cigar, the drugs) as an inventory item on the spawn menu's Weapons page, group "Items": an
/// <see cref="MgsvItem"/> with its icon and <see cref="MgsvEquipInfo"/> (the item arm, its grade, name and description),
/// lying in the world as its model where it has one. A first set: carried and shown, not used yet.
/// </summary>
internal sealed class ItemPrefab( ItemRecipe item, string modelPath ) : ResourceLoader<FoxMount>
{
	/// <summary>Registers a prefab per item under entities/weapons/items/; returns how many.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken, IEnumerable<ItemRecipe> items )
	{
		int count = 0;
		foreach ( var item in items )
		{
			string path = "entities/" + item.Recipe.Id;
			if ( !taken.Add( path + ".prefab" ) ) continue;
			var loader = new ItemPrefab( item, item.Recipe.Parts.Count > 0 ? $"mount://{host.Ident}/{item.Recipe.Id}.vmdl" : null );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, path, loader );
			count++;
		}
		return count;
	}

	protected override object Load()
	{
		var recipe = item.Recipe;
		string title = recipe.DisplayName ?? recipe.Title ?? recipe.Id;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "Group", recipe.Group ?? "Items" );
		if ( modelPath is not null ) builder = builder.WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var model = modelPath is null ? null : Model.Load( modelPath );
			if ( modelPath is not null && ( model is null || model.IsError ) ) Log.Warning( $"{Host.LogName}: {recipe.Id}: its model didn't load; the item is invisible" );

			var carried = go.AddComponent<MgsvItem>();
			carried.Kind = (MgsvItem.Kinds)(int)item.Kind;
			carried.ModelPath = model is { IsError: false } ? modelPath : null;
			carried.DisplayName = title;
			carried.Count = item.Count;
			carried.Grades = item.Grades.ToList();
			if ( WeaponIcons.ResourceOf( Host, recipe.Icon ) is { } icon ) go.AddComponent<MgsvWeaponIcon>().Path = icon;
			MgsvEquipInfo.Give( go, EquipCategory.Item, recipe.Source, recipe.Grade, title, EquipDamage.None, 0, recipe.NameId, recipe.DescriptionId );
			carried.HoldType = item.Kind == ItemKind.Cigar ? "holditem" : "none";
			if ( item.Kind == ItemKind.Cigar ) carried.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
			// Nobody fights with one, so the NPC weapon lists leave it out
			carried.UsableByNpcs = false;
			// The support weapons' slot, the inventory's last (it has six), after them
			carried.PreferredSlot = 5;
			carried.SlotOrder = 100 + (int)item.Kind;
			carried.DeployTime = 0.3f;
			carried.UsesAmmo = false;
			carried.UsesClips = false;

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
				carried.Dropped = dropped;
			}
			// One without a model would lie invisible and out of reach
			else carried.CanBeDropped = false;
		}
		return builder.Create();
	}
}
