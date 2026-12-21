using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// His gear: random when he spawns (host, <see cref="SoldierGear.Roll"/>), then his body groups as the host has them
/// on every machine (<see cref="Outfit"/>), so the inspector's changes and a knocked-off helmet show for everyone.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>His renderer's body groups on the host (0 until it has a model).</summary>
	[Sync( SyncFlags.FromHost )] public ulong Outfit { get; set; }

	bool gearRolled;

	void UpdateOutfit()
	{
		if ( !Renderer.IsValid() || Renderer.Model is null || Renderer.Model.IsError ) return;
		if ( IsProxy )
		{
			if ( Outfit != 0 && Renderer.BodyGroups != Outfit ) Renderer.BodyGroups = Outfit;
			return;
		}
		if ( !gearRolled )
		{
			gearRolled = true;
			RollGear();
		}
		if ( Renderer.BodyGroups != Outfit ) Outfit = Renderer.BodyGroups;
	}

	/// <summary>Random gear, unless his body groups were set already (a saved scene, a prefab) or it is turned off.</summary>
	void RollGear()
	{
		if ( !SoldierSettings.RandomGear || Renderer.BodyGroups != Renderer.Model.Parts.DefaultMask ) return;
		var gear = SoldierHitboxes.For( Renderer.Model.ResourcePath );
		if ( gear?.Wardrobe is not { Count: > 0 } wardrobe ) return;
		var odds = new SoldierGear.Odds
		{
			Helmet = SoldierSettings.GearHelmet,
			Cap = SoldierSettings.GearCap,
			Goggles = SoldierSettings.GearGoggles,
			GasMask = SoldierSettings.GearGasMask,
			Armour = SoldierSettings.GearArmour,
		};
		foreach ( var pick in SoldierGear.Roll( wardrobe, odds, () => Game.Random.Float() ) )
			Renderer.SetBodyGroup( pick.Key, pick.Value );
		nextHitboxCheck = 0;
	}
}
