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
internal sealed class GunPrefab( WeaponRecipe recipe, GunStats stats, string modelPath, string ammoPath, string armsPath, string viewPath, string roundPath, string scopeLayout ) : ResourceLoader<FoxMount>
{
	/// <summary>Where a shot reaches (the game's effective ranges are for its aim assist; rounds fly on).</summary>
	const float RangeMetres = 400f;

	/// <summary>
	/// Shotgun pellets a shell (the tables give the spread, not the count). Each deals the row's whole damage: TPP's
	/// shotgun row (350) is under a rifle bullet's (600), so it is a pellet's; eight make 2800, a soldier's life at close range.
	/// </summary>
	const int Pellets = 8;

	/// <summary>A launcher shell's burst when its blast row isn't found, metres.</summary>
	const float BlastMetres = 5f;

	/// <summary>Missiles the Honey Bee fires a pull (the tables don't say; the game's pod fans out a salvo).</summary>
	const int HoneyBeeSalvo = 4;

	/// <summary>Registers a prefab per gun with stats under entities/weapons/ and an ammo type per bullet; returns how many guns.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken, WeaponTables tables, IEnumerable<WeaponRecipe> recipes )
	{
		int count = 0;
		var ammo = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var guns = recipes.Where( r => r.WeaponId is not null ).Select( r => (Recipe: r, Stats: GunStats.For( tables, r.WeaponId ) ?? Borrowed( tables, r )) )
			.Where( g => g.Stats is { Rpm: > 0f } ).ToList();
		// Each part's package by path (a scope's layout is in its sight's, or a ready-made gun's, package)
		var packagesByPath = new Dictionary<string, FoxEngine.Formats.PackageInfo>( StringComparer.OrdinalIgnoreCase );
		foreach ( var package in host.Packages?.Packages ?? (IReadOnlyList<FoxEngine.Formats.PackageInfo>)Array.Empty<FoxEngine.Formats.PackageInfo>() )
			if ( package.Path is { } packagePath ) packagesByPath.TryAdd( packagePath, package );
		// The launchers' rounds: each model by name (the .fmdl files in the packages)
		var roundModels = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in host.Packages?.WithExtension( "fmdl" ) ?? (IReadOnlyList<PackagedFile>)Array.Empty<PackagedFile>() )
			if ( file.Named && System.IO.Path.GetFileNameWithoutExtension( file.Path ) is { } name && ( name.Contains( "_ammo", StringComparison.Ordinal ) || name.StartsWith( "bu0", StringComparison.Ordinal ) ) )
				roundModels.TryAdd( name, $"mount://{host.Ident}/{PropCatalog.ResourcePath( file.Path, file.Named )}.vmdl" );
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
				family is not null && arms.TryGetValue( family, out var armsPath ) ? armsPath : null, viewPath,
				stats.Round == GunRound.Shell && RoundName( recipe, family ) is { } round && roundModels.TryGetValue( round, out var roundPath ) ? roundPath : null,
				stats.ScopeZoom > 1f || stats.DotSight ? ScopeLayout( host, recipe, packagesByPath ) ?? ( stats.DotSight ? "UI_wpscope_st02" : null ) : null ) { Mount = host };
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, path, loader );
			if ( family is not null && !recipe.Customised && host.Game == FoxGame.Tpp )
				lock ( StandIns ) StandIns.TryAdd( family, loader );
			count++;
		}
		return count;
	}

	/// <summary>
	/// The model a launcher's round is drawn with: its magazine part's (a rocket's grade: "ms00_ammo1_def"), else its
	/// family's first missile ("ms03_ammo0_def"), else the 40 mm grenade ("bu01_main0_def": the grenade launchers and
	/// the grenade pistol).
	/// </summary>
	static string RoundName( WeaponRecipe recipe, string family )
	{
		var magazine = recipe.Parts.FirstOrDefault( p => p.Slot == WeaponSlot.Magazine && p.Parts is not null );
		if ( magazine is not null )
		{
			string name = System.IO.Path.GetFileNameWithoutExtension( magazine.Parts );
			int variation = name.LastIndexOf( "_v", StringComparison.Ordinal );
			if ( variation > 0 ) name = name.Substring( 0, variation );
			if ( name.Contains( "_ammo", StringComparison.Ordinal ) ) return name;
		}
		if ( family is { Length: 4 } && family.StartsWith( "ms", StringComparison.OrdinalIgnoreCase ) ) return family.ToLowerInvariant() + "_ammo0_def";
		return "bu01_main0_def";
	}

	/// <summary>
	/// The scope's layout (UI_wpscope_st09 ...): the one in the packages of the gun's parts, the sight's first (the game
	/// loads it with the sight part, or with a ready-made gun's own package). Null when none has one.
	/// </summary>
	static string ScopeLayout( FoxMount host, WeaponRecipe recipe, Dictionary<string, FoxEngine.Formats.PackageInfo> packages )
	{
		foreach ( var part in recipe.Parts.OrderBy( p => p.Slot == WeaponSlot.Sight ? 0 : 1 ) )
		{
			if ( part.Package is null || !packages.TryGetValue( part.Package, out var package ) || package.Files is null ) continue;
			foreach ( var file in package.Files )
				if ( file.Path is { } path && path.EndsWith( ".uif", StringComparison.OrdinalIgnoreCase ) && path.Contains( "/UI_wpscope_", StringComparison.Ordinal )
					&& !path.Contains( "_zoom", StringComparison.Ordinal ) )
					return System.IO.Path.GetFileNameWithoutExtension( path );
		}
		// Else the one named for the sight or launcher (st03 is packed only with the two guns made with it: UI_wpscope_st03_0)
		foreach ( var part in recipe.Parts.OrderBy( p => p.Slot == WeaponSlot.Sight ? 0 : 1 ) )
		{
			var name = System.IO.Path.GetFileName( part.Parts ?? "" );
			if ( name.Length < 4 || !( name.StartsWith( "st", StringComparison.Ordinal ) || name.StartsWith( "ms", StringComparison.Ordinal ) ) ) continue;
			foreach ( var layout in new[] { $"UI_wpscope_{name[..4]}", $"UI_wpscope_{name[..4]}_0" } )
				if ( host.Packages?.TryGet( $"/Assets/tpp/ui/ModelAsset/hud_bino/Scenes/{layout}.uif", out _ ) == true ) return layout;
		}
		return null;
	}

	/// <summary>
	/// Numbers for a gun the tables give none (no gunBasic row): the CGM 25, which fires BL_ms01 missiles from the
	/// Honey Bee's receiver (the same guided launcher system), one in the tube and eight carried (its EQP_BL_ms01 box).
	/// </summary>
	static GunStats Borrowed( WeaponTables tables, WeaponRecipe recipe )
	{
		if ( PlayerArms.Family( recipe ) != "ms01" || GunStats.For( tables, "WP_Com_ms_010" ) is not { } stats ) return null;
		stats.WeaponId = recipe.WeaponId;
		stats.SoundRoot = tables.FireSound( recipe.WeaponId ) ?? "ms01";
		stats.UseBullet( tables, "BL_ms01" );
		stats.Clip = 1;
		stats.Reserve = 8;
		return stats;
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

	protected override object Load() => Build( Path, DisplayTitle, recipe.Group, modelPath, IconPath );

	/// <summary>The name it's shown by: the game's (<see cref="WeaponRecipe.DisplayName"/>), else its title.</summary>
	internal string DisplayTitle => recipe.DisplayName ?? recipe.Title ?? recipe.Id;

	/// <summary>Its menu icon's texture resource, or null (a Ground Zeroes gun without its own borrows it).</summary>
	internal string IconPath => WeaponIcons.ResourceOf( Mount ?? Host, recipe.Icon );

	/// <summary>The mount it was registered by (a stand-in is asked before it has loaded itself).</summary>
	internal FoxMount Mount { get; init; }

	/// <summary>
	/// Per gun family ("ar00", "hg01"), the Phantom Pain's first ready-made gun of it: the numbers, arms and first-person
	/// gun Ground Zeroes' guns of that family borrow (<see cref="GzGunPrefab"/>).
	/// </summary>
	internal static readonly Dictionary<string, GunPrefab> StandIns = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The gun's prefab at <paramref name="prefabPath"/> with its numbers, arms and first-person gun, shown with
	/// <paramref name="shownModel"/> (its own model, or a Ground Zeroes gun's that borrows them: <paramref name="shownAs"/>,
	/// whose equip id and lang ids the menu shows).
	/// </summary>
	internal object Build( string prefabPath, string title, string group, string shownModel, string icon, Func<WeaponLoader.Info, bool> suppressed = null, WeaponRecipe shownAs = null )
	{
		string modelPath = shownModel;
		var builder = new PrefabBuilder().WithName( prefabPath ).WithMetadata( "Title", title )
			.WithMetadata( "Group", group ?? "Weapons" ).WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host?.LogName ?? "MGSV"}: {shownModel}: its model didn't load; the gun is invisible" );
			var info = WeaponLoader.InfoOf( model );

			var gun = go.AddComponent<MgsvGun>();
			gun.ModelPath = modelPath;
			gun.ArmsPath = armsPath;
			gun.ViewModelPath = viewPath;
			gun.SoundRoot = stats.SoundRoot;
			if ( suppressed is not null && gun.SoundRoot is { } root )
			{
				// Another gun's model: suppressed or not as that one is, not as this
				if ( root.EndsWith( WeaponTables.SuppressedSound, StringComparison.Ordinal ) ) root = root[..^WeaponTables.SuppressedSound.Length];
				gun.SoundRoot = suppressed( info ) ? root + WeaponTables.SuppressedSound : root;
			}
			gun.DisplayName = title;
			if ( icon is not null ) go.AddComponent<MgsvWeaponIcon>().Path = icon;
			// The equip menu's facts: another game's gun keeps its own ids, and its suppressor (whose wear isn't known)
			var own = shownAs ?? recipe;
			int suppressorShots = suppressed is null ? stats.SuppressorShots : suppressed( info ) ? -1 : 0;
			MgsvEquipInfo.Give( go, EquipRules.CategoryOf( stats.EquipType, own.Group ) ?? EquipCategory.PrimaryHip, own.Source, shownAs is null ? stats.Grade : 0,
				title, stats.Damage, suppressorShots, own.NameId, own.DescriptionId, PlayerHolds.ForGun( stats.EquipType, PlayerArms.Family( recipe ) ) );
			if ( info?.Points.TryGetValue( "muzzle", out var muzzle ) == true ) gun.MuzzlePoint = muzzle.Position;
			var flash = info?.Effects.FirstOrDefault( e => e.Name == "MuzzleFlash" ) ?? info?.Effects.FirstOrDefault( e => e.Name.StartsWith( "MuzzleFlash", StringComparison.Ordinal ) );
			gun.Flash = flash?.Effect is { } effect ? System.IO.Path.GetFileNameWithoutExtension( effect ) : Effects.MgsvEffects.RifleFlash;
			gun.ScopeZoom = stats.ScopeZoom;
			gun.Crosshair = Effects.MgsvHud.CrosshairFor( stats.Reticle );
			gun.ScopeLayout = scopeLayout;
			gun.DotSight = stats.DotSight;
			if ( stats.ScopeZoom > 1f && stats.ScopeZooms.Length > 1 ) gun.ScopeZooms = stats.ScopeZooms.ToList();
			if ( info?.Points.TryGetValue( "rear_sight", out var rear ) == true && info.Points.TryGetValue( "front_sight", out var front ) )
			{
				gun.RearSight = rear.Position;
				gun.FrontSight = front.Position;
			}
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
			gun.GameDamagePerRound = stats.IsLethal ? stats.Lethal : MathF.Max( stats.Stamina, stats.Sleep * 4f );
			gun.DamageScale = stats.IsLethal ? GameDamageScale.Soldier : GameDamageScale.SoldierStamina;
			if ( stats.Round == GunRound.Shell )
			{
				// A launcher: its round flies as the game's bullet row says and bursts as its blast row does
				gun.Shell = true;
				gun.BlastRadius = ( stats.BlastRadius > 0f ? stats.BlastRadius : BlastMetres ) * SoldierSettings.Metre;
				// Smoke and sleep gas work through their cloud; the burst itself only knocks (a sleep round's stamina)
				gun.BlastDamage = stats.Kind == RoundKind.Smoke ? 0f : damage;
				gun.NonLethal = stats.Kind is RoundKind.Stun or RoundKind.Sleep or RoundKind.Fulton || !stats.IsLethal;
				gun.RoundModel = roundPath;
				gun.RoundKind = stats.Kind;
				gun.RoundSpeed = MathF.Max( stats.BulletSpeed, 5f ) * SoldierSettings.Metre;
				gun.RoundGravity = stats.BulletGravity * SoldierSettings.Metre;
				gun.Guided = stats.Guided;
				// A guided missile leaves the tube slowly and its motor takes it on (the game's missiles cross their range in a few seconds)
				gun.RoundCruiseSpeed = stats.Guided ? 80f * SoldierSettings.Metre : 0f;
				// Rockets and missiles burst at the launcher's longest range; grenades fly till they land
				gun.RoundMaxDistance = stats.EquipType == "EQP_TYPE_Missile" && stats.MaxRange > 0f ? stats.MaxRange * SoldierSettings.Metre : 0f;
				gun.Salvo = PlayerArms.Family( recipe ) == "ms03" ? HoneyBeeSalvo : 1;
				var active = info?.Effects.FirstOrDefault( e => e.Name == "Active" )?.Effect;
				var tail = info?.Effects.FirstOrDefault( e => e.Name == "TailSmoke" )?.Effect;
				var back = info?.Effects.FirstOrDefault( e => e.Name == "BackFire" );
				gun.RoundBlast = stats.Kind switch
				{
					RoundKind.Smoke => Effects.MgsvEffects.SmokePop,
					RoundKind.Sleep => Effects.MgsvEffects.SleepGas,
					RoundKind.Stun or RoundKind.Fulton => Effects.MgsvEffects.StunBlast,
					_ when active is not null => System.IO.Path.GetFileNameWithoutExtension( active ),
					_ => stats.EquipType == "EQP_TYPE_Missile" ? Effects.MgsvEffects.RocketBlast : Effects.MgsvEffects.GrenadeBlast,
				};
				gun.RoundTrail = tail is not null ? System.IO.Path.GetFileNameWithoutExtension( tail )
					: stats.EquipType == "EQP_TYPE_Missile" ? Effects.MgsvEffects.RocketTrail : null;
				if ( back?.Effect is not null )
				{
					gun.BackFire = System.IO.Path.GetFileNameWithoutExtension( back.Effect );
					if ( back.Point is not null && info.Points.TryGetValue( back.Point, out var point ) ) gun.BackFirePoint = point.Position;
				}
				Effects.MgsvEffects.AllowBroadcast( new[] { gun.RoundBlast } );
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
