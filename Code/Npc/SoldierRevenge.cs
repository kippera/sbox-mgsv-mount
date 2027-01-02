using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Soldiers adapt to how they are fought, as the game's do between missions (TppRevenge; its points, levels and what each
/// level fields): heads shot bring helmets, gas and smoke bring masks, work by night brings goggles and lights on guns,
/// shots from far off bring snipers, vehicles bring rockets, open fights bring armour, shields and heavier guns, and
/// quiet work brings men who don't give up. Here there are no missions: what a player does to soldiers counts as it
/// happens (<see cref="SoldierSettings.AdaptRate"/> times over), every ten men down are a mission (which way most went
/// decides, and what wasn't done fades), and it shows in whoever spawns from then on. The host's, kept till s&amp;box closes.
/// </summary>
internal static class SoldierRevenge
{
	internal enum Kind { Stealth, Combat, NightStealth, NightCombat, LongRange, Vehicle, HeadShot, Smoke }

	const int PerLevel = 100, MenAMission = 10;

	static readonly int[] highest = { 5, 5, 3, 1, 2, 3, 7, 3 };
	static readonly string[] brings = { "harder to hold up", "armour, shields, shotguns and machine guns", "night-vision goggles", "lights on their guns", "snipers", "rocket launchers", "helmets", "gas masks" };
	static readonly float[] points = new float[8];
	static readonly bool[] done = new bool[8];
	static int quiet, loud;
	static RealTimeSince sinceSniped = 1000f, sinceSmoke = 1000f;

	internal static int Level( Kind kind ) => SoldierSettings.Adapt ? (int)( points[(int)kind] / PerLevel ) : 0;

	// What they field at each level (the game's counts are men of a post: taken as out of twelve) ---------------------------

	static float Of( Kind kind, params float[] share ) => share[Math.Min( Level( kind ), share.Length - 1 )];

	internal static float Helmets => Level( Kind.HeadShot ) * 0.1f;
	internal static float Goggles => Of( Kind.NightStealth, 0f, 0.25f, 0.5f, 0.75f );
	internal static float Masks => Of( Kind.Smoke, 0f, 0.25f, 0.5f, 0.75f );
	internal static float Lights => Of( Kind.NightCombat, 0f, 0.75f );
	internal static float Armour => Of( Kind.Combat, 0f, 0.25f, 0.5f, 0.75f, 1f );
	internal static float HeavyGuns => Of( Kind.Combat, 0f, 2f, 2f, 2f, 4f, 4f ) / 12f;
	internal static float Shields => Of( Kind.Combat, 0f, 0f, 1f, 1f, 2f, 4f ) / 12f;
	internal static float Rockets => Of( Kind.Vehicle, 0f, 2f, 2f, 4f ) / 12f;
	internal static float Snipers => Of( Kind.LongRange, 0f, 2f, 2f ) / 12f;
	/// <summary>How many times they call for more in one fight.</summary>
	internal static int Reinforcements => (int)Of( Kind.Combat, 1f, 1f, 1f, 1f, 2f, 3f );
	/// <summary>Times as likely to turn on who holds him up (the game's hold-up low, usual and high).</summary>
	internal static float Resists => Of( Kind.Stealth, 1f, 1f, 1.5f, 1.5f, 2.2f, 2.2f );

	// What is done to them --------------------------------------------------------------------------------------------------

	static void Add( Kind kind, float gained )
	{
		if ( !SoldierSettings.Adapt ) return;
		int i = (int)kind, before = Level( kind );
		if ( gained > 0f ) done[i] = true;
		points[i] = Math.Clamp( points[i] + ( gained > 0f ? gained * MathF.Max( SoldierSettings.AdaptRate, 0f ) : gained ), 0f, highest[i] * PerLevel + PerLevel - 1 );
		int now = Level( kind );
		if ( now != before ) Log.Info( $"MGSV soldiers {( now > before ? "adapt" : "let up" )}: {brings[i]}, level {now} of {highest[i]}" );
	}

	/// <summary>A player put one of them down for good or for a while.</summary>
	internal static void Down( bool head, bool fought, bool vehicle )
	{
		if ( head ) Add( Kind.HeadShot, 5f );
		if ( vehicle ) Add( Kind.Vehicle, 10f );
		if ( SoldierSettings.Night ) Add( Kind.NightCombat, 10f );
		if ( fought ) loud++;
		else quiet++;
		if ( quiet + loud >= MenAMission ) Review();
	}

	/// <summary>One of them saw a player by night.</summary>
	internal static void SeenByNight() => Add( Kind.NightStealth, 15f );

	/// <summary>A shot from far off.</summary>
	internal static void Sniped()
	{
		if ( sinceSniped < 15f ) return;
		sinceSniped = 0;
		Add( Kind.LongRange, 30f );
	}

	/// <summary>Smoke or gas among them.</summary>
	internal static void Smoked()
	{
		if ( sinceSmoke < 10f ) return;
		sinceSmoke = 0;
		Add( Kind.Smoke, 15f );
	}

	// The game's points at a mission's end, by the level held: the way most of it went, and the other
	static readonly float[] won = { 25, 25, 25, 25, 50, 50 }, lost = { 0, 0, -5, -10, -50, -50 }, drawn = { 20, 20, 20, 0, -25, -10 };

	static void Review()
	{
		int s = Level( Kind.Stealth ), c = Level( Kind.Combat );
		Add( Kind.Stealth, ( quiet == loud ? drawn : quiet > loud ? won : lost )[s] );
		Add( Kind.Combat, ( quiet == loud ? drawn : loud > quiet ? won : lost )[c] );
		quiet = loud = 0;
		foreach ( var kind in new[] { Kind.NightStealth, Kind.NightCombat, Kind.Smoke, Kind.LongRange, Kind.Vehicle } )
		{
			if ( !done[(int)kind] ) Add( kind, Level( kind ) == 0 ? -10f : -50f );
			done[(int)kind] = false;
		}
	}

	[ConCmd( "mgsv_ai_adapt_status", Help = "How far MGSV soldiers have adapted to how you fight them (host)" )]
	static void Status()
	{
		for ( int i = 0; i < points.Length; i++ ) Log.Info( $"{(Kind)i}: level {Level( (Kind)i )} of {highest[i]} ({points[i]:0} points): {brings[i]}" );
	}

	[ConCmd( "mgsv_ai_adapt_reset", Help = "MGSV soldiers forget how you fight them (host)" )]
	static void Reset()
	{
		for ( int i = 0; i < points.Length; i++ ) { points[i] = 0f; done[i] = false; }
		quiet = loud = 0;
		Log.Info( "MGSV soldiers have forgotten how you fight." );
	}
}
