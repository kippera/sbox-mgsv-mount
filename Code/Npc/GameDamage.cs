namespace FoxEngine.Npc;

/// <summary>Which of the game's damage scales turns a weapon's game damage into the sandbox's.</summary>
public enum GameDamageScale
{
	/// <summary>Kept as given (no game damage set).</summary>
	None,
	/// <summary>MGSV life points over mgsv_ai_damage_taken.</summary>
	Soldier,
	/// <summary>MGSV stamina over mgsv_ai_melee_stamina (darts, rubber, stun blasts).</summary>
	SoldierStamina,
	/// <summary>MG Survive damage over survive_damage_taken.</summary>
	Survive,
}

/// <summary>
/// The game's damage turned into the sandbox's when a weapon fires, not when its prefab is built, so changing a damage
/// scale convar applies to weapons already held.
/// </summary>
public static class GameDamage
{
	public static float Sandbox( float game, GameDamageScale scale ) => scale switch
	{
		GameDamageScale.Soldier => game / MathF.Max( SoldierSettings.DamageTaken, 1f ),
		GameDamageScale.SoldierStamina => game / MathF.Max( SoldierSettings.MeleeStamina, 1f ),
		GameDamageScale.Survive => game / MathF.Max( WandererSettings.DamageTaken, 0.01f ),
		_ => game,
	};
}
