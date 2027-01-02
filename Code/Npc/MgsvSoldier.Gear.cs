using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;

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
		// A mask, goggles or a helmet, never two of them (TppEnemy's rule), as often as is set or as they have learnt to
		bool taught = Faction != Factions.Ally;
		float Chance( float set, float learnt ) => MathF.Max( set, taught ? learnt : 0f );
		bool mask = Game.Random.Float() < Chance( SoldierSettings.GearGasMask, SoldierRevenge.Masks );
		bool goggles = !mask && Game.Random.Float() < Chance( SoldierSettings.GearGoggles, SoldierSettings.Night ? SoldierRevenge.Goggles : 0f );
		bool helmet = !mask && !goggles && Game.Random.Float() < Chance( SoldierSettings.GearHelmet, SoldierRevenge.Helmets );
		var odds = new SoldierGear.Odds
		{
			Helmet = helmet ? 1f : 0f,
			Cap = SoldierSettings.GearCap,
			Goggles = goggles ? 1f : 0f,
			GasMask = mask ? 1f : 0f,
			Armour = MathF.Max( SoldierSettings.GearArmour, taught ? SoldierRevenge.Armour : 0f ),
		};
		foreach ( var pick in SoldierGear.Roll( wardrobe, odds, () => Game.Random.Float() ) )
			Renderer.SetBodyGroup( pick.Key, pick.Value );
		nextHitboxCheck = 0;
	}
}
