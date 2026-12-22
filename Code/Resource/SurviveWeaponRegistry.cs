using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// Survive's player weapons (stage S5): every row of <see cref="SurviveWeapons"/> as a model built from its .parts (on
/// the Props page under weapons/, as The Phantom Pain's) and a spawnable weapon prefab (entities/weapons/...): melee
/// weapons (<see cref="SurviveMelee"/>), bows (<see cref="SurviveBow"/>), guns (<see cref="SurviveGun"/>) and the
/// throwables and placed items (the MGSV <see cref="MgsvSupportWeapon"/>, with Survive's numbers). Names are the game's
/// own, read from its production lang files; the few rows without one get a name made from their id. Arrow, shell and
/// stone models (their .parts) are built too, hidden from the spawn menu.
/// </summary>
internal static class SurviveWeaponRegistry
{
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken )
	{
		if ( host.Game != FoxGame.Survive ) return 0;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var langs = new List<LangFile>();
		foreach ( var path in SurviveWeapons.NamePaths )
		{
			try
			{
				if ( Read( host, path ) is { } data ) langs.Add( LangFile.Read( data ) );
			}
			catch ( Exception e ) when ( e is InvalidDataException or ArgumentException or IndexOutOfRangeException )
			{
				Log.Info( $"{host.LogName}: {path}: {e.Message}; weapons named from their ids" );
			}
		}
		string TitleOf( SurviveWeapon w ) => langs.Select( l => w.LangHash != 0 ? l.Get( w.LangHash ) : l.Get( w.NameKey ) ).FirstOrDefault( t => !string.IsNullOrWhiteSpace( t ) ) ?? w.FallbackTitle;

		// The rounds' models (arrows, shells, the slingshot's stone) and ammo types, each once
		var rounds = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var ammo = new Dictionary<string, string>( StringComparer.Ordinal );
		var categorySlugs = new Dictionary<uint, string>();

		int models = 0, prefabs = 0;
		var counts = new Dictionary<string, int>();
		// The survivor's arms in first person, by melee or bow kind and by gun family (built on first use)
		var arms = SurviveArmsLoader.Register( host, context, taken, SurviveWeapons.All.Where( w => !w.IsSupport ) );
		foreach ( var weapon in SurviveWeapons.All )
		{
			string title = TitleOf( weapon );
			string group = SurviveWeapons.GroupOf( weapon.Class );
			string id = $"weapons/{WeaponCatalog.Slug( group )}/{WeaponCatalog.Slug( title )}";
			if ( taken.Contains( id + ".vmdl" ) ) id += "_" + WeaponCatalog.Slug( weapon.Code ?? weapon.Id );
			if ( !taken.Add( id + ".vmdl" ) ) continue;
			var recipe = SurviveWeapons.Recipe( weapon, id, title );
			context.Add( ResourceType.Model, id, new WeaponLoader( recipe, null, null ) );
			models++;
			string modelPath = $"mount://{host.Ident}/{id}.vmdl";

			string ammoPath = null, roundModel = null;
			if ( weapon.Class == SurviveWeaponClass.Bow )
			{
				ammoPath = AmmoFor( host, context, taken, ammo, "arrows", "Survive arrows" );
				roundModel = RoundModel( host, context, taken, rounds, weapon.Ammo.FirstOrDefault()?.ShellParts );
			}
			else if ( weapon.IsGun )
			{
				if ( !categorySlugs.TryGetValue( weapon.AmmoCategory, out var slug ) )
				{
					slug = WeaponCatalog.Slug( weapon.Class.ToString() );
					while ( categorySlugs.ContainsValue( slug ) ) slug += "_b";
					categorySlugs[weapon.AmmoCategory] = slug;
				}
				ammoPath = AmmoFor( host, context, taken, ammo, slug, $"Survive {SurviveWeapons.GroupOf( weapon.Class ).ToLowerInvariant()} rounds" );
				var round = weapon.Ammo.FirstOrDefault();
				roundModel = round?.Round == SurviveRound.Sling ? RoundModel( host, context, taken, rounds, weapon.MagazineModel ) : RoundModel( host, context, taken, rounds, round?.ShellParts );
			}
			else if ( weapon.IsSupport )
				ammoPath = AmmoFor( host, context, taken, ammo, WeaponCatalog.Slug( weapon.Id.Replace( "EQP_SWP_", "" ) ), title );

			// The support types not offered (none in the table today) stay models only
			if ( weapon.IsSupport && SurviveSupportPrefab.KindOf( weapon ) is null ) continue;
			string prefab = "entities/" + id;
			if ( !taken.Add( prefab + ".prefab" ) ) continue;
			string armsKey = SurviveArms.GunFamily( weapon ) ?? SurviveArms.KindOf( weapon.Class )?.ToString();
			var (armsMale, armsFemale) = armsKey is not null && arms.TryGetValue( armsKey, out var armsPaths ) ? armsPaths : (null, null);
			// A bow in first person: its string's bone (the model with its bones, as the MGSV guns' view models), drawn by the hand
			string bowView = null;
			if ( weapon.Class == SurviveWeaponClass.Bow && ( armsMale ?? armsFemale ) is not null )
			{
				string viewPath = $"player/survive_bow_{WeaponCatalog.Slug( weapon.Id )}.vmdl";
				if ( taken.Add( viewPath ) )
				{
					context.Add( ResourceType.Model, viewPath, new GunViewLoader( recipe, null, false, new GunMotionRow() ) { Flags = ResourceFlags.DeveloperOnly } );
					bowView = $"mount://{host.Ident}/{viewPath}";
				}
			}
			ResourceLoader<FoxMount> loader = weapon.IsSupport
				? new SurviveSupportPrefab( weapon, title, group, modelPath, ammoPath )
				: new SurviveWeaponPrefab( weapon, title, group, modelPath, ammoPath, roundModel ) { ArmsMale = armsMale, ArmsFemale = armsFemale, BowViewModel = bowView };
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, prefab, loader );
			prefabs++;
			string kind = weapon.IsMelee ? "melee" : weapon.Class == SurviveWeaponClass.Bow ? "bows" : weapon.IsGun ? "guns" : "support";
			counts[kind] = counts.TryGetValue( kind, out int c ) ? c + 1 : 1;
		}
		Log.Info( $"{host.LogName}: registered {models} player weapons ({string.Join( ", ", counts.Select( k => $"{k.Value} {k.Key}" ) )}; {prefabs} usable) "
			+ $"and {rounds.Values.Count( v => v is not null )} round models in {timer.ElapsedMilliseconds} ms" );
		return models;
	}

	/// <summary>A round's model (arrows and shells: built from their .parts, hidden from the spawn menu; the stone: its plain model), once.</summary>
	static string RoundModel( FoxMount host, MountContext context, HashSet<string> taken, Dictionary<string, string> rounds, string parts )
	{
		if ( string.IsNullOrEmpty( parts ) ) return null;
		if ( rounds.TryGetValue( parts, out var known ) ) return known;
		string modelPath = null;
		if ( parts.EndsWith( ".fmdl", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( host.Packages?.TryGet( parts, out var file ) == true )
				modelPath = $"mount://{host.Ident}/{PropCatalog.ResourcePath( file.Path, file.Named )}.vmdl";
		}
		else if ( host.Packages?.TryGet( parts, out _ ) == true )
		{
			string id = $"weapons/survive_rounds/{WeaponCatalog.Slug( System.IO.Path.GetFileNameWithoutExtension( parts ) )}";
			if ( taken.Add( id + ".vmdl" ) )
			{
				var recipe = new WeaponRecipe { Id = id, Title = System.IO.Path.GetFileNameWithoutExtension( parts ), Group = "Rounds", Source = parts };
				recipe.Parts.Add( new WeaponPartRef { Slot = WeaponSlot.Receiver, Parts = parts } );
				context.Add( ResourceType.Model, id, new WeaponLoader( recipe, null, null ) { Flags = ResourceFlags.DeveloperOnly } );
			}
			modelPath = $"mount://{host.Ident}/{id}.vmdl";
		}
		rounds[parts] = modelPath;
		return modelPath;
	}

	/// <summary>An ammo type (ammo/survive_&lt;slug&gt;.ammo), once: the weapons naming it share one reserve.</summary>
	static string AmmoFor( FoxMount host, MountContext context, HashSet<string> taken, Dictionary<string, string> ammo, string slug, string title )
	{
		if ( ammo.TryGetValue( slug, out var known ) ) return known;
		string resource = $"ammo/survive_{slug}.ammo";
		string path = taken.Add( resource ) ? $"mount://{host.Ident}/{resource}" : null;
		if ( path is not null ) context.Add( ResourceType.GameResource, resource, new AmmoLoader( title ) );
		ammo[slug] = path;
		return path;
	}

	static byte[] Read( FoxMount host, string path )
	{
		if ( host.Packages is { } packages && packages.TryGet( path, out var packaged ) ) return packages.Read( packaged );
		return host.Files is { } files && files.TryGet( path, out var location ) ? location.Read() : null;
	}

	/// <summary>A reload's length by kind, seconds (the game's come from its clips, which aren't played here; as the MGSV guns').</summary>
	internal static float ReloadSeconds( SurviveWeaponClass type ) => type switch
	{
		SurviveWeaponClass.Handgun => 1.5f,
		SurviveWeaponClass.Submachinegun => 2f,
		SurviveWeaponClass.Assault => 2.3f,
		SurviveWeaponClass.Shotgun => 2.6f,
		SurviveWeaponClass.Sniper => 2.8f,
		SurviveWeaponClass.Missile => 3f,
		_ => 2.5f,
	};
}

