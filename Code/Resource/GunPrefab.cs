using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// A Phantom Pain gun as a spawnable sandbox weapon (stage 5c), on the spawn menu's Weapons page: an
/// <see cref="MgsvGun"/> with the game's numbers (<see cref="GunStats"/>) turned into the engine's, its 5a model in the
/// hand and lying in the world, its muzzle point and flash, and its ammunition (one shared reserve per bullet type,
/// <see cref="AmmoLoader"/>).
/// </summary>
internal sealed class GunPrefab( WeaponRecipe recipe, GunStats stats, string modelPath, string ammoPath, string armsPath, string viewPath ) : ResourceLoader<FoxMount>
{
	/// <summary>Where a shot reaches (the game's effective ranges are for its aim assist; rounds fly on).</summary>
	const float RangeMetres = 400f;

	/// <summary>Shotgun pellets a shell (the tables give the spread, not the count).</summary>
	const int Pellets = 8;

	/// <summary>A launcher shell's burst, metres.</summary>
	const float BlastMetres = 5f;

	/// <summary>Registers a prefab per gun with stats under entities/weapons/ and an ammo type per bullet; returns how many guns.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken, WeaponTables tables, IEnumerable<WeaponRecipe> recipes )
	{
		int count = 0;
		var ammo = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var guns = recipes.Where( r => r.WeaponId is not null ).Select( r => (Recipe: r, Stats: GunStats.For( tables, r.WeaponId )) )
			.Where( g => g.Stats is { Rpm: > 0f } ).ToList();
		// Snake's arms in first person, one model per gun family the game has his clips for
		var arms = PlayerArmsLoader.Register( host, context, taken, guns.Select( g => (PlayerArms.Family( g.Recipe ), g.Stats.Trigger == GunTrigger.Cocking) ) );
		// Each gun in view with its moving parts, playing the clips its family's arms play (the same shot: by the family's majority)
		var cockingFamilies = guns.GroupBy( g => PlayerArms.Family( g.Recipe ) ?? "-", StringComparer.OrdinalIgnoreCase )
			.Where( g => g.Count( x => x.Stats.Trigger == GunTrigger.Cocking ) * 2 > g.Count() ).Select( g => g.Key ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		GunMotionTable motions = null;
		try { motions = GunMotionTable.Read( path => Read( host, path ) ); }
		catch ( Exception e ) when ( e is InvalidDataException or ArgumentException ) { Log.Warning( e, $"{host.LogName}: couldn't read the gun motion tables; first-person guns don't move" ); }
		foreach ( var problem in motions?.Problems ?? new List<string>() ) Log.Info( $"{host.LogName}: gun motion tables: {problem}" );
		foreach ( var (recipe, stats) in guns )
		{
			// One ammo type per bullet (a launcher without one: per kind)
			string bullet = stats.Bullet ?? stats.EquipType ?? "rounds";
			if ( !ammo.TryGetValue( bullet, out var ammoPath ) )
			{
				string slug = bullet.Replace( "BL_", "" ).Replace( "EQP_TYPE_", "" ).ToLowerInvariant();
				string resource = $"ammo/mgsv_{slug}.ammo";
				ammoPath = taken.Add( resource ) ? $"mount://{host.Ident}/{resource}" : null;
				if ( ammoPath is not null ) context.Add( ResourceType.GameResource, resource, new AmmoLoader( AmmoTitle( bullet ) ) );
				ammo[bullet] = ammoPath;
			}
			string path = "entities/" + recipe.Id;
			if ( !taken.Add( path + ".prefab" ) ) continue;
			string family = PlayerArms.Family( recipe );
			string viewPath = null;
			if ( motions is not null && taken.Add( GunViewLoader.PathFor( recipe ) ) )
			{
				var motion = motions.For( recipe.Source, tables.Gun( recipe.WeaponId )?.Receiver );
				context.Add( ResourceType.Model, GunViewLoader.PathFor( recipe ),
					new GunViewLoader( recipe, family, family is not null && cockingFamilies.Contains( family ), motion ) { Flags = ResourceFlags.DeveloperOnly } );
				viewPath = $"mount://{host.Ident}/{GunViewLoader.PathFor( recipe )}";
			}
			var loader = new GunPrefab( recipe, stats, $"mount://{host.Ident}/{recipe.Id}.vmdl", ammoPath,
				family is not null && arms.TryGetValue( family, out var armsPath ) ? armsPath : null, viewPath );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, path, loader );
			count++;
		}
		return count;
	}

