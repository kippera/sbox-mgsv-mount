using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// What Metal Gear Survive's wanderers and creatures see and hear by: Survive's own tables, kept apart from the MGSV
/// soldiers' (<see cref="SoldierSettings"/> holds The Phantom Pain's, and Survive changed its night and fog values).
/// Night, weather and the debug overlay follow the soldiers' console variables (mgsv_ai_night, mgsv_ai_weather,
/// mgsv_ai_debug).
/// </summary>
public static class WandererSettings
{
	static SoldierSenses soldierTable, bossTable;
	static bool read;

	/// <summary>Survive's Soldier2ParameterTables.lua (its "zombie" sight set and the hearing ranges), or <see cref="Fallback"/> when unread.</summary>
	public static SoldierSenses SoldierTable => soldierTable ??= Fallback();

	/// <summary>TPP's defaults plus the zombie set as both games ship it (7, 14, 31.5 m; no far cone).</summary>
	static SoldierSenses Fallback()
	{
		var senses = SoldierSenses.Defaults();
		var zombie = new SightSet();
		zombie.Cones[0] = new SightCone( 7, 48, 36 );
		zombie.Cones[1] = new SightCone( 14, 80, 60 );
		zombie.Cones[2] = new SightCone( 31.5f, 80, 60 );
		senses.Sight["zombie"] = zombie;
		return senses;
	}

	/// <summary>Survive's BossParameterTables.lua, or the soldier table when unread.</summary>
	public static SoldierSenses BossTable => bossTable ?? SoldierTable;

	/// <summary>Called when the Survive mount makes its first wanderer: reads both tables once.</summary>
	internal static void Read( FileIndex files, FoxContent content, Action<string> warn )
	{
		if ( read ) return;
		read = true;
		var problems = new List<string>();
		soldierTable = SoldierSenses.Read( files, problems, content ) ?? soldierTable;
		bossTable = SoldierSenses.Read( files, problems, content, SoldierSenses.BossScript, SoldierSenses.BossFunction );
		foreach ( var problem in problems ) warn?.Invoke( problem );
	}

	/// <summary>The table a profile sees by.</summary>
	public static SoldierSenses TableFor( WandererProfile profile ) => profile.Table == WandererTable.Boss ? BossTable : SoldierTable;

	/// <summary>
	/// The cones a profile sees by now. At night (mgsv_ai_night) its set changed band by band as Survive's soldier
	/// table's night set differs from its base set (the zombie set has no night version; Survive shortened its night
	/// discovery cone to 7 m): wanderers see 4.9 / 10.5 / 28 m and narrower instead of 7 / 14 / 31.5 m. The boss table's
	/// own night set is The Phantom Pain's soldier night set unchanged (10 / 15 / 35 m), longer than its day set, so it
	/// isn't used.
	/// </summary>
	public static SightSet SightFor( WandererProfile profile )
	{
		var set = TableFor( profile ).SightFor( profile.Sight );
		if ( !SoldierSettings.Night ) return set;
		if ( nightSets.TryGetValue( set, out var night ) ) return night;
		var table = SoldierTable;
		return nightSets[set] = set.ScaledLike( table.SightFor( "base" ), table.SightFor( "night" ) );
	}

	static readonly Dictionary<SightSet, SightSet> nightSets = new();
}
