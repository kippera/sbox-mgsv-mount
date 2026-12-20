using FoxEngine.Formats;

namespace FoxEngine.Resource;

/// <summary>
/// Where an MGSV soldier can be hit (stage 3d): model hitboxes on his ragdoll's capsules (<see cref="CharacterRagdoll"/>),
/// each tagged with the body part it is ("head", "body", "arm", "leg") and made of flesh, or of metal where his gear
/// covers him, so the sandbox's guns throw sparks off a helmet or armour plate and their damage knows what it hit.
/// <list type="bullet">
/// <item>A helmet (equipment kind 201) is a metal sphere over the crown, tagged "head" and "helmet": the face below it
/// stays flesh.</item>
/// <item>Body armour (kind 211) makes the chest and stomach metal, tagged "armour".</item>
/// <item>The armoured soldiers (sva0, pfa0: full plate and a closed helmet) are metal all over, tagged "armour".</item>
/// </list>
/// Helmet and body armour are body groups the player can switch, so the model holds a set per combination (the default
/// set is the outfit as built) and <see cref="Npc.MgsvSoldier"/> picks the set its body groups show
/// (<see cref="SetFor"/>). Every machine builds the model, so every machine knows the sets.
/// </summary>
internal static class SoldierHitboxes
{
	public const int HelmetKind = 201, ArmourKind = 211;
	public const string Flesh = "flesh", Metal = "metal";

	/// <summary>What a soldier's model can wear: the body group switching the helmet and which of its choices show it, the same for body armour, and whether he is in armour plate.</summary>
	public sealed record Gear( string HelmetGroup, bool[] HelmetOn, string ArmourGroup, bool[] ArmourOn, bool Plate );

	static readonly Dictionary<string, Gear> byModel = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The gear of a soldier model this machine built, or null.</summary>
	public static Gear For( string modelPath )
	{
		if ( modelPath is null ) return null;
		lock ( byModel ) return byModel.GetValueOrDefault( modelPath );
	}

	/// <summary>The hitbox set's name for a combination of helmet and body armour.</summary>
	public static string SetName( bool helmet, bool armour ) => ( helmet ? "helmet" : "bare" ) + ( armour ? "_armour" : "_plain" );

	/// <summary>The hitbox set his renderer's body groups call for (empty: the default, as built).</summary>
	public static string SetFor( SkinnedModelRenderer renderer )
	{
		var gear = For( renderer?.Model?.ResourcePath );
		if ( gear is null || gear.Plate ) return "";
		bool helmet = Worn( renderer, gear.HelmetGroup, gear.HelmetOn );
		bool armour = Worn( renderer, gear.ArmourGroup, gear.ArmourOn );
		return SetName( helmet, armour );
	}

	static bool Worn( SkinnedModelRenderer renderer, string group, bool[] on )
	{
		if ( group is null || on is null ) return false;
		int choice = renderer.GetBodyGroup( group );
		return choice >= 0 && choice < on.Length && on[choice];
	}

