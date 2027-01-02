using Sandbox.Npcs;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// His gun (stage 5b): the game's own weapon (<see cref="SoldierArms"/>) in his right hand, at CNP_RIGHT_HAND on the hand
/// bone, following his animation. Rounds leave from its muzzle point, each with the weapon's own muzzle flash and its
/// gunshot from TPP's banks. The equip id is synced; every machine builds the gun itself, as a local object (it is
/// never networked). When he dies the host drops it where it was, as the player's weapon of it: anyone can pick it up.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>
	/// The gun he carries, as an equip id ("EQP_WP_East_ar_010"; "none": unarmed). Empty: picked from his body and side
	/// when he spawns (<see cref="SoldierArms.Pick"/>).
	/// </summary>
	[Property, Group( "Weapon" ), Sync( SyncFlags.FromHost )] public string Gun { get; set; }

	/// <summary>
	/// The gun as the sandbox inspector offers it (a dropdown): Auto (his side and role), None, or a named gun. Changed,
	/// the host sets <see cref="Gun"/> from it.
	/// </summary>
	[ClientEditable, Sync( SyncFlags.FromHost ), Title( "Gun" ), Group( "Weapon" )]
	public SoldierGun GunChoice { get; set; } = SoldierGun.Auto;

	SoldierGun appliedChoice = SoldierGun.Auto;

	GameObject gunObject;
	ModelRenderer gunRenderer;
	WeaponLoader.Info gunInfo;
	string gunBuilt, gunFlash, gunSound;
	/// <summary>The player's weapon of his gun (host), loaded as he is armed so that his death doesn't wait on it.</summary>
	PrefabFile gunPrefab;
	bool gunShown;

	/// <summary>Picks his gun (host, once he has a model) and builds or rebuilds it here when it changes (every machine).</summary>
	void UpdateGun()
	{
		if ( !Renderer.IsValid() || Renderer.Model is null || Renderer.Model.IsError ) return;
		if ( !IsProxy )
		{
			// A choice from the inspector, then his own gun when he has none yet
			if ( GunChoice != appliedChoice )
			{
				appliedChoice = GunChoice;
				Arm( SoldierArms.EquipOf( GunChoice ) ?? SoldierArms.Pick( Renderer.Model.ResourcePath, Faction == Factions.Ally ) );
			}
			if ( string.IsNullOrEmpty( Gun ) ) Arm( SoldierArms.Pick( Renderer.Model.ResourcePath, Faction == Factions.Ally ) );
			// (one set by name to a launcher)
			else if ( IsLauncher( Gun ) ) Arm( Gun );
		}
		if ( Gun != gunBuilt ) BuildGun( Gun );
		// Put away while he sits (his hands are on the controls), unless he shoots from his seat
		bool show = SoldierArms.Show && !Application.IsDedicatedServer && ( !IsSeated || SeatFiring );
		if ( gunObject.IsValid() && gunShown != show ) gunObject.Enabled = gunShown = show;
	}

	void BuildGun( string equip )
	{
		DestroyGun();
		fireStyle = SoldierFireStyle.Rifle;
		gunBuilt = equip;
		var weapon = SoldierArms.Weapon( equip );
		if ( weapon is null )
		{
			if ( !string.IsNullOrEmpty( equip ) && equip != SoldierArms.None ) Log.Warning( $"MGSV soldier {DisplayName}: no weapon registered for {equip}" );
			return;
		}
		var model = Model.Load( weapon.Model );
		if ( model is null || model.IsError ) return;

		gunInfo = WeaponLoader.InfoOf( model );
		gunSound = weapon.FireSound;
		fireStyle = SoldierFireStyle.Of( weapon.Group );
		if ( fireStyle.Sniper && !Application.IsDedicatedServer ) MgsvVehicleSounds.Prepare( new[] { GlintSound } );
		Magazine = -1;
		var flash = gunInfo?.Effects.FirstOrDefault( e => e.Name == "MuzzleFlash" ) ?? gunInfo?.Effects.FirstOrDefault( e => e.Name.StartsWith( "MuzzleFlash", StringComparison.Ordinal ) );
		gunFlash = flash?.Effect is { } path ? System.IO.Path.GetFileNameWithoutExtension( path ) : Effects.MgsvEffects.RifleFlash;
		Effects.MgsvEffects.Preload( new[] { gunFlash } );
		SoldierArms.Prepare( gunSound );
		if ( !IsProxy && weapon.Prefab is { } prefab ) gunPrefab = PrefabFile.Load( prefab );

		// A local object under him: never networked or saved; placed on his hand each frame (OnPreRender)
		gunObject = new GameObject( false, "gun" );
		gunObject.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		gunObject.SetParent( GameObject, false );
		gunRenderer = gunObject.AddComponent<ModelRenderer>();
		gunRenderer.Model = model;
		gunShown = SoldierArms.Show && !Application.IsDedicatedServer && ( !IsSeated || SeatFiring );
		gunObject.Enabled = gunShown;
		PlaceGun();
	}

	void DestroyGun()
	{
		if ( gunObject.IsValid() ) gunObject.Destroy();
		gunObject = null;
		gunRenderer = null;
		gunInfo = null;
		gunPrefab = null;
		gunFlash = gunSound = null;
	}

	/// <summary>Where the gun is this frame: the hand bone, then CNP_RIGHT_HAND on it (the weapon's grip, its origin).</summary>
	bool GunTransform( out global::Transform transform )
	{
		transform = default;
		if ( gunInfo is null || !Renderer.IsValid() || !Renderer.TryGetBoneTransform( SoldierArms.HandBone, out var hand ) ) return false;
		transform = hand.WithScale( 1f ).ToWorld( new global::Transform( SoldierArms.HandOffset, SoldierArms.HandRotation ) );
		return true;
	}

	void PlaceGun()
	{
		if ( !gunObject.IsValid() ) return;
		// On his back while he has the launcher up
		if ( LauncherInHand ? CarryTransform( GunOnBack, out var transform ) : GunTransform( out transform ) ) gunObject.WorldTransform = transform;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		PlaceGun();
		PlaceHeavy();
		PlaceKnife();
	}

	/// <summary>His gun's muzzle (where rounds leave) and its way, or false when he holds none.</summary>
	bool GunMuzzle( out Vector3 position, out Rotation rotation )
	{
		position = default;
		rotation = default;
		if ( !GunTransform( out var gun ) || !gunInfo.Points.TryGetValue( "muzzle", out var muzzle ) ) return false;
		var world = gun.ToWorld( muzzle );
		position = world.Position;
		rotation = gun.Rotation;
		return true;
	}

	/// <summary>A round fired (host to every machine): his gun's flash at the muzzle and its gunshot.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void GunFired( Vector3 muzzle, Vector3 direction )
	{
		if ( Application.IsDedicatedServer ) return;
		Effects.MgsvEffects.Play( gunFlash ?? Effects.MgsvEffects.RifleFlash, muzzle, Rotation.LookAt( direction ) );
		SoldierArms.PlayShot( gunSound, muzzle );
	}

	/// <summary>
	/// Host, as his ragdoll is made (<see cref="CreateRagdoll"/>, while his bones still say where the gun is): it falls
	/// where it was (his movement box goes with him, so it can collide at once), the player's weapon of it, or a loose
	/// prop when there is none.
	/// </summary>
	GameObject DropGun( bool gently = false )
	{
		if ( IsProxy || gunInfo is null || gunRenderer?.Model is not { } model || model.Physics is null ) return null;
		if ( !GunTransform( out var transform ) )
		{
			if ( !gunObject.IsValid() ) return null;
			transform = gunObject.WorldTransform;
		}
		var go = Drop( transform, model, gunPrefab, Gun, gently );
		gunBuilt = Gun = SoldierArms.None;
		DestroyGun();
		return go;
	}

	/// <summary>Host: something he had, loose in the world at <paramref name="transform"/>: the player's weapon of it, or a prop.</summary>
	GameObject Drop( global::Transform transform, Model model, PrefabFile prefab, string equip, bool gently )
	{
		var go = LooseWeapon( prefab, equip, transform ) ?? LooseProp( transform, model );
		go.Tags.Add( "removable" );
		var body = go.GetComponent<Rigidbody>();
		if ( body.IsValid() ) body.EnhancedCcd = true;
		go.NetworkSpawn( true, null );
		if ( body.IsValid() && !gently )
		{
			body.Velocity = WorldRotation.Forward * 30f + Vector3.Up * 40f;
			body.AngularVelocity = Vector3.Random * 3f;
		}
		return go;
	}

	/// <summary>His gun as the player's weapon, lying loose: the magazine in it and one more, not a player's whole reserve.</summary>
	GameObject LooseWeapon( PrefabFile prefab, string equip, global::Transform at )
	{
		if ( prefab is null ) return null;
		GameObject go = null;
		try { go = GameObject.Clone( prefab, at, null, true, null ); }
		catch ( Exception e ) { Log.Warning( e, $"MGSV soldier {DisplayName}: couldn't drop {equip} as a weapon" ); }
		if ( !go.IsValid() ) return null;
		if ( go.GetComponent<MgsvGun>() is { } gun ) gun.StartingAmmo = Math.Min( gun.StartingAmmo, gun.ClipMaxSize * 2 );
		return go;
	}

	static GameObject LooseProp( global::Transform at, Model model )
	{
		var go = new GameObject( false, "mgsv_gun" );
		go.WorldTransform = at;
		go.Tags.Add( "debris" );
		go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<ModelCollider>().Model = model;
		go.AddComponent<Rigidbody>();
		go.Enabled = true;
		return go;
	}
}