/// <summary>
/// One Survive melee weapon, bow or gun as a spawnable prefab: its component with the game's numbers and its model's
/// points and effects, and its model lying in the world when nobody holds it.
/// </summary>
internal sealed class SurviveWeaponPrefab( SurviveWeapon weapon, string title, string group, string modelPath, string ammoPath, string roundModel ) : ResourceLoader<FoxMount>
{
	/// <summary>The survivor's arms for the weapon's kind in first person (<see cref="SurviveArmsLoader"/>), male and female; null: none.</summary>
	public string ArmsMale { get; init; }
	public string ArmsFemale { get; init; }

	/// <summary>A bow's model with its string's bone, for first person with the arms (null: none).</summary>
	public string BowViewModel { get; init; }

	/// <summary>Pellets of a shotgun shot (as the MGSV shotguns; inferred).</summary>
	const int ShotgunPellets = 8;

	/// <summary>Rounds carried besides the magazine, in magazines (a launcher: rounds); our choice, as Survive's ammo is crafted.</summary>
	const int SpareMagazines = 5, SpareShells = 6, Arrows = 40;

	/// <summary>A sniper rifle's zoom raised to the eye (inferred; its scope's zoom isn't in the weapon tables).</summary>
	const float SniperZoom = 4f;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", group ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host?.LogName ?? "MGS Survive"}: {weapon.Id}: its model didn't load; the weapon is invisible" );
			var info = WeaponLoader.InfoOf( model );
			Vector3 Point( string name, Vector3 fallback ) => info?.Points.TryGetValue( name, out var p ) == true ? p.Position : fallback;
			var bounds = model is { IsError: false } ? model.Bounds : new BBox( Vector3.Zero, Vector3.One );
			string Effect( string name ) => info?.Effects.FirstOrDefault( e => e.Name == name )?.Effect is { } effect ? System.IO.Path.GetFileNameWithoutExtension( effect ) : null;
			Vector3 EffectAt( string name, Vector3 fallback ) => info?.Effects.FirstOrDefault( e => e.Name == name )?.Point is { } point ? Point( point, fallback ) : fallback;

			SurviveHeldWeapon held;
			if ( weapon.IsMelee )
			{
				var melee = go.AddComponent<SurviveMelee>();
				melee.GripPoint = Point( "right_hand", Vector3.Zero );
				melee.TipPoint = Point( "dmgp_a", new Vector3( bounds.Maxs.x, 0f, 0f ) );
				melee.EffectPoint = Point( "fx_top", melee.TipPoint );
				melee.SwingEffect = Effect( "Attack" );
				melee.StrongEffect = Effect( "StrongAttack" );
				melee.HeldEffect = Effect( "Fx_ON" );
				melee.HeldEffectPoint = EffectAt( "Fx_ON", Vector3.Zero );
				melee.HoldType = weapon.Class == SurviveWeaponClass.Spear ? "spear" : "swing";
				melee.PreferredSlot = 0;
				melee.UsesAmmo = false;
				melee.PrimaryAutomatic = false;
				melee.PrimaryDelay = 0.1f;
				melee.DeployTime = SurviveFpTiming.Seconds( SurviveFirstPerson.DrawFrames( SurviveArms.KindOf( weapon.Class ) ?? SurviveArmsKind.OneHanded ) );
				held = melee;
			}
			else if ( weapon.Class == SurviveWeaponClass.Bow )
			{
				var bow = go.AddComponent<SurviveBow>();
				bow.GripPoint = Point( "left_hand", Vector3.Zero );
				bow.TipPoint = Point( "muzzle", new Vector3( bounds.Maxs.x, 0f, 0f ) );
				bow.StringPoint = Point( "ammo", Point( "right_hand", new Vector3( bounds.Mins.x, 0f, 0f ) ) );
				bow.ReleaseEffect = Effect( "Attack" );
				bow.ArrowModel = roundModel;
				bow.StringModel = BowViewModel;
				bow.HoldType = "holditem";
				bow.PreferredSlot = 4;
				bow.UsesAmmo = true;
				bow.UsesClips = false;
				bow.StartingAmmo = Arrows;
				bow.PrimaryAutomatic = false;
				bow.PrimaryDelay = 0.1f;
				bow.DeployTime = SurviveWeaponClips.Bow.Ready?.Seconds ?? 0.5f;
				SetAmmo( bow );
				held = bow;
			}
			else
			{
				var gun = go.AddComponent<SurviveGun>();
				var round = weapon.Ammo.FirstOrDefault();
				gun.GripPoint = Vector3.Zero;
				gun.TipPoint = Point( "muzzle", new Vector3( bounds.Maxs.x, 0f, 0f ) );
				gun.Flash = Effect( "MuzzleFlash" ) ?? Effect( "MuzzleFlashSup" );
				gun.BackFire = Effect( "BackFire" );
				gun.BackFirePoint = EffectAt( "BackFire", new Vector3( bounds.Mins.x, 0f, 0f ) );
				gun.HoldType = weapon.Class switch
				{
					SurviveWeaponClass.Handgun => "pistol",
					SurviveWeaponClass.Submachinegun => "smg",
					SurviveWeaponClass.Shotgun => "shotgun",
					SurviveWeaponClass.Missile => "shoulder",
					_ => "rifle",
				};
				gun.PreferredSlot = weapon.Class switch
				{
					SurviveWeaponClass.Handgun => 1,
					SurviveWeaponClass.Submachinegun or SurviveWeaponClass.Assault => 2,
					SurviveWeaponClass.Shotgun or SurviveWeaponClass.Sniper => 3,
					_ => 4,
				};
				gun.DeployTime = 0.5f;
				gun.PrimaryAutomatic = weapon.Trigger == SurviveTrigger.FullAuto;
				gun.PrimaryDelay = Math.Clamp( 60f / MathF.Max( weapon.Rpm, 1f ), 0.04f, 3f );
				gun.UsesAmmo = true;
				gun.UsesClips = true;
				gun.ClipMaxSize = Math.Max( weapon.Capacity, 1 );
				bool launches = round?.Round is SurviveRound.Shell or SurviveRound.Sling;
				gun.StartingAmmo = gun.ClipMaxSize + ( launches ? SpareShells : gun.ClipMaxSize * SpareMagazines );
				gun.ReloadTime = SurviveWeaponRegistry.ReloadSeconds( weapon.Class ) / Math.Clamp( weapon.ReloadRate, 0.25f, 4f );
				SetAmmo( gun );
				gun.Pellets = weapon.Class == SurviveWeaponClass.Shotgun || round?.Round == SurviveRound.Spread ? ShotgunPellets : 1;
				gun.PelletCone = gun.Pellets > 1 ? MathF.Max( weapon.Spread, 1f ) * 2f : 0f;
				gun.Zoom = weapon.Class == SurviveWeaponClass.Sniper ? SniperZoom : 1.25f;
				// Spread, degrees: the wobble at rest, each shot growing it toward the most, back at the recovery rate
				float growth = Math.Clamp( weapon.WobbleGrow, 0f, MathF.Max( weapon.WobbleMax - weapon.WobbleMin, 0f ) );
				gun.Ballistics = new BaseCombatWeapon.BallisticConfig
				{
					Damage = MathF.Max( SurviveHeldWeapon.SandboxDamage( weapon.RoundDamage() ), 0.1f ),
					Pellets = gun.Pellets,
					Range = 400f * SoldierSettings.Metre,
					Radius = 0.5f,
					Force = 300f,
					SpreadBase = new Vector2( weapon.WobbleMin ),
					SpreadGrowth = new Vector2( growth ),
					SpreadRecovery = Math.Clamp( growth / MathF.Max( weapon.WobbleRecover, 0.1f ), 0.1f, 3f ),
				};
				gun.UsableByNpcs = false;
				if ( launches )
				{
					gun.Launches = true;
					gun.RoundModel = roundModel;
					gun.RoundSpeed = round.ShellSpeed > 0f ? round.ShellSpeed : round.Speed;
					gun.RoundGravity = round.ShellGravity > 0f ? round.ShellGravity : round.Gravity;
					gun.BlastMetres = round.Round == SurviveRound.Shell ? MathF.Max( round.BlastNear, round.BlastFar ) : 0f;
					if ( gun.BlastMetres > 0f )
					{
						// The shell's own burst and trail where its model names them; else the missile burst Survive's machines use
						var shell = !string.IsNullOrEmpty( roundModel ) ? WeaponLoader.InfoOf( Model.Load( roundModel ) ) : null;
						string ShellEffect( string name ) => shell?.Effects.FirstOrDefault( e => e.Name == name )?.Effect is { } e ? System.IO.Path.GetFileNameWithoutExtension( e ) : null;
						gun.RoundBlast = ShellEffect( "Active" ) ?? Effects.SurviveEffects.MissileExplosion;
						gun.RoundTrail = ShellEffect( "TailSmoke" );
						gun.RoundMaxMetres = weapon.Class == SurviveWeaponClass.Missile ? MathF.Max( weapon.Effective * 3f, 100f ) : 0f;
						Effects.SurviveEffects.Allow( new[] { gun.RoundBlast } );
					}
				}
				held = gun;
			}
			held.ModelPath = modelPath;
			held.ArmsPath = ArmsMale;
			held.ArmsPathFemale = ArmsFemale;
			held.WeaponId = weapon.Id;
			held.DisplayName = title;
			held.HoldBone = "hold_r";
			held.SlotOrder = Math.Clamp( (int)( ( weapon.Attack?.Total ?? 0f ) / 100f ), 0, 50 );

			if ( model is { IsError: false } )
			{
				var dropped = new GameObject( go, true, "Dropped" );
				dropped.AddComponent<ModelRenderer>().Model = model;
				if ( model.Physics?.Parts?.Count > 0 ) go.AddComponent<ModelCollider>().Model = model;
				else
				{
					var box = go.AddComponent<BoxCollider>();
					box.Center = model.Bounds.Center;
					box.Scale = Vector3.Max( model.Bounds.Size, 2f );
				}
				go.AddComponent<Rigidbody>();
				held.Dropped = dropped;
			}
		}
		return builder.Create();
	}

	void SetAmmo( BaseCombatWeapon held )
	{
		if ( ammoPath is not null && ( ResourceLibrary.Get<BaseAmmoResource>( ammoPath ) ?? GameResource.Load<BaseAmmoResource>( ammoPath ) ) is { } type )
			held.PrimaryAmmoType = type;
	}
}