	/// <summary>True for the armoured soldiers' bodies (full plate): sva0 (Soviet) and pfa0 (PF).</summary>
	public static bool IsPlate( CharacterRecipe recipe )
	{
		string stem = recipe?.Id is { } id ? id.Substring( id.LastIndexOf( '/' ) + 1 ) : "";
		return stem.StartsWith( "sva0", StringComparison.OrdinalIgnoreCase ) || stem.StartsWith( "pfa0", StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>Adds the soldier's hitbox sets to his model and remembers his gear under <paramref name="path"/>.</summary>
	public static void Add( ModelBuilder builder, CharacterGeometry geometry, CharacterRagdoll layout, CharacterRecipe recipe, string path, Func<System.Numerics.Vector3, Vector3> toEngine )
	{
		if ( layout is null || !layout.Named || layout.Bodies.Count < 2 ) return;
		bool plate = IsPlate( recipe );
		var (helmetGroup, helmetOn) = WornBy( geometry, HelmetKind );
		var (armourGroup, armourOn) = WornBy( geometry, ArmourKind );
		bool builtHelmet = plate || helmetOn is { Length: > 0 } && helmetOn[0];
		bool builtArmour = plate || armourOn is { Length: > 0 } && armourOn[0];

		// The default set first (as built), then every combination the body groups can make
		AddSet( builder.AddHitboxSet( "default" ), geometry, layout, builtHelmet, builtArmour, plate, toEngine );
		if ( !plate )
			foreach ( bool helmet in helmetGroup is null ? new[] { builtHelmet } : new[] { false, true } )
				foreach ( bool armour in armourGroup is null ? new[] { builtArmour } : new[] { false, true } )
					AddSet( builder.AddHitboxSet( SetName( helmet, armour ) ), geometry, layout, helmet, armour, false, toEngine );

		lock ( byModel ) byModel[path] = new Gear( helmetGroup, helmetOn, armourGroup, armourOn, plate );
	}

	/// <summary>The body group switching <paramref name="kind"/> and, per choice, whether it shows that gear.</summary>
	static (string Group, bool[] On) WornBy( CharacterGeometry geometry, int kind )
	{
		var group = geometry.BodyGroups.Find( g => g.Kinds.Contains( kind ) );
		if ( group is null ) return (null, null);
		string name = FovaOutfit.Equipment.TryGetValue( kind, out var known ) ? known.Name : null;
		// Choice 0 is the outfit as built: its label lists what is worn ("helmet", "cap + goggles")
		bool built = name is not null && group.Choices.Count > 0 && group.Choices[0].Label.Contains( name, StringComparison.OrdinalIgnoreCase );
		var on = new bool[group.Choices.Count];
		for ( int c = 0; c < on.Length; c++ )
		{
			var (_, choiceKind, option) = group.Choices[c];
			on[c] = c == 0 ? built : choiceKind == kind ? option != FovaOutfit.None : built;
		}
		return (group.Name, on);
	}

	static void AddSet( HitboxSetBuilder set, CharacterGeometry geometry, CharacterRagdoll layout, bool helmet, bool armour, bool plate, Func<System.Numerics.Vector3, Vector3> toEngine )
	{
		foreach ( var body in layout.Bodies )
		{
			string part = Part( body.Role );
			if ( part is null ) continue;
			bool torso = body.Role is "chest" or "spine";
			bool metal = plate || armour && torso;
			string bone = geometry.Bones[body.Bone].Name;
			var a = toEngine( body.A );
			var b = toEngine( body.B );
			var hitbox = a.Distance( b ) < 0.01f ? set.AddSphere( body.Role, bone, new Sphere( a, body.Radius ) ) : set.AddCapsule( body.Role, bone, new Capsule( a, b, body.Radius ) );
			hitbox.WithSurface( metal ? Metal : Flesh ).AddTag( part );
			if ( metal ) hitbox.AddTag( "armour" );

			// The helmet: a metal dome over the crown, a little wider than the head, its rim above the eyes
			if ( body.Role == "head" && helmet && !plate )
			{
				var top = a.z >= b.z ? a : b;
				float radius = body.Radius * 1.12f;
				set.AddSphere( "helmet", bone, new Sphere( top + Vector3.Up * body.Radius * 0.35f, radius ) )
					.WithSurface( Metal ).AddTags( "head", "helmet" );
			}
		}
	}

	/// <summary>The body part a ragdoll role is hit as.</summary>
	static string Part( string role ) => role switch
	{
		"head" or "neck" => "head",
		"pelvis" or "spine" or "chest" => "body",
		"upperarm_l" or "forearm_l" or "hand_l" or "upperarm_r" or "forearm_r" or "hand_r" => "arm",
		"thigh_l" or "calf_l" or "foot_l" or "thigh_r" or "calf_r" or "foot_r" => "leg",
		_ => null,
	};
}
