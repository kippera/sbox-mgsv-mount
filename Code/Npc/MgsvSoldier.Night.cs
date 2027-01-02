using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// By night: goggles let whoever wears them see as by day, and some have the light on their
/// gun to use (the soldiers' guns all have one on the model; the game's "_FL" guns are those it works on): it goes on once
/// he is wary, and shows whoever stands in it to all of them.
/// </summary>
public sealed partial class MgsvSoldier
{
	const int GogglesKind = 202, GasMaskKind = 203;

	/// <summary>Host: he uses the light on his gun (rolled when he spawns).</summary>
	bool usesLight;

	/// <summary>The light on his gun is on.</summary>
	[Sync( SyncFlags.FromHost )] public bool LightOn { get; set; }

	/// <summary>How far it shows somebody, metres, and how far from its middle, degrees.</summary>
	const float LightReach = 25f, LightAngle = 13f;

	GameObject gunLight;
	bool lightRolled;

	/// <summary>Whether what he has on now (his body groups) has this kind of equipment in it.</summary>
	bool Wears( int kind )
	{
		if ( !Renderer.IsValid() || SoldierHitboxes.For( Renderer.Model?.ResourcePath )?.Wardrobe is not { } wardrobe ) return false;
		foreach ( var slot in wardrobe )
			if ( slot.Worn.TryGetValue( kind, out var on ) && Renderer.GetBodyGroup( slot.Group ) is var choice && choice >= 0 && choice < on.Length && on[choice] ) return true;
		return false;
	}

	/// <summary>He sees in the dark.</summary>
	internal bool SeesByNight => Wears( GogglesKind );

	/// <summary>Breathes through a mask: gas does him nothing.</summary>
	internal bool Masked => Wears( GasMaskKind );

	/// <summary>Host: his gun when nobody chose one: his kind's, or what fighting you has taught them to bring.</summary>
	string AutoGun()
	{
		string path = Renderer.Model.ResourcePath;
		string gun = SoldierArms.Pick( path, Faction == Factions.Ally );
		if ( !( SoldierArms.Override ?? "auto" ).Trim().Equals( "auto", StringComparison.OrdinalIgnoreCase ) ) return gun;
		if ( Faction != Factions.Ally && SoldierArms.IsRifleman( path ) )
		{
			float roll = Game.Random.Float();
			if ( roll < SoldierRevenge.Snipers ) return Side.Sniper;
			if ( roll < SoldierRevenge.Snipers + SoldierRevenge.HeavyGuns ) gun = Game.Random.Int( 1 ) == 0 ? Side.MachineGun : SoldierArms.Shotgun;
		}
		return gun;
	}

	/// <summary>Each frame: whether it is on (host), and the light itself.</summary>
	void UpdateLight()
	{
		if ( !IsProxy )
		{
			if ( !lightRolled && SoldierSettings.Night )
			{
				lightRolled = true;
				usesLight = Game.Random.Float() < MathF.Max( SoldierSettings.GunLights, Faction != Factions.Ally ? SoldierRevenge.Lights : 0f );
			}
			LightOn = usesLight && SoldierSettings.Night && SoldierArms.HasLight( Gun ) && Health > 0 && !IsSeated && !KnockedOut && !HeldUp && !Grabbed && !LauncherInHand
				&& ( Phase >= SoldierPhase.Caution || Awareness != SoldierAwareness.Relaxed );
		}
		bool on = LightOn && gunObject.IsValid() && gunObject.Enabled;
		if ( on && !gunLight.IsValid() )
		{
			// Where the model's own light shines from, with the game's glare of it; it goes with the gun
			var glare = gunInfo?.Effects.FirstOrDefault( e => e.Name.StartsWith( "FlashLight", StringComparison.Ordinal ) );
			string name = glare?.Point ?? "muzzle";
			var at = gunInfo is not null && gunInfo.Points.TryGetValue( name, out var point ) ? point.Position : Vector3.Forward * 20f;
			gunLight = new GameObject( gunObject, true, "light" );
			gunLight.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			gunLight.LocalTransform = new global::Transform( at + Vector3.Forward * 2f );
			var spot = gunLight.AddComponent<SpotLight>();
			spot.Radius = ( LightReach + 10f ) * SoldierSettings.Metre;
			spot.ConeOuter = LightAngle + 5f;
			spot.ConeInner = LightAngle * 0.5f;
			spot.LightColor = new Color( 1f, 0.97f, 0.9f ) * 4f;
			if ( glare?.Effect is { } effect && Effects.MgsvEffects.Play( System.IO.Path.GetFileNameWithoutExtension( effect ), gunLight.WorldPosition, gunLight.WorldRotation, looping: true, parent: gunLight ) is { } shown && shown.IsValid() )
				shown.FollowOrigin = true;
		}
		if ( !gunLight.IsValid() ) return;
		if ( gunLight.Enabled != on ) gunLight.Enabled = on;
		// Shadows only where they are seen
		if ( on && Scene.Camera is { } camera && camera.IsValid() && gunLight.GetComponent<SpotLight>() is { } lamp )
			lamp.Shadows = camera.WorldPosition.Distance( WorldPosition ) < 30f * SoldierSettings.Metre;
	}

	/// <summary>Host: whether a soldier's gun light shines on somebody.</summary>
	internal static bool LitByGun( Scene scene, Vector3 point, GameObject target )
	{
		foreach ( var soldier in scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( !soldier.LightOn || soldier.GameObject.Root == target.Root ) continue;
			bool held = soldier.GunMuzzle( out var from, out var way );
			if ( !held ) (from, way) = (soldier.EyePosition, soldier.WorldRotation);
			var ahead = way.Forward;
			var to = point - from;
			if ( to.Length > LightReach * SoldierSettings.Metre || Vector3.GetAngle( ahead, to ) > LightAngle ) continue;
			if ( FoxPerception.CanSee( soldier, from, point, target ) ) return true;
		}
		return false;
	}
}