/// <summary>
/// One Survive throwable or placed item (grenade, Molotov, lure, chemical light, C-4, mines, decoys) as a spawnable
/// prefab: the MGSV support weapon (thrown held-to-wind-up, placed with a press) with Survive's numbers. Its burst plays
/// The Phantom Pain's effects (the MGSV support weapon's), so with that mount alone it bursts unseen.
/// </summary>
internal sealed class SurviveSupportPrefab( SurviveWeapon weapon, string title, string group, string modelPath, string ammoPath ) : ResourceLoader<FoxMount>
{
	/// <summary>The MGSV support kind a Survive support type works as; null for those not offered.</summary>
	internal static SupportKind? KindOf( SurviveWeapon weapon ) => weapon.SupportType switch
	{
		"Grenade" => SupportKind.Grenade,
		"MolotovCocktail" => SupportKind.Fire,
		"Bait" or "Magazine" => SupportKind.Noise,
		"ChemicalLight" => SupportKind.Prop,
		"C4" => SupportKind.Remote,
		"DMine" or "ShockMine" => SupportKind.Mine,
		"Decoy" or "ActiveDecoy" or "ShockDecoy" => SupportKind.Decoy,
		_ => null,
	};

	/// <summary>How many are carried (our choice: Survive crafts them).</summary>
	static int Carried( SupportKind kind ) => kind switch
	{
		SupportKind.Grenade or SupportKind.Fire => 6,
		SupportKind.Remote or SupportKind.Mine => 4,
		SupportKind.Decoy => 2,
		_ => 8,
	};

