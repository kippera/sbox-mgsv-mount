using Sandbox.Npcs;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// His gun (stage 5b): the game's own weapon (<see cref="SoldierArms"/>) in his right hand, at CNP_RIGHT_HAND on the hand
/// bone, following his animation. Rounds leave from its muzzle point, each with the weapon's own muzzle flash and its
/// gunshot from TPP's banks. The equip id is synced; every machine builds the gun itself, as a local object (it is
/// never networked). When he dies the host drops it as a loose prop where it was.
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
				Gun = SoldierArms.EquipOf( GunChoice ) ?? SoldierArms.Pick( Renderer.Model.ResourcePath, Faction == Factions.Ally );
			}
			if ( string.IsNullOrEmpty( Gun ) ) Gun = SoldierArms.Pick( Renderer.Model.ResourcePath, Faction == Factions.Ally );
		}
		if ( Gun != gunBuilt ) BuildGun( Gun );
		// Put away while he sits (his hands are on the controls), unless he shoots from his seat
		bool show = SoldierArms.Show && !Application.IsDedicatedServer && ( !IsSeated || SeatFiring );
		if ( gunObject.IsValid() && gunShown != show ) gunObject.Enabled = gunShown = show;
	}

	void BuildGun( string equip )
	{
		DestroyGun();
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
		var flash = gunInfo?.Effects.FirstOrDefault( e => e.Name == "MuzzleFlash" ) ?? gunInfo?.Effects.FirstOrDefault( e => e.Name.StartsWith( "MuzzleFlash", StringComparison.Ordinal ) );
		gunFlash = flash?.Effect is { } path ? System.IO.Path.GetFileNameWithoutExtension( path ) : Effects.MgsvEffects.RifleFlash;
		Effects.MgsvEffects.Preload( new[] { gunFlash } );
		SoldierArms.Prepare( gunSound );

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
		if ( gunObject.IsValid() && GunTransform( out var transform ) ) gunObject.WorldTransform = transform;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		PlaceGun();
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
	/// where it was, a loose prop (his movement box goes with him, so it can collide at once).
	/// </summary>
	void DropGun()
	{
		if ( IsProxy || gunInfo is null || gunRenderer?.Model is not { } model || model.Physics is null ) return;
		if ( !GunTransform( out var transform ) )
		{
			if ( !gunObject.IsValid() ) return;
			transform = gunObject.WorldTransform;
		}
		var go = new GameObject( false, "mgsv_gun" );
		go.WorldTransform = transform;
		go.Tags.Add( "debris" );
		go.Tags.Add( "removable" );
		go.AddComponent<ModelRenderer>().Model = model;
		var shell = go.AddComponent<ModelCollider>();
		shell.Model = model;
		var body = go.AddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		go.Enabled = true;
		go.NetworkSpawn();
		body.Velocity = WorldRotation.Forward * 30f + Vector3.Up * 40f;
		body.AngularVelocity = Vector3.Random * 3f;
		gunBuilt = Gun = SoldierArms.None;
		DestroyGun();
	}
}
