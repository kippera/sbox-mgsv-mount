using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's shields (the PB shield) as spawnable sandbox weapons (stage 5), beside the guns: an
/// <see cref="MgsvShield"/> with the model, stopping rounds, bashing with the game's ATK_ShieldSlash stamina.
/// </summary>
internal sealed class ShieldPrefab( WeaponRecipe recipe, float bashStamina, string modelPath ) : ResourceLoader<FoxMount>
{
	/// <summary>Registers a prefab per shield under entities/weapons/; returns how many.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken, WeaponTables tables, IEnumerable<WeaponRecipe> recipes )
	{
		int count = 0;
		float stamina = tables != null && tables.Damage.TryGetValue( "ATK_ShieldSlash", out var row ) && row.Length > 2 && row[2] is double d ? (float)d : 1600f;
		foreach ( var recipe in recipes )
		{
			if ( recipe.Customised || recipe.Group != "Shields" ) continue;
			string path = "entities/" + recipe.Id;
			if ( !taken.Add( path + ".prefab" ) ) continue;
			var loader = new ShieldPrefab( recipe, stamina, $"mount://{host.Ident}/{recipe.Id}.vmdl" );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, path, loader );
			count++;
		}
		return count;
	}

	protected override object Load()
	{
		string title = recipe.DisplayName ?? recipe.Title ?? recipe.Id;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", recipe.Group ?? "Weapons" ).WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host.LogName}: {recipe.Id}: its model didn't load; the shield is invisible" );

			var shield = go.AddComponent<MgsvShield>();
			shield.ModelPath = modelPath;
			shield.DisplayName = title;
			if ( WeaponIcons.ResourceOf( Host, recipe.Icon ) is { } icon ) go.AddComponent<MgsvWeaponIcon>().Path = icon;
			MgsvEquipInfo.Give( go, EquipCategory.PrimaryBack, recipe.Source, recipe.Grade, title, EquipDamage.None, 0, recipe.NameId, recipe.DescriptionId, PlayerHolds.Shield );
			shield.BashDamage = bashStamina / MathF.Max( SoldierSettings.MeleeStamina, 1f );
			shield.GameBashStamina = bashStamina;
			shield.HoldType = "pistol";
			shield.PreferredSlot = 0;
			shield.DeployTime = 0.5f;
			shield.PrimaryAutomatic = false;
			shield.PrimaryDelay = 0.8f;
			shield.UsesAmmo = false;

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
				shield.Dropped = dropped;
			}
		}
		return builder.Create();
	}
}