	protected override object Load()
	{
		var kind = KindOf( weapon ) ?? SupportKind.Prop;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", group ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host?.LogName ?? "MGS Survive"}: {weapon.Id}: its model didn't load; the item is invisible" );

			var item = go.AddComponent<MgsvSupportWeapon>();
			item.ModelPath = modelPath;
			item.DisplayName = title;
			item.Use = weapon.Class == SurviveWeaponClass.Placed ? SupportUse.Placed : SupportUse.Thrown;
			item.Kind = kind;
			// The grenade's fuse is its first value (3 s); a lure's and a decoy's lasting their second or first
			item.Fuse = kind == SupportKind.Grenade ? MathF.Max( weapon.Value1, 1f ) : kind == SupportKind.Mine ? 1f : 0f;
			item.Lasting = kind switch
			{
				SupportKind.Noise => MathF.Max( weapon.Value2, weapon.Value1 ),
				SupportKind.Decoy => MathF.Min( MathF.Max( weapon.Value1, 5f ), 120f ),
				_ => 0f,
			};
			item.HoldType = "pistol";
			item.PreferredSlot = 5;
			item.SlotOrder = (int)kind;
			item.DeployTime = 0.4f;
			item.PrimaryAutomatic = false;
			item.PrimaryDelay = item.Use == SupportUse.Placed ? 0.8f : 1f;
			item.SecondaryDelay = 0.5f;
			item.UsesAmmo = true;
			item.UsesClips = false;
			item.StartingAmmo = Carried( kind );
			if ( ammoPath is not null && ( ResourceLibrary.Get<BaseAmmoResource>( ammoPath ) ?? GameResource.Load<BaseAmmoResource>( ammoPath ) ) is { } type )
				item.PrimaryAmmoType = type;

