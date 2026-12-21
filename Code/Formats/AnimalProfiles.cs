using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>What an animal is about as an NPC (<see cref="AnimalProfile"/>).</summary>
	public enum AnimalKind
	{
		/// <summary>Goats, sheep, zebras, donkeys, horses: wander about their spot, graze, and run from gunfire, people and soldiers.</summary>
		Grazer,
		/// <summary>Wolves, jackals, wild dogs, bears: roam, notice the player, threaten, then go for them with their attacks.</summary>
		Predator,
		/// <summary>Rats and other small critters: scurry about, and bolt from anything that comes close.</summary>
		Critter,
		/// <summary>Ravens, eagles, vultures, storks: perch, take off when disturbed, circle their zone, and come back down.</summary>
		Bird,
		/// <summary>D-Dog and the puppy: follow the player, sniff about, bark at enemy soldiers, and go for whoever hurts them.</summary>
		Companion,
	}

	/// <summary>One attack of a predator: its clip, how hard it hurts, how far it reaches and when in the clip the blow lands.</summary>
	public sealed class AnimalAttack
	{
		/// <summary>Its clip (<see cref="AnimalRoles"/>).</summary>
		public string Role;

		/// <summary>Sandbox damage to whoever it lands on (a player has 100).</summary>
		public float Damage;

		/// <summary>How far ahead it reaches when the blow lands (metres from the animal's origin, the lunge's travel already behind it).</summary>
		public float Reach;

		/// <summary>When the blow lands, as a share of the clip.</summary>
		public float At;

		/// <summary>Picked only when it comes in at a run (the bear's charge, ber0_q_run_ed_atk: 3 m on).</summary>
		public bool Charging;

		/// <summary>A wolf's lunge: on a hit it holds on and bites (<see cref="AnimalRoles.Maul"/>) for <see cref="AnimalProfile.MaulTime"/>.</summary>
		public bool Mauls;
	}

	/// <summary>
	/// How one of The Phantom Pain's animals acts as an NPC (<see cref="AnimalKind"/>), by its motion set. Distances in
	/// metres, speeds in metres a second, turns in degrees a second, life in the game's points (sandbox damage times
	/// mgsv_ai_damage_taken, as the soldiers' 2600).
	/// <para>
	/// The game's own: how far it roams from where it was put (the median <c>radius</c> of its type's TppAnimalLocatorParameter
	/// over every animal .fox2 in the mission packs: goats 25, Nubians 35, zebras 30, jackals 45, wolves 50, bears 40; birds 50)
	/// and how high the birds fly (the bird locators' <c>height</c>: median 10) (ANIMALS=1 ANIMALS_FOX2=1); the sound class
	/// its feet and rattle take (<c>anml_type_switch</c> in SoundTppAnimal.lua: dog, ber, bor, loc, ppy, hrs_sdl); its clips.
	/// Ours, as the game's are in its C++: life, how far it sees and hears, when it runs, the attacks' damage and reach,
	/// and the walking and running speeds used when a clip doesn't travel (the gaits' own pace is used otherwise).
	/// </para>
	/// </summary>
	public sealed class AnimalProfile
	{
		/// <summary>The motion set it is for (<see cref="MotionCatalog"/>).</summary>
		public string Set;

		public AnimalKind Kind;

		/// <summary>Its life, in the game's points.</summary>
		public float Life;

		/// <summary>How far from where it was put it roams (the game's locator radius), and how high a bird circles.</summary>
		public float RoamRadius, FlyHeight;

		/// <summary>Its pace walking and running when a clip carries none (the clip's own ground speed is used when it does).</summary>
		public float Walk, Run;

		/// <summary>How fast it turns, standing and on the move.</summary>
		public float TurnRate;

		/// <summary>How far it sees someone standing in the open (crouching halves it, running adds half).</summary>
		public float Sight;

		/// <summary>How close someone may come before it runs (or a predator goes for them; a bird takes off) without seeing them first.</summary>
		public float Alarm;

		/// <summary>How far a gunshot spooks it (the game hears one at 160 m: animals bolt closer in).</summary>
		public float Gunshot;

		/// <summary>How far it runs off when spooked, and for how long at most.</summary>
		public float FleeDistance, FleeTime;

		/// <summary>A predator's: threaten this long before going in (seconds), then attack from this close.</summary>
		public float ThreatTime, AttackRange;

		/// <summary>A wolf holding on: how long it mauls, and the bite's damage every half second.</summary>
		public float MaulTime, MaulDamage;

		public readonly List<AnimalAttack> Attacks = new List<AnimalAttack>();

		/// <summary>Its feet's and rattle's class (<c>anml_type_switch</c>), or null when it has none (rats, birds).</summary>
		public string SoundClass;

		/// <summary>
		/// The game's hit effect for it (TppAnimalParameter's vfxFiles: the birds' feathers fx_tpp_splbrdwng01_s1); null for
		/// the blood every other one bleeds.
		/// </summary>
		public string HitEffect;

		public override string ToString() =>
			$"{Set}: {Kind}, life {Life}, roams {RoamRadius} m{( Kind == AnimalKind.Bird ? $", flies {FlyHeight} m up" : "" )}, sees {Sight} m, alarm {Alarm} m, "
			+ $"gunshot {Gunshot} m{( Attacks.Count > 0 ? $", {Attacks.Count} attacks from {AttackRange} m" : "" )}{( SoundClass != null ? ", sounds as " + SoundClass : "" )}";
	}

	/// <summary>The animals as NPCs (<see cref="AnimalProfile"/>), by motion set.</summary>
	public static class AnimalProfiles
	{
		static readonly Dictionary<string, AnimalProfile> bySet = new Dictionary<string, AnimalProfile>( StringComparer.OrdinalIgnoreCase );

		public static IEnumerable<AnimalProfile> All => bySet.Values;

		/// <summary>The profile of a motion set, or null (not an animal that acts).</summary>
		public static AnimalProfile Find( string set ) => set != null && bySet.TryGetValue( set, out var profile ) ? profile : null;

		static AnimalProfile Add( string set, AnimalKind kind, float life, float roam, string sound, float sight, float alarm, float gunshot )
		{
			var profile = new AnimalProfile
			{
				Set = set, Kind = kind, Life = life, RoamRadius = roam, SoundClass = sound, Sight = sight, Alarm = alarm, Gunshot = gunshot,
				Walk = 1.2f, Run = 6f, TurnRate = 180f, FleeDistance = 30f, FleeTime = 12f, ThreatTime = 2f, AttackRange = 2f,
			};
			bySet[set] = profile;
			return profile;
		}

		static AnimalProfiles()
		{
			// Grazers: goats and sheep (Goat_layers: TppGoat 25 m, TppNubian 35 m), zebras and donkeys (TppZebra 30 m), horses
			Add( "tpp_goat", AnimalKind.Grazer, 900, 25, "bor", 18, 8, 80 ).Run = 5f;
			Add( "tpp_zebra", AnimalKind.Grazer, 1500, 30, "loc", 22, 10, 100 ).Run = 9f;
			var horse = Add( "tpp_horse", AnimalKind.Grazer, 1800, 30, "hrs_vol", 20, 8, 80 );
			horse.Run = 10f;
			horse.FleeDistance = 40f;

			// Predators: wolves, jackals and wild dogs (Wolf_layers: TppWolf 50 m, TppJackal 45 m) lunge and hold on; the
			// bear (TppBear 40 m) rears up to threaten, swipes, and charges in at a run
			var dog = Add( "tpp_dog", AnimalKind.Predator, 1200, 45, "dog", 30, 10, 60 );
			dog.Run = 8f;
			dog.AttackRange = 4f; // the lunge (jckl_s_atk_st_f) covers 4.3 m
			dog.ThreatTime = 1.5f;
			dog.MaulTime = 2f;
			dog.MaulDamage = 4f;
			dog.Attacks.Add( new AnimalAttack { Role = AnimalRoles.Attack, Damage = 12, Reach = 1.8f, At = 0.45f, Mauls = true } );
			var bear = Add( "tpp_bear", AnimalKind.Predator, 6000, 40, "ber", 25, 12, 50 );
			bear.Run = 7f;
			bear.TurnRate = 120f;
			bear.AttackRange = 2.6f;
			bear.ThreatTime = 2.5f;
			bear.Attacks.Add( new AnimalAttack { Role = AnimalRoles.Attack, Damage = 30, Reach = 3f, At = 0.4f } );
			bear.Attacks.Add( new AnimalAttack { Role = AnimalRoles.Attack2, Damage = 30, Reach = 3f, At = 0.4f } );
			bear.Attacks.Add( new AnimalAttack { Role = AnimalRoles.Attack3, Damage = 40, Reach = 2.6f, At = 0.45f, Charging = true } );

			// Critters: rats and the like scurry about a few metres (their locators carry no radius) and bolt at once
			foreach ( var set in new[] { "tpp_rat", "gz_rat" } )
			{
				var rat = Add( set, AnimalKind.Critter, 100, 5, null, 6, 4, 40 );
				rat.Walk = 0.4f;
				rat.Run = 2.5f;
				rat.TurnRate = 360f;
				rat.FleeDistance = 8f;
				rat.FleeTime = 5f;
			}

			// Birds (TppCritterBird, TppEagle, TppStork: 50 m zones, 10 m up): take off when someone comes close or at a shot
			foreach ( var (set, life, alarm) in new[] { ("tpp_raven", 100f, 7f), ("gz_raven", 100f, 7f), ("tpp_eagle", 300f, 12f), ("tpp_stork", 300f, 10f) } )
			{
				var bird = Add( set, AnimalKind.Bird, life, 50, null, 25, alarm, 90 );
				bird.FlyHeight = 10;
				bird.Walk = 0.5f;
				bird.Run = set.EndsWith( "raven" ) ? 9f : 11f;
				bird.TurnRate = 90f;
				bird.FleeTime = 25f;
				bird.HitEffect = "fx_tpp_splbrdwng01_s1";
			}

			// D-Dog and the puppy: follow the player; D-Dog goes for an enemy that hurts it (or the player)
			var ddog = Add( "tpp_ddog", AnimalKind.Companion, 2600, 6, "dog", 30, 0, 0 );
			ddog.Run = 9f;
			ddog.AttackRange = 4f;
			ddog.MaulTime = 2.5f;
			ddog.MaulDamage = 6f;
			ddog.Attacks.Add( new AnimalAttack { Role = AnimalRoles.Attack, Damage = 10, Reach = 1.8f, At = 0.45f, Mauls = true } );
			var puppy = Add( "tpp_puppy", AnimalKind.Companion, 600, 4, "ppy", 15, 0, 0 );
			puppy.Walk = 0.8f;
			puppy.Run = 3.5f;
		}
	}
}
