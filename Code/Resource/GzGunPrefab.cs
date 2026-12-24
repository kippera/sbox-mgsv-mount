using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// A Ground Zeroes gun as a player gun (stage 5): Ground Zeroes has no weapon tables, so each of its ten ready-made
/// guns borrows the numbers, Snake's arms and the first-person gun of The Phantom Pain's first ready-made gun of the
/// same family (<see cref="GunPrefab.StandIns"/>: ar00 the AM MRS-4, hg00 the AM D114, hg01 the Burkov, sg01 the S1000,
/// sm00 the Sz.-336, sr01 the M2000-D ...), shown with its own model. Built when first used, so The Phantom Pain only
/// has to be mounted by then; without it the gun is a prop that falls and can be picked up and thrown.
/// </summary>
internal sealed class GzGunPrefab( WeaponRecipe recipe, string modelPath ) : ResourceLoader<FoxMount>
{
	/// <summary>Registers a prefab per Ground Zeroes ready-made gun under entities/weapons/; returns how many.</summary>
	internal static int Register( FoxMount host, MountContext context, HashSet<string> taken, IEnumerable<WeaponRecipe> recipes )
	{
		int count = 0;
		foreach ( var recipe in recipes )
		{
			if ( PlayerArms.Family( recipe ) is null ) continue;
			string path = "entities/" + recipe.Id;
			if ( !taken.Add( path + ".prefab" ) ) continue;
			var loader = new GzGunPrefab( recipe, $"mount://{host.Ident}/{recipe.Id}.vmdl" );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, path, loader );
			count++;
		}
		return count;
	}

	protected override object Load()
	{
		string family = PlayerArms.Family( recipe );
		GunPrefab standIn = null;
		lock ( GunPrefab.StandIns ) if ( family is not null ) GunPrefab.StandIns.TryGetValue( family, out standIn );
		if ( standIn is null && family is { Length: 4 } )
			lock ( GunPrefab.StandIns )
				standIn = GunPrefab.StandIns.Where( s => s.Key.StartsWith( family[..2], StringComparison.OrdinalIgnoreCase ) ).OrderBy( s => s.Key ).Select( s => s.Value ).FirstOrDefault();
		// Ground Zeroes' own name and icon, else the stand-in's (a mount://mgsvtpp texture: The Phantom Pain is mounted)
		string title = recipe.DisplayName ?? standIn?.DisplayTitle ?? recipe.Title ?? recipe.Id;
		if ( standIn is not null ) return standIn.Build( Path, title, recipe.Group, modelPath, WeaponIcons.ResourceOf( Host, recipe.Icon ) ?? standIn.IconPath,
			// No table says which have a suppressor: those with a second muzzle past the first, at the end of it, and the WU
			// Silent Pistol (hg01), which has it built in
			info => family == "hg01" || info?.Points.ContainsKey( "muzzle_flash_2nd" ) == true, recipe );

		Log.Info( $"{Host.LogName}: {recipe.Id}: no Phantom Pain {family} gun to borrow numbers from (is The Phantom Pain mounted?); it's a prop" );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", recipe.Group ?? "Weapons" ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			go.AddComponent<ModelRenderer>().Model = model;
			if ( model is { IsError: false } && model.Physics?.Parts?.Count > 0 ) go.AddComponent<ModelCollider>().Model = model;
			else go.AddComponent<BoxCollider>().Scale = model is { IsError: false } ? Vector3.Max( model.Bounds.Size, 2f ) : 8f;
			go.AddComponent<Rigidbody>();
		}
		return builder.Create();
	}
}