			// Its burst: the game's radius and damage (a Molotov: the whole of the burning it starts)
			float radius = kind == SupportKind.Fire ? MathF.Max( weapon.Value1, 1f ) : MathF.Max( weapon.BlastNear, weapon.BlastFar );
			float damage = kind == SupportKind.Fire ? weapon.BurnDamage : weapon.Attack?.Total ?? 0f;
			item.BlastRadius = radius * SoldierSettings.Metre;
			item.BlastDamage = SurviveHeldWeapon.SandboxDamage( damage );
			item.GameBlastDamage = damage; // turned into the sandbox's at each throw, so survive_damage_taken applies to held items
			item.DamageScale = GameDamageScale.Survive;
			item.NonLethal = false;

			if ( model is { IsError: false } )
			{
				var dropped = new GameObject( go, true, "Dropped" );
				dropped.AddComponent<ModelRenderer>().Model = model;
				if ( model.Physics?.Parts?.Count > 0 ) go.AddComponent<ModelCollider>().Model = model;
				else
				{
					var box = go.AddComponent<BoxCollider>();
					box.Center = model.Bounds.Center;
					box.Scale = Vector3.Max( model.Bounds.Size, 2f );
				}
				go.AddComponent<Rigidbody>();
				item.Dropped = dropped;
			}
		}
		return builder.Create();
	}
}
