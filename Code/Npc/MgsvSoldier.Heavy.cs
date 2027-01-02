using FoxEngine.Formats;
using FoxEngine.Resource;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>What the inspector offers a soldier besides his gun (<see cref="MgsvSoldier.HeavyChoice"/>).</summary>
public enum SoldierHeavy
{
	[Title( "Auto (by chance)" )] Auto,
	[Title( "None" )] None,
	[Title( "Rocket launcher" )] Launcher,
	[Title( "Riot shield" )] Shield,
}

/// <summary>
/// A rocket launcher or a riot shield: one or the other, with his side's submachine gun in place of the rifle, as the
/// game gives them out (TppEnemy's MISSILE and SHIELD). It rides on his back till he needs it, and is synced as an equip
/// id; every machine draws it itself, like his gun. Dying, he leaves it for anyone to pick up.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>The launcher or shield he has, as an equip id ("EQP_WP_East_ms_010", "EQP_SLD_SV"), or "none". Empty: by chance when he spawns.</summary>
	[Property, Group( "Weapon" ), Sync( SyncFlags.FromHost )] public string Heavy { get; set; }

	/// <summary>It is in his hands, not on his back.</summary>
	[Sync( SyncFlags.FromHost )] public bool HeavyOut { get; set; }

	[ClientEditable, Sync( SyncFlags.FromHost ), Title( "Launcher or shield" ), Group( "Weapon" )]
	public SoldierHeavy HeavyChoice { get; set; } = SoldierHeavy.Auto;

	SoldierHeavy appliedHeavy = SoldierHeavy.Auto;

	internal bool HasLauncher => IsLauncher( Heavy );
	internal bool HasShield => IsShield( Heavy );
	internal bool LauncherInHand => HeavyOut && HasLauncher;
	internal bool ShieldInHand => HeavyOut && HasShield;

	/// <summary>No hand for his gun: a launcher up, or changing over.</summary>
	bool HandsFull => LauncherInHand || heavySwapping;

	static bool IsLauncher( string equip ) => equip is not null && equip.Contains( "_ms_", StringComparison.Ordinal );
	static bool IsShield( string equip ) => equip is not null && equip.Contains( "SLD", StringComparison.Ordinal );

	/// <summary>A place on a bone for something he carries (the bone's own frame).</summary>
	readonly record struct Carry( string Bone, Vector3 Position, Rotation Rotation )
	{
		public Carry( string bone, Vector3 position, Vector3 forward, Vector3 up ) : this( bone, position, Rotation.LookAt( forward, up ) ) { }
	}

	const string ChestBone = "SKL_002_CHEST";

	// On his back: the game's own points on the chest (every soldier's .fcnp: CNP_SNRROOT for the long things, CNP_ASRROOT_A
	// for a gun) under each model's CNP_WEAPON_ATTACH. In his left hand: what holds the shield upright and facing ahead in
	// the level frame of the shield's own aim sheet (its points say nothing of how it is held)
	static readonly Carry InHand = new( SoldierArms.HandBone, SoldierArms.HandOffset, SoldierArms.HandRotation ),
		GunOnBack = new( ChestBone, new Vector3( -4.72f, -8.66f, -0.16f ), new Vector3( 0.2985f, -0.1296f, -0.9456f ), new Vector3( -0.9187f, 0.2296f, -0.3215f ) ),
		EastLauncherOnBack = new( ChestBone, new Vector3( -7.83f, -2.73f, 4.03f ), new Vector3( 0.1089f, 0.0015f, 0.994f ), new Vector3( 0.367f, -0.9294f, -0.0388f ) ),
		WestLauncherOnBack = new( ChestBone, new Vector3( -9.84f, 1.09f, -7.43f ), new Vector3( -0.087f, 0.5277f, -0.8449f ), new Vector3( -0.0046f, 0.8479f, 0.5301f ) ),
		ShieldOnBack = new( ChestBone, new Vector3( -8.18f, 0.72f, 5.6f ), new Vector3( -0.9971f, -0.0737f, -0.0199f ), new Vector3( -0.0472f, 0.3899f, 0.9196f ) ),
		// (in the fist, the blade out past the thumb: its guard is the model's origin)
		KnifeInHand = new( SoldierArms.HandBone, new Vector3( 2.3f, -3.15f, 0f ), new Vector3( 1f, 0f, 0f ), new Vector3( 0f, 1f, 0f ) ),
		ShieldInFront = new( SoldierGraphLoader.LeftHand, new Vector3( 0f, 3.15f, 0f ), new Vector3( -0.16f, 0.85f, 0.5f ), new Vector3( 0.9f, 0.33f, -0.27f ) );

	GameObject heavyObject, heavyNumbers;
	WeaponLoader.Info heavyInfo;
	PrefabFile heavyPrefab;
	Model heavyModel;
	string heavyBuilt, heavyFlash, heavySound, heavyBackFire;
	bool heavyShown, heavyChosen, heavyWanted, heavySwapping, heavyTo;
	TimeUntil heavySwap;

	/// <summary>Whether his body has the clips for one (The Phantom Pain's soldiers).</summary>
	bool CanHaveHeavy => !IsChild && HasSequenceSafe( MotionRoles.RocketReady ) && HasSequenceSafe( MotionRoles.ShieldOut );

	SoldierArms.Kit Side => SoldierArms.KitOf( Renderer?.Model?.ResourcePath, Faction == Factions.Ally );

	/// <summary>Host: his gun. A launcher named as one goes on his back, with his side's submachine gun in his hands.</summary>
	void Arm( string equip )
	{
		if ( !IsLauncher( equip ) ) { Gun = equip; return; }
		heavyChosen = true;
		Heavy = CanHaveHeavy ? equip : SoldierArms.None;
		Gun = Side.Smg;
	}

	/// <summary>Host: what he comes with, by chance unless it was set, and the inspector's choice.</summary>
	void ChooseHeavy()
	{
		if ( !heavyChosen )
		{
			heavyChosen = true;
			if ( string.IsNullOrEmpty( Heavy ) )
			{
				float roll = Game.Random.Float();
				bool taught = Faction != Factions.Ally;
				float rockets = MathF.Max( SoldierSettings.RocketChance, taught ? SoldierRevenge.Rockets : 0f ), shields = MathF.Max( SoldierSettings.ShieldChance, taught ? SoldierRevenge.Shields : 0f );
				bool may = string.IsNullOrEmpty( Gun ) && GunChoice == SoldierGun.Auto && HeavyChoice == SoldierHeavy.Auto && CanHaveHeavy && SoldierArms.IsRifleman( Renderer.Model.ResourcePath )
					&& ( SoldierArms.Override ?? "auto" ).Trim().Equals( "auto", StringComparison.OrdinalIgnoreCase );
				Heavy = !may ? SoldierArms.None : roll < rockets ? Side.Launcher
					: roll < rockets + shields ? Side.Shield : SoldierArms.None;
			}
			if ( Heavy != SoldierArms.None && string.IsNullOrEmpty( Gun ) && GunChoice == SoldierGun.Auto ) Gun = Side.Smg;
		}
		if ( HeavyChoice == appliedHeavy ) return;
		appliedHeavy = HeavyChoice;
		HeavyOut = heavySwapping = false;
		Heavy = !CanHaveHeavy ? SoldierArms.None : HeavyChoice switch { SoldierHeavy.Launcher => Side.Launcher, SoldierHeavy.Shield => Side.Shield, _ => SoldierArms.None };
		if ( GunChoice == SoldierGun.Auto )
			Gun = Heavy != SoldierArms.None ? Side.Smg : AutoGun();
	}

	/// <summary>Each frame, before his gun: what he has (host), in his hands or on his back, and its model here.</summary>
	void UpdateHeavy()
	{
		if ( !Renderer.IsValid() || Renderer.Model is null || Renderer.Model.IsError ) return;
		if ( !IsProxy )
		{
			ChooseHeavy();
			MindHeavy();
		}
		if ( Heavy != heavyBuilt ) BuildHeavy( Heavy );
		bool show = SoldierArms.Show && !Application.IsDedicatedServer && !IsSeated;
		if ( heavyObject.IsValid() && heavyShown != show ) heavyObject.Enabled = heavyShown = show;
		UpdateShieldBlock();
		UpdateKnife();
	}

	/// <summary>Host: takes it out or puts it away when he wants it otherwise than it is, the two changing places part of the way into the clip.</summary>
	void MindHeavy()
	{
		if ( Heavy is null or SoldierArms.None || IsSeated )
		{
			HeavyOut = heavySwapping = false;
			return;
		}
		if ( heavySwapping && heavySwap <= 0 )
		{
			heavySwapping = false;
			HeavyOut = heavyTo;
		}
		// Behind it he stands: the shield covers him, and he has no cover pose with it
		if ( ShieldInHand ) Crouched = InCover = false;
		bool want = HasShield ? Awareness == SoldierAwareness.Spotted || Phase >= SoldierPhase.Evasion : heavyWanted && ActiveSchedule is SoldierRocketSchedule;
		if ( heavySwapping || HeavyOut == want || Reacting || ActionPlaying || Grabbed || HeldUp || KnockedOut ) return;
		heavySwapping = true;
		heavyTo = want;
		heavySwap = HasShield ? MotionRoles.ShieldSwap : want ? MotionRoles.RocketReadySwap : MotionRoles.RocketStowSwap;
		if ( HasLauncher ) Crouched = InCover = false;
		PlayAction( HasShield ? ( want ? MotionRoles.ShieldOut : MotionRoles.ShieldAway ) : want ? MotionRoles.RocketReady : MotionRoles.RocketStow );
	}

	void BuildHeavy( string equip )
	{
		DestroyHeavy();
		heavyBuilt = equip;
		if ( equip is null or "" or SoldierArms.None ) return;
		if ( SoldierArms.Weapon( equip ) is not { } weapon )
		{
			Log.Warning( $"MGSV soldier {DisplayName}: no weapon registered for {equip}" );
			return;
		}
		var model = Model.Load( weapon.Model );
		if ( model is null || model.IsError ) return;
		heavyModel = model;
		heavyInfo = WeaponLoader.InfoOf( model );
		if ( IsLauncher( equip ) )
		{
			heavySound = weapon.FireSound;
			SoldierArms.Prepare( heavySound );
			string Effect( string name ) => heavyInfo?.Effects.FirstOrDefault( e => e.Name.StartsWith( name, StringComparison.Ordinal ) )?.Effect is { } path ? System.IO.Path.GetFileNameWithoutExtension( path ) : null;
			heavyFlash = Effect( "MuzzleFlash" );
			heavyBackFire = Effect( "BackFire" );
			Effects.MgsvEffects.Preload( new[] { heavyFlash, heavyBackFire, Effects.MgsvEffects.RocketBlast, Effects.MgsvEffects.RocketTrail }.Where( n => n is not null ) );
		}
		if ( !IsProxy && weapon.Prefab is { } prefab ) heavyPrefab = PrefabFile.Load( prefab );

		heavyObject = new GameObject( false, "heavy" );
		heavyObject.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		heavyObject.SetParent( GameObject, false );
		heavyObject.AddComponent<ModelRenderer>().Model = model;
		heavyObject.Enabled = heavyShown = SoldierArms.Show && !Application.IsDedicatedServer && !IsSeated;
		if ( IsShield( equip ) ) MakeShieldBlock( model );
		PlaceHeavy();
	}

	void DestroyHeavy()
	{
		if ( heavyObject.IsValid() ) heavyObject.Destroy();
		if ( heavyNumbers.IsValid() ) heavyNumbers.Destroy();
		if ( shieldBlock.IsValid() ) shieldBlock.Destroy();
		if ( knife.IsValid() ) knife.Destroy();
		heavyObject = heavyNumbers = shieldBlock = knife = null;
		heavyInfo = null;
		heavyModel = null;
		heavyPrefab = null;
		heavyFlash = heavySound = heavyBackFire = null;
	}

	bool CarryTransform( Carry carry, out global::Transform transform )
	{
		transform = default;
		if ( !Renderer.IsValid() || !Renderer.TryGetBoneTransform( carry.Bone, out var bone ) ) return false;
		transform = bone.WithScale( 1f ).ToWorld( new global::Transform( carry.Position, carry.Rotation ) );
		return true;
	}

	/// <summary>Where the launcher or shield is this frame.</summary>
	bool HeavyTransform( out global::Transform transform ) => CarryTransform( HasShield ? ( HeavyOut ? ShieldInFront : ShieldOnBack )
		: HeavyOut ? InHand : Heavy.StartsWith( "EQP_WP_East", StringComparison.Ordinal ) ? EastLauncherOnBack : WestLauncherOnBack, out transform );

	void PlaceHeavy()
	{
		if ( heavyModel is null || !HeavyTransform( out var transform ) ) return;
		if ( heavyObject.IsValid() ) heavyObject.WorldTransform = transform;
		if ( shieldBlock.IsValid() ) shieldBlock.WorldTransform = transform;
	}

	/// <summary>Host: it falls where it is, as the player's weapon of it. He has none any more.</summary>
	void DropHeavy( bool gently = false )
	{
		if ( IsProxy || heavyModel is null ) return;
		if ( HeavyTransform( out var transform ) ) Drop( transform, heavyModel, heavyPrefab, Heavy, gently );
		HeavyOut = heavySwapping = false;
		heavyBuilt = Heavy = SoldierArms.None;
		DestroyHeavy();
	}

	// His knife ------------------------------------------------------------------------------------------------------

	GameObject knife;
	bool knifeMissing;

	SkinnedModelRenderer knifeHand;

	/// <summary>
	/// The knife, every machine: in his hand while he goes for somebody with it, or in the hand of who holds him at the point
	/// of it (where their body is one of the game's; the sandbox's own has no clip of this).
	/// </summary>
	void UpdateKnife()
	{
		bool drawn = false;
		if ( !Application.IsDedicatedServer )
		{
			if ( ActionPlaying && oneShot == MotionRoles.Knife ) (drawn, knifeHand) = (true, Renderer);
			else if ( CqcRole is CqcMoves.KnifeStart or CqcMoves.Knife or CqcMoves.KnifeStop or CqcMoves.KnifeKill && CqcPlayer.IsValid() )
			{
				if ( !knifeHand.IsValid() || knifeHand == Renderer || !knifeHand.Active )
					knifeHand = CqcPlayer.GetComponentsInChildren<SkinnedModelRenderer>().FirstOrDefault( r => r.Model?.Bones?.HasBone( SoldierArms.HandBone ) ?? false );
				drawn = knifeHand.IsValid();
			}
		}
		if ( drawn && !knife.IsValid() && !knifeMissing )
		{
			var model = SoldierArms.Weapon( WeaponCatalog.SoldierKnife ) is { } weapon ? Model.Load( weapon.Model ) : null;
			knifeMissing = model is null || model.IsError;
			if ( knifeMissing ) return;
			knife = new GameObject( GameObject, true, "knife" );
			knife.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			knife.AddComponent<ModelRenderer>().Model = model;
			PlaceKnife();
		}
		if ( knife.IsValid() && knife.Enabled != drawn ) knife.Enabled = drawn;
	}

	void PlaceKnife()
	{
		if ( knife.IsValid() && knife.Enabled && knifeHand.IsValid() && knifeHand.TryGetBoneTransform( KnifeInHand.Bone, out var bone ) )
			knife.WorldTransform = bone.WithScale( 1f ).ToWorld( new global::Transform( KnifeInHand.Position, KnifeInHand.Rotation ) );
	}
}