	static byte[] Read( FoxMount host, string path )
	{
		if ( host.Packages is { } packages && packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return host.Files is { } files && files.TryGet( path, out var location ) ? location.Read() : null;
	}

	/// <summary>"BL_Rf556x45mm" → "MGSV 556x45mm rounds" (the kind prefix dropped).</summary>
	static string AmmoTitle( string bullet )
	{
		string name = bullet.Replace( "BL_", "" ).Replace( "EQP_TYPE_", "" );
		foreach ( var kind in new[] { "Rf", "Hg" } )
			if ( name.StartsWith( kind, StringComparison.Ordinal ) && name.Length > kind.Length ) { name = name.Substring( kind.Length ); break; }
		return $"MGSV {name} rounds";
	}

	protected override object Load()
	{
		string title = recipe.Title ?? recipe.Id;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", recipe.Group ?? "Weapons" ).WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host.LogName}: {recipe.Id}: its model didn't load; the gun is invisible" );
			var info = WeaponLoader.InfoOf( model );

			var gun = go.AddComponent<MgsvGun>();
			gun.ModelPath = modelPath;
			gun.ArmsPath = armsPath;
			gun.ViewModelPath = viewPath;
			gun.SoundRoot = stats.SoundRoot;
			gun.DisplayName = title;
			if ( info?.Points.TryGetValue( "muzzle", out var muzzle ) == true ) gun.MuzzlePoint = muzzle.Position;
			var flash = info?.Effects.FirstOrDefault( e => e.Name == "MuzzleFlash" ) ?? info?.Effects.FirstOrDefault( e => e.Name.StartsWith( "MuzzleFlash", StringComparison.Ordinal ) );
			gun.Flash = flash?.Effect is { } effect ? System.IO.Path.GetFileNameWithoutExtension( effect ) : Effects.MgsvEffects.RifleFlash;
			gun.ScopeZoom = stats.ScopeZoom;
			gun.HoldBone = "hold_r";
			gun.HoldType = HoldFor( stats.EquipType );
			gun.PreferredSlot = SlotFor( stats.EquipType );
			gun.SlotOrder = Math.Clamp( (int)( stats.Lethal / 100f ), 0, 50 );
			gun.DeployTime = 0.5f;

			// Trigger and rate: rounds a minute; full-auto held down, the rest a pull each (bolt and pump guns cycle at their rate)
			gun.PrimaryAutomatic = stats.Trigger == GunTrigger.FullAuto;
			gun.PrimaryDelay = Math.Clamp( 60f / stats.Rpm, 0.04f, 3f );

			// The magazine, and the rounds carried besides as a shared reserve of its bullet
			gun.UsesAmmo = true;
			gun.UsesClips = true;
			gun.ClipMaxSize = Math.Max( stats.Clip, 1 );
			gun.StartingAmmo = gun.ClipMaxSize + Math.Max( stats.Reserve, 0 );
			gun.ReloadTime = ReloadSeconds( stats.EquipType ) / Math.Clamp( stats.ReloadSpeed, 0.25f, 4f );
			gun.StatReloadTime = gun.ReloadTime;
			if ( ammoPath is not null && ( ResourceLibrary.Get<BaseAmmoResource>( ammoPath ) ?? GameResource.Load<BaseAmmoResource>( ammoPath ) ) is { } type )
				gun.PrimaryAmmoType = type;

			// Damage: the game's life points over the soldiers' scale (SoldierSettings.DamageTaken: a rifle's 600 is 20, five
			// body hits); a dart's sleep or a rubber round's stamina as stamina (the soldiers take melee as stamina, 100 a point)
			float damage = stats.IsLethal
				? stats.Lethal / MathF.Max( SoldierSettings.DamageTaken, 1f )
				: MathF.Max( stats.Stamina, stats.Sleep * 4f ) / MathF.Max( SoldierSettings.MeleeStamina, 1f );
			gun.NonLethal = !stats.IsLethal;
			if ( stats.Round == GunRound.Shell )
			{
				gun.Shell = true;
				gun.BlastRadius = BlastMetres * SoldierSettings.Metre;
				gun.BlastDamage = damage;
			}

			// Spread, degrees: settled at the least, each shot blooming it toward the most, back in the time the game's
			// recovery rate takes
			float growth = MathF.Max( stats.SpreadMax - stats.SpreadMin, 0f );
			gun.Ballistics = new BaseCombatWeapon.BallisticConfig
			{
				Damage = MathF.Max( damage, 0.1f ),
				Pellets = stats.Round == GunRound.Spread ? Pellets : 1,
				Range = RangeMetres * SoldierSettings.Metre,
				Radius = 1f,
				Force = Math.Clamp( stats.Impact * 5f, 50f, 2000f ),
				SpreadBase = new Vector2( stats.SpreadMin ),
				SpreadGrowth = new Vector2( growth ),
				SpreadRecovery = Math.Clamp( growth / MathF.Max( stats.SpreadRecovery, 0.1f ), 0.1f, 3f ),
			};
			gun.UsableByNpcs = !gun.Shell;

			// Loose in the world: its model, falling on its own hull, picked up with use; hidden while held (MgsvGun)
			if ( model is { IsError: false } )
			{
				var dropped = new GameObject( go, true, "Dropped" );
				var renderer = dropped.AddComponent<ModelRenderer>();
				renderer.Model = model;
				if ( model.Physics?.Parts?.Count > 0 ) go.AddComponent<ModelCollider>().Model = model;
				else
				{
					var box = go.AddComponent<BoxCollider>();
					box.Center = model.Bounds.Center;
					box.Scale = Vector3.Max( model.Bounds.Size, 2f );
				}
				go.AddComponent<Rigidbody>();
				gun.Dropped = dropped;
			}
		}
		return builder.Create();
	}

	/// <summary>How the holder carries each kind (the engine's hold names).</summary>
	static string HoldFor( string type ) => type switch
	{
		"EQP_TYPE_Handgun" => "pistol",
		"EQP_TYPE_Submachinegun" => "smg",
		"EQP_TYPE_Shotgun" => "shotgun",
		"EQP_TYPE_Missile" => "shoulder",
		_ => "rifle",
	};

	/// <summary>The weapon list's slot: 1 handguns, 2 rifles and SMGs, 3 shotguns, snipers and machine guns, 4 launchers.</summary>
	static int SlotFor( string type ) => type switch
	{
		"EQP_TYPE_Handgun" => 1,
		"EQP_TYPE_Submachinegun" or "EQP_TYPE_Assault" => 2,
		"EQP_TYPE_Shotgun" or "EQP_TYPE_Sniper" or "EQP_TYPE_Machinegun" => 3,
		_ => 4,
	};

	/// <summary>A reload's length by kind, seconds (the game's come from its animations, which aren't played here).</summary>
	static float ReloadSeconds( string type ) => type switch
	{
		"EQP_TYPE_Handgun" => 1.5f,
		"EQP_TYPE_Submachinegun" => 2f,
		"EQP_TYPE_Assault" => 2.3f,
		"EQP_TYPE_Shotgun" => 2.6f,
		"EQP_TYPE_Sniper" => 2.8f,
		"EQP_TYPE_Machinegun" => 4.5f,
		"EQP_TYPE_Missile" => 3f,
		_ => 2.5f,
	};
}

/// <summary>
/// One of the game's bullet types as a mounted ammo resource (ammo/mgsv_&lt;bullet&gt;.ammo): the guns firing it share
/// one reserve in the holder's inventory, which the sandbox's ammo pickups top up.
/// </summary>
internal sealed class AmmoLoader( string title ) : ResourceLoader<FoxMount>
{
	/// <summary>The most carried: generous, as the game's supply drops are.</summary>
	const int MaxReserve = 999;

	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = MaxReserve };
}
