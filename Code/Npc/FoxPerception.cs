using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// The looking and listening every Fox Engine NPC does the same way (MGSV soldiers, Survive's wanderers): the game's
/// sight cones with a line-of-sight check, how visible and how loud a player is, and the navigation mesh they walk.
/// </summary>
public static class FoxPerception
{
	/// <summary>
	/// Whether <paramref name="target"/> is inside one of the set's cones, as <paramref name="self"/> looks, and in the
	/// open: the innermost cone it is in, and the point of it that can be seen (eyes or chest). Contact range (2 m, the
	/// game's contact sight form) counts as discovery even off to the side. <paramref name="chest"/> is the NPC's aim
	/// point on the target (BaseNpc.CalculateAimPoint, which only the NPC itself can call). <paramref name="gaze"/>: the
	/// way it looks when that isn't the way it faces.
	/// </summary>
	public static bool InSight( BaseNpc self, SightSet set, float distanceRate, float angleRate, GameObject target, Vector3 chest, out SightBand band, out Vector3 point, Rotation? gaze = null )
	{
		band = SightBand.Far;
		point = default;
		var eye = self.EyePosition;
		var head = BaseNpc.CalculateEyePosition( target );

		var to = chest - eye;
		float metres = to.Length / SoldierSettings.Metre;
		var local = ( gaze ?? self.WorldRotation ).Inverse * to;
		float horizontal = MathF.Abs( MathF.Atan2( local.y, local.x ) ) * 180f / MathF.PI;
		float vertical = MathF.Abs( MathF.Atan2( local.z, new Vector2( local.x, local.y ).Length ) ) * 180f / MathF.PI;

		bool found = false;
		if ( metres <= 2f && horizontal <= 65f ) { band = SightBand.Discovery; found = true; }
		else
			for ( int i = 0; i < 4 && !found; i++ )
			{
				var cone = set.Cones[i];
				if ( cone.IsEmpty ) continue;
				if ( metres <= cone.Distance * distanceRate && horizontal <= cone.HorizontalAngle * angleRate * 0.5f && vertical <= cone.VerticalAngle * angleRate * 0.5f )
				{
					band = (SightBand)i;
					found = true;
				}
			}
		if ( !found ) return false;

		if ( CanSee( self, eye, head, target ) ) { point = head; return true; }
		if ( CanSee( self, eye, chest, target ) ) { point = chest; return true; }
		return false;
	}

	/// <summary>Nothing but <paramref name="target"/> itself between the two points, no smoke (<see cref="UavCloud"/>), and
	/// not hidden by a box or stealth camo (<see cref="MgsvStealthProfile.Hides"/>).</summary>
	public static bool CanSee( BaseNpc self, Vector3 from, Vector3 to, GameObject target )
	{
		if ( MgsvStealthProfile.Hides( self, from, to, target ) ) return false;
		if ( UavCloud.Blocks( self.Scene, from, to ) ) return false;
		// Seated, it's part of what it sits in: out through that too, or a closed vehicle's hull blinds its crew
		var trace = self.Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( self.IsSeated ? self.GameObject.Root : self.GameObject ).Run();
		return !trace.Hit || ( trace.GameObject.IsValid() && trace.GameObject.Root == target.Root );
	}

	/// <summary>
	/// How easy someone is to see: crouching and keeping still hide you; running gives you away. The game's camouflage
	/// index (suit, ground, light) has no s&amp;box equivalent, so stance and movement stand in for it, and a player's
	/// <see cref="MgsvStealthProfile"/> adds lying prone and a scale of its own. 0.3 to 1.3 without a profile (as
	/// before), 0.05 to 2 with one. In a box he is hard to make out where he can be seen at all (moving, or close: see
	/// <see cref="MgsvStealthProfile.Hides"/>): 0.2 moving, 0.15 still, so a soldier's meter gets to "?" well before he's spotted.
	/// </summary>
	public static float Visibility( PlayerController player )
	{
		var profile = MgsvStealthProfile.Find( player );
		float visibility = MgsvStealthProfile.StanceOf( player, profile ) switch
		{
			MgsvStealthProfile.Stances.Prone => 0.3f,
			MgsvStealthProfile.Stances.Crouch => 0.55f,
			_ => 1f,
		};
		float speed = player.Velocity.WithZ( 0 ).Length;
		if ( speed < 10f ) visibility *= 0.75f;
		else if ( speed > 250f ) visibility *= 1.25f;
		if ( profile is null ) return Math.Clamp( visibility, 0.3f, 1.3f );
		if ( profile.Boxed && !profile.Cloaked ) return speed < MgsvStealthProfile.StillSpeed ? 0.15f : 0.2f;
		return Math.Clamp( visibility * Math.Clamp( profile.VisibilityScale, 0f, 2f ), 0.05f, 2f );
	}

	/// <summary>
	/// The game's classes for a player's footsteps: crouch-walking "ss" (4.5 m), walking "hs" (5.5 m), running "s"
	/// (9 m), sprinting "m" (15 m); standing still makes none. Crawling (prone, <see cref="MgsvStealthProfile"/>) is "ss"
	/// too. Which action is which class is the game's C++, so this is our reading of how it plays.
	/// </summary>
	public static string FootstepNoise( PlayerController player )
	{
		if ( !player.IsOnGround ) return null;
		float speed = player.Velocity.WithZ( 0 ).Length;
		if ( speed < 30f ) return null;
		// Crawling and crouch-walking are the quietest class
		if ( MgsvStealthProfile.StanceOf( player, MgsvStealthProfile.Find( player ) ) != MgsvStealthProfile.Stances.Stand ) return "ss";
		if ( speed < 150f ) return "hs";
		if ( speed < 260f ) return "s";
		return "m";
	}

	/// <summary>
	/// The game's class for something on the engine's stimulus bus: a gunshot is "ll" (160 m), one that doesn't carry (a
	/// suppressed one, <see cref="Gunshot"/>) "m" (15 m), anything else "l" (30 m).
	/// </summary>
	public static string StimulusNoise( Stimulus stimulus ) =>
		stimulus.Kind != StimulusKinds.Gunshot ? "l" : stimulus.Radius <= SuppressedCarries * SoldierSettings.Metre + 1f ? "m" : "ll";

	/// <summary>
	/// How far a shot is heard by NPCs, metres: the game's "ll" class, and for a suppressed one its "m" (a sprint's
	/// footsteps). Which class the game gives a suppressed shot is in its C++, so "m" is a guess.
	/// </summary>
	const float ShotCarries = 160f, SuppressedCarries = 15f;

	/// <summary>
	/// Host: a shot of the mount's guns put on the stimulus bus, as the sandbox's own guns do with theirs (the engine's
	/// weapon doesn't): every NPC in reach can hear it but <paramref name="shooter"/>.
	/// </summary>
	public static void Gunshot( Scene scene, Vector3 position, GameObject shooter, bool suppressed )
	{
		if ( !Networking.IsHost ) return;
		scene?.GetSystem<NpcSystem>()?.EmitStimulus( StimulusKinds.Gunshot, position, shooter, ( suppressed ? SuppressedCarries : ShotCarries ) * SoldierSettings.Metre, 1.5f );
	}

	/// <summary>Turning the navigation mesh on only starts an empty one: build it from the world once, on the host.</summary>
	public static void EnsureNavMesh( Scene scene )
	{
		if ( Networking.IsHost && !scene.NavMesh.IsEnabled )
		{
			scene.NavMesh.IsEnabled = true;
			_ = scene.NavMesh.Generate( scene.PhysicsWorld );
		}
	}
}
